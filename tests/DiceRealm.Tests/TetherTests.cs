using DiceRealm.Server.Domain;
using static DiceRealm.Tests.StandardCombatTests;

namespace DiceRealm.Tests;

// Foes on a chain: no farther than it lets them, a pull at it each round somebody stands out of reach, and loose for good after the last.
internal static class TetherTests
{
    private static ContentEnemy Wolf(string id, int y, int[] dcs) =>
        new(id, "夹具" + id, 5, y, 50, 12, 40, AttackBonus: 3, DamageBonus: 1, Tactic: "engage", Kind: "夹具", Tether: new("rod", "铁链", 5, dcs));
    private static CombatUnit U(Campaign c, string id) => c.Combat!.Units.Single(u => u.Id == id);
    private static string Log(Campaign c) => string.Join("\n", c.Combat!.Log.Select(e => e.Kind + " " + e.Text));

    public static Task HeldUntilItTearsLoose()
    {
        var c = Campaign(); c.Adventure = StandardAreaTests.WithEnemies(Wolf("a", 1, [15, 10]), Wolf("b", 3, [15, 10])); ContentValidator.Validate(c.Adventure);
        // The hero first; then one pull a round between the two of them: failed, loosened, free.
        var dice = new SequenceDice([20, 2, 1, 5, 18, 12, .. Enumerable.Repeat(3, 60)]); var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", ""); var hero = c.Combat!.Units.Single(u => u.Team == "party"); (hero.X, hero.Y) = (1, 2);
        Check.True(CombatVisibility.Project(c, publicOnly: true)!.Units.Where(u => u.Team == "enemy").All(u => u.Marks!.Any(m => m.Id == "tethered")));
        void Round() { engine.Resolve(c, "combat.end_turn", ""); for (int i = 0; i < 6 && c.Combat!.Standard!.Wait is not null; i++) engine.Resolve(c, "combat.react", "pass"); StandardCombatEngine.ValidateState(c); }
        int Pulls() => c.Combat!.Log.Count(e => e.Kind == "tether");
        Round(); Check.Equal(1, Pulls()); Check.True(U(c, "a").Standard!.Tether!.Dcs.Length == 2 && U(c, "a").X >= 4 && U(c, "b").X >= 4 && hero.HitPoints == hero.MaxHitPoints, Log(c));
        Round(); Check.Equal(2, Pulls()); Check.True(U(c, "b").Standard!.Tether is { Dcs: [10] } && U(c, "b").X >= 4 && hero.HitPoints == hero.MaxHitPoints, Log(c));
        Round(); Check.Equal(3, Pulls()); Check.True(c.Combat!.Units.All(u => u.Standard!.Tether is null), Log(c)); Check.Equal(c.Combat.DefinitionId + "/rod", c.BrokenTethers!.Single());
        Round(); Check.Equal(3, Pulls()); Check.True(c.Combat.Log.Any(e => e.ActorId is "a" or "b" && e.Attack is not null), Log(c));

        // One within reach is bitten, not pulled for; a shove goes as far as the chain does.
        c = Campaign(); c.Adventure = StandardAreaTests.WithEnemies(Wolf("a", 2, [])); dice = new([20, 1, .. Enumerable.Repeat(10, 40)]); engine = new(dice);
        engine.Resolve(c, "combat.start", ""); hero = c.Combat!.Units.Single(u => u.Team == "party"); (hero.X, hero.Y) = (3, 2);
        Round(); Check.True(U(c, "a").X == 4 && Pulls() == 0 && c.Combat.Log.Any(e => e.ActorId == "a" && e.Attack is not null), Log(c));
        Check.True(!CombatGeometry.Steps(c.Combat, U(c, "a")).Any(s => s.X == 3), "the chain ends there");
        return Task.CompletedTask;
    }
}
