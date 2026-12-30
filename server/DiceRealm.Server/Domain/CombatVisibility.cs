namespace DiceRealm.Server.Domain;

// Read projections only. Log audiences are frozen by the writer; learning about a unit
// later must not republish its earlier private actions or rewrite legacy public entries.
public static class CombatVisibility
{
    private static bool HostView(Campaign c, bool publicOnly) => !publicOnly && PartyEngine.IsHost(c);

    private static bool CanView(Campaign c, CombatUnit unit, bool publicOnly)
    {
        if (HostView(c, publicOnly)) return true;
        if (publicOnly ? StandardCombatEngine.Lurks(unit) : StandardCombatEngine.LurksFrom(unit, c.ActingActorId)) return false;
        if (unit.Team != "enemy" || unit.BoardEntityId is null) return true;
        var entity = c.Board?.Entities.FirstOrDefault(e => e.Id == unit.BoardEntityId);
        return entity is not null && SharedBoard.CanView(c, entity, publicOnly);
    }

    private static bool CanRead(Campaign c, CombatEntry entry, bool publicOnly) =>
        HostView(c, publicOnly) || entry.Audience is null || entry.Audience.Contains(c.ActingActorId, StringComparer.Ordinal);

    // How well a foe hid is the host's to know, not a player's to read off the dice; they learn only what their own
    // character noticed. The AI host (publicOnly) still reads it.
    private static bool Lurking(Campaign c, CombatEntry e) =>
        e.Kind == "stealth" && e.ActorId != PartyEngine.HostId && c.PartyMembers.All(m => m.Id != e.ActorId);

    // A player's page: neither the host's view nor the public record the AI host is given.
    private static bool PlayersView(Campaign c, bool publicOnly) => !publicOnly && !PartyEngine.IsHost(c);
    private static bool Foe(Campaign c, string unitId) => c.Combat?.Units.FirstOrDefault(u => u.Id == unitId) is { } unit ? unit.Team == "enemy"
        : unitId.Length > 0 && unitId != PartyEngine.HostId && c.PartyMembers.All(m => m.Id != unitId);

    public static CombatEntry[] ProjectLog(Campaign c, IEnumerable<CombatEntry> entries, bool publicOnly = false) =>
        ProjectLog(c, entries, publicOnly, null);
    private static CombatEntry[] ProjectLog(Campaign c, IEnumerable<CombatEntry> entries, bool publicOnly, Dictionary<(int, string), int>? changes) =>
        entries.Where(e => CanRead(c, e, publicOnly) && (publicOnly || HostView(c, publicOnly) || !Lurking(c, e)))
            .Select(e => Copy(PlayersView(c, publicOnly) ? Told(c, e, changes) : e, HostView(c, publicOnly))).ToArray();

