namespace DiceRealm.Server.Domain;

// Channel Divinity in a fight (ChannelDivinity). Preserve Life heals the Bloodied up to half; Divine Spark heals a companion or makes a foe save; Turn Undead makes
// each undead foe within 30 feet save. Their saves go through the area-save step as an effect with its damage rolled.
public sealed partial class StandardCombatEngine
{
    private static string SparkType(string type) => type == "Radiant" ? "光耀" : "暗蚀";
    private static CombatUnit[] TurnTargets(Campaign c, CombatUnit p) => Board(c).Units.Where(z => Enemy(z) && !z.Withdrawn && !Body(z).Dead &&
        CombatGeometry.Distance(p, z) <= 30 && KnownTarget(c, p, z) && StandardMonsters.Is(BoardCombat.EnemyProfile(c, z), "undead") &&
        StandardMonsters.Save(BoardCombat.EnemyProfile(c, z), "wisdom") is not null).ToArray();
    // Divine Sense: celestials, fiends and undead within 60 feet are known where they are.
    private static bool Senses(Campaign c, CombatUnit observer, CombatUnit target) => !Npc(observer) && CombatGeometry.Distance(observer, target) <= 60 &&
        StandardMonsters.Is(BoardCombat.EnemyProfile(c, target), ChannelDivinity.Sensed) && ChannelDivinity.Sensing(c, PartyEngine.CharacterFor(c, observer.Id));

    private static CombatUnit[] Preservable(Campaign c, CombatUnit p) => Board(c).Units.Where(z => !Enemy(z) && !z.Withdrawn && !Body(z).Dead &&
        CombatGeometry.Distance(p, z) <= 30 && ChannelDivinity.Preservable(z.HitPoints, z.MaxHitPoints) && !Modded(z, m => m.NoHealing).Any()).ToArray();
    private static (string Id, int Amount)[] PreserveShares(Campaign c, CombatUnit p, Character ch, string first) =>
        ChannelDivinity.Preserved(ChannelDivinity.PreservePool(ch), first, Preservable(c, p).Select(z => (z.Id, z.HitPoints, z.MaxHitPoints)));

    private static IEnumerable<ActionChoice> ChannelChoices(Campaign c, CombatUnit p, Character ch)
    {
        string Cost(string action, string resource) => $"{action} + 引导神力 ×1（现有{CharacterEngine.Value(ch, resource)}）";
        if (p.ActionAvailable && !p.SurgeAction && ChannelDivinity.CanSpark(ch))
        {
            int dc = ChannelDivinity.SaveDc(ch, "cleric"); string dice = $"{ChannelDivinity.SparkDice(ch)}d8{CharacterEngine.Ability(ch, "wisdom"):+0;-0;+0}";
            string cost = Cost("1 Magic动作", ChannelDivinity.Cleric);
            foreach (var z in Board(c).Units.Where(z => z.Id != p.Id && !z.Withdrawn && !Body(z).Dead && CombatGeometry.Distance(p, z) <= 30 && Sees(c, p, z)))
            {
                if (!Npc(z) && z.HitPoints < z.MaxHitPoints)
                    yield return Choice("combat.channel", $"{ChannelDivinity.Spark}/{z.Id}/heal", "神圣火花治疗 / " + z.Name, z.Name, cost, $"恢复 {dice} HP。");
                else if (Enemy(z) && PresentedTarget(c, p, z) && StandardMonsters.Save(BoardCombat.EnemyProfile(c, z), "constitution") is not null)
                    foreach (string type in new[] { "Radiant", "Necrotic" })
                        yield return Choice("combat.channel", $"{ChannelDivinity.Spark}/{z.Id}/{type}", $"神圣火花（{SparkType(type)}）/ {z.Name}", z.Name, cost,
                            $"DC{dc} 体质豁免：失败受 {dice} {SparkType(type)}伤害，成功减半。");
            }
            if (TurnTargets(c, p) is { Length: > 0 } undead)
                yield return Choice("combat.channel", ChannelDivinity.Turn, "驱散亡灵", string.Join("、", undead.Select(u => u.Name)), cost,
                    $"30 尺内每个亡灵 DC{dc} 感知豁免：失败则恐慌并失能 1 分钟，受到伤害即结束，其回合中尽量远离你。");
        }
        if (p.ActionAvailable && !p.SurgeAction && ChannelDivinity.CanPreserve(ch))
            foreach (var z in Preservable(c, p))
                yield return Choice("combat.channel", $"{ChannelDivinity.Preserve}/{z.Id}", "维持生命 / 先治疗" + z.Name, z.Name, Cost("1 Magic动作", ChannelDivinity.Cleric),
                    string.Join("，", PreserveShares(c, p, ch, z.Id).Select(s => Unit(c, s.Id).Name + "恢复" + s.Amount + "点生命")) + "。");
        if (p.BonusActionAvailable && ChannelDivinity.CanSense(ch) && !ChannelDivinity.Sensing(c, ch))
            yield return Choice("combat.channel", ChannelDivinity.Sense, "神圣感知", p.Name, Cost("1附赠动作", ChannelDivinity.Paladin),
                "10 分钟内知晓 60 尺内天界生物、邪魔与亡灵的位置与类型。", "bonus");
    }

