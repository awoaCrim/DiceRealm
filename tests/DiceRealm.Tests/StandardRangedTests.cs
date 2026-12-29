using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// Player ranged, thrown and Reach weapons and weapon changes in the standard engine.
internal static class StandardRangedTests
{
    private static ActionChoice[] Attacks(Campaign c) => Adventure.Choices(c).Where(a => a.Kind == "combat.attack").ToArray();
    internal static Campaign Armed(CharacterLoadout loadout, params Item[] inventory)
    {
        var c = StandardCombatTests.Campaign();
        c.Character = EquipmentLoadout.Commit(PlayResources.Ensure(c.Character.Required()) with { Inventory = inventory }, loadout);
        CharacterEngine.Sync(c);
        return c;
    }
    private static Campaign Bow(out CombatEngine engine, out SequenceDice dice, int enemyX, params int[] rolls)
    {
        var c = Armed(new("greatsword", "", "longbow", "", "ranged"), new Item("greatsword", "Greatsword", 1, false), new Item("longbow", "Longbow", 1, false),
            new Item("arrows-20", "Arrows (20)", 1, false));
        dice = new SequenceDice(new[] { 20, 1 }.Concat(rolls).ToArray()); engine = new(dice); engine.Resolve(c, "combat.start", "");
        // The standard arena is seven cells wide; far shots need a longer (unvalidated) board.
        c.Combat!.Width = 140; StandardCombatTests.E(c).X = enemyX;
        return c;
    }
    private static AttackRoll Roll(Campaign c) => c.Combat!.Log.Last(e => e.Kind == "attack").Attack!;
    private static int Dex(Campaign c) => CharacterEngine.Ability(c.Character.Required(), "dexterity");

