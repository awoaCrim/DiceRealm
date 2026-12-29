using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed record HarnessContextReadArgs(string Scope = "context", string Query = "", int Offset = 0, int Limit = 12);
public sealed record HarnessCatalogItem(string ItemId, string Name, string CanonicalName, string[] Aliases);

// Optional detail reads use existing authoritative projections/IDs, never a second item registry.
public static class HarnessContextReads
{
    public static void Validate(HarnessContextReadArgs args)
    {
        if (!(args.Scope is "context" or "character" or "items" or "scene" or "supplies") ||
            args.Query is null || args.Query.Length > 120 || args.Query.Any(char.IsControl) || args.Offset < 0 || args.Limit is < 1 or > 24 ||
            args.Scope != "items" && args.Query != "" ||
            args.Scope is not ("items" or "supplies") && (args.Offset != 0 || args.Limit != 12))
            throw new GameException("harness_invalid_payload", "上下文范围或物品目录查询参数无效。");
    }
    public static object Items(int version, HarnessContextReadArgs args, LocalRulesPackage? package = null, ContentItem[]? adventure = null)
    {
        return HarnessItemSearch.Read(version, args, package, adventure);
    }
    // The adventure's own magic items come first: their ids are what party_award takes for them.
    internal static (HarnessCatalogItem Item, LocalRuleEntry? Rule)[] Catalog(LocalRulesPackage? package, ContentItem[]? adventure = null) =>
        (adventure ?? []).Where(i => i.Magic is not null).Select(i => (new HarnessCatalogItem(i.Id, i.Name, i.Name, []), (LocalRuleEntry?)null))
        .Concat(StoryInventory.CatalogIds(includeWearables: true).Select(id =>
        {
            string canonical = WearableCatalog.ById(id)?.Name ?? PlayCatalog.ItemName(id);
            string? identity = WearableCatalog.ById(id)?.RulesId ?? ItemMetadata.Find(id, null)?.Id;
            var matches = package?.Entries.Where(e => e.Category is "equipment" or "magic_item" &&
                (e.Id == identity || e.Id == e.Category + ":" + identity)).ToArray() ?? [];
            var rule = matches.Length == 1 ? matches[0] : null;
            // By the name the players read on the sheet; the rules pack's own rendering of it stays an alias.
            string name = RuleNames.Name(canonical); if (name == canonical) name = rule?.Name ?? canonical;
            return (new HarnessCatalogItem(id, name, canonical, [.. (rule?.Aliases ?? []), .. rule is { } r && r.Name != name ? new[] { r.Name } : []]), rule);
        })).ToArray();

    // The host may hand out a thing by its name alone: an exact name of the catalogue is that very thing, any other is a prop without rules.
    public static string IdOf(string? itemId, string? name, LocalRulesPackage? package, ContentItem[]? adventure)
    {
        if (itemId is { Length: > 0 } || name?.Trim() is not { Length: > 0 } wanted) return itemId ?? "";
        if (Purse.Coins.FirstOrDefault(coin => coin.Label == wanted || coin.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) is { } money) return money.Id;
        return Catalog(package, adventure).Select(source => source.Item).FirstOrDefault(i => i.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
            i.CanonicalName.Equals(wanted, StringComparison.OrdinalIgnoreCase) || i.Aliases.Contains(wanted, StringComparer.OrdinalIgnoreCase))?.ItemId ?? "";
    }

    public static void RejectCatalogProps(IEnumerable<(string ItemId, string Name)> items, LocalRulesPackage? package)
    {
        var custom = items.Where(i => i.ItemId == "" && i.Name is not null).ToArray();
        if (custom.Length == 0) return;
        var catalog = Catalog(package).Select(source => source.Item).ToArray();
        foreach (var item in custom)
            if (catalog.FirstOrDefault(c => c.Name.Equals(item.Name.Trim(), StringComparison.OrdinalIgnoreCase) ||
                c.CanonicalName.Equals(item.Name.Trim(), StringComparison.OrdinalIgnoreCase) ||
                c.Aliases.Contains(item.Name.Trim(), StringComparer.OrdinalIgnoreCase)) is { } match)
                throw new GameException("invalid_story_items", $"{item.Name}对应标准物品{match.ItemId}；使用该itemId和空name，不能创建同名无规则道具。");
    }
}
