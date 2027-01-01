using System.Text.Json;

namespace DiceRealm.Server.Domain;

// Only source-verified named packs have an unpack operation. Runtime inventory IDs remain opaque.
public static class EquipmentPacks
{
    private sealed record EquipmentPack(string RulesId, string Name, SheetPackContent[] Contents);
    private sealed record PackPlan(SheetPackOption Option, Item[]? Inventory);
    private static readonly Lazy<Dictionary<string, EquipmentPack>> catalog = new(() =>
    {
        using var stream = typeof(EquipmentPacks).Assembly.GetManifestResourceStream("DiceRealm.EquipmentPacks.json")
            ?? throw new InvalidOperationException("Equipment packs resource missing.");
        return (JsonSerializer.Deserialize<EquipmentPack[]>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Equipment packs resource invalid."))
            .ToDictionary(p => p.RulesId, StringComparer.Ordinal);
    });

    public static SheetPackOption[] View(Campaign c) => Plans(c).Select(p => p.Option).ToArray();

    public static (Character Character, string Summary) Apply(Campaign c, string key)
    {
        var plan = Plans(c).SingleOrDefault(p => p.Option.Key == key)
            ?? throw new GameException("invalid_character_command", "请选择已持有的服务端套装选项。");
        if (!plan.Option.Available) throw new GameException("pack_unavailable", plan.Option.Reason, 409);
        var item = c.ActingCharacter.Inventory.Single(i => i.Id == plan.Option.ItemId);
        // Return acquisition state, not the sheet's temporary equipment/effect projection.
        var character = PlayResources.Ensure(c.ActingCharacter) with { Inventory = plan.Inventory! };
        return (character, character.Name + " 拆开 " + item.Name + " ×1；全部内容物已放入背包。");
    }

    private static IEnumerable<PackPlan> Plans(Campaign c)
    {
        string block = CharacterPlayEngine.Block(c);
        if (block == "" && CharacterPlayEngine.Unable(c.ActingCharacter)) block = "当前角色无法自行拆开套装。";
        foreach (var item in c.ActingCharacter.Inventory.Where(i => i.Quantity > 0).DistinctBy(i => i.Id, StringComparer.Ordinal))
        {
            string? identity = Identity(item);
            if (identity is not null && catalog.Value.TryGetValue(identity, out var pack))
                yield return Plan(c, item, pack, block);
        }
    }

    // What a pack still closed holds, for whoever has to know without opening it.
    public static SheetPackContent[] Holds(Item item) => Identity(item) is { } id && catalog.Value.TryGetValue(id, out var pack) ? pack.Contents : [];

    private static string? Identity(Item item) => ItemMetadata.Find(item.Id, item.RulesId)?.Id;

    private static PackPlan Plan(Campaign c, Item item, EquipmentPack pack, string block)
    {
        var option = new SheetPackOption("unpack:" + item.Id, item.Id, pack.Contents.ToArray(), true);
        PackPlan Unavailable(string reason) => new(option with { Available = false, Reason = reason }, null);
        if (block != "") return Unavailable(block);
        var opened = Open(c.ActingCharacter, item, pack, out string reason);
        return opened is null ? Unavailable(reason) : new(option, opened);
    }

    // The bag as it stood once the packs opened in the meantime were open and nothing had yet been taken out of them: a pack fewer,
    // and more of what was in it. A pack given away or lost leaves none of its things behind, so it is not one of these.
    public static Character Opened(Character before, Character after)
    {
        static int Count(Character ch, string id) => ch.Inventory.Where(i => i.Id == id).Sum(i => i.Quantity);
        foreach (var item in before.Inventory.Where(i => i.Quantity > 0).DistinctBy(i => i.Id, StringComparer.Ordinal))
            if (Identity(item) is { } id && catalog.Value.TryGetValue(id, out var pack))
                for (int left = item.Quantity - Count(after, item.Id); left > 0 && Open(before, before.Inventory.First(i => i.Id == item.Id), pack, out _) is { } opened; left--)
                {
                    var open = before with { Inventory = opened };
                    if (!opened.Any(i => i.Id != item.Id && Count(open, i.Id) > Count(before, i.Id) && Count(after, i.Id) > Count(before, i.Id))) break;
                    before = open;
                }
        return before;
    }

    // The first closed pack that holds what is wanted, opened; null when none does or it cannot be opened as the bag stands.
    public static Character? OpenFor(Character character, Func<SheetPackContent, bool> wanted)
    {
        foreach (var item in character.Inventory.Where(i => i.Quantity > 0))
            if (Identity(item) is { } id && catalog.Value.TryGetValue(id, out var pack) && pack.Contents.Any(wanted) && Open(character, item, pack, out _) is { } opened)
                return character with { Inventory = opened };
        return null;
    }

    private static Item[]? Open(Character character, Item item, EquipmentPack pack, out string reason)
    {
        Item[]? Unavailable(string why, out string told) { told = why; return null; }
        reason = "";
        var inventory = character.Inventory.ToList();
        if (inventory.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count() != inventory.Count)
            return Unavailable("背包中存在重复物品 ID，无法确定拆包目标；请先修正库存。", out reason);
        if (inventory.FirstOrDefault(i => i.Quantity is < 1 or > 9999) is { } invalid)
            return Unavailable("背包中 " + invalid.Name + " 的数量不合法（须为 1–9999）；请先修正库存。", out reason);

        int packIndex = inventory.FindIndex(i => i.Id == item.Id);
        if (item.Quantity == 1) inventory.RemoveAt(packIndex);
        else inventory[packIndex] = item with { Quantity = item.Quantity - 1 };
        foreach (var content in pack.Contents)
        {
            string id = BuildCatalog.ItemId(content.Id);
            int index = inventory.FindIndex(i => i.Id == id);
            if (index < 0)
            {
                inventory.Add(new(id, content.Name, content.Quantity, false, content.RulesId));
                continue;
            }
            var previous = inventory[index];
            // The same runtime ID alone is not enough: never replace a custom or instance identity.
            if (Identity(previous) != content.RulesId)
                return Unavailable("背包中 " + previous.Name + " 与套装内容 " + content.Name + " 的物品 ID 相同，但规则身份不同；未拆开套装。", out reason);
            long quantity = (long)previous.Quantity + content.Quantity;
            if (quantity > 9999)
                return Unavailable("拆开后 " + content.Name + " 的数量会超过 9999；请先整理背包。", out reason);
            inventory[index] = previous with { Quantity = (int)quantity };
        }
        if (inventory.Count > 400)
            return Unavailable("拆开后背包会超过 400 项库存；请先整理背包。", out reason);
        var next = character with { Inventory = inventory.ToArray() };
        if (next.PlayState?.Loadout is { } loadout && EquipmentLoadout.Validate(next, loadout) is { Length: > 0 } invalidHands)
            return Unavailable(invalidHands, out reason);
        return next.Inventory;
    }
}
