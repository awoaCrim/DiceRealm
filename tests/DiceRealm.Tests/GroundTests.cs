using DiceRealm.Server.Domain;
using static DiceRealm.Tests.StandardCombatTests;

namespace DiceRealm.Tests;

// The ground of a fight as something to use: fire, an edge, a stack to bring down.
internal static class GroundTests
{
    // The hero at (1,2) acts first; the enemy at (2,2) has 50 HP and saves at +0.
    private static Campaign Fight(string terrain, int x, int y, out CombatEngine engine, params int[] rolls)
    {
        var c = Campaign(); c.Character = StandardFeatureTests.Holding(StandardFeatureTests.Hero("fighter"), "longsword");
        c.Adventure = StandardAreaTests.WithEnemies(new ContentEnemy("guardian", "标准遭遇夹具", 2, 2, 50, 12, 20, AttackBonus: 3, DamageBonus: 1, SavingThrows: StandardAreaTests.Saves()));
        CharacterEngine.Sync(c); engine = new(new SequenceDice([20, 1, .. rolls])); engine.Resolve(c, "combat.start", "");
        c.Combat!.Cells = [.. c.Combat.Cells.Where(s => (s.X, s.Y) != (x, y)), new(x, y, terrain)];
        return c;
    }
    private static ActionChoice? Offered(Campaign c, string kind, string target) => Adventure.Choices(c).FirstOrDefault(a => a.Kind == kind && a.Target == target);

    public static Task FireAndEdge()
    {
        // Pushed into a fire: the shove says so beforehand, and the fire burns.
        var c = Fight("fire", 3, 2, out var engine, 1, 7);
        Check.True(Offered(c, "combat.shove", "push/guardian")!.Label.StartsWith("推进火里", StringComparison.Ordinal));
        engine.Resolve(c, "combat.shove", "push/guardian");
        Check.Equal(3, E(c).X); Check.Equal(43, E(c).HitPoints); Check.True(c.Combat!.Log.Any(e => e.Kind == "ground_fire")); StandardCombatEngine.ValidateState(c);
        // Over the edge: the fall hurts, and it lies at the brink where it stood.
        c = Fight("gap", 3, 2, out engine, 1, 4, 5);
        Check.True(Offered(c, "combat.shove", "push/guardian")!.Label.StartsWith("推下边缘", StringComparison.Ordinal));
        engine.Resolve(c, "combat.shove", "push/guardian");
        Check.Equal(2, E(c).X); Check.Equal(41, E(c).HitPoints); Check.True(E(c).Standard!.Conditions.Contains("Prone")); StandardCombatEngine.ValidateState(c);
        // A save that holds: nothing moves, nothing burns.
        c = Fight("fire", 3, 2, out engine, 20);
        engine.Resolve(c, "combat.shove", "push/guardian"); Check.Equal(2, E(c).X); Check.Equal(50, E(c).HitPoints);
        // Walking: a step into fire says what it costs, a longer walk goes round it, and stepping in burns.
        c = Fight("fire", 1, 3, out engine, 4);
        Check.True(Offered(c, "combat.move", "1,3")!.Details!.Note.Contains("火", StringComparison.Ordinal)); Check.True(!StandardCombatEngine.SafeMove(c, "1,3"));
        Check.True(StandardCombatEngine.FarMoves(c).Where(m => m.Target != "1,3").All(m => m.Path!.All(s => (s[0], s[1]) != (1, 3))));
        int hp = P(c).HitPoints; engine.Resolve(c, "combat.move", "1,3"); Check.Equal(hp - 4, P(c).HitPoints); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Cut off from everyone, a foe with a bow shoots and one without comes as near as it can; neither stands idle.
    public static Task CutOffFoesStillAct()
    {
        foreach (bool bow in new[] { true, false })
        {
            var c = Campaign(); c.Character = StandardFeatureTests.Holding(StandardFeatureTests.Hero("fighter"), "longsword");
            c.Adventure = StandardAreaTests.WithEnemies(bow ? TestMonsters.Enemy("monster:xmm:goblin-warrior", "地精", 5, 2)
                : new ContentEnemy("guardian", "标准遭遇夹具", 5, 2, 50, 12, 20, AttackBonus: 3, DamageBonus: 1, SavingThrows: StandardAreaTests.Saves()));
            CharacterEngine.Sync(c); var engine = new CombatEngine(new SequenceDice(20, 1, 1, 1, 1)); engine.Resolve(c, "combat.start", "");
            P(c).X = 0; P(c).Y = 2; E(c).X = 5; E(c).Y = 2;
            (int X, int Y)[] moat = [(0, 1), (1, 1), (1, 2), (1, 3), (0, 3)];
            c.Combat!.Cells = [.. c.Combat.Cells.Where(s => !moat.Contains((s.X, s.Y))), .. moat.Select(s => new BattleCell(s.X, s.Y, "gap"))];
            engine.Resolve(c, "combat.end_turn", "");
            string log = string.Join("\n", c.Combat.Log.Select(e => e.Text));
            if (bow) Check.True(c.Combat.Log.Any(e => e.Kind == "attack" && e.ActorId == "guardian" && e.Text.Contains("射击")), log);
            else Check.True(E(c).X == 2 && c.Combat.Log.Any(e => e.Kind == "combat.move" && e.ActorId == "guardian"), log);
            StandardCombatEngine.ValidateState(c);
        }
        return Task.CompletedTask;
    }
    public static Task Topple()
    {
        // The stack at (2,3) comes down on whoever is behind it, seen from the hero.
        var c = Fight("topple", 2, 3, out var engine, 8, 1); E(c).X = 3; E(c).Y = 3;
        var choice = Offered(c, "combat.topple", "2,3"); Check.True(choice is { Aim: "guardian" }); Check.True(CombatGeometry.Obstacle(c.Combat!, 2, 3));
        engine.Resolve(c, "combat.topple", "2,3");
        Check.Equal(42, E(c).HitPoints); Check.True(E(c).Standard!.Conditions.Contains("Prone") && !P(c).ActionAvailable);
        Check.Equal("difficult", c.Combat!.Cells.Single(s => (s.X, s.Y) == (2, 3)).Terrain); StandardCombatEngine.ValidateState(c);
        // Half and on its feet with a save; once down it is no longer offered, and it never is with nobody behind it.
        c = Fight("topple", 2, 3, out engine, 9, 20); E(c).X = 3; E(c).Y = 3;
        engine.Resolve(c, "combat.topple", "2,3"); Check.Equal(46, E(c).HitPoints); Check.True(!E(c).Standard!.Conditions.Contains("Prone"));
        Check.True(Offered(Fight("topple", 0, 3, out _), "combat.topple", "0,3") is null);
        return Task.CompletedTask;
    }
}
