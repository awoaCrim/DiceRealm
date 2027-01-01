using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Tests;

internal static class StandardSpellTests
{
    internal static Character Wizard(bool shield = true)
    {
        var build = FullCreationTests.Complete("wizard", "dwarf", "sage");
        var prepared = new[] { "expeditious-retreat", shield ? "shield" : "magic-missile", "mage-armor", "sleep" };
        build = build with { Cantrips = ["blade-ward", "fire-bolt", "mage-hand"], PreparedSpells = prepared,
            Spellbook = prepared.Concat(["shield", "magic-missile", "detect-magic", "find-familiar"]).Distinct().Take(6).ToArray() };
        return PlayResources.Ensure(BuildEvaluator.Create(build));
    }
    internal static Campaign Fixture(bool shield = true)
    {
        var c = StandardCombatTests.Campaign(); c.Character = Wizard(shield); CharacterEngine.Sync(c); return c;
    }
    internal static ActionChoice Spell(Campaign c, string name, string kind = "combat.cast") =>
        Adventure.Choices(c).First(a => a.Kind == kind && Named(a.Label, name));
    // A spell on yourself is labelled by its name alone; others add " / target".
    internal static bool Named(string label, string name) => label == name || label.StartsWith(name + " /", StringComparison.Ordinal) || label.StartsWith(name + "（", StringComparison.Ordinal);
    private static void Cast(CombatEngine e, Campaign c, string name) { var choice = Spell(c, name); e.Resolve(c, choice.Kind, choice.Target); }
    public static Task ShieldPausesDamageAndExpires()
    {
        var c = Fixture(); var dice = new SequenceDice(20, 1, 11, 1); var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", ""); int hp = c.Character.Required().HitPoints, armor = c.Character.Required().ArmorClass;
        engine.Resolve(c, "combat.move", "0,2");
        Check.Equal("reaction", c.Combat!.Standard!.Wait!.Kind); Check.Equal(3, dice.Count);
        Check.Equal(1, StandardCombatTests.P(c).X); Check.Equal(hp, c.Character.HitPoints); Check.Equal(2, CharacterEngine.Value(c.Character, "Spell Slots (1st)"));
        StandardCombatEngine.ValidateState(c);
        c = JsonSerializer.Deserialize<Campaign>(JsonSerializer.Serialize(c, JsonFiles.Options), JsonFiles.Options)!;
        StandardCombatEngine.ValidateState(c); var reaction = Spell(c, "Shield", "combat.react"); engine.Resolve(c, reaction.Kind, reaction.Target);
        Check.Equal(0, StandardCombatTests.P(c).X); Check.Equal(hp, c.Character.Required().HitPoints); Check.Equal(3, dice.Count);
        Check.True(StandardCombatTests.P(c).Standard!.Holds.Any(h => h.Action == "shield") && !StandardCombatTests.P(c).ReactionAvailable);
        Check.Equal(1, CharacterEngine.Value(c.Character, "Spell Slots (1st)"));
        Check.True(!Adventure.Choices(c).Any(a => a.Kind == "combat.cast" && a.Label.StartsWith("Expeditious Retreat", StringComparison.Ordinal)));
        Check.True(Adventure.Choices(c).Any(a => a.Kind == "combat.cast" && a.Label.StartsWith("Blade Ward", StringComparison.Ordinal)));
        var attack = c.Combat!.Log.Single(e => e.Kind == "opportunity_attack").Attack!;
        Check.True(!attack.Hit); Check.Equal(armor + 5, attack.ArmorClass); Check.Equal(0, attack.DamageRolls.Length);
        engine.Resolve(c, "combat.end_turn", ""); Check.True(!StandardCombatTests.P(c).Standard!.Holds.Any(h => h.Action == "shield"));
        Check.Equal(4, dice.Count); StandardCombatEngine.ValidateState(c);
        // Natural 20 cannot be prevented by +5 AC; Shield is still an explicitly legal reaction.
        c = Fixture(); dice = new(20, 1, 20, 1, 1); engine = new(dice); engine.Resolve(c, "combat.start", "");
        engine.Resolve(c, "combat.move", "0,2"); Check.Equal(3, dice.Count);
        reaction = Spell(c, "Shield", "combat.react"); engine.Resolve(c, reaction.Kind, reaction.Target);
        Check.Equal(5, dice.Count); Check.True(c.Combat!.Log.Single(e => e.Kind == "opportunity_attack").Attack!.Critical);
        return Task.CompletedTask;
    }
    // The odds on a target's card come from the setup the attack then rolls with.
    public static Task AttackPreviewMatchesTheRoll()
    {
        foreach (bool spell in new[] { true, false })
        {
            var c = Fixture(); var engine = new CombatEngine(new SequenceDice(20, 1, 15, 4, 6, 5, 3, 2)); engine.Resolve(c, "combat.start", "");
            var choice = spell ? Spell(c, "Fire Bolt") : Adventure.Choices(c).First(a => a.Kind == "combat.unarmed");
            var odds = StandardCombatEngine.WithOdds(c, [choice]).Single();
            Check.True(odds.HitChance is > 0 and < 100 && !odds.HitWhy!.Contains("AC"), "the target's AC is not told");
            // Fire Bolt next to the guardian is a ranged attack within 5 feet of a hostile creature.
            if (spell) Check.True(odds is { Edge: "disadvantage", EdgeWhy: "敌人贴身，不好瞄准" }, odds.EdgeWhy ?? "");
            engine.Resolve(c, choice.Kind, choice.Target);
            var attack = c.Combat!.Log.Last(e => e.Attack is not null).Attack!;
            Check.Equal(attack.Mode, odds.Edge ?? "normal"); Check.Equal(attack.Why, odds.EdgeWhy); Check.True(odds.HitWhy!.StartsWith($"d20{attack.Modifier:+0;-0;+0}", StringComparison.Ordinal), odds.HitWhy);
            double one = Math.Clamp(21 - attack.ArmorClass + attack.Modifier, 1, 19) / 20.0;
            Check.Equal((int)Math.Round(100 * (attack.Mode == "disadvantage" ? one * one : one)), odds.HitChance!.Value);
        }
        return Task.CompletedTask;
    }
    public static Task ConcentrationWaitOwnSaveReplacementAndDuration()
    {
        var c = Fixture(); c.Character = StandardCombatTests.Inspired(c.Character!); var dice = new SequenceDice(20, 1, 11, 2, 10); var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", ""); Cast(engine, c, "Expeditious Retreat");
        Check.Equal(60, StandardCombatTests.P(c).MovementRemaining); Check.Equal(2, dice.Count);
        Check.Equal("expeditious-retreat", c.Character.Required().Concentration!.SpellId);
        engine.Resolve(c, "combat.move", "0,2");
        // Already spent a slot this own turn: no second-slot Shield, but damage requires a save.
        Check.Equal("concentration", c.Combat!.Standard!.Wait!.Kind); Check.Equal(4, dice.Count);
        Check.Equal(1, StandardCombatTests.P(c).X); Check.Equal(1, CharacterEngine.Value(c.Character, "Spell Slots (1st)"));
        StandardCombatEngine.ValidateState(c);
        c = JsonSerializer.Deserialize<Campaign>(JsonSerializer.Serialize(c, JsonFiles.Options), JsonFiles.Options)!;
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.concentration_save", ""); Check.Equal(5, dice.Count); Check.Equal(0, StandardCombatTests.P(c).X);
        Check.Equal("expeditious-retreat", c.Character.Required().Concentration!.SpellId);
        Cast(engine, c, "Blade Ward"); Check.Equal("blade-ward", c.Character.Concentration!.SpellId);
        Check.Equal(5, dice.Count); Check.Equal(1, CharacterEngine.Value(c.Character, "Spell Slots (1st)"));
        CharacterEngine.Advance(c, 59); Check.True(c.Character.Concentration is not null);
        CharacterEngine.Advance(c, 1); Check.True(c.Character.Concentration is null); StandardCombatEngine.ValidateState(c);
        // Explicit ending instead of a saving throw continues the exact movement without rolling.
        c = Fixture(); c.Character = StandardCombatTests.Inspired(c.Character!); dice = new(20, 1, 11, 2); engine = new(dice); engine.Resolve(c, "combat.start", ""); Cast(engine, c, "Expeditious Retreat");
        engine.Resolve(c, "combat.move", "0,2"); engine.Resolve(c, "combat.concentration_end", "");
        Check.Equal(4, dice.Count); Check.True(c.Character.Required().Concentration is null); Check.Equal(0, StandardCombatTests.P(c).X);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task WardFailureIncapacitationAndClosedEncounter()
    {
        var c = Fixture(false); c.Character = StandardCombatTests.Inspired(c.Character!); var dice = new SequenceDice(20, 1, 15, 4, 1, 1); var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", ""); Cast(engine, c, "Blade Ward"); engine.Resolve(c, "combat.move", "0,2");
        Check.Equal("concentration", c.Combat!.Standard!.Wait!.Kind); Check.Equal(5, dice.Count);
        Check.Equal(14, c.Combat.Log.Single(e => e.Kind == "opportunity_attack").Attack!.Total);
        Check.True(c.Combat.Log.Any(e => e.Kind == "blade_ward"));
        engine.Resolve(c, "combat.concentration_save", ""); Check.True(c.Character.Required().Concentration is null); Check.Equal(6, dice.Count);
        Check.True(c.Combat!.Log.FindIndex(e => e.Kind == "concentration_save") < c.Combat.Log.FindIndex(e => e.Kind == "concentration_end"), "The die is read before what it cost");
        c = Fixture(false); c.Character = c.Character.Required() with { HitPoints = 1 }; dice = new(20, 1, 15, 1, 1); engine = new(dice);
        engine.Resolve(c, "combat.start", ""); Cast(engine, c, "Blade Ward"); engine.Resolve(c, "combat.move", "0,2");
        Check.True(c.Character.Concentration is null && c.Character.HitPoints == 0); Check.Equal(5, dice.Count);
        Check.True(c.Combat!.Standard!.Wait is null); Check.Equal(1, StandardCombatTests.P(c).X); StandardCombatEngine.ValidateState(c);
        c = Fixture(false); c.Adventure = StandardCombatTests.Document("withdraw"); dice = new(20, 1); engine = new(dice);
        engine.Resolve(c, "combat.start", ""); Cast(engine, c, "Blade Ward"); engine.Resolve(c, "combat.end_turn", "");
        Check.Equal("victory", c.Combat!.Status); Check.True(c.Character.Required().Concentration is not null);
        engine.Resolve(c, "combat.concentration_end", ""); Check.True(c.Character.Concentration is null); Check.Equal(2, dice.Count);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task HealingSourcesAndActionEconomy()
    {
        var c = StandardCombatTests.Campaign(); var build = FullCreationTests.Complete("cleric", "dwarf", "sage");
        build = build with { PreparedSpells = new[] { "cure-wounds", "healing-word" }.Concat(build.PreparedSpells).Distinct().Take(build.PreparedSpells.Length).ToArray() };
        c.Character = PlayResources.Ensure(BuildEvaluator.Create(build)) with { HitPoints = 1 };
        var dice = new SequenceDice(20, 1, 2, 3); var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        int bonus = CharacterEngine.Ability(c.Character, "wisdom"); var word = Spell(c, "Healing Word"); engine.Resolve(c, word.Kind, word.Target);
        Check.Equal(1 + 5 + bonus, c.Character.HitPoints); Check.Equal(4, dice.Count);
        Check.True(StandardCombatTests.P(c).ActionAvailable && !StandardCombatTests.P(c).BonusActionAvailable);
        Check.True(!Adventure.Choices(c).Any(a => a.Kind == "combat.cast" && a.Label.StartsWith("Cure Wounds", StringComparison.Ordinal)));
        Check.Equal(1, CharacterEngine.Value(c.Character, "Spell Slots (1st)")); StandardCombatEngine.ValidateState(c);
        // A single one-handed weapon leaves one hand available for S; this does not waive M.
        c = Fixture(); c.Character = c.Character.Required() with { Inventory = c.Character.Required().Inventory.Select(i => i with { Equipped = i.Id == "dagger" }).ToArray() };
        new CombatEngine(new SequenceDice(20, 1)).Resolve(c, "combat.start", "");
        Check.True(Adventure.Choices(c).Any(a => a.Kind == "combat.cast"));
        return Task.CompletedTask;
    }
}
