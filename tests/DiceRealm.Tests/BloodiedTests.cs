using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// What happens at half Hit Points: a jelly splits, a gnoll rampages, a swarm bites less, and Preserve Life heals back up to it.
internal static class BloodiedTests
{
    // d20s come from the script in order, then 12; every other die rolls 1.
    private sealed class Script(params int[] d20) : IDice
    {
        private readonly Queue<int> next = new(d20);
        public int Roll(int sides) => sides == 20 ? next.Count > 0 ? next.Dequeue() : 12 : 1;
    }
    private static readonly MonsterAttack Slam = new("Slam", "拍击", true, false, 4, 5, 0, 0, [new(1, 6, 0, "Acid")], [], null);
    private static MonsterStats Beast(MonsterFeatures f, string size = "M", MonsterAttack? attack = null) =>
        MonsterStatsTests.Raider() with { Size = [size], ArmorClass = 5, Attacks = [attack ?? Slam], SaveActions = [], Multiattack = null, Features = f };
    private static (Campaign C, CombatEngine Engine) Fight(MonsterStats stats, IDice dice)
    {
        var c = StandardCombatTests.Campaign(); c.Character = c.Character.Required() with { HitPoints = c.Character.Required().MaxHitPoints };
        c.Adventure = StandardAreaTests.WithEnemies(StandardMonsters.FromStats("guardian", "怪物", 2, 2, "monster:xmm:beast", stats, "engage"));
        ContentValidator.Validate(c.Adventure);
        var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        return (c, engine);
    }
    private static string Log(Campaign c) => string.Join("\n", c.Combat!.Log.Select(e => $"[{e.Kind}] {e.Text}"));

    public static Task AJellySplits()
    {
        var jelly = TestMonsters.Plain with { Split = new(["L", "M"], 10, ["Lightning"]) };
        var (c, engine) = Fight(Beast(jelly, "L") with { HitPoints = 40 }, new Script(20, 1));
        var e = StandardCombatTests.E(c); int max = e.MaxHitPoints; e.HitPoints = max / 2 + 1;
        engine.Resolve(c, "combat.attack", "guardian");
        Check.True(c.Combat!.Log.Any(x => x.Kind == "damage" && x.Presentation!.Text.Contains("浴血")), Log(c));
        var halves = c.Combat.Units.Where(u => u.Team == "enemy").ToArray(); int share = halves[0].HitPoints;
        Check.True(halves.Length == 2 && halves.All(u => u.HitPoints == share && u.MaxHitPoints == share && u.Standard!.Half!.Size == "M" && !u.ReactionAvailable), Log(c));
        Check.True(share * 2 is var sum && sum <= max / 2 && c.Combat.TurnOrder.ToList().IndexOf(halves[1].Id) == c.Combat.TurnOrder.ToList().IndexOf("guardian") + 1);
        Check.Equal("M", BoardCombat.EnemyProfile(c, halves[1]).Stats!.Size[0]);
        StandardCombatEngine.ValidateState(c);
        // Both take their turns; both have to fall.
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(halves.All(u => c.Combat.Log.Any(x => x.ActorId == u.Id && x.Kind is "attack" or "combat.move")), Log(c));
        StandardCombatEngine.ValidateState(c);
        foreach (var u in halves) { var now = c.Combat.Units.Single(x => x.Id == u.Id); now.HitPoints = 1; }
        for (int i = 0; i < 12 && c.Combat.Status == "active"; i++)
        {
            var hit = Adventure.Choices(c).FirstOrDefault(a => a.Kind == "combat.attack") ?? Adventure.Choices(c).First(a => a.Kind is "combat.death_save" or "combat.end_turn");
            engine.Resolve(c, hit.Kind, hit.Target);
        }
        Check.True(c.Combat.Status == "victory", Log(c));
        return Task.CompletedTask;
    }

    public static Task TheHalvesRejoinWhenThePartyLeaves()
    {
        var jelly = TestMonsters.Plain with { Split = new(["L", "M"], 10, ["Lightning"]) };
        var (c, engine) = Fight(Beast(jelly, "L") with { HitPoints = 40 }, new Script(20, 1));
        var e = StandardCombatTests.E(c); int max = e.MaxHitPoints; e.HitPoints = max / 2 + 1;
        engine.Resolve(c, "combat.attack", "guardian");
        int left = c.Combat!.Units.Where(u => u.Team == "enemy").Sum(u => u.HitPoints);
        StandardCombatTests.P(c).X = 0; c.Combat.Units.Where(u => u.Team == "enemy").ToList().ForEach(u => u.ReactionAvailable = false);
        engine.Resolve(c, "combat.retreat", "");
        Check.Equal("retreated", c.Combat.Status);
        var whole = c.Combat.Units.Single(u => u.Team == "enemy");
        Check.True(whole.Id == "guardian" && whole.HitPoints == left && whole.MaxHitPoints == max && whole.Standard!.Half is null, Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    public static Task AGnollRampages()
    {
        var gnoll = TestMonsters.Plain with { Rampage = new("Rampage", "狂暴追击", 1, "Slam") };
        var (c, engine) = Fight(Beast(gnoll), new Script(20, 1, 19, 19, 19, 19));
        var p = StandardCombatTests.P(c); c.Character = c.Character!with { HitPoints = p.MaxHitPoints / 2 }; p.HitPoints = p.MaxHitPoints / 2;
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Count(x => x.Kind == "attack" && x.ActorId == "guardian") == 2 && c.Combat.Log.Any(x => x.Text.Contains("狂暴追击")), Log(c));
        StandardCombatEngine.ValidateState(c);
        // Once a day.
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat.Log.Count(x => x.Kind == "attack" && x.ActorId == "guardian") == 3, Log(c));
        return Task.CompletedTask;
    }

