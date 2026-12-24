using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// Evasion (Rogue and Monk 7): a DEX save for half damage takes none on a success and half on a failure, in a fight and out of it.
internal static class EvasionTests
{
    internal static Character Rogue(int level = 7)
    {
        var c = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("rogue", "dwarf", "farmer")));
        for (int n = 2; n <= level; n++) c = AdvancementTests.Level(c, subclass: n == 3 ? "rogue:thief" : "");
        return c;
    }
    private static DiceCheck Dex(bool success) => new("dexterity", "", [success ? 18 : 2], success ? 18 : 2, 0, success ? 18 : 2, 12, success, "normal", TestKind: "save");

    public static Task TrapsOutsideAFight()
    {
        var harm = new SceneHarm(new RuleDamage(2, 10, 0, "Fire"), true, [], 0, 0);
        foreach (var (level, success, lost) in new[] { (7, true, 0), (7, false, 5), (6, true, 5), (6, false, 10) })
        {
            var c = StandardCombatTests.Campaign(); c.Character = Rogue(level); CharacterEngine.Sync(c);
            int hp = c.Character!.HitPoints;
            // The two d10s roll 6 and 4.
            string told = ExplorationHarm.Apply(c, c.ActingActorId, harm, Dex(success), new RulesEngine(new SequenceDice(6, 4)));
            Check.Equal(hp - lost, c.Character!.HitPoints);
            if (level == 7 && success) Check.True(told.Contains("Evasion"), told);
        }
        // Not when Incapacitated, and not on another save.
        var stunned = StandardCombatTests.Campaign(); stunned.Character = Rogue() with { Conditions = ["Incapacitated"] }; CharacterEngine.Sync(stunned);
        Check.True(!RulesEngine.Evasion(stunned.Character!) && RulesEngine.Evasion(Rogue()));
        var other = StandardCombatTests.Campaign(); other.Character = Rogue(); CharacterEngine.Sync(other); int full = other.Character!.HitPoints;
        ExplorationHarm.Apply(other, other.ActingActorId, harm, Dex(true) with { Ability = "constitution" }, new RulesEngine(new SequenceDice(6, 4)));
        Check.Equal(full - 5, other.Character!.HitPoints);
        return Task.CompletedTask;
    }
}
