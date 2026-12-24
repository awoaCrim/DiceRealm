namespace DiceRealm.Server.Domain;

// A Battle Master's maneuver, spent from Superiority Dice. When: "hit" rides an attack that hit (its die is added to the damage),
// "miss" is added to an attack roll that fell short, "parry" and "riposte" are Reactions to a melee attack that hit or missed,
// "bonus" is a Bonus Action. Save and Effect: what a failed save leaves on the target. MaxSize: the largest creature it affects.
public sealed record Maneuver(string Id, string Name, string When, string Note, string Save = "", RuleEffect? Effect = null, string? MaxSize = null, bool Distracts = false);

// The maneuvers the engine settles; the others (a companion's move or attack, a disarm, the checks) are told in the chat.
public static class Maneuvers
{
    public const string Dice = "Superiority Dice";
    private static RuleEffect Leaves(string[] conditions, string ends, int push = 0, RuleMods? mods = null) =>
        new(null, [], 0, null, [], false, conditions, 0, 0, false, ends, 0, false, [], "", push, false, false, null, true, Mods: mods);
    public static readonly Dictionary<string, Maneuver> All = new Maneuver[]
    {
        new("trip-attack", "绊摔攻击", "hit", "大型或更小的目标力量豁免，失败倒地", "strength", Leaves(["Prone"], ""), "L"),
        new("menacing-attack", "威吓攻击", "hit", "目标感知豁免，失败则恐慌至你的下回合结束", "wisdom", Leaves(["Frightened"], "source-turn-end")),
        new("pushing-attack", "推击", "hit", "大型或更小的目标力量豁免，失败被推离15尺", "strength", Leaves([], "", 15), "L"),
        new("goading-attack", "挑衅攻击", "hit", "目标感知豁免，失败则攻击你以外的目标具有劣势，至你的下回合结束", "wisdom", Leaves([], "source-turn-end", mods: Rules.NoMods with { Goaded = true })),
        new("distracting-strike", "扰乱打击", "hit", "同伴对它的下一次攻击具有优势，至你的下回合开始", Distracts: true),
        new("sweeping-attack", "横扫攻击", "hit", "骰子改为打在它身旁的另一个敌人身上，原攻击掷骰能命中才算"),
        new("precision-attack", "精准攻击", "miss", "骰子加到这次攻击掷骰上"),
        new("parry", "格挡", "parry", "这次伤害减少骰值加力量或敏捷调整值"),
        new("riposte", "反击", "riposte", "对它进行一次近战攻击，命中时伤害加骰值"),
        new("rally", "鼓舞", "bonus", "30尺内一名同伴获得骰值加战士等级一半的临时生命"),
    }.ToDictionary(m => m.Id);

    private static AdvancementClass? Master(Character ch) => ch.Advancement?.Classes.FirstOrDefault(s => s.SubclassId == "fighter:battle-master");
    public static int Count(int level) => level >= 15 ? 6 : level >= 7 ? 5 : level >= 3 ? 4 : 0;
    public static int Die(Character ch) => Master(ch)?.Level switch { >= 18 => 12, >= 10 => 10, _ => 8 };
    public static int SaveDc(Character ch) => 8 + ch.ProficiencyBonus + Math.Max(CharacterEngine.Ability(ch, "strength"), CharacterEngine.Ability(ch, "dexterity"));
    // The known ones of this kind, while a die is left.
    public static Maneuver[] Ready(Character ch, string when) => Master(ch) is { } master && CharacterEngine.Value(ch, Dice) > 0
        ? master.OptionalFeatures.Select(id => All.GetValueOrDefault(id)).OfType<Maneuver>().Where(m => m.When == when).ToArray() : [];
}

public sealed partial class StandardCombatEngine
{
    private static string DieCost(Character ch) => $"卓越骰 ×1（现有{CharacterEngine.Value(ch, Maneuvers.Dice)}）";

