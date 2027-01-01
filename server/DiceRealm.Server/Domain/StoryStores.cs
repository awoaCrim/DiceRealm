using System.Text.Json.Serialization;

namespace DiceRealm.Server.Domain;

// Where things are kept that are in nobody's pack: a wagon, a mule, a camp, a chest at the inn, a hiding place. The engine
// knows three things of one: where it is (with the party, or left at a place), what lies in it, and that taking makes it less
// and putting makes it more (StorySupplies). What it is, is the adventure's to say (ContentStock) or the host's in play.
// SceneId: where it was left; empty for one of the adventure's that nobody has moved.
public sealed record StorePlace(string Id, string Name, string Kind, bool WithParty, string SceneId = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Gone = false);
public sealed record StoreItem(string ItemId, string Name, int Quantity, string Unit = "", string Look = "");
// Store: one there is; empty for a new one. With: goes along or stays here. Gone: sold, lost or handed over; Goods: what becomes of all
// that lies in it then, "gone" with it or unloaded "here".
public sealed record PartyStoreRequest(string Reason, string Store = "", string Name = "", string Kind = "", bool? With = null, bool Gone = false, StoreItem[]? Items = null, string? Goods = null);
public sealed record StoreView(string Id, string Name, string Kind, bool WithParty, bool Here, string Place, StoredView[] Items, bool Moves);
public sealed record StoredView(string Id, string ItemId, string Name, int Quantity, string Unit, string Look);

public static class StoryStores
{
    public const string Default = "chest";
    public static readonly string[] Kinds = ["wagon", "animal", "camp", "chest", "cache"];
    // A camp and a hiding place are where they are.
    public static bool Moves(StorePlace place) => place.Kind is not ("camp" or "cache");
    private const int Most = 24;

    public static (StorePlace Place, ContentStock? Written)[] All(Campaign c)
    {
        var moved = c.Stores ?? [];
        var written = (c.Adventure?.Stocks ?? []).Where(s => ContentRuntime.Matches(c, s.Here)).Select(s =>
            (moved.FirstOrDefault(p => p.Id == s.Id) ?? new(s.Id, s.Name, s.Kind ?? Default, s.Follows), (ContentStock?)s));
        return [.. written.Concat(moved.Where(p => c.Adventure?.Stocks?.Any(s => s.Id == p.Id) != true).Select(p => (p, (ContentStock?)null))).Where(x => !x.Item1.Gone)];
    }
    public static bool IsHere(Campaign c, StorePlace place, ContentStock? written) =>
        place.WithParty || (place.SceneId.Length > 0 ? place.SceneId == c.SceneId : written?.SceneIds.Contains(c.SceneId) == true);
    public static StorePlace? Here(Campaign c, string? id) => id is { Length: > 0 } && All(c).FirstOrDefault(x => x.Place.Id == id) is { Place: not null } found && IsHere(c, found.Place, found.Written) ? found.Place : null;

    // Why one cannot be reached: it is no more, or it stands somewhere else.
    public static string Away(Campaign c, string? id) =>
        c.Stores?.FirstOrDefault(p => p.Id == id) is { Gone: true } gone ? gone.Name + "已经不在了。"
        : All(c).FirstOrDefault(x => x.Place.Id == id) is { Place: { } place } x ? $"{place.Name}留在了{Stands(c, x.Place, x.Written)}，不在这里。" : "没有这个放东西的地方。";
    private static string Stands(Campaign c, StorePlace place, ContentStock? written) => Revealed.PublicPlace(c, place.SceneId.Length > 0 ? place.SceneId
        : written!.SceneIds.FirstOrDefault(s => s == c.SceneId) ?? written.SceneIds.FirstOrDefault(c.VisitedScenes.Contains) ?? written.SceneIds[0]);

    // Goes along with the party from here, or stays where the party is now.
    public static void Move(Campaign c, StorePlace place, bool with) => Keep(c, place with { WithParty = with, SceneId = with ? "" : c.SceneId });
    // The party is led away without what it had with it.
    public static void LeaveBehind(Campaign c) { foreach (var x in All(c).Where(x => x.Place.WithParty)) Move(c, x.Place, false); }
    private static void Keep(Campaign c, StorePlace place) => c.Stores = [.. (c.Stores ?? []).Where(p => p.Id != place.Id), place];

