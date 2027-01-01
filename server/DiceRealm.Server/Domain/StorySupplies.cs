using System.Security.Cryptography;
using System.Text;

namespace DiceRealm.Server.Domain;

public sealed record StorySupplyProposal(string Id, string ItemId, string Name, int Quantity, string Unit,
    string Permission, StoryItemSource Source);
public sealed record StorySupply(string Id, string SceneId, string ItemId, string Name, int Quantity, int Claimed,
    string Unit, string Permission, StoryItemSource Source,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] string Look = "")
{
    public int Remaining => Quantity - Claimed;
    // A thing of the rule book goes by the book's name.
    [System.Text.Json.Serialization.JsonIgnore] public string Called => ItemId.Length > 0 ? PlayCatalog.ItemName(ItemId) : Name;
    // How much is left, as it is said.
    [System.Text.Json.Serialization.JsonIgnore] public string Left => Unit.Length > 0 ? Remaining + " " + Unit : Remaining.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

// What can be taken here, and how much of it is left: what lies in a store that is here (Stock, StoryStores), what somebody set
// down (Left) and what the host recorded in the telling. Authored rewards, shops and mechanical effects keep their own owners.
public static class StorySupplies
{
    public const string Stock = "stock", Left = "left", Here = "here";
    public static StorySupply[] Current(Campaign c) => c.VisitedScenes.Contains(c.SceneId)
        ? [.. Stored(c), .. (c.StorySupplies ?? []).Where(s => IsCurrent(c, s))] : [];

    private static IEnumerable<StorySupply> Stored(Campaign c) => StoryStores.All(c).Where(x => StoryStores.IsHere(c, x.Place, x.Written)).SelectMany(x => In(c, x.Place, x.Written));
    // What lies in one store: the adventure's own goods as they stand (only what changed is on record), then what was put in.
    public static StorySupply[] In(Campaign c, StorePlace store, ContentStock? written)
    {
        var goods = (written?.Items ?? []).Select(item =>
        {
            string id = StoredId(store.Id, item.ItemId, item.Name); var kept = (c.StorySupplies ?? []).FirstOrDefault(s => s.Id == id); int quantity = kept?.Quantity ?? item.Quantity;
            return new StorySupply(id, c.SceneId, item.ItemId, item.Name, quantity, Math.Min(quantity, kept?.Claimed ?? 0), item.Unit, "allowed", new(Stock, store.Id, store.Name), item.Look);
        }).ToArray();
        return [.. goods, .. (c.StorySupplies ?? []).Where(s => s.Source.Kind == Stock && s.Source.Id == store.Id && goods.All(g => g.Id != s.Id)).Select(s => s with { SceneId = c.SceneId })];
    }
    private static string StoredId(string store, string itemId, string name) => Stock + ":" + store + ":" + (itemId.Length > 0 ? itemId : Key(name.Trim()));
    public static bool Touched(Campaign c, string store) => (c.StorySupplies ?? []).Any(s => s.Source.Kind == Stock && s.Source.Id == store && (s.Claimed > 0 || !Written(c, s)));
    private static bool Written(Campaign c, StorySupply s) => c.Adventure?.Stocks?.FirstOrDefault(x => x.Id == s.Source.Id)?.Items.Any(i => StoredId(s.Source.Id, i.ItemId, i.Name) == s.Id && i.Quantity == s.Quantity) == true;
    // What a thing out of these goods is drawn as, when whoever books it did not say.
    public static string Look(Campaign c, StorySupply supply) => supply.Look;
    // What a thing is counted in, where a pack, which has no units, gives it back: as it is counted among the goods it came from.
    // Empty where nobody ever said: a measure word made up here (「一件连枷」) would be read as the book's.
    private static string Unit(Campaign c, string itemId, string name) =>
        (c.StorySupplies ?? []).Where(s => s.ItemId == itemId && s.Name == name).Select(s => s.Unit)
            .Concat((c.Adventure?.Stocks ?? []).SelectMany(x => x.Items).Where(i => i.ItemId == itemId && (itemId.Length > 0 || i.Name == name)).Select(i => i.Unit)).FirstOrDefault(unit => unit.Length > 0) ?? "";
    // Into a store: what came out of it goes back first. whole: the goods a text says are there, written down once.
    public static void PutIn(Campaign c, StorePlace store, StoreItem item, bool whole = false)
    {
        string itemId = item.ItemId ?? "", name = itemId.Length > 0 ? "" : item.Name?.Trim() ?? ""; ValidateIdentity(itemId, name);
        string id = StoredId(store.Id, itemId, name); var all = Ledger(c); int at = all.FindIndex(s => s.Id == id);
        if (whole && at >= 0) throw Invalid("「" + (name.Length > 0 ? name : itemId) + "」已经记在" + store.Name + "里了，还剩多少看 supplies。");
        if (at < 0) all.Add(new(id, c.SceneId, itemId, name, item.Quantity, 0, item.Unit.Length > 0 ? item.Unit : Unit(c, itemId, name), "allowed", new(Stock, store.Id, store.Name), ItemLooks.Of(item.Look) ?? ""));
        else { int back = Math.Min(all[at].Claimed, item.Quantity); all[at] = all[at] with { Claimed = all[at].Claimed - back, Quantity = all[at].Quantity + item.Quantity - back }; }
        c.StorySupplies = all;
    }
    private static string Key(string name) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..16];
    // Everything on record, with the adventure's goods as they stand.
    private static List<StorySupply> Ledger(Campaign c)
    {
        var authored = Stored(c).ToArray();
        return [.. authored, .. (c.StorySupplies ?? []).Where(s => authored.All(a => a.Id != s.Id))];
    }

    // Where a thing being taken comes from: the goods named by id, or the only ones here of that very kind, so that nothing is taken
    // twice over. Of several, those that lie here come before those in a store, which has a name to be asked by.
    public static StorySupply? Source(Campaign c, string? from, string itemId, string name)
    {
        var here = Current(c);
        if (here.FirstOrDefault(s => s.Id == from) is { } named) return named;
        var alike = here.Where(s => s.ItemId == itemId && (itemId != "" || s.Name == name.Trim())).ToArray();
        if (alike.Any(s => s.Remaining > 0)) alike = [.. alike.Where(s => s.Remaining > 0)];
        return alike.Where(s => Lies(c, s)).SingleOrDefaultSafe() ?? alike.SingleOrDefaultSafe();
    }
    public static void Claim(Campaign c, StorySupply supply, int quantity)
    {
        var all = Ledger(c); int at = all.FindIndex(s => s.Id == supply.Id);
        if (at < 0 || quantity > all[at].Remaining) throw Invalid("剩下的不够。");
        all[at] = all[at] with { Claimed = Math.Max(0, all[at].Claimed + quantity) }; c.StorySupplies = all;
    }
    // In the open here, not in a wagon, a chest or a camp: goods of the place that the adventure keeps in nothing, and what was set down.
    private static bool Lies(Campaign c, StorySupply s) => s.Source.Kind != Stock || c.Adventure?.Stocks?.Any(x => x.Id == s.Source.Id && x.Kind is null && !x.Follows) == true && c.Stores?.Any(p => p.Id == s.Source.Id) != true;
    // Set down here, among the goods it came from where those lie here. Into a store it goes only by the store's own name (PutIn): what
    // somebody leaves at their feet is not back on the wagon.
    public static void SetDown(Campaign c, string itemId, string name, int quantity, string unit = "", string look = "")
    {
        if (unit.Length == 0) unit = Unit(c, itemId, itemId.Length > 0 ? "" : name.Trim());
        if (Current(c).FirstOrDefault(s => s.ItemId == itemId && (itemId != "" || s.Name == name.Trim()) && s.Claimed >= quantity && Lies(c, s)) is { } known) { Claim(c, known, -quantity); return; }
        string id = Left + ":" + c.SceneId + ":" + (itemId.Length > 0 ? itemId : Key(name.Trim())); var all = Ledger(c); int at = all.FindIndex(s => s.Id == id);
        if (at >= 0) all[at] = all[at] with { Quantity = all[at].Quantity + quantity };
        else all.Add(new(id, c.SceneId, itemId, itemId.Length > 0 ? "" : name.Trim(), quantity, 0, unit, "allowed", new(Left, c.SceneId, "队员放在这里的"), ItemLooks.Of(look) ?? ""));
        c.StorySupplies = all;
    }

    private static bool IsCurrent(Campaign c, StorySupply s) => s.SceneId == c.SceneId && c.VisitedScenes.Contains(c.SceneId) &&
        (s.Source.Kind == Left || s.Source.Kind == "current_scene" && s.Source.Id == c.SceneId || s.Source.Kind == "public_memory" &&
            WorldMemories.Find(c, s.Source.Id) is { } source && WorldMemories.IsPublic(c, source) &&
            source.SceneId == c.SceneId && source.Kind is "npc" or "place" or "clue");

    public static (List<StorySupply> Supplies, StoryItemGrant[]? Grants) Plan(Campaign c, PendingIntent intent,
        StorySupplyProposal[]? proposals, StoryItemGrant[]? grants, IReadOnlySet<string> memoryIds)
    {
        var supplies = Ledger(c);
        var created = new HashSet<string>(StringComparer.Ordinal);
        if (proposals is { Length: > 16 }) throw Invalid("一次最多记录16种当地物资。");
        foreach (var p in proposals ?? [])
        {
            if (p is null || p.Id is null || p.ItemId is null || p.Name is null || p.Quantity is < 0 or > 9999 ||
                string.IsNullOrWhiteSpace(p.Unit) || p.Unit.Length > 24 || p.Unit.Any(char.IsControl) ||
                p.Permission is not ("allowed" or "ask" or "unavailable")) throw Invalid("物资身份、数量、单位或领取许可无效。");
            StoryInventory.ValidateSource(c, p.Source, memoryIds);
            ValidateIdentity(p.ItemId, p.Name);
            string identity = p.ItemId == "" ? p.Name.Trim() : p.ItemId;
            string id = "supply:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
                c.SceneId + "\n" + p.Source.Kind + "\n" + p.Source.Id + "\n" + identity)))[..24];
            if (!created.Add(id) || p.Id != "" && p.Id != id) throw Invalid("物资引用无效或重复；更新需使用当前条目的原ID。");
            int index = supplies.FindIndex(s => s.Id == id);
            var old = index < 0 ? null : supplies[index];
            if (p.Id != "" && old is null || old is not null &&
                (old.ItemId != p.ItemId || old.Name != p.Name.Trim() || old.Unit != p.Unit || p.Quantity < old.Claimed))
                throw Invalid("不能更换已记录物资的身份或单位，也不能把总量改为低于已领取量。");
            if (old is not null && p.Id == "" && (old.Quantity != p.Quantity || old.Permission != p.Permission))
                throw Invalid("该来源的物资已记录；变化请使用原ID更新，不能重新创建来补满库存。");
            var next = new StorySupply(id, c.SceneId, p.ItemId, p.Name.Trim(), p.Quantity, old?.Claimed ?? 0, p.Unit, p.Permission, p.Source);
            if (index < 0) supplies.Add(next); else supplies[index] = next;
        }
        var normalized = grants?.ToArray();
        for (int i = 0; i < (normalized?.Length ?? 0); i++)
        {
            var grant = normalized![i];
            if (grant is null || grant.ItemId is null || grant.Name is null || grant.Quantity is < 1 or > 9999)
                throw Invalid("领取身份或数量无效。");
            if (grant.ItemId == "") grant = grant with { Name = grant.Name.Trim() };
            normalized[i] = grant;
            var previous = (intent.StoryAcquisitions ?? []).FirstOrDefault(g => g.ItemId == grant.ItemId && g.Name.Trim() == grant.Name);
            var matches = supplies.Where(s => (s.Source.Kind == Stock && s.SceneId == c.SceneId && Current(c).Any(x => x.Id == s.Id) || IsCurrent(c, s)) && s.ItemId == grant.ItemId && s.Name == grant.Name.Trim()).ToArray();
            if (grant.Source?.Kind != "supply")
            {
                if (matches.Length > 0) throw Invalid("该物品已有当地物资记录；领取必须引用其supply ID，不能绕过剩余量。");
                continue;
            }
            if (string.IsNullOrWhiteSpace(grant.Source.Detail) || grant.Source.Detail.Length > 240 || grant.Source.Detail.Any(char.IsControl))
                throw Invalid("领取需要当前交付依据。");
            // Empty reference is allowed only for an unambiguous matching declaration in this same transaction.
            var supply = grant.Source.Id == ""
                ? matches.Where(s => created.Contains(s.Id)).SingleOrDefaultSafe()
                : matches.FirstOrDefault(s => s.Id == grant.Source.Id);
            if (supply is null) throw Invalid("领取需引用当前场景同一物品的物资ID；新声明引用为空时必须唯一匹配。");
            grant = grant with { Source = grant.Source with { Id = supply.Id } };
            normalized[i] = grant;
            if (previous is not null)
            {
                if (previous.Quantity != grant.Quantity || previous.Source?.Kind != "supply" || previous.Source.Id != supply.Id)
                    throw Invalid("本行动已记录领取；不能更换来源或数量重复领取。");
                continue;
            }
            if (supply.Permission != "allowed" || supply.Remaining < grant.Quantity)
                throw Invalid("尚无领取许可或剩余量不足；未保存叙事、物资或背包变化。");
            int index = supplies.FindIndex(s => s.Id == supply.Id);
            supplies[index] = supply with { Claimed = supply.Claimed + grant.Quantity };
        }
        return (supplies, normalized);
    }

    private static StorySupply? SingleOrDefaultSafe(this IEnumerable<StorySupply> source)
    {
        var matches = source.Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
    private static void ValidateIdentity(string itemId, string name)
    {
        if (itemId == "")
        {
            if (name.Trim().Length is < 1 or > 60 || name.Any(char.IsControl)) throw Invalid("自定义物资名称无效。");
        }
        else if (name != "" || !StoryInventory.CatalogIds(includeWearables: true).Contains(itemId, StringComparer.Ordinal))
            throw Invalid("标准物资必须使用支持的目录ID及空名称。");
    }
    private static GameException Invalid(string message) => new("invalid_story_items", message);
}
