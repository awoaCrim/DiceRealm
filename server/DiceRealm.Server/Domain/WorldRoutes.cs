namespace DiceRealm.Server.Domain;

// Ways the AI host has settled during play, over the immutable authored adventure: a way its text describes but its data lacks,
// one that opened, fell in or was barred, or the way to a place found in play. The host's word stands over the authored exit.
public sealed record WorldPlace(string Id, string MemoryId,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Setting = null);
public sealed record WorldRoute(string Id, string From, string To, int Seconds, bool Bidirectional, bool Open,
    int Revision, int OriginSequence, int UpdatedSequence, string ActorId, string Reason);
public sealed class WorldAtlas
{
    public int SchemaVersion { get; init; } = 1;
    public List<WorldPlace> Places { get; init; } = [];
    public List<WorldRoute> Routes { get; init; } = [];
}
// Setting: what kind of place a newly found one is (SceneMusic.Settings).
public sealed record WorldWay(string SceneId, string MemoryId, int Seconds, bool Bidirectional, bool Open, string? Setting = null);
public sealed record WorldRouteRequest(WorldWay[] Ways, string Reason);
public sealed record WorldRouteView(string Id, string From, string FromTitle, string To, string ToTitle, int Seconds,
    bool Bidirectional, bool Open, int Revision, string Reason, int UpdatedSequence);

// Model v28 read projection. Only dynamic routes have a writable route ID.
public sealed record KnownWorldRoute(string Source, string Id, string From, string FromTitle, string To,
    string ToTitle, int Seconds, bool Open, bool Bidirectional, bool CanTravel, bool Editable);

public static class WorldRoutes
{
    public const int MaximumPlaces = 512, MaximumRoutes = 2048;