    // The host's word in play: a new one comes to the party, one goes along or stays, one is gone. Items: what a text says lies in
    // it, put down whole before the first of it is taken, so that a cart of goods runs out like any other.
    public static Resolution Set(Campaign c, PartyStoreRequest request)
    {
        string reason = request.Reason?.Trim() ?? "";
        if (reason.Length is < 1 or > 300 || reason.Any(char.IsControl)) throw Invalid("写明依据。");
        StorePlace place; string told;
        if (request.Store is { Length: > 0 })
        {
            place = Here(c, request.Store) ?? throw Invalid(Away(c, request.Store) + "照 stores 里 here=true 的 id 填。");
            if (request.Gone) return Done(Gone(c, place, request.Goods));
            if (request.With == true && !Moves(place)) throw Invalid(place.Name + "是个地方，带不走，东西可以拿出来。");
            told = request.With is not { } with || with == place.WithParty ? "" : with ? $"队伍带上了{place.Name}。" : $"{place.Name}留在了这里。";
            if (request.With is { } goes) Move(c, place, goes);
        }
        else
        {
            string name = request.Name?.Trim() ?? "";
            if (name.Length is < 1 or > 24 || name.Any(char.IsControl) || !Kinds.Contains(request.Kind)) throw Invalid("新的储物点要有名字和 kind。");
            if (All(c) is var all && (all.Length >= Most || all.Any(x => x.Place.Name == name))) throw Invalid("已经有这个储物点了，用它的 id。");
            place = new("store-" + Guid.NewGuid().ToString("N")[..12], name, request.Kind, request.With == true, request.With == true ? "" : c.SceneId);
            Keep(c, place); told = request.With == true ? $"队伍有了{name}。" : $"可以把东西放进{name}了。";
        }
        var items = request.Items ?? [];
        if (items.Length > 24 || items.Any(i => i is null || i.Quantity is < 1 or > 9999 || i.Unit is not { Length: > 0 and <= 24 } || i.Unit.Any(char.IsControl))) throw Invalid("items 写每样东西的数量和单位。");
        foreach (var item in items) StorySupplies.PutIn(c, place, item, whole: true);
        if (told.Length == 0 && items.Length == 0) throw Invalid("没有要改的。");
        return Done(told.Length > 0 ? told : $"点清了{place.Name}上的东西。");
        Resolution Done(string summary) => new("resolved", "party.store", summary, null, ["store:" + place.Id]);
    }

    // It leaves the party, and nothing in it is forgotten on the way: the host says whether that goes too.
    private static string Gone(Campaign c, StorePlace place, string? goods)
    {
        var held = StorySupplies.In(c, place, c.Adventure?.Stocks?.FirstOrDefault(s => s.Id == place.Id)).Where(s => s.Remaining > 0).ToArray();
        string list = string.Join("、", held.Select(s => $"{s.Called} {s.Left}"));
        if (held.Length > 0 && goods is not ("gone" or StorySupplies.Here)) throw Invalid($"{place.Name}里还有{list}：跟着一起没了写 goods=gone，卸下来留在这里写 goods=here。");
        if (goods == StorySupplies.Here) foreach (var s in held) StorySupplies.SetDown(c, s.ItemId, s.Name, s.Remaining, s.Unit, s.Look);
        c.StorySupplies = c.StorySupplies?.Where(s => s.Source.Kind != StorySupplies.Stock || s.Source.Id != place.Id).ToList();
        Keep(c, place with { Gone = true, WithParty = false, SceneId = c.SceneId });
        return place.Name + "不再归队伍用了" + (held.Length == 0 ? "。" : goods == StorySupplies.Here ? $"，里面的{list}卸在了这里。" : $"，里面的{list}也跟着没了。");
    }

    // What the players' page shows: all that is with them or has been in their hands. One of the adventure's that nobody touched is
    // the host's to bring up.
    public static StoreView[]? View(Campaign c) => All(c).Where(x => x.Written is null || x.Place.WithParty || c.Stores?.Any(p => p.Id == x.Place.Id) == true || StorySupplies.Touched(c, x.Place.Id))
        .Select(x => new StoreView(x.Place.Id, x.Place.Name, x.Place.Kind, x.Place.WithParty, IsHere(c, x.Place, x.Written),
            x.Place.WithParty ? "" : Stands(c, x.Place, x.Written),
            [.. StorySupplies.In(c, x.Place, x.Written).Where(s => s.Remaining > 0).Select(s => new StoredView(s.Id, s.ItemId, s.Called, s.Remaining, s.Unit, StorySupplies.Look(c, s)))], Moves(x.Place))).ToArray() is { Length: > 0 } stores ? stores : null;

    private static GameException Invalid(string message) => new("invalid_party_store", message + "什么都没有改。");
}
