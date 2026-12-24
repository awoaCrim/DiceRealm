using System.Text.Json;
using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// What a character spends on its own D20 Test (RollAids), and a bard handing a companion a Bardic Inspiration die.
internal static class RollAidsTests
{
    private static Character Made(string classId) => PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete(classId, "human", "sage")));
    private static Character Set(Character ch, string resource, int current) => ch with
    {
        Resources = ch.Resources.Any(r => r.Name == resource)
            ? ch.Resources.Select(r => r.Name == resource ? r with { Current = current, Maximum = Math.Max(r.Maximum, current) } : r).ToArray()
            : [.. ch.Resources, new(resource, current, current)]
    };
    private static DiceCheck Failed(int d20, int modifier, int dc) => new("wisdom", "Perception", [d20], d20, modifier, d20 + modifier, dc, false, "normal");

    public static Task OfferedAndSettledInOrder()
    {
        var c = StandardCombatTests.Campaign();
        var fighter = Set(Set(Set(Made("fighter"), "Heroic Inspiration", 1), "Luck Points", 1), "Second Wind", 1) with { Level = 2 };
        c.Character = fighter with { Effects = [new(RollAids.BardicEffect + 6, "Bardic Inspiration", c.ElapsedSeconds + 3600)] };
        CharacterEngine.Sync(c);
        string[] Ids(string test, bool dc) => RollAids.Offered(c, c.Character!, test, dc).Select(a => a.Id).ToArray();
        Check.Equal("luck,heroic,bardic,tactical", string.Join(",", Ids("ability", true)));
        // Tactical Mind is for ability checks; with no DC there is no failure to answer.
        Check.Equal("luck,heroic,bardic", string.Join(",", Ids("save", true)));
        Check.Equal("luck,heroic,bardic", string.Join(",", Ids("attack", true)));
        Check.Equal("luck", string.Join(",", Ids("ability", false)));

        // 3+2 fails DC 15; the reroll (6) still fails, the d6 (4) still fails, Tactical Mind's d10 (5) makes 17.
        var rules = new RulesEngine(new StandardMarkTests.Script(6, 4, 5));
        var check = RollAids.Finish(c, "player", Failed(3, 2, 15), [RollAids.Heroic, RollAids.Bardic, RollAids.Tactical], rules);
        Check.True(check.Success && check.Total == 17, check.ToString());
        Check.Equal("6", string.Join(",", check.Rolls)); Check.Equal("3", string.Join(",", check.Rerolled!));
        Check.Equal("4,5", string.Join(",", check.BonusRolls!)); Check.Equal("Bardic Inspiration、Tactical Mind", check.BonusSource);
        var after = c.Character!;
        Check.Equal(0, CharacterEngine.Value(after, "Heroic Inspiration")); Check.Equal(0, CharacterEngine.Value(after, "Second Wind"));
        Check.True(RollAids.HeldDie(c, after) is null, "the Bardic die is spent");
        Check.Equal(1, CharacterEngine.Value(after, "Luck Points"));

        // A success spends nothing; Tactical Mind that still fails keeps Second Wind.
        c.Character = Set(after, "Second Wind", 1) with { Effects = [] };
        var held = RollAids.Finish(c, "player", Failed(10, 2, 15) with { Success = false }, [RollAids.Tactical], new RulesEngine(new StandardMarkTests.Script(1)));
        Check.True(!held.Success && held.Total == 13); Check.Equal(1, CharacterEngine.Value(c.Character!, "Second Wind"));
        var easy = RollAids.Finish(c, "player", Failed(18, 2, 15) with { Success = true }, [RollAids.Tactical], new RulesEngine(new StandardMarkTests.Script(9)));
        Check.True(easy.Success && easy.Total == 20 && easy.BonusRolls is null);

        // With Advantage the lower d20 is rerolled, so the higher one still counts.
        var adv = new DiceCheck("dexterity", "", [4, 9], 9, 1, 10, 12, false, "advantage", TestKind: "save");
        c.Character = Set(c.Character!, "Heroic Inspiration", 1);
        var rerolled = RollAids.Finish(c, "player", adv, [RollAids.Heroic], new RulesEngine(new StandardMarkTests.Script(2)));
        Check.True(rerolled.Selected == 9 && rerolled.Total == 10 && !rerolled.Success && string.Join(",", rerolled.Rolls) == "2,9", rerolled.ToString());

        // An aid that is not on offer is refused before anything is spent.
        try { RollAids.Begin(c, "player", [RollAids.Bardic], RollAids.Offered(c, c.Character!, "ability", true)); throw new Exception("An unheld Bardic die was accepted"); }
        catch (GameException e) { Check.Equal("roll_aid_unavailable", e.Code); }
        Check.True(RollAids.Begin(c, "player", [RollAids.Luck], RollAids.Offered(c, c.Character!, "ability", true))); Check.Equal(0, CharacterEngine.Value(c.Character!, "Luck Points"));
        return Task.CompletedTask;
    }

    // A Luck Point adds Advantage, and cancels against Disadvantage.
    public static Task LuckGivesAdvantage()
    {
        var ch = Made("fighter");
        Check.Equal("advantage", RulesEngine.SheetTestMode(ch, "wisdom", "Perception", false, "normal", extraAdvantage: true).Mode);
        Check.Equal("normal", RulesEngine.SheetTestMode(ch, "wisdom", "Perception", false, "disadvantage", extraAdvantage: true).Mode);
        Check.Equal(("disadvantage", "中毒"), RulesEngine.SheetTestMode(ch with { Conditions = ["Poisoned"] }, "wisdom", "Perception", false, "normal"));
        Check.Equal("normal", RulesEngine.SheetTestMode(ch with { Conditions = ["Poisoned"] }, "wisdom", "Perception", false, "normal", extraAdvantage: true).Mode);
        return Task.CompletedTask;
    }

    public static Task BardHandsACompanionADie()
    {
        var c = StandardCombatTests.Campaign(); c.Character = Made("bard");
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = Made("fighter") with { Name = "Bram" } });
        CharacterEngine.Sync(c);
        int uses = CharacterEngine.Value(c.Character!, "Bardic Inspiration");
        Check.True(uses > 0, "a bard has Bardic Inspiration");
        var give = NaturalActions.Choices(c).Single(a => a.Effect == "inspire");
        Check.True(give.Key == "bardic-inspiration@friend0" && give.Label.Contains("给Bram一颗 d6"), give.Label);
        Check.True(!NaturalActions.Choices(c).Any(a => a.Effect == "inspire" && a.TargetId == ""), "never to oneself");
        long start = c.ElapsedSeconds;
        var done = new CharacterPlayEngine(new RulesEngine(new StandardMarkTests.Script())).Resolve(c, new(Guid.NewGuid().ToString(), c.Version, "execute", give.Key));
        Check.True(done.Summary.Contains("Bram获得一颗 d6 诗人激励骰"), done.Summary);
        Check.Equal(uses - 1, CharacterEngine.Value(c.Character!, "Bardic Inspiration"));
        var bram = c.PartyMembers[0].Character!;
        Check.True(RollAids.HeldDie(c, bram) is { } die && die.ExpiresAtSeconds == start + 3600, "Bram holds the die for an hour");
        Check.True(!NaturalActions.Choices(c).Any(a => a.Effect == "inspire"), "one die at a time");
        Check.True(RollAids.Offered(c, bram, "ability", true).Any(a => a.Id == RollAids.Bardic));
        // An hour on, it is gone.
        CharacterEngine.Advance(c, 3600 - (c.ElapsedSeconds - start));
        Check.True(RollAids.HeldDie(c, c.PartyMembers[0].Character!) is null);
        return Task.CompletedTask;
    }

    // In a fight the seat's choice (Campaign.RollUse) goes to its own first d20 of the confirmed request; a natural 1 still
    // misses whatever is added, and a death save counts its natural results the same way.
    public static Task FightRolls()
    {
        static Campaign Ready(int hp = 12)
        {
            var c = StandardCombatTests.Campaign(hp: hp);
            c.Character = Set(Set(PlayResources.Ensure(c.Character!), "Heroic Inspiration", 1), "Luck Points", 1) with
                { Effects = [new(RollAids.BardicEffect + 6, "Bardic Inspiration", c.ElapsedSeconds + 3600)] };
            return c;
        }
        // A miss (d20 2) rerolled to 18 hits; the Bardic die is not needed.
        var c = Ready(); var combat = new CombatEngine(new SequenceDice(20, 1, 2, 18, 4, 4, 4, 4));
        combat.Resolve(c, "combat.start", ""); StandardCombatTests.E(c).X = 2; StandardCombatTests.E(c).Y = 2;
        Check.Equal("luck,heroic,bardic", string.Join(",", RollAids.Offered(c, c.Character!, StandardCombatEngine.AidedTest(c, new("combat.attack", "guardian"))!.Value.Test, true).Select(a => a.Id)));
        c.RollUse = [RollAids.Heroic, RollAids.Bardic];
        combat.Resolve(c, "combat.attack", "guardian");
        var attack = c.Combat!.Log.Single(e => e.Kind == "attack").Attack!;
        Check.True(attack.Hit && attack.Selected == 18 && attack.Rolls.SequenceEqual([18]), JsonSerializer.Serialize(attack));
        Check.True(c.Combat.Log.Any(e => e.Kind == "heroic_inspiration" && e.Text.Contains("2 → 18")));
        Check.Equal(0, CharacterEngine.Value(c.Character!, "Heroic Inspiration"));
        Check.True(RollAids.HeldDie(c, c.Character!) is not null && c.RollUse.Length == 0, "the die stays; the choice is used up");

        // A natural 1 misses: the Bardic die is kept. With Luck the attack has Advantage (1 and 1).
        c = Ready(); combat = new CombatEngine(new SequenceDice(20, 1, 1, 1, 4, 4, 4, 4));
        combat.Resolve(c, "combat.start", ""); StandardCombatTests.E(c).X = 2; StandardCombatTests.E(c).Y = 2;
        c.RollUse = [RollAids.Luck, RollAids.Bardic];
        combat.Resolve(c, "combat.attack", "guardian");
        attack = c.Combat!.Log.Single(e => e.Kind == "attack").Attack!;
        Check.True(!attack.Hit && attack.Mode == "advantage" && attack.BonusRolls is null, JsonSerializer.Serialize(attack));
        Check.True(RollAids.HeldDie(c, c.Character!) is not null);

        // At 0 HP, a failed death save (3) rerolled to 12 succeeds.
        c = Ready(hp: 1); combat = new CombatEngine(new SequenceDice(20, 1, 15, 4, 3, 12));
        combat.Resolve(c, "combat.start", ""); combat.Resolve(c, "combat.end_turn", "");
        Check.Equal(0, c.Character!.HitPoints);
        c.RollUse = [RollAids.Heroic];
        combat.Resolve(c, "combat.death_save", "");
        var save = c.Combat!.Log.Last(e => e.Kind == "death_save").Check!;
        Check.True(save.Success && save.Selected == 12 && save.Rerolled!.SequenceEqual([3]), JsonSerializer.Serialize(save));
        Check.Equal(1, StandardCombatTests.P(c).Standard!.DeathSuccesses);

        // An opportunity attack (a reaction) is the seat's own attack roll too: a 2 rerolled to 18 hits.
        c = StandardCombatTests.Campaign("withdraw");
        c.Character = Set(PlayResources.Ensure(c.Character!), "Heroic Inspiration", 1);
        combat = new CombatEngine(new SequenceDice(20, 1, 2, 18, 4, 4, 4, 4));
        combat.Resolve(c, "combat.start", ""); combat.Resolve(c, "combat.end_turn", "");
        Check.Equal("attack", StandardCombatEngine.AidedTest(c, new("combat.react", "attack"))?.Test);
        Check.True(StandardCombatEngine.AidedTest(c, new("combat.react", "pass")) is null);
        c.RollUse = [RollAids.Heroic];
        combat.Resolve(c, "combat.react", "attack");
        Check.True(c.Combat!.Log.Any(e => e.Kind == "heroic_inspiration" && e.Text.Contains("2 → 18")));
        Check.Equal(0, CharacterEngine.Value(c.Character!, "Heroic Inspiration"));
        return Task.CompletedTask;
    }

    // Outside a fight the same choice reaches a death save, the host's requested check and an authored action's check.
    public static Task OtherRolls()
    {
        static Character Aided(Character ch, long now) => Set(Set(PlayResources.Ensure(ch), "Heroic Inspiration", 1), "Luck Points", 1) with
            { Effects = [new(RollAids.BardicEffect + 6, "Bardic Inspiration", now + 3600)] };
        // Death save: a 3 rerolled to 12 succeeds; a natural 1 keeps the Bardic die and counts two failures.
        var c = StandardCombatTests.Campaign();
        c.Character = Aided(SpellCardTests.Caster("fighter", [], []), c.ElapsedSeconds) with { HitPoints = 0, Conditions = ["Unconscious", "Prone"], Dying = new(0, 0, false) };
        CharacterEngine.Sync(c);
        var dying = new PendingRoll { Id = "d", ActorId = "player", Label = "", Description = "", Intent = new("character.death_save", "") };
        Check.Equal("luck,heroic,bardic", string.Join(",", RollAids.ForRoll(c, dying).Select(a => a.Id)));
        c.RollUse = [RollAids.Heroic];
        var saved = new CharacterEngine(new SequenceDice(3, 12)).Resolve(c, "character.death_save", "");
        Check.True(saved.Check!.Success && saved.Check.Rerolled!.SequenceEqual([3]), JsonSerializer.Serialize(saved.Check));
        Check.Equal(new DeathSaves(1, 0, false), c.Character!.Dying); Check.Equal(0, c.RollUse.Length);
        c.RollUse = [RollAids.Bardic];
        new CharacterEngine(new SequenceDice(1)).Resolve(c, "character.death_save", "");
        Check.Equal(new DeathSaves(1, 2, false), c.Character!.Dying); Check.True(RollAids.HeldDie(c, c.Character!) is not null);

        // The host's check: the player rolls it with a Luck Point (Advantage) and the Bardic die.
        var rulings = new RulingEngine(new RulesEngine(new SequenceDice(2, 3, 5)));
        c = TestContent.Campaign("harbor", "Rulings");
        c.Character = Aided(CharacterEngine.Create("Arden", CharacterEngine.Fighter), c.ElapsedSeconds);
        string id = Guid.NewGuid().ToString(); c.PendingRulings.Add(new(id, "撬开锁住的箱子", "pending", "unsupported", "player", "harbor"));
        rulings.Resolve(c, new ResolveRulingRequest(Guid.NewGuid().ToString(), 1, id, "check", "箱锁生锈", "XPHB / Ability Checks", "dexterity", "", 25, "normal"), requestRoll: true);
        var roll = c.PendingRolls.Single();
        Check.Equal("luck,heroic,bardic", string.Join(",", RollAids.ForRoll(c, roll).Select(a => a.Id)));
        c.RollUse = [RollAids.Luck, RollAids.Bardic];
        var check = rulings.CompleteRoll(c, roll).Check!;
        Check.True(check.Mode == "advantage" && check.Selected == 3 && check.BonusRolls!.SequenceEqual([5]) && !check.Success, JsonSerializer.Serialize(check));
        Check.True(RollAids.HeldDie(c, c.Character!) is null && c.RollUse.Length == 0);

        // An authored action's check: a failed 2 is rerolled.
        c = NaturalActionTests.StoryFixture();
        c.Character = Aided(c.Character!, c.ElapsedSeconds); CharacterEngine.Sync(c);
        c.RollUse = [RollAids.Heroic];
        var done = ContentRuntime.Resolve(c, "script.settle", "clue", new RulesEngine(new SequenceDice(2, 19)));
        Check.True(done.Check!.Success && done.Check.Rerolled!.SequenceEqual([2]), JsonSerializer.Serialize(done.Check));
        Check.True(c.Facts.Contains("known-path"));
        return Task.CompletedTask;
    }

    // In a fight a bard hands a die to an ally within 60 feet as a bonus action.
    public static Task BardInspiresInAFight()
    {
        var c = StandardCombatTests.Campaign(); c.Character = Made("bard");
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = Made("fighter") with { Name = "Bram" } });
        CharacterEngine.Sync(c);
        int uses = CharacterEngine.Value(c.Character!, "Bardic Inspiration");
        var combat = new CombatEngine(new SequenceDice(20, 2, 1)); combat.Resolve(c, "combat.start", "");
        var give = Adventure.Choices(c).Single(a => a.Kind == "combat.inspire");
        Check.True(give.Target == "friend0" && give.Details!.Cost.Contains("附赠"), give.Details!.Cost);
        combat.Resolve(c, "combat.inspire", "friend0");
        Check.Equal(uses - 1, CharacterEngine.Value(c.Character!, "Bardic Inspiration"));
        Check.True(RollAids.HeldDie(c, c.PartyMembers[0].Character!) is { } die && die.Id == RollAids.BardicEffect + 6);
        Check.True(!StandardCombatTests.P(c).BonusActionAvailable && !Adventure.Choices(c).Any(a => a.Kind == "combat.inspire"));
        Check.True(c.Combat!.Log.Any(e => e.Kind == "combat.inspire" && e.Text.Contains("Bram获得一颗 d6")));
        return Task.CompletedTask;
    }
}