    public static void ValidateState(Campaign c)
    {
        if (c.WorldAtlas is not { } atlas) return;
        bool BadText(string? text, int max) => string.IsNullOrWhiteSpace(text) || text.Length > max ||
            text.Any(ch => char.IsControl(ch) && ch is not ('\n' or '\r' or '\t'));
        if (atlas.SchemaVersion != 1 || atlas.Places is null || atlas.Routes is null || atlas.Places.Count > MaximumPlaces || atlas.Routes.Count > MaximumRoutes ||
            atlas.Places.Any(p => p is null || p.Id is null || !p.Id.StartsWith("world-", StringComparison.Ordinal) ||
                !Guid.TryParseExact(p.Id[6..], "N", out _) || c.Adventure?.Scenes.Any(s => s.Id == p.Id) == true ||
                WorldMemories.Find(c, p.MemoryId)?.Kind != "place") ||
            atlas.Places.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != atlas.Places.Count ||
            atlas.Places.Select(p => p.MemoryId).Distinct(StringComparer.Ordinal).Count() != atlas.Places.Count)
            throw InvalidState();
        var nodes = (c.Adventure?.Scenes.Select(s => s.Id) ?? []).Concat(atlas.Places.Select(p => p.Id)).ToHashSet(StringComparer.Ordinal);
        var pairs = new HashSet<(string, string)>();
        foreach (var r in atlas.Routes)
        {
            if (r is null || !Guid.TryParseExact(r.Id, "D", out var id) || id == Guid.Empty || !nodes.Contains(r.From) || !nodes.Contains(r.To) || r.From == r.To ||
                r.Seconds is < 1 or > 604800 || r.Revision < 1 || r.OriginSequence < 1 || r.UpdatedSequence < r.OriginSequence || r.UpdatedSequence > c.Version ||
                r.ActorId != PartyEngine.HostId && !c.PartyMembers.Any(m => m.Id == r.ActorId) || BadText(r.Reason, 500) ||
                !pairs.Add(string.CompareOrdinal(r.From, r.To) < 0 ? (r.From, r.To) : (r.To, r.From)))
                throw InvalidState();
        }
        if (atlas.Routes.Select(r => r.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != atlas.Routes.Count) throw InvalidState();
    }
    private static GameException InvalidState() => new("invalid_world_atlas", "世界路线存档版本或引用损坏，未修改原记录。请核对匹配版本与备份。", 409);

    private static WorldMemoryEntry? PublicMemory(Campaign c, string id) => WorldMemories.Find(c, id) is { } m && WorldMemories.IsPublic(c, m) ? m : null;

    public static ContentScene? Scene(Campaign c, string id)
    {
        var place = c.WorldAtlas?.Places.FirstOrDefault(p => p.Id == id);
        if (place is null) return null;
        var memory = PublicMemory(c, place.MemoryId);
        return new() { Id = place.Id, Title = memory?.Name ?? "未公开地点", Summary = memory?.Summary ?? "此地点的公开记录已被隐藏，请以当前可用路线为准。",
            Arrival = memory?.Summary ?? "", Unlocated = true };
    }
    public static bool PublicPlace(Campaign c, string id) => c.WorldAtlas?.Places.Any(p => p.Id == id &&
        PublicMemory(c, p.MemoryId)?.Kind == "place") == true;

    // Pure current knowledge. Authored remote exits are revealed only from visited sources;
    // unvisited authored descriptions and hidden memory names never enter this projection.
    public static HashSet<string> KnownScenes(Campaign c)
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        if (!ContentRuntime.Ready(c)) return known;
        var visited = c.VisitedScenes.Append(c.SceneId).ToHashSet(StringComparer.Ordinal);
        foreach (var scene in c.Adventure!.Scenes.Where(s => visited.Contains(s.Id)))
        {
            known.Add(scene.Id);
            foreach (var exit in scene.Exits.Where(e => ContentRuntime.Matches(c, e.When))) known.Add(exit.Target);
        }
        foreach (var place in c.WorldAtlas?.Places ?? [])
            if (PublicPlace(c, place.Id)) known.Add(place.Id);
        foreach (var route in (c.WorldAtlas?.Routes ?? []).Where(r => r.Open))
        {
            if (visited.Contains(route.From) && c.Adventure.Scenes.Any(s => s.Id == route.To)) known.Add(route.To);
            if (route.Bidirectional && visited.Contains(route.To) && c.Adventure.Scenes.Any(s => s.Id == route.From)) known.Add(route.From);
        }
        known.Add(c.SceneId);
        return known;
    }
    public static ContentExit[] Exits(Campaign c, string from)
    {
        if (!ContentRuntime.Ready(c)) return [];
        var settled = (c.WorldAtlas?.Routes ?? []).Where(r => r.From == from || r.Bidirectional && r.To == from)
            .ToDictionary(r => r.From == from ? r.To : r.From, StringComparer.Ordinal);
        var authored = c.Adventure!.Scenes.FirstOrDefault(s => s.Id == from)?.Exits
            .Where(e => ContentRuntime.Matches(c, e.When) && settled.GetValueOrDefault(e.Target) is not { Open: false }).ToArray() ?? [];
        return [..authored, ..settled.Where(r => r.Value.Open && !authored.Any(a => a.Target == r.Key) &&
                (r.Key == c.SceneId || c.Adventure.Scenes.Any(s => s.Id == r.Key) || PublicPlace(c, r.Key)))
            .Select(r => new ContentExit(r.Key, new(), r.Value.Seconds))];
    }
    public static WorldRouteView[] View(Campaign c)
    {
        var known = KnownScenes(c);
        return (c.WorldAtlas?.Routes ?? []).Where(r => (r.From == c.SceneId || r.To == c.SceneId) && known.Contains(r.From) && known.Contains(r.To))
            .OrderBy(r => r.Id, StringComparer.Ordinal).Select(r => new WorldRouteView(r.Id, r.From, Adventure.ForScene(c, r.From).Title,
                r.To, Adventure.ForScene(c, r.To).Title, r.Seconds, r.Bidirectional, r.Open, r.Revision, r.Reason, r.UpdatedSequence)).ToArray();
    }
    public static KnownWorldRoute[] KnownRoutes(Campaign c)
    {
        var dynamic = View(c);
        var exits = Exits(c, c.SceneId);
        var authored = c.Adventure?.Scenes.FirstOrDefault(s => s.Id == c.SceneId)?.Exits ?? [];
        var routes = exits.Where(e => authored.Contains(e)).Select(e => new KnownWorldRoute(
            "authored", "", c.SceneId, Adventure.Current(c).Title, e.Target, Adventure.ForScene(c, e.Target).Title,
            e.Seconds, true, false, true, false));
        return routes.Concat(dynamic.Select(r => new KnownWorldRoute("dynamic", r.Id, r.From, r.FromTitle, r.To, r.ToTitle,
            r.Seconds, r.Open, r.Bidirectional, r.Open && (r.From == c.SceneId || r.Bidirectional) &&
                exits.Any(e => e.Target == (r.From == c.SceneId ? r.To : r.From)), true)))
            .OrderBy(r => r.Source, StringComparer.Ordinal).ThenBy(r => r.From, StringComparer.Ordinal)
            .ThenBy(r => r.To, StringComparer.Ordinal).ThenBy(r => r.Id, StringComparer.Ordinal).ToArray();
    }
    // Opens, changes or closes ways between here and elsewhere, all or none; nobody moves and no time passes.
    public static Resolution Set(Campaign c, WorldRouteRequest request)
    {
        if (c.Archived || !ContentRuntime.Ready(c) || CombatEngine.InCombat(c)) throw Invalid("现在不能改路线。");
        if (request.Ways is not { Length: >= 1 and <= 8 } || request.Ways.Any(w => w is null)) throw Invalid("ways 写 1 到 8 条路。");
        string reason = WorldMemories.Text(request.Reason, 500, multiline: true);
        var places = (c.WorldAtlas?.Places ?? []).ToList(); var routes = (c.WorldAtlas?.Routes ?? []).ToList();
        var settled = new List<WorldRoute>(); var lines = new List<string>();
        foreach (var way in request.Ways)
        {
            var (to, title) = Destination(c, way, places);
            if (settled.Any(r => r.To == to)) throw Invalid("同一个地点只写一次。");
            int index = routes.FindIndex(r => r.From == c.SceneId && r.To == to || r.From == to && r.To == c.SceneId);
            var old = index < 0 ? null : routes[index];
            if (old is null && routes.Count >= MaximumRoutes) throw Invalid("新路线已到上限。");
            var route = new WorldRoute(old?.Id ?? Guid.NewGuid().ToString(), c.SceneId, to, way.Seconds, way.Bidirectional, way.Open,
                (old?.Revision ?? 0) + 1, old?.OriginSequence ?? c.Version + 1, c.Version + 1, c.ActingActorId, reason);
            if (index < 0) routes.Add(route); else routes[index] = route;
            settled.Add(route); lines.Add(way.Open ? "可以去" + title + "了。" : "去" + title + "的路不通了。");
        }
        var atlas = c.WorldAtlas ??= new();
        atlas.Places.Clear(); atlas.Places.AddRange(places); atlas.Routes.Clear(); atlas.Routes.AddRange(routes);
        return new("resolved", "world.route", string.Concat(lines), null,
            [.. settled.SelectMany(r => new[] { "route:" + r.Id, "route-revision:" + r.Revision })]);
    }
    private static (string Id, string Title) Destination(Campaign c, WorldWay way, List<WorldPlace> places)
    {
        if (way.Seconds is < 1 or > 604800) throw Invalid("耗时须为 1 到 604800 秒。");
        string scene = way.SceneId ?? "", memoryId = way.MemoryId ?? "";
        if (scene == "" == (memoryId == "")) throw Invalid("sceneId 和 memoryId 只填一个。");
        if (memoryId == "")
        {
            if (!c.Adventure!.Scenes.Any(s => s.Id == scene) && !PublicPlace(c, scene)) throw Invalid("没有「" + scene + "」这个地点，用剧本正文后面列出的地点 id。");
            if (scene == c.SceneId) throw Invalid("队伍就在那里。");
            return (scene, Adventure.ForScene(c, scene).Title);
        }
        if (PublicMemory(c, memoryId) is not { Kind: "place", SceneId: "" } memory) throw Invalid("memoryId 要是一条公开的地点记录。");
        if (places.FirstOrDefault(p => p.MemoryId == memory.Id) is { } known)
            return known.Id != c.SceneId ? (known.Id, memory.Name) : throw Invalid("队伍就在那里。");
        if (c.Adventure!.Scenes.FirstOrDefault(s => s.Title.Equals(memory.Name, StringComparison.OrdinalIgnoreCase)) is { } same)
            throw Invalid("这个地点剧本里已经有了，用 sceneId=" + same.Id + "。");
        if (places.Count >= MaximumPlaces) throw Invalid("新地点已到上限。");
        if (way.Setting is not null && !SceneMusic.Settings.Contains(way.Setting)) throw Invalid("setting 只能是 dungeon、town 或 wild。");
        var found = new WorldPlace("world-" + Guid.NewGuid().ToString("N"), memory.Id, way.Setting); places.Add(found);
        return (found.Id, memory.Name);
    }
    private static GameException Invalid(string message) => new("invalid_world_route", message + "路线没有改动。", 409);
}
