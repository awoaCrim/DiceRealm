namespace DiceRealm.Server.Domain;

// A spell of darts (a card's Darts: Magic Missile, one more per slot level above). The caster first allocates every dart,
// with nothing paid or rolled, then confirms; each targeted player may answer with a reaction that makes it immune
// (Shield) before any dart is rolled, and all darts strike at once.
public sealed partial class StandardCombatEngine
{
    public static bool IsUnpaidMissilePlan(Campaign c, Intent action) => IsStandard(c) && Board(c).Status == "active" &&
        (action.Kind == "combat.missile_allocate" || action.Kind == "combat.cast" && CastOptions(c, Unit(c, c.ActingActorId)).Any(o => o.Key == action.Target && Settled(o.Source.SpellId)?.Darts > 0));
    private static int Darts(SpellCard card, int slot) => card.Darts + Above(card, slot);
    private static string Dart(SpellCard card) => $"{card.Damage[0].Count}d{card.Damage[0].Die}{card.Damage[0].Bonus:+0;-0;''} {card.Damage[0].Type}";
    private static CombatUnit[] MissileTargets(Campaign c, CombatUnit p, SpellCard card) => Board(c).Units.Where(u => !u.Withdrawn && !Body(u).Dead &&
        PresentedTarget(c, p, u) && Sees(c, p, u) && CombatGeometry.Distance(p, u) <= card.Range).ToArray();
    private static ActionChoice MissileChoice(Campaign c, CastChoice o, SpellCard card)
    {
        var s = o.Source; var caster = Unit(c, c.ActingActorId);
        bool sources = CharacterPlayEngine.SpellSources(PartyEngine.CharacterFor(c, caster.Id)).Count(x => x.SpellId == s.SpellId) > 1;
        return Choice("combat.cast", o.Key, s.Name + " / " + caster.Name + "（" + s.Source + "）", "", // aimed dart by dart once it is taken up: the caster is nobody's target
            "先编辑分配；确认施放时才消耗1 Magic动作；" + (s.Resource == "" ? "此来源无资源消耗" : MagicItems.Spent(s)),
            $"{Darts(card, o.SlotLevel)}枚飞弹，每枚{Dart(card)}，{card.Range}尺内可见目标。先编辑确切分配（可取消、此时无消耗/骰点），分配完成后本人另行确认Magic动作和原来源，再开放各目标的反应。" +
            (Spoken(s.SpellId) ? "须能发声" : "无需发声") + (Gestured(s.SpellId) ? "，且需要手势（可免费收起一件武器腾出手）。" : "。") + (MagicItems.ChargeLevel(s.Resource) == 0 && SlotLevel(s.Resource) > 0 ? "每个回合最多消耗一个法术位。" : "")) with
            { Subject = s.SpellId, Name = s.Name, Source = sources ? s.Source : null, Pay = s.Resource == "" ? "" : MagicItems.Spent(s), Effect = $"{Darts(card, o.SlotLevel)}枚飞弹，每枚{Dart(card)}，{card.Range}尺内可见目标。" };
    }
    private static ActionChoice[] MissileChoices(Campaign c, CombatUnit p)
    {
        var plan = c.StandardCombatFlow!.Steps[0].Missiles!; var card = SpellCards.Get(plan.SpellId); string name = AdvancementCatalog.Spell(card.Id).Name;
        int left = plan.Count - plan.Targets.Length;
        string summary = (plan.Targets.Length == 0 ? "尚未分配" : "已分配：" + string.Join("、", plan.Targets.GroupBy(id => id).Select(g => Unit(c, g.Key).Name + "×" + g.Count()))) + "；剩余" + left + "枚。尚未消耗动作/来源、未掷骰。";
        var choices = new List<ActionChoice>();
        if (left > 0)
            foreach (var z in MissileTargets(c, p, card))
            {
                choices.Add(Choice("combat.missile_allocate", "one/" + z.Id, name + " / 分配一枚至 " + z.Name, z.Name, "只编辑分配", summary));
                if (left > 1) choices.Add(Choice("combat.missile_allocate", "all/" + z.Id, name + " / 剩余全部 " + left + "枚至 " + z.Name, z.Name, "只编辑分配", summary));
            }
        else if (CastOptions(c, p).Any(o => o.Key == plan.SourceKey && o.Source.SpellId == plan.SpellId && o.SlotLevel == plan.SlotLevel && plan.Count == Darts(card, o.SlotLevel)) &&
                 plan.Targets.All(id => MissileTargets(c, p, card).Any(u => u.Id == id)))
            choices.Add(Choice("combat.missile_cast", "", name + " / 确认已分配飞弹", p.Name, "1 Magic动作 + 原来源资源；还须本人施法确认", summary + $"每枚{Dart(card)}，同时命中；各玩家可先作出反应，全部反应前不掷伤害。"));
        if (plan.Targets.Length > 0) choices.Add(Choice("combat.missile_allocate", "undo", "撤销最后一枚飞弹分配", p.Name, "无消耗", summary));
        choices.Add(Choice("combat.missile_allocate", "cancel", "取消本次飞弹分配", p.Name, "无消耗", "清除尚未施放的分配，不消耗动作/来源/骰点。"));
        return choices.ToArray();
    }
    private static void BeginMissiles(Campaign c, CombatUnit p, CastChoice option, SpellCard card)
    {
        int count = Darts(card, option.SlotLevel);
        Queue(c, new() { Kind = "missile-allocation", ActorId = p.Id, TargetId = p.Id, Missiles = new(card.Id, option.Key, count, [], option.SlotLevel) });
        Board(c).Standard!.Wait = new("missile-allocation", p.Id, p.Id, $"{card.Label}：把{count}枚飞弹分给目标，分完再确认施放。");
        Add(c, "missile_allocation", p.Id, Board(c).Standard!.Wait!.Description);
    }
    private static void AllocateMissile(Campaign c, CombatUnit p, string target)
    {
        var step = c.StandardCombatFlow!.Steps[0]; var plan = step.Missiles!;
        if (target == "cancel")
        {
            c.StandardCombatFlow.Steps.RemoveAt(0); Board(c).Standard!.Wait = null;
            Add(c, "missile_cancel", p.Id, $"取消尚未施放的{SpellCards.Get(plan.SpellId).Label}分配，未消耗动作、来源或骰点。"); return;
        }
        var targets = target == "undo" ? plan.Targets[..^1] : plan.Targets.Concat(Enumerable.Repeat(target[4..], target.StartsWith("all/", StringComparison.Ordinal) ? plan.Count - plan.Targets.Length : 1)).ToArray();
        step.Missiles = plan with { Targets = targets };
        Board(c).Standard!.Wait = new("missile-allocation", p.Id, p.Id, $"{SpellCards.Get(plan.SpellId).Label}已分配{targets.Length}/{plan.Count}枚，分完再确认施放。");
        Add(c, "missile_allocation", p.Id, target == "undo" ? "撤销最后一枚飞弹分配。" : "分配飞弹至" + Unit(c, target[4..]).Name + "；尚未施放。", target: target == "undo" ? null : target[4..]);
    }
    private static void ReleaseMissiles(Campaign c, CombatUnit p)
    {
        var steps = c.StandardCombatFlow!.Steps; var plan = steps[0].Missiles!;
        var option = CastOptions(c, p).Single(o => o.Key == plan.SourceKey);
        PaySpell(c, p, option); p.ActionAvailable = false; steps.RemoveAt(0); Board(c).Standard!.Wait = null;
        foreach (string id in plan.Targets.Distinct())
            if (!Npc(Unit(c, id))) Queue(c, new() { Kind = "missile-shield", ActorId = p.Id, TargetId = id });
        Queue(c, new() { Kind = "missile-impact", ActorId = p.Id, TargetId = p.Id, Missiles = plan });
        var card = SpellCards.Get(plan.SpellId);
        AddCast(c, p, card, $"{card.Label}：来源{option.Source.Source}，消耗{option.Source.Resource}；" +
            string.Join("、", plan.Targets.GroupBy(id => id).Select(g => Unit(c, g.Key).Name + "×" + g.Count())) + $"。所有反应之前不掷伤害。每枚独立{Dart(card)}，同次伤害先全部结算，再处理每枚造成的专注触发（本实现明确政策）。", targets: plan.Targets,
            displayText: p.Name + "施放「" + option.Source.Name + "」，飞弹飞向" + string.Join("、", plan.Targets.Distinct().Select(id => Unit(c, id).Name)) + "。");
    }
    private void ImpactMissiles(Campaign c, StandardCombatStep step)
    {
        // Roll all unblocked darts first. Damage to every target commits in the same transaction,
        // before any concentration pause; no partial volley is saved behind a player's save.
        var card = SpellCards.Get(step.Missiles!.SpellId); var d = card.Damage[0];
        var impacts = step.Missiles.Targets.Select(id => Unit(c, id)).Select(z => new { Target = z,
            Ward = Modded(z, m => m.Immune.Contains(card.Id)).FirstOrDefault(), Rolls = Array.Empty<int>() })
            .Select(x => x with { Rolls = x.Ward is null ? Enumerable.Range(0, d.Count).Select(_ => Roll(d.Die)).ToArray() : [] }).ToArray();
        var checks = new List<StandardCombatStep>();
        Challenged(c, Unit(c, step.ActorId), impacts.Select(h => h.Target));
        foreach (var hit in impacts)
        {
            if (hit.Ward is { } ward) { Add(c, "missile_blocked", hit.Target.Id, $"{hit.Target.Name}的{ward.Label}阻挡一枚{card.Label}，0伤害、无伤害骰。", target: step.ActorId,
                displayText: $"{hit.Target.Name}的{ward.Label}挡住了一枚{card.Label}。"); continue; }
            int amount = hit.Rolls.Sum() + d.Bonus;
            Add(c, "missile_damage", step.ActorId, $"{card.Label} / {hit.Target.Name}：{d.Count}d{d.Die} [{string.Join(",", hit.Rolls)}] {d.Bonus:+0;-0;+0} = {amount} {d.Type}。", target: hit.Target.Id,
                displayText: $"一枚{card.Label}命中{hit.Target.Name}。");
            int dealt = Damage(c, hit.Target, step.ActorId, amount, d.Type, concentrationCheck: false);
            if (dealt > 0 && !Npc(hit.Target)) checks.Add(new() { Kind = "concentration", ActorId = hit.Target.Id, TargetId = hit.Target.Id, SaveDc = Math.Min(30, Math.Max(10, dealt / 2)) });
        }
        foreach (var check in checks.Where(s => ConcentrationEffects.Current(c, PartyEngine.CharacterFor(c, s.ActorId)) is not null)) Queue(c, check);
    }
}
