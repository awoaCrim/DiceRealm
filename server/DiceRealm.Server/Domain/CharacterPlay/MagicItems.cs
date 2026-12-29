using System.Security.Cryptography;
using System.Text;

namespace DiceRealm.Server.Domain;

// A magic item that comes with the adventure. The package states its mechanics as data (the shape follows the
// 5etools item fields: base item, bonusWeapon/bonusAc, charges and recharge, attached spells); the engine reads
// those fields and has no code for any one item. What the data cannot express stays in Text for the DM to rule on.
public sealed record MagicItemSpell(string SpellId, int Charges, int MaxCharges = 0, int SaveDc = 0, int AttackBonus = 0);
public sealed record MagicItemDamage(int Dice, int Die, string Type, string[] Against);
public sealed record MagicItemCharges(int Maximum, string Recharge, int Dice, int Die, int Bonus, bool BreakOnEmpty = false);
// A potion heals by dice, puts a condition on the drinker for a time (Invisible, ended early by an attack or a spell
// when EndsOnAttack), cures conditions and can clear exhaustion; its duration is tracked even with no condition.
public sealed record MagicItemPotion(int Dice = 0, int Die = 0, int Bonus = 0, string Condition = "", int Minutes = 0, bool EndsOnAttack = false,
    string[]? Cures = null, bool Exhaustion = false);
public sealed record MagicItemData(string Text, string Base = "", string Slot = "", bool Attunement = false,
    int WeaponBonus = 0, int ArmorBonus = 0, int SaveBonus = 0, int WalkSpeed = 0,
    MagicItemCharges? Charges = null, MagicItemSpell[]? Spells = null, MagicItemDamage[]? Damage = null, string[]? MaximumAgainst = null,
    MagicItemPotion? Potion = null, string Scroll = "")
{
    // Potions and scrolls are used up and stack; everything else is a single instance of its own.
    public bool Consumable => Potion is not null || Scroll != "";
}

public static class MagicItems
{
    public const string RulesPrefix = "adventure-item:";
    // A magic instance's id is "<base>@<adventure item>-<hash>": everything keyed by catalog id (proficiency, mastery,
    // properties, hand slots) reads the base weapon or armor, and the instance stays distinct from plain copies.
    public static string BaseId(string id) => id.IndexOf('@') is var at and >= 0 ? id[..at] : id;
    public static bool IsInstance(string id) => id.Contains('@');
    public static string ConsumableId(ContentItem definition) => "@" + definition.Id;

