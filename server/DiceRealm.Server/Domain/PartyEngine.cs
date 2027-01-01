namespace DiceRealm.Server.Domain;

// Capabilities never appear in a snapshot. The leader owns the original character;
// every additional seat owns a different character and private immediate-check window.
public sealed class PartyMember
{
    public required string Id { get; init; }
    public required string TokenHash { get; init; }
    // The player account that holds this seat; seats from before accounts have only a token.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? UserId { get; init; }
    public required Character Character { get; set; }
    public bool Revoked { get; set; }
    public CharacterReview? Review { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RoomJoinReceipt? RoomJoin { get; set; }
    public PendingAbilityCheck? PendingAbilityCheck { get; set; }
}
// Invitations were retired for account joins (2026-12-05); saved games still carry their records.
public sealed class PartyInvite
{
    public required string Id { get; init; }
    public required string TokenHash { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public bool Revoked { get; set; }
    public string UsedByActorId { get; set; } = "";
    public string JoinFingerprint { get; set; } = "";
}
// Waiting: "roll" or "choice" when this seat owes the table a roll or a choice. Online:
// whether the seat's page is open (SeatPresence); null while that is not known.
public sealed record PartyMemberView(string Id, string Role, bool Revoked, Character Character, CharacterReview? Review = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Waiting = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Online = null,
    // A dead member who can still be brought back: where, by when and for how much (Revivals.Way).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Revival = null,
    // Has earned a level not taken yet.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool LevelUp = false);
public sealed record PartyView(string SelfActorId, bool IsHost, PartyMemberView[] Members);
public sealed record RevokeSeatRequest(string RequestId, int ExpectedVersion, string ActorId);

public static class PartyEngine
{
    public const string HostId = "player";
    public static bool IsHost(Campaign c) => c.ActingActorId == HostId;
    public static bool HasCharacter(Campaign c, string? actorId = null) => (actorId ?? c.ActingActorId) != HostId || !c.HostOnlySeat;
    public static void RequireCharacter(Campaign c)
    {
        if (!HasCharacter(c)) throw new GameException("player_character_required", "这是主持连接，没有玩家角色。请在客户端使用邀请完整建卡加入。", 403);
    }
    // How many characters a table holds.
    public const int Seats = 6;
    public static void ValidateSeats(Campaign c)
    {
        if (c.HostOnlySeat ? c.Character is not null || c.HostReview is not null : c.Character is null)
            throw new GameException("invalid_save", "主持席位与角色记录不一致；原存档已保留。", 409);
    }
    public static void RequireHost(Campaign c)
    {
        if (!IsHost(c)) throw new GameException("forbidden", "此操作需要队长 / DM 权限。", 403);
    }
    public static IEnumerable<(string Id, Character Character)> Characters(Campaign c, bool includeRevoked = false)
    {
        if (c.Character is { } host) yield return (HostId, host);
        foreach (var seat in c.PartyMembers.Where(m => includeRevoked || !m.Revoked && CharacterReviews.Approved(m.Review))) yield return (seat.Id, seat.Character);
    }
    public static Character CharacterFor(Campaign c, string actorId) => actorId == HostId
        ? c.Character ?? throw new GameException("player_character_required", "主持席位没有玩家角色；请在客户端使用邀请加入。", 403)
        : c.PartyMembers.Single(m => m.Id == actorId).Character;
    public static void SetCharacter(Campaign c, string actorId, Character character)
    {
        if (actorId == HostId)
        {
            if (c.HostOnlySeat) throw new GameException("player_character_required", "不能向主持席位写入玩家角色。", 403);
            c.Character = character;
        }
        else c.PartyMembers.Single(m => m.Id == actorId).Character = character;
    }
    // Initial assembly cannot depend on a player travelling before any player is approved.
    // A friend may join wherever the party is, outside a fight and while nobody is down; the
    // arrival line introduces them in the current scene (contract 58). Joining used to wait for an
    // authored safe-rest scene, which locked a late player out until the party walked back.
    public static bool CanAdmitCharacter(Campaign c) => !CombatEngine.InCombat(c) && Ready(c);
    // The party can set off when no one is dying: a stable unconscious member is carried, one lying prone gets up.
    // Whoever is bound keeps the others there: they are cut loose first.
    public static bool CanTravel(Campaign c) => TravelBlock(c) == "";
    public static string TravelBlock(Campaign c)
    {
        var living = Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).Select(p => p.Character).ToArray();
        if (living.Any(ch => ch.HitPoints <= 0 && ch.Dying?.Stable != true)) return "有人还在濒死，先稳定住再出发。";
        var bound = living.Where(PartyConditions.Bound).Select(ch => ch.Name).ToArray();
        return bound.Length > 0 ? string.Join("、", bound) + "被束缚着，先脱身再出发。" : "";
    }
    public static bool Ready(Campaign c) => Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).All(p => !p.Character.Conditions.Any(s => s is "Unconscious" or "Prone"));
    public static bool Allowed(Campaign c, ActionChoice a)
    {
        if (!GameLifecycle.CanAct(c) || !CharacterReviews.CanAct(c) || PartyRest.IsInitiation(a.Kind)) return false;
        // Daily world actions belong to every approved player; management still requires host.
        return a.Kind == "travel" ? CanTravel(c) : a.Kind != "combat.start" || StandardCombatEngine.CanStart(c);
    }
    public static CombatUnit? Unit(Campaign c, string? actorId = null) => c.Combat?.Units.FirstOrDefault(u => u.Id == (actorId ?? c.ActingActorId));
    public static bool NeedsRecovery(Campaign c) => Unit(c)?.RecoveryRestRequired == true || (IsHost(c) && c.Combat?.RecoveryRestRequired == true);
    public static string DroppedWeapon(Campaign c) => Unit(c) is { } unit ? unit.DroppedWeaponId : IsHost(c) ? c.Combat?.DroppedWeaponId ?? "" : "";
    public static void FinishRecovery(Campaign c)
    {
        if (Unit(c) is { } unit) unit.RecoveryRestRequired = false;
        if (IsHost(c) && c.Combat is not null) c.Combat.RecoveryRestRequired = false;
    }
    private static PartyMemberView MemberView(Campaign c, string actor, string role, bool revoked, Character character, CharacterReview? review)
    {
        character = WearableEquipment.Project(c, character);
        bool mayReview = IsHost(c) || c.ActingActorId == actor;
        // A sheet is its owner's and the DM's; the others at the table see the person, not the sheet.
        string? waiting = c.PendingRolls.Any(r => r.ActorId == actor && r.Status == "pending") ? "roll"
            : c.PendingIntents.Any(i => i.ActorId == actor && i.Status == "pending") ? "choice" : null;
        return new(actor, role, revoked, mayReview ? character : Seen(character),
            mayReview ? CharacterReviews.View(review) : CharacterReviews.View(review) with { Submission = "", Reason = "" },
            waiting, role == "player" && !revoked ? SeatPresence.Known(c.Id, actor) : null,
            Revivals.Way(c, character) is { Length: > 0 } way ? way : null,
            character.Build is not null && !GameLifecycle.Dead(character) && AdvancementOpportunities.MaximumLevel(c, actor) > character.Level);
    }
    // What a teammate can see: who this is, how they stand, what they wear and hold or keep for everybody, and what is at work on them.
    private static Character Seen(Character ch) => new(ch.Id, ch.Name, ch.TemplateId, ch.Species, ch.ClassName, ch.Background, ch.Level, ch.HitPoints, ch.MaxHitPoints, ch.ArmorClass,
        ch.ProficiencyBonus, [], [], ch.Inventory.Where(i => i.Equipped || i.Shared).ToArray(), ch.Conditions, [], [], ch.Source, Effects: ch.Effects, TemporaryHitPoints: ch.TemporaryHitPoints,
        Exhaustion: ch.Exhaustion, Concentration: ch.Concentration, Dying: ch.Dying);
    public static PartyView Snapshot(Campaign c) => new(c.ActingActorId, IsHost(c),
        (c.Character is { } host ? new[] { MemberView(c, HostId, "host", false, host, c.HostReview) } : Array.Empty<PartyMemberView>())
            .Concat(c.PartyMembers.Select(m => MemberView(c, m.Id, "player", m.Revoked, m.Character, m.Review))).ToArray());
}