    // On the attack a wait is held for: one maneuver an attack, for a weapon or an Unarmed Strike.
    private static IEnumerable<Rider> ManeuverRiders(Campaign c, CombatUnit p, Character ch, StandardStrike strike, CombatUnit z)
    {
        if (strike.Arm is null || strike.SpellId is not null || strike.Maneuver is not null) yield break;
        int die = Maneuvers.Die(ch); string cost = DieCost(ch);
        Rider Offer(Maneuver m, string key, string label, string note) => new(Choice("combat.react", "rider/" + m.Id + key, label, z.Name, cost, note + "。"), Maneuvers.Dice, null, Maneuver: m);
        if (!strike.Roll.Hit)
        {
            if (strike.Roll.Selected == 1 || strike.Roll.Total + die < Armor(c, p, z)) yield break;
            foreach (var m in Maneuvers.Ready(ch, "miss")) yield return Offer(m, "", $"{m.Name} · 攻击+1d{die}", m.Note);
            yield break;
        }
        foreach (var m in Maneuvers.Ready(ch, "hit"))
        {
            if (m.Id == "sweeping-attack")
            {
                foreach (var other in Swept(c, p, z, strike)) yield return Offer(m, "/" + other.Id, $"{m.Name} / {other.Name} · {die}面骰", $"{other.Name}受1d{die}伤害");
                continue;
            }
            if (m.Save != "" && Npc(z) && StandardMonsters.Save(BoardCombat.EnemyProfile(c, z), m.Save) is null) continue;
            yield return Offer(m, "", $"{m.Name} · 伤害+1d{die}", m.Note + (m.Save == "" ? "" : $"（DC{Maneuvers.SaveDc(ch)}）"));
        }
    }
    // Sweeping Attack: another foe within 5 feet of the one hit and in reach, whom the same roll would hit.
    private static CombatUnit[] Swept(Campaign c, CombatUnit p, CombatUnit z, StandardStrike strike) => strike.Mode is not null ? [] : Board(c).Units.Where(u =>
        u.Id != z.Id && Opposed(u, p) && !u.Withdrawn && !Body(u).Dead && CombatGeometry.Distance(u, z) <= 5 && CanMelee(c, p, u) && strike.Roll.Total >= Armor(c, p, u)).ToArray();

    private void UseManeuver(Campaign c, CombatUnit p, StandardCombatStep step, Maneuver m, string key)
    {
        var ch = PartyEngine.CharacterFor(c, p.Id); int die = Maneuvers.Die(ch); var z = Unit(c, step.TargetId);
        Spend(c, p, Maneuvers.Dice, 1);
        void Tell(string text) => Add(c, "combat.react", p.Id, $"{m.Name}：消耗1颗卓越骰，{text}。", target: z.Id, displayText: $"{p.Name}使出「{m.Name}」。");
        if (m.When == "miss")
        {
            int rolled = Roll(die); var strike = step.Strike!; var roll = strike.Roll; int total = roll.Total + rolled; bool hit = total >= Armor(c, p, z);
            Tell($"攻击掷骰+1d{die} [{rolled}] = {total}，" + (hit ? "命中" : "仍未命中"));
            ch = PartyEngine.CharacterFor(c, p.Id);
            // The hit it makes of the miss carries what a hit does: Savage Attacker, the fighting style, the extra damage.
            var arm = Weapon(c, p) is { } held && held.Id == strike.Arm ? held : strike.Arm == "unarmed" ? Unarmed(c, p) : Profile(ch, strike.Arm!, false);
            roll = roll with { Modifier = roll.Modifier + rolled, Total = total, Hit = hit, Graze = roll.Graze && !hit, BonusRolls = [.. roll.BonusRolls ?? [], rolled],
                BonusSource = string.Join("、", new[] { roll.BonusSource, m.Name }.Where(x => !string.IsNullOrEmpty(x))) };
            step.Strike = strike with { Roll = roll, Maneuver = m.Id, GrazeDamage = hit ? 0 : strike.GrazeDamage,
                Savage = hit && strike.Arm != "unarmed" && Feat(ch, "savage-attacker") && !p.SavageAttackerUsed,
                GreatWeaponFighting = hit && strike.Mode is null && arm is { TwoHands: true, Ranged: false } && Feat(ch, "great-weapon-fighting"),
                Extra = hit && arm is not null ? FeatureDamage(c, p, z, ch, arm, roll, AttackAbility(ch, p, arm) == "strength") : null };
            return;
        }
        Tell(key.Contains('/') ? $"波及{Unit(c, key[(key.IndexOf('/') + 1)..]).Name}" : $"伤害+1d{die}" + (m.Save == "" ? "" : $"，伤害后目标{Ability3(m.Save)}豁免"));
        step.Strike = step.Strike! with { Maneuver = key, Extra = m.Id == "sweeping-attack" ? step.Strike.Extra : [.. step.Strike.Extra ?? [], new(m.Name, 1, die, 0, step.Strike.DamageType)] };
    }
    // After the damage of the hit it rode.
    private void ManeuverLands(Campaign c, CombatUnit p, CombatUnit z, StandardStrike strike)
    {
        string id = strike.Maneuver!.Split('/')[0]; var m = Maneuvers.All[id]; var ch = PartyEngine.CharacterFor(c, p.Id);
        if (id == "sweeping-attack")
        {
            var other = Unit(c, strike.Maneuver[(id.Length + 1)..]);
            if (Body(other).Dead || other.Withdrawn) return;
            int die = Maneuvers.Die(ch), rolled = Roll(die);
            Add(c, "maneuver", p.Id, $"{m.Name} / {other.Name}：1d{die} [{rolled}] {strike.DamageType}。", target: other.Id, displayText: $"{p.Name}的攻势扫到了{other.Name}。");
            Damage(c, other, p.Id, rolled, strike.DamageType);
            return;
        }
        if (Body(z).Dead || z.Withdrawn) return;
        if (m.Distracts)
        {
            AddMasteryEffect(c, p, z, "help");
            Add(c, "maneuver", p.Id, $"{m.Name}：同伴对{z.Name}的下一次攻击具有优势，至{p.Name}的下回合开始。", target: z.Id, displayText: $"{z.Name}的注意力被{p.Name}牵住了。");
            return;
        }
        if (m.Effect is null || !Fits(c, z, m.MaxSize)) return;
        int dc = Maneuvers.SaveDc(ch); var check = OwnSave(c, z, m.Save, dc, magic: false);
        Add(c, "maneuver", p.Id, $"{m.Name} / {z.Name}：{Ability3(m.Save)}豁免 {RollText(check)} vs DC{dc}；" + (check.Success ? "成功。" : "失败。"), check: check, target: z.Id,
            displayText: check.Success ? $"{z.Name}稳住了自己。" : $"{z.Name}没能顶住{p.Name}的{m.Name}。");
        if (!check.Success) Land(c, p, z, m.Id, m.Name, m.Effect, []);
    }

