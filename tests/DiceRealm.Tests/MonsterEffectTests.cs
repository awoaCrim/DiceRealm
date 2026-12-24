using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// The server settles what a monster's stat block says its hits and save actions do: grapples and escapes,
// conditions with their saves and endings, drained Hit Point maximums, and breath weapons with their Recharge.
internal static class MonsterEffectTests
{
    private static readonly RuleEffect None = new(null, [], 0, null, [], false, [], 0, 0, false, "", 0, false, [], "", 0, false, false, null, true);
    private static MonsterStats Beast(MonsterAttack[] attacks, MonsterSaveAction[]? saves = null) => MonsterStatsTests.Raider() with
    {
        Attacks = attacks, SaveActions = saves ?? [], Multiattack = null
    };
    private static MonsterAttack Bite(RuleEffect? effect) => new("Bite", "啃咬", true, false, 4, 5, 0, 0, [new(1, 4, 0, "Piercing")], [], effect);
    // d20s come from the script in order, then 12; every other die rolls 1.
    private sealed class Script(params int[] d20) : IDice
    {
        private readonly Queue<int> next = new(d20);
        public int Roll(int sides) => sides == 20 ? next.Count > 0 ? next.Dequeue() : 12 : 1;
    }
    private static (Campaign C, CombatEngine Engine) Fight(MonsterStats stats, IDice dice, int x = 2, int y = 2, Character? hero = null)
    {
        var c = StandardCombatTests.Campaign(); c.Character = hero ?? c.Character.Required() with { HitPoints = c.Character.Required().MaxHitPoints };
        c.Adventure = StandardAreaTests.WithEnemies(StandardMonsters.FromStats("guardian", "怪物", x, y, "monster:xmm:beast", stats, "engage"));
        ContentValidator.Validate(c.Adventure);
        var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        return (c, engine);
    }
    // The monster stands beside the player, and it is the player's turn (any save the turn began with made).
    private static void Beside(Campaign c, CombatEngine engine)
    {
        while (c.Combat!.Standard!.Wait is { Kind: "area-save" }) engine.Resolve(c, "combat.area_save", "");
        if (c.Combat.ActiveActorId != "player") engine.Resolve(c, "combat.end_turn", "");
        var p = StandardCombatTests.P(c); var e = StandardCombatTests.E(c); e.X = p.X + 1; e.Y = p.Y;
    }
    private static MonsterStats With(MonsterFeatures f, params MonsterSaveAction[] saves) => Beast([Bite(null)], saves) with { Features = f };
    private static string Log(Campaign c) => string.Join("\n", c.Combat!.Log.Select(e => $"[{e.Kind}] {e.Text}"));
    private static bool Has(Campaign c, string kind, string target = "") => Adventure.Choices(c).Any(a => a.Kind == kind && a.Target == target);
    private static StandardHold[] Holds(Campaign c) => StandardCombatTests.P(c).Standard!.Holds;

