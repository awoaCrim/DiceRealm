using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

internal static class ExperienceAwardTests
{
    private static Campaign Party(Campaign c)
    {
        c.Character = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("fighter", "dwarf", "farmer")));
        c.PartyMembers.Add(new() { Id = "guest", TokenHash = "fixture", Character = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("wizard", "dwarf", "farmer"))) });
        return c;
    }
    private static ContentCondition Has(params string[] facts) => new() { All = facts };
    private static int Xp(Campaign c, string actor) => AdvancementOpportunities.Experience(c, actor);

    // A written award comes the moment its condition holds, once, to the living: split, or each their own.
    public static Task WrittenAwardsComeOnceWhenEarned()
    {
        var c = Party(TestContent.Campaign("harbor")); string self = c.ActingActorId;
        c.Adventure = c.Adventure! with { Experience = [
            new("found", "找到窝点", 75, Has("foes-beaten", "visited:causeway"), Each: true),
            new("foes", "击败看守", 301, Has("foes-beaten")) { About = [] }] };
        ContentValidator.Validate(c.Adventure);
        Check.Equal(0, ExperienceAwards.Settle(c).Length);

        c.Facts.Add("foes-beaten");
        var told = ExperienceAwards.Settle(c, new("resolved", "investigate", "看守倒下了。", null, []));
        Check.Equal(150, Xp(c, self)); Check.Equal(150, Xp(c, "guest"));
        Check.Equal("看守倒下了。", told.Summary); Check.Equal("击败看守：每人获得 150 经验值。", told.Awards!.Single());
        Check.True(told.Changes.Contains("growth-opportunity:guest"));
        Check.Equal(0, ExperienceAwards.Settle(c).Length);

        c.VisitedScenes.Add("causeway"); Check.Equal(1, ExperienceAwards.Settle(c).Length);
        Check.Equal(225, Xp(c, self)); Check.Equal(225, Xp(c, "guest"));
        // Taking the fact back and earning it again pays nothing more.
        c.Facts.Remove("foes-beaten"); ExperienceAwards.Settle(c); c.Facts.Add("foes-beaten");
        Check.Equal(0, ExperienceAwards.Settle(c).Length); Check.Equal(225, Xp(c, self));

        void Reject(ContentExperience e) => Check.Throws<GameException>(() => ContentValidator.Validate(c.Adventure! with { Experience = [e] }));
        Reject(new("free", "白给", 50, new())); Reject(new("none", "没有", 0, Has("x"))); Reject(new("far", "远方", 50, Has("visited:nowhere")));
        return Task.CompletedTask;
    }
    // A climb that fails badly is a fall the server settles; a near miss only stays where it was.
    public static Task ABadFailureFalls()
    {
        Campaign Climb()
        {
            var c = Party(TestContent.Campaign("harbor"));
            c.Adventure = c.Adventure! with { Scenes = c.Adventure.Scenes.Select(s => s.Id != "harbor" ? s : s with { Actions = [new() { Id = "climb", Kind = "script.climb", Target = "wall",
                Label = "攀爬", Repeatable = true, Check = new("strength", "Athletics", 15, new(5, 20)), Success = new("你爬了上去。", []), Failure = new("你没能攀上去。", []) }] }).ToArray() };
            ContentValidator.Validate(c.Adventure); return c;
        }
        var c = Climb(); int before = c.Character.Required().HitPoints;
        var fell = ContentRuntime.Resolve(c, "script.climb", "wall", new RulesEngine(new SequenceDice(2, 3, 4)));
        Check.True(fell.Summary.StartsWith("你没能攀上去。 坠落20尺："), fell.Summary); Check.Equal(before - 7, c.Character.Required().HitPoints);
        Check.True(c.Character.Required().Conditions.Contains("Prone"));
        var near = Climb(); int modifier = new RulesEngine(new SequenceDice(1)).AbilityCheck(near.Character.Required(), "strength", "Athletics", 15).Modifier;
        var held = ContentRuntime.Resolve(near, "script.climb", "wall", new RulesEngine(new SequenceDice(14 - modifier)));
        Check.Equal("你没能攀上去。", held.Summary); Check.Equal(before, near.Character.Required().HitPoints);
        return Task.CompletedTask;
    }
    // A fight won and an encounter talked down are worth the same; a table, where there is one, is the whole word on written ones.
    public static Task EncountersPayWithoutTheHost()
    {
        static Campaign Fight(ContentExperience[]? table)
        {
            var c = StandardCombatTests.Campaign();
            c.Character = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("fighter", "dwarf", "farmer")));
            c.Adventure = c.Adventure! with { Experience = table, Scenes = c.Adventure.Scenes.Select(s => s.Id != "causeway" ? s : s with { Encounter = s.Encounter! with
                { Enemies = [TestMonsters.Enemy("monster:xmm:goblin-warrior", "看守", s.Encounter.Enemies[0].X, s.Encounter.Enemies[0].Y)] } }).ToArray() };
            return c;
        }
        var c = Fight(null); string self = c.ActingActorId;
        string id = ContentRuntime.AvailableEncounter(c)!.Id;
        var settled = EncounterSettlement.Settle(c, id, "守卫扔下了武器。");
        Check.Equal(50, Xp(c, self)); Check.True(settled.Awards!.Single().Contains("获得 50 经验值"));

        var won = Fight(null); var engine = new CombatEngine(new SequenceDice(20, 1));
        engine.Resolve(won, "combat.start", "");
        var end = engine.Yield(won, "guardian", "被吼声吓住，扔下了武器。");
        Check.Equal("victory", won.Combat!.Status); Check.Equal(50, Xp(won, self)); Check.True(end.Summary.Contains("获得 50 经验值"), end.Summary);

        string fact = won.Adventure!.Scenes.Single(s => s.Id == "causeway").Encounter!.Victory.Effects.First(e => e.Op == "fact").Key;
        var written = Fight([new("guard", "击退看守", 40, Has(fact))]);
        EncounterSettlement.Settle(written, id, "守卫扔下了武器。"); Check.Equal(40, Xp(written, self));
        var silent = Fight([new("other", "别的事", 40, Has("never"))]);
        EncounterSettlement.Settle(silent, id, "守卫扔下了武器。"); Check.Equal(0, Xp(silent, self));
        return Task.CompletedTask;
    }
}
