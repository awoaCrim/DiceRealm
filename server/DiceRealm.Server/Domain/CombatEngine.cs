namespace DiceRealm.Server.Domain;

// The entry for system actions: combat goes to the standard 2024 engine, the rest to CharacterEngine.
// Every encounter runs in standard-2024 mode; there is no other combat implementation.
public sealed class CombatEngine(IDice dice)
{
    public static readonly string[] Kinds = ["combat.start", "combat.move", "combat.attack", "combat.dodge",
        "combat.dash", "combat.disengage", "combat.cast", "combat.action_surge", "combat.haste", "combat.second_wind", "combat.end_turn", "combat.retreat", "rest.short", "rest.recover",
        "combat.react", "combat.death_save", "combat.stabilize", "combat.search", "combat.pick_up", "combat.concentration_save", "combat.concentration_end", "combat.quick_dash", "combat.area_save", "combat.missile_allocate", "combat.missile_cast", "combat.switch", "combat.cover", .. StandardCombatEngine.FeatureKinds];
    public Resolution Flee(Campaign c, string unitId, string? to, string reason) => new StandardCombatEngine(dice).Flee(c, unitId, to, reason);
    public Resolution Yield(Campaign c, string unitId, string reason) => new StandardCombatEngine(dice).Yield(c, unitId, reason);
    public Resolution Condition(Campaign c, CombatConditionRequest request) => new StandardCombatEngine(dice).Condition(c, request);
    public Resolution Truce(Campaign c, string reason) => new StandardCombatEngine(dice).Truce(c, reason);
    public static bool InCombat(Campaign c) => c.Combat?.Status == "active";
    public static bool Restricted(Campaign c) => InCombat(c) || c.ActingCharacter.Conditions.Contains("Unconscious") || c.ActingCharacter.Conditions.Contains("Prone");
    private static bool Blocked(CombatState b, int x, int y) => x < 0 || y < 0 || x >= b.Width || y >= b.Height || b.Cells.Any(t => t.X == x && t.Y == y && t.Terrain == "blocked");
    public static bool Adjacent(CombatState b, int x, int y, int nx, int ny)
    {
        if (Math.Max(Math.Abs(nx - x), Math.Abs(ny - y)) != 1 || Blocked(b, nx, ny)) return false;
        // A diagonal cannot cross a blocked corner. This arena has no cover or unseen combatants.
        return nx == x || ny == y || (!Blocked(b, nx, y) && !Blocked(b, x, ny));
    }
    // Entangle's vines make their square difficult terrain while the spell lasts.
    public static int StepCost(CombatState b, int x, int y) => b.Cells.Any(t => t.X == x && t.Y == y && t.Terrain == "difficult") ||
        b.Standard?.Zones.Any(z => SpellCards.Get(z.SpellId).Terrain && z.Cells.Any(xy => xy[0] == x && xy[1] == y)) == true ? 10 : 5;
    public static ActionChoice[] Choices(Campaign c)
    {
        if (InCombat(c)) return StandardCombatEngine.Choices(c);
        var choices = new List<ActionChoice>();
        choices.AddRange(CharacterEngine.Choices(c));
        if (StandardCombatEngine.IsStandard(c)) choices.AddRange(StandardCombatEngine.Choices(c));
        if (!c.ActingCharacter.Conditions.Contains("Prone") && !c.ActingCharacter.Conditions.Contains("Unconscious") &&
            ContentRuntime.AvailableEncounter(c) is { } encounter && CharacterReviews.CanAct(c) && StandardCombatEngine.CanStart(c))
            choices.Add(new("combat.start", "", encounter.StartLabel));
        return choices.ToArray();
    }
    public Resolution Resolve(Campaign c, string kind, string target)
    {
        if (!Choices(c).Any(a => a.Kind == kind && a.Target == target) &&
            !(kind == "combat.move" && StandardCombatEngine.IsStandard(c) && StandardCombatEngine.FarMoves(c).Any(a => a.Target == target)))
            throw new GameException("action_unavailable", "当前回合、距离或资源不允许此行动。", 409);
        if (StandardCombatEngine.Uses(c, kind)) return new StandardCombatEngine(dice).Resolve(c, kind, target);
        if (CharacterEngine.Kinds.Contains(kind)) return new CharacterEngine(dice).Resolve(c, kind, target);
        throw new GameException("action_unavailable", "当前回合、距离或资源不允许此行动。", 409);
    }
}
