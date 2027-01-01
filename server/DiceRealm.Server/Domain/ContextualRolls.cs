namespace DiceRealm.Server.Domain;

public sealed record Intent(string Kind, string Target);

// Use: what the roller spends on it (RollAids), only with a roll of a scene check.
public sealed record RollResponseRequest(string RequestId, int ExpectedVersion, string RollId, string Decision,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Use = null);
public sealed record PendingRollView(string Id, string Label, string Description, int Version, bool Available, string Reason,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? BattleSessionId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RollPreview? Preview = null,
    // The seat's own roll outside any action: its player confirms it whenever they are ready.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Standing = false,
    // What the roller may spend on this roll (RollAids); absent when nothing applies.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RollAid[]? Aids = null,
    // The seat rolls a d20 (a check, save, attack, or the party's initiative); otherwise the server rolls other dice or none.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool D20 = false,
    // It waits for the host and can be rolled as it is once the host is done.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Held = false,
    // A check the host or the adventure asks for, named by what is tested.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Asked = false,
    // The choice it carries out: whom or what it is aimed at, and what it takes.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Target = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Cost = null);
public sealed record RollPreview(string Ability, string Skill, string TestKind, int Modifier, string Mode, bool HasDc, int Dc, bool Opposed,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int[]? DifficultyClasses = null,
    // The modifier's terms, adding up to Modifier, when the rules name them (an attack's are not itemised).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RollPart[]? Parts = null,
    // What gives the roll its Advantage or Disadvantage, as players read it.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Why = null);
// One term of a roll's modifier. Kind: ability, proficiency, expertise, feature, equipment, exhaustion, alert, cover.
public sealed record RollPart(string Kind, int Value);

// Private persisted continuation. Never expose the action/intent or host check specification as writable client state.
public sealed record SceneCheckSpecification(string SceneId, string Ability, string Skill, int? Dc, string Mode, string SourceId, string Quote,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? EncounterId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool WaitForNarrative = false,
    // Missing fields retain the historical ability-check contract without migrating old requests.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? CheckType = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Reason = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool SingleAttempt = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? CircumstancesHash = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int[]? DifficultyClasses = null,
    // v60: what a failure does to the character, settled with the roll (ExplorationHarm).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] SceneHarm? Harm = null,
    // Why the host leaned the roll this way, in the few words the players read beside the die.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Because = null,
    // The waiting encounter whose hidden foes whoever passes this has found: the fight does not hide them from that one again.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Finds = null);

public sealed class PendingRoll
{
    public required string Id { get; init; }
    public required string ActorId { get; init; }
    public required string Label { get; init; }
    public required string Description { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Target { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Cost { get; init; }
    public int Version { get; set; }
    public string Status { get; set; } = "pending";
    public string GroupId { get; init; } = "";
    public string IntentId { get; init; } = "";
    public bool Confirmed { get; set; }
    public ActionRequest? Action { get; init; }
    public Intent? Intent { get; init; }
    // Only combat creation uses this; old saved consent must not acquire new naming semantics.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int NpcNamingVersion { get; init; }
    // Freeze the map-selection policy through later initiative confirmation/restart.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseCurrentBoardMap { get; init; }
    public ResolveRulingRequest? Ruling { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SceneCheckSpecification? SceneCheck { get; init; }
    // A teammate's own roll of a check another member's action called for: that member's roll.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? JoinsRollId { get; init; }
    public PromptCallTrace[] PromptCalls { get; init; } = [];
    public Resolution? Result { get; set; }
    public ActionOrigin? ResultOrigin { get; set; }
    public string Narrative { get; set; } = "";
    public string NarrativeSource { get; set; } = "system";
}

public static class ContextualRolls
{
    public static PendingRoll? Current(Campaign c, string? actor = null) =>
        c.PendingRolls.FirstOrDefault(r => r.ActorId == (actor ?? c.ActingActorId) && r.Status == "pending");

    // A roll that waits outside any action (a teammate's share of a hazard, a death save outside a fight): its
    // player confirms it whenever they are ready.
    public static bool Standing(PendingRoll r) => r.GroupId == "" && r.IntentId == "" &&
        (r.SceneCheck is not null || r.Intent?.Kind == "character.death_save");
    // What the other seats do never voids a seat's own request; what is its own since does (its actions, or a host-only
    // DM's intervention). It is checked again when it is carried out (scene, fight, the character, whether the action is
    // still offered). The party's joint consent to a fight holds for as long as that fight is there to be had.
    public static bool ChangedFor(Campaign c, string actorId, int sequence) => Enumerable.Reverse(c.Events).TakeWhile(e => e.Sequence > sequence)
        .Any(e => (e.ActorId == actorId || e.ActorId == PartyEngine.HostId && c.HostOnlySeat) && !Told(c, e) && !PartyHand.Is(e));
    // Nothing but passages of the story was added, whoever they were for: what was decided before them still stands.
    public static bool OnlyTold(Campaign c, int sequence) => c.Events.Count > 0 && c.Events[0].Sequence <= sequence + 1 &&
        Enumerable.Reverse(c.Events).TakeWhile(e => e.Sequence > sequence).All(e => e.Resolution is { Kind: "adventure.narrate" } || PartyHand.Is(e));
    // The host's telling of what a fight already settled changes nothing for the seat it is filed under: it may arrive
    // while that seat is on its next action, whether it tells a command or the words the fight began with.
    private static bool Told(Campaign c, GameEvent e) => e.Resolution is { Kind: "adventure.narrate" } told && (CombatEngine.InCombat(c) ||
        told.IntentId is { Length: > 0 } id && c.PendingIntents.Any(i => i.Id == id && i.Source == "combat_command"));
    public static bool InContext(Campaign c, PendingRoll r) => Standing(r) ||
        (r.GroupId == "" ? !ChangedFor(c, r.ActorId, r.Version) : !CombatEngine.InCombat(c) && StandardCombatEngine.CanStart(c) && CombatAgentSessions.DelegatableEncounter(c) is not null);

    public static void RequireNoPending(Campaign c, string? actor = null)
    {
        if (Current(c, actor) is not null)
            throw new GameException("roll_pending", "仍有待处理的投掷。请确认或明确放弃；若上下文已变化，放弃后重新选择行动。", 409);
    }

    // A fight waits for the teammates at the table. One who has left goes along with the rest: their character
    // still rolls initiative and fights, as a DM rolls for a player who stepped away.
    public static bool AwaitingTeammates(Campaign c, PendingRoll roll) => StillToThrow(c, roll).Any();
    private static IEnumerable<string> StillToThrow(Campaign c, PendingRoll roll) => roll.GroupId == "" ? [] :
        c.PendingRolls.Where(r => r.GroupId == roll.GroupId && r.Status == "pending" && !r.Confirmed && SeatPresence.Online(c.Id, r.ActorId)).Select(r => r.ActorId);

    public static PendingRollView? View(Campaign c)
    {
        var roll = Current(c);
        if (roll is null) return null;
        bool current = InContext(c, roll);
        string reason = c.Archived ? "战役已归档，不能继续投掷。" : !current ? "行动上下文已变化。请放弃此请求后重新选择；不会自动重掷。" : PartyRest.IsInitiation(roll.Intent?.Kind ?? roll.Action?.Kind ?? "") ? "休整由主持安排。请放弃这个旧请求；不会投掷或扣除资源。" : roll.Confirmed && AwaitingTeammates(c, roll) ? "等" + string.Join("、", StillToThrow(c, roll).Select(id => PartyEngine.CharacterFor(c, id).Name)) + "也掷先攻" : "";
        string intentId = roll.GroupId == "" ? roll.IntentId : c.PendingRolls.FirstOrDefault(r => r.Id == roll.GroupId)?.IntentId ?? "";
        var battle = CombatAgentSessions.Current(c);
        string? battleSessionId = battle?.Inputs.Any(i => i.IntentId == intentId) == true ? battle.Id : null;
        var aids = current ? RollAids.ForRoll(c, roll) : [];
        return new(roll.Id, roll.Label, roll.Description, current ? c.Version : roll.Version, reason == "", reason, battleSessionId,
            current ? Preview(c, roll) : null, Standing(roll), aids.Length > 0 ? aids : null, roll.GroupId != "" || RollAids.Test(c, roll) is not null,
            Asked: roll.SceneCheck is not null || roll.Intent is { } deed && ContentRuntime.IsContentKind(deed.Kind), Target: roll.Target, Cost: roll.Cost);
    }

    private static RollPreview? Preview(Campaign c, PendingRoll roll)
    {
        if (roll.SceneCheck is { } scene)
            return Sheet(scene.Ability, scene.Skill, scene.CheckType == "save", scene.Mode, scene.Dc, scene.EncounterId is not null, scene.Because) with { DifficultyClasses = scene.DifficultyClasses };
        if (roll.Ruling is { Outcome: "check" } ruling)
            return Sheet(ruling.Ability, ruling.Skill, ruling.CheckType == "save", ruling.Mode, ruling.Dc, false);
        // Surprise is only known once the encounter starts, so the mode stays normal here. Every seat asked rolls the same way,
        // also a teammate's share (it carries no action of its own) and one to whom the script's own fight was never offered.
        if (roll.GroupId != "" || roll.Intent?.Kind == "combat.start")
            return new("dexterity", "Initiative", "ability", BoardCombat.InitiativeModifier(c.ActingCharacter), "normal", false, 0, false,
                Parts: BoardCombat.InitiativeParts(c.ActingCharacter));
        if (roll.Intent is { } action)
        {
            if (StandardCombatEngine.PreviewRoll(c, action) is { } combat) return combat;
            if (action.Kind == "character.death_save") return new("", "Death Saving Throw", "save", ExplorationDying.Modifier(c.ActingCharacter), "normal", true, 10, false,
                Parts: RulesEngine.DeathSaveParts(c.ActingCharacter));
            if (ContentRuntime.FindAction(c, action.Kind, action.Target)?.Check is { } authored)
            {
                // Authored actions use AbilityCheck, whose mode does not add sheet-only conditions.
                bool advantage = WearableEquipment.Advantage(c.ActingCharacter, authored.Ability, authored.Skill);
                bool disadvantage = authored.Ability == "dexterity" && authored.Skill == "Stealth" && BuildRuntime.StealthDisadvantage(c.ActingCharacter);
                return new(authored.Ability, authored.Skill, "ability", RulesEngine.TestModifier(c.ActingCharacter, authored.Ability, authored.Skill, false),
                    advantage == disadvantage ? "normal" : advantage ? "advantage" : "disadvantage", true, authored.Dc, false);
            }
        }
        // Other operations can contain several different dice (initiative/attack/damage).
        // Their original description remains authoritative; do not guess one d20 or DC.
        return null;
        RollPreview Sheet(string ability, string skill, bool save, string mode, int? dc, bool opposed, string? because = null)
        {
            var (effective, why) = RulesEngine.SheetTestMode(c.ActingCharacter, ability, skill, save, mode, because: because);
            return new(ability, skill, save ? "save" : "ability", RulesEngine.TestModifier(c.ActingCharacter, ability, skill, save), effective, !opposed && dc.HasValue, opposed ? 0 : dc ?? 0, opposed,
            Parts: RulesEngine.TestModifierParts(c.ActingCharacter, ability, skill, save), Why: why);
        }
    }

    // These are the existing Domain operations that roll for the acting player. Enemy turns and
    // opportunity attacks remain automatic; this is a lifecycle declaration, not another rules engine.
    public static string? Describe(Campaign c, Intent intent)
    {
        if (StandardCombatEngine.Uses(c, intent.Kind)) return StandardCombatEngine.RollDescription(c, intent);
        if (ContentRuntime.FindAction(c, intent.Kind, intent.Target)?.Check is { } check)
            return $"此行动需要 {check.Ability} / {check.Skill} 检定（DC {check.Dc}）。确认后由服务端掷骰并应用剧本结果。";
        return intent.Kind switch
        {
            "combat.start" => "此遭遇需要确定先攻。每位队员分别确认后，服务端才统一投掷先攻并开始遭遇。你的确认不会替队友确认。",
            "combat.attack" => "此攻击需要投掷攻击骰；命中后服务端继续投掷伤害并保存结果。",
            "combat.cast" when intent.Target.StartsWith("fire-bolt:", StringComparison.Ordinal) => "Fire Bolt 需要投掷法术攻击骰；命中后结算伤害。",
            "combat.cast" when intent.Target.StartsWith("magic-missile:", StringComparison.Ordinal) => "Magic Missile 需要投掷伤害骰，无攻击检定。",
            "combat.second_wind" => "Second Wind 需要投掷恢复骰；确认后服务端结算恢复与资源消耗。",
            "rest.hit_die" => "需要投掷生命骰；确认后服务端结算恢复与生命骰消耗。",
            "character.death_save" => "0HP昏迷：确认后掷 d20 死亡豁免，经过6秒；10以上成功，自然1记两次失败，自然20恢复1HP；三次成功稳定、三次失败死亡。队友可在两次之间治疗或稳定你。",
            "rest.short" when intent.Target.Contains("hit_die", StringComparison.Ordinal) => "此次短休包含生命骰。确认后开始短休并由服务端投掷、结算恢复与消耗。",
            "character.tactical_mind" => "Tactical Mind 需要为刚才的检定投掷追加骰；结果及消耗由服务端判定。",
            _ => null
        };
    }
}
