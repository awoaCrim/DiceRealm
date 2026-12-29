using System.Text.Json;

namespace DiceRealm.Server.Domain;

// Display facts only. A matching identity grants no equipment effect or executable operation.
public sealed record ItemMetadata(string Id, decimal? WeightPounds = null, decimal? PriceCp = null, string Rarity = "")
{
    private static readonly Lazy<Dictionary<string, ItemMetadata>> catalog = new(() =>
    {
        using var stream = typeof(ItemMetadata).Assembly.GetManifestResourceStream("DiceRealm.ItemMetadata.json")!;
        return JsonSerializer.Deserialize<ItemMetadata[]>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))!
            .ToDictionary(i => i.Id, StringComparer.Ordinal);
    });

    public static ItemMetadata? Find(string itemId, string? rulesId)
    {
        // Explicit but unknown identities do not fall back to a misleading runtime ID or mutable name.
        string id = rulesId ?? (Purse.IsCoin(itemId)
            ? "equipment:xphb:" + itemId
            : PlayCatalog.Equipment(itemId) is { } equipment ? "equipment:xphb:" + equipment.Id : "");
        if (id.StartsWith("xphb:", StringComparison.Ordinal)) id = "equipment:" + id;
        else if (id.StartsWith("xdmg:", StringComparison.Ordinal)) id = "magic_item:" + id;
        // XPHB p213: fifty coins weigh a pound.
        if (Purse.Coins.FirstOrDefault(coin => "equipment:xphb:" + coin.Id == id) is { } coin) return new(id, 0.02m, coin.Cp, "none");
        return catalog.Value.GetValueOrDefault(id);
    }
}
