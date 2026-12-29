using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// Spells above level 1 the server settles from their cards: several rays, healing several creatures, a damaging area that lasts.
internal static class HigherSpellTests
{
    // A caster raised to this level who learns and prepares these spells first.
    internal static Character Leveled(string classId, int level, params string[] spells)
    {
        var ch = SpellCardTests.Caster(classId, [], spells.Where(id => AdvancementCatalog.Spell(id).Level == 0).ToArray());
        // Earlier picks stay (a level only adds), then the wanted spells, then the rest.
        string[]? Pick(BuildGroup g) => g.Options.Any(o => spells.Contains(o.Id))
            ? g.Selected.Where(id => g.Options.Any(o => o.Id == id)).Concat(spells.Where(id => g.Options.Any(o => o.Id == id)))
                .Concat(g.Options.Select(o => o.Id)).Distinct().Take(g.Count).ToArray() : null;
        for (int l = 2; l <= level; l++) ch = AdvancementTests.Level(ch, classId, pick: Pick);
        return PlayResources.Ensure(ch);
    }
    private static ActionChoice[] Casts(Campaign c, string spell) =>
        Adventure.Choices(c).Where(a => a.Kind == "combat.cast" && a.Label.StartsWith(spell, StringComparison.Ordinal)).ToArray();

