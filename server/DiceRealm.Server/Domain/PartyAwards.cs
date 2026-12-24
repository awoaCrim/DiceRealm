namespace DiceRealm.Server.Domain;

public sealed record PartyAwardItem(string ActorId, string ItemId, string Name, int Quantity);
public sealed record PartyAwardRequest(string Reason, int Experience, PartyAwardItem[]? Items);
public sealed record PartyPurchase(string ItemId, string Name, int Quantity);
// Spent: what leaves the member's pack (used up, fed, thrown, sold); To names the teammate who takes it instead.
public sealed record PartySpentItem(string ItemId, int Quantity, string To = "");
public sealed record PartyPaymentRequest(string ActorId, string Reason, int Gp = 0, int Sp = 0, int Cp = 0, PartyPurchase[]? Items = null, PartySpentItem[]? Spent = null);

// What the AI host hands out: treasure to the members it names, and experience, split evenly among the living party,
// for deeds the adventure did not write down (ExperienceAwards gives the written kind). Items go through the same catalog rules as any narrated acquisition.
public static class PartyAwards
{
    public static Resolution Grant(Campaign c, PendingIntent intent, PartyAwardRequest request, Func<string, string>? shown = null)
    {
        string reason = request.Reason?.Trim() ?? "";
        var items = request.Items ?? [];
        if (reason.Length is < 1 or > 300 || reason.Any(char.IsControl) || request.Experience is < 0 or > 100000 ||
            items.Length > 16 || items.Any(i => i is null) || request.Experience == 0 && items.Length == 0)
            throw Invalid("写明依据，并给出经验值或物品。");
        // What a fallen companion carries is theirs: it changes hands (Pay), it is not found a second time.
        foreach (var item in items)
            if (PartyEngine.Characters(c).FirstOrDefault(p => p.Id != item.ActorId && p.Character.HitPoints <= 0 && reason.Contains(p.Character.Name, StringComparison.Ordinal) &&
                    p.Character.Inventory.Any(i => i.Quantity > 0 && (i.Id == item.ItemId || i.Name == item.Name || item.Name is { Length: > 0 } called && called.Contains(shown?.Invoke(i.Name) ?? i.Name, StringComparison.Ordinal)))) is { Character: not null } owner)
                throw Invalid($"「{(item.Name is { Length: > 0 } name ? name : item.ItemId)}」是{owner.Character.Name}身上的，不是新得来的：用 party_pay，actorId 写 {owner.Id}，spent 写这件（钱写 gold-piece），to 写拿走它的人。");
        var living = ExperienceAwards.Living(c);
        var lines = new List<string>(); string? earned = null;
        if (request.Experience > 0)
        {
            if (living.Length == 0) throw Invalid("没有可以获得经验的队员。");
            int share = request.Experience / living.Length;
            if (share < 1) throw Invalid("经验值不够每位队员分到 1 点。");
            foreach (var member in living)
                AdvancementOpportunities.Award(c, new("", c.Version, member.Id, "experience", share, reason));
            lines.Add(earned = living.Length == 1 ? $"{living[0].Character.Name} 获得 {share} 经验值" : $"每人获得 {share} 经验值（共 {share * living.Length}）");
        }
        foreach (var group in items.GroupBy(i => i.ActorId))
        {
            if (!PartyEngine.Characters(c).Any(p => p.Id == group.Key)) throw Invalid("物品只能发给队伍里的角色。");
            // A catalog id names the item; the name is only the model's label for it.
            var grants = group.Select(i => new StoryItemGrant(i.ItemId ?? "", i.ItemId is { Length: > 0 } ? "" : i.Name ?? "", i.Quantity)).ToArray();
            var inventory = StoryInventory.Plan(c, intent, grants, includeWearables: true, actorId: group.Key)!;
            var character = PartyEngine.CharacterFor(c, group.Key);
            PartyEngine.SetCharacter(c, group.Key, character with { Inventory = inventory });
            lines.Add(character.Name + " 获得 " + string.Join("、", group.Select(i =>
                (i.ItemId is not { Length: > 0 } ? i.Name.Trim() : c.Adventure?.Items.FirstOrDefault(d => d.Id == i.ItemId && d.Magic is not null)?.Name ?? WearableCatalog.ById(i.ItemId)?.Name ?? PlayCatalog.ItemName(i.ItemId)) + " ×" + i.Quantity)));
        }
        return new("resolved", "party.award", string.Join("；", lines) + "。依据：" + reason.TrimEnd('。') + "。",
            null, living.Select(m => "growth-opportunity:" + m.Id).ToArray(), Awards: earned is null ? null : [earned + "。"]);
    }
    private static GameException Invalid(string message) => new("invalid_party_award", message + "未发放任何奖励。");

