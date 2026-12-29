using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// At 0 Hit Points outside a fight: death saves six seconds apart, companions who heal or stabilize, waking after 1d4 hours.
internal static class ExplorationDyingTests
{
    internal static Character Down(Character ch) => ch with { HitPoints = 0, Conditions = ["Unconscious", "Prone"], Dying = new(0, 0, false) };
    private static bool Has(Campaign c, string kind) => Adventure.Choices(c).Any(a => a.Kind == kind);
    private static string Save(Campaign c, params int[] rolls) => new CharacterEngine(new SequenceDice(rolls)).Resolve(c, "character.death_save", "").Summary;

    public static Task SavesUntilStableThenWakes()
    {
        var c = StandardCombatTests.Campaign(); c.Character = Down(SpellCardTests.Caster("fighter", [], [])); CharacterEngine.Sync(c);
        Check.True(Has(c, "character.death_save") && !Has(c, "rest.short") && !Has(c, "character.recover_stable"));
        long start = c.ElapsedSeconds;
        Check.Equal("Test adventurer死亡豁免累计成功1次、失败0次。", Save(c, 10));
        Check.Equal("自然1记两次失败，Test adventurer死亡豁免累计成功1次、失败2次。", Save(c, 1));
        Check.Equal(new DeathSaves(1, 2, false), c.Character!.Dying); Check.Equal(start + 12, c.ElapsedSeconds);
        Save(c, 15); Check.Equal("Test adventurer死亡豁免成功累计3次，伤势稳定，仍昏迷。", Save(c, 12, 3));
        Check.Equal(new DeathSaves(0, 0, true, start + 18 + 3 * 3600), c.Character!.Dying);
        Check.True(!Has(c, "character.death_save") && Has(c, "character.recover_stable"));
        // Time spent on anything counts: an hour's walk is not enough, three are.
        Check.Equal("恢复意识 · 约 3 小时", ExplorationDying.Choices(c).Single().Label); Check.True(ContextualRolls.Describe(c, new("character.recover_stable", "")) is null, "no die for the player: the hours simply pass");
        CharacterEngine.Advance(c, 3600); Check.Equal(0, c.Character!.HitPoints);
        var walked = c.Character; long at = c.ElapsedSeconds; CharacterEngine.Advance(c, 2 * 3600);
        Check.True(c.Character!.HitPoints == 1 && c.Character.Dying is null && !c.Character.Conditions.Contains("Unconscious"));
        c.Character = walked; c.ElapsedSeconds = at;
        // Or the player waits it out.
        new CharacterEngine(new SequenceDice()).Resolve(c, "character.recover_stable", "");
        var woke = c.Character!;
        Check.True(woke.HitPoints == 1 && woke.Dying is null && !woke.Conditions.Contains("Unconscious") && !woke.Conditions.Contains("Prone"));
        Check.Equal(start + 18 + 3 * 3600, c.ElapsedSeconds);
        // A natural 20 wakes at once; three failures kill.
        var lucky = StandardCombatTests.Campaign(); lucky.Character = Down(SpellCardTests.Caster("fighter", [], [])); Save(lucky, 20);
        Check.True(lucky.Character!.HitPoints == 1 && lucky.Character.Dying is null && !lucky.Character.Conditions.Contains("Unconscious"));
        var lost = StandardCombatTests.Campaign(); lost.Character = Down(SpellCardTests.Caster("fighter", [], [])); Save(lost, 5); Save(lost, 1);
        Check.True(GameLifecycle.Dead(lost.Character!) && lost.Character!.Dying is null && !Has(lost, "character.death_save"));
        return Task.CompletedTask;
    }
    public static Task CompanionsStabilizeOrHeal()
    {
        var me = SpellCardTests.Caster("cleric", ["cure-wounds"], ["spare-the-dying"]);
        var c = StandardCombatTests.Campaign(); c.Character = me;
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = Down(SpellCardTests.Caster("fighter", [], []) with { Name = "Bram" }) });
        CharacterEngine.Sync(c);
        Character Bram() => c.PartyMembers[0].Character!;
        string Do(string key, params int[] rolls) =>
            new CharacterPlayEngine(new RulesEngine(new StandardMarkTests.Script(rolls))).Resolve(c, new(Guid.NewGuid().ToString(), c.Version, "execute", key)).Summary;
        var choices = NaturalActions.Choices(c);
        var spare = choices.Single(a => a.Label.StartsWith("Spare the Dying / Bram", StringComparison.Ordinal));
        var aid = choices.Single(a => a.Effect == "stabilize");
        // A failed Medicine check leaves Bram dying; Spare the Dying stabilizes him without a roll.
        Check.Equal($"{me.Name}为Bram急救未成功，Bram仍在濒死。", Do(aid.Key, 2)); Check.Equal(new DeathSaves(0, 0, false), Bram().Dying);
        Do(spare.Key, 3); Check.True(Bram().Dying is { Stable: true, WakesAt: not null });
        Check.True(!NaturalActions.Choices(c).Any(a => a.Effect == "stabilize"));
        // A Medicine check of 10 or more does the same.
        var other = StandardCombatTests.Campaign(); other.Character = me;
        other.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = Down(SpellCardTests.Caster("fighter", [], []) with { Name = "Bram" }) });
        CharacterEngine.Sync(other);
        var steady = new CharacterPlayEngine(new RulesEngine(new StandardMarkTests.Script(18, 3))).Resolve(other,
            new(Guid.NewGuid().ToString(), other.Version, "execute", NaturalActions.Choices(other).Single(a => a.Effect == "stabilize").Key));
        Check.True(steady.Check!.Success && steady.Summary == $"{me.Name}为Bram急救，Bram伤势稳定，仍昏迷。", steady.Summary);
        Check.True(other.PartyMembers[0].Character!.Dying is { Stable: true, WakesAt: not null });
        // A Healer's Kit needs no check, and one of its ten uses goes; the last use goes with the kit.
        var kitted = StandardCombatTests.Campaign(); kitted.Character = me with { Inventory = [.. me.Inventory, new Item("healer-s-kit", "Healer's Kit", 1, false)] };
        kitted.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = Down(SpellCardTests.Caster("fighter", [], []) with { Name = "Bram" }) });
        CharacterEngine.Sync(kitted);
        var bound = new CharacterPlayEngine(new RulesEngine(new StandardMarkTests.Script(3))).Resolve(kitted,
            new(Guid.NewGuid().ToString(), kitted.Version, "execute", NaturalActions.Choices(kitted).Single(a => a.Effect == "stabilize").Key));
        Check.True(bound.Check is null && kitted.PartyMembers[0].Character!.Dying is { Stable: true }); Check.Equal(9, HealersKit.Left(kitted.Character!));
        for (int i = 0; i < 9; i++) kitted.Character = HealersKit.Use(kitted.Character!);
        Check.True(HealersKit.Left(kitted.Character!) == 0 && kitted.Character!.Inventory.All(i => i.Id != "healer-s-kit"));
        // His own potion, out of his own pack, does it too.
        var potion = new Item("healing-draught", "治疗药水", 2, false, Magic: new("恢复 2d4+2 HP。", Potion: new(2, 4, 2)));
        other.PartyMembers[0].Character = other.PartyMembers[0].Character! with { Inventory = [.. other.PartyMembers[0].Character!.Inventory, potion] };
        var feed = NaturalActions.Choices(other).Single(a => a.Effect == "potion"); Check.Equal("取出Bram身上的治疗药水喂下", feed.Label);
        new CharacterPlayEngine(new RulesEngine(new StandardMarkTests.Script(3, 2))).Resolve(other, new(Guid.NewGuid().ToString(), other.Version, "execute", feed.Key));
        var awake = other.PartyMembers[0].Character!;
        Check.True(awake.HitPoints == 7 && !awake.Conditions.Contains("Unconscious") && awake.Inventory.Single(i => i.Id == potion.Id).Quantity == 1);
        Check.True(!NaturalActions.Choices(other).Any(a => a.Effect == "potion"), "Awake, he keeps the rest");
        // Healing brings him back: awake and up again, no more death saves.
        Do(NaturalActions.Choices(c).First(a => a.Label.StartsWith("Cure Wounds / Bram", StringComparison.Ordinal)).Key, 4, 4);
        Check.True(Bram().HitPoints > 0 && Bram().Dying is null && !Bram().Conditions.Contains("Unconscious") && !Bram().Conditions.Contains("Prone"));
        return Task.CompletedTask;
    }
    // A fight breaks out while somebody lies dying: they come into it with the saves they have, as long as another stands.
    public static Task AFightOverTheFallen()
    {
        var c = StandardCombatTests.Campaign();
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = Down(SpellCardTests.Caster("fighter", [], []) with { Name = "Bram" }) with { Dying = new(1, 1, false) } });
        CharacterEngine.Sync(c);
        Check.True(StandardCombatEngine.CanStart(c)); new CombatEngine(new SequenceDice(20, 10, 5, 5, 5, 5)).Resolve(c, "combat.start", "");
        var bram = c.Combat!.Units.Single(u => u.Id == "friend0");
        Check.True(bram is { HitPoints: 0, Standard: { ZeroHitPointUnconscious: true, DeathSuccesses: 1, DeathFailures: 1, Stable: false } });
        StandardCombatEngine.ValidateState(c);
        c = StandardCombatTests.Campaign(); c.Character = Down(c.Character!); Check.True(!StandardCombatEngine.CanStart(c), "nobody is left to fight");
        return Task.CompletedTask;
    }
}
