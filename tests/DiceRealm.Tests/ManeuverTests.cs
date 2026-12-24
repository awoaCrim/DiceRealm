using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// Everyone's grapple, Hide and Ready, and a Battle Master's maneuvers.
internal static class ManeuverTests
{
    // d20s come from the script in order, then 10; every other die rolls 4 or its top face.
    private sealed class Script(params int[] d20) : IDice
    {
        private readonly Queue<int> next = new(d20);
        public int Roll(int sides) => sides == 20 ? next.Count > 0 ? next.Dequeue() : 10 : Math.Min(4, sides);
    }
    private static readonly MonsterAttack Slam = new("Slam", "拍击", true, false, 4, 5, 0, 0, [new(1, 4, 0, "Bludgeoning")], [], null);
    private static MonsterStats Beast(int ac = 12) => MonsterStatsTests.Raider() with { Size = ["M"], HitPoints = 80, ArmorClass = ac, Attacks = [Slam], SaveActions = [], Multiattack = null, Features = TestMonsters.Plain, PassivePerception = 9 };
    private static (Campaign C, CombatEngine Engine) Fight(Character hero, IDice dice, int ac = 12, (int X, int Y)? at = null, BattleCell[]? cells = null, int foes = 1)
    {
        var c = StandardCombatTests.Campaign(); c.Character = hero with { HitPoints = hero.MaxHitPoints };
        c.Adventure = StandardAreaTests.WithEnemies([.. Enumerable.Range(0, foes).Select(i => StandardMonsters.FromStats(i == 0 ? "guardian" : "other", i == 0 ? "怪物" : "另一只", (at?.X ?? 2), (at?.Y ?? 2) + i, "monster:xmm:beast", Beast(ac), "engage"))]);
        if (cells is not null) c.Adventure = c.Adventure with { Scenes = c.Adventure.Scenes.Select(s => s.Encounter is { } e ? s with { Encounter = e with { Cells = cells } } : s).ToArray() };
        ContentValidator.Validate(c.Adventure);
        var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        return (c, engine);
    }
    private static CombatUnit P(Campaign c) => StandardCombatTests.P(c);
    private static CombatUnit E(Campaign c) => StandardCombatTests.E(c);
    private static string Log(Campaign c) => string.Join("\n", c.Combat!.Log.Select(e => $"[{e.Kind}] {e.Text}")) + "\n" + string.Join("\n", Adventure.Choices(c).Select(a => a.Kind + " " + a.Target));
    private static bool Has(Campaign c, string kind, string target = "") => Adventure.Choices(c).Any(a => a.Kind == kind && a.Target == target);
    private static Character Fighter() => CharacterEngine.Create("Arden", CharacterEngine.Fighter);
    private static Character Master(params string[] known)
    {
        var ch = BuildEvaluator.Create(FullCreationTests.Complete("fighter", "dwarf", "farmer"));
        ch = AdvancementTests.Level(PlayResources.Ensure(ch), "fighter");
        ch = AdvancementTests.Level(ch, "fighter", "fighter:battle-master", g => g.Key == "optional:MV:B" ? known : null);
        return PlayCatalog.SetEquipment(ch, "flail", true);
    }

    public static Task ABystanderIsNoCover()
    {
        var (c, _) = Fight(Fighter(), new Script(20, 1, 1), foes: 2);
        CombatUnit a = P(c), z = E(c), by = c.Combat!.Units.Single(u => u.Id == "other");
        // Beside two that stand diagonally adjacent, touching the line at a corner only.
        (a.X, a.Y) = (2, 2); (z.X, z.Y) = (1, 3); (by.X, by.Y) = (2, 3);
        Check.Equal(0, CombatGeometry.Cover(c.Combat, a, z));
        // Between them it is Half Cover.
        (z.X, z.Y) = (2, 4);
        Check.Equal(2, CombatGeometry.Cover(c.Combat, a, z));
        (z.X, z.Y) = (4, 4); (by.X, by.Y) = (3, 3);
        Check.Equal(2, CombatGeometry.Cover(c.Combat, a, z));
        return Task.CompletedTask;
    }