    public static Task LongbowRangeBands()
    {
        // 100 ft is inside the normal range of 150 ft.
        var c = Bow(out var engine, out var dice, 21, 15, 6, 2);
        var held = ActivityRecords.Capture(c);
        var choice = Attacks(c).Single(); Check.Equal("Longbow / 标准遭遇夹具", choice.Label);
        Check.True(choice.Details!.Note.Contains("射程150/600") && choice.Details.Cost.Contains("弹药（现有20）"));
        engine.Resolve(c, choice.Kind, choice.Target);
        var roll = Roll(c); var ch = c.Character.Required();
        Check.Equal("normal", roll.Mode); Check.True(roll.Hit); Check.Equal(Dex(c) + ch.ProficiencyBonus, roll.Modifier);
        Check.Equal(Math.Max(0, 6 + Dex(c)), roll.Damage); Check.Equal(50 - roll.Damage, StandardCombatTests.E(c).HitPoints);
        Check.Equal(5, dice.Count);
        // One arrow left the bundle; the other 19 are loose.
        Check.Equal(19, ch.Inventory.Single(i => i.Id == "arrow").Quantity); Check.True(ch.Inventory.All(i => i.Id != "arrows-20"));
        Check.True(ActivityRecords.Changes(held, c).All(x => x.Operation != "inventory" || x.Key != "arrow"));
        Check.True(c.Combat!.Log.Last(e => e.Kind == "attack").Text.Contains("以Longbow射击"));
        // 155 ft is beyond the normal range: disadvantage.
        c = Bow(out engine, out dice, 32, 17, 5, 4, 2);
        Check.True(Attacks(c).Single().Details!.Note.Contains("超出正常射程"));
        engine.Resolve(c, "combat.attack", "guardian"); roll = Roll(c);
        Check.Equal("disadvantage", roll.Mode); Check.Equal(5, roll.Selected);
        // Exactly the long range of 600 ft can still be shot at; 605 ft cannot.
        Check.Equal(1, Attacks(Bow(out _, out _, 121)).Length);
        c = Bow(out engine, out dice, 122);
        Check.Equal(0, Attacks(c).Length);
        Check.Throws<GameException>(() => engine.Resolve(c, "combat.attack", "guardian")); Check.Equal(2, dice.Count);
        return Task.CompletedTask;
    }
    public static Task RangedAttackWhileThreatened()
    {
        var c = Bow(out var engine, out var dice, 2, 15, 3, 6, 2);
        Check.True(Attacks(c).Single().Details!.Note.Contains("5尺内有能看见你的敌人，劣势"));
        engine.Resolve(c, "combat.attack", "guardian"); var roll = Roll(c);
        Check.Equal("disadvantage", roll.Mode); Check.Equal(3, roll.Selected);
        // A hostile that is incapacitated no longer threatens.
        c = Bow(out engine, out dice, 2, 15, 6, 2);
        StandardCombatTests.E(c).Standard!.Conditions = ["Incapacitated"];
        engine.Resolve(c, "combat.attack", "guardian"); Check.Equal("normal", Roll(c).Mode);
        return Task.CompletedTask;
    }
    public static Task AmmunitionIsSpentAndRunsOut()
    {
        var c = Armed(new("greatsword", "", "shortbow", "", "ranged"), new Item("greatsword", "Greatsword", 1, false), new Item("shortbow", "Shortbow", 1, false),
            new Item("arrow", "Arrow", 1, false));
        var engine = new CombatEngine(new SequenceDice(20, 1, 15, 4, 3)); engine.Resolve(c, "combat.start", ""); StandardCombatTests.E(c).X = 5;
        engine.Resolve(c, "combat.attack", "guardian");
        Check.True(c.Character.Required().Inventory.All(i => i.Id != "arrow"));
        StandardCombatTests.P(c).ActionAvailable = true; StandardCombatTests.P(c).Standard!.AttacksRemaining = 0;
        Check.Equal(0, Attacks(c).Length);
        var closed = ActionInformation.Build(c, Adventure.Choices(c)).Single(a => a.Kind == "combat.attack");
        Check.Equal("guardian", closed.Target); Check.True(closed.Details!.UnavailableReason.Contains("Arrow"));
        string before = System.Text.Json.JsonSerializer.Serialize(c);
        Check.Throws<GameException>(() => engine.Resolve(c, "combat.attack", "guardian"));
        Check.Equal(before, System.Text.Json.JsonSerializer.Serialize(c));
        StandardCombatEngine.ValidateState(c);
        // Loose arrows go first; an opened bundle never loses the rest.
        c = Armed(new("greatsword", "", "shortbow", "", "ranged"), new Item("greatsword", "Greatsword", 1, false), new Item("shortbow", "Shortbow", 1, false),
            new Item("arrow", "Arrow", 2, false), new Item("arrows-20", "Arrows (20)", 1, false));
        engine = new(new SequenceDice(20, 1, 2)); engine.Resolve(c, "combat.start", ""); StandardCombatTests.E(c).X = 5;
        engine.Resolve(c, "combat.attack", "guardian");
        Check.Equal(1, c.Character.Required().Inventory.Single(i => i.Id == "arrow").Quantity);
        Check.Equal(1, c.Character.Required().Inventory.Single(i => i.Id == "arrows-20").Quantity);
        return Task.CompletedTask;
    }
    public static Task ThrownDaggerLandsInTargetSpace()
    {
        var c = Armed(new("dagger", "", "", "", "melee"), new Item("dagger", "Dagger", 2, false));
        var dice = new SequenceDice(20, 1, 14, 3, 2); var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        // Adjacent: only the melee swing is offered. At 15 ft the dagger is thrown.
        Check.Equal(1, Attacks(c).Length); Check.True(!Attacks(c).Single().Details!.Note.Contains("投掷"));
        StandardCombatTests.E(c).X = 4; Check.True(Attacks(c).Single().Details!.Note.Contains("投掷攻击"));
        engine.Resolve(c, "combat.attack", "guardian");
        var roll = Roll(c); Check.Equal("normal", roll.Mode); Check.True(roll.Hit);
        Check.True(c.Combat!.Log.Last(e => e.Kind == "attack").Text.Contains("投掷Dagger攻击"));
        var ch = c.Character.Required(); var p = StandardCombatTests.P(c);
        var landed = p.Standard!.DroppedItems.Single(); Check.Equal("dagger", landed.Id); Check.Equal(4, landed.X); Check.Equal(2, landed.Y);
        Check.Equal("melee-main", landed.Slot); Check.Equal("", ch.PlayState!.Loadout!.MeleeMainHandId); Check.Equal(2, ch.Inventory.Single(i => i.Id == "dagger").Quantity);
        Check.Equal(0, Attacks(c).Length); StandardCombatEngine.ValidateState(c);
        // The second dagger can be drawn into the empty hand.
        p.ActionAvailable = true;
        engine.Resolve(c, "combat.switch", "assign:melee-main:dagger"); Check.Equal("dagger", PlayCatalog.ActiveWeapon(c.Character.Required())!.Id);
        StandardCombatEngine.ValidateState(c);
        // A single dagger stays where it fell until it is picked up in that space.
        c = Armed(new("dagger", "", "", "", "melee"), new Item("dagger", "Dagger", 1, false));
        engine = new(new SequenceDice(20, 1, 14, 3, 2)); engine.Resolve(c, "combat.start", ""); StandardCombatTests.E(c).X = 4;
        engine.Resolve(c, "combat.attack", "guardian"); p = StandardCombatTests.P(c);
        StandardCombatTests.E(c).X = 6; p.X = 4; p.ActionAvailable = true;
        Check.Equal(0, Attacks(c).Length); Check.Equal(0, Adventure.Choices(c).Count(a => a.Kind == "combat.switch"));
        engine.Resolve(c, "combat.pick_up", "melee-main:dagger");
        Check.Equal(0, p.Standard!.DroppedItems.Length); Check.Equal("dagger", PlayCatalog.ActiveWeapon(c.Character.Required())!.Id);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task ReachWeaponStrikesAtTenFeet()
    {
        var c = Armed(new("halberd", "", "", "", "melee"), new Item("halberd", "Halberd", 1, false));
        var dice = new SequenceDice(20, 1, 15, 6); var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        StandardCombatTests.E(c).X = 3; // 10 ft
        var choice = Attacks(c).Single(); Check.Equal("Halberd / 标准遭遇夹具", choice.Label);
        engine.Resolve(c, choice.Kind, choice.Target); var roll = Roll(c);
        Check.Equal("normal", roll.Mode); Check.True(roll.Hit); Check.Equal(1, roll.DamageRolls.Length);
        Check.Equal(50 - roll.Damage, StandardCombatTests.E(c).HitPoints); StandardCombatEngine.ValidateState(c);
        StandardCombatTests.E(c).X = 4; StandardCombatTests.P(c).ActionAvailable = true; // 15 ft
        Check.Equal(0, Attacks(c).Length);
        // A 5-ft weapon never reaches 10 ft.
        var sword = Armed(new("longsword", "", "", "", "melee"), new Item("longsword", "Longsword", 1, false));
        new CombatEngine(new SequenceDice(20, 1)).Resolve(sword, "combat.start", ""); StandardCombatTests.E(sword).X = 3;
        Check.Equal(0, Attacks(sword).Length);
        return Task.CompletedTask;
    }
    public static Task LoadingAllowsOneShotPerAction()
    {
        var c = Armed(new("", "", "light-crossbow", "", "ranged"), new Item("light-crossbow", "Light Crossbow", 1, false), new Item("bolts-20", "Bolts (20)", 1, false));
        var engine = new CombatEngine(new SequenceDice(20, 1, 15, 4, 3)); engine.Resolve(c, "combat.start", ""); StandardCombatTests.E(c).X = 5;
        // Two attacks of an Attack action are left (Extra Attack); Loading ends them after one bolt.
        StandardCombatTests.P(c).ActionAvailable = false; StandardCombatTests.P(c).Standard!.AttacksRemaining = 2;
        Check.True(Attacks(c).Length == 1); engine.Resolve(c, "combat.attack", "guardian");
        Check.Equal(0, StandardCombatTests.P(c).Standard!.AttacksRemaining); Check.Equal(0, Attacks(c).Length);
        return Task.CompletedTask;
    }
    public static Task SwitchingSetsInAFight()
    {
        var c = Armed(new("longsword", "shield", "longbow", "", "melee"), new Item("longsword", "Longsword", 1, false), new Item("shield", "Shield", 1, false),
            new Item("longbow", "Longbow", 1, false), new Item("arrow", "Arrow", 5, false));
        var engine = new CombatEngine(new SequenceDice(20, 1, 15, 4, 12)); engine.Resolve(c, "combat.start", "");
        var p = StandardCombatTests.P(c); int armor = p.ArmorClass;
        // Putting the shield away is a Utilize action, not the free change.
        var toBow = Adventure.Choices(c).Single(a => a.Kind == "combat.switch" && a.Target == "set:ranged");
        Check.True(toBow.Details!.Cost.Contains("Utilize"));
        engine.Resolve(c, toBow.Kind, toBow.Target);
        Check.Equal("longbow", PlayCatalog.ActiveWeapon(c.Character.Required())!.Id); Check.True(!p.ActionAvailable);
        Check.Equal(armor - 2, p.ArmorClass); Check.Equal(p.ArmorClass, c.Character.Required().ArmorClass);
        StandardCombatEngine.ValidateState(c);
        // Back to the sword and shield costs the action again; the free change is for sets without a shield.
        p.ActionAvailable = true;
        Check.True(Adventure.Choices(c).Any(a => a.Kind == "combat.switch" && a.Target == "set:melee"));
        // Free change: a bow and a sword with no shield involved.
        c = Armed(new("longsword", "", "longbow", "", "melee"), new Item("longsword", "Longsword", 1, false), new Item("longbow", "Longbow", 1, false), new Item("arrow", "Arrow", 5, false));
        engine = new(new SequenceDice(20, 1, 15, 4, 3)); engine.Resolve(c, "combat.start", ""); p = StandardCombatTests.P(c); StandardCombatTests.E(c).X = 5;
        Check.Equal(0, Attacks(c).Count(a => a.Label.StartsWith("Longbow", StringComparison.Ordinal)));
        var free = Adventure.Choices(c).Single(a => a.Kind == "combat.switch" && a.Target == "set:ranged"); Check.True(free.Details!.Cost.Contains("免费"));
        engine.Resolve(c, free.Kind, free.Target);
        Check.True(p.ActionAvailable); Check.Equal("longbow", PlayCatalog.ActiveWeapon(c.Character.Required())!.Id);
        // One change before each attack: no second one until an attack is made.
        Check.True(!Adventure.Choices(c).Any(a => a.Kind == "combat.switch"));
        Check.Throws<GameException>(() => engine.Resolve(c, "combat.switch", "set:melee"));
        engine.Resolve(c, "combat.attack", "guardian"); Check.True(Roll(c).Hit);
        p.ActionAvailable = true;
        Check.True(Adventure.Choices(c).Any(a => a.Kind == "combat.switch" && a.Target == "set:melee"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task ArcheryAndDueling()
    {
        Character Fighter(string style, CharacterLoadout loadout, params Item[] inventory)
        {
            var ch = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("fighter", "human", "soldier")));
            ch = ch with { Inventory = inventory, BuildMechanics = ch.BuildMechanics! with { Feats = style == "" ? [] : [style] } };
            return EquipmentLoadout.Commit(ch, loadout);
        }
        (AttackRoll Roll, Character Character) Fire(string style, CharacterLoadout loadout, params Item[] inventory)
        {
            var c = StandardCombatTests.Campaign(); c.Character = Fighter(style, loadout, inventory); CharacterEngine.Sync(c);
            var engine = new CombatEngine(new SequenceDice(20, 1, 15, 4)); engine.Resolve(c, "combat.start", ""); StandardCombatTests.E(c).X = 5;
            var choice = Attacks(c).First(); engine.Resolve(c, choice.Kind, choice.Target);
            return (Roll(c), c.Character.Required());
        }
        Item[] bow = [new Item("longbow", "Longbow", 1, false), new Item("arrow", "Arrow", 5, false)];
        var plain = Fire("", new("", "", "longbow", "", "ranged"), bow); var archer = Fire("archery", new("", "", "longbow", "", "ranged"), bow);
        Check.Equal(plain.Roll.Modifier + 2, archer.Roll.Modifier); Check.Equal(plain.Roll.DamageModifier, archer.Roll.DamageModifier);
        // Dueling adds damage with a one-handed melee weapon, alone or with a shield, not with a second weapon.
        Item[] sword = [new Item("longsword", "Longsword", 1, false), new Item("dagger", "Dagger", 1, false), new Item("shield", "Shield", 1, false)];
        var c1 = StandardCombatTests.Campaign(); c1.Character = Fighter("dueling", new("longsword", "", "", "", "melee"), sword); CharacterEngine.Sync(c1);
        var e1 = new CombatEngine(new SequenceDice(20, 1, 15, 4)); e1.Resolve(c1, "combat.start", ""); e1.Resolve(c1, "combat.attack", "guardian");
        int baseline = Roll(c1).DamageModifier;
        Check.Equal(CharacterEngine.Ability(c1.Character.Required(), "strength") + 2, baseline);
        var c2 = StandardCombatTests.Campaign(); c2.Character = Fighter("dueling", new("longsword", "shield", "", "", "melee"), sword); CharacterEngine.Sync(c2);
        var e2 = new CombatEngine(new SequenceDice(20, 1, 15, 4)); e2.Resolve(c2, "combat.start", ""); e2.Resolve(c2, "combat.attack", "guardian");
        Check.Equal(baseline, Roll(c2).DamageModifier);
        var c3 = StandardCombatTests.Campaign(); c3.Character = Fighter("dueling", new("longsword", "dagger", "", "", "melee"), sword); CharacterEngine.Sync(c3);
        var e3 = new CombatEngine(new SequenceDice(20, 1, 15, 4)); e3.Resolve(c3, "combat.start", ""); e3.Resolve(c3, "combat.attack", "guardian");
        Check.Equal(baseline - 2, Roll(c3).DamageModifier);
        return Task.CompletedTask;
    }
}
