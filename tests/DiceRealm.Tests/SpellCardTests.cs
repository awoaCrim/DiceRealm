using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// Spells the server settles from their cards alone.
internal static class SpellCardTests
{
    private static Campaign Fight(Character me, int save, params ContentEnemy[] enemies)
    {
        var c = StandardMarkTests.Fight(me);
        c.Adventure = StandardAreaTests.WithEnemies(enemies.Length > 0 ? enemies : [new ContentEnemy("guardian", "法术夹具", 4, 2, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves(save))]);
        ContentValidator.Validate(c.Adventure); StandardMarkTests.current = c; return c;
    }
    // A level 1 caster whose complete build leads with these spells and cantrips.
    internal static Character Caster(string classId, string[] spells, string[] cantrips)
    {
        var build = FullCreationTests.Complete(classId, "dwarf", "acolyte");
        static string[] Lead(string[] wanted, string[] all) => wanted.Concat(all.Except(wanted)).Take(all.Length).ToArray();
        return PlayResources.Ensure(BuildEvaluator.Create(build with { PreparedSpells = Lead(spells, build.PreparedSpells), Cantrips = Lead(cantrips, build.Cantrips) }));
    }
    // "Spell / caster" picks the bare-named cast of a spell on oneself.
    private static ActionChoice Pick(Campaign c, string prefix) => Adventure.Choices(c).First(a => a.Kind == "combat.cast" &&
        (a.Label.StartsWith(prefix, StringComparison.Ordinal) || prefix.StartsWith(a.Label + " / ", StringComparison.Ordinal)));
    private static CombatUnit Unit(Campaign c, string id) => c.Combat!.Units.Single(u => u.Id == id);