    public static Task ABloodiedSwarmBitesLess()
    {
        var bites = Slam with { Damage = [new(2, 4, 0, "Piercing")], Bloodied = new(false, new(1, 4, 0, "Piercing")) };
        var (c, engine) = Fight(Beast(TestMonsters.Plain with { Advantage = ["bloodied-saves"] }, attack: bites), new Script(20, 1, 19, 19, 19, 19));
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal(2, c.Combat!.Log.Last(x => x.Kind == "attack" && x.ActorId == "guardian").Attack!.Damage);
        StandardCombatTests.E(c).HitPoints = StandardCombatTests.E(c).MaxHitPoints / 2;
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal(1, c.Combat.Log.Last(x => x.Kind == "attack" && x.ActorId == "guardian").Attack!.Damage);
        return Task.CompletedTask;
    }

    // A level 3 Life Cleric: 15 Hit Points for the Bloodied within 30 feet, none above half; the one picked comes first.
    public static Task PreserveLife()
    {
        var cleric = AdvancementTests.Level(AdvancementTests.Level(SpellCardTests.Caster("cleric", ["healing-word"], []), "cleric"), "cleric", "cleric:life");
        Check.Equal(3, cleric.Level);
        Check.True(ChannelDivinity.Preserved(15, "b", [("a", 0, 20), ("b", 4, 20), ("c", 12, 20)]) is [("b", 6), ("a", 9)], "the rest goes on to the others");
        var c = StandardCombatTests.Campaign(); c.Character = cleric with { HitPoints = 3 };
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = CharacterEngine.Create("Bram", CharacterEngine.Fighter) with { HitPoints = 2 } });
        CharacterEngine.Sync(c);
        int half = cleric.MaxHitPoints / 2, friendHalf = c.PartyMembers[0].Character!.MaxHitPoints / 2;
        // Outside a fight.
        var calm = NaturalActions.Choices(c).Single(a => a.Key == "preserve-life@friend0");
        Check.True(calm.Note.StartsWith("Bram恢复" + (friendHalf - 2), StringComparison.Ordinal), calm.Note);
        var before = c.Character; int uses = CharacterEngine.Value(before!, ChannelDivinity.Cleric);
        new CharacterPlayEngine(new RulesEngine(new SequenceDice())).Resolve(c, new(Guid.NewGuid().ToString(), c.Version, "execute", calm.Key));
        Check.True(c.PartyMembers[0].Character!.HitPoints == friendHalf && c.Character!.HitPoints == Math.Min(half, 3 + 15 - (friendHalf - 2)) && CharacterEngine.Value(c.Character, ChannelDivinity.Cleric) == uses - 1);
        Check.True(!NaturalActions.Choices(c).Any(a => a.Key == "preserve-life@friend0"), "at half, no longer");
        // In one, a friend who has fallen gets up again.
        c = StandardCombatTests.Campaign(); c.Character = cleric with { HitPoints = cleric.MaxHitPoints };
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = CharacterEngine.Create("Bram", CharacterEngine.Fighter) with { HitPoints = 6 } });
        CharacterEngine.Sync(c);
        var engine = new CombatEngine(new SequenceDice(20, 5, 1)); engine.Resolve(c, "combat.start", "");
        var friend = c.Combat!.Units.Single(u => u.Id == "friend0"); friend.HitPoints = 1;
        c.PartyMembers[0].Character = c.PartyMembers[0].Character! with { HitPoints = 1 };
        // What a healing spell offers is what it rolls: Disciple of Life's 2 + the slot's level is in it.
        var word = Adventure.Choices(c).First(a => a.Kind == "combat.cast" && a.Label.StartsWith("Healing Word / Bram", StringComparison.Ordinal));
        Check.True(word.Details!.Note.Contains($"恢复2d4+{CharacterEngine.Ability(cleric, "wisdom") + 3}HP"), word.Details.Note);
        engine.Resolve(c, "combat.channel", "preserve-life/friend0");
        Check.True(friend.HitPoints == friendHalf && !StandardCombatTests.P(c).ActionAvailable, Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
}
