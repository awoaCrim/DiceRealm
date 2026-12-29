namespace DiceRealm.Server.Domain;

// Fully evaluated exploration effects on the acting character or a companion beside them. No model-supplied dice, HP, source or target.
// The historical use/spell/feature operations deliberately remain recording/adjudication.
public static class NaturalActions
{
    public const int ExplorationSeconds = 6;
    public sealed record Choice(string Key, string Label, string Cost, string Effect, string Resource = "", int Spend = 0,
        int Dice = 0, int Die = 0, int Bonus = 0, string ItemId = "", string Condition = "", bool Maximize = false, string SpellSource = "", string TargetId = "", string Target = "",
        string Note = "", SheetCast? Cast = null);
    public static int ClassLevel(Character c, string id) => c.Advancement is not null
        ? c.Advancement.Classes.SingleOrDefault(s => s.ClassId == id)?.Level ?? 0
        : c.Build is not null ? c.Build.ClassId == id ? c.Level : 0
        : c.TemplateId == CharacterEngine.Fighter && id == "fighter" || c.TemplateId == CharacterEngine.Wizard && id == "wizard" ? c.Level : 0;
    private static bool Unable(Character c) => c.HitPoints <= 0 || c.Exhaustion >= 6 ||
        c.Conditions.Any(s => s is "Unconscious" or "Incapacitated" or "Paralyzed" or "Petrified" or "Stunned");
    private static int Resource(Character c, string name) => c.Resources.FirstOrDefault(r => r.Name == name && r.Source == "XPHB")?.Current ?? 0;
    private static bool Life(Character c, int level) => c.Advancement?.Classes.Any(s => s.ClassId == "cleric" && s.SubclassId == "cleric:life" && s.Level >= level) == true;
    private static bool ArmorPermitsSpells(Character c) => c.Inventory.Where(i => i.Equipped && i.Quantity > 0)
        .Select(i => PlayCatalog.Equipment(i.Id)).Where(e => e?.Kind is "LA" or "MA" or "HA")
        .All(e => PlayCatalog.EquipmentBlock(c, e!, true) == "");
    private static int SlotLevel(string resource)
    {
        if (MagicItems.ChargeLevel(resource) is > 0 and var charged) return charged;
        for (int level = 1; level <= 9; level++)
            if (resource == AdvancementProjection.SlotName(level) || resource == AdvancementProjection.SlotName(level, true)) return level;
        return 0;
    }
    public static Choice[] Choices(Campaign c, CharacterSheetView? sheet = null)
    {
        sheet ??= CharacterPlayEngine.View(c, includeEffects: false);
        var ch = sheet.Character;
        if (!sheet.Enabled || Unable(ch) || PartyEngine.NeedsRecovery(c)) return [];
        int missing = ch.MaxHitPoints - ch.HitPoints;
        var result = new List<Choice>();
        int fighter = ClassLevel(ch, "fighter");
        if (missing > 0 && fighter > 0 && Resource(ch, "Second Wind") > 0)
            result.Add(new("second-wind", "回气 Second Wind · 治疗自身", "Second Wind ×1", "heal", "Second Wind", 1, 1, 10, fighter));
        // Divine Sense: for 10 minutes the paladin knows of celestials, fiends and undead within 60 feet (the DM tells what is there).
        if (ChannelDivinity.CanSense(ch) && !ChannelDivinity.Sensing(c, ch))
            result.Add(new("divine-sense", "神圣感知 Divine Sense", "附赠动作；引导神力 ×1", "sense", ChannelDivinity.Paladin, 1,
                Note: "10 分钟内知晓 60 尺内天界生物、邪魔与亡灵的位置与类型，并察觉被祝圣或亵渎的地点与物件"));
        Touch(c, sheet, ch, "", "自身", result);
        // Spells settled from their cards: healing, Temporary Hit Points and what they lend the party (ExplorationSpells).
        if (ArmorPermitsSpells(ch))
            foreach (var plan in ExplorationSpells.Plans(c))
                result.Add(new(plan.Key, ExplorationSpells.Label(c, plan), plan.Card.Level == 0 ? "戏法" : MagicItems.Spent(plan.Source), "spell",
                    plan.Source.Resource, plan.Source.Resource == "" ? 0 : 1, SpellSource: plan.Source.Id,
                    TargetId: plan.Targets is [var one] && one != c.ActingActorId ? one : "", Target: ExplorationSpells.Targets(c, plan), Note: ExplorationSpells.Note(c, plan), Cast: ExplorationSpells.Way(c, plan)));
        // The party travels together, so a living companion is within reach outside a fight.
        foreach (var (id, companion) in PartyEngine.Characters(c).Where(p => p.Id != c.ActingActorId && !GameLifecycle.Dead(c, p.Id)))
            Touch(c, sheet, companion, id, companion.Name, result);
        return result.ToArray();
    }
    private static void Touch(Campaign c, CharacterSheetView sheet, Character target, string id, string name, List<Choice> result)
    {
        var ch = sheet.Character; int missing = target.MaxHitPoints - target.HitPoints; string at = id == "" ? "" : "@" + id;
        void Add(Choice choice) => result.Add(choice with { Key = choice.Key + at, TargetId = id, Target = id == "" ? "" : name });
        // A dying companion: a DC 10 Wisdom (Medicine) check stabilizes them.
        if (id != "" && ExplorationDying.Dying(target))
            Add(new("stabilize", "急救 · 稳定" + name, HealersKit.Left(ch) is > 0 and var uses ? $"1 个动作；医疗包 ×1（剩 {uses} 次），不用检定" : "1 个动作；DC10 感知（医药）检定", "stabilize"));
        // Bardic Inspiration: a companion holds one die for an hour, spent on a failed D20 Test (RollAids).
        if (id != "" && target.HitPoints > 0 && ClassLevel(ch, "bard") > 0 && Resource(ch, "Bardic Inspiration") > 0 && RollAids.HeldDie(c, target) is null)
            Add(new("bardic-inspiration", $"诗人激励 Bardic Inspiration · 给{name}一颗 d{RollAids.BardicDie(ch)}", "附赠动作；Bardic Inspiration ×1",
                "inspire", "Bardic Inspiration", 1, Die: RollAids.BardicDie(ch), Note: "一小时内，" + name + "的一次 D20 检定失败时可加上这颗骰"));
        // Preserve Life: the Bloodied are healed up to half their Hit Points, this one first.
        if (ChannelDivinity.CanPreserve(ch) && ChannelDivinity.Preservable(target.HitPoints, target.MaxHitPoints))
            Add(new(ChannelDivinity.Preserve, "维持生命 Preserve Life · 先治疗" + name, "魔法动作；引导神力 ×1", "preserve", ChannelDivinity.Cleric, 1,
                Note: string.Join("，", Preserved(c, id).Select(s => PartyEngine.CharacterFor(c, s.Id).Name + "恢复" + s.Amount + "点生命"))));
        // Divine Spark heals another creature.
        if (id != "" && missing > 0 && ChannelDivinity.CanSpark(ch))
            Add(new("divine-spark", "神圣火花 Divine Spark · 治疗" + name, "魔法动作；引导神力 ×1", "heal", ChannelDivinity.Cleric, 1,
                ChannelDivinity.SparkDice(ch), 8, CharacterEngine.Ability(ch, "wisdom")));
        if (missing > 0 && Resource(ch, "Healing Hands") > 0 && ch.Build?.SpeciesId == "aasimar")
            Add(new("healing-hands", "治愈之手 Healing Hands · 治疗" + name, "Healing Hands ×1；熟练加值颗 d4", "heal", "Healing Hands", 1, ch.ProficiencyBonus, 4));
        if (ClassLevel(ch, "paladin") > 0)
        {
            int pool = Resource(ch, "Lay on Hands"), maximum = Math.Min(missing, pool);
            // Highest useful amount first; every lower exact amount remains a legal candidate for oneself.
            for (int points = Math.Min(100, maximum); points >= 1; points--)
                if (id == "" || points == maximum || points is 1 or 5)
                    Add(new("lay-on-hands/" + points, "圣疗 Lay on Hands · " + (id == "" ? "自愈" : "治疗" + name) + " " + points + " 点", "Lay on Hands 治疗池 " + points + " 点", "heal", "Lay on Hands", points, Bonus: points));
            if (pool >= 5 && target.Conditions.Contains("Poisoned"))
                Add(new("lay-on-hands/poison", "圣疗 Lay on Hands · 解除" + name + "中毒", "Lay on Hands 治疗池 5 点；不恢复 HP", "condition", "Lay on Hands", 5, Condition: "Poisoned"));
        }
        // The adventure's potions: one that only heals is offered to the wounded.
        foreach (var item in ch.Inventory.Where(i => i.Quantity > 0 && i.Magic?.Potion is { } p && (missing > 0 || p.Minutes > 0 || p.Cures is { Length: > 0 } || p.Exhaustion)))
            Add(new("potion/" + item.Id, (id == "" ? "饮用 " + item.Name : item.Name + " · 喂给" + name), item.Name + " ×1", "potion", ItemId: item.Id, Note: item.Magic!.Text));
        // A companion who is down has their own potions on them: whoever kneels beside them can use those.
        if (id != "" && target.HitPoints == 0)
            foreach (var item in MagicItems.HealingPotions(target))
                Add(new("their-potion/" + item.Id, "取出" + name + "身上的" + item.Name + "喂下", name + "的" + item.Name + " ×1", "potion", ItemId: item.Id, Note: item.Magic!.Text));
        if (!ArmorPermitsSpells(ch)) return;
        foreach (var spell in sheet.Spells.Where(s => s.Available && s.SpellId is "lesser-restoration"))
        {
            // Feature-bound/ritual options are not unconditional casting authority. No material
            // spells are in this set, and outside a fight a hand can always be freed for S.
            if (spell.Id.EndsWith("/feature", StringComparison.Ordinal) || spell.Ritual ||
                spell.Resource != "" && spell.Remaining <= 0 || spell.Ability == "") continue;
            string cost = spell.Resource == "" ? "该来源无需法术资源" : MagicItems.Spent(spell);
            foreach (string condition in new[] { "Blinded", "Deafened", "Paralyzed", "Poisoned" }.Where(target.Conditions.Contains))
                Add(new("restore/" + spell.Id + "/" + condition, "次级复原术 Lesser Restoration · 解除" + name + " " + condition + "（" + spell.Source + " · " + cost + "）",
                    cost + "；需能发声", "condition", spell.Resource, spell.Resource == "" ? 0 : 1, Condition: condition, SpellSource: spell.Id,
                    Cast: new(spell.SpellId, spell.Name, target.Name, StandardCombatEngine.CureName(condition), spell.Resource == "" ? "" : cost, "解除" + StandardCombatEngine.CureName(condition) + "。", 0)));
        }
    }
    private static (string Id, int Amount)[] Preserved(Campaign c, string first) => ChannelDivinity.Preserved(ChannelDivinity.PreservePool(c.ActingCharacter),
        first == "" ? c.ActingActorId : first, PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).Select(p => (p.Id, p.Character.HitPoints, p.Character.MaxHitPoints)));
    public static ActionDetails Details(Choice choice) => choice.Effect is "spell" or "preserve" ? new(choice.Target, choice.Cost, "", choice.Note) :
        choice.Effect == "inspire" ? new(choice.Target, choice.Cost + "；" + ExplorationSeconds + " 秒", "60 尺内", choice.Note) : new(choice.Label,
        choice.Cost + (choice.Dice > 0 ? $"；恢复 {choice.Dice}d{choice.Die}{choice.Bonus:+0;-0;+0} 点生命" + (choice.Maximize ? "（取最大值）" : "") : "") + "；" + ExplorationSeconds + " 秒", choice.Target, choice.Note);
    public static Resolution Resolve(Campaign c, CharacterPlayRequest request, RulesEngine rules)
    {
        if (request.Value != 1) throw new GameException("invalid_character_command", "数额由服务端提供的完整候选决定，不能追加参数。");
        var selected = Choices(c).SingleOrDefault(x => x.Key == request.Key)
            ?? throw new GameException("action_unavailable", "此效果、来源、资源或自身状态现在不允许执行，请刷新候选。", 409);
        if (selected.Effect == "stabilize")
        {
            var medic = c.ActingCharacter;
            if (HealersKit.Left(medic) > 0)
            {
                c.ActingCharacter = HealersKit.Use(medic);
                PartyEngine.SetCharacter(c, selected.TargetId, ExplorationDying.Stabilize(PartyEngine.CharacterFor(c, selected.TargetId), c.ElapsedSeconds, rules));
                CharacterEngine.Advance(c, ExplorationSeconds);
                return new("resolved", "character.execute", $"{medic.Name}用医疗包给{selected.Target}包扎，{selected.Target}伤势稳定，仍昏迷。", null,
                    ["character:" + medic.Id, "character:" + PartyEngine.CharacterFor(c, selected.TargetId).Id]);
            }
            var aid = ExplorationSpells.Lend(c, c.ActingActorId, rules.SheetTest(medic, new("medicine", "Medicine", "wisdom", "Medicine", 0, false), "normal"), rules);
            aid = aid with { HasDc = true, Dc = 10, Success = aid.Mode != "automatic-failure" && aid.Total >= 10 };
            if (aid.Success) PartyEngine.SetCharacter(c, selected.TargetId, ExplorationDying.Stabilize(PartyEngine.CharacterFor(c, selected.TargetId), c.ElapsedSeconds, rules));
            CharacterEngine.Advance(c, ExplorationSeconds);
            // The dice are in the check; the summary is the outcome, told under the roll line.
            return new("resolved", "character.execute", aid.Success ? $"{medic.Name}为{selected.Target}急救，{selected.Target}伤势稳定，仍昏迷。"
                : $"{medic.Name}为{selected.Target}急救未成功，{selected.Target}仍在濒死。", aid,
                ["character:" + medic.Id, "character:" + PartyEngine.CharacterFor(c, selected.TargetId).Id]);
        }
        if (selected.Effect == "potion")
        {
            var giver = PlayResources.Ensure(c.ActingCharacter);
            string ownerId = selected.Key.StartsWith("their-", StringComparison.Ordinal) ? selected.TargetId : c.ActingActorId;
            var potion = MagicItems.TakePotion(c, ownerId, selected.ItemId);
            string drinkerId = selected.TargetId == "" ? c.ActingActorId : selected.TargetId;
            var (drank, told) = MagicItems.Drink(PartyEngine.CharacterFor(c, drinkerId), potion, c.ElapsedSeconds, rules.Dice);
            PartyEngine.SetCharacter(c, drinkerId, drank); CharacterEngine.Advance(c, ExplorationSeconds);
            return new("resolved", "character.execute", $"{giver.Name}：{selected.Label}。{told}。已消耗 1 瓶。探索时间经过 {ExplorationSeconds} 秒。", null,
                drinkerId == c.ActingActorId ? ["character:" + giver.Id] : ["character:" + giver.Id, "character:" + drank.Id]);
        }
        if (selected.Effect == "spell")
        {
            string cast = ExplorationSpells.Cast(c, selected.Key, rules);
            return new("resolved", "character.execute", cast, null, ["character:" + c.ActingCharacter.Id]);
        }
        if (selected.Effect == "preserve")
        {
            var shares = Preserved(c, selected.TargetId); var priest = c.ActingCharacter;
            c.ActingCharacter = MagicItems.Spend(PlayResources.Ensure(priest), selected.Resource, selected.Spend);
            foreach (var (id, amount) in shares)
            {
                var hurt = PartyEngine.CharacterFor(c, id);
                PartyEngine.SetCharacter(c, id, hurt with { HitPoints = hurt.HitPoints + amount, Conditions = hurt.HitPoints == 0 ? ExplorationDying.Awake(hurt.Conditions) : hurt.Conditions });
            }
            CharacterEngine.Advance(c, ExplorationSeconds);
            return new("resolved", "character.execute", $"{priest.Name}引导神力维持生命：{selected.Note}。已消耗 {selected.Resource} ×1。", null,
                [.. shares.Select(s => "character:" + PartyEngine.CharacterFor(c, s.Id).Id).Append("character:" + priest.Id).Distinct()]);
        }
        var ch = PlayResources.Ensure(c.ActingCharacter);
        // All validation precedes randomness and mutation. A maximized roll is not reported as rolled.
        int[] rolls = selected.Dice == 0 || selected.Maximize ? [] : rules.RollDice(selected.Dice, selected.Die);
        int total = Math.Max(0, (selected.Maximize ? selected.Dice * selected.Die : rolls.Sum()) + selected.Bonus);
        if (selected.Spend > 0) ch = MagicItems.Spend(ch, selected.Resource, selected.Spend);
        ch = ch with
        {
            Inventory = ch.Inventory.Select(i => i.Id == selected.ItemId ? i with { Quantity = i.Quantity - 1 } : i).Where(i => i.Quantity > 0).ToArray()
        };
        c.ActingCharacter = ch;
        string targetId = selected.TargetId == "" ? c.ActingActorId : selected.TargetId; var target = PartyEngine.CharacterFor(c, targetId);
        int healed = selected.Effect == "heal" ? Math.Min(total, target.MaxHitPoints - target.HitPoints) : 0;
        target = target with { HitPoints = target.HitPoints + healed, Conditions = selected.Condition == "" && target.HitPoints == 0 && healed > 0
                ? ExplorationDying.Awake(target.Conditions) : target.Conditions.Where(x => x != selected.Condition).ToArray(),
            Effects = selected.Effect == "inspire" ? [.. target.Effects ?? [], new(RollAids.BardicEffect + selected.Die, "Bardic Inspiration", c.ElapsedSeconds + 3600)]
                : selected.Effect == "sense" ? [.. target.Effects ?? [], new(ChannelDivinity.Sense, "Divine Sense", c.ElapsedSeconds + 600)] : target.Effects };
        PartyEngine.SetCharacter(c, targetId, target); CharacterEngine.Advance(c, ExplorationSeconds);
        string rollText = selected.Dice == 0 ? "" : selected.Maximize ? $"最大骰面 {selected.Dice}d{selected.Die}={selected.Dice * selected.Die}；"
            : $"{selected.Dice}d{selected.Die} [{string.Join(", ", rolls)}]；";
        string effect = selected.Effect == "heal" ? rollText + $"恢复值 {total}，实际恢复 {healed} HP（{(selected.Target == "" ? "" : selected.Target + " ")}{target.HitPoints}/{target.MaxHitPoints}）。"
            : selected.Effect == "inspire" ? $"{selected.Target}获得一颗 d{selected.Die} 诗人激励骰，一小时内一次 D20 检定失败时可加上它。"
            : selected.Effect == "sense" ? selected.Note + "，持续 10 分钟。"
            : "已解除 " + selected.Condition + "；未恢复 HP。";
        string spent = selected.ItemId != "" ? "已消耗 1 瓶。" : selected.Spend > 0 ? $"已消耗 {selected.Resource} ×{selected.Spend}。" : "未消耗法术资源。";
        return new("resolved", "character.execute", ch.Name + "：" + selected.Label + "。" + effect + spent + $"探索时间经过 {ExplorationSeconds} 秒。", null, targetId == c.ActingActorId ? ["character:" + ch.Id] : ["character:" + ch.Id, "character:" + target.Id]);
    }
}
