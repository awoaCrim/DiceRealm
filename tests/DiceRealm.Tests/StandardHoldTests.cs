using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Tests;

// Sleep, Entangle, Ensnaring Strike, Searing Smite and Thunderous Smite.
internal static class StandardHoldTests
{
    private static Campaign At(Character me, int save, int x, int y)
    {
        var c = StandardMarkTests.Fight(me);
        c.Adventure = StandardAreaTests.WithEnemies(new ContentEnemy("guardian", "束缚夹具", x, y, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves(save)));
        ContentValidator.Validate(c.Adventure); StandardMarkTests.current = c; return c;
    }
    private static StandardCombatUnit Guard(Campaign c) => StandardCombatTests.E(c).Standard!;
    private static Campaign Reload(Campaign c) => JsonSerializer.Deserialize<Campaign>(JsonSerializer.Serialize(c, JsonFiles.Options), JsonFiles.Options)!;
    private static ActionChoice Pick(Campaign c, string prefix) => Adventure.Choices(c).First(a => a.Label.StartsWith(prefix, StringComparison.Ordinal));
    private static void Do(CombatEngine e, Campaign c, ActionChoice a) => e.Resolve(c, a.Kind, a.Target);

    public static Task SleepDeepensThenDamageWakes()
    {
        var build = FullCreationTests.Complete("wizard", "dwarf", "sage");
        string[] prepared = ["sleep", "thunderwave", "false-life", "shield"];
        var me = PlayResources.Ensure(BuildEvaluator.Create(build with { Cantrips = ["fire-bolt", "mage-hand", "light"], PreparedSpells = prepared, Spellbook = [.. prepared, "magic-missile", "burning-hands"] }));
        var c = At(me, -5, 3, 2); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1, 1, 15, 5)); engine.Resolve(c, "combat.start", "");
        var sleep = Pick(c, "Sleep /"); Check.True(sleep.Area is { Cells.Length: 9 } && sleep.Details!.Note.Contains("WIS豁免"), sleep.Details!.Note);
        Do(engine, c, sleep);
        Check.True(Guard(c).Conditions.Contains("Incapacitated") && Guard(c).Holds.Single().Action == "sleep", string.Join(",", Guard(c).Conditions));
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(Guard(c).Conditions.Contains("Unconscious") && Guard(c).Conditions.Contains("Prone") && !Guard(c).Conditions.Contains("Incapacitated"), string.Join(",", Guard(c).Conditions));
        c = Reload(c); StandardCombatEngine.ValidateState(c); StandardMarkTests.current = c;
        Do(engine, c, StandardSpellTests.Spell(c, "Fire Bolt"));
        Check.True(StandardCombatTests.E(c).HitPoints < 50 && !Guard(c).Conditions.Contains("Unconscious") && Guard(c).Conditions.Contains("Prone") && Guard(c).Holds.Length == 0,
            string.Join(",", Guard(c).Conditions));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task EntangleHoldsUntilConcentrationEnds()
    {
        var me = StandardMarkTests.Caster("druid", ["entangle", "cure-wounds", "faerie-fire", "thunderwave"]);
        var c = At(me, -5, 4, 2); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1, 1)); engine.Resolve(c, "combat.start", "");
        var vines = Adventure.Choices(c).First(a => a.Label.StartsWith("Entangle /", StringComparison.Ordinal) && a.Area!.Targets.Contains("guardian")); Check.True(vines.Area is { Cells.Length: 16 } && vines.Details!.Note.Contains("STR豁免"), vines.Details!.Note);
        Do(engine, c, vines);
        Check.True(Guard(c).Conditions.Contains("Restrained"), string.Join(",", Guard(c).Conditions));
        Check.Equal(1, c.Combat!.Standard!.Zones.Length);
        Check.Equal(10, CombatEngine.StepCost(c.Combat, 4, 2));
        engine.Resolve(c, "combat.end_turn", "");
        // Out of reach, the guardian spends its turn pulling at the vines.
        Check.True(c.Combat.Log.Any(e => e.Kind == "combat.escape" && e.Check is { Success: false }), "no escape attempt");
        Check.Equal(4, StandardCombatTests.E(c).X);
        c = Reload(c); StandardCombatEngine.ValidateState(c); StandardMarkTests.current = c;
        engine.Resolve(c, "combat.concentration_end", "");
        Check.True(!Guard(c).Conditions.Contains("Restrained") && Guard(c).Holds.Length == 0 && c.Combat!.Standard!.Zones.Length == 0, string.Join(",", Guard(c).Conditions));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task SmitesRideTheHit()
    {
        var me = StandardMarkTests.Caster("paladin", ["thunderous-smite", "searing-smite"]);
        var c = At(me, -5, 2, 2); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 18, 4, 3, 3, 1)); engine.Resolve(c, "combat.start", "");
        Do(engine, c, Adventure.Choices(c).First(a => a.Kind == "combat.unarmed"));
        var thunder = Pick(c, "雷霆斩"); Check.True(thunder.Details!.Note.Contains("推离你10尺"), thunder.Details.Note);
        Check.True(Adventure.Choices(c).Any(a => a.Label.StartsWith("炽炎斩", StringComparison.Ordinal)), "no searing");
        Do(engine, c, thunder);
        var guard = StandardCombatTests.E(c);
        Check.Equal(4, guard.X); Check.True(Guard(c).Conditions.Contains("Prone"), string.Join(",", Guard(c).Conditions));
        StandardCombatEngine.ValidateState(c);

        c = At(me, -5, 2, 2); engine = new(new StandardMarkTests.Script(20, 1, 18, 4, 3, 5, 1)); engine.Resolve(c, "combat.start", "");
        Do(engine, c, Adventure.Choices(c).First(a => a.Kind == "combat.unarmed"));
        Do(engine, c, Pick(c, "炽炎斩"));
        Check.True(Guard(c).Holds.Single() is { Action: "searing-smite", Ends: "repeat-start", RoundsLeft: 10, Ability: "constitution" }, JsonSerializer.Serialize(Guard(c).Holds));
        int before = StandardCombatTests.E(c).HitPoints;
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(StandardCombatTests.E(c).HitPoints < before && Guard(c).Holds.Single().RoundsLeft == 9, JsonSerializer.Serialize(Guard(c).Holds));
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task EnsnaringStrikeRestrains()
    {
        var me = StandardMarkTests.Caster("ranger", ["ensnaring-strike", "cure-wounds"]);
        var c = At(me, -5, 2, 2); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 18, 4, 1)); engine.Resolve(c, "combat.start", "");
        Do(engine, c, Adventure.Choices(c).First(a => a.Kind == "combat.switch" && a.Label.Contains("近战主手")));
        Do(engine, c, Adventure.Choices(c).First(a => a.Kind == "combat.attack"));
        Do(engine, c, Pick(c, "诱捕打击"));
        Check.True(Guard(c).Conditions.Contains("Restrained") && Guard(c).Holds.Single() is { Action: "ensnaring-strike", TurnDamage: [{ Count: 1, Die: 6 }] }, JsonSerializer.Serialize(Guard(c)));
        Check.Equal("ensnaring-strike", c.Character!.Concentration?.SpellId);
        int before = StandardCombatTests.E(c).HitPoints;
        engine.Resolve(c, "combat.end_turn", "");
        // In reach, the guardian takes the thorns at its turn's start and fights on.
        Check.True(StandardCombatTests.E(c).HitPoints < before, "no thorns");
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task WrathfulSmiteFrightensAndDivineSmiteAddsDice()
    {
        var me = StandardMarkTests.Caster("paladin", ["wrathful-smite", "divine-smite"]);
        var c = At(me, -5, 2, 2); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 18, 4, 3)); engine.Resolve(c, "combat.start", "");
        Do(engine, c, Adventure.Choices(c).First(a => a.Kind == "combat.unarmed"));
        Check.True(Pick(c, "至圣斩").Label.Contains("2d8 Radiant"), Pick(c, "至圣斩").Label);
        var wrath = Pick(c, "激愤斩"); Check.True(wrath.Details!.Note.Contains("WIS豁免") && wrath.Details.Note.Contains("恐慌"), wrath.Details.Note);
        Do(engine, c, wrath);
        Check.True(c.Combat!.Log.Last(e => e.Kind == "attack").Attack!.Extras!.Single() is { Name: "激愤斩", DamageType: "Necrotic", Rolls.Length: 1 });
        Check.True(Guard(c).Conditions.Contains("Frightened") && Guard(c).Holds.Single() is { Action: "wrathful-smite", Ends: "repeat", RoundsLeft: 10, Ability: "wisdom" },
            JsonSerializer.Serialize(Guard(c).Holds));
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Lightning Arrow: even a missed shot becomes lightning (half of 4d8, none of the arrow's damage); each other creature within 10 ft saves.
    public static Task LightningArrowOnAMiss()
    {
        var me = EquipmentLoadout.Commit(HigherSpellTests.Leveled("ranger", 9, "lightning-arrow"), new("scimitar", "", "longbow", "", "ranged"));
        var c = StandardMarkTests.Fight(me);
        c.Adventure = StandardAreaTests.WithEnemies([new ContentEnemy("guardian", "靶子", 5, 2, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves(-5)),
            new ContentEnemy("other", "旁边", 5, 3, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves(-5))]);
        ContentValidator.Validate(c.Adventure); StandardMarkTests.current = c;
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1, 1, 8, 8, 8, 8, 4, 4)); engine.Resolve(c, "combat.start", "");
                var shot = Adventure.Choices(c).First(a => a.Kind == "combat.attack" && a.Target == "guardian");
        Check.True(shot.Details!.Note.Contains("射程"), shot.Label + shot.Details.Note);
        Do(engine, c, shot);
        Check.True(c.Combat!.Standard!.Wait?.Description.Contains("未命中") == true);
        var arrow = Pick(c, "闪电箭");
        Check.True(arrow.Details!.Note.Contains("未命中减半"), arrow.Details.Note); Do(engine, c, arrow);
        string log = string.Join("\n", c.Combat.Log.TakeLast(6).Select(e => e.Kind + " " + e.Text));
        var target = c.Combat.Units.Single(u => u.Id == "guardian"); var other = c.Combat.Units.Single(u => u.Id == "other");
        Check.True(target.HitPoints == 50 - 16, log);
        Check.True(other.HitPoints == 50 - 8, log);
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Fount of Moonlight: Radiant on melee hits, and a Reaction after being hurt that blinds the attacker on a failed CON save.
    public static Task FountOfMoonlightGlares()
    {
        var me = StandardCombatTests.Inspired(HigherSpellTests.Leveled("druid", 7, "fount-of-moonlight"));
        var c = At(me, -5, 2, 2); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 15, 2, 18)); engine.Resolve(c, "combat.start", "");
        var fount = Pick(c, "Fount of Moonlight"); Check.True(fount.Details!.Note.Contains("近战攻击命中时额外2d6 Radiant") && fount.Details.Note.Contains("反应"), fount.Details.Note);
        Do(engine, c, fount);
        engine.Resolve(c, "combat.end_turn", "");
        Do(engine, c, Pick(c, "维持专注"));
        string log = string.Join("\n", c.Combat!.Log.TakeLast(8).Select(e => e.Kind + " " + e.Text));
        var glare = Adventure.Choices(c).FirstOrDefault(a => a.Kind == "combat.react" && a.Label.StartsWith("Fount of Moonlight", StringComparison.Ordinal));
        Check.True(glare is not null, log + "\n" + string.Join(";", Adventure.Choices(c).Select(a => a.Label)));
        Do(engine, c, glare!);
        log = string.Join("\n", c.Combat.Log.TakeLast(8).Select(e => e.Kind + " " + e.Text));
        Check.True(Guard(c).Conditions.Contains("Blinded") && Guard(c).Holds.Any(h => h.Action == "fount-of-moonlight"), log);
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Swift Quiver: two bow shots for the Bonus Action, with no Attack action and no arrows spent; the Attack action is still there after.
    public static Task SwiftQuiverShootsTwice()
    {
        var me = EquipmentLoadout.Commit(HigherSpellTests.Leveled("ranger", 17, "swift-quiver"), new("scimitar", "", "longbow", "", "ranged"));
        var c = At(me, -5, 5, 2); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        int arrows() => c.Character!.Inventory.Where(i => i.Id is "arrow").Sum(i => i.Quantity) + 20 * c.Character.Inventory.Where(i => i.Id == "arrows-20").Sum(i => i.Quantity);
        int before = arrows();
        Check.True(Pick(c, "Swift Quiver").Details!.Note.StartsWith("本回合可用Longbow"), Pick(c, "Swift Quiver").Details!.Note);
        Do(engine, c, Pick(c, "Swift Quiver"));
        var p = StandardCombatTests.P(c);
        for (int i = 0; i < 2; i++)
        {
            var shot = Adventure.Choices(c).First(a => a.Kind == "combat.attack" && a.Target == "guardian");
            Check.True(shot.Details!.Cost.Contains("法术给的攻击"), shot.Details.Cost);
            Do(engine, c, shot);
            if (c.Combat!.Standard!.Wait is { Kind: "strike" }) engine.Resolve(c, "combat.react", "pass");
        }
        Check.True(p.ActionAvailable && arrows() == before, $"{p.ActionAvailable} {arrows()} {before}");
        Check.True(Adventure.Choices(c).First(a => a.Kind == "combat.attack" && a.Target == "guardian").Details!.Cost.Contains("Attack 动作"), "the action's attacks next");
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Wind Wall: an arrow shot across it misses, whatever it rolled.
    public static Task WindWallDeflectsArrows()
    {
        var me = EquipmentLoadout.Commit(HigherSpellTests.Leveled("ranger", 9, "wind-wall"), new("scimitar", "", "longbow", "", "ranged"));
        // The wall's 4d8 is rolled as it goes up, then the shot.
        var c = At(me, -5, 5, 2); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 2, 2, 2, 2, 19)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 4; foe.Y = p.Y;
        var wall = Adventure.Choices(c).First(a => a.Label.StartsWith("Wind Wall", StringComparison.Ordinal) && a.Area!.Cells!.All(xy => xy[0] == p.X + 2) &&
            a.Area.Cells!.Any(xy => xy[1] == p.Y) && a.Area.Targets.Length == 0);
        Check.True(wall.Details!.Note.Contains("远程武器攻击自动未命中"), wall.Details.Note);
        Do(engine, c, wall);
        p.ActionAvailable = true;
        Do(engine, c, Adventure.Choices(c).First(a => a.Kind == "combat.attack" && a.Target == "guardian"));
        if (c.Combat!.Standard!.Wait is { Kind: "strike" }) engine.Resolve(c, "combat.react", "pass");
        string log = string.Join("\n", c.Combat.Log.TakeLast(4).Select(e => e.Text));
        Check.True(foe.HitPoints == 50 && c.Combat.Log.Any(e => e.Text.Contains("被吹偏")), log);
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Banishing Smite: 5d10 Force on the hit; left at 50 HP or fewer, a failed CHA save banishes the foe while the paladin concentrates.
    public static Task BanishingSmiteSendsAway()
    {
        var me = HigherSpellTests.Leveled("paladin", 17, "banishing-smite");
        var c = At(me, -5, 2, 2); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 18)); engine.Resolve(c, "combat.start", "");
        Do(engine, c, Adventure.Choices(c).First(a => a.Kind == "combat.unarmed"));
        var smite = Pick(c, "放逐斩"); Check.True(smite.Details!.Note.Contains("不超过50") && smite.Details.Note.Contains("放逐"), smite.Details.Note);
        Do(engine, c, smite);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Withdrawn && Guard(c).Holds.Any(h => h.Action == "banishing-smite"), string.Join("\n", c.Combat!.Log.TakeLast(5).Select(e => e.Text)));
        c = Reload(c); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
}
