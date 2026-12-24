using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// Single-target damage cantrips in the standard engine: attack rolls and saving throws.
internal static class StandardCantripTests
{
    // A level-1 caster with empty hands; `cantrips` replace the first picks of the complete build.
    private static Character Caster(string classId, params string[] cantrips)
    {
        var build = classId == "wizard" ? StandardSpellTests.Wizard(false).Build! : FullCreationTests.Complete(classId, "human", "sage");
        build = build with { Cantrips = cantrips.Concat(build.Cantrips.Except(cantrips)).Take(build.Cantrips.Length).ToArray() };
        return EquipmentLoadout.Commit(PlayResources.Ensure(BuildEvaluator.Create(build)), new("", "", "", "", "melee"));
    }
    private static Campaign Fight(Character caster, int enemyX, bool saves, out CombatEngine engine, out SequenceDice dice, params int[] rolls)
    {
        var c = StandardCombatTests.Campaign(); c.Character = caster; CharacterEngine.Sync(c);
        if (saves) c.Adventure = StandardAreaTests.WithEnemies(new ContentEnemy("guardian", "标准遭遇夹具", 2, 2, 50, 12, 20, SavingThrows: StandardAreaTests.Saves()));
        dice = new SequenceDice(new[] { 20, 1 }.Concat(rolls).ToArray()); engine = new(dice); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.E(c).X = enemyX;
        return c;
    }
    private static ActionChoice[] Spells(Campaign c, string name) =>
        Adventure.Choices(c).Where(a => a.Kind == "combat.cast" && a.Label.StartsWith(name + " /", StringComparison.Ordinal)).ToArray();
    private static AttackRoll Roll(Campaign c) => c.Combat!.Log.Last(e => e.Kind == "attack").Attack!;
    private static int Hp(Campaign c) => StandardCombatTests.E(c).HitPoints;

