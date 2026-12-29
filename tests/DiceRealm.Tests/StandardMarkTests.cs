using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Tests;

// Level 1 spells that mark creatures: Bless, Bane, Shield of Faith, Hex, Hunter's Mark, Faerie Fire,
// Guiding Bolt and Divine Favor.
internal static class StandardMarkTests
{
    // Scripted dice that fall back to a 2 once the script runs out, valid for any die.
    internal sealed class Script(params int[] rolls) : IDice
    {
        private int count;
        public int Count => count;
        public int Roll(int sides) { int i = count++; return i < rolls.Length ? rolls[i] : Math.Min(2, sides); }
    }
    // On a failure, the fight so far.
    internal static Func<Task> Logged(Func<Task> test) => async () =>
    {
        try { await test(); }
        catch { if (current is { Combat: { } fight }) foreach (var e in fight.Log) Console.Error.WriteLine($"  #{e.Sequence} {e.Kind} {e.Text}"); throw; }
    };
    internal static Campaign? current;
    internal static Character Caster(string classId, string[] prepared, string[]? cantrips = null)
    {
        var build = FullCreationTests.Complete(classId, "dwarf", "acolyte");
        build = build with { PreparedSpells = prepared, Cantrips = cantrips ?? build.Cantrips };
        return PlayResources.Ensure(BuildEvaluator.Create(build));
    }
    internal static Campaign Fight(Character me, Character? friend = null, int save = 0)
    {
        var c = StandardCombatTests.Campaign(); c.Character = me;
        if (friend is not null) c.PartyMembers.Add(new() { Id = "guest", TokenHash = "test-only", Character = friend });
        c.Adventure = StandardAreaTests.WithEnemies(new ContentEnemy("guardian", "标记夹具", 5, 2, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves(save)));
        ContentValidator.Validate(c.Adventure); CharacterEngine.Sync(c); current = c; return c;
    }
    private static CombatEntry Last(Campaign c, string kind) => c.Combat!.Log.Last(e => e.Kind == kind);
    private static void Cast(CombatEngine e, Campaign c, string name) { var choice = StandardSpellTests.Spell(c, name); e.Resolve(c, choice.Kind, choice.Target); }
    private static Campaign Reload(Campaign c) => current = JsonSerializer.Deserialize<Campaign>(JsonSerializer.Serialize(c, JsonFiles.Options), JsonFiles.Options)!;
    public static Task BlessAddsToAlliesWhileConcentrating()
    {
        var c = Fight(Caster("cleric", ["bless", "guiding-bolt", "shield-of-faith", "cure-wounds"]), StandardSpellTests.Wizard(false)); var dice = new Script(20, 15, 1, 12, 3, 5);
        var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        var bless = StandardSpellTests.Spell(c, "Bless");
        Check.True(bless.Details!.Cost.Contains("Spell Slots (1st) ×1") && bless.Details.Note.Contains("加1d4"), bless.Details.Note);
        engine.Resolve(c, bless.Kind, bless.Target);
        Check.Equal("bless", c.Character.Required().Concentration!.SpellId); Check.Equal(1, CharacterEngine.Value(c.Character, "Spell Slots (1st)"));
        Check.True(c.Combat!.Units.Where(u => u.Team == "party").All(u => u.Standard!.Holds.Single().Action == "bless"));
        // The records name the spell over its caster and show each ally coming to stand under it; the board says it stands.
        var cast = Last(c, "combat.cast").Presentation!; Check.Equal("祝福术", cast.Cue!.Label); Check.True(cast.Units.All(u => u.Marks!.Length == 0));
        Check.True(c.Combat.Log.Where(e => e.Kind == "spell_effect").SelectMany(e => e.Presentation!.Units).SelectMany(u => u.Marks!).Contains(new CombatMark("bless", "祝福术", true)));
        Check.True(CombatVisibility.Project(c, true)!.Units.All(u => u.Marks!.Any(m => m.Id == "bless") == (u.Team == "party")));
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", ""); c.ActingActorId = "guest"; Cast(engine, c, "Fire Bolt");
        var attack = Last(c, "attack").Attack!;
        Check.True(attack.BonusRolls!.SequenceEqual([3])); Check.Equal(12 + attack.Modifier, attack.Total);
        Check.True(Last(c, "attack").Text.Contains("含祝福术 +3"), Last(c, "attack").Text);
        // A mark lasts only while its caster concentrates on the spell.
        c.Character = c.Character.Required() with { Concentration = null };
        engine.Resolve(c, "combat.end_turn", ""); c.ActingActorId = "player"; engine.Resolve(c, "combat.end_turn", ""); c.ActingActorId = "guest"; Cast(engine, c, "Fire Bolt");
        Check.True(Last(c, "attack").Attack!.BonusRolls is null); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task GuidingBoltGrantsTheNextAttackAdvantage()
    {
        var c = Fight(Caster("cleric", ["bless", "guiding-bolt", "shield-of-faith", "cure-wounds"]), StandardSpellTests.Wizard(false)); var dice = new Script(20, 15, 1, 15, 1, 2, 3, 4, 5, 16, 7);
        var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        var bolt = StandardSpellTests.Spell(c, "Guiding Bolt"); Check.True(bolt.Details!.Note.Contains("4d6 Radiant"), bolt.Details.Note);
        engine.Resolve(c, bolt.Kind, bolt.Target);
        var hit = Last(c, "attack").Attack!; Check.True(hit.Hit); Check.Equal(10, hit.Damage); Check.Equal(40, StandardCombatTests.E(c).HitPoints);
        Check.True(StandardCombatTests.E(c).Standard!.Holds.Single() is { Action: "guiding-bolt", Ends: "source-turn-end", Mods.Once: true });
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal(1, StandardCombatTests.E(c).Standard!.Holds.Length);
        c.ActingActorId = "guest"; Cast(engine, c, "Fire Bolt");
        Check.Equal("advantage", Last(c, "attack").Attack!.Mode); Check.Equal(0, StandardCombatTests.E(c).Standard!.Holds.Length);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task BaneFailsTheSaveAndShieldOfFaithReplacesIt()
    {
        // Bane comes from Magic Initiate's cleric list, so a cleric casts it through the Holy Symbol like their own spells.
        var cleric = Caster("cleric", ["bless", "guiding-bolt", "shield-of-faith", "cure-wounds"]);
        var c = Fight(cleric, save: -5); var dice = new Script(20, 1, 10, 10, 2, 10);
        var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", ""); int armor = c.Character.Required().ArmorClass;
        var bane = Adventure.Choices(c).First(a => a.Label.StartsWith("Bane /", StringComparison.Ordinal) && a.Details!.Cost.StartsWith("1 Magic动作；Free", StringComparison.Ordinal));
        engine.Resolve(c, bane.Kind, bane.Target);
        Check.True(Last(c, "area_save").Text.Contains("失败，每次攻击检定和豁免减1d4"), Last(c, "area_save").Text);
        Check.Equal("bane", StandardCombatTests.E(c).Standard!.Holds.Single().Action); Check.Equal(2, CharacterEngine.Value(c.Character, "Spell Slots (1st)"));
        engine.Resolve(c, "combat.end_turn", "");
        var swing = Last(c, "attack").Attack!; Check.True(swing.BonusRolls!.SequenceEqual([-2])); Check.Equal(10 + 3 - 2, swing.Total); Check.Equal(armor, swing.ArmorClass);
        var faith = StandardSpellTests.Spell(c, "Shield of Faith"); Check.Equal("1附赠动作；Spell Slots (1st) ×1", faith.Details!.Cost);
        engine.Resolve(c, faith.Kind, faith.Target); Check.Equal("shield-of-faith", c.Character.Required().Concentration!.SpellId);
        engine.Resolve(c, "combat.end_turn", "");
        swing = Last(c, "attack").Attack!; Check.True(swing.BonusRolls is null); Check.Equal(armor + 2, swing.ArmorClass);
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task HexAddsDamageAndMovesAfterAKill()
    {
        var c = Fight(Caster("warlock", ["hex", "hellish-rebuke"], ["eldritch-blast", "chill-touch"]));
        c.Adventure = StandardAreaTests.WithEnemies(new ContentEnemy("guardian", "标记夹具", 5, 2, 4, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves()),
            new ContentEnemy("second", "第二夹具", 5, 4, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves()));
        var dice = new Script(20, 1, 1, 15, 2, 3, 1, 1, 1, 1);
        var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        var hex = Adventure.Choices(c).First(a => a.Label.StartsWith("Hex / 标记夹具", StringComparison.Ordinal)); Check.True(hex.Details!.Cost.StartsWith("1附赠动作", StringComparison.Ordinal));
        engine.Resolve(c, hex.Kind, hex.Target); int pact = CharacterEngine.Value(c.Character!, "Pact Magic Slots (1st)");
        Cast(engine, c, "Eldritch Blast");
        var blast = Last(c, "attack").Attack!; Check.Equal("脆弱诅咒", blast.Extras!.Single().Name); Check.Equal(5, blast.Damage);
        Check.True(StandardCombatTests.E(c).Standard!.Dead);
        engine.Resolve(c, "combat.end_turn", ""); for (int i = 0; i < 3 && c.Combat!.ActiveActorId != "player"; i++) engine.Resolve(c, "combat.end_turn", "");
        var move = Adventure.Choices(c).Single(a => a.Label.StartsWith("Hex / 移至第二夹具", StringComparison.Ordinal));
        Check.True(move.Details!.Cost.Contains("不消耗法术位") && move.Details.Note.Contains("移到第二夹具"), move.Details.Note);
        engine.Resolve(c, move.Kind, move.Target);
        Check.Equal(pact, CharacterEngine.Value(c.Character!, "Pact Magic Slots (1st)")); Check.Equal("hex", c.Combat!.Units.Single(u => u.Id == "second").Standard!.Holds.Single().Action);
        Check.True(!Adventure.Choices(c).Any(a => a.Label.StartsWith("Hex /", StringComparison.Ordinal) && a.Details!.Cost.Contains("不消耗")));
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task HuntersMarkAndDivineFavorRideWeaponHits()
    {
        var c = Fight(Caster("ranger", ["cure-wounds", "ensnaring-strike"])); var dice = new Script(20, 1, 15, 4, 3);
        var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        var mark = Adventure.Choices(c).First(a => a.Label.StartsWith("Hunter's Mark / 标记夹具", StringComparison.Ordinal)); engine.Resolve(c, mark.Kind, mark.Target);
        engine.Resolve(c, "combat.move", "4,2");
        var blade = Adventure.Choices(c).First(a => a.Kind == "combat.switch" && a.Label.Contains("近战主手")); engine.Resolve(c, blade.Kind, blade.Target);
        var shot = Adventure.Choices(c).First(a => a.Kind == "combat.attack"); engine.Resolve(c, shot.Kind, shot.Target);
        if (c.Combat!.Standard!.Wait is not null) engine.Resolve(c, "combat.react", "pass");
        var attack = Last(c, "attack").Attack!; Check.Equal("猎人印记", attack.Extras!.Single().Name); Check.Equal("Force", attack.Extras!.Single().DamageType);
        c = Fight(Caster("paladin", ["divine-favor", "cure-wounds"])); dice = new Script(20, 1, 15, 4, 3); engine = new(dice); engine.Resolve(c, "combat.start", "");
        Cast(engine, c, "Divine Favor"); Check.True(StandardCombatTests.P(c).Standard!.Holds.Single() is { Action: "divine-favor", RoundsLeft: 10 });
        engine.Resolve(c, "combat.move", "4,2");
        var sword = Adventure.Choices(c).First(a => a.Kind == "combat.switch" && a.Label.Contains("近战主手")); engine.Resolve(c, sword.Kind, sword.Target);
        var swing = Adventure.Choices(c).First(a => a.Kind == "combat.attack"); engine.Resolve(c, swing.Kind, swing.Target);
        if (c.Combat!.Standard!.Wait is not null) engine.Resolve(c, "combat.react", "pass");
        attack = Last(c, "attack").Attack!; Check.True(attack.Extras!.Any(e => e.Name == "神恩术" && e.DamageType == "Radiant"), JsonSerializer.Serialize(attack.Extras));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task FaerieFireOutlinesFailedSaves()
    {
        var c = Fight(Caster("druid", ["faerie-fire", "cure-wounds", "healing-word", "thunderwave"]), StandardSpellTests.Wizard(false), save: -5);
        var dice = new Script(20, 15, 1, 3, 4, 17, 5); var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        var fire = StandardSpellTests.Spell(c, "Faerie Fire");
        Check.True(fire.Area is { Radius: 0, Cells.Length: 16 } cube && cube.Targets.SequenceEqual(["guardian"]), JsonSerializer.Serialize(fire.Area));
        Check.True(fire.Label.StartsWith("Faerie Fire / 标记夹具", StringComparison.Ordinal) && fire.Details!.Note.Contains("目标：标记夹具"), fire.Details!.Note);
        engine.Resolve(c, fire.Kind, fire.Target);
        Check.True(Last(c, "area_save").Text.Contains("失败，对它的攻击检定具有优势"), Last(c, "area_save").Text);
        Check.Equal("faerie-fire", StandardCombatTests.E(c).Standard!.Holds.Single().Action);
        engine.Resolve(c, "combat.end_turn", ""); c.ActingActorId = "guest"; Cast(engine, c, "Fire Bolt");
        Check.Equal("advantage", Last(c, "attack").Attack!.Mode);
        // The outline stays for later attacks while the druid concentrates.
        Check.Equal(1, StandardCombatTests.E(c).Standard!.Holds.Length);
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task FaerieFireWaitsForACaughtFriend()
    {
        var c = Fight(StandardCombatTests.Inspired(Caster("druid", ["faerie-fire", "cure-wounds", "healing-word", "thunderwave"])), StandardSpellTests.Wizard(false), save: -5);
        c.Adventure = StandardAreaTests.WithEnemies(new ContentEnemy("guardian", "标记夹具", 2, 1, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves(-5)));
        var engine = new CombatEngine(new Script(20, 15, 1, 3)); engine.Resolve(c, "combat.start", "");
        var fire = Adventure.Choices(c).First(a => a.Label.StartsWith("Faerie Fire /", StringComparison.Ordinal) && a.Area!.Targets.Contains("guest"));
        Check.True(fire.Details!.Note.Contains("（同伴）"), fire.Details.Note);
        engine.Resolve(c, fire.Kind, fire.Target);
        Check.Equal("area-save", c.Combat!.Standard!.Wait!.Kind); Check.Equal("player", c.Combat.Standard.Wait.ActorId);
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
}