    public static Task GrappleAndDrag()
    {
        // A free hand is needed: the starting fighter's greatsword leaves one between attacks.
        var (c, engine) = Fight(Fighter(), new Script(20, 1, 1, 10, 1));
        Check.True(Has(c, "combat.shove", "grapple/guardian"), Log(c));
        engine.Resolve(c, "combat.shove", "grapple/guardian");
        Check.True(E(c).Standard!.Conditions.Contains("Grappled") && E(c).Standard!.Holds is [{ Action: "grapple", SourceId: "player" }], Log(c));
        Check.True(!Has(c, "combat.shove", "grapple/guardian") && Has(c, "combat.shove", "release/guardian"));
        StandardCombatEngine.ValidateState(c);
        // Dragging it costs double, and it comes along into the space left behind.
        int before = P(c).MovementRemaining; var (x, y) = (P(c).X, P(c).Y);
        var step = Adventure.Choices(c).First(a => a.Kind == "combat.move" && a.Target.Split(',') is var t && Math.Max(Math.Abs(int.Parse(t[0]) - E(c).X), Math.Abs(int.Parse(t[1]) - E(c).Y)) == 2);
        engine.Resolve(c, "combat.move", step.Target);
        Check.True(P(c).MovementRemaining == before - 10 && (E(c).X, E(c).Y) == (x, y) && E(c).Standard!.Holds.Length == 1, Log(c));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.shove", "release/guardian");
        Check.True(E(c).Standard!.Holds.Length == 0 && !E(c).Standard!.Conditions.Contains("Grappled"), Log(c));
        return Task.CompletedTask;
    }