    // A record as the players read it: the words written for the table (the full text carries a foe's Hit Points and Armor
    // Class), and of a foe how it looks instead of its numbers.
    private static CombatEntry Told(Campaign c, CombatEntry e, Dictionary<(int, string), int>? changes)
    {
        if (FoeInitiative(c, e)) e = e with { Text = "", Check = null };
        // Written without words for the table: of what it says in full nothing is known to be theirs to read.
        if (e.Presentation is not { } shown) return e with { Text = "", Attack = null, Spell = null, Check = Foe(c, e.ActorId) ? null : e.Check };
        var live = shown.CombatId == c.Combat?.Id ? c.Combat.Units : [];
        return e with
        {
            Text = shown.Text,
            Attack = e.Attack is { } attack && shown.Units.Any(u => u.Id != e.ActorId && Foe(c, u.Id)) ? attack with { ArmorClass = 0 } : e.Attack,
            Presentation = shown with
            {
                Units = shown.Units.Select(u => !Foe(c, u.Id) ? u : u with
                {
                    HitPoints = 0, TemporaryHitPoints = 0,
                    Wound = u.Dead || u.HitPoints <= 0 ? Wounds.Down : live.FirstOrDefault(x => x.Id == u.Id) is { } unit ? Wounds.Of(u.HitPoints, unit.MaxHitPoints) : null,
                    Change = changes?.TryGetValue((e.Sequence, u.Id), out int change) == true ? change : null
                }).ToArray()
            }
        };
    }
    // What each record did to each foe's Hit Points: the damage a blow dealt is said aloud at the table, what is left is not.
    private static Dictionary<(int, string), int> Changes(Campaign c, CombatState b)
    {
        var changes = new Dictionary<(int, string), int>(); var last = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var e in b.Log)
            foreach (var u in (e.Presentation?.Units ?? []).Where(u => Foe(c, u.Id)))
            {
                if (last.TryGetValue(u.Id, out int before) && before != u.HitPoints) changes[(e.Sequence, u.Id)] = u.HitPoints - before;
                last[u.Id] = u.HitPoints;
            }
        return changes;
    }
    // Where a foe stands in the order is on show; the die it rolled for it is not the players' to read.
    private static bool FoeInitiative(Campaign c, CombatEntry e) => e.Kind == "initiative" && Foe(c, e.ActorId);

    public static Resolution ForViewer(Campaign c, Resolution result, bool publicOnly = false)
    {
        if (HostView(c, publicOnly) || result.CombatLog is null) return result;
        var entries = ProjectLog(c, result.CombatLog, publicOnly);
        return result with
        {
            // Old nonlethal combat.start has its own instructional summary. Keep it when
            // nothing was withheld, but never retain a summary copied from entries that read otherwise here.
            Summary = entries.Length == result.CombatLog.Length && !(PlayersView(c, publicOnly) && result.Summary == string.Join("\n", result.CombatLog.Select(e => e.Text)))
                ? result.Summary : string.Join("\n", entries.Select(e => e.Text).Where(t => t.Length > 0)),
            CombatLog = entries
        };
    }

    // Text and fallback narrative sometimes duplicate the generated combat summary.
    // Only replace that exact copy; authored narrative is not a mechanically generated log.
    public static string ProjectGeneratedText(Campaign c, string text, Resolution? result, bool publicOnly = false) =>
        result?.CombatLog is not null && text == result.Summary ? ForViewer(c, result, publicOnly).Summary : text;

    public static ActionOrigin? ProjectOrigin(Campaign c, ActionOrigin? origin, Resolution? result, bool publicOnly = false)
    {
        if (origin is null || HostView(c, publicOnly)) return origin;
        // The record is kept under the adventure's own title; a page reads the name its players know.
        if (origin.SceneId.Length > 0 && PlayersView(c, publicOnly) && c.PlaceNames is not null && c.Adventure?.Scenes.Any(s => s.Id == origin.SceneId) == true)
            origin = origin with { SceneTitle = Revealed.PublicPlace(c, origin.SceneId) };
        // So does the way that led somewhere.
        if (PlayersView(c, publicOnly) && c.Adventure?.Scenes.FirstOrDefault(s => s.Id == origin.Target) is { } to && Revealed.Untold(c, to.Id))
            origin = origin with { Label = origin.Label.Replace(Adventure.PlaceName(c, to.Id), Revealed.PublicPlace(c, to.Id), StringComparison.Ordinal) };
        // Only what names somebody unseen is withheld: that they moved in the same step says nothing about this action.
        bool hiddenTarget = c.Combat?.Units.Any(u => !CanView(c, u, publicOnly) &&
            (origin.Target.Contains(u.Id, StringComparison.Ordinal) || origin.Label.Contains(u.Name, StringComparison.Ordinal))) == true;
        // Label/Target are generated action metadata. Input remains the player's actual
        // words, and Changes only records the party's authoritative character changes.
        return hiddenTarget ? origin with { Label = "战斗行动", Target = "" } : origin;
    }

    public static CombatState? Project(Campaign c, bool publicOnly = false)
    {
        if (c.Combat is not { } b) return null;
        var hidden = b.Units.Where(u => !CanView(c, u, publicOnly)).Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        return new()
        {
            Id = b.Id,
            DefinitionId = b.DefinitionId,
            Title = ContentRuntime.FindEncounter(c, b.DefinitionId) is { } fight ? Revealed.Fight(c, fight, units: [.. b.Units.Where(u => !hidden.Contains(u.Id)).Select(u => u.Id)]) : b.Title,
            Status = b.Status,
            Width = b.Width,
            Height = b.Height,
            CellFeet = b.CellFeet,
            Round = b.Round,
            ActiveActorId = hidden.Contains(b.ActiveActorId) ? "" : b.ActiveActorId,
            TurnOrder = b.TurnOrder.Where(id => !hidden.Contains(id)).ToArray(),
            Cells = b.Cells.Select(cell => cell with { }).ToArray(),
            Units = b.Units.Where(u => !hidden.Contains(u.Id)).Select(u => Marked(c, u, u.Team != "party" ? Armed(c, u.Team == "enemy" && PlayersView(c, publicOnly) ? Seen(Copy(u, hidden)) : Copy(u, hidden)) : Reaching(c, Copy(u, hidden)), hidden)).ToArray(),
            Log = ProjectLog(c, b.Log, publicOnly, PlayersView(c, publicOnly) ? Changes(c, b) : null).ToList(),
            LogSequence = b.LogSequence,
            RecoveryRestRequired = b.RecoveryRestRequired,
            DroppedWeaponId = b.DroppedWeaponId,
            BoardLayout = b.BoardLayout is { } layout ? layout with { Grid = layout.Grid with { } } : null,
            Standard = b.Standard is { } standard ? new()
            {
                SchemaVersion = standard.SchemaVersion,
                TurnSerial = standard.TurnSerial,
                Wait = ProjectWait(standard.Wait, hidden),
                // Ground anyone can see: Entangle's vines.
                Zones = standard.Zones.Select(z => z with { Cells = z.Cells.Select(xy => xy.ToArray()).ToArray() }).ToArray()
            } : null
        };
    }

    // A foe on a player's page: where it stands, how it looks and its place in the order, none of its numbers.
    private static CombatUnit Seen(CombatUnit u)
    {
        u.Wound = u.Standard?.Dead == true ? Wounds.Down : Wounds.Of(u.HitPoints, u.MaxHitPoints);
        u.HitPoints = u.MaxHitPoints = u.ArmorClass = u.Speed = u.MovementRemaining = u.InitiativeRoll = u.InitiativeModifier = 0;
        if (u.Standard is { } body)
        {
            body.TemporaryHitPoints = body.DeathSuccesses = body.DeathFailures = body.AttacksRemaining = body.DashesThisTurn = body.SlotSpentTurn = 0;
            body.Holds = []; body.Turn = null;
        }
        return u;
    }

    private static StandardCombatWait? ProjectWait(StandardCombatWait? wait, HashSet<string> hidden)
    {
        if (wait is null) return null;
        bool hiddenActor = hidden.Contains(wait.ActorId), hiddenTarget = hidden.Contains(wait.TargetId);
        return hiddenActor || hiddenTarget ? wait with
        {
            ActorId = hiddenActor ? "" : wait.ActorId,
            TargetId = hiddenTarget ? "" : wait.TargetId,
            Description = "等待当前战斗回应。"
        } : wait with { };
    }

    // The token shows the weapon the enemy fights with: an archer's its first ranged attack, anyone else's the first melee one.
    private static CombatUnit Armed(Campaign c, CombatUnit unit)
    {
        ContentEnemy profile;
        try { profile = BoardCombat.EnemyProfile(c, unit); } catch (GameException) { return unit; }
        var attacks = profile.Stats?.Attacks ?? [];
        var lead = attacks.FirstOrDefault(a => profile.Tactic == "ranged" ? a.Ranged : a.Melee) ?? attacks.FirstOrDefault();
        if (lead is not null) unit.Weapon = lead.Name.Trim().ToLowerInvariant().Replace(' ', '-');
        return unit;
    }

    private static CombatUnit Marked(Campaign c, CombatUnit live, CombatUnit unit, HashSet<string> hidden)
    {
        if (live.Standard is not null) unit.Marks = StandardCombatEngine.Marks(c, live, hidden.Contains);
        return unit;
    }

    private static CombatUnit Reaching(Campaign c, CombatUnit unit)
    {
        if (c.Combat?.Units.FirstOrDefault(x => x.Id == unit.Id) is { } live)
            try { unit.Strike = StandardCombatEngine.Strike(c, live); } catch (GameException) { }
        return unit;
    }

    private static CombatUnit Copy(CombatUnit u, HashSet<string> hidden) => new()
    {
        Id = u.Id,
        Name = u.Name,
        Kind = u.Kind,
        Team = u.Team,
        X = u.X,
        Y = u.Y,
        HitPoints = u.HitPoints,
        MaxHitPoints = u.MaxHitPoints,
        ArmorClass = u.ArmorClass,
        Speed = u.Speed,
        InitiativeRoll = u.InitiativeRoll,
        InitiativeModifier = u.InitiativeModifier,
        Initiative = u.Initiative,
        MovementRemaining = u.MovementRemaining,
        ActionAvailable = u.ActionAvailable,
        BonusActionAvailable = u.BonusActionAvailable,
        ReactionAvailable = u.ReactionAvailable,
        Dodging = u.Dodging,
        Disengaging = u.Disengaging,
        SavageAttackerUsed = u.SavageAttackerUsed,
        SurgeAction = u.SurgeAction,
        Withdrawn = u.Withdrawn,
        RecoveryRestRequired = u.RecoveryRestRequired,
        DroppedWeaponId = u.DroppedWeaponId,
        BoardEntityId = u.BoardEntityId,
        BoardPosition = u.BoardPosition is { } position ? position with { Origin = position.Origin with { } } : null,
        Standard = u.Standard is { } standard ? new()
        {
            DeathSuccesses = standard.DeathSuccesses,
            DeathFailures = standard.DeathFailures,
            Stable = standard.Stable,
            Dead = standard.Dead,
            Yielded = standard.Yielded, // everyone at the table sees who has laid down arms
            ZeroHitPointUnconscious = standard.ZeroHitPointUnconscious,
            TemporaryHitPoints = standard.TemporaryHitPoints,
            Conditions = standard.Conditions.ToArray(),
            DroppedItems = standard.DroppedItems.Select(item => item with { }).ToArray(),
            AttacksRemaining = standard.AttacksRemaining,
            DashesThisTurn = standard.DashesThisTurn,
            ActionSurgeUsed = standard.ActionSurgeUsed,
            SlotSpentTurn = standard.SlotSpentTurn,
            WeaponSwitched = standard.WeaponSwitched,
            BeamsRemaining = standard.BeamsRemaining,
            RageTurnEnds = standard.RageTurnEnds,
            Turn = standard.Turn,
            MasteryEffects = standard.MasteryEffects.Where(e => !hidden.Contains(e.SourceId)).Select(e => e with { }).ToArray(),
            Holds = standard.Holds.Where(h => !hidden.Contains(h.SourceId)).Select(h => h with { Conditions = h.Conditions.ToArray() }).ToArray()
        } : null
    };

    private static CombatEntry Copy(CombatEntry e, bool hostView) => e with
    {
        Audience = hostView ? e.Audience?.ToArray() : null,
        Presentation = e.Presentation is { } presentation ? presentation with
        {
            Units = presentation.Units.Select(u => u with { Conditions = u.Conditions.ToArray(), Marks = u.Marks?.ToArray() }).ToArray()
        } : null,
        Attack = e.Attack is { } attack ? attack with
        {
            Rolls = attack.Rolls.ToArray(),
            DamageRolls = attack.DamageRolls.ToArray(),
            AlternateRolls = attack.AlternateRolls.ToArray(),
            EffectiveDice = attack.EffectiveDice.ToArray()
        } : null,
        Spell = e.Spell is { } spell ? spell with { DamageRolls = spell.DamageRolls.ToArray() } : null,
        Check = e.Check is { } check ? check with { Rolls = check.Rolls.ToArray(), BonusRolls = check.BonusRolls?.ToArray() } : null
    };
}