    // ── Reactions: Parry as a melee attack hits, Riposte as one misses ──
    private static IEnumerable<ActionChoice> ManeuverReactions(Campaign c, CombatUnit p, string trigger, string foeId)
    {
        if (Npc(p) || trigger is not ("hit" or "missed") || !Reacts(p)) yield break;
        var step = c.StandardCombatFlow!.Steps.FirstOrDefault(s => s.TargetId == p.Id && s.Kind == (trigger == "hit" ? "hit" : "missed"));
        if (step is null || trigger == "hit" && (step.Strike is not { Mode: null, SpellId: null } || step.Strike.Parried > 0)) yield break;
        var ch = PartyEngine.CharacterFor(c, p.Id); var foe = Unit(c, foeId); int die = Maneuvers.Die(ch);
        foreach (var m in Maneuvers.Ready(ch, trigger == "hit" ? "parry" : "riposte"))
            if (m.When == "parry" || CanMelee(c, p, foe))
                yield return Choice("combat.react", "maneuver/" + m.Id, $"{m.Name} / {foe.Name} · 1d{die}", foe.Name, "1反应 + " + DieCost(ch), m.Note + "。");
    }
    private void ReactManeuver(Campaign c, CombatUnit p, StandardCombatStep step, string id)
    {
        var ch = PartyEngine.CharacterFor(c, p.Id); var foe = Unit(c, step.ActorId); int die = Maneuvers.Die(ch);
        p.ReactionAvailable = false; Spend(c, p, Maneuvers.Dice, 1);
        if (id == "parry")
        {
            int rolled = Roll(die), less = Math.Max(0, rolled + Math.Max(CharacterEngine.Ability(ch, "strength"), CharacterEngine.Ability(ch, "dexterity")));
            step.Strike = step.Strike! with { Parried = less };
            Add(c, "combat.react", p.Id, $"格挡：反应，消耗1颗卓越骰，1d{die} [{rolled}]，这次伤害减少{less}点。", target: foe.Id, displayText: $"{p.Name}架开了{foe.Name}的攻势。");
            return;
        }
        Add(c, "combat.react", p.Id, "反击：反应，消耗1颗卓越骰，进行一次近战攻击。", target: foe.Id, displayText: $"{p.Name}抓住破绽反击。");
        Attack(c, p, foe, false);
        if (c.StandardCombatFlow!.Steps[0] is { Kind: "hit", Strike: { Roll.Hit: true } strike } answer)
            answer.Strike = strike with { Maneuver = "riposte", Extra = [.. strike.Extra ?? [], new("反击", 1, die, 0, strike.DamageType)] };
    }

    private static IEnumerable<ActionChoice> RallyChoices(Campaign c, CombatUnit p, Character ch) => !p.BonusActionAvailable ? [] :
        Maneuvers.Ready(ch, "bonus").SelectMany(m => Board(c).Units.Where(z => z.Id != p.Id && !Opposed(z, p) && Able(z) && CombatGeometry.Distance(p, z) <= 30 && Sees(c, z, p))
            .Select(z => Choice("combat.maneuver", m.Id + "/" + z.Id, m.Name + " / " + z.Name, z.Name, "1附赠动作 + " + DieCost(ch), $"获得1d{Maneuvers.Die(ch)}+{Level(ch, "fighter") / 2}点临时生命。") with { Aim = z.Id }));
    private void Rally(Campaign c, CombatUnit p, CombatUnit z)
    {
        var ch = PartyEngine.CharacterFor(c, p.Id); int die = Maneuvers.Die(ch), rolled = Roll(die), gained = rolled + Level(ch, "fighter") / 2;
        p.BonusActionAvailable = false; Spend(c, p, Maneuvers.Dice, 1);
        Body(z).TemporaryHitPoints = Math.Max(Body(z).TemporaryHitPoints, gained); SyncCharacter(c, z);
        Add(c, "maneuver", p.Id, $"鼓舞：消耗1颗卓越骰，1d{die} [{rolled}]，{z.Name}的临时HP为{Body(z).TemporaryHitPoints}。", target: z.Id, displayText: $"{p.Name}为{z.Name}鼓劲。");
    }
}