    public static Task HideStrikeAndBeFound()
    {
        var rogue = AdvancementTests.Level(PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("rogue", "dwarf", "farmer"))), "rogue");
        rogue = PlayCatalog.SetEquipment(rogue, rogue.Inventory.First(i => PlayCatalog.Equipment(i.Id) is { WeaponCategory.Length: > 0 } w && w.Properties.Contains("F")).Id, true);
        // In plain sight there is nowhere to hide.
        var (c, engine) = Fight(rogue, new Script(20, 1));
        Check.True(!Has(c, "combat.hide") && !Has(c, "combat.cunning", "hide"), Log(c));
        // Behind three-quarters cover there is: a Bonus Action for a rogue. The foe that sees no one searches.
        var wall = new[] { new BattleCell(3, 2, "three-quarters-cover"), new BattleCell(3, 1, "three-quarters-cover"), new BattleCell(3, 3, "three-quarters-cover") };
        (c, engine) = Fight(rogue, new Script(20, 1, 18, 2), at: (5, 2), cells: wall);
        Check.True(Has(c, "combat.hide") && Has(c, "combat.cunning", "hide"), Log(c));
        engine.Resolve(c, "combat.cunning", "hide");
        Check.True(P(c).Standard!.Holds is [{ Action: "hide" }] && P(c).ActionAvailable && !P(c).BonusActionAvailable, Log(c));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.Kind == "combat.search" && e.ActorId == "guardian") && P(c).Standard!.Holds.Length == 1 && !c.Combat.Log.Any(e => e.Kind == "attack"), Log(c));
        // Still unseen, it strikes with Advantage and is seen again.
        var e = E(c); (e.X, e.Y) = (P(c).X + 1, P(c).Y);
        engine.Resolve(c, "combat.attack", "guardian");
        Check.True(c.Combat.Log.Last(x => x.Kind == "attack").Attack!.Mode == "advantage" && P(c).Standard!.Holds.Length == 0, Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task AClearViewFindsTheHidden()
    {
        var wall = new[] { new BattleCell(3, 2, "three-quarters-cover"), new BattleCell(3, 1, "three-quarters-cover"), new BattleCell(3, 3, "three-quarters-cover") };
        var (c, engine) = Fight(Fighter(), new Script(20, 1, 19), at: (5, 2), cells: wall);
        engine.Resolve(c, "combat.hide", "");
        Check.True(P(c).Standard!.Holds is [{ Action: "hide" }], Log(c));
        (E(c).X, E(c).Y) = (2, 3); (P(c).X, P(c).Y) = (1, 2);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.Text.Contains("发现了")) && P(c).Standard!.Holds.Length == 0 && c.Combat.Log.Any(e => e.Kind == "attack"), Log(c));
        return Task.CompletedTask;
    }

    public static Task AReadiedAttackWaits()
    {
        var (c, engine) = Fight(Fighter(), new Script(20, 1, 19, 3), at: (5, 2));
        Check.True(Has(c, "combat.ready"), Log(c));
        engine.Resolve(c, "combat.ready", "");
        Check.True(!Has(c, "combat.ready") && !P(c).ActionAvailable);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Standard!.Wait is { Kind: "readied", ActorId: "player" } && !c.Combat.Log.Any(e => e.Kind == "attack"), Log(c));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.react", "attack");
        while (c.Combat.Standard.Wait is { Kind: "strike" }) engine.Resolve(c, "combat.react", "pass");
        Check.True(c.Combat.Log.First(e => e.Kind == "attack").ActorId == "player" && c.Combat.Log.Any(e => e.Kind == "attack" && e.ActorId == "guardian"), Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    public static Task TripAndPrecision()
    {
        var hero = Master("trip-attack", "precision-attack", "sweeping-attack");
        Check.Equal(4, CharacterEngine.Value(hero, Maneuvers.Dice));
        Check.Equal(4, CharacterEngine.Value(PlayResources.ShortRest(hero with { Resources = hero.Resources.Select(r => r.Name == Maneuvers.Dice ? r with { Current = 0 } : r).ToArray() }), Maneuvers.Dice));
        var (c, engine) = Fight(hero, new Script(20, 1, 1, 15, 1), foes: 2);
        engine.Resolve(c, "combat.attack", "guardian");
        Check.True(c.Combat!.Standard!.Wait is { Kind: "strike" } && Has(c, "combat.react", "rider/trip-attack") && !Has(c, "combat.react", "rider/precision-attack"), Log(c));
        int hp = E(c).HitPoints;
        engine.Resolve(c, "combat.react", "rider/trip-attack");
        // The one maneuver this attack may carry: nothing is left to ask, the damage falls and the target with it.
        Check.True(c.Combat.Standard.Wait is null && E(c).Standard!.Conditions.Contains("Prone") && E(c).HitPoints < hp && CharacterEngine.Value(c.Character!, Maneuvers.Dice) == 3, Log(c));
        Check.True(c.Combat.Log.Last(e => e.Kind == "attack").Attack!.Extras!.Any(x => x.Name == "绊摔攻击" && x.Rolls.Length == 1));
        StandardCombatEngine.ValidateState(c);
        // A miss by less than the die: Precision Attack makes it a hit.
        int bonus = c.Combat.Log.Last(e => e.Kind == "attack").Attack!.Modifier;
        (c, engine) = Fight(hero, new Script(20, 1, 10), ac: 10 + bonus + 3);
        engine.Resolve(c, "combat.attack", "guardian");
        Check.True(Has(c, "combat.react", "rider/precision-attack") && !Has(c, "combat.react", "rider/trip-attack"), Log(c));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.react", "rider/precision-attack");
        while (c.Combat!.Standard!.Wait is { Kind: "strike" }) engine.Resolve(c, "combat.react", "pass");
        var roll = c.Combat.Log.Last(e => e.Kind == "attack").Attack!;
        Check.True(roll.Hit && roll.Damage > 0 && roll.BonusSource!.Contains("精准攻击"), Log(c));
        // Sweeping Attack: the die goes to the foe beside it.
        (c, engine) = Fight(hero, new Script(20, 1, 1, 15), foes: 2);
        var other = c.Combat!.Units.Single(u => u.Id == "other");
        engine.Resolve(c, "combat.attack", "guardian");
        engine.Resolve(c, "combat.react", "rider/sweeping-attack/other");
        Check.True(other.HitPoints == other.MaxHitPoints - 4, Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    public static Task MenaceGoadAndRally()
    {
        var hero = Master("menacing-attack", "goading-attack", "rally");
        var (c, engine) = Fight(hero, new Script(20, 1, 15, 1));
        engine.Resolve(c, "combat.attack", "guardian"); engine.Resolve(c, "combat.react", "rider/menacing-attack");
        Check.True(E(c).Standard!.Holds is [{ Action: "menacing-attack", Ends: "source-turn-end" }] && E(c).Standard!.Conditions.Contains("Frightened"), Log(c));
        engine.Resolve(c, "combat.end_turn", ""); StandardCombatEngine.ValidateState(c);
        Check.True(E(c).Standard!.Conditions.Contains("Frightened"), "through the end of the fighter's next turn");
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(!E(c).Standard!.Conditions.Contains("Frightened"), Log(c));
        (c, engine) = Fight(hero, new Script(20, 1, 15, 1));
        engine.Resolve(c, "combat.attack", "guardian"); engine.Resolve(c, "combat.react", "rider/goading-attack");
        Check.True(E(c).Standard!.Holds is [{ Mods.Goaded: true }], Log(c));
        StandardCombatEngine.ValidateState(c);
        // Rally: a Bonus Action gives a companion the die and half the fighter's level in Temporary Hit Points.
        c = StandardCombatTests.Campaign(); c.Character = hero with { HitPoints = hero.MaxHitPoints };
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = Fighter() }); CharacterEngine.Sync(c);
        engine = new(new Script(20, 1, 1)); engine.Resolve(c, "combat.start", "");
        Check.True(Has(c, "combat.maneuver", "rally/friend0") && !Has(c, "combat.maneuver", "rally/player"), Log(c));
        engine.Resolve(c, "combat.maneuver", "rally/friend0");
        Check.True(c.Combat!.Units.Single(u => u.Id == "friend0").Standard!.TemporaryHitPoints == 5 && c.PartyMembers[0].Character!.TemporaryHitPoints == 5 &&
            !P(c).BonusActionAvailable && CharacterEngine.Value(c.Character!, Maneuvers.Dice) == 3, Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    public static Task HeroicRally()
    {
        var hero = StandardFeatureTests.Hero("fighter", 18, subclass: "fighter:champion"); int back = 5 + CharacterEngine.Ability(hero, "constitution");
        // Bloodied as the turn starts: it regains some. Above half, or at 0, nothing.
        var (c, engine) = Fight(hero, new Script(20, 1, 2, 2, 2, 2));
        int low = P(c).MaxHitPoints / 2; P(c).HitPoints = low; c.Character = c.Character! with { HitPoints = low };
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(P(c).HitPoints == low + back && c.Character!.HitPoints == low + back, Log(c));
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(P(c).HitPoints == low + back, Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    public static Task ParryAndRiposte()
    {
        var hero = Master("parry", "riposte", "rally");
        // Initiative, then the monster's hit.
        var (c, engine) = Fight(hero, new Script(20, 1, 19));
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Standard!.Wait is { Kind: "reaction" } && Has(c, "combat.react", "maneuver/parry"), Log(c));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.react", "maneuver/parry");
        Check.True(P(c).HitPoints == P(c).MaxHitPoints && CharacterEngine.Value(c.Character!, Maneuvers.Dice) == 3, Log(c));
        (c, engine) = Fight(hero, new Script(20, 1, 2, 18));
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Standard!.Wait is { Kind: "reaction" } && Has(c, "combat.react", "maneuver/riposte"), Log(c));
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.react", "maneuver/riposte");
        while (c.Combat.Standard.Wait is { Kind: "strike" }) engine.Resolve(c, "combat.react", "pass");
        Check.True(E(c).HitPoints < E(c).MaxHitPoints && c.Combat.Log.Last(e => e.Kind == "attack").Attack!.Extras!.Any(x => x.Name == "反击") && CharacterEngine.Value(c.Character!, Maneuvers.Dice) == 3, Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
}