    // A member pays from their own purse and pack: change is made in smaller coins, and what they buy goes into the pack.
    // shown: the name an item goes by at the table, which the host may write as well as its id.
    public static Resolution Pay(Campaign c, PendingIntent intent, PartyPaymentRequest request, Func<string, string>? shown = null)
    {
        string reason = request.Reason?.Trim() ?? "";
        var items = request.Items ?? []; var spent = request.Spent ?? [];
        long cost = (long)request.Gp * 100 + (long)request.Sp * 10 + request.Cp;
        if (reason.Length is < 1 or > 300 || reason.Any(char.IsControl) || request.Gp < 0 || request.Sp < 0 || request.Cp < 0 ||
            cost > 10_000_000 || cost == 0 && spent.Length == 0 || items.Length > 16 || items.Any(i => i is null) || spent.Length > 16 || spent.Any(i => i is null || i.Quantity is < 1 or > 9999))
            throw Unpaid("写明依据，并给出大于零的价格，或写明用掉的物品。");
        if (!PartyEngine.Characters(c).Any(p => p.Id == request.ActorId)) throw Unpaid("只能由队伍里的角色付钱。");
        // The dead buy nothing, but a companion may take what they carried, even off their back.
        bool dead = GameLifecycle.Dead(c, request.ActorId);
        if (dead && (cost > 0 || items.Length > 0 || spent.Any(s => s.To is not { Length: > 0 })))
            throw Unpaid("他已经死了：只能把他身上的东西交给活着的队友，spent 每一件都写 to，钱写 gold-piece。");
        var character = PartyEngine.CharacterFor(c, request.ActorId);
        var gone = new List<string>(); var handed = new List<(string To, Item Item)>();
        var money = new List<(string To, long Cp)>();
        foreach (var use in spent)
        {
            if (use.To is { Length: > 0 } && Purse.IsCoin(use.ItemId ?? ""))
            {
                long worth = use.Quantity * Purse.Worth(use.ItemId!);
                if (use.To == request.ActorId || !PartyEngine.Characters(c).Any(p => p.Id == use.To) || GameLifecycle.Dead(c, use.To)) throw Unpaid("to 只写收下东西的活着的队友。");
                if (Purse.Held(character) < worth) throw Unpaid($"{character.Name} 只有 {Purse.Money(Purse.Held(character))}。");
                character = Purse.Spend(character, worth); money.Add((use.To, worth)); continue;
            }
            character = Without(character, use, shown, out var item, worn: dead);
            if (use.To is not { Length: > 0 }) { gone.Add(item.Name + " ×" + use.Quantity); continue; }
            if (use.To == request.ActorId || !PartyEngine.Characters(c).Any(p => p.Id == use.To) || GameLifecycle.Dead(c, use.To)) throw Unpaid("to 只写收下东西的活着的队友。");
            handed.Add((use.To, item with { Quantity = use.Quantity, Equipped = false }));
        }
        long purse = Purse.Held(character);
        if (purse < cost) throw Unpaid($"{character.Name} 只有 {Purse.Money(purse)}，不够付 {Purse.Money(cost)}。");
        if (items.Any(i => Purse.IsCoin(i.ItemId ?? ""))) throw Unpaid("找零由服务器算，物品里不写钱币。");
        // The purchase is planned before anything changes, so a bad item leaves the purse untouched.
        var before = PartyEngine.CharacterFor(c, request.ActorId);
        PartyEngine.SetCharacter(c, request.ActorId, character);
        Item[] stocked;
        try { stocked = items.Length == 0 ? character.Inventory : StoryInventory.Plan(c, intent, items.Select(i =>
            new StoryItemGrant(i.ItemId ?? "", i.ItemId is { Length: > 0 } ? "" : i.Name ?? "", i.Quantity)).ToArray(), includeWearables: true, actorId: request.ActorId)!; }
        catch { PartyEngine.SetCharacter(c, request.ActorId, before); throw; }
        character = character with { Inventory = stocked };
        PartyEngine.SetCharacter(c, request.ActorId, cost > 0 ? Purse.Spend(character, cost) : character);
        foreach (var (to, item) in handed) Receive(c, to, item);
        foreach (var (to, cp) in money) PartyEngine.SetCharacter(c, to, Purse.Receive(PartyEngine.CharacterFor(c, to), cp));
        string bought = items.Length == 0 ? "" : "买到 " + string.Join("、", items.Select(i =>
            (i.ItemId is { Length: > 0 } ? WearableCatalog.ById(i.ItemId)?.Name ?? PlayCatalog.ItemName(i.ItemId) : i.Name.Trim()) + " ×" + i.Quantity));
        string[] parts = [cost > 0 ? "付出 " + Purse.Money(cost) : "", bought, gone.Count > 0 ? "用掉 " + string.Join("、", gone) : "",
            .. handed.GroupBy(h => h.To).Select(g => "把 " + string.Join("、", g.Select(h => h.Item.Name + " ×" + h.Item.Quantity)) + " 交给" + PartyEngine.CharacterFor(c, g.Key).Name),
            .. money.Select(m => "把 " + Purse.Money(m.Cp) + " 交给" + PartyEngine.CharacterFor(c, m.To).Name)];
        return new("resolved", "party.pay", character.Name + " " + string.Join("，", parts.Where(p => p.Length > 0)) + "。", null,
            [.. handed.Select(h => h.To).Concat(money.Select(m => m.To)).Prepend(request.ActorId).Distinct().Select(id => "inventory:" + id)]);
    }

