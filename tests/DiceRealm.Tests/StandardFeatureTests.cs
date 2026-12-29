using DiceRealm.Server.Domain;
using static DiceRealm.Tests.StandardCombatTests;

namespace DiceRealm.Tests;

// Class, species and weapon features of the player side in the standard engine.
internal static class StandardFeatureTests
{
    internal static Character Hero(string classId, int level = 1, string species = "dwarf", string subclass = "")
    {
        var ch = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete(classId, species, "sage")));
        while (ch.Level < level) ch = AdvancementTests.Level(ch, subclass: ch.Level == 2 ? subclass : "");
        return ch;
    }
    internal static Character Holding(Character ch, string main, string off = "", string[]? masteries = null, params Item[] more) =>
        EquipmentLoadout.Commit(ch with
        {
            Inventory = new[] { main, off }.Where(id => id != "").GroupBy(id => id).Select(g => new Item(g.Key, PlayCatalog.Equipment(g.Key)!.Name, g.Count(), false)).Concat(more).ToArray(),
            BuildMechanics = ch.BuildMechanics! with { Masteries = masteries ?? [] }
        }, new(main, off, "", "", "melee"));
    // The hero at (1,2) acts first against a 50 HP, AC 12 enemy at (2,2) whose saves are all +0 unless stated.
    private static Campaign Fight(Character hero, out CombatEngine engine, out SequenceDice dice, params int[] rolls) => Fight(hero, [], out engine, out dice, rolls);
    private static Campaign Fight(Character hero, Character[] friends, out CombatEngine engine, out SequenceDice dice, params int[] rolls)
    {
        var c = Campaign(); c.Character = hero;
        foreach (var (friend, i) in friends.Select((f, i) => (f, i))) c.PartyMembers.Add(new() { Id = "friend" + i, TokenHash = "test-only", Character = friend });
        c.Adventure = StandardAreaTests.WithEnemies(new ContentEnemy("guardian", "标准遭遇夹具", 2, 2, 50, 12, 20, AttackBonus: 3, DamageBonus: 1, SavingThrows: StandardAreaTests.Saves()));
        CharacterEngine.Sync(c);
        dice = new SequenceDice(new[] { 20 }.Concat(friends.Select(_ => 2)).Append(1).Concat(rolls).ToArray()); engine = new(dice); engine.Resolve(c, "combat.start", "");
        return c;
    }
    private static bool Has(Campaign c, string kind, string? target = null) => Adventure.Choices(c).Any(a => a.Kind == "combat." + kind && (target is null || a.Target == target));
    private static AttackRoll Attack(Campaign c) => c.Combat!.Log.Last(e => e.Attack is not null).Attack!;
    private static int Mod(Campaign c, string ability) => CharacterEngine.Ability(c.Character.Required(), ability);

    public static Task RageAndRecklessAttack()
    {
        var c = Fight(Holding(Hero("barbarian", 3, subclass: "barbarian:berserker"), "greataxe"), out var engine, out _, 15, 4, 7, 3, 5, 10, 18, 3);
        int rages = CharacterEngine.Value(c.Character.Required(), "Rage");
        engine.Resolve(c, "combat.rage", ""); Check.Equal(rages - 1, CharacterEngine.Value(c.Character.Required(), "Rage")); Check.True(!P(c).BonusActionAvailable);
        engine.Resolve(c, "combat.reckless", ""); Check.True(!Has(c, "reckless"));
        engine.Resolve(c, "combat.attack", "guardian"); var roll = Attack(c);
        // Advantage, Rage damage +2 and Frenzy 2d6 on the first hit.
        Check.Equal("advantage", roll.Mode); Check.Equal(Mod(c, "strength") + 2, roll.DamageModifier);
        Check.Equal("狂乱", roll.Extras!.Single().Name); Check.Equal(8, roll.Extras!.Single().Damage); Check.Equal(7 + roll.DamageModifier + 8, roll.Damage);
        Check.Equal(50 - roll.Damage, E(c).HitPoints); StandardCombatEngine.ValidateState(c);
        // The enemy's hit (1d8+1 slashing or the like) is made with advantage and halved.
        int before = P(c).HitPoints; engine.Resolve(c, "combat.end_turn", "");
        var blow = Attack(c); Check.Equal("advantage", blow.Mode); Check.True(blow.Hit); Check.Equal(before - blow.Damage / 2, P(c).HitPoints);
        // It attacked last turn, so Rage goes on; a turn without an attack ends it.
        Check.True(P(c).Standard!.RageTurnEnds == 1 && !Has(c, "cast") && Has(c, "rage", "extend")); Check.True(P(c).Standard!.Turn is null);
        engine.Resolve(c, "combat.end_turn", ""); Check.Equal(0, P(c).Standard!.RageTurnEnds); Check.True(c.Combat!.Log.Any(e => e.Kind == "rage_end"));
        return Task.CompletedTask;
    }
    public static Task SneakAttackAndRogueBonusActions()
    {
        // Alone without advantage there is no Sneak Attack; Steady Aim grants it.
        var c = Fight(Holding(Hero("rogue", 3, subclass: "rogue:thief"), "rapier"), out var engine, out _, 15, 4);
        Check.True(Has(c, "cunning", "dash") && Has(c, "cunning", "disengage") && Has(c, "steady_aim"));
        engine.Resolve(c, "combat.attack", "guardian"); Check.True(Attack(c).Extras is null);
        c = Fight(Holding(Hero("rogue", 3, subclass: "rogue:thief"), "rapier"), out engine, out _, 15, 4, 5, 6, 3);
        engine.Resolve(c, "combat.steady_aim", ""); Check.Equal(0, P(c).MovementRemaining); Check.True(!Has(c, "cunning"));
        engine.Resolve(c, "combat.attack", "guardian"); var roll = Attack(c);
        Check.Equal("advantage", roll.Mode); Check.Equal("偷袭", roll.Extras!.Single().Name); Check.True(roll.Extras!.Single().Rolls.SequenceEqual([6, 3])); Check.Equal(5 + roll.DamageModifier + 9, roll.Damage);
        Check.True(P(c).Standard!.Turn!.Sneak && !P(c).Standard!.Turn!.SteadyAim); StandardCombatEngine.ValidateState(c);
        // An ally beside the target is enough, once per turn; a greatclub never qualifies.
        c = Fight(Holding(Hero("rogue"), "rapier"), [Hero("fighter")], out engine, out _, 15, 4, 6, 15, 4);
        c.Combat!.Units.Single(u => u.Id == "friend0").X = 3; c.Combat.Units.Single(u => u.Id == "friend0").Y = 2;
        engine.Resolve(c, "combat.attack", "guardian"); Check.Equal(6, Attack(c).Extras!.Single().Damage);
        P(c).ActionAvailable = true; engine.Resolve(c, "combat.attack", "guardian"); Check.True(Attack(c).Extras is null);
        return Task.CompletedTask;
    }
    public static Task WalkingTheWholeRoute()
    {
        // Walking up to the guardian is one move; leaving its reach is announced.
        var c = Fight(Holding(Hero("fighter"), "longsword"), out var engine, out _, 2);
        int speed = P(c).MovementRemaining; P(c).X = 3; P(c).Y = 2; E(c).X = 6; E(c).Y = 2;
        var far = StandardCombatEngine.FarMoves(c);
        Check.True(far.Length > 0 && far.All(m => !Has(c, "move", m.Target))); Check.True(far.All(m => int.Parse(m.Details!.Cost.Split(' ')[0]) <= speed));
        Check.True(far.Any(m => m.Target == "5,2" && m.Details!.Cost == "10 尺移动" && m.Details.Note == ""));
        // Past an enemy in the middle: the way round its reach is taken while the movement lasts.
        E(c).X = 5; var around = StandardCombatEngine.FarMoves(c).Single(m => m.Target == "6,0"); var round = around.Details!; Check.Equal("20 尺移动", round.Cost); Check.Equal("", round.Note);
        // The page draws the same way round before the click: four steps of 5 feet, ending on the target.
        Check.Equal(4, around.Path!.Length); Check.Equal("6,0", around.Path[^1][0] + "," + around.Path[^1][1]); E(c).X = 6;
        // A model gets one walk up to the guardian, carried out without another question unless it draws an attack.
        var approach = ActionUnderstanding.Candidates(c).Single(a => a.Label == "移动到" + E(c).Name + "身旁");
        Check.Equal("5", approach.Action!.Target!.Split(',')[0]); Check.Equal("10 尺移动", approach.Details.Cost); Check.True(InputContinuation.CanExecuteDirectly(c, approach));
        StandardCombatEngine.EnableNarration(c); StandardCombatEngine.AcknowledgeNarration(c);
        var result = engine.Resolve(c, "combat.move", "5,2");
        Check.Equal(5, P(c).X); Check.Equal(speed - 10, P(c).MovementRemaining); Check.Equal(2, result.CombatLog!.Length); Check.True(Adventure.Choices(c).Length > 0);
        StandardCombatEngine.AcknowledgeWalk(c, result); Check.True(Has(c, "attack")); StandardCombatEngine.ValidateState(c);
        // The first step out of reach draws the attack, and the walk stops after it.
        var away = StandardCombatEngine.FarMoves(c).Single(m => m.Target == "3,2"); Check.True(away.Details!.Note.StartsWith("会引发借机攻击", StringComparison.Ordinal));
        // What the page needs to know of it is said in fields, not read out of the note.
        Check.True(away.Risks!.SequenceEqual(["opportunity"]) && away.Feet == int.Parse(away.Details.Cost.Split(' ')[0]) && away.Economy == "move" && around.Risks is null or []);
        Check.Equal("action", Adventure.Choices(c).First(a => a.Kind == "combat.attack").Economy!);
        Check.True(!InputContinuation.CanExecuteDirectly(c, approach with { Action = new("combat.move", "3,2") }));
        result = engine.Resolve(c, "combat.move", "3,2");
        Check.Equal(4, P(c).X); Check.True(result.CombatLog!.Any(e => e.Attack is not null)); Check.True(!E(c).ReactionAvailable);
        StandardCombatEngine.AcknowledgeWalk(c, result); Check.True(StandardCombatEngine.NarrationPending(c)); StandardCombatEngine.ValidateState(c);
        Check.Throws<GameException>(() => engine.Resolve(c, "combat.move", "40,40"));
        return Task.CompletedTask;
    }
    public static Task WalkingThroughOthers()
    {
        // A one-wide passage with a friend in it: the walk goes through to the free space beyond, never into the friend's.
        var c = Fight(Holding(Hero("fighter"), "longsword"), [Hero("rogue")], out var engine, out _, 2);
        var friend = c.Combat!.Units.Single(u => u.Id == "friend0"); int speed = P(c).MovementRemaining;
        void Corridor() => c.Combat!.Cells = [.. c.Combat.Cells.Where(x => x.Y is not (1 or 3)), .. Enumerable.Range(0, c.Combat.Width).SelectMany(x => new[] { 1, 3 }.Select(y => new BattleCell(x, y, "blocked")))];
        Corridor(); P(c).X = 1; P(c).Y = 2; friend.X = 2; friend.Y = 2; E(c).X = 6; E(c).Y = 2;
        var past = StandardCombatEngine.FarMoves(c).Single(m => m.Target == "3,2"); Check.Equal("10 尺移动", past.Details!.Cost);
        Check.True(!Has(c, "move", "2,2") && StandardCombatEngine.FarMoves(c).All(m => m.Target != "2,2"));
        // A piece dragged that way on the shared board goes through as well, but not to a stop on the friend.
        Check.Equal(1, BoardCombat.NextStop(c, ["2,2", "3,2"], 0)); Check.Equal(-1, BoardCombat.NextStop(c, ["2,2"], 0));
        engine.Resolve(c, "combat.move", "3,2"); Check.Equal(3, P(c).X); Check.Equal(speed - 10, P(c).MovementRemaining); StandardCombatEngine.ValidateState(c);
        // An enemy on its feet stops the way; an Incapacitated one is Difficult Terrain.
        E(c).X = 4; Check.True(StandardCombatEngine.FarMoves(c).All(m => m.Target != "5,2"));
        E(c).Standard!.Conditions = ["Incapacitated"]; Check.Equal("15 尺移动", StandardCombatEngine.FarMoves(c).Single(m => m.Target == "5,2").Details!.Cost);
        // A Tiny one is in nobody's way.
        E(c).Standard!.Tiny = true; Check.Equal("10 尺移动", StandardCombatEngine.FarMoves(c).Single(m => m.Target == "5,2").Details!.Cost); E(c).Standard!.Tiny = false;
        // Ending a turn in another's space leaves one Prone.
        E(c).Standard!.Conditions = []; E(c).X = 6; friend.X = 3;
        engine.Resolve(c, "combat.end_turn", ""); Check.True(P(c).Standard!.Conditions.Contains("Prone") && c.Combat!.Log.Any(e => e.Kind == "combat.crowded")); StandardCombatEngine.ValidateState(c);
        // On open ground the way is straight when a straight one costs no more.
        c = Fight(Holding(Hero("fighter"), "longsword"), out engine, out _, 2); P(c).X = 1; P(c).Y = 2; E(c).X = 6; E(c).Y = 2;
        Check.True(StandardCombatEngine.FarMoves(c).Single(m => m.Target == "4,2").Path!.All(xy => xy[1] == 2));
        return Task.CompletedTask;
    }
    public static Task LightExtraAttackNickCleaveAndPush()
    {
        // Shortsword then the off-hand dagger: a bonus action without the modifier; with Nick mastery none is spent.
        var c = Fight(Holding(Hero("fighter"), "shortsword", "dagger"), out var engine, out _, 15, 4, 15, 3);
        Check.True(!Has(c, "offhand")); engine.Resolve(c, "combat.attack", "guardian"); engine.Resolve(c, "combat.offhand", "guardian");
        Check.Equal(0, Attack(c).DamageModifier); Check.True(!P(c).BonusActionAvailable && !Has(c, "offhand")); StandardCombatEngine.ValidateState(c);
        c = Fight(Holding(Hero("fighter"), "shortsword", "dagger", ["dagger"]), out engine, out _, 15, 4, 15, 3);
        engine.Resolve(c, "combat.attack", "guardian"); engine.Resolve(c, "combat.offhand", "guardian"); Check.True(P(c).BonusActionAvailable && !Has(c, "offhand"));
        // Cleave reaches a second enemy beside the first, once, without the modifier.
        c = Fight(Holding(Hero("fighter"), "greataxe", "", ["greataxe"]), out engine, out _, 15, 4);
        engine.Resolve(c, "combat.attack", "guardian"); Check.Equal("guardian", P(c).Standard!.Turn!.CleaveFrom); Check.True(!Has(c, "cleave"));
        // Push moves ten feet straight away as a chosen mastery.
        c = Fight(Holding(Hero("fighter"), "warhammer", "", ["warhammer"]), out engine, out _, 15, 4);
        engine.Resolve(c, "combat.attack", "mastery/guardian"); Check.Equal(4, E(c).X); Check.Equal(2, E(c).Y); StandardCombatEngine.ValidateState(c);
        // Shove: the enemy saves with +0 against DC 8 + STR + proficiency.
        c = Fight(Holding(Hero("fighter"), "warhammer"), out engine, out _, 1);
        engine.Resolve(c, "combat.shove", "prone/guardian"); Check.True(E(c).Standard!.Conditions.Contains("Prone")); Check.True(!P(c).ActionAvailable);
        return Task.CompletedTask;
    }
    public static Task MonkMartialArtsAndFocus()
    {
        var monk = EquipmentLoadout.Commit(Hero("monk", 2) with { Inventory = [] }, new("", "", "", "", "melee"));
        var c = Fight(monk, out var engine, out _, 15, 4, 15, 5, 15, 6);
        int focus = CharacterEngine.Value(c.Character.Required(), "Focus Points"); Check.Equal(2, focus);
        engine.Resolve(c, "combat.unarmed", "guardian"); var roll = Attack(c);
        Check.Equal(Math.Max(Mod(c, "dexterity"), Mod(c, "strength")), roll.DamageModifier); Check.Equal(4 + roll.DamageModifier, roll.Damage);
        engine.Resolve(c, "combat.flurry", "guardian"); Check.Equal(1, P(c).Standard!.Turn!.Flurry); Check.Equal(focus - 1, CharacterEngine.Value(c.Character.Required(), "Focus Points"));
        Check.True(!Has(c, "martial_arts") && Has(c, "flurry", "guardian")); StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.flurry", "guardian"); Check.True(!Has(c, "flurry")); Check.Equal(focus - 1, CharacterEngine.Value(c.Character.Required(), "Focus Points"));
        c = Fight(monk, out engine, out _); engine.Resolve(c, "combat.patient_defense", "focus"); Check.True(P(c).Dodging && P(c).Disengaging);
        return Task.CompletedTask;
    }
    public static Task PaladinSmiteAndLayOnHands()
    {
        var paladin = Holding(Hero("paladin", 2), "longsword");
        var c = Fight(paladin, out var engine, out _, 15, 3, 4, 8, 2);
        int slots = CharacterEngine.Value(c.Character.Required(), "Spell Slots (1st)");
        engine.Resolve(c, "combat.attack", "guardian");
        Check.Equal("strike", c.Combat!.Standard!.Wait!.Kind); Check.Equal(50, E(c).HitPoints); StandardCombatEngine.ValidateState(c);
        var smite = Adventure.Choices(c).First(a => a.Label.StartsWith("至圣斩", StringComparison.Ordinal) && a.Details!.Cost.Contains("Spell Slots (1st)"));
        engine.Resolve(c, smite.Kind, smite.Target); var roll = Attack(c);
        Check.Equal(2, roll.Extras!.Single().Rolls.Length); Check.Equal("Radiant", roll.Extras!.Single().DamageType);
        Check.Equal(50 - roll.Damage, E(c).HitPoints); Check.True(!P(c).BonusActionAvailable); Check.Equal(slots - 1, CharacterEngine.Value(c.Character.Required(), "Spell Slots (1st)"));
        Check.True(c.Combat.Standard.Wait is null);
        // Declining costs nothing and resolves the same hit.
        c = Fight(paladin, out engine, out _, 15, 3); engine.Resolve(c, "combat.attack", "guardian"); engine.Resolve(c, "combat.react", "pass");
        Check.True(Attack(c).Extras is null && P(c).BonusActionAvailable); Check.Equal(slots, CharacterEngine.Value(c.Character.Required(), "Spell Slots (1st)"));
        // Lay on Hands lifts a fallen companion at touch range.
        c = Fight(paladin, [Hero("fighter") with { HitPoints = 3 }], out engine, out _);
        var friend = c.Combat!.Units.Single(u => u.Id == "friend0"); friend.X = 1; friend.Y = 1;
        Check.True(Has(c, "lay_on_hands", "friend0/1") && Has(c, "lay_on_hands", "friend0/5"));
        engine.Resolve(c, "combat.lay_on_hands", "friend0/5"); Check.Equal(8, friend.HitPoints); Check.Equal(5, CharacterEngine.Value(c.Character.Required(), "Lay on Hands"));
        StandardCombatEngine.ValidateState(c); return Task.CompletedTask;
    }
    public static Task HelpPotionEnduranceAndImprovedCritical()
    {
        var friends = new[] { Holding(Hero("fighter"), "longsword") };
        var c = Fight(Holding(Hero("cleric"), "mace", "", null, new Item("healing-draught", "治疗药水", 1, false, Magic: new("恢复 2d4+2 HP。", Potion: new(2, 4, 2)))) with { HitPoints = 1 }, friends, out var engine, out _, 3, 4, 2, 15, 4);
        engine.Resolve(c, "combat.potion", "healing-draught/player"); Check.Equal(Math.Min(P(c).MaxHitPoints, 1 + 3 + 4 + 2), P(c).HitPoints);
        Check.True(c.Character.Required().Inventory.All(i => i.Id != "healing-draught"));
        engine.Resolve(c, "combat.help", "guardian"); Check.Equal("help", E(c).Standard!.MasteryEffects.Single().Kind); StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", ""); var friend = c.Combat!.Units.Single(u => u.Id == "friend0"); friend.X = 2; friend.Y = 1;
        c.ActingActorId = "friend0"; engine.Resolve(c, "combat.attack", "guardian");
        Check.Equal("advantage", Attack(c).Mode); Check.Equal(0, E(c).Standard!.MasteryEffects.Count(e => e.Kind == "help"));
        // A fallen companion's own potion, out of their pack.
        c = Fight(Holding(Hero("cleric"), "mace"), [Hero("fighter") with { HitPoints = 1 }], out engine, out _, 3, 4);
        var fallen = c.Combat!.Units.Single(u => u.Id == "friend0"); fallen.X = 1; fallen.Y = 1;
        c.PartyMembers[0].Character = c.PartyMembers[0].Character! with { Inventory = [new Item("healing-draught", "治疗药水", 1, false, Magic: new("恢复 2d4+2 HP。", Potion: new(2, 4, 2)))] };
        Check.True(!Has(c, "potion", "healing-draught/friend0/theirs"), "Standing, he drinks his own");
        fallen.HitPoints = 0; fallen.Standard!.Conditions = ["Unconscious", "Prone"];
        engine.Resolve(c, "combat.potion", "healing-draught/friend0/theirs");
        Check.Equal(9, fallen.HitPoints); Check.True(!P(c).BonusActionAvailable && c.PartyMembers[0].Character!.Inventory.Length == 0);
        // An orc drops to 1 HP instead of 0, once.
        c = Fight(Holding(Hero("fighter", species: "orc"), "longsword") with { HitPoints = 2 }, out engine, out _, 18, 3);
        engine.Resolve(c, "combat.end_turn", ""); Check.Equal(1, P(c).HitPoints); Check.Equal(0, CharacterEngine.Value(c.Character.Required(), "Relentless Endurance"));
        // A Champion's 19 is a critical hit.
        c = Fight(Holding(Hero("fighter", 3, subclass: "fighter:champion"), "longsword"), out engine, out _, 19, 3, 4);
        engine.Resolve(c, "combat.attack", "guardian"); Check.True(Attack(c).Critical && Attack(c).DamageRolls.Length == 2);
        // Halfling Luck rerolls a natural 1.
        c = Fight(Holding(Hero("fighter", species: "halfling"), "longsword"), out engine, out _, 1, 15, 3);
        engine.Resolve(c, "combat.attack", "guardian"); Check.Equal(15, Attack(c).Selected);
        return Task.CompletedTask;
    }
    public static Task TheFallenRiseAndTheHelplessPass()
    {
        void Lay(Campaign c, params string[] conditions) { P(c).Standard!.Conditions = conditions; c.Character = c.Character.Required() with { Conditions = conditions }; }
        // Knocked down, a character is up again as its turn begins, for half its Speed, with nothing to press.
        var c = Fight(Holding(Hero("fighter"), "longsword"), out var engine, out _, 2, 2, 2, 2); E(c).X = 6; E(c).Y = 2; int speed = P(c).MovementRemaining;
        Lay(c, "Prone"); engine.Resolve(c, "combat.end_turn", "");
        Check.Equal("player", c.Combat!.ActiveActorId); Check.True(!P(c).Standard!.Conditions.Contains("Prone") && c.Combat.Log.Any(e => e.Kind == "combat.stand" && e.ActorId == "player"));
        Check.Equal(speed - speed / 2, P(c).MovementRemaining); StandardCombatEngine.ValidateState(c);
        // With no movement left to get up it strikes nobody, and the attack says why.
        c = Fight(Holding(Hero("fighter"), "longsword"), out engine, out _, 2, 2); Lay(c, "Prone"); P(c).MovementRemaining = 0;
        Check.True(!Has(c, "attack") && !Has(c, "move") && !Has(c, "shove") && !Has(c, "dash") && Has(c, "dodge") && Has(c, "end_turn"));
        Check.True(StandardCombatEngine.ClosedChoices(c).Single(a => a.Kind == "combat.attack").Details!.UnavailableReason.StartsWith("倒在地上", StringComparison.Ordinal));
        // Stunned, its turn passes by itself while a teammate can act, and it cannot speak for itself in the fight.
        c = Fight(Holding(Hero("fighter"), "longsword"), [Hero("fighter")], out engine, out _, 2, 2, 2, 2, 2, 2); E(c).X = 6; E(c).Y = 2;
        var held = c.Combat!.Units.Single(u => u.Id == "friend0"); var mate = c.PartyMembers.Single();
        held.Standard!.Conditions = ["Stunned"]; mate.Character = mate.Character.Required() with { Conditions = ["Stunned"] };
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat.ActiveActorId == "player" && c.Combat.Log.Any(e => e.Kind == "turn_lost" && e.ActorId == "friend0"), string.Join("\n", c.Combat.Log.Select(e => e.Text)));
        GameLifecycle.RequireFree(c); Lay(c, "Stunned");
        try { GameLifecycle.RequireFree(c); throw new Exception("the stunned acted"); } catch (GameException e) { Check.Equal("character_incapacitated", e.Code); }
        // What an attack would be made with is told before the click, with what gives it, and stays on the roll.
        c = Fight(Holding(Hero("fighter"), "longsword"), out engine, out _, 19, 3, 4, 4); Lay(c, "Poisoned");
        var odds = StandardCombatEngine.WithOdds(c, [Adventure.Choices(c).First(a => a.Kind == "combat.attack")]).Single();
        Check.Equal("disadvantage", odds.Edge); Check.Equal("中毒", odds.EdgeWhy);
        engine.Resolve(c, odds.Kind, odds.Target); Check.Equal("disadvantage", Attack(c).Mode); Check.Equal("中毒", Attack(c).Why);
        return Task.CompletedTask;
    }
    public static Task WinnersGetUp()
    {
        // Knocked down in a fight and still on the ground as the last foe falls: up again, with nothing to press.
        var c = Fight(Holding(Hero("fighter"), "longsword"), [Hero("fighter")], out var engine, out _, 19, 8, 8);
        var friend = c.Combat!.Units.Single(u => u.Id == "friend0"); var mate = c.PartyMembers.Single();
        E(c).HitPoints = 1; friend.Standard!.Conditions = ["Prone"]; mate.Character = mate.Character.Required() with { Conditions = ["Prone"] };
        engine.Resolve(c, "combat.attack", "guardian");
        Check.Equal("victory", c.Combat!.Status); Check.True(!mate.Character.Required().Conditions.Contains("Prone") && !friend.Standard!.Conditions.Contains("Prone"));
        Check.True(!CombatEngine.Choices(c).Any(a => a.Kind == "rest.recover")); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task CompanionHealingAndMageArmorOutsideCombat()
    {
        var c = NaturalActionTests.Fixture("cleric"); c.Character = NaturalActionTests.Healer() with { HitPoints = 1 }; var friend = Hero("fighter") with { HitPoints = 0, Conditions = ["Unconscious", "Prone"] };
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = friend });
        var cure = NaturalActions.Choices(c).First(o => o.SpellSource.Contains("cure-wounds") && o.TargetId == "friend0"); Check.True(cure.Target == friend.Name);
        new CharacterPlayEngine(new(new SequenceDice(5, 4))).Resolve(c, new("r", 1, "execute", cure.Key));
        var healed = c.PartyMembers[0].Character; Check.True(healed.HitPoints > 0 && !healed.Conditions.Contains("Unconscious") && !healed.Conditions.Contains("Prone"));
        Check.Equal(1, c.Character.Required().HitPoints);
        c = NaturalActionTests.Fixture("sorcerer"); var ch = c.Character.Required();
        c.Character = ch with { Build = ch.Build! with { PreparedSpells = ["mage-armor", "magic-missile"] }, PlayState = ch.PlayState! with { PreparedSpells = ["mage-armor", "magic-missile"] },
            Inventory = [new("component-pouch", "Component Pouch", 1, false)] };
        var armor = NaturalActions.Choices(c).First(o => o.SpellSource.Contains("mage-armor"));
        new CharacterPlayEngine(new(new SequenceDice())).Resolve(c, new("r", 1, "execute", armor.Key));
        Check.Equal(13 + Mod(c, "dexterity"), c.Character.Required().ArmorClass); Check.True(NaturalActions.Choices(c).Any(o => o.SpellSource.Contains("mage-armor")));
        return Task.CompletedTask;
    }
}