    private void ResolveChannel(Campaign c, CombatUnit p, string target)
    {
        var ch = c.ActingCharacter; var parts = target.Split('/');
        if (parts[0] == ChannelDivinity.Sense)
        {
            p.BonusActionAvailable = false; Spend(c, p, ChannelDivinity.Paladin, 1); ch = c.ActingCharacter;
            PartyEngine.SetCharacter(c, p.Id, ch with { Effects = [.. (ch.Effects ?? []).Where(e => e.Id != ChannelDivinity.Sense),
                new(ChannelDivinity.Sense, "Divine Sense", c.ElapsedSeconds + 600)] });
            var found = Board(c).Units.Where(z => Enemy(z) && !z.Withdrawn && !Body(z).Dead && Senses(c, p, z))
                .GroupBy(z => BoardCombat.EnemyProfile(c, z).Stats!.Type).Select(g => $"{g.Key} ×{g.Count()}").ToArray();
            Add(c, "combat.channel", p.Id, "神圣感知：10 分钟内知晓 60 尺内天界生物、邪魔与亡灵的位置与类型；此刻" + (found.Length == 0 ? "没有察觉到。" : "察觉到 " + string.Join("、", found) + "。"),
                displayText: p.Name + "敞开感知，探查周围的神圣与邪恶。");
            return;
        }
        var shares = parts[0] == ChannelDivinity.Preserve ? PreserveShares(c, p, ch, parts[1]) : [];
        p.ActionAvailable = false; Spend(c, p, ChannelDivinity.Cleric, 1);
        if (parts[0] == ChannelDivinity.Preserve)
        {
            string healedText = string.Join("，", shares.Select(s => $"{Unit(c, s.Id).Name}恢复{Heal(c, Unit(c, s.Id), s.Amount)}点生命"));
            Add(c, "combat.channel", p.Id, $"维持生命（共{ChannelDivinity.PreservePool(ch)}点）：{healedText}。", targets: shares.Select(s => s.Id).ToArray(),
                displayText: $"{p.Name}高举圣徽，生命之力涌向伤者：{healedText}。");
            return;
        }
        int dc = ChannelDivinity.SaveDc(ch, "cleric");
        if (parts[0] == ChannelDivinity.Turn)
        {
            var undead = TurnTargets(c, p);
            Add(c, "combat.channel", p.Id, $"驱散亡灵：{string.Join("、", undead.Select(u => u.Name))}进行 DC{dc} 感知豁免。", targets: undead.Select(u => u.Id).ToArray(),
                displayText: p.Name + "高举圣徽，斥退亡灵。");
            for (int i = 0; i < undead.Length; i++)
                c.StandardCombatFlow!.Steps.Insert(i, new() { Kind = "area-save", ActorId = p.Id, TargetId = undead[i].Id,
                    Area = new("", "wisdom", dc, [], false, Monster: new(ChannelDivinity.Turn, "驱散亡灵", ChannelDivinity.TurnEffect(dc), [])) });
            return;
        }
        var z = Unit(c, parts[1]);
        int[] rolls = Enumerable.Range(0, ChannelDivinity.SparkDice(ch)).Select(_ => Roll(8)).ToArray();
        int wisdom = CharacterEngine.Ability(ch, "wisdom"), total = Math.Max(0, rolls.Sum() + wisdom);
        string dice = $"{rolls.Length}d8 [{string.Join(",", rolls)}] {wisdom:+0;-0;+0} = {total}";
        if (parts[2] == "heal")
        {
            int healed = Heal(c, z, total);
            Add(c, "combat.channel", p.Id, $"神圣火花：{dice}，{z.Name}实际恢复{healed}HP。", target: z.Id,
                displayText: $"{p.Name}向{z.Name}引导神圣能量，{z.Name}恢复{healed}点生命。" + (Body(z).Conditions.Contains("Prone") ? "仍然倒地。" : ""));
            return;
        }
        Add(c, "combat.channel", p.Id, $"神圣火花：{dice} {parts[2]}；{z.Name}进行 DC{dc} 体质豁免，成功减半。", target: z.Id,
            displayText: $"{p.Name}将圣徽指向{z.Name}，引导{SparkType(parts[2])}之力。");
        c.StandardCombatFlow!.Steps.Insert(0, new() { Kind = "area-save", ActorId = p.Id, TargetId = z.Id,
            Area = new("", "constitution", dc, [], true, Monster: new(ChannelDivinity.Spark, "神圣火花", ChannelDivinity.SparkEffect(dc),
                total > 0 ? [new(total, parts[2])] : [])) });
    }

    // Whether the actor can still carry out this step: a turned undead is Incapacitated but still moves away.
    private static bool Steps(Campaign c, CombatUnit actor, StandardCombatStep step) => Able(actor) ||
        step.Kind == "move" && Speed(c, actor) > 0 && Body(actor).Holds.Any(h => h.Action == ChannelDivinity.Turn);
    // A turned undead spends its turns moving as far from the cleric as it can.
    private void Retreat(Campaign c, CombatUnit u)
    {
        if (Body(u).Holds.FirstOrDefault(h => h.Action == ChannelDivinity.Turn) is not { } hold || Speed(c, u) == 0 || u.MovementRemaining == 0) return;
        var source = Unit(c, hold.SourceId); var away = Away(Board(c), source, u, u.MovementRemaining);
        if (away.Count == 0) return;
        Add(c, "spell_effect", u.Id, $"驱散亡灵：{u.Name}远离{source.Name}，移动{away.Count}格。", target: source.Id, displayText: $"{u.Name}畏缩着退开。");
        foreach (var cell in away) Queue(c, new() { Kind = "move", ActorId = u.Id, X = cell.X, Y = cell.Y });
    }
    // Turn Undead ends early when the cleric is Incapacitated or dies.
    private static void EndTurnedWithoutSource(Campaign c)
    {
        foreach (var (z, hold) in Holds(Board(c)).Where(x => x.Hold.Action == ChannelDivinity.Turn).ToArray())
            if (Board(c).Units.FirstOrDefault(u => u.Id == hold.SourceId) is not { } source || Body(source).Dead || source.Withdrawn || Incapacitated(source))
                EndHold(c, z, hold, $"{hold.Label}随施展者失能而结束。", $"{z.Name}不再畏惧。");
    }
}
