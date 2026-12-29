namespace DiceRealm.Server.Domain;

public sealed partial class StandardCombatEngine
{
    // The mastery this character may use with the weapon, from the build catalogue; "" without it.
    private static string WeaponMastery(Character ch, string weapon) => weapon != "unarmed" && Mastery(ch, weapon) &&
        PlayCatalog.Equipment(weapon)?.Mastery is { Length: > 0 } names ? names[0].ToLowerInvariant() : "";
    // Topple, Push and Slow are the player's decision and are offered as a separate choice.
    private static bool OptionalMastery(Campaign c, CombatUnit a, CombatUnit z, string? weapon = null)
    {
        weapon ??= Weapon(c, a)?.Id;
        return weapon is not null && WeaponMastery(PartyEngine.CharacterFor(c, a.Id), weapon) switch
        {
            "topple" => Npc(z) && !StandardMonsters.ConditionImmune(BoardCombat.EnemyProfile(c, z), "Prone") && StandardMonsters.Save(BoardCombat.EnemyProfile(c, z), "constitution") is not null,
            "slow" or "push" => true, _ => false
        };
    }
    private static string MasteryNote(Campaign c, CombatUnit a) => WeaponMastery(PartyEngine.CharacterFor(c, a.Id), Weapon(c, a)!.Id) switch
    {
        "topple" => "Topple：命中后目标进行CON豁免（DC8+本次攻击属性修正+熟练加值），失败倒地。",
        "slow" => "Slow：命中并实际造成伤害后，目标速度减10尺至自己下回合开始，不叠加超过10尺。",
        "push" => "Push：命中后把目标沿直线推离最多10尺，遇到障碍或其他生物停下。",
        _ => ""
    };
    private static bool HasMasteryEffect(CombatUnit target, string kind, string? source = null) =>
        Body(target).MasteryEffects.Any(e => e.Kind == kind && (source is null || e.SourceId == source));
    private static void ConsumeAttackMasteries(CombatUnit attacker, CombatUnit defender)
    {
        Body(attacker).MasteryEffects = Body(attacker).MasteryEffects.Where(e => e.Kind != "sap").ToArray();
        Body(defender).MasteryEffects = Body(defender).MasteryEffects.Where(e => !(e.Kind == "vex" && e.SourceId == attacker.Id) &&
            !(e.Kind == "help" && e.SourceId != attacker.Id && Opposed(attacker, defender))).ToArray();
    }
    private static void MasteryTurnStart(CombatState b, string source)
    {
        foreach (var u in b.Units)
            Body(u).MasteryEffects = Body(u).MasteryEffects.Where(e => e.SourceId != source || e.Kind == "vex").ToArray();
    }
    private static void MasteryTurnEnd(CombatState b, string source)
    {
        foreach (var u in b.Units)
            Body(u).MasteryEffects = Body(u).MasteryEffects.Where(e => e.SourceId != source || e.Kind != "vex" || e.TurnEndsRemaining > 1)
                .Select(e => e.SourceId == source && e.Kind == "vex" ? e with { TurnEndsRemaining = e.TurnEndsRemaining - 1 } : e).ToArray();
    }
    // Sap, Slow and Vex also carry Vicious Mockery, Ray of Frost and the like: same source, same expiry.
    private static void AddMasteryEffect(Campaign c, CombatUnit a, CombatUnit z, string kind)
    {
        int speed = Speed(c, z);
        Body(z).MasteryEffects = Body(z).MasteryEffects.Where(e => e.Kind != kind || e.SourceId != a.Id)
            .Append(new(kind, a.Id, kind == "vex" ? Board(c).ActiveActorId == a.Id ? 2 : 1 : 0)).ToArray();
        z.MovementRemaining = Math.Max(0, z.MovementRemaining - Math.Max(0, speed - Speed(c, z)) * (1 + Body(z).DashesThisTurn));
    }
    private void ApplyMastery(Campaign c, CombatUnit a, CombatUnit z, StandardStrike strike, bool hit, int dealt)
    {
        if (!hit || Body(z).Dead || Npc(a)) return;
        var ch = PartyEngine.CharacterFor(c, a.Id);
        string mastery = strike.Arm is null ? "" : WeaponMastery(ch, strike.Arm);
        if (mastery is "slow" or "topple" or "push" && !strike.UseMastery || mastery is "vex" or "slow" && dealt <= 0) return;
        if (mastery == "topple")
        {
            int dc = 8 + strike.AbilityModifier + ch.ProficiencyBonus;
            int modifier = StandardMonsters.Save(BoardCombat.EnemyProfile(c, z), "constitution")!.Value;
            int die = Roll(20); bool success = die + modifier >= dc;
            if (!success)
            {
                Prone(c, z);
            }
            Add(c, "mastery_topple", a.Id, $"{a.Name}要击倒{z.Name}：体质豁免 d20 [{die}] {modifier:+0;-0;+0} = {die + modifier} 对 DC {dc}；" + (success ? "成功，没有倒地。" : "失败，倒地。"),
                check: new("constitution", "Topple", [die], die, modifier, die + modifier, dc, success, "normal", Source: "XPHB", TestKind: "save"), target: z.Id,
                displayText: success ? z.Name + "稳住身形，没有倒地。" : a.Name + "将" + z.Name + "击倒在地。");
        }
        else if (mastery == "push") Push(c, a, z, 2, "mastery_push", "推击");
        else if (mastery is "sap" or "slow" or "vex")
        {
            AddMasteryEffect(c, a, z, mastery);
            Add(c, "mastery_" + mastery, a.Id, mastery switch
            {
                "sap" => $"{z.Name}的攻势受挫：{z.Name}下一次攻击有劣势，至{a.Name}下回合开始。",
                "slow" => $"{z.Name}脚步变慢：速度减10尺（不叠加），至{a.Name}下回合开始。",
                _ => $"{a.Name}看准了{z.Name}的破绽：{a.Name}下一次攻击{z.Name}有优势，至{a.Name}下回合结束。"
            }, target: z.Id, displayText: mastery switch
            {
                "sap" => z.Name + "的攻势受挫，下一次攻击更难命中。",
                "slow" => z.Name + "脚步变慢。",
                _ => a.Name + "看准了" + z.Name + "的破绽。"
            });
        }
    }
}