    internal static void Receive(Campaign c, string to, Item item)
    {
        var taker = PartyEngine.CharacterFor(c, to); int at = Array.FindIndex(taker.Inventory, i => i.Id == item.Id);
        PartyEngine.SetCharacter(c, to, taker with { Inventory = at < 0 ? [.. taker.Inventory, item]
            : taker.Inventory.Select((i, n) => n == at ? i with { Quantity = i.Quantity + item.Quantity } : i).ToArray() });
    }

    // The pack without what was spent. A closed kit is opened for what it holds, as anyone reaching into it would.
    internal static Character Without(Character character, PartySpentItem use, Func<string, string>? shown, out Item item, Func<string, GameException>? refused = null, bool worn = false)
    {
        var Unpaid = refused ?? PartyAwards.Unpaid;
        string wanted = use.ItemId?.Trim() ?? "";
        bool Same(string id, string name) => wanted == id || wanted == name || wanted == shown?.Invoke(name);
        if (Purse.IsCoin(wanted)) throw Unpaid("钱写在 gp、sp、cp 里，spent 只写物品。");
        Item? Held(Character ch) => ch.Inventory.FirstOrDefault(i => i.Quantity > 0 && Same(i.Id, i.Name));
        while ((Held(character)?.Quantity ?? 0) < use.Quantity)
            character = EquipmentPacks.OpenFor(character, x => Same(BuildCatalog.ItemId(x.Id), x.Name)) ??
                throw Unpaid(Held(character) is { } few ? $"{character.Name} 只有 {few.Quantity} 份{shown?.Invoke(few.Name) ?? few.Name}。" : $"{character.Name} 身上没有「{wanted}」，照 self 或 party 里的物品填。");
        var found = item = Held(character)!; bool last = found.Quantity == use.Quantity;
        if (last && !worn && found.Equipped && !EquipmentLoadout.HandSlots.Any(slot => EquipmentLoadout.Id(EquipmentLoadout.Read(character), slot) == found.Id))
            throw Unpaid($"{shown?.Invoke(found.Name) ?? found.Name}还穿在身上，先脱下来。");
        if (last)
        {
            var hands = EquipmentLoadout.Read(character);
            foreach (string slot in EquipmentLoadout.HandSlots.Where(slot => EquipmentLoadout.Id(hands, slot) == found.Id)) hands = EquipmentLoadout.Set(hands, slot, "");
            if (hands != EquipmentLoadout.Read(character)) character = EquipmentLoadout.Commit(character, hands with { MeleeGrip = hands.MeleeMainHandId == "" ? "one" : hands.MeleeGrip });
        }
        return character with { Inventory = character.Inventory.Where(i => !last || i.Id != found.Id).Select(i => i.Id == found.Id ? i with { Quantity = i.Quantity - use.Quantity } : i).ToArray() };
    }
    private static GameException Unpaid(string message) => new("invalid_party_payment", message + "没有扣钱，也没有交付物品。");
}