    public static Task ScorchingRayFiresThreeRays()
    {
        var me = Leveled("wizard", 3, "scorching-ray");
        var c = StandardMarkTests.Fight(me, save: 0);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 15, 3, 3, 15, 4, 4, 15, 5, 5)); engine.Resolve(c, "combat.start", "");
        int slots = CharacterEngine.Value(c.Character!, "Spell Slots (2nd)");
        var first = Casts(c, "Scorching Ray").Single(); Check.True(first.Details!.Note.Contains("共3道射线"), first.Details.Note);
        engine.Resolve(c, first.Kind, first.Target);
        for (int ray = 2; ray <= 3; ray++)
        {
            var next = Casts(c, "Scorching Ray").Single(); Check.True(next.Details!.Cost.Contains("下一道射线"), next.Details.Cost);
            StandardCombatEngine.ValidateState(c);
            engine.Resolve(c, next.Kind, next.Target);
        }
        // Three hits for 2d6 Fire each: 6, 8 and 10; one slot for the casting.
        Check.Equal(3, c.Combat!.Log.Count(e => e.Kind == "attack"));
        Check.Equal(26, StandardCombatTests.E(c).HitPoints);
        Check.Equal(slots - 1, CharacterEngine.Value(c.Character!, "Spell Slots (2nd)"));
        Check.Equal(0, Casts(c, "Scorching Ray").Length);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Its name holds "ritual": it is a spell like any other all the same.
    public static Task SpiritualWeaponStrikesEveryTurn()
    {
        var c = StandardMarkTests.Fight(Leveled("cleric", 3, "spiritual-weapon"), save: 0);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 15, 4, 15, 6)); engine.Resolve(c, "combat.start", "");
        int slots = CharacterEngine.Value(c.Character!, "Spell Slots (2nd)"), full = StandardCombatTests.E(c).HitPoints, wisdom = CharacterEngine.Ability(c.Character!, "wisdom");
        var cast = Casts(c, "Spiritual Weapon").Single(); Check.True(cast.Details!.Cost.Contains("附赠"), cast.Details.Cost);
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.Equal(full - 4 - wisdom, StandardCombatTests.E(c).HitPoints);
        Check.Equal(slots - 1, CharacterEngine.Value(c.Character!, "Spell Slots (2nd)"));
        Check.True(c.Combat!.Units.Single(u => u.Id == c.ActingActorId).ActionAvailable, "the action is still there");
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task MassHealingWordHealsEveryone()
    {
        var me = Leveled("cleric", 5, "mass-healing-word");
        var c = StandardMarkTests.Fight(me, StandardSpellTests.Wizard(false));
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 15, 1, 3, 4)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var guest = c.Combat!.Units.Single(u => u.Id == "guest");
        p.HitPoints = 5; guest.HitPoints = 1;
        var heal = Casts(c, "Mass Healing Word").Single(a => a.Label.Contains(guest.Name) && a.Label.Contains(p.Name));
        Check.True(heal.Details!.Cost.Contains("附赠"), heal.Details.Cost);
        engine.Resolve(c, heal.Kind, heal.Target);
        // One roll, 2d4 [3,4] + WIS + Disciple of Life's 2 + 3, heals both.
        Check.Equal("cleric:life", c.Character!.Advancement!.Classes.Single().SubclassId);
        int healed = 7 + CharacterEngine.Ability(c.Character!, "wisdom") + 5;
        Check.Equal(5 + healed, p.HitPoints); Check.Equal(Math.Min(guest.MaxHitPoints, 1 + healed), guest.HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // A 1st-level wizard reads a Fireball scroll in a fight: the DC 13 check first, the scroll gone either way.
    public static Task FireballScrollNeedsTheCheck()
    {
        foreach (var (d20, hp) in new[] { (1, 50), (20, 26) })
        {
            var c = StandardMarkTests.Fight(SpellCardTests.Caster("wizard", [], []), save: -5);
            c.Adventure = c.Adventure! with { Items = [.. c.Adventure.Items, .. MagicItemTests.Items] };
            PartyAwards.Grant(c, new PendingIntent { Id = "loot", ActorId = c.ActingActorId, Text = "拿走卷轴" }, new("战利品", 0, [new(c.ActingActorId, "scroll-of-fireball", "", 1)]));
            // Then 8d6 [3 each] = 24 Fire; the guardian's save 2-5 fails.
            var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, d20, 3, 3, 3, 3, 3, 3, 3, 3, 2)); engine.Resolve(c, "combat.start", "");
            var p = StandardCombatTests.P(c);
            var cast = Casts(c, "Fireball").First(a => a.Area!.Targets.SequenceEqual(["guardian"]) && !a.Area.Cells!.Any(xy => xy[0] == p.X && xy[1] == p.Y));
            // No slot and no material: the scroll is the cost.
            Check.True(cast.Details!.Cost.Contains("火球术卷轴（先过 DC 13 施法属性检定，用后消失）") && !cast.Details.Note.Contains("法术位"), cast.Details.Note + cast.Details.Cost);
            engine.Resolve(c, cast.Kind, cast.Target);
            Check.True(c.Combat!.Log.Any(e => e.Text.Contains("vs DC 13") && e.Check is { Dc: 13 }));
            Check.Equal(hp, StandardCombatTests.E(c).HitPoints);
            Check.True(!c.Character!.Inventory.Any(i => i.Name == "火球术卷轴") && !p.ActionAvailable);
            StandardCombatEngine.ValidateState(c);
        }
        return Task.CompletedTask;
    }
    public static Task BlackTentaclesStrikeOnceATurn()
    {
        var me = Leveled("wizard", 7, "evard-s-black-tentacles");
        var c = StandardMarkTests.Fight(me, save: -5);
        // Damage 3d6 [3,3,3] for everyone, the guardian's save 2-5 fails; at its turn end 3d6 again [2,2,2] on another failed save.
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 3, 3, 3, 2)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c);
        var cast = Casts(c, "Evard's Black Tentacles").First(a => a.Area!.Targets.SequenceEqual(["guardian"]) && !a.Area.Cells!.Any(xy => xy[0] == p.X && xy[1] == p.Y));
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.Equal(41, foe.HitPoints); Check.True(foe.Standard!.Conditions.Contains("Restrained"));
        var zone = c.Combat!.Standard!.Zones.Single(); Check.Equal(0, zone.RoundsLeft);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat.Log.Any(x => x.Text.Contains("回合结束时位于") && x.Text.Contains("6 Bludgeoning")), string.Join("\n", c.Combat.Log.TakeLast(8).Select(x => x.Text)));
        Check.Equal(35, foe.HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Two damage types from one roll each, and the hail leaves Difficult Terrain until the end of the caster's next turn.
    public static Task IceStormDealsBothTypes()
    {
        var me = Leveled("wizard", 7, "ice-storm");
        var c = StandardMarkTests.Fight(me, save: -5);
        // 2d10 [5,5] Bludgeoning and 4d6 [3,3,3,3] Cold; the guardian's save 2-5 fails.
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 5, 5, 3, 3, 3, 3, 2)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c);
        var cast = Casts(c, "Ice Storm").First(a => a.Area!.Targets.SequenceEqual(["guardian"]) && !a.Area.Cells!.Any(xy => xy[0] == p.X && xy[1] == p.Y));
        Check.True(cast.Details!.Note.Contains("2d10 Bludgeoning和4d6 Cold"), cast.Details.Note);
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.Equal(28, StandardCombatTests.E(c).HitPoints);
        Check.True(c.Combat!.Log.Any(e => e.Text.Contains("10 Bludgeoning+12 Cold")));
        var zone = c.Combat.Standard!.Zones.Single(); Check.Equal(1, zone.RoundsLeft);
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal(1, c.Combat.Standard.Zones.Length);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // A miss still splashes half the initial acid.
    public static Task AcidArrowSplashesOnAMiss()
    {
        var me = Leveled("wizard", 3, "melf-s-acid-arrow");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1, 4, 4, 4, 4)); engine.Resolve(c, "combat.start", "");
        var cast = Casts(c, "Melf's Acid Arrow").Single();
        Check.True(cast.Details!.Note.Contains("未命中受一半初始伤害"), cast.Details.Note);
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.Equal(42, StandardCombatTests.E(c).HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Harm lowers the maximum by the Necrotic damage taken on a failed save.
    public static Task HarmLowersTheMaximum()
    {
        var me = Leveled("cleric", 11, "harm");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script([20, 1, .. Enumerable.Repeat(3, 14)])); engine.Resolve(c, "combat.start", "");
        var foe = StandardCombatTests.E(c); int max = foe.MaxHitPoints;
        engine.Resolve(c, Casts(c, "Harm").Single().Kind, Casts(c, "Harm").Single().Target);
        // 14d6 [3 each] = 42, then the guardian's save (the script's 2) fails.
        Check.Equal(max - 42, foe.MaxHitPoints); Check.Equal(foe.MaxHitPoints, foe.HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Lesser Restoration ends the condition picked from those the ally has.
    public static Task LesserRestorationEndsPoison()
    {
        var me = Leveled("cleric", 3, "lesser-restoration");
        var c = StandardMarkTests.Fight(me, StandardSpellTests.Wizard(false));
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 15, 1)); engine.Resolve(c, "combat.start", "");
        var guest = c.Combat!.Units.Single(u => u.Id == "guest"); guest.Standard!.Conditions = ["Poisoned"];
        var cast = Casts(c, "Lesser Restoration").Single();
        Check.True(cast.Label.Contains("中毒") && cast.Details!.Cost.Contains("附赠"), cast.Label);
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.True(!guest.Standard.Conditions.Contains("Poisoned"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Aid raises the maximum and current Hit Points of each target on the board and on the sheet.
    public static Task AidRaisesTheMaximum()
    {
        var me = Leveled("cleric", 3, "aid");
        var c = StandardMarkTests.Fight(me, StandardSpellTests.Wizard(false));
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 15, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var guest = c.Combat!.Units.Single(u => u.Id == "guest");
        int max = p.MaxHitPoints, hp = guest.HitPoints;
        // Aid comes with the Life Domain, and the cleric's Holy Symbol is its focus.
        var cast = Casts(c, "Aid").Single();
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.Equal(max + 5, p.MaxHitPoints); Check.Equal(hp + 5, guest.HitPoints);
        Check.Equal(max + 5, c.Character!.MaxHitPoints); Check.Equal(5, c.Character.BoostedHitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // A duplicate takes the hit on a d6 of 3 or more, and the spell counts them down.
    public static Task MirrorImageTakesAHit()
    {
        var me = Leveled("wizard", 3, "mirror-image");
        var c = StandardMarkTests.Fight(me, save: -5);
        // The guardian's attack: 19 hits; the three d6 [4,1,1]: a duplicate is struck.
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 19, 4, 1, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y; int hp = p.HitPoints;
        engine.Resolve(c, Casts(c, "Mirror Image").Single().Kind, Casts(c, "Mirror Image").Single().Target);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.Text.Contains("一个幻影替")), string.Join("\n", c.Combat.Log.TakeLast(6).Select(e => e.Text)));
        Check.Equal(hp, p.HitPoints);
        Check.Equal(2, p.Standard!.Holds.Single(h => h.Action == "mirror-image").Mods!.Images);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Invisibility ends when its creature casts a spell or attacks.
    public static Task InvisibilityEndsOnAttacking()
    {
        var me = Leveled("wizard", 3, "invisibility", "fire-bolt");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c);
        var cast = Casts(c, "Invisibility").Single(a => a.Label.Contains(p.Name));
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.True(p.Standard!.Holds.Any(h => h.Mods?.Invisible == true));
        engine.Resolve(c, "combat.end_turn", ""); engine.Resolve(c, "combat.end_turn", "");
        var bolt = Casts(c, "Fire Bolt").First();
        engine.Resolve(c, bolt.Kind, bolt.Target);
        Check.True(!p.Standard.Holds.Any(h => h.Mods?.Invisible == true));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Moonbeam is moved on a later turn with a Magic action: a creature it moves onto saves and takes its damage.
    public static Task MoonbeamMovesOntoAFoe()
    {
        var me = Leveled("druid", 3, "moonbeam");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        int slots = CharacterEngine.Value(c.Character!, "Spell Slots (2nd)");
        var cast = Casts(c, "Moonbeam").First(a => a.Area!.Targets.Length == 0);
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.Equal(1, c.Combat!.Standard!.Zones.Length);
        Check.Equal(0, Casts(c, "Moonbeam").Count(a => a.Label.Contains("移动区域")));
        engine.Resolve(c, "combat.end_turn", "");
        var foe = StandardCombatTests.E(c); int hp = foe.HitPoints;
        var shift = Casts(c, "Moonbeam").First(a => a.Label.Contains("移动区域") && a.Area!.Targets.SequenceEqual(["guardian"]));
        Check.True(shift.Details!.Cost.Contains("不消耗法术位"), shift.Details.Cost);
        engine.Resolve(c, shift.Kind, shift.Target);
        // The script's 2s: the save fails, 2d10 [2,2] Radiant.
        Check.Equal(hp - 4, foe.HitPoints);
        Check.Equal(slots - 1, CharacterEngine.Value(c.Character!, "Spell Slots (2nd)"));
        Check.True(!StandardCombatTests.P(c).ActionAvailable);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Spirit Guardians moves with its caster and is Difficult Terrain for the caster's foes only.
    public static Task SpiritGuardiansFollowTheCaster()
    {
        var me = Leveled("cleric", 5, "spirit-guardians");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c);
        var cast = Casts(c, "Spirit Guardians").First(a => a.Label.Contains("Radiant"));
        engine.Resolve(c, cast.Kind, cast.Target);
        var zone = c.Combat!.Standard!.Zones.Single();
        Check.True(zone.Cells.All(xy => Math.Max(Math.Abs(xy[0] - p.X), Math.Abs(xy[1] - p.Y)) <= 3) && !zone.Cells.Any(xy => xy[0] == p.X && xy[1] == p.Y), "around the caster");
        var b = c.Combat; var cell = zone.Cells.First(xy => CombatGeometry.StepCost(b, p, xy[0], xy[1]) == 5 && !(xy[0] == foe.X && xy[1] == foe.Y));
        Check.Equal(10, CombatGeometry.StepCost(b, foe, cell[0], cell[1]));
        int x = p.X, y = p.Y;
        var step = Adventure.Choices(c).First(a => a.Kind == "combat.move");
        engine.Resolve(c, step.Kind, step.Target);
        Check.True(p.X != x || p.Y != y);
        var moved = c.Combat.Standard.Zones.Single();
        Check.True(moved.Cells.All(xy => Math.Max(Math.Abs(xy[0] - p.X), Math.Abs(xy[1] - p.Y)) <= 3) && !moved.Cells.Any(xy => xy[0] == p.X && xy[1] == p.Y));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Call Lightning: a Magic action on a later turn calls the bolt again, without a slot.
    public static Task CallLightningStrikesAgain()
    {
        var me = Leveled("druid", 5, "call-lightning");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        int slots = CharacterEngine.Value(c.Character!, "Spell Slots (3rd)");
        var first = Casts(c, "Call Lightning").First(a => a.Area!.Targets.SequenceEqual(["guardian"]));
        engine.Resolve(c, first.Kind, first.Target);
        Check.Equal(0, Casts(c, "Call Lightning").Length);
        engine.Resolve(c, "combat.end_turn", "");
        var again = Casts(c, "Call Lightning").Where(a => a.Label.Contains("再次")).ToArray();
        Check.True(again.Length > 0 && again.All(a => a.Details!.Cost.Contains("不消耗法术位")), string.Join(";", again.Select(a => a.Label)));
        var foe = StandardCombatTests.E(c); int hp = foe.HitPoints;
        var bolt = again.First(a => a.Area!.Targets.SequenceEqual(["guardian"]));
        engine.Resolve(c, bolt.Kind, bolt.Target);
        // 3d10 [2,2,2] and a failed save.
        Check.Equal(hp - 6, foe.HitPoints);
        Check.Equal(slots - 1, CharacterEngine.Value(c.Character!, "Spell Slots (3rd)"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Vampiric Touch heals the caster half the damage it deals.
    public static Task VampiricTouchDrinks()
    {
        var me = Leveled("wizard", 5, "vampiric-touch");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 15, 4, 4, 4)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y; p.HitPoints = 5;
        var touch = Casts(c, "Vampiric Touch").Single();
        engine.Resolve(c, touch.Kind, touch.Target);
        Check.Equal(38, foe.HitPoints); Check.Equal(11, p.HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Stinking Cloud: no save when it appears; at the start of its turn the creature in it saves or can take no action.
    public static Task StinkingCloudChokes()
    {
        var me = Leveled("wizard", 5, "stinking-cloud");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); int hp = p.HitPoints;
        var cast = Casts(c, "Stinking Cloud").First(a => a.Area!.Targets.SequenceEqual(["guardian"]));
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.True(!c.Combat!.Log.Any(e => e.Kind == "area_save"));
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat.Log.Any(e => e.Text.Contains("回合开始时位于") && e.Check is { Success: false }), string.Join("\n", c.Combat.Log.TakeLast(6).Select(e => e.Text)));
        Check.True(!c.Combat.Log.Any(e => e.Kind == "attack" && e.ActorId == "guardian"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Misty Step: a Bonus Action teleport to a free space within 30 feet; no Opportunity Attack.
    public static Task MistyStepTeleports()
    {
        var me = Leveled("wizard", 3, "misty-step");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y;
        var steps = Casts(c, "Misty Step").ToArray();
        Check.True(steps.Length > 0 && steps.All(a => a.Details!.Cost.Contains("附赠") && a.Area!.Cells!.Length == 1));
        var far = steps.OrderByDescending(a => Math.Max(Math.Abs(a.Area!.Cells![0][0] - p.X), Math.Abs(a.Area.Cells[0][1] - p.Y))).First();
        engine.Resolve(c, far.Kind, far.Target);
        Check.True(p.X == far.Area!.Cells![0][0] && p.Y == far.Area.Cells[0][1]);
        Check.True(!c.Combat!.Log.Any(e => e.Kind == "attack" && e.ActorId == "guardian") && foe.ReactionAvailable);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Summon Beast: a Land spirit on a chosen space acts right after its caster and attacks the foe; it leaves when concentration ends.
    public static Task SummonBeastFights()
    {
        // At a 4th-level slot: AC 11+4, HP 30+5×2, Rend 1d8+4+4 at the caster's bonus, two Rends.
        var spell = SpellCards.Get("summon-beast").Summon!; var up = spell.At(spell.Forms.Single(f => f.Id == "land"), 4, 7, 15, 3, 2);
        Check.True(up.ArmorClass == 15 && up.HitPoints == 40 && up.Attacks[0] is { Bonus: 7 } rend && rend.Damage[0].Bonus == 8 && up.Multiattack![0]["Rend"] == 2 && up.ProficiencyBonus == 3);
        var me = Leveled("druid", 3, "summon-beast"); me = me with { Inventory = [.. me.Inventory, new("gilded-acorn", "Gilded Acorn", 1, false)] };
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c);
        var casts = Casts(c, "Summon Beast");
        Check.True(casts.Length > 0 && casts.All(a => a.Area!.Cells!.Length == 1), string.Join(";", Adventure.Choices(c).Select(a => a.Label).Take(20)));
        var land = casts.Where(a => a.Details!.Note.Contains("（陆地）") &&
            Math.Max(Math.Abs(a.Area!.Cells![0][0] - foe.X), Math.Abs(a.Area.Cells[0][1] - foe.Y)) == 1).First();
        Check.True(land.Details!.Note.Contains("AC13") && land.Details.Note.Contains("HP30"), land.Details.Note);
        engine.Resolve(c, land.Kind, land.Target);
        var spirit = c.Combat!.Units.Single(u => u.Team == "ally");
        Check.True(spirit.HitPoints == 30 && spirit.ArmorClass == 13 && c.Combat.TurnOrder[Array.IndexOf(c.Combat.TurnOrder, p.Id) + 1] == spirit.Id);
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat.Log.Any(e => e.ActorId == spirit.Id && e.Attack is not null),
            string.Join("\n", c.Combat.Log.TakeLast(8).Select(e => e.Kind + " " + e.Text)));
        StandardCombatEngine.ValidateState(c);
        PartyEngine.SetCharacter(c, p.Id, PartyEngine.CharacterFor(c, p.Id) with { Concentration = null });
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(spirit.Withdrawn, string.Join("\n", c.Combat.Log.TakeLast(8).Select(e => e.Kind + " " + e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Animate Objects: as many Medium objects as the caster's spellcasting modifier, each Slam 1d4 + 3 + that modifier; a higher slot adds a d4.
    public static Task AnimateObjectsMakesSeveral()
    {
        var me = Leveled("wizard", 9, "animate-objects");
        var c = StandardMarkTests.Fight(me);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        int ability = CharacterEngine.Ability(c.Character!, "intelligence");
        var spell = SpellCards.Get("animate-objects").Summon!; var medium = spell.Forms.Single(f => f.Id == "medium-or-smaller");
        var up = spell.At(medium, 7, 7, 15, 4, ability);
        Check.True(up.ArmorClass == 15 && up.HitPoints == 10 && up.Attacks[0].Damage[0] is { Count: 3, Die: 4 } slam && slam.Bonus == 3 + ability);
        var cast = Casts(c, "Animate Objects").First(a => a.Details!.Note.Contains("中型或更小"));
        engine.Resolve(c, cast.Kind, cast.Target);
        var made = c.Combat!.Units.Where(u => u.Team == "ally").ToArray();
        Check.True(made.Length == ability && made.All(u => u.HitPoints == 10 && u.ArmorClass == 15) && made.Select(u => (u.X, u.Y)).Distinct().Count() == made.Length,
            string.Join("\n", c.Combat.Log.TakeLast(3).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", "");
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Dominate Monster: a foe that fails turns on its companions; another foe fights it; it is hostile again once concentration ends.
    public static Task DominateMonsterTurnsFoe()
    {
        var me = Leveled("wizard", 15, "dominate-monster");
        var c = StandardMarkTests.Fight(me);
        c.Adventure = StandardAreaTests.WithEnemies([new ContentEnemy("guardian", "被支配者", 4, 2, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves(-5)),
            new ContentEnemy("other", "同伙", 5, 2, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves(-5))]);
        ContentValidator.Validate(c.Adventure); StandardMarkTests.current = c;
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var cast = Casts(c, "Dominate Monster").First(a => a.Label.Contains("被支配者"));
        engine.Resolve(c, cast.Kind, cast.Target);
        var turned = c.Combat!.Units.Single(u => u.Id == "guardian"); var other = c.Combat.Units.Single(u => u.Id == "other");
        Check.True(!CombatGeometry.Hostile(turned) && CombatGeometry.Opposed(turned, other), string.Join("\n", c.Combat.Log.TakeLast(5).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", "");
        string log = string.Join("\n", c.Combat.Log.Select(e => e.Kind + " " + e.Text));
        Check.True(c.Combat.Log.Any(e => e.ActorId == "guardian" && e.Attack is not null && e.Text.Contains("同伙")), log);
        Check.True(!c.Combat.Log.Any(e => e.ActorId == "guardian" && e.Attack is not null && e.Text.Contains("Test adventurer")), log);
        StandardCombatEngine.ValidateState(c);
        PartyEngine.SetCharacter(c, StandardCombatTests.P(c).Id, PartyEngine.CharacterFor(c, StandardCombatTests.P(c).Id) with { Concentration = null });
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(CombatGeometry.Hostile(turned), log);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Eyebite: the caster picks asleep, panicked or sickened; only the sleeper wakes when hurt; a later turn's Magic action aims it again.
    public static Task EyebitePicksItsCurse()
    {
        var me = Leveled("wizard", 11, "eyebite");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var casts = Casts(c, "Eyebite");
        Check.True(new[] { "昏迷", "恐慌", "中毒" }.Count(n => casts.Any(a => a.Label.Contains(n))) >= 2, string.Join(";", casts.Select(a => a.Label)));
        var sleep = casts.First(a => a.Label.Contains("昏迷"));
        engine.Resolve(c, sleep.Kind, sleep.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Standard!.Conditions.Contains("Unconscious") && foe.Standard.Holds.Single(h => h.Action == "eyebite").Wake);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Mordenkainen's Sword: a melee spell attack for 4d12 + the casting ability, then again as a Bonus Action on later turns.
    public static Task MordenkainensSwordStrikesAgain()
    {
        var me = Leveled("wizard", 13, "mordenkainen-s-sword"); me = me with { Inventory = [.. me.Inventory, new("miniature-sword", "Miniature Sword", 1, false)] };
        var c = StandardMarkTests.Fight(me);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var sword = Casts(c, "Mordenkainen's Sword").First();
        engine.Resolve(c, sword.Kind, sword.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(c.Combat!.Log.Any(e => e.Attack is { } roll && e.Text.Contains("Mordenkainen's Sword") && roll.Modifier == 7) && foe.Id == "guardian");
        engine.Resolve(c, "combat.end_turn", "");
        var again = Casts(c, "Mordenkainen's Sword");
        Check.True(again.Length > 0 && again.All(a => a.Details!.Cost.Contains("附赠")), string.Join(";", again.Select(a => a.Label + a.Details!.Cost)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Confusion: a foe that fails rolls a d10 at the start of its turn to decide what it does, and can't react.
    public static Task ConfusionRollsItsTurn()
    {
        var me = Leveled("wizard", 7, "confusion");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var foe = StandardCombatTests.E(c);
        var cast = Casts(c, "Confusion").First(a => a.Area!.Targets.Contains(foe.Id) && !a.Area.Targets.Contains(StandardCombatTests.P(c).Id));
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.True(foe.Standard!.Holds.Any(h => h.Mods?.Confused == true), string.Join("\n", c.Combat!.Log.TakeLast(4).Select(e => e.Text)));
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.ActorId == foe.Id && e.Text.Contains("d10 [")), string.Join("\n", c.Combat.Log.TakeLast(8).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Yolande's Regal Presence: a foe caught in the 10-foot emanation fails, takes Psychic damage, falls Prone and is pushed away.
    public static Task RegalPresenceThrowsDown()
    {
        var me = Leveled("bard", 9, "yolande-s-regal-presence");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y;
        var cast = Casts(c, "Yolande's Regal Presence").First();
        engine.Resolve(c, cast.Kind, cast.Target);
        string log = string.Join("\n", c.Combat!.Log.TakeLast(6).Select(e => e.Text));
        Check.True(foe.HitPoints < foe.MaxHitPoints && foe.Standard!.Conditions.Contains("Prone") && foe.X - p.X >= 3, log);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Blink: a 5 at the end of the caster's turn sends it to the Ethereal Plane; the foe finds no one, and it is back when its turn starts.
    public static Task BlinkSlipsAway()
    {
        var me = Leveled("wizard", 5, "blink");
        var c = StandardMarkTests.Fight(me);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 5)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y;
        var blink = Casts(c, "Blink").Single();
        engine.Resolve(c, blink.Kind, blink.Target);
        engine.Resolve(c, "combat.end_turn", "");
        string log = string.Join("\n", c.Combat!.Log.Select(e => e.Kind + " " + e.Text));
        Check.True(log.Contains("进入以太位面") && log.Contains("从以太位面回到") && !c.Combat.Log.Any(e => e.ActorId == foe.Id && e.Attack is not null), log);
        Check.True(c.Combat.Status == "active" && !p.Withdrawn && !p.Standard!.Ethereal && c.Combat.ActiveActorId == p.Id, log);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Heat Metal: 2d8 Fire with no save and Disadvantage on the foe's attacks until the caster's next turn; again as a Bonus Action later.
    public static Task HeatMetalBurnsEachTurn()
    {
        var me = Leveled("bard", 3, "heat-metal");
        var c = StandardMarkTests.Fight(me);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var foe = StandardCombatTests.E(c);
        var cast = Casts(c, "Heat Metal").First();
        Check.True(cast.Details!.Note.Contains("劣势"), cast.Details.Note);
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.True(foe.HitPoints < foe.MaxHitPoints && foe.Standard!.Holds.Any(h => h.Mods?.Hampered == true), string.Join("\n", c.Combat!.Log.TakeLast(4).Select(e => e.Text)));
        engine.Resolve(c, "combat.end_turn", "");
        var again = Casts(c, "Heat Metal");
        Check.True(again.Any(a => a.Details!.Cost.Contains("附赠") && a.Details.Cost.Contains("不消耗")), string.Join(";", again.Select(a => a.Details!.Cost)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Divine Word: a foe failing at 35 HP is Blinded and Deafened (the "40 or fewer" tier); the caster's side is spared.
    public static Task DivineWordByHitPoints()
    {
        var me = Leveled("cleric", 13, "divine-word");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 2; foe.Y = p.Y;
        foe.HitPoints = 35;
        var cast = Casts(c, "Divine Word").First(a => a.Area!.Targets.Contains(foe.Id));
        Check.True(cast.Details!.Note.Contains("不超过20当场死亡"), cast.Details.Note);
        engine.Resolve(c, cast.Kind, cast.Target);
        string log = string.Join("\n", c.Combat!.Log.TakeLast(4).Select(e => e.Text));
        Check.True(foe.Standard!.Conditions.Contains("Blinded") && foe.Standard.Conditions.Contains("Deafened") && !foe.Standard.Conditions.Contains("Stunned"), log);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Crown of Madness: a charmed humanoid strikes its companion; a later turn without the Magic action to keep it ends the spell.
    public static Task CrownOfMadnessNeedsKeeping()
    {
        var me = Leveled("wizard", 3, "crown-of-madness");
        var c = StandardMarkTests.Fight(me);
        var human = TestMonsters.GoblinWarrior with { Type = "humanoid" };
        c.Adventure = StandardAreaTests.WithEnemies([StandardMonsters.FromStats("guardian", "戴冠者", 4, 2, "monster:xmm:goblin-warrior", human, "engage"),
            StandardMonsters.FromStats("other", "同伙", 5, 2, "monster:xmm:goblin-warrior", human, "engage")]);
        ContentValidator.Validate(c.Adventure); StandardMarkTests.current = c;
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1)); engine.Resolve(c, "combat.start", "");
        var cast = Casts(c, "Crown of Madness").First(a => a.Label.Contains("戴冠者"));
        Check.True(cast.Details!.Note.Contains("维持"), cast.Details.Note);
        engine.Resolve(c, cast.Kind, cast.Target);
        var crowned = c.Combat!.Units.Single(u => u.Id == "guardian");
        Check.True(!CombatGeometry.Hostile(crowned), string.Join("\n", c.Combat.Log.TakeLast(4).Select(e => e.Text)));
        engine.Resolve(c, "combat.end_turn", "");
        string log = string.Join("\n", c.Combat.Log.Select(e => e.Kind + " " + e.Text));
        Check.True(c.Combat.Log.Any(e => e.ActorId == "guardian" && e.Attack is not null && e.Text.Contains("同伙")), log);
        if (!CombatGeometry.Hostile(crowned))
        {
            Check.True(Casts(c, "Crown of Madness").Any(a => a.Label.Contains("维持")), log);
            engine.Resolve(c, "combat.end_turn", "");
            Check.True(CombatGeometry.Hostile(crowned) && PartyEngine.CharacterFor(c, StandardCombatTests.P(c).Id).Concentration is null, log);
        }
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Gaseous Form: a mist that flies 10 feet and can't attack or cast; Feign Death: Blinded, Incapacitated, unmoving, resisting all but Psychic.
    public static Task GaseousFormAndFeignDeath()
    {
        var me = Leveled("wizard", 5, "gaseous-form", "feign-death");
        var c = StandardMarkTests.Fight(me);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c);
        var mist = Casts(c, "Gaseous Form").FirstOrDefault() ?? throw new InvalidOperationException(string.Join(";", Adventure.Choices(c).Select(a => a.Label + "=" + a.Target)));
        engine.Resolve(c, mist.Kind, mist.Target);
        Check.True(p.MovementRemaining <= 30 && !Adventure.Choices(c).Any(a => a.Kind is "combat.attack" or "combat.unarmed") && Casts(c, "Feign Death").Length == 0,
            string.Join("\n", c.Combat!.Log.TakeLast(4).Select(e => e.Text)));
        engine.Resolve(c, "combat.end_turn", "");
        while (c.Combat!.ActiveActorId != p.Id) engine.Resolve(c, "combat.end_turn", "");
        Check.True(p.MovementRemaining == 10, $"mist speed {p.MovementRemaining}");
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Dispel Magic: a spell no higher than its slot on the target ends at once.
    public static Task DispelMagicEndsASpell()
    {
        var me = Leveled("wizard", 5, "blindness-deafness", "dispel-magic");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var foe = StandardCombatTests.E(c);
        Check.True(Casts(c, "Dispel Magic").Length == 0, "nothing to dispel yet");
        var hold = Casts(c, "Blindness/Deafness").First(a => a.Label.Contains("目盲"));
        engine.Resolve(c, hold.Kind, hold.Target);
        Check.True(foe.Standard!.Conditions.Contains("Blinded"), string.Join("\n", c.Combat!.Log.TakeLast(4).Select(e => e.Text)));
        engine.Resolve(c, "combat.end_turn", "");
        var dispel = Casts(c, "Dispel Magic").Single();
        engine.Resolve(c, dispel.Kind, dispel.Target);
        Check.True(!foe.Standard.Conditions.Contains("Blinded") && foe.Standard.Holds.Length == 0, string.Join("\n", c.Combat!.Log.TakeLast(4).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Steel Wind Strike: a strike at each creature once, the caster appearing beside each one it strikes.
    public static Task SteelWindStrikesEachOnce()
    {
        var me = Leveled("wizard", 9, "steel-wind-strike");
        var c = StandardMarkTests.Fight(me);
        c.Adventure = StandardAreaTests.WithEnemies([new ContentEnemy("guardian", "第一个", 5, 1, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves()),
            new ContentEnemy("other", "第二个", 5, 3, 50, 12, 20, AttackBonus: 3, SavingThrows: StandardAreaTests.Saves())]);
        ContentValidator.Validate(c.Adventure); StandardMarkTests.current = c;
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c);
        var first = Casts(c, "Steel Wind Strike").First(a => a.Label.Contains("第一个"));
        engine.Resolve(c, first.Kind, first.Target);
        var one = c.Combat!.Units.Single(u => u.Id == "guardian");
        string log = string.Join("\n", c.Combat.Log.Select(e => e.Text));
        Check.True(Math.Max(Math.Abs(p.X - one.X), Math.Abs(p.Y - one.Y)) == 1, log);
        var next = Casts(c, "Steel Wind Strike");
        Check.True(next.Length > 0 && next.All(a => a.Label.Contains("第二个") && a.Details!.Cost.Contains("下一道")), string.Join(";", next.Select(a => a.Label + a.Details!.Cost)) + "|" + string.Join(";", Adventure.Choices(c).Select(a => a.Label)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Enlarge/Reduce: the caster enlarges itself (STR saves with Advantage, 1d4 more weapon damage); a foe that fails CON is reduced.
    public static Task EnlargeAndReduce()
    {
        var me = Leveled("wizard", 5, "enlarge-reduce");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c);
        var casts = Casts(c, "Enlarge/Reduce");
        var self = casts.First(a => a.Target != "" && a.Label.Contains(p.Name));
        Check.True(self.Details!.Note.StartsWith("目标武器攻击命中时额外1d4伤害，STR豁免具有优势") && !self.Details.Note.Contains("豁免（DC"), self.Details.Note);
        var shrink = casts.First(a => a.Label.Contains(foe.Name));
        Check.True(shrink.Details!.Note.Contains("CON豁免") && shrink.Details.Note.Contains("劣势") && shrink.Details.Note.Contains("1d4"), shrink.Details.Note);
        engine.Resolve(c, shrink.Kind, shrink.Target);
        string log = string.Join("\n", c.Combat!.Log.TakeLast(4).Select(e => e.Text));
        Check.True(foe.Standard!.Holds.Any(h => h.Action == "enlarge-reduce" && h.Mods?.Weakens == 4 && h.Mods.Unfavored is ["strength"]), log);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Dragon's Breath: a Bonus Action gives the touched creature a breath of the picked type, exhaled with a Magic action, again each turn.
    public static Task DragonsBreathExhales()
    {
        var me = Leveled("sorcerer", 3, "dragon-s-breath");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 6, 6, 6)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y;
        var fire = Casts(c, "Dragon's Breath").First(a => a.Label.Contains(p.Name) && a.Label.Contains("Fire"));
        engine.Resolve(c, fire.Kind, fire.Target);
        var exhale = Casts(c, "Dragon's Breath").Where(a => a.Label.EndsWith("吐息")).ToArray();
        var at = exhale.First(a => a.Area!.Targets.Contains(foe.Id));
        Check.True(at.Details!.Note.Contains("3d6 Fire") && at.Details.Cost.Contains("Magic"), at.Details.Note);
        int hp = foe.HitPoints;
        engine.Resolve(c, at.Kind, at.Target);
        string log = string.Join("\n", c.Combat!.Log.TakeLast(4).Select(e => e.Text));
        Check.True(foe.HitPoints == hp - 18 && !foe.Standard!.Holds.Any(), log);
        Check.True(Casts(c, "Dragon's Breath").Length == 0, "one action a turn");
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Bestow Curse: the caster picks one of nine curses; the forced Dodge is saved against at each of the foe's turn starts.
    public static Task BestowCurseForcesDodge()
    {
        var me = Leveled("wizard", 5, "bestow-curse");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y;
        var curses = Casts(c, "Bestow Curse");
        Check.True(curses.Length == 9 && curses.Any(a => a.Label.Contains("STR检定与豁免劣势")), string.Join(";", curses.Select(a => a.Label)));
        var dodge = curses.Single(a => a.Label.Contains("被迫闪避"));
        Check.True(dodge.Details!.Note.Contains("只能闪避"), dodge.Details.Note);
        engine.Resolve(c, dodge.Kind, dodge.Target);
        int hp = p.HitPoints;
        engine.Resolve(c, "combat.end_turn", "");
        string log = string.Join("\n", c.Combat!.Log.TakeLast(6).Select(e => e.Kind + " " + e.Text));
        Check.True(!c.Combat.Log.Any(e => e.ActorId == foe.Id && e.Attack is not null) && c.Combat.Log.Any(e => e.Text.Contains("只能采取 Dodge")), log);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Phantasmal Force: a foe that fails INT takes 2d8 Psychic at the start of each of the caster's turns.
    public static Task PhantasmalForceHurtsOnCastersTurn()
    {
        var me = Leveled("wizard", 3, "phantasmal-force");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var foe = StandardCombatTests.E(c);
        var cast = Casts(c, "Phantasmal Force").Single();
        Check.True(cast.Details!.Note.Contains("你的每回合开始时受2d8 Psychic"), cast.Details.Note);
        engine.Resolve(c, cast.Kind, cast.Target);
        int hp = foe.HitPoints;
        engine.Resolve(c, "combat.end_turn", "");
        string log = string.Join("\n", c.Combat!.Log.TakeLast(6).Select(e => e.Kind + " " + e.Text));
        Check.True(c.Combat.ActiveActorId == StandardCombatTests.P(c).Id && foe.HitPoints == hp - 4, log);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Gust of Wind: a 10-foot-wide line; a foe in it that fails STR is pushed 15 feet away, and turning the gust takes a later Bonus Action.
    public static Task GustOfWindPushes()
    {
        var me = Leveled("wizard", 3, "gust-of-wind");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y;
        var gusts = Casts(c, "Gust of Wind");
        var gust = gusts.First(a => a.Area!.Targets.Contains(foe.Id) && a.Area.Cells!.Any(xy => xy[0] == p.X + 2 && xy[1] == p.Y));
        Check.True(gust.Area!.Cells!.Length >= 2 * (c.Combat!.Width - p.X - 1) - 2, gust.Area.Cells.Length.ToString());
        Check.True(gust.Details!.Note.StartsWith("STR豁免（DC12），失败则被推离你15尺；区域为困难地形。"), gust.Details.Note);
        engine.Resolve(c, gust.Kind, gust.Target);
        string log = string.Join("\n", c.Combat.Log.TakeLast(5).Select(e => e.Text));
        Check.True(foe.X > p.X + 1, log);
        engine.Resolve(c, "combat.end_turn", "");
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(Casts(c, "Gust of Wind").Any(a => a.Label.Contains("移动区域") && a.Details!.Cost.Contains("附赠")), string.Join(";", Adventure.Choices(c).Select(a => a.Label)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Grasping Vine: a hit deals 4d8, pulls the foe 30 feet closer and grapples it; the escape is an Athletics check against the caster's DC.
    public static Task GraspingVinePullsAndGrapples()
    {
        var me = Leveled("druid", 7, "grasping-vine");
        var c = StandardMarkTests.Fight(me);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 18)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 6; foe.Y = p.Y;
        var vine = Casts(c, "Grasping Vine").Single();
        Check.True(vine.Details!.Cost.Contains("附赠") && vine.Details.Note.Contains("拉近你30尺"), vine.Details.Note);
        engine.Resolve(c, vine.Kind, vine.Target);
        string log = string.Join("\n", c.Combat!.Log.TakeLast(5).Select(e => e.Text));
        Check.True(foe.X <= p.X + 1 && foe.Standard!.Conditions.Contains("Grappled") && foe.HitPoints < 50, log);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Circle of Power: the aura gives its holders Advantage on saves against spells.
    public static Task CircleOfPowerGuards()
    {
        var me = Leveled("paladin", 17, "circle-of-power");
        var c = StandardMarkTests.Fight(me);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c);
        var circle = Casts(c, "Circle of Power").Single();
        Check.True(circle.Details!.Note.Contains("对法术的豁免具有优势") && !circle.Label.Contains("标记夹具"), circle.Label + circle.Details.Note);
        engine.Resolve(c, circle.Kind, circle.Target);
        // The caster's side only: the foe beside it gets nothing.
        Check.True(p.Standard!.Holds.Any(h => h.Mods?.Spellguard == true) && !StandardCombatTests.E(c).Standard!.Holds.Any() && c.Combat!.Standard!.Zones.Length == 1,
            string.Join("\n", c.Combat!.Log.TakeLast(3).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Fly: Speed at least 60 feet at once, and Difficult Terrain costs nothing extra.
    public static Task FlyLifts()
    {
        var me = Leveled("wizard", 5, "fly");
        var c = StandardMarkTests.Fight(me);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); int before = p.MovementRemaining;
        var fly = Casts(c, "Fly").First(a => a.Label.Contains(p.Name));
        engine.Resolve(c, fly.Kind, fly.Target);
        Check.True(before < 60 && p.MovementRemaining == 60, $"{before} {p.MovementRemaining}");
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Prismatic Spray: each target's ray is a d8 — 1 red is 12d6 Fire on a failed DEX save; 6 indigo restrains, its later saves Constitution.
    public static Task PrismaticSprayRollsRays()
    {
        foreach (var (ray, check) in new (int, Func<CombatUnit, bool>)[] {
            (1, foe => foe.HitPoints == 50 - 24 && foe.Standard!.Holds.Length == 0),
            (6, foe => foe.Standard!.Conditions.Contains("Restrained") && foe.Standard.Holds.Single() is { Ability: "constitution", Ends: "repeat-three" }) })
        {
            var me = Leveled("wizard", 13, "prismatic-spray");
            var c = StandardMarkTests.Fight(me, save: -5);
            var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, ray)); engine.Resolve(c, "combat.start", "");
            var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 2; foe.Y = p.Y;
            var spray = Casts(c, "Prismatic Spray").First(a => a.Area!.Targets.Contains(foe.Id));
            Check.True(spray.Details!.Note.Contains("掷d8决定光线") && spray.Details.Note.Contains("6 靛光"), spray.Details.Note);
            engine.Resolve(c, spray.Kind, spray.Target);
            string log = string.Join("\n", c.Combat!.Log.TakeLast(5).Select(e => e.Text));
            Check.True(check(foe), log);
            StandardCombatEngine.ValidateState(c);
        }
        // 7 violet: Blinded, and a failed WIS save at the start of the caster's next turn sends it to another plane, out of the fight.
        {
            var me = Leveled("wizard", 13, "prismatic-spray");
            var c = StandardMarkTests.Fight(me, save: -5);
            var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 7)); engine.Resolve(c, "combat.start", "");
            var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 2; foe.Y = p.Y;
            var spray = Casts(c, "Prismatic Spray").First(a => a.Area!.Targets.Contains(foe.Id));
            engine.Resolve(c, spray.Kind, spray.Target);
            Check.True(foe.Standard!.Conditions.Contains("Blinded"), "blinded");
            engine.Resolve(c, "combat.end_turn", "");
            string log = string.Join("\n", c.Combat!.Log.TakeLast(5).Select(e => e.Text));
            Check.True(foe.Withdrawn && c.Combat.Log.Any(e => e.Text.Contains("被送往另一个位面")), log);
        }
        return Task.CompletedTask;
    }

    // Conjure Minor Elementals: 2d8 of the picked type on any of the caster's hits within 15 feet, spells too; the ground near it slows its foes.
    public static Task MinorElementalsAddDamage()
    {
        var me = Leveled("wizard", 7, "conjure-minor-elementals", "fire-bolt");
        var c = StandardMarkTests.Fight(me);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 2; foe.Y = p.Y;
        var fire = Casts(c, "Conjure Minor Elementals").Single(a => a.Label.Contains("Fire"));
        engine.Resolve(c, fire.Kind, fire.Target);
        Check.True(CombatGeometry.StepCost(c.Combat!, foe, p.X + 1, p.Y) == 10 && CombatGeometry.StepCost(c.Combat!, p, p.X + 1, p.Y) == 5, "mire");
        p.ActionAvailable = true;
        engine = new CombatEngine(new StandardMarkTests.Script(18));
        var bolt = Adventure.Choices(c).First(a => a.Kind == "combat.cast" && a.Label.StartsWith("Fire Bolt /", StringComparison.Ordinal));
        engine.Resolve(c, bolt.Kind, bolt.Target);
        var attack = c.Combat!.Log.Last(e => e.Attack is not null).Attack!;
        Check.True(attack.Hit && attack.Extras?.Any(x => x.DamageType == "Fire" && x.Rolls.Length == 2) == true, string.Join("\n", c.Combat.Log.TakeLast(4).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Conjure Elemental: a foe starting its turn by the spirit saves or takes 8d8 of the element and is Restrained; each later turn start
    // it saves again, taking 4d8 on a failure. One creature at a time.
    public static Task ConjureElementalGrabs()
    {
        var me = Leveled("wizard", 9, "conjure-elemental");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c);
        var fire = Casts(c, "Conjure Elemental").First(a => a.Label.Contains("Fire") && a.Area!.Targets.Contains(foe.Id));
        Check.True(fire.Details!.Note.Contains("同一时间只困住一个生物"), fire.Details.Note);
        engine.Resolve(c, fire.Kind, fire.Target);
        Check.True(foe.HitPoints == 50, "no save at the casting");
        engine.Resolve(c, "combat.end_turn", "");
        string log = string.Join("\n", c.Combat!.Log.TakeLast(8).Select(e => e.Text));
        Check.True(foe.HitPoints == 50 - 16 && foe.Standard!.Conditions.Contains("Restrained"), log);
        engine.Resolve(c, "combat.end_turn", "");
        log = string.Join("\n", c.Combat.Log.TakeLast(8).Select(e => e.Text));
        Check.True(foe.HitPoints == 50 - 16 - 8 && c.Combat.Log.Any(e => e.Text.Contains("8 Fire") || e.Text.Contains("8点Fire")), log);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Faithful Hound: at the start of each of the caster's turns it bites a foe beside it (DEX save or 4d8 Force); a Magic action moves it.
    public static Task FaithfulHoundBites()
    {
        var me = Leveled("wizard", 7, "mordenkainen-s-faithful-hound");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y;
        var hound = Casts(c, "Mordenkainen's Faithful Hound").First(a => a.Area!.Targets.Contains(foe.Id));
        engine.Resolve(c, hound.Kind, hound.Target);
        Check.True(foe.HitPoints == 50 && p.Standard!.Holds.Length == 0, "nothing at the casting");
        engine.Resolve(c, "combat.end_turn", "");
        string log = string.Join("\n", c.Combat!.Log.TakeLast(6).Select(e => e.Text));
        Check.True(c.Combat.ActiveActorId == p.Id && foe.HitPoints == 50 - 8, log);
        Check.True(Casts(c, "Mordenkainen's Faithful Hound").Any(a => a.Label.Contains("移动区域") && a.Details!.Cost.Contains("Magic")), "moved with an action");
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Wall of Ice: a wall may rise where a foe stands: it is moved out, then saves against 10d6 Cold; the wall then blocks.
    public static Task WallOfIceRisesUnderAFoe()
    {
        var me = Leveled("wizard", 11, "wall-of-ice");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var foe = StandardCombatTests.E(c);
        var wall = Casts(c, "Wall of Ice").First(a => a.Area!.Targets.Contains(foe.Id));
        engine.Resolve(c, wall.Kind, wall.Target);
        var cells = c.Combat!.Standard!.Zones.Single().Cells;
        string log = string.Join("\n", c.Combat.Log.TakeLast(5).Select(e => e.Text));
        Check.True(!cells.Any(xy => xy[0] == foe.X && xy[1] == foe.Y) && foe.HitPoints == 50 - 20 && CombatGeometry.Obstacle(c.Combat, cells[0][0], cells[0][1]), log);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Otiluke's Resilient Sphere: a foe that fails DEX is sealed in: it neither attacks nor takes harm from outside.
    public static Task ResilientSphereSealsAFoe()
    {
        var me = Leveled("wizard", 7, "otiluke-s-resilient-sphere", "fire-bolt");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 3; foe.Y = p.Y;
        var self = Casts(c, "Otiluke's Resilient Sphere").First(a => a.Label.Contains(p.Name));
        Check.True(!self.Details!.Note.Contains("豁免（DC"), self.Details.Note);
        var sphere = Casts(c, "Otiluke's Resilient Sphere").First(a => a.Label.Contains(foe.Name));
        engine.Resolve(c, sphere.Kind, sphere.Target);
        engine.Resolve(c, "combat.end_turn", "");
        string log = string.Join("\n", c.Combat!.Log.TakeLast(6).Select(e => e.Text));
        Check.True(!c.Combat.Log.Any(e => e.ActorId == foe.Id && e.Attack is not null), log);
        foe.X = p.X + 3; foe.Y = p.Y;
        engine = new CombatEngine(new StandardMarkTests.Script(18));
        var bolt = Adventure.Choices(c).First(a => a.Kind == "combat.cast" && a.Label.StartsWith("Fire Bolt /", StringComparison.Ordinal));
        engine.Resolve(c, bolt.Kind, bolt.Target);
        Check.True(foe.HitPoints == 50 && c.Combat.Log.Any(e => e.Text.Contains("挡住了对")), string.Join("\n", c.Combat.Log.TakeLast(4).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Levitate: the foe hangs in the air, unable to move, and it and the caster next to it can't reach each other.
    public static Task LevitateLiftsOutOfReach()
    {
        var me = Leveled("wizard", 3, "levitate");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); foe.X = p.X + 1; foe.Y = p.Y; int hp = p.HitPoints;
        var lift = Casts(c, "Levitate").First(a => a.Label.Contains(foe.Name));
        engine.Resolve(c, lift.Kind, lift.Target);
        Check.True(!Adventure.Choices(c).Any(a => a.Label.StartsWith("徒手打击", StringComparison.Ordinal)), "out of reach");
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(p.HitPoints == hp && foe.X == p.X + 1, string.Join("\n", c.Combat!.Log.TakeLast(6).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Antilife Shell: the foe can't cross into the 10 feet around the caster.
    public static Task AntilifeShellKeepsOut()
    {
        var me = Leveled("druid", 9, "antilife-shell");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); p.X = 0; p.Y = 2; foe.X = 5; foe.Y = 2; int hp = p.HitPoints;
        var shell = Casts(c, "Antilife Shell").Single();
        engine.Resolve(c, shell.Kind, shell.Target);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(p.HitPoints == hp && foe.X >= 3 && c.Combat!.Standard!.Zones.Length == 1, string.Join("\n", c.Combat!.Log.TakeLast(6).Select(e => e.Text)));
        // Walking up to it presses the edge over the foe: the spell ends.
        foe.X = 3;
        Check.True(!CombatGeometry.Steps(c.Combat, foe).Any(xy => xy.X == 2), "the edge holds");
        var step = Adventure.Choices(c).First(a => a.Label == "移动至 1,2");
        engine.Resolve(c, step.Kind, step.Target);
        Check.True(c.Combat.Standard!.Zones.Length == 0 && c.Character!.Concentration is null, string.Join("\n", c.Combat.Log.TakeLast(4).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Arcane Vigor: two Hit Point Dice rolled and expended, their total plus the spellcasting modifier regained.
    public static Task ArcaneVigorSpendsHitDice()
    {
        var me = Leveled("wizard", 3, "arcane-vigor");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 3, 4)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c);
        Check.True(Casts(c, "Arcane Vigor").Length == 0, "not while unhurt");
        p.HitPoints = 2; c.Character = c.Character! with { HitPoints = 2 };
        int dice = CharacterEngine.Value(c.Character, "Hit Dice (d6)"), mod = CharacterEngine.Ability(c.Character, "intelligence");
        var vigor = Casts(c, "Arcane Vigor").Single();
        engine.Resolve(c, vigor.Kind, vigor.Target);
        Check.True(p.HitPoints == Math.Min(p.MaxHitPoints, 2 + 3 + 4 + mod) && CharacterEngine.Value(c.Character!, "Hit Dice (d6)") == dice - 2,
            string.Join("\n", c.Combat!.Log.TakeLast(3).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Cordon of Arrows: a foe coming within 30 feet is shot (DEX save or 2d4), one of four arrows spent.
    public static Task CordonOfArrowsShoots()
    {
        var me = Leveled("ranger", 5, "cordon-of-arrows");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); p.X = 0; p.Y = 2; foe.X = 6; foe.Y = 2;
        var cordon = Casts(c, "Cordon of Arrows").Single();
        Check.True(cordon.Details!.Note.Contains("共4支箭"), cordon.Details.Note);
        engine.Resolve(c, cordon.Kind, cordon.Target);
        engine.Resolve(c, "combat.end_turn", "");
        var zone = c.Combat!.Standard!.Zones.Single();
        Check.True(foe.HitPoints == 50 - 4 && zone.Dealt == 1, string.Join("\n", c.Combat.Log.TakeLast(6).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Dispel Evil and Good: a fiend's attacks have Disadvantage; Dismissal sends it home on a failed save and ends the spell.
    public static Task DispelEvilAndGoodDismisses()
    {
        var me = Leveled("cleric", 9, "dispel-evil-and-good");
        var c = StandardMarkTests.Fight(me);
        c.Adventure = StandardAreaTests.WithEnemies(StandardMonsters.FromStats("imp", "小鬼", 4, 2, "monster:xmm:imp", MonsterStatsTests.Raider() with { Type = "fiend" }, "engage"));
        ContentValidator.Validate(c.Adventure); StandardMarkTests.current = c;
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = c.Combat!.Units.Single(u => u.Team != "party"); foe.X = p.X + 1; foe.Y = p.Y;
        var ward = Casts(c, "Dispel Evil and Good").Single();
        engine.Resolve(c, ward.Kind, ward.Target);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.Kind == "attack" && e.ActorId == foe.Id && e.Attack is { Mode: "disadvantage", Why: "目标受防护" }), string.Join("\n", c.Combat.Log.TakeLast(5).Select(e => e.Text)));
        foe.X = p.X + 1; foe.Y = p.Y;
        var dismiss = Adventure.Choices(c).First(a => a.Label.Contains("驱逐"));
        engine.Resolve(c, dismiss.Kind, dismiss.Target);
        Check.True(foe.Withdrawn && c.Character!.Concentration is null, string.Join("\n", c.Combat.Log.TakeLast(5).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Blindness/Deafness: the caster picks the condition.
    public static Task BlindnessOrDeafness()
    {
        var me = Leveled("wizard", 3, "blindness-deafness");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var casts = Casts(c, "Blindness/Deafness");
        Check.True(casts.Any(a => a.Label.Contains("目盲")) && casts.Any(a => a.Label.Contains("耳聋")), string.Join(";", casts.Select(a => a.Label)));
        var deafen = casts.First(a => a.Label.Contains("耳聋"));
        engine.Resolve(c, deafen.Kind, deafen.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Standard!.Conditions.Contains("Deafened") && !foe.Standard.Conditions.Contains("Blinded"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Hypnotic Pattern: Charmed and Incapacitated with Speed 0, until damaged or shaken awake.
    public static Task HypnoticPatternIsShakenOff()
    {
        var me = Leveled("wizard", 5, "hypnotic-pattern");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var cast = Casts(c, "Hypnotic Pattern").First(a => a.Area!.Targets.SequenceEqual(["guardian"]));
        engine.Resolve(c, cast.Kind, cast.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Standard!.Conditions.Contains("Charmed") && foe.Standard.Conditions.Contains("Incapacitated"));
        Check.True(foe.Standard.Holds.Any(h => h.Mods?.Halted == true && h.Wake));
        // Its turn passes without an action; an attack on it would wake it.
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(!c.Combat!.Log.Any(e => e.Kind == "attack" && e.ActorId == "guardian"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Ray of Enfeeblement: a failed save takes 1d8 from the damage the creature deals.
    public static Task RayOfEnfeeblementWeakens()
    {
        var me = Leveled("wizard", 3, "ray-of-enfeeblement");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var ray = Casts(c, "Ray of Enfeeblement").Single();
        engine.Resolve(c, ray.Kind, ray.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Standard!.Holds.Any(h => h.Mods?.Weakens == 8));
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.Text.Contains("伤害减少1d8")), string.Join("\n", c.Combat.Log.TakeLast(8).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Haste: doubled Speed, +2 AC, one more action for an attack; lethargy when it ends.
    public static Task HasteGivesAnAttack()
    {
        var me = Leveled("wizard", 5, "haste");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); int speed = p.MovementRemaining, ac = p.ArmorClass;
        var cast = Casts(c, "Haste").Single();
        engine.Resolve(c, cast.Kind, cast.Target);
        var choices = Adventure.Choices(c).Where(a => a.Kind == "combat.haste").ToArray();
        Check.Equal(3, choices.Length);
        // Doubled at once (30 more this turn), then the hasted Dash adds the doubled Speed.
        engine.Resolve(c, "combat.haste", "dash");
        Check.Equal(speed + 30 + 2 * 30, p.MovementRemaining);
        Check.Equal(0, Adventure.Choices(c).Count(a => a.Kind == "combat.haste"));
        engine.Resolve(c, "combat.concentration_end", "");
        Check.True(p.Standard!.Conditions.Contains("Incapacitated") && p.Standard.Holds.Any(h => h.Action == StandardCombatEngine.Lethargy));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Slow: a failed save halves Speed and leaves one attack in the monster's routine.
    public static Task SlowHalvesTheFoe()
    {
        var me = Leveled("wizard", 5, "slow");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var cast = Casts(c, "Slow").First(a => a.Area!.Targets.SequenceEqual(["guardian"]));
        engine.Resolve(c, cast.Kind, cast.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Standard!.Holds.Any(h => h.Mods?.Slowed == true && h.Mods.NoReactions));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Revivify: a companion dead less than a minute comes back with 1 HP; the diamond is used up.
    public static Task RevivifyInAFight()
    {
        var me = Leveled("cleric", 5, "revivify"); me = me with { Inventory = [.. me.Inventory, new("diamond", "Diamond", 1, false)] };
        var c = StandardMarkTests.Fight(me, StandardSpellTests.Wizard(false));
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 15, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var guest = c.Combat!.Units.Single(u => u.Id == "guest");
        guest.X = p.X; guest.Y = p.Y + 1; guest.HitPoints = 0; guest.Standard!.Dead = true; guest.Standard.Conditions = ["Dead", "Unconscious", "Prone"];
        PartyEngine.SetCharacter(c, "guest", GameLifecycle.Kill(PartyEngine.CharacterFor(c, "guest") with { HitPoints = 0 }, c.ElapsedSeconds));
        var cast = Casts(c, "Revivify").Single();
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.Equal(1, guest.HitPoints); Check.True(!guest.Standard.Dead && !GameLifecycle.Dead(c, "guest"));
        Check.True(!c.Character!.Inventory.Any(i => i.Id == "diamond"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Raise Dead, outside a fight: an hour's casting, 1 HP, and the ordeal's -4 to D20 Tests, one less after each Long Rest.
    public static Task RaiseDeadAfterAnHour()
    {
        var me = Leveled("cleric", 9, "raise-dead"); me = me with { Inventory = [.. me.Inventory, new("diamond", "Diamond", 1, false)] };
        var c = StandardCombatTests.Campaign(); c.Character = me; c.ElapsedSeconds = 100000;
        var friend = GameLifecycle.Kill(SpellCardTests.Caster("fighter", [], []) with { HitPoints = 0 }, 100000 - 86400);
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = friend }); CharacterEngine.Sync(c);
        var raise = NaturalActions.Choices(c).Single(a => a.Effect == "spell" && a.Label.StartsWith("Raise Dead", StringComparison.Ordinal));
        new CharacterPlayEngine(new RulesEngine(new StandardMarkTests.Script(10))).Resolve(c, new(Guid.NewGuid().ToString(), c.Version, "execute", raise.Key));
        var back = c.PartyMembers[0].Character!;
        Check.True(!GameLifecycle.Dead(back) && back.HitPoints == 1 && back.Ordeal == 4);
        Check.Equal(100000 + 3600L, c.ElapsedSeconds);
        Check.Equal(3, PlayResources.LongRest(back).Ordeal);
        Check.True(RulesEngine.TestModifierParts(back, "strength", "", false).Any(x => x.Kind == "ordeal" && x.Value == -4));
        // The sheet shows the numbers it rolls with.
        if (back.BuildMechanics is { } built)
        {
            var shown = WearableEquipment.Project(c, back).BuildMechanics!;
            Check.Equal(built.InitiativeBonus - 4, shown.InitiativeBonus);
            Check.Equal(RulesEngine.PassivePerception(back), shown.PassivePerception);
        }
        return Task.CompletedTask;
    }

    // Power Word Kill: at 100 HP or fewer the target dies; above that, 12d12 Psychic.
    public static Task PowerWordKillDecidesByHitPoints()
    {
        foreach (int hp in new[] { 100, 101 })
        {
            var me = Leveled("wizard", 17, "power-word-kill");
            var c = StandardMarkTests.Fight(me, save: -5);
            var engine = new CombatEngine(new StandardMarkTests.Script(20, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2)); engine.Resolve(c, "combat.start", "");
            var foe = StandardCombatTests.E(c); foe.MaxHitPoints = 200; foe.HitPoints = hp;
            var word = Casts(c, "Power Word Kill").Single();
            engine.Resolve(c, word.Kind, word.Target);
            if (hp == 100) Check.True(foe.Standard!.Dead);
            else Check.Equal(101 - 24, foe.HitPoints);
        }
        return Task.CompletedTask;
    }
    // Fire Shield: a chill shield resists Fire and answers a melee hit with Cold.
    public static Task FireShieldChill()
    {
        var me = Leveled("wizard", 7, "fire-shield");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var shield = Casts(c, "Fire Shield").Single(a => a.Label.Contains("Cold"));
        engine.Resolve(c, shield.Kind, shield.Target);
        var hold = StandardCombatTests.P(c).Standard!.Holds.Single(h => h.Action == "fire-shield");
        Check.True(hold.Mods!.Resist!.SequenceEqual(["Fire"]) && hold.Mods.Retort.Single().Type == "Cold");
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Conjure Celestial: the light heals the caster's side and sears the foes in it; the caster moves it for free once a turn.
    public static Task ConjureCelestialHealsAndSears()
    {
        var me = Leveled("cleric", 13, "conjure-celestial");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); p.HitPoints = 10; int hp = foe.HitPoints;
        var cast = Casts(c, "Conjure Celestial").First(a => a.Area!.Targets.Contains("guardian") && a.Area.Targets.Contains(p.Id));
        engine.Resolve(c, cast.Kind, cast.Target);
        Check.True(p.HitPoints > 10 && foe.HitPoints < hp, $"{p.HitPoints} {foe.HitPoints}");
        engine.Resolve(c, "combat.end_turn", "");
        var shifts = Casts(c, "Conjure Celestial").Where(a => a.Label.Contains("移动区域")).ToArray();
        Check.True(shifts.Length > 0 && shifts.All(a => a.Details!.Cost.Contains("每回合一次")));
        engine.Resolve(c, shifts[0].Kind, shifts[0].Target);
        Check.True(p.ActionAvailable && Casts(c, "Conjure Celestial").All(a => !a.Label.Contains("移动区域")));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Wall of Force: a straight wall where no one stands; nothing passes through it, and it gives total cover.
    public static Task WallOfForceBlocks()
    {
        var me = Leveled("wizard", 9, "wall-of-force");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); var foe = StandardCombatTests.E(c); var b = c.Combat!;
        // A wall along the column between the two.
        int wx = (p.X + foe.X) / 2;
        var walls = Casts(c, "Wall of Force").Where(a => a.Area!.Cells!.All(xy => xy[0] == wx)).ToArray();
        Check.True(walls.Length > 0 && walls.All(a => !a.Area!.Cells!.Any(xy => xy[0] == foe.X && xy[1] == foe.Y)));
        var wall = walls.OrderByDescending(a => a.Area!.Cells!.Count(xy => Math.Abs(xy[1] - p.Y) <= 2)).First();
        engine.Resolve(c, wall.Kind, wall.Target);
        var cell = c.Combat!.Standard!.Zones.Single().Cells.First();
        Check.True(CombatGeometry.Obstacle(b, cell[0], cell[1]));
        if (c.Combat.Standard.Zones.Single().Cells.Any(xy => xy[1] == p.Y && xy[1] == foe.Y)) Check.Equal(99, CombatGeometry.Cover(b, p, foe));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Guardian of Faith: 20 Radiant to an enemy entering or starting near it, gone after 60.
    public static Task GuardianOfFaithRunsOut()
    {
        var me = Leveled("cleric", 7, "guardian-of-faith");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var foe = StandardCombatTests.E(c); foe.MaxHitPoints = 300; foe.HitPoints = 300;
        var cast = Casts(c, "Guardian of Faith").First(a => a.Area!.Targets.SequenceEqual(["guardian"]));
        engine.Resolve(c, cast.Kind, cast.Target);
        for (int round = 0; round < 4 && c.Combat!.Standard!.Zones.Length > 0; round++) { engine.Resolve(c, "combat.end_turn", ""); }
        Check.Equal(0, c.Combat!.Standard!.Zones.Length);
        Check.True(300 - foe.HitPoints >= 60, foe.HitPoints.ToString());
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Phantasmal Killer: a failed repeated save at the end of the target's turn brings the 4d10 again.
    public static Task PhantasmalKillerHurtsOnAFailedSave()
    {
        var me = Leveled("wizard", 7, "phantasmal-killer");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var killer = Casts(c, "Phantasmal Killer").Single();
        engine.Resolve(c, killer.Kind, killer.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Standard!.Holds.Any(h => h.TurnDamageAt == "failed" && h.Mods!.Hampered));
        int hp = foe.HitPoints;
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(foe.HitPoints < hp && c.Combat!.Log.Any(e => e.Text.Contains("失败，效果持续")), string.Join("\n", c.Combat!.Log.TakeLast(6).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Otto's Irresistible Dance: Charmed and dancing in place; the dancer may spend its action to repeat the save.
    public static Task OttosDanceHoldsInPlace()
    {
        var me = Leveled("wizard", 11, "otto-s-irresistible-dance");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var dance = Casts(c, "Otto's Irresistible Dance").Single();
        engine.Resolve(c, dance.Kind, dance.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Standard!.Conditions.Contains("Charmed") && foe.Standard.Holds.Any(h => h.Mods is { Halted: true, Exposed: true }));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Banishment: off the board while the caster concentrates; back when it ends. The fight goes on meanwhile.
    public static Task BanishmentSendsAway()
    {
        var me = Leveled("wizard", 7, "banishment");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var banish = Casts(c, "Banishment").Single();
        engine.Resolve(c, banish.Kind, banish.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Withdrawn && c.Combat!.Status == "active");
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(foe.Withdrawn && c.Combat!.Status == "active");
        engine.Resolve(c, "combat.concentration_end", "");
        Check.True(!foe.Withdrawn && !foe.Standard!.Conditions.Contains("Incapacitated"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Flesh to Stone: three failed saves petrify.
    public static Task FleshToStonePetrifies()
    {
        var me = Leveled("wizard", 11, "flesh-to-stone");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        var spell = Casts(c, "Flesh to Stone").Single();
        engine.Resolve(c, spell.Kind, spell.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(foe.Standard!.Conditions.Contains("Restrained"));
        for (int i = 0; i < 3; i++) engine.Resolve(c, "combat.end_turn", "");
        Check.True(foe.Standard.Conditions.Contains("Petrified"), string.Join(",", foe.Standard.Conditions));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Regenerate takes a minute outside a fight: 4d8 + 15 now, and 1 HP at the start of each turn of a fight while it lasts.
    public static Task RegenerateOutsideAFight()
    {
        var me = Leveled("cleric", 13, "regenerate");
        var c = StandardCombatTests.Campaign(); c.Character = me with { HitPoints = 10 }; CharacterEngine.Sync(c); long at = c.ElapsedSeconds;
        var spell = NaturalActions.Choices(c).Single(a => a.Effect == "spell" && a.Label.StartsWith("Regenerate", StringComparison.Ordinal));
        new CharacterPlayEngine(new RulesEngine(new StandardMarkTests.Script(2, 2, 2, 2))).Resolve(c, new(Guid.NewGuid().ToString(), c.Version, "execute", spell.Key));
        // 4d8 [2,2,2,2] + 15, and Disciple of Life's 2 + 7.
        Check.Equal(10 + 8 + 15 + 9, c.Character!.HitPoints);
        Check.Equal(at + 60, c.ElapsedSeconds);
        Check.True(c.Character.Effects!.Any(e => e.Hold?.Mods?.TurnHeal == 1));
        return Task.CompletedTask;
    }
    // Conjure Barrage needs a weapon in hand as its material.
    public static Task ConjureBarrageNeedsAWeapon()
    {
        var me = Leveled("ranger", 9, "conjure-barrage");
        var c = StandardMarkTests.Fight(me, save: -5);
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 1)); engine.Resolve(c, "combat.start", "");
        Check.True(Casts(c, "Conjure Barrage").Length > 0 == c.Character!.Inventory.Any(i => PlayCatalog.Equipment(i.Id)?.Kind is "M" or "R"));
        return Task.CompletedTask;
    }
}
