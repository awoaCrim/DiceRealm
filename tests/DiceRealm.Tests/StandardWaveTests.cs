using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Tests;

// Thunderwave, Burning Hands, Inflict Wounds and False Life.
internal static class StandardWaveTests
{
    private static Character Wizard()
    {
        var build = FullCreationTests.Complete("wizard", "dwarf", "sage");
        var prepared = new[] { "thunderwave", "burning-hands", "false-life", "shield" };
        build = build with { Cantrips = ["fire-bolt", "mage-hand", "light"], PreparedSpells = prepared, Spellbook = [.. prepared, "magic-missile", "sleep"] };
        return PlayResources.Ensure(BuildEvaluator.Create(build));
    }
    private static Campaign Beside(Character me, int save, int x = 2, int y = 2)
    {
        var c = StandardMarkTests.Fight(me);
        c.Adventure = StandardAreaTests.WithEnemies(new ContentEnemy("guardian", "波及夹具", x, y, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves(save)));
        ContentValidator.Validate(c.Adventure); StandardMarkTests.current = c; return c;
    }
    private static CombatEntry Last(Campaign c, string kind) => c.Combat!.Log.Last(e => e.Kind == kind);
    private static Campaign Reload(Campaign c) => JsonSerializer.Deserialize<Campaign>(JsonSerializer.Serialize(c, JsonFiles.Options), JsonFiles.Options)!;
    public static Task ThunderwavePushesOnAFailedSave()
    {
        var c = Beside(Wizard(), -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 3, 4, 2)); engine.Resolve(c, "combat.start", "");
        var waves = Adventure.Choices(c).Where(a => a.Label.StartsWith("Thunderwave /", StringComparison.Ordinal)).ToArray();
        Check.Equal(1, waves.Length);
        var wave = waves[0]; Check.True(wave.Area is { Cells.Length: 9 } area && area.Targets.SequenceEqual(["guardian"]), JsonSerializer.Serialize(wave.Area));
        Check.True(wave.Details!.Note.Contains("2d8 Thunder") && wave.Details.Note.Contains("推离你10尺"), wave.Details.Note);
        engine.Resolve(c, wave.Kind, wave.Target);
        var guard = StandardCombatTests.E(c); Check.Equal(43, guard.HitPoints); Check.Equal(4, guard.X);
        Check.Equal(1, CharacterEngine.Value(c.Character!, "Spell Slots (1st)"));
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task BurningHandsHalvesOnASave()
    {
        var c = Beside(Wizard(), 10); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 2, 3, 4, 15)); engine.Resolve(c, "combat.start", "");
        var fire = Adventure.Choices(c).First(a => a.Label.StartsWith("Burning Hands /", StringComparison.Ordinal));
        Check.True(fire.Area!.Cells!.Length is 7 or 9 && fire.Details!.Note.Contains("3d6 Fire"), JsonSerializer.Serialize(fire.Area));
        engine.Resolve(c, fire.Kind, fire.Target);
        Check.Equal(46, StandardCombatTests.E(c).HitPoints); Check.True(Last(c, "area_save").Check!.Success);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task InflictWoundsTouchesAndFalseLifeShields()
    {
        var cleric = StandardMarkTests.Caster("cleric", ["inflict-wounds", "bless", "cure-wounds", "guiding-bolt"]);
        var c = Beside(cleric, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 6, 7, 2)); engine.Resolve(c, "combat.start", "");
        var touch = StandardSpellTests.Spell(c, "Inflict Wounds"); Check.True(touch.Details!.Note.Contains("2d10 Necrotic"), touch.Details.Note);
        engine.Resolve(c, touch.Kind, touch.Target); Check.Equal(37, StandardCombatTests.E(c).HitPoints);
        // Out of reach, no touch is offered.
        c = Beside(cleric, -5, 5, 2); engine = new(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        Check.True(!Adventure.Choices(c).Any(a => a.Label.StartsWith("Inflict Wounds /", StringComparison.Ordinal)));
        c = Beside(Wizard(), 0, 5, 2); c.Character = c.Character!; engine = new(new StandardMarkTests.Script(20, 1, 3, 4)); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.P(c).Standard!.TemporaryHitPoints = 5;
        var life = StandardSpellTests.Spell(c, "False Life"); engine.Resolve(c, life.Kind, life.Target);
        Check.Equal(11, StandardCombatTests.P(c).Standard!.TemporaryHitPoints); Check.Equal(11, c.Character!.TemporaryHitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
}
