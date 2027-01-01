using System.Text.Json.Serialization;

namespace DiceRealm.Server.Domain;

// Author-declared eligible entry places and a main-story anchor. Coordinates are not
// distances; only initially traversable authored exits supply the distance evidence.
// Brief: what the players may read before play begins and look up at any time after: who hired them, the pay, the load, the road.
// It is shown as written, so nothing in it may be a secret; the AI host is told that they have read it and does not recite it.
public sealed record ContentOpening(string MainSceneId, string[] EntrySceneIds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ContentBrief[]? Brief = null,
    // The people and places the brief speaks of by name: whoever has read it knows them (Revealed.Learn).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? About = null);
public sealed record ContentBrief(string Label, string Text);
public sealed class AdventureOpeningState
{
    public required string SceneId { get; init; }
    public string PublicText { get; set; } = "";
    public int PublicSequence { get; set; }
    // Who was at the table when it was told. The one passage is everybody's, so they share its event.
    public List<AdventureOpeningEntry> Entries { get; init; } = [];
    // Seats that have said they are ready, while the table is still gathering.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Ready { get; set; }
}
public sealed record AdventureOpeningEntry(string ActorId, string EventId, int Sequence, string PrivateText);
public sealed record AdventureOpeningView(string SceneId, string PublicText, int PublicSequence, bool Needed, PrivateStoryPart[] PrivateParts)
{
    // The arrival lines rooms begun before contract 82 were told, in order; nobody is written one any more.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OpeningArrival[]? Arrivals { get; init; }
    // How many are still making a character for this table.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Making { get; init; }
    // Nothing has happened since the opening but others coming in: the moment for a new player's first words.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Fresh { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ContentBrief[]? Brief { get; init; }
    // The adventure's own name, to put over it.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Adventure { get; init; }
    // While the table gathers: who says when to begin, and who is ready.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Captain { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Ready { get; init; }
}
public sealed record OpeningArrival(string ActorId, int Sequence, string Text);

public static class AdventureOpenings
{
    public static string SelectScene(AdventureDocument document)
    {
        if (document.Opening is not { } opening) return document.StartSceneId;
        var scenes = document.Scenes.ToDictionary(s => s.Id, StringComparer.Ordinal);
        if (!scenes.ContainsKey(opening.MainSceneId ?? "") || opening.EntrySceneIds is not { Length: > 0 and <= 32 } ||
            opening.EntrySceneIds.Distinct(StringComparer.Ordinal).Count() != opening.EntrySceneIds.Length ||
            opening.EntrySceneIds.Any(id => id is null || !scenes.ContainsKey(id)))
            throw new GameException("invalid_content", "opening 必须指定真实主线场景和不重复的可入场地点。");
        long Distance(string start)
        {
            var distance = new Dictionary<string, long>(StringComparer.Ordinal) { [start] = 0 };
            var queue = new PriorityQueue<string, long>(); queue.Enqueue(start, 0);
            while (queue.TryDequeue(out var current, out long cost))
            {
                if (cost != distance[current]) continue;
                if (current == opening.MainSceneId) return cost;
                foreach (var exit in scenes[current].Exits.Where(e => e.When.All.All(f => f == "visited:" + start) &&
                    (e.When.Any.Length == 0 || e.When.Any.Contains("visited:" + start)) && !e.When.None.Contains("visited:" + start)))
                {
                    long next = cost + exit.Seconds;
                    if (!distance.TryGetValue(exit.Target, out long prior) || next < prior)
                    { distance[exit.Target] = next; queue.Enqueue(exit.Target, next); }
                }
            }
            return long.MaxValue;
        }
        var chosen = opening.EntrySceneIds.Select((id, order) => new { Id = id, Order = order, Distance = Distance(id) })
            .OrderBy(s => s.Distance).ThenBy(s => s.Order).First();
        if (chosen.Distance == long.MaxValue || string.IsNullOrWhiteSpace(scenes[chosen.Id].Arrival))
            throw new GameException("invalid_content", "opening 的入场地点须可沿初始路线到达主线，并有公开现场资料。");
        return chosen.Id;
    }
    public static void ValidateState(Campaign c)
    {
        if (c.Opening is not { } opening) return;
        if (c.Adventure?.Opening is null || opening.SceneId != SelectScene(c.Adventure) || opening.PublicText is null ||
            opening.PublicText.Length > 4096 || opening.Entries is null || opening.PublicSequence < 0 || opening.PublicSequence > c.Version ||
            opening.PublicSequence == 0 && opening.PublicText.Length != 0 ||
            (opening.PublicSequence == 0 ? opening.Entries.Count != 0 : opening.Entries.FirstOrDefault()?.Sequence != opening.PublicSequence) ||
            opening.Entries.Any(e => e is null) ||
            opening.Entries.Select(e => e.ActorId).Distinct(StringComparer.Ordinal).Count() != opening.Entries.Count ||
            opening.Entries.Any(e => e.Sequence < opening.PublicSequence || e.Sequence > c.Version ||
                !Guid.TryParseExact(e.EventId, "D", out _) || string.IsNullOrEmpty(e.ActorId) || e.PrivateText is null || e.PrivateText.Length > 1024))
            throw new GameException("invalid_opening", "开场记录损坏；原存档保留。", 409);
    }
    // The table is still gathering: nothing is told and nobody acts until the captain begins, once, for everybody.
    public static bool Needed(Campaign c) => c.Opening is { PublicSequence: 0 };
    // Who says when to begin: whoever runs the room, where they have a character in it; the others in the order they sat down. A
    // seat known to be away passes it on, so that nobody waits for a closed page.
    public static string? Captain(Campaign c)
    {
        var seats = PartyEngine.Characters(c).Select(p => p.Id).OrderByDescending(id => id == PartyEngine.HostId).ToArray();
        return seats.FirstOrDefault(id => SeatPresence.Known(c.Id, id) != false) ?? seats.FirstOrDefault();
    }
    // Came to the table after the opening and is in no passage yet: the host brings them in with what they first do.
    public static string[] Newcomers(Campaign c) => c.Opening is not { PublicSequence: > 0 } opening ? [] : PartyEngine.Characters(c)
        .Where(p => opening.Entries.All(e => e.ActorId != p.Id) &&
            !c.Events.Any(e => e.Sequence > opening.PublicSequence && e.Narrative.Length > 0 && (e.ActorId == p.Id || e.Narrative.Contains(p.Character.Name, StringComparison.Ordinal))))
        .Select(p => p.Character.Name).ToArray();
    // An adventure that wrote no brief is introduced by what it says everybody knows, and by the work in hand.
    public static ContentBrief[] Brief(Campaign c) => c.Adventure?.Opening?.Brief is { Length: > 0 } brief ? brief :
        [.. (c.Adventure?.InitialKnowledge ?? []).Where(k => k.Visibility == "public" && k.RevealSceneId.Length == 0).Select(k => new ContentBrief(k.Name, k.Summary)),
         .. ContentRuntime.World(c).Quests.Where(q => q.Status == "active").Select(q => new ContentBrief(q.Title, q.Summary))];
    public static AdventureOpeningView? View(Campaign c, IEnumerable<GameEvent>? events = null)
    {
        if (c.Opening is not { } opening) return null;
        var parts = opening.Entries.Where(e => e.PrivateText.Length > 0 && ActionUnderstanding.MaySeePrivate(c, e.ActorId))
            .Select(e => PrivateStories.Part(c, "event", e.EventId, e.Sequence, e.ActorId, e.PrivateText)!)
            .Concat((events ?? c.Events).Where(e => opening.Entries.Any(entry => entry.EventId == e.Id && entry.Sequence == e.Sequence))
                .SelectMany(e => PrivateStories.Parts(c, e)))
            .DistinctBy(p => p.Source).ToArray();
        var arrivals = (events ?? c.Events).Where(e => e.Sequence != opening.PublicSequence && e.Narrative.Length > 0 &&
                opening.Entries.Any(entry => entry.EventId == e.Id && entry.Sequence == e.Sequence))
            .OrderBy(e => e.Sequence).Select(e => new OpeningArrival(e.ActorId, e.Sequence, e.Narrative)).ToArray();
        return new(opening.SceneId, opening.PublicText, opening.PublicSequence, Needed(c), parts) 
        {
            Arrivals = arrivals.Length > 0 ? arrivals : null,
            // Once play is on, what everybody knows and the work in hand stand in the journal on their own.
            Brief = (Needed(c) ? Brief(c) : c.Adventure?.Opening?.Brief) is { Length: > 0 } brief ? brief : null,
            Adventure = c.Adventure?.Name,
            Captain = Needed(c) ? Captain(c) : null,
            Making = Needed(c) ? SeatPresence.Makers(c.Id) : 0,
            Ready = Needed(c) ? [.. opening.Ready ?? []] : null,
            Fresh = opening.PublicSequence > 0 && !c.Events.Any(e => e.Sequence > opening.PublicSequence && opening.Entries.All(entry => entry.EventId != e.Id))
        };
    }
}