    public static Task FireBoltHitMissAndCritical()
    {
        var wizard = Caster("wizard", "fire-bolt");
        int bonus = CharacterPlayEngine.SpellSources(wizard).First(s => s.SpellId == "fire-bolt").AttackBonus;
        int slots = CharacterEngine.Value(wizard, "Spell Slots (1st)");
        var c = Fight(wizard, 4, false, out var engine, out var dice, 15, 4);
        var choice = Spells(c, "Fire Bolt").Single(); Check.True(choice.Details!.Note.Contains("远程法术攻击（120尺）"));
        engine.Resolve(c, choice.Kind, choice.Target); var roll = Roll(c);
        Check.Equal("normal", roll.Mode); Check.Equal(bonus, roll.Modifier); Check.True(roll.Hit && !roll.Critical);
        Check.Equal(4, roll.Damage); Check.Equal(0, roll.DamageModifier); Check.Equal(46, Hp(c)); Check.Equal(4, dice.Count);
        Check.True(c.Combat!.Log.Last(e => e.Kind == "attack").Text.Contains("= 4 Fire。"));
        Check.Equal(slots, CharacterEngine.Value(c.Character.Required(), "Spell Slots (1st)")); Check.True(!StandardCombatTests.P(c).ActionAvailable);
        StandardCombatEngine.ValidateState(c);
        Check.True(!c.Combat.Log.Last(e => e.Kind == "attack").Text.Contains("（含"));
        // Cover raises the AC met, and the line says why.
        c = Fight(wizard, 4, false, out engine, out dice, 15, 4); c.Combat!.Cells = [new(3, 2, "half-cover")];
        engine.Resolve(c, "combat.cast", Spells(c, "Fire Bolt").Single().Target);
        Check.True(c.Combat.Log.Last(e => e.Kind == "attack").Text.Contains("vs AC 14（含半掩护 +2）"), c.Combat.Log.Last(e => e.Kind == "attack").Text);
        // A miss rolls no damage.
        c = Fight(wizard, 4, false, out engine, out dice, 2);
        engine.Resolve(c, "combat.cast", Spells(c, "Fire Bolt").Single().Target); roll = Roll(c);
        Check.True(!roll.Hit); Check.Equal(0, roll.DamageRolls.Length); Check.Equal(50, Hp(c)); Check.Equal(3, dice.Count);
        // A natural 20 doubles the dice.
        c = Fight(wizard, 4, false, out engine, out dice, 20, 3, 9);
        engine.Resolve(c, "combat.cast", Spells(c, "Fire Bolt").Single().Target); roll = Roll(c);
        Check.True(roll.Critical); Check.True(roll.DamageRolls.SequenceEqual([3, 9])); Check.Equal(12, roll.Damage); Check.Equal(38, Hp(c));
        // Close range is a ranged spell attack made in melee: disadvantage.
        c = Fight(wizard, 2, false, out engine, out dice, 15, 4, 9);
        engine.Resolve(c, "combat.cast", Spells(c, "Fire Bolt").Single().Target); roll = Roll(c);
        Check.Equal("disadvantage", roll.Mode); Check.Equal(4, roll.Selected);
        // Beyond 120 ft there is no choice.
        c = Fight(wizard, 6, false, out engine, out dice); c.Combat!.Width = 40; StandardCombatTests.E(c).X = 26;
        Check.Equal(0, Spells(c, "Fire Bolt").Length);
        return Task.CompletedTask;
    }
    public static Task CantripDiceScaleWithLevel()
    {
        foreach (var (level, dice) in new[] { (1, 1), (5, 2), (11, 3), (17, 4) })
        {
            var c = Fight(Caster("wizard", "fire-bolt") with { Level = level }, 4, false, out var engine, out _, 15, 4, 5, 6, 7);
            engine.Resolve(c, "combat.cast", Spells(c, "Fire Bolt").Single().Target);
            Check.Equal(dice, Roll(c).DamageRolls.Length);
        }
        return Task.CompletedTask;
    }
    public static Task SacredFlameSaveIgnoresCover()
    {
        var cleric = Caster("cleric", "sacred-flame");
        var c = Fight(cleric, 4, true, out var engine, out var dice, 5, 2);
        c.Combat!.Cells = [new(3, 2, "half-cover")];
        var choice = Spells(c, "Sacred Flame").Single(); Check.True(choice.Details!.Note.Contains("不计掩护"));
        engine.Resolve(c, choice.Kind, choice.Target);
        var save = c.Combat.Log.Single(e => e.Kind == "area_save").Check!;
        Check.Equal(0, save.Modifier); Check.True(!save.Success); Check.Equal(45, Hp(c)); Check.Equal(4, dice.Count);
        Check.True(c.Combat.Log.Last(e => e.Kind == "area_save").Text.Contains("5 Radiant伤害"));
        StandardCombatEngine.ValidateState(c);
        c = Fight(cleric, 4, true, out engine, out dice, 5, 19);
        engine.Resolve(c, "combat.cast", Spells(c, "Sacred Flame").Single().Target);
        Check.True(c.Combat!.Log.Single(e => e.Kind == "area_save").Check!.Success); Check.Equal(50, Hp(c));
        // Without explicit saving throws the enemy is not a candidate at all.
        c = Fight(cleric, 4, false, out _, out _);
        Check.Equal(0, Spells(c, "Sacred Flame").Length);
        return Task.CompletedTask;
    }
    public static Task ViciousMockeryGivesDisadvantageOnNextAttack()
    {
        var bard = Caster("bard", "vicious-mockery");
        var c = Fight(bard, 4, true, out var engine, out var dice, 3, 1, 15, 4);
        engine.Resolve(c, "combat.cast", Spells(c, "Vicious Mockery").Single().Target);
        Check.Equal(47, Hp(c));
        Check.True(StandardCombatTests.E(c).Standard!.Holds.Single() is { Action: "vicious-mockery", SourceId: "player", Mods: { Hampered: true, Once: true } });
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", "");
        var attack = c.Combat!.Log.First(e => e.Kind == "attack").Attack!;
        Check.Equal("disadvantage", attack.Mode); Check.Equal(4, attack.Selected);
        Check.Equal(0, StandardCombatTests.E(c).Standard!.Holds.Length);
        // A passed save leaves the target alone.
        c = Fight(bard, 4, true, out engine, out dice, 3, 19);
        engine.Resolve(c, "combat.cast", Spells(c, "Vicious Mockery").Single().Target);
        Check.Equal(50, Hp(c)); Check.Equal(0, StandardCombatTests.E(c).Standard!.Holds.Length);
        return Task.CompletedTask;
    }
    public static Task RayOfFrostAndShockingGraspRiders()
    {
        var wizard = Caster("wizard", "ray-of-frost", "shocking-grasp");
        var c = Fight(wizard, 4, false, out var engine, out _, 15, 4);
        engine.Resolve(c, "combat.cast", Spells(c, "Ray of Frost").Single().Target);
        Check.True(StandardCombatTests.E(c).Standard!.Holds.Any(h => h.Mods?.Speed == -10 && h.SourceId == "player")); Check.Equal(46, Hp(c));
        StandardCombatEngine.ValidateState(c);
        // Shocking Grasp is a melee spell attack: no choice at range, and a hit stops the Opportunity Attack.
        Check.Equal(0, Spells(c, "Shocking Grasp").Length);
        c = Fight(wizard, 2, false, out engine, out _, 15, 4);
        engine.Resolve(c, "combat.cast", Spells(c, "Shocking Grasp").Single().Target);
        Check.True(StandardCombatTests.E(c).Standard!.Holds.Any(h => h.Mods?.NoOpportunity == true)); Check.Equal("normal", Roll(c).Mode);
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.move", "0,2");
        Check.True(!c.Combat!.Log.Any(e => e.Kind == "opportunity_attack"));
        c = Fight(wizard, 2, false, out engine, out _, 15, 4);
        engine.Resolve(c, "combat.move", "0,2");
        Check.True(c.Combat!.Log.Any(e => e.Kind == "opportunity_attack"));
        return Task.CompletedTask;
    }
    public static Task EldritchBlastBeamsAndSorcerousBurstTypes()
    {
        // Each beam is its own 1d10 attack.
        var c = Fight(Caster("warlock", "eldritch-blast") with { Level = 5 }, 4, false, out var engine, out var dice, 15, 4, 16, 6);
        var first = Spells(c, "Eldritch Blast").Single(); Check.True(first.Details!.Note.Contains("共2道射线"));
        engine.Resolve(c, first.Kind, first.Target);
        Check.Equal(1, StandardCombatTests.P(c).Standard!.BeamsRemaining); Check.True(!StandardCombatTests.P(c).ActionAvailable);
        var next = Spells(c, "Eldritch Blast").Single(); Check.True(next.Details!.Cost.Contains("下一道射线"));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, next.Kind, next.Target);
        Check.Equal(2, c.Combat!.Log.Count(e => e.Kind == "attack")); Check.Equal(40, Hp(c)); Check.Equal(0, StandardCombatTests.P(c).Standard!.BeamsRemaining);
        Check.Equal(0, Spells(c, "Eldritch Blast").Length);
        // Sorcerous Burst: one choice per damage type the caster may pick.
        c = Fight(Caster("sorcerer", "sorcerous-burst"), 4, false, out engine, out dice, 15, 4);
        var burst = Spells(c, "Sorcerous Burst"); Check.Equal(7, burst.Length);
        var cold = burst.Single(a => a.Label.Contains("· Cold")); engine.Resolve(c, cold.Kind, cold.Target);
        Check.True(c.Combat!.Log.Last(e => e.Kind == "attack").Text.Contains("= 4 Cold。"));
        return Task.CompletedTask;
    }
    public static Task ProduceFlameNeedsTheFlameFirst()
    {
        var druid = Caster("druid", "produce-flame", "thorn-whip");
        var c = Fight(druid, 4, false, out var engine, out _, 15, 4);
        var light = Spells(c, "Produce Flame").Single(); Check.True(light.Details!.Cost.Contains("附赠"));
        engine.Resolve(c, light.Kind, light.Target);
        Check.True(StandardCombatTests.P(c).ActionAvailable && !StandardCombatTests.P(c).BonusActionAvailable);
        var hurl = Spells(c, "Produce Flame").Single(); Check.True(hurl.Details!.Cost.Contains("1 Magic动作"));
        engine.Resolve(c, hurl.Kind, hurl.Target); Check.Equal(46, Hp(c));
        StandardCombatEngine.ValidateState(c);
        // Thorn Whip needs a material component the engine cannot verify, so it is never offered.
        Check.Equal(0, Spells(c, "Thorn Whip").Length);
        return Task.CompletedTask;
    }
}