    public static Task ChromaticOrbLeaps()
    {
        var me = Caster("sorcerer", ["chromatic-orb"], []); me = me with { Inventory = [.. me.Inventory, new("diamond", "Diamond", 1, false)] };
        var c = Fight(me, 0, new ContentEnemy("guardian", "第一目标", 4, 2, 50, 12, 20, SavingThrows: StandardAreaTests.Saves()),
            new ContentEnemy("other", "第二目标", 6, 2, 50, 12, 20, SavingThrows: StandardAreaTests.Saves()));
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1, 15, 4, 4, 1, 15, 3, 5, 1)); engine.Resolve(c, "combat.start", "");
        int slots = CharacterEngine.Value(c.Character!, "Spell Slots (1st)");
        var orb = Pick(c, "Chromatic Orb / 第一目标 · Fire"); engine.Resolve(c, orb.Kind, orb.Target);
        // Two 4s: the orb may leap once (a level 1 slot) to a creature within 30 feet it has not struck.
        Check.Equal(41, Unit(c, "guardian").HitPoints);
        Check.True(StandardCombatTests.P(c).Standard!.Leap is { Ready: true, Remaining: 1 });
        var leap = Adventure.Choices(c).Where(a => a.Label.Contains("跳跃至")).ToArray();
        Check.Equal(1, leap.Length); Check.True(leap[0].Label.Contains("第二目标") && leap[0].Details!.Cost.Contains("不消耗"));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, leap[0].Kind, leap[0].Target);
        Check.Equal(41, Unit(c, "other").HitPoints); Check.True(StandardCombatTests.P(c).Standard!.Leap is null);
        Check.Equal(slots - 1, CharacterEngine.Value(c.Character!, "Spell Slots (1st)"));
        Check.True(c.Combat!.Log.Last(e => e.Kind == "attack").Text.Contains("Fire"));
        Check.True(!Adventure.Choices(c).Any(a => a.Label.Contains("跳跃至")));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task TollTheDeadWoundedDie()
    {
        var me = Caster("cleric", [], ["toll-the-dead"]);
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 9, 1)); engine.Resolve(c, "combat.start", "");
        Check.True(Pick(c, "Toll the Dead /").Details!.Note.Contains("1d8 Necrotic"));
        StandardCombatTests.E(c).HitPoints = 40;
        var toll = Pick(c, "Toll the Dead /"); Check.True(toll.Details!.Note.Contains("1d12 Necrotic"), toll.Details.Note);
        engine.Resolve(c, toll.Kind, toll.Target);
        Check.Equal(31, StandardCombatTests.E(c).HitPoints);
        return Task.CompletedTask;
    }
    public static Task ThornWhipPulls()
    {
        var me = Caster("druid", [], ["thorn-whip"]);
        var c = Fight(me, 0); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 15, 3)); engine.Resolve(c, "combat.start", "");
        int before = StandardCombatTests.E(c).X, me0 = StandardCombatTests.P(c).X;
        var whip = Pick(c, "Thorn Whip /"); engine.Resolve(c, whip.Kind, whip.Target);
        Check.Equal(47, StandardCombatTests.E(c).HitPoints);
        Check.True(Math.Abs(StandardCombatTests.E(c).X - me0) == Math.Max(1, Math.Abs(before - me0) - 2), $"{before} -> {StandardCombatTests.E(c).X}");
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task ColorSprayBlindsUntilCasterTurnEnds()
    {
        var me = Caster("sorcerer", ["color-spray"], []);
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1)); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.E(c).X = StandardCombatTests.P(c).X + 2;
        var spray = Pick(c, "Color Spray /"); engine.Resolve(c, spray.Kind, spray.Target);
        Check.True(StandardCombatTests.E(c).Standard!.Conditions.Contains("Blinded") && StandardCombatTests.E(c).Standard!.Holds.Single().Ends == "source-turn-end");
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(StandardCombatTests.E(c).Standard!.Conditions.Contains("Blinded"), "lifted at the caster's own turn end, not the first");
        return Task.CompletedTask;
    }
    public static Task IceKnifeBurstsOnAMiss()
    {
        var me = Caster("sorcerer", ["ice-knife"], []);
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1, 3, 3, 1)); engine.Resolve(c, "combat.start", "");
        var knife = Pick(c, "Ice Knife /"); engine.Resolve(c, knife.Kind, knife.Target);
        var save = c.Combat!.Log.Single(e => e.Kind == "area_save");
        Check.True(save.Check is { Success: false } && save.Text.Contains("6 Cold"), save.Text);
        Check.Equal(44, StandardCombatTests.E(c).HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task MindSliverTakesFromTheNextSave()
    {
        var me = Caster("sorcerer", [], ["mind-sliver"]);
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 3, 1)); engine.Resolve(c, "combat.start", "");
        var sliver = Pick(c, "Mind Sliver /"); Check.True(sliver.Details!.Note.Contains("下一次豁免减1d4"), sliver.Details.Note);
        engine.Resolve(c, sliver.Kind, sliver.Target);
        Check.True(StandardCombatTests.E(c).Standard!.Holds.Single() is { Action: "mind-sliver", Mods: { SaveDie: -4, Once: true } });
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", "");
        // Its next save, before the end of the caster's next turn, loses a d4; then the sliver is spent.
        sliver = Pick(c, "Mind Sliver /"); engine.Resolve(c, sliver.Kind, sliver.Target);
        var save = c.Combat!.Log.Last(e => e.Kind == "area_save").Check!;
        Check.True(save.BonusRolls!.SequenceEqual([-2]) && save.BonusSource == "心灵之楔", System.Text.Json.JsonSerializer.Serialize(save));
        Check.True(StandardCombatTests.E(c).Standard!.Holds.Single().Mods!.Once, "the new sliver replaces the spent one");
        Check.Equal(1, c.Combat.Log.Count(e => e.Kind == "effect_end"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task EntangleFreesOnlyItself()
    {
        var me = Caster("druid", ["entangle"], []);
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1)); engine.Resolve(c, "combat.start", "");
        var vines = Adventure.Choices(c).First(a => a.Label.StartsWith("Entangle /", StringComparison.Ordinal) && a.Area!.Targets.Contains("guardian"));
        Check.True(vines.Details!.Note.Contains("STR（运动）检定") && vines.Details.Note.Contains("困难地形") && !vines.Area!.Targets.Contains("player"), vines.Details.Note);
        engine.Resolve(c, vines.Kind, vines.Target);
        var hold = StandardCombatTests.E(c).Standard!.Holds.Single();
        Check.True(hold is { Action: "entangle", Ends: "spell", Dc: >= 10 }, "restrained by the vines until the spell ends");
        Check.True(StandardCombatTests.E(c).Standard!.Conditions.Contains("Restrained") && c.Combat!.Standard!.Zones.Single().Cells.Length > 0);
        // Only the restrained creature itself may pull free of Entangle.
        Check.True(!Adventure.Choices(c).Any(a => a.Kind == "combat.escape"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task HellishRebukeAnswersDamage()
    {
        var me = Caster("warlock", ["hellish-rebuke"], []);
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 18)); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.E(c).X = StandardCombatTests.P(c).X + 1; StandardCombatTests.E(c).Y = StandardCombatTests.P(c).Y;
        int slots = CharacterEngine.Value(c.Character!, "Pact Slots (1st)");
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Standard!.Wait is { Kind: "reaction", ActorId: "player", TargetId: "guardian" }, System.Text.Json.JsonSerializer.Serialize(c.Combat.Standard.Wait));
        StandardCombatEngine.ValidateState(c);
        var rebuke = Adventure.Choices(c).Single(a => a.Label.StartsWith("Hellish Rebuke / 法术夹具", StringComparison.Ordinal));
        Check.True(rebuke.Kind == "combat.react" && rebuke.Details!.Cost.StartsWith("1反应", StringComparison.Ordinal), rebuke.Details!.Cost);
        engine.Resolve(c, rebuke.Kind, rebuke.Target);
        // 2d10 (2, 2) Fire, a failed DEX save: the full 4.
        Check.Equal(46, StandardCombatTests.E(c).HitPoints);
        Check.Equal(slots - 1, CharacterEngine.Value(c.Character!, "Pact Slots (1st)"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task ProduceFlameLightsThenHurls()
    {
        var me = Caster("druid", [], ["produce-flame"]);
        var c = Fight(me, 0); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 15, 3)); engine.Resolve(c, "combat.start", "");
        var light = Pick(c, "Produce Flame / 点燃"); Check.True(light.Details!.Cost.StartsWith("1附赠动作", StringComparison.Ordinal), light.Details.Cost);
        engine.Resolve(c, light.Kind, light.Target);
        Check.True(c.Character!.Effects!.Any(e => e.Id == "produce-flame"));
        var hurl = Pick(c, "Produce Flame / 法术夹具"); Check.True(hurl.Details!.Cost.StartsWith("1 Magic动作", StringComparison.Ordinal), hurl.Details.Cost);
        engine.Resolve(c, hurl.Kind, hurl.Target);
        Check.Equal(47, StandardCombatTests.E(c).HitPoints);
        // The flame stays lit for more hurls.
        Check.True(c.Character!.Effects!.Any(e => e.Id == "produce-flame"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task ArmorOfAgathysChillsMeleeAttackers()
    {
        var me = Caster("warlock", ["armor-of-agathys"], []);
        var c = Fight(me, 0); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 18)); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.E(c).X = StandardCombatTests.P(c).X + 1; StandardCombatTests.E(c).Y = StandardCombatTests.P(c).Y;
        var cast = Pick(c, "Armor of Agathys / "); Check.True(cast.Details!.Cost.StartsWith("1附赠动作", StringComparison.Ordinal), cast.Details.Cost);
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.Equal(5, StandardCombatTests.P(c).Standard!.TemporaryHitPoints);
        // The guardian hits (18+3) for 1d4+1 = 3, all taken by the frost, and takes 5 Cold back.
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal(2, StandardCombatTests.P(c).Standard!.TemporaryHitPoints); Check.Equal(45, StandardCombatTests.E(c).HitPoints);
        Check.True(StandardCombatTests.P(c).Standard!.Holds.Any(h => h.Action == "armor-of-agathys"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task WitchBoltArcsOnLaterTurns()
    {
        var me = Caster("sorcerer", ["witch-bolt"], []);
        var c = Fight(me, 0); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 15, 3, 4)); engine.Resolve(c, "combat.start", "");
        var cast = Pick(c, "Witch Bolt / 法术夹具"); engine.Resolve(c, cast.Kind, cast.Target);
        Check.Equal(43, StandardCombatTests.E(c).HitPoints);
        Check.True(!Adventure.Choices(c).Any(a => a.Label == "Witch Bolt（延续） / 法术夹具"));
        engine.Resolve(c, "combat.end_turn", "");
        var arc = Adventure.Choices(c).Single(a => a.Label == "Witch Bolt（延续） / 法术夹具");
        Check.True(arc.Details!.Cost.Contains("不消耗法术位"), arc.Details.Cost);
        int slots = CharacterEngine.Value(c.Character!, "Spell Slots (1st)");
        engine.Resolve(c, arc.Kind, arc.Target);
        Check.Equal(41, StandardCombatTests.E(c).HitPoints); Check.Equal(slots, CharacterEngine.Value(c.Character!, "Spell Slots (1st)"));
        Check.True(!StandardCombatTests.P(c).BonusActionAvailable && StandardCombatTests.P(c).ActionAvailable);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task HideousLaughterHoldsProneAndSavesOnDamage()
    {
        var me = Caster("bard", ["tasha-s-hideous-laughter"], ["starry-wisp"]);
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 3, 3, 19, 19, 5, 18, 17)); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.E(c).X = StandardCombatTests.P(c).X + 3; StandardCombatTests.E(c).Y = StandardCombatTests.P(c).Y;
        var cast = Pick(c, "Tasha's Hideous Laughter / 法术夹具"); engine.Resolve(c, cast.Kind, cast.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Standard!.Conditions.Contains("Prone") && foe.Standard.Conditions.Contains("Incapacitated"));
        // It can't stand while it laughs; its turn-end save (3-5) fails.
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(foe.Standard!.Conditions.Contains("Prone") && foe.Standard.Holds.Any(h => h.Action == "tasha-s-hideous-laughter"));
        // Starry Wisp at the prone creature from 15 ft (Disadvantage: 19, 19) hits; the damage calls a save with Advantage (18, 17).
        var bolt = Pick(c, "Starry Wisp / 法术夹具"); engine.Resolve(c, bolt.Kind, bolt.Target);
        Check.True(c.Combat!.Log.Any(x => x.Check is { Rolls: [18, 17], Success: true }), string.Join("\n", c.Combat.Log.TakeLast(5).Select(x => x.Text)));
        Check.True(!foe.Standard!.Holds.Any(h => h.Action == "tasha-s-hideous-laughter") && !foe.Standard.Conditions.Contains("Incapacitated"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task DissonantWhispersSendsItFleeing()
    {
        var me = Caster("bard", ["dissonant-whispers"], []);
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 3)); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.E(c).X = StandardCombatTests.P(c).X + 1; StandardCombatTests.E(c).Y = StandardCombatTests.P(c).Y;
        var cast = Pick(c, "Dissonant Whispers / 法术夹具"); engine.Resolve(c, cast.Kind, cast.Target);
        // 3d6 (3, 2, 2) Psychic, rolled before the save (2-5); it spends its Reaction to run its full speed away.
        var foe = StandardCombatTests.E(c);
        Check.Equal(43, foe.HitPoints); Check.True(!foe.ReactionAvailable);
        Check.True(CombatGeometry.Distance(StandardCombatTests.P(c), foe) > 15, $"{foe.X},{foe.Y}");
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task HeroismGivesTempHpEachTurn()
    {
        var me = Caster("bard", ["heroism"], []); me = me with { Abilities = me.Abilities.Select(a => a.Name == "charisma" ? a with { Score = 16 } : a).ToArray() };
        var c = Fight(me, 0); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var cast = Pick(c, "Heroism / "); engine.Resolve(c, cast.Kind, cast.Target);
        Check.True(StandardCombatTests.P(c).Standard!.Holds.Any(h => h.Action == "heroism" && h.Mods!.Prevents.Contains("Frightened")));
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal(3, StandardCombatTests.P(c).Standard!.TemporaryHitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task SanctuaryTurnsAttackersAway()
    {
        var me = Caster("cleric", ["sanctuary"], ["sacred-flame"]);
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 3)); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.E(c).X = StandardCombatTests.P(c).X + 1; StandardCombatTests.E(c).Y = StandardCombatTests.P(c).Y;
        int hp = StandardCombatTests.P(c).HitPoints;
        var cast = Pick(c, "Sanctuary / "); engine.Resolve(c, cast.Kind, cast.Target);
        // The guardian's WIS save (3-5) fails and no one else is in reach: it loses the attack.
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal(hp, StandardCombatTests.P(c).HitPoints);
        Check.True(c.Combat!.Log.Any(x => x.Text.Contains("不能攻击")), string.Join("\n", c.Combat.Log.TakeLast(6).Select(x => x.Text)));
        // Casting a spell ends it.
        var flame = Pick(c, "Sacred Flame / 法术夹具"); engine.Resolve(c, flame.Kind, flame.Target);
        Check.True(!StandardCombatTests.P(c).Standard!.Holds.Any(h => h.Action == "sanctuary"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    private static Character Scores(Character ch, params (string Name, int Score)[] scores) =>
        ch with { Abilities = ch.Abilities.Select(a => scores.FirstOrDefault(x => x.Name == a.Name) is { Name: not null } x ? a with { Score = x.Score } : a).ToArray() };
    public static Task ShillelaghStaffStrikesWithWisdom()
    {
        var me = StandardFeatureTests.Holding(Scores(Caster("druid", [], ["shillelagh"]), ("wisdom", 16), ("strength", 10)), "quarterstaff");
        var c = Fight(me, 0); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 15, 7)); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.E(c).X = StandardCombatTests.P(c).X + 1; StandardCombatTests.E(c).Y = StandardCombatTests.P(c).Y;
        var cast = Pick(c, "Shillelagh / "); Check.True(cast.Details!.Note.Contains("伤害骰变为1d8"), cast.Details.Note); Check.True(cast.Details!.Cost.StartsWith("1附赠动作", StringComparison.Ordinal), cast.Details.Cost);
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.True(StandardCombatTests.P(c).Standard!.Holds.Any(h => h.Action == "shillelagh"));
        // d20 15 + WIS 3 + proficiency 2 hits; the die is now a d8 (a 7 would be no d6 roll): 7 + 3.
        engine.Resolve(c, "combat.attack", "guardian");
        Check.Equal(40, StandardCombatTests.E(c).HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task TrueStrikeAttacksWithCharisma()
    {
        var me = StandardFeatureTests.Holding(Scores(Caster("sorcerer", [], ["true-strike"]), ("charisma", 16), ("strength", 10), ("dexterity", 10)), "dagger");
        var c = Fight(me, 0); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 15, 3)); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.E(c).X = StandardCombatTests.P(c).X + 1; StandardCombatTests.E(c).Y = StandardCombatTests.P(c).Y;
        var cast = Pick(c, "True Strike / 法术夹具"); Check.True(cast.Details!.Note.Contains("CHA"), cast.Details.Note); Check.True(cast.Details!.Cost.StartsWith("1 Magic动作", StringComparison.Ordinal), cast.Details.Cost);
        engine.Resolve(c, cast.Kind, cast.Target);
        // d20 15 + CHA 3 + proficiency 2 hits; Dagger 1d4: 3 + 3.
        Check.Equal(44, StandardCombatTests.E(c).HitPoints);
        Check.True(!StandardCombatTests.P(c).ActionAvailable && StandardCombatTests.P(c).BonusActionAvailable);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task GreaseTripsWhoEntersOrStays()
    {
        var me = Scores(Caster("sorcerer", ["grease"], []), ("charisma", 16), ("dexterity", 10));
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 3, 3)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 3; foe.Y = p.Y;
        var cast = Adventure.Choices(c).First(a => a.Label.StartsWith("Grease / ", StringComparison.Ordinal) && a.Area!.Targets.SequenceEqual(["guardian"]));
        engine.Resolve(c, cast.Kind, cast.Target);
        // The guardian's DEX save (3-5) against DC 13 fails.
        Check.True(foe.Standard!.Conditions.Contains("Prone"));
        var zone = c.Combat!.Standard!.Zones.Single(); Check.Equal(10, zone.RoundsLeft);
        // Walking into the grease calls for the save (3+0 fails).
        var cell = zone.Cells.Where(xy => !(xy[0] == foe.X && xy[1] == foe.Y)).OrderBy(xy => Math.Max(Math.Abs(xy[0] - p.X), Math.Abs(xy[1] - p.Y))).First();
        engine.Resolve(c, "combat.move", cell[0] + "," + cell[1]);
        Check.True(c.Combat.Log.Any(x => x.Text.Contains("进入油腻术") && x.Check is { Success: false }), string.Join("\n", c.Combat.Log.TakeLast(4).Select(x => x.Text)));
        // It falls, and gets up at once with the movement it has left.
        Check.True(!p.Standard!.Conditions.Contains("Prone") && c.Combat.Log.Any(x => x.Kind == "combat.stand" && x.ActorId == p.Id));
        // The guardian stands, strikes from the grease and ends its turn there: it falls again.
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat.Log.Any(x => x.Text.Contains("回合结束时位于油腻术")), string.Join("\n", c.Combat.Log.TakeLast(6).Select(x => x.Text)));
        Check.True(foe.Standard!.Conditions.Contains("Prone"));
        // Its minute is counted in the caster's turn ends after the casting one.
        Check.Equal(10, c.Combat.Standard.Zones.Single().RoundsLeft);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task CommandGrovelsAndApproaches()
    {
        var me = Scores(Caster("cleric", ["command"], []), ("wisdom", 16));
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 3)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y; int hp = p.HitPoints;
        Check.Equal(5, Adventure.Choices(c).Count(a => a.Label.StartsWith("Command / 法术夹具 · ", StringComparison.Ordinal)));
        var grovel = Pick(c, "Command / 法术夹具 · 趴下"); engine.Resolve(c, grovel.Kind, grovel.Target);
        Check.True(foe.Standard!.Holds.Any(h => h.Command == "grovel"));
        // On its turn it drops prone and does nothing else; the order is spent at its turn end.
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(foe.Standard!.Conditions.Contains("Prone") && !foe.Standard.Holds.Any(h => h.Command is not null)); Check.Equal(hp, p.HitPoints);
        StandardCombatEngine.ValidateState(c);

        c = Fight(me, -5); engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 3)); engine.Resolve(c, "combat.start", "");
        p = StandardCombatTests.P(c); foe = StandardCombatTests.E(c); foe.X = p.X + 4; foe.Y = p.Y;
        var approach = Pick(c, "Command / 法术夹具 · 过来"); engine.Resolve(c, approach.Kind, approach.Target);
        // It walks up to the cleric and its turn ends there, no attack.
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal(5, CombatGeometry.Distance(p, foe)); Check.Equal(hp, p.HitPoints);
        Check.True(!c.Combat!.Log.Any(x => x.Kind == "attack" && x.ActorId == "guardian"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task GreaseLaysOnEmptyGround()
    {
        var me = Scores(Caster("sorcerer", ["grease"], []), ("charisma", 16));
        var c = Fight(me, -5); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 4; foe.Y = p.Y;
        // Every 10-foot patch in range is a choice, the ones that catch no one too.
        var empty = Adventure.Choices(c).Where(a => a.Label.StartsWith("Grease / 空地", StringComparison.Ordinal)).ToArray();
        Check.True(empty.Length > 4 && empty.All(a => a.Area!.Targets.Length == 0), empty.Length.ToString());
        // The host's list tells one placement for each group it catches, and bare ground only where nobody can be caught.
        var told = StandardCombatEngine.Placed(Adventure.Choices(c)).Where(a => a.Label.StartsWith("Grease / ", StringComparison.Ordinal)).ToArray();
        Check.True(told.Length > 0 && told.All(a => a.Area!.Targets.Length > 0) && told.Select(a => string.Join(",", a.Area!.Targets)).Distinct().Count() == told.Length, told.Length.ToString());
        var ahead = empty.First(a => a.Area!.Cells!.Any(xy => xy[0] == p.X + 2 && xy[1] == p.Y));
        engine.Resolve(c, ahead.Kind, ahead.Target);
        Check.True(c.Combat!.Standard!.Zones.Single().Cells.Any(xy => xy[0] == p.X + 2 && xy[1] == p.Y));
        Check.True(!foe.Standard!.Conditions.Contains("Prone") && !c.Combat.Log.Any(x => x.Kind == "area_save"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task ResistanceCutsTheBlow()
    {
        var me = Caster("cleric", [], ["resistance"]);
        var c = Fight(me, 0); var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 18, 4, 3)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y;
        var choices = Adventure.Choices(c).Where(a => a.Label.StartsWith("Resistance / ", StringComparison.Ordinal)).ToArray();
        Check.Equal(11, choices.Length);
        var ward = choices.First(a => a.Label.Contains("Bludgeoning")); engine.Resolve(c, ward.Kind, ward.Target);
        Check.True(p.Standard!.Holds.Any(h => h.Mods is { Reduce: 4, ReduceType: "Bludgeoning" }));
        // The guardian hits (18) for 1d4+1 = 5 Bludgeoning; Resistance takes 3 off; the concentration save follows.
        int hp = p.HitPoints;
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(x => x.Text.Contains("伤害减少1d4 [3]")), string.Join("\n", c.Combat.Log.TakeLast(6).Select(x => x.Text)));
        Check.Equal(hp - 2, p.HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Compelled Duel: the paladin's foe turns on the paladin, and the duel breaks when a friend hurts it or the paladin walks off.
    private static (Campaign C, CombatEngine Engine) Duel(params int[] rolls)
    {
        var c = StandardMarkTests.Fight(Caster("paladin", ["compelled-duel"], []), StandardSpellTests.Wizard(false), save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script([20, 15, 1, 1, .. rolls])); engine.Resolve(c, "combat.start", "");
        (Unit(c, "player").X, Unit(c, "player").Y) = (2, 2); (Unit(c, "guest").X, Unit(c, "guest").Y) = (5, 4); (Unit(c, "guardian").X, Unit(c, "guardian").Y) = (5, 2);
        var duel = Pick(c, "Compelled Duel / "); Check.True(duel.Details!.Note.Contains("攻击检定具有劣势"), duel.Details.Note);
        engine.Resolve(c, duel.Kind, duel.Target);
        Check.True(Unit(c, "guardian").Standard!.Holds.Single().Mods is { Duel: true });
        StandardCombatEngine.ValidateState(c);
        return (c, engine);
    }
    public static Task CompelledDuelTurnsTheFoe()
    {
        // The wizard is the nearer target; the guardian walks to the paladin instead.
        var (c, engine) = Duel();
        engine.Resolve(c, "combat.end_turn", ""); c.ActingActorId = "guest"; engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.Kind == "attack" && e.ActorId == "guardian"));
        Check.True(CombatGeometry.Distance(Unit(c, "guardian"), Unit(c, "player")) <= 5 && Unit(c, "guest").HitPoints == Unit(c, "guest").MaxHitPoints,
            string.Join("\n", c.Combat.Log.Select(e => e.Text)));
        return Task.CompletedTask;
    }
    public static Task CompelledDuelBreaks()
    {
        // The wizard's Fire Bolt hurts the duelist: the duel ends.
        var (c, engine) = Duel(18, 5);
        engine.Resolve(c, "combat.end_turn", ""); c.ActingActorId = "guest";
        var bolt = StandardSpellTests.Spell(c, "Fire Bolt"); engine.Resolve(c, bolt.Kind, bolt.Target);
        Check.True(Unit(c, "guardian").HitPoints < 50 && Unit(c, "guardian").Standard!.Holds.Length == 0);
        Check.True(c.Combat!.Log.Any(e => e.Text.Contains("插手")));
        // The paladin ends a turn more than 30 feet away: the duel ends.
        (c, engine) = Duel();
        (Unit(c, "player").X, Unit(c, "player").Y) = (0, 0); (Unit(c, "guardian").X, Unit(c, "guardian").Y) = (7, 2);
        Check.True(CombatGeometry.Distance(Unit(c, "player"), Unit(c, "guardian")) > 30);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.Text.Contains("超过30尺")) && Unit(c, "guardian").Standard!.Holds.Length == 0);
        return Task.CompletedTask;
    }
    public static Task AnimalFriendshipCharmsABeast()
    {
        var me = Caster("druid", ["animal-friendship"], []);
        var c = Fight(me, -5, StandardMonsters.FromStats("wolf", "狼", 4, 2, "monster:xmm:wolf", MonsterStatsTests.Raider() with { Type = "beast" }, "engage"),
            new ContentEnemy("guardian", "守卫", 6, 2, 50, 12, 20, SavingThrows: StandardAreaTests.Saves(-5)));
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1, 1)); engine.Resolve(c, "combat.start", "");
        // Only the beast can be its target.
        var charm = Adventure.Choices(c).Single(a => a.Label.StartsWith("Animal Friendship /", StringComparison.Ordinal));
        engine.Resolve(c, charm.Kind, charm.Target);
        Check.True(Unit(c, "wolf").Standard!.Conditions.Contains("Charmed"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
}