    // One acquisition (intent) makes the same ids again, so a replayed grant is recognised rather than doubled.
    public static string InstancePrefix(ContentItem definition, string intentId) => definition.Magic!.Base + "@" + definition.Id + "-" +
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(intentId + "\n" + definition.Id)))[..12] + "-";
    public static Item Instance(Campaign c, ContentItem definition, string intentId, int ordinal) =>
        new(InstancePrefix(definition, intentId) + ordinal, definition.Name, 1, false, RulesPrefix + c.Adventure!.Id + ":" + definition.Id,
            definition.Magic, definition.Magic!.Charges?.Maximum);

    // Where the item has to be for its magic to work: worn in its slot, worn as armor, in hand as a weapon or
    // shield, or simply carried (a wand). Attunement, when the item asks for it, comes first.
    public static bool Active(Character ch, Item item)
    {
        if (item.Magic is not { } m || item.Quantity != 1 || ch.Conditions.Contains("Dead")) return false;
        if (m.Attunement && !WearableEquipment.Attuned(ch, item)) return false;
        if (m.Slot != "") return item.Equipped;
        var data = m.Base == "" ? null : PlayCatalog.Equipment(m.Base);
        if (data is null) return true;
        if (data.Kind is "LA" or "MA" or "HA") return item.Equipped;
        return EquipmentLoadout.Held(ch).Any(h => h.Item.Id == item.Id);
    }
    // An attunement kept while the item is out of the inventory, described from the adventure's definition.
    public static WearableDefinition? Retained(Campaign c, string rulesId) =>
        c.Adventure?.Items.FirstOrDefault(i => i.Magic is { Attunement: true } && RulesPrefix + c.Adventure.Id + ":" + i.Id == rulesId) is { } d
            ? new(rulesId, rulesId, d.Name, d.Magic!.Slot, true, true, d.Magic.Text) : null;
    // Casting from an item spends its charges: "charges:<item>:<charges>:<spell level>". Each extra charge an item
    // allows (Wand of Magic Missiles) raises the level by one, so every cost is its own option, like slot levels.
    public const string ChargePrefix = "charges:";
    public static (string ItemId, int Cost, int Level)? Charge(string resource)
    {
        if (!resource.StartsWith(ChargePrefix, StringComparison.Ordinal)) return null;
        var parts = resource.Split(':');
        return parts.Length == 4 && int.TryParse(parts[2], out int cost) && int.TryParse(parts[3], out int level) ? (parts[1], cost, level) : null;
    }
    // A scroll read: "scroll:<item>:<spell level>". It is used up whatever happens.
    public const string ScrollPrefix = "scroll:";
    public static (string ItemId, int Level)? Scroll(string resource)
    {
        if (!resource.StartsWith(ScrollPrefix, StringComparison.Ordinal)) return null;
        var parts = resource.Split(':');
        return parts.Length == 3 && int.TryParse(parts[2], out int level) ? (parts[1], level) : null;
    }
    public static int ChargeLevel(string resource) => Charge(resource)?.Level ?? Scroll(resource)?.Level ?? 0;
    // XDMG Spell Scroll: its save DC and attack bonus by spell level.
    public static (int Dc, int Attack) ScrollNumbers(int level) => level switch
    { <= 2 => (13, 5), <= 4 => (15, 7), <= 6 => (17, 9), <= 8 => (18, 10), _ => (19, 11) };
    public static string[] ClassIds(Character ch) => ch.Advancement is not null
        ? AdvancementEngine.State(ch).Classes.Select(s => s.ClassId).ToArray() : ch.Build is { } b ? [b.ClassId] : [];
    public static int HighestSlot(Character ch) => Enumerable.Range(1, 9).Reverse()
        .FirstOrDefault(n => ch.Resources.Any(r => r.Maximum > 0 && (r.Name == AdvancementProjection.SlotName(n) || r.Name == AdvancementProjection.SlotName(n, true))));
    // What a cast spends, as players read it: a slot, the scroll, or the item's charges.
    public static string Spent(SheetSpellOption s, int readDc = 0) => Scroll(s.Resource) is not null ? s.Source + (readDc > 0 ? $"（先过 DC {readDc} 施法属性检定，用后消失）" : "（用后消失）") :
        Charge(s.Resource) is { } charge ? $"{s.Source} {charge.Cost} 发充能" : s.Resource + " ×1";
    // A scroll above the levels the reader can cast asks for a spellcasting check first (DC 10 + its level); a failure wastes it.
    public static int ReadDc(Character ch, string resource) => Scroll(resource) is { Level: > 0 and var level } && level > HighestSlot(ch) ? 10 + level : 0;
    public static (bool Read, string Text, DiceCheck? Check) ReadCheck(Character ch, SheetSpellOption s, Func<int, int> roll)
    {
        int dc = ReadDc(ch, s.Resource);
        if (dc == 0) return (true, "", null);
        int d20 = roll(20), mod = CharacterEngine.Ability(ch, s.Ability); bool read = d20 + mod >= dc;
        return (read, $"读取{s.Source}：施法属性检定 d20 [{d20}] {mod:+0;-0;+0} = {d20 + mod} vs DC {dc}，" + (read ? "成功" : "失败，卷轴上的法术消散，卷轴已用掉"),
            new(s.Ability, "", [d20], d20, mod, d20 + mod, dc, read, "normal"));
    }
    public static SheetSpellOption[] SpellOptions(Character ch, string block, SheetSpellOption[] own)
    {
        // The spell uses the item's own DC or attack bonus when it states one, else the wielder's best spellcasting,
        // else the wielder's best mental ability (2024 DMG, magic items that cast spells).
        var caster = own.Where(s => s.Ability != "").OrderByDescending(s => s.SaveDc).FirstOrDefault();
        string ability = caster?.Ability ?? new[] { "intelligence", "wisdom", "charisma" }.OrderByDescending(a => CharacterEngine.Ability(ch, a)).First();
        int mod = CharacterEngine.Ability(ch, ability);
        int attack = caster?.AttackBonus ?? ch.ProficiencyBonus + mod, dc = caster?.SaveDc ?? 8 + ch.ProficiencyBonus + mod;
        var result = new List<SheetSpellOption>();
        // A scroll's spell must be on one of the reader's class lists; one above the levels the reader can cast
        // needs a spellcasting check first, rolled as it is cast.
        var classes = ClassIds(ch);
        foreach (var item in ch.Inventory.Where(i => i.Quantity > 0 && i.Magic is { Scroll.Length: > 0 }))
        {
            var spell = AdvancementCatalog.Get().Spells.Single(x => x.Id == item.Magic!.Scroll);
            var (scrollDc, scrollAttack) = ScrollNumbers(spell.Level);
            string reason = block != "" ? block : !spell.Classes.Intersect(classes).Any() ? "这道法术不在你的职业法术表上，无法读取。" : "";
            int readDc = ReadDc(ch, ScrollPrefix + item.Id + ":" + spell.Level);
            result.Add(new("scroll/" + item.Id, spell.Id, spell.Name, item.Name, ability, scrollAttack, scrollDc, ScrollPrefix + item.Id + ":" + spell.Level,
                item.Quantity, AdvancementSheet.Details(spell) + $"\n读取{item.Name}：卷轴用后消失；豁免 DC {scrollDc}，法术攻击 +{scrollAttack}" +
                (readDc > 0 ? $"；环阶高于你能施放的，施放时先过 DC {readDc} 的施法属性检定，失败则卷轴白白用掉" : "") + "。", reason == "", reason, readDc > 0 ? readDc : null));
        }
        foreach (var item in ch.Inventory.Where(i => i.Magic is { Spells.Length: > 0, Charges: not null }))
        {
            bool active = Active(ch, item); int charges = item.Charges ?? 0;
            foreach (var s in item.Magic!.Spells!)
            {
                var spell = AdvancementCatalog.Get().Spells.Single(x => x.Id == s.SpellId);
                for (int cost = s.Charges; cost <= (s.MaxCharges == 0 ? s.Charges : s.MaxCharges); cost++)
                {
                    int level = spell.Level == 0 ? 0 : spell.Level + cost - s.Charges;
                    string reason = block != "" ? block : !active ? item.Magic.Attunement ? "需要同调并持握此物品。" : "需要持握此物品。"
                        : charges < cost ? "充能不足。" : "";
                    result.Add(new("item/" + item.Id + "/" + s.SpellId + "/" + cost, s.SpellId, spell.Name, item.Name, ability,
                        s.AttackBonus > 0 ? s.AttackBonus : attack, s.SaveDc > 0 ? s.SaveDc : dc, ChargePrefix + item.Id + ":" + cost + ":" + level,
                        charges, AdvancementSheet.Details(spell) + $"\n从{item.Name}施放：消耗 {cost} 发充能" + (level > spell.Level ? $"，以 {level} 环施放" : "") +
                        $"（现有 {charges}/{item.Magic.Charges!.Maximum}）。", reason == "", reason));
                }
            }
        }
        return result.ToArray();
    }
    // Spends a spell's resource: an item's charges, or a slot or use by name. An item that breaks on its last charge
    // (Wand of Magic Missiles) rolls a d20 and turns to ash on a 1.
    public static Character Spend(Character ch, string resource, int amount = 1, IDice? dice = null)
    {
        if (Scroll(resource) is { } scroll)
            return ch with { Inventory = ch.Inventory.Select(i => i.Id == scroll.ItemId ? i with { Quantity = i.Quantity - 1 } : i).Where(i => i.Quantity > 0).ToArray() };
        if (Charge(resource) is not { } charge)
            return ch with { Resources = ch.Resources.Select(r => r.Name == resource ? r with { Current = r.Current - amount } : r).ToArray() };
        var item = ch.Inventory.Single(i => i.Id == charge.ItemId);
        int left = (item.Charges ?? 0) - charge.Cost;
        if (left < 0) throw new GameException("spell_unavailable", item.Name + "的充能不足。", 409);
        bool broken = left == 0 && item.Magic!.Charges!.BreakOnEmpty && (dice ?? new ServerDice()).Roll(20) == 1;
        return ch with { Inventory = broken ? ch.Inventory.Where(i => i.Id != item.Id).ToArray()
            : ch.Inventory.Select(i => i.Id == item.Id ? i with { Charges = left } : i).ToArray() };
    }
    // Charges come back each dawn (06:00) or dusk (18:00) the world clock passes, by the item's dice.
    public static void Recharge(Campaign c, long fromSeconds, long toSeconds, IDice? dice = null)
    {
        if (c.Adventure?.Clock is not int start || toSeconds <= fromSeconds) return;
        long Passed(int minute) => Math.Max(0, Math.Min(7, Math.Floor((start + toSeconds / 60d - minute) / 1440) - Math.Floor((start + fromSeconds / 60d - minute) / 1440))) is var n ? (long)n : 0;
        long dawns = Passed(360), dusks = Passed(1080);
        if (dawns == 0 && dusks == 0) return;
        dice ??= new ServerDice();
        foreach (var (id, ch) in PartyEngine.Characters(c, includeRevoked: true).ToArray())
        {
            if (!ch.Inventory.Any(i => i.Magic?.Charges is not null && i.Charges < i.Magic.Charges.Maximum)) continue;
            PartyEngine.SetCharacter(c, id, ch with { Inventory = ch.Inventory.Select(i =>
            {
                if (i.Magic?.Charges is not { } rule || i.Charges >= rule.Maximum) return i;
                int charges = i.Charges ?? 0;
                for (long n = rule.Recharge == "dawn" ? dawns : dusks; n > 0 && charges < rule.Maximum; n--)
                    charges = Math.Min(rule.Maximum, charges + Enumerable.Range(0, rule.Dice).Sum(_ => dice.Roll(rule.Die)) + rule.Bonus);
                return i with { Charges = charges };
            }).ToArray() });
        }
    }
    // What a fallen companion carries that would bring them round.
    public static IEnumerable<Item> HealingPotions(Character ch) => ch.Inventory.Where(i => i.Quantity > 0 && i.Magic?.Potion is { Dice: > 0 });
    // One dose out of whoever's pack it is in.
    public static Item TakePotion(Campaign c, string ownerId, string itemId)
    {
        var owner = PlayResources.Ensure(PartyEngine.CharacterFor(c, ownerId));
        var potion = owner.Inventory.Single(i => i.Id == itemId);
        PartyEngine.SetCharacter(c, ownerId, owner with { Inventory = owner.Inventory.Select(i => i.Id == itemId ? i with { Quantity = i.Quantity - 1 } : i)
            .Where(i => i.Quantity > 0).ToArray() });
        return potion;
    }
    // Drinking a potion: its healing, its condition for its time, what it cures, exhaustion, and its duration as an effect.
    public const string PotionEffect = "potion/", FragilePotionEffect = "potion-fragile/";
    public static (Character Drinker, string Text) Drink(Character drinker, Item potion, long now, IDice dice)
    {
        var p = potion.Magic!.Potion!; var told = new List<string>();
        int healed = 0;
        if (p.Dice > 0)
        {
            int[] rolls = Enumerable.Range(0, p.Dice).Select(_ => dice.Roll(p.Die)).ToArray();
            healed = Math.Min(rolls.Sum() + p.Bonus, drinker.MaxHitPoints - drinker.HitPoints);
            told.Add($"{p.Dice}d{p.Die}{p.Bonus:+0;-0;+0} [{string.Join(",", rolls)}]，恢复 {healed} HP");
        }
        var cures = (p.Cures ?? []).Concat(healed > 0 && drinker.HitPoints == 0 ? ["Unconscious", "Prone"] : []).ToArray();
        var effects = (drinker.Effects ?? []).Where(e => !cures.Any(x => e.Id == ExplorationHarm.TimedCondition + x)).ToList();
        var conditions = drinker.Conditions.Where(x => !cures.Contains(x)).ToList();
        if (p.Minutes > 0)
        {
            long until = now + 60L * p.Minutes;
            effects.RemoveAll(e => e.Name == potion.Name && e.Id.StartsWith(PotionEffect, StringComparison.Ordinal));
            effects.Add(new((p.EndsOnAttack ? FragilePotionEffect + p.Condition : PotionEffect) + "/" + potion.Name, potion.Name, until));
            if (p.Condition != "")
            {
                effects.RemoveAll(e => e.Id == ExplorationHarm.TimedCondition + p.Condition);
                effects.Add(new(ExplorationHarm.TimedCondition + p.Condition, p.Condition, until));
                if (!conditions.Contains(p.Condition)) conditions.Add(p.Condition);
                told.Add(ConditionNames.Name(p.Condition) + (p.EndsOnAttack ? "（攻击、造成伤害或施法即结束）" : ""));
            }
            told.Add($"持续 {p.Minutes} 分钟");
        }
        if (cures.Length > 0) told.Add("解除" + string.Join("、", cures.Where(drinker.Conditions.Contains).Select(ConditionNames.Name).DefaultIfEmpty("（无对应状态）")));
        if (p.Exhaustion && drinker.Exhaustion > 0) told.Add($"力竭清除（原 {drinker.Exhaustion} 级）");
        return (drinker with { HitPoints = drinker.HitPoints + healed, Conditions = conditions.ToArray(), Effects = effects.ToArray(),
            Exhaustion = p.Exhaustion ? 0 : drinker.Exhaustion }, string.Join("；", told));
    }
    // An attack, damage or a spell ends a potion's condition that says so (Potion of Invisibility).
    public static Character Reveal(Character ch)
    {
        var fragile = (ch.Effects ?? []).Where(e => e.Id.StartsWith(FragilePotionEffect, StringComparison.Ordinal)).ToArray();
        if (fragile.Length == 0) return ch;
        var conditions = fragile.Select(e => e.Id[FragilePotionEffect.Length..].Split('/')[0]).Where(x => x != "").ToHashSet();
        var effects = (ch.Effects ?? []).Except(fragile).Where(e => !conditions.Any(x => e.Id == ExplorationHarm.TimedCondition + x)).ToArray();
        return ch with { Effects = effects, Conditions = ch.Conditions.Where(x => !conditions.Contains(x)).ToArray() };
    }
    public static Item? Find(Character ch, string id) => IsInstance(id) ? ch.Inventory.FirstOrDefault(i => i.Id == id && i.Magic is not null) : null;

    // The bonus to attack and damage rolls made with this weapon; it needs no attunement unless the item does.
    public static int WeaponBonus(Character ch, string weaponId) => Find(ch, weaponId) is { } i ? Active(ch, i) ? i.Magic!.WeaponBonus : 0
        : EquipmentLoadout.Held(ch).Any(h => h.Item.Id == weaponId) ? Enhancement(ch, weaponId) : 0;
    public static (string Name, int Bonus)[] ArmorBonuses(Character ch) => ch.Inventory
        .Where(i => i.Magic is { ArmorBonus: > 0 } && Active(ch, i)).Select(i => (i.Name, i.Magic!.ArmorBonus))
        .Concat(BuildRuntime.Equipped(ch).Select(e => ch.Inventory.FirstOrDefault(i => i.Id == BuildCatalog.ItemId(e.Id) && i.Equipped)).OfType<Item>()
            .Select(i => (i.Name, Enhancement(ch, i.Id))).Where(x => x.Item2 > 0)).ToArray();

    // A plain weapon or armor made magic for a while (the Forge of Spells: +1 for 1d12 hours): a timed effect on its
    // owner, "enhance/<bonus>/<item>", so the item keeps its id, its place in hand and its stack.
    public const string EnhancePrefix = "enhance/";
    public static int Enhancement(Character ch, string itemId) => (ch.Effects ?? [])
        .Where(e => e.Id.StartsWith(EnhancePrefix, StringComparison.Ordinal) && e.Id.Split('/', 3) is [_, _, var id] && id == itemId)
        .Select(e => int.Parse(e.Id.Split('/', 3)[1])).DefaultIfEmpty(0).Max();
    public static Resolution Enhance(Campaign c, string actorId, string itemId, int bonus, int dice, int die, string reason, IDice roller)
    {
        reason = reason?.Trim() ?? "";
        GameException Invalid(string message) => new("invalid_item_enhance", message + "未附魔。");
        if (reason.Length is < 1 or > 300 || bonus is < 1 or > 3 || dice is < 1 or > 4 || die is not (4 or 6 or 8 or 10 or 12 or 20))
            throw Invalid("写明依据，加值 1 到 3，时长为 1 到 4 颗小时骰。");
        if (!PartyEngine.Characters(c).Any(p => p.Id == actorId)) throw Invalid("只能附魔队伍里角色的物品。");
        var ch = PartyEngine.CharacterFor(c, actorId);
        var item = ch.Inventory.FirstOrDefault(i => i.Id == itemId && i.Quantity > 0) ?? throw Invalid("这名角色没有这件物品。");
        if (item.Magic is not null || IsInstance(item.Id) || PlayCatalog.Equipment(item.Id) is not { } data || data.WeaponCategory == "" && data.Kind is not ("LA" or "MA" or "HA" or "S"))
            throw Invalid("只能附魔非魔法的武器、护甲或盾牌。");
        int[] rolls = Enumerable.Range(0, dice).Select(_ => roller.Roll(die)).ToArray();
        long until = c.ElapsedSeconds + 3600L * rolls.Sum();
        PartyEngine.SetCharacter(c, actorId, ch with { Effects = [.. (ch.Effects ?? []).Where(e => !(e.Id.StartsWith(EnhancePrefix, StringComparison.Ordinal) && e.Id.EndsWith("/" + itemId, StringComparison.Ordinal))),
            new(EnhancePrefix + bonus + "/" + itemId, item.Name + " +" + bonus, until)] });
        CharacterEngine.Sync(c);
        return new("resolved", "item.enhance", $"{ch.Name}的{item.Name}成为 +{bonus}{(data.WeaponCategory != "" ? "武器" : data.Kind == "S" ? "盾牌" : "护甲")}，" +
            $"持续 {dice}d{die} [{string.Join(",", rolls)}] = {rolls.Sum()} 小时。依据：{reason}。", null, ["character:" + ch.Id]);
    }
    public static int WalkSpeed(Character ch) => ch.Inventory.Where(i => i.Magic is { WalkSpeed: > 0 } && Active(ch, i)).Select(i => i.Magic!.WalkSpeed).DefaultIfEmpty(0).Max();
    public static int SaveBonus(Character ch) => ch.Inventory.Where(i => i.Magic is { SaveBonus: > 0 } && Active(ch, i)).Sum(i => i.Magic!.SaveBonus);
    // Extra damage dice a hit with this weapon adds against the target's creature type ([] against any target).
    public static MagicItemDamage[] Damage(Character ch, string weaponId, string creatureType) =>
        Find(ch, weaponId) is { Magic.Damage: { } damage } i && Active(ch, i)
            ? damage.Where(d => d.Against.Length == 0 || d.Against.Contains(creatureType, StringComparer.OrdinalIgnoreCase)).ToArray() : [];
    // Hew deals maximum damage to plant creatures: the weapon's own damage dice are not rolled against these types.
    public static bool Maximum(Character ch, string weaponId, string creatureType) =>
        Find(ch, weaponId) is { Magic.MaximumAgainst: { } types } i && Active(ch, i) && types.Contains(creatureType, StringComparer.OrdinalIgnoreCase);
}