    // A grappling bite: the target is held (speed 0), may try to escape with its best of Athletics or Acrobatics,
    // and the monster can't bite anyone else while it holds them.
    // Guidance on the skill the escape uses adds its die to the check.
    public static Task GuidanceHelpsTheEscape()
    {
        var hero = SpellCardTests.Caster("cleric", [], ["guidance"]);
        var grab = None with { Conditions = ["Grappled", "Restrained"], EscapeDc = 30, Grapples = 1, LocksAttack = true };
        var (c, engine) = Fight(Beast([Bite(grab)]), new Script(20, 1, 20), hero: hero with { HitPoints = hero.MaxHitPoints });
        var ch = c.Character.Required();
        string skill = RulesEngine.TestModifier(ch, "dexterity", "Acrobatics", false) > RulesEngine.TestModifier(ch, "strength", "Athletics", false) ? "Acrobatics" : "Athletics";
        var guide = Adventure.Choices(c).First(a => a.Label.StartsWith("Guidance / ", StringComparison.Ordinal) && a.Label.Contains(skill));
        engine.Resolve(c, guide.Kind, guide.Target);
        engine.Resolve(c, "combat.end_turn", "");
        if (c.Combat!.Standard!.Wait is { Kind: "concentration" }) engine.Resolve(c, "combat.concentration_save", "");
        Check.True(StandardCombatTests.P(c).Standard!.Conditions.Contains("Grappled"), Log(c));
        engine.Resolve(c, "combat.escape", "grapple");
        var check = c.Combat.Log.Last(e => e.Kind == "combat.escape").Check!;
        Check.True(check.Skill == skill && check.BonusRolls is [1] && check.BonusSource!.Contains("神导术"), Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    public static Task GrappleAndEscape()
    {
        var grab = None with { Conditions = ["Grappled", "Restrained"], EscapeDc = 30, Grapples = 1, LocksAttack = true };
        var (c, engine) = Fight(Beast([Bite(grab), new("Claw", "爪击", true, false, 4, 5, 0, 0, [new(1, 4, 0, "Slashing")], [], null)]), new Script());
        engine.Resolve(c, "combat.end_turn", "");
        var p = StandardCombatTests.P(c);
        Check.True(Holds(c) is [{ Action: "Bite", EscapeDc: 30, SourceId: "guardian" }] && p.Standard!.Conditions.Contains("Grappled") && p.Standard.Conditions.Contains("Restrained"));
        Check.True(!Adventure.Choices(c).Any(a => a.Kind == "combat.move") && Has(c, "combat.escape", "grapple"));
        engine.Resolve(c, "combat.escape", "grapple");
        Check.True(Holds(c).Length == 1 && c.Combat!.Log.Last(e => e.Kind == "combat.escape").Text.Contains("失败"));
        engine.Resolve(c, "combat.end_turn", "");
        // Holding the target with its bite, it claws instead.
        Check.True(c.Combat!.Log.Last(e => e.Kind == "attack" && e.ActorId == "guardian").Text.Contains("爪击"));
        StandardCombatEngine.ValidateState(c);
        // Knocked out, the holder lets go.
        StandardCombatTests.E(c).HitPoints = 1; engine.Resolve(c, "combat.attack", "guardian");
        Check.True(Holds(c).Length == 0 && !StandardCombatTests.P(c).Standard!.Conditions.Contains("Grappled"));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // A save rider: the player confirms the save; on a failure the condition holds and ends on a repeated save at the end of their turns.
    public static Task ConditionWithRepeatedSave()
    {
        var paralysis = None with { Save = new("constitution", 20), Conditions = ["Paralyzed"], Ends = "repeat" };
        var (c, engine) = Fight(Beast([Bite(paralysis)]), new Script(12, 12, 12, 12, 12, 12, 12, 12, 20)); c.Character = StandardCombatTests.Inspired(c.Character!);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Standard!.Wait is { Kind: "area-save" } && Has(c, "combat.area_save"));
        engine.Resolve(c, "combat.area_save", "");
        Check.True(Holds(c) is [{ Ends: "repeat", Dc: 20, Conditions: ["Paralyzed"] }] && StandardCombatTests.P(c).Standard!.Conditions.Contains("Paralyzed"));
        StandardCombatEngine.ValidateState(c);
        // Paralyzed, the player can only end the turn; the monster's hits on them are critical, and a second failed save
        // renews the effect instead of stacking it; the repeated save at the end of a turn (a 20) frees them.
        Check.True(!Has(c, "combat.attack", "guardian"));
        for (int i = 0; i < 4 && Holds(c).Length > 0 && c.Combat.Status == "active"; i++)
        {
            engine.Resolve(c, Has(c, "combat.area_save") ? "combat.area_save" : Has(c, "combat.death_save") ? "combat.death_save" : "combat.end_turn", "");
            Check.True(Holds(c).Length <= 1);
        }
        Check.True(Holds(c).Length == 0 && !StandardCombatTests.P(c).Standard!.Conditions.Contains("Paralyzed"));
        Check.True(c.Combat.Log.Any(e => e.Kind == "attack" && e.ActorId == "guardian" && e.Text.Contains("重击")));
        return Task.CompletedTask;
    }

    // Life Drain lowers the Hit Point maximum by the damage taken; a Long Rest gives it back.
    public static Task DrainUntilLongRest()
    {
        var (c, engine) = Fight(Beast([Bite(None with { Drain = true })]), new Script());
        int max = c.Character!.MaxHitPoints;
        engine.Resolve(c, "combat.end_turn", "");
        var ch = c.Character!;
        Check.True(ch.DrainedHitPoints > 0 && ch.MaxHitPoints == max - ch.DrainedHitPoints && StandardCombatTests.P(c).MaxHitPoints == ch.MaxHitPoints);
        StandardCombatEngine.ValidateState(c);
        var rested = PlayResources.LongRest(ch);
        Check.True(rested.MaxHitPoints == max && rested.DrainedHitPoints == 0);
        return Task.CompletedTask;
    }

    // A breath weapon: the monster uses it when it is worth more than its bite, every target in the line saves
    // against the same damage, and it waits for its Recharge before the next use.
    public static Task BreathWeaponRecharges()
    {
        var breath = new MonsterSaveAction("Fire Breath", "火焰吐息", 5, 0, "action", false, new("line", 30, 5, 0, null, false, false),
            None with { Save = new("dexterity", 30), Damage = [new(6, 6, 0, "Fire")], Half = true });
        var (c, engine) = Fight(Beast([Bite(null)], [breath]), new Script(), 2, 4); c.Character = StandardCombatTests.Inspired(c.Character!);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.Kind == "monster_action" && e.Text.Contains("火焰吐息")) && c.Combat.Standard!.Wait is { Kind: "area-save" });
        StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.area_save", "");
        Check.True(c.Combat.Log.Last(e => e.Kind == "area_save").Text.Contains("失败，6 Fire伤害") && StandardCombatTests.E(c).Standard!.Spent is ["Fire Breath"]);
        // Every d6 rolls 1: the breath never recharges and the monster bites instead.
        if (StandardCombatTests.P(c).HitPoints > 0)
        {
            engine.Resolve(c, "combat.end_turn", "");
            Check.True(c.Combat.Log.Any(e => e.Kind == "recharge" && e.Text.Contains("仍未就绪")) &&
                c.Combat.Log.Count(e => e.Kind == "monster_action") == 1);
        }
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // A spell from its Spellcasting: Magic Missile's four darts strike with no save, two uses a day.
    private static readonly MonsterSaveAction Missile = new("Magic Missile", "魔法飞弹", 0, 2, "action", false, new("one", 0, 0, 120, null, false, false),
        None with { Damage = [new(4, 4, 4, "Force")] }, Spell: 2);
    public static Task MonsterCastsASpell()
    {
        var (c, engine) = Fight(Beast([Bite(null)], [Missile]), new Script(20, 1), 6, 2);
        var p = StandardCombatTests.P(c); p.X = 0; p.Y = 2; int hp = p.HitPoints;
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.Kind == "monster_action" && e.Text.Contains("魔法飞弹")) && p.HitPoints == hp - 8 &&
            StandardCombatTests.E(c).Standard!.Used is ["Magic Missile"], string.Join("\n", c.Combat.Log.TakeLast(5).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Counterspell: a failed Constitution save and the spell is gone, its action spent but not its use.
    public static Task CounterspellStopsAMonstersSpell()
    {
        var me = HigherSpellTests.Leveled("wizard", 5, "counterspell");
        var (c, engine) = Fight(Beast([Bite(null)], [Missile]), new Script(20, 1, 1), 6, 2, me with { HitPoints = me.MaxHitPoints });
        var p = StandardCombatTests.P(c); p.X = 0; p.Y = 2; int hp = p.HitPoints;
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Standard!.Wait is { Kind: "reaction" }, string.Join("\n", c.Combat.Log.TakeLast(5).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        var counter = Adventure.Choices(c).Single(a => a.Kind == "combat.react" && a.Label.StartsWith("Counterspell", StringComparison.Ordinal));
        engine.Resolve(c, counter.Kind, counter.Target);
        var foe = StandardCombatTests.E(c);
        Check.True(p.HitPoints == hp && foe.Standard!.Used.Length == 0 && c.Combat.Log.Any(e => e.Text.Contains("被反制")),
            string.Join("\n", c.Combat.Log.TakeLast(6).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Globe of Invulnerability: a spell of level 5 or lower cast from outside can't reach the caster inside, so the monster doesn't cast it.
    public static Task GlobeKeepsSpellsOut()
    {
        var me = HigherSpellTests.Leveled("wizard", 11, "globe-of-invulnerability");
        var (c, engine) = Fight(Beast([Bite(null)], [Missile]), new Script(20, 1), 6, 2, me with { HitPoints = me.MaxHitPoints });
        var p = StandardCombatTests.P(c); p.X = 0; p.Y = 2;
        var globe = Adventure.Choices(c).Single(a => a.Kind == "combat.cast" && a.Label.StartsWith("Globe of Invulnerability", StringComparison.Ordinal));
        engine.Resolve(c, globe.Kind, globe.Target);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(!c.Combat!.Log.Any(e => e.Kind == "monster_action") && StandardCombatTests.E(c).Standard!.Used.Length == 0,
            string.Join("\n", c.Combat.Log.TakeLast(5).Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // A level 7 Rogue who fails against the breath takes half (Evasion): six 1s make 6, halved to 3.
    public static Task RogueEvadesTheBreath()
    {
        var breath = new MonsterSaveAction("Fire Breath", "火焰吐息", 5, 0, "action", false, new("line", 30, 5, 0, null, false, false),
            None with { Save = new("dexterity", 30), Damage = [new(6, 6, 0, "Fire")], Half = true });
        var rogue = EvasionTests.Rogue(); var (c, engine) = Fight(Beast([Bite(null)], [breath]), new Script(), 2, 4, rogue with { HitPoints = rogue.MaxHitPoints });
        int hp = StandardCombatTests.P(c).HitPoints;
        engine.Resolve(c, "combat.end_turn", "");
        while (c.Combat!.Standard!.Wait is { Kind: "area-save" }) engine.Resolve(c, "combat.area_save", "");
        Check.True(StandardCombatTests.P(c).HitPoints == hp - 3, Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Magic Resistance: Advantage on a spell's save. Legendary Resistance: a failed save becomes a success, once a day here.
    public static Task SpellSavesMeetMagicAndLegendaryResistance()
    {
        var stats = With(TestMonsters.Plain with { MagicResistance = true, LegendaryResistance = 1 });
        stats = stats with { Saves = new(stats.Saves) { ["constitution"] = -5 } };
        var (c, engine) = Fight(stats, new Script(), hero: StandardAreaTests.ThunderCaster());
        Beside(c, engine);
        var cast = StandardSpellTests.Spell(c, "Thunderclap"); engine.Resolve(c, cast.Kind, cast.Target);
        var save = c.Combat!.Log.Last(e => e.Kind == "area_save");
        Check.True(save.Check is { Mode: "advantage", Rolls.Length: 2, Success: true } && c.Combat.Log.Any(e => e.Kind == "legendary_resistance"), Log(c));
        Check.Equal(StandardCombatTests.E(c).MaxHitPoints, StandardCombatTests.E(c).HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Parry turns a melee hit aside; Uncanny Dodge halves one.
    public static Task ParryAndUncannyDodge()
    {
        var (c, engine) = Fight(With(TestMonsters.Plain with { Parry = 5 }), new Script());
        Beside(c, engine); engine.Resolve(c, "combat.attack", "guardian");
        var swing = c.Combat!.Log.Last(e => e.Kind == "attack" && e.ActorId == "player").Attack!;
        Check.True(!swing.Hit && c.Combat.Log.Any(e => e.Kind == "monster_reaction" && e.Text.Contains("格挡")) && !StandardCombatTests.E(c).ReactionAvailable, Log(c));
        Check.Equal(StandardCombatTests.E(c).MaxHitPoints - swing.Damage, StandardCombatTests.E(c).HitPoints); // a Graze still grazes
        StandardCombatEngine.ValidateState(c);
        (c, engine) = Fight(With(TestMonsters.Plain with { UncannyDodge = true }), new Script());
        Beside(c, engine); engine.Resolve(c, "combat.attack", "guardian");
        swing = c.Combat!.Log.Last(e => e.Kind == "attack" && e.ActorId == "player").Attack!;
        Check.True(swing.Hit && c.Combat.Log.Any(e => e.Kind == "monster_reaction" && e.Text.Contains("减半")), Log(c));
        Check.Equal(StandardCombatTests.E(c).MaxHitPoints - swing.Damage / 2, StandardCombatTests.E(c).HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // Pack Tactics: Advantage while an ally stands by the target. Regeneration at the start of its turns, unless fire stopped it.
    public static Task PackTacticsAndRegeneration()
    {
        var pack = With(TestMonsters.Plain with { Advantage = ["ally-near-target"], Regeneration = 3, RegenerationStoppedBy = ["Fire"] });
        var c = StandardCombatTests.Campaign(); c.Character = c.Character.Required() with { HitPoints = c.Character.Required().MaxHitPoints };
        c.Adventure = StandardAreaTests.WithEnemies(StandardMonsters.FromStats("guardian", "狼甲", 2, 2, "monster:xmm:beast", pack, "engage"),
            StandardMonsters.FromStats("other", "狼乙", 3, 2, "monster:xmm:beast", pack, "engage"));
        ContentValidator.Validate(c.Adventure);
        var engine = new CombatEngine(new Script()); engine.Resolve(c, "combat.start", "");
        Beside(c, engine);
        var p = StandardCombatTests.P(c); var ally = c.Combat!.Units.Single(u => u.Id == "other"); ally.X = p.X; ally.Y = p.Y + 1;
        engine.Resolve(c, "combat.attack", "guardian");
        int wounded = StandardCombatTests.E(c).HitPoints;
        Check.True(wounded < StandardCombatTests.E(c).MaxHitPoints);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat.Log.Any(e => e.Kind == "attack" && e.ActorId is "guardian" or "other" && e.Attack!.Mode == "advantage"), Log(c));
        Check.True(c.Combat.Log.Any(e => e.Kind == "regeneration" && e.ActorId == "guardian") && StandardCombatTests.E(c).HitPoints > wounded, Log(c));
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // A stench at the start of the player's turn, a fire aura at the end of the monster's, and a burst as it dies.
    public static Task AurasAndDeathBurst()
    {
        MonsterArea Around(int feet, bool foes = false) => new("emanation", feet, 0, 0, null, false, foes);
        var stench = new MonsterSaveAction("Stench", "恶臭", 0, 0, "near-turn-start", false, Around(5),
            None with { Save = new("constitution", 25), Conditions = ["Poisoned"], Ends = "target-turn-start", ImmuneOnSave = true });
        var aura = new MonsterSaveAction("Fire Aura", "火焰灵光", 0, 0, "own-turn-end", true, Around(5, true), None with { Damage = [new(1, 6, 1, "Fire")] });
        var burst = new MonsterSaveAction("Death Burst", "死亡爆炸", 0, 0, "death", false, Around(10),
            None with { Save = new("dexterity", 25), Damage = [new(2, 6, 0, "Fire")], Half = true });
        var (c, engine) = Fight(With(TestMonsters.Plain, stench, aura, burst), new Script());
        Beside(c, engine); c.Character = StandardCombatTests.Inspired(c.Character!);
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Combat!.Log.Any(e => e.Kind == "monster_action" && e.Text.Contains("火焰灵光")) && c.Combat.Log.Any(e => e.Kind == "damage" && e.Text.Contains("Fire")), Log(c));
        // The player's turn begins in the stench: their save first.
        Check.True(c.Combat.Standard!.Wait is { Kind: "area-save" } && c.Combat.ActiveActorId == "player", Log(c));
        engine.Resolve(c, "combat.area_save", "");
        Check.True(StandardCombatTests.P(c).Standard!.Conditions.Contains("Poisoned") && Holds(c) is [{ Ends: "target-turn-start" }]);
        StandardCombatEngine.ValidateState(c);
        StandardCombatTests.E(c).HitPoints = 1; engine.Resolve(c, "combat.attack", "guardian");
        Check.True(c.Combat.Log.Any(e => e.Kind == "monster_action" && e.Text.Contains("死亡爆炸")) && c.Combat.Standard.Wait is { Kind: "area-save" }, Log(c));
        engine.Resolve(c, "combat.area_save", "");
        Check.True(c.Combat.Log.Last(e => e.Kind == "area_save").Text.Contains("2 Fire") && c.Combat.Status == "victory", Log(c));
        return Task.CompletedTask;
    }
}
