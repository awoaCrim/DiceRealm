using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// Channel Divinity: a level 2 Cleric's Turn Undead and Divine Spark, a level 3 Paladin's Divine Sense.
internal static class ChannelDivinityTests
{
    private static Character Cleric() => AdvancementTests.Level(SpellCardTests.Caster("cleric", [], []), "cleric");
    private static bool Has(Campaign c, string target) => Adventure.Choices(c).Any(a => a.Kind == "combat.channel" && a.Target == target);

    public static Task TurnUndeadAndDivineSpark()
    {
        var c = StandardCombatTests.Campaign(); c.Adventure = StandardAreaTests.WithEnemies(TestMonsters.Enemy("monster:xmm:zombie", "Zombie", 2, 2));
        c.Character = Cleric(); CharacterEngine.Sync(c);
        Check.Equal(2, CharacterEngine.Value(c.Character!, ChannelDivinity.Cleric));
        int dc = ChannelDivinity.SaveDc(c.Character!, "cleric"), wisdom = CharacterEngine.Ability(c.Character!, "wisdom");
        var dice = new SequenceDice(20, 1, 2, 5, 1); var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", "");
        Check.True(Has(c, "turn-undead") && Has(c, "divine-spark/guardian/Radiant") && Has(c, "divine-spark/guardian/Necrotic"));
        Check.True(!Has(c, "divine-spark/player/heal"), "never oneself");

        // The zombie fails its Wisdom save (2 + 0): Frightened and Incapacitated, and on its turn it backs away.
        engine.Resolve(c, "combat.channel", "turn-undead");
        var zombie = StandardCombatTests.E(c);
        Check.True(zombie.Standard!.Conditions.Contains("Frightened") && zombie.Standard.Conditions.Contains("Incapacitated"), string.Join(",", zombie.Standard.Conditions));
        Check.True(c.Combat!.Log.Any(e => e.Kind == "area_save" && e.Check!.Dc == dc && !e.Check.Success));
        Check.Equal(1, CharacterEngine.Value(c.Character!, ChannelDivinity.Cleric));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(CombatGeometry.Distance(StandardCombatTests.P(c), StandardCombatTests.E(c)) >= 20, "it moved away");
        Check.True(c.Combat.Log.Any(e => e.Kind == "spell_effect" && e.Text.StartsWith("驱散亡灵：", StringComparison.Ordinal) && e.Text.Contains("远离")));
        StandardCombatEngine.ValidateState(c);

        // Divine Spark: 5 + Wisdom radiant on a failed Constitution save (1 + 3); the damage ends Turn Undead.
        engine.Resolve(c, "combat.channel", "divine-spark/guardian/Radiant");
        zombie = StandardCombatTests.E(c);
        Check.Equal(15 - (5 + wisdom), zombie.HitPoints);
        Check.True(!zombie.Standard!.Conditions.Contains("Incapacitated") && zombie.Standard.Holds.Length == 0, "damage ends it");
        Check.Equal(0, CharacterEngine.Value(c.Character!, ChannelDivinity.Cleric));
        Check.True(!Has(c, "turn-undead") && !Has(c, "divine-spark/guardian/Radiant"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    public static Task SparkHealsAndPaladinSenses()
    {
        // Outside a fight Divine Spark heals a companion: 1d8 + Wisdom.
        var c = StandardCombatTests.Campaign(); c.Character = Cleric();
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = CharacterEngine.Create("Bram", CharacterEngine.Fighter) with { HitPoints = 2 } });
        CharacterEngine.Sync(c);
        var spark = NaturalActions.Choices(c).Single(a => a.Key == "divine-spark@friend0");
        Check.True(!NaturalActions.Choices(c).Any(a => a.Key == "divine-spark"), "never oneself");
        new CharacterPlayEngine(new RulesEngine(new SequenceDice(4))).Resolve(c, new(Guid.NewGuid().ToString(), c.Version, "execute", spark.Key));
        var bram = c.PartyMembers[0].Character!;
        Check.Equal(Math.Min(bram.MaxHitPoints, 2 + 4 + CharacterEngine.Ability(c.Character!, "wisdom")), bram.HitPoints);
        Check.Equal(1, CharacterEngine.Value(c.Character!, ChannelDivinity.Cleric));

        // A level 3 Paladin senses the zombie as a bonus action, in a fight or out of one.
        var paladin = AdvancementTests.Level(AdvancementTests.Level(SpellCardTests.Caster("paladin", [], []), "paladin"), "paladin", "paladin:devotion");
        Check.Equal(3, paladin.Level);
        c = StandardCombatTests.Campaign(); c.Character = paladin; CharacterEngine.Sync(c);
        Check.True(NaturalActions.Choices(c).Any(a => a.Key == "divine-sense"));
        c.Adventure = StandardAreaTests.WithEnemies(TestMonsters.Enemy("monster:xmm:zombie", "Zombie", 2, 2));
        var engine = new CombatEngine(new SequenceDice(20, 1)); engine.Resolve(c, "combat.start", "");
        engine.Resolve(c, "combat.channel", "divine-sense");
        Check.True(c.Combat!.Log.Any(e => e.Text.Contains("察觉到 undead ×1")));
        Check.True(ChannelDivinity.Sensing(c, c.Character!) && !StandardCombatTests.P(c).BonusActionAvailable && !Has(c, "divine-sense"));
        Check.Equal(1, CharacterEngine.Value(c.Character!, ChannelDivinity.Paladin));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
}
