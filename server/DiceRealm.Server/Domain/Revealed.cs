namespace DiceRealm.Server.Domain;

// Something of the adventure the players know of, and who does: ReaderId is empty for the whole table.
public sealed record HeardOf(string Id, string ReaderId);

// What the players' own pages may tell of the place the party has walked into. The script has its foes, its rooms and its
// outcomes there from the first step; the players know of them once something they could read has told of them.
public static class Revealed
{
    public static NpcView[] People(Campaign c, NpcView[] people) => people.Where(n => !Lurking(c, n)).ToArray();

    // Outside a fight the script's own ways and its fights are the host's: the players find them with words.
    public static ActionChoice[] Actions(Campaign c) => Adventure.PlayerChoices(c)
        .Where(a => !ContentRuntime.IsContentKind(a.Kind) && a.Kind != "combat.start").ToArray();

    // A check of the script is asked for by what is rolled: its own name (搜索通往军械库的暗门) would say what there is to find.
    public const string Check = "行动检定";
    public static string RollLabel(Campaign c, ActionChoice choice) =>
        choice.Kind == "combat.start" ? ContentRuntime.AvailableEncounter(c) is { } fight ? Awaited(c, fight) ? "遭遇伏击" : "与" + Fight(c, fight, ahead: true) + "交战" : choice.Label :
        ContentRuntime.IsContentKind(choice.Kind) && ContentRuntime.FindAction(c, choice.Kind, choice.Target)?.Check is not null ? Check : choice.Label;

    public const string Unseen = "没现身的敌人";
    // Foes lying in wait whom nobody has met: how many there are and what they are shows as each of them does.
    public static bool Awaited(Campaign c, ContentEncounter fight) => fight.Hidden && CombatAgentSessions.Current(c)?.Handoff.Met != true;
    // Nobody has shown themselves yet: that a fight can begin here is the host's to know, never an option on a player's page.
    public static bool Ambush(Campaign c) => ContentRuntime.AvailableEncounter(c) is { } fight && (fight.Hidden || Fight(c, fight) == Unseen);

    // A fight goes by who is fought, as the party knows them: its title in the script (双子池守卫) names a place nobody has heard of.
    // Nor whoever still hides from the party. One still ahead is with those left standing; one fought,
    // with those who came to it (units: the ids they bore in it).
    public static string Fight(Campaign c, ContentEncounter encounter, bool ahead = false, string[]? units = null) => encounter.Enemies.Where(e =>
            NpcNames.Piece(c, encounter, e) is var piece && (ahead ? !NpcNames.Fallen(c, encounter, e) : units is not { Length: > 0 } || units.Contains(e.Id) || units.Contains(piece?.Id)) &&
            (piece is null || SharedBoard.CanView(c, piece, true))).GroupBy(e => NpcNames.Kind(c, e), StringComparer.Ordinal)
        // One alone goes by the name on its piece; several alike by what they are.
        .Select(alike => alike.Count() > 1 ? alike.Key + "×" + alike.Count() : NpcNames.InstanceName(c, encounter, alike.First())).ToArray() switch
    {
        [] => Unseen,
        { Length: <= 2 } names => string.Join("、", names),
        var names => names[0] + "、" + names[1] + "等"
    };

    // How a written action came out is the story's to tell, to whom it concerns; the script's own line also carries notes to the
    // host (也可用DC20力量检定撞开). What the engine added of its own, a fall's harm, stays.
    public static Resolution Outcome(Campaign c, Resolution result)
    {
        // The marks a result leaves (redbrand-armory-secret-found) are the server's own.
        if (!PartyEngine.IsHost(c) && result.Changes.Length > 0) result = result with { Changes = [] };
        if (c.Harness is null || result.ContentActionId.Length == 0 || PartyEngine.IsHost(c) ||
            c.Adventure?.Scenes.SelectMany(s => s.Actions).FirstOrDefault(a => a.Id == result.ContentActionId) is not { } action) return result;
        string written = result.Check?.Success == false ? action.Failure.Text : action.Success.Text;
        string said = result.Check is null ? StoryAdvance.Unnamed : result.Check.Success ? "检定成功。" : "检定没有成功。";
        return result with { Summary = written.Length > 0 && result.Summary.StartsWith(written, StringComparison.Ordinal) ? said + result.Summary[written.Length..] : said };
    }

    // What the players have been shown or told of by name: ids of the adventure's people, places and encounters. The host says so with
    // each passage (world_record seen, heard), or the one who speaks in it does; the wording of a passage is never searched.
    public static void Learn(Campaign c, IEnumerable<string> ids, string[]? readers = null)
    {
        foreach (string id in ids)
            foreach (string reader in readers ?? [""])
                if (c.Heard?.Contains(new(id, reader)) != true) (c.Heard ??= []).Add(new(id, reader));
    }
    private static bool Heard(Campaign c, string id) => c.Heard?.Any(h => h.Id == id && (h.ReaderId.Length == 0 || h.ReaderId == c.ActingActorId || PartyEngine.IsHost(c))) == true;
    // Foes the host has shown this reader, wherever that was: a town's map has no pieces of them. Not those still lying in wait.
    public static bool Shown(Campaign c, ContentEncounter fight) => Heard(c, fight.Id) && !Awaited(c, fight);
    // Which of them the host means: an id, or the whole name as the adventure or the table has it. Null for what the adventure does not know.
    public static string? Meant(Campaign c, string said)
    {
        string name = said.Trim(); if (name.StartsWith("npc:", StringComparison.Ordinal)) name = name[4..];
        if (name.Length == 0 || c.Adventure is not { } adventure) return null;
        if ((adventure.Npcs.FirstOrDefault(n => n.Id == name || n.Name == name || ContentRuntime.PublicName(c, n) == name) ??
            (adventure.Npcs.Where(n => n.ShortNames?.Contains(name) == true).ToArray() is [var only] ? only : null)) is { } person) return person.Id;
        if (adventure.Scenes.FirstOrDefault(s => s.Id == name || s.Title == name || c.PlaceNames?.GetValueOrDefault(s.Id) == name) is { } place) return place.Id;
        if (adventure.Scenes.Select(s => s.Encounter).OfType<ContentEncounter>().FirstOrDefault(e => e.Id == name) is { } fight) return fight.Id;
        return ContentRuntime.WrittenHere(c).FirstOrDefault(e => e.Enemies.Any(x => x.Id == name || NpcNames.Kind(c, x) == name || NpcNames.InstanceName(c, e, x) == name))?.Id;
    }
    // Whether the whole table knows of all these: told of them, been there, or met them blade in hand.
    public static bool AllKnow(Campaign c, string[] ids) => ids.All(id => c.Heard?.Contains(new(id, "")) == true || c.AttemptedEncounters.Contains(id) ||
        (c.Adventure?.Scenes ?? []).Any(s => s.Id == id && c.VisitedScenes.Contains(id) && PublicPlace(c, id) == Adventure.PlaceName(c, id) || s.Encounter is { } e && c.AttemptedEncounters.Contains(e.Id) && e.Enemies.Any(x => x.NpcId == id)) ||
        c.Adventure?.Npcs.FirstOrDefault(n => n.Id == id) is { } person && c.VisitedScenes.Contains(person.SceneId) && Fights(c, id).Length == 0);

    // A place by the name the players know: the one the host gave it, or its title once they have read it.
    public const string Unfamiliar = "陌生的地方";
    public static string Place(Campaign c, string id) => c.PlaceNames?.GetValueOrDefault(id) is { } named ? named
        : PartyEngine.IsHost(c) ? Adventure.ForScene(c, id).Title : Known(c, id) ? Adventure.PlaceName(c, id) : Unfamiliar;
    // On the engine's own list of ways, which the host picks from: a player's copy of it goes through Ways, Intent and Ask below.
    public static string Way(Campaign c, string id) => c.PlaceNames?.GetValueOrDefault(id) ?? Adventure.PlaceName(c, id);
    // The same for whoever reads it (a save's name); a place nobody has named yet, for the host to name.
    public static string PublicPlace(Campaign c, string id) => c.PlaceNames?.GetValueOrDefault(id) ?? (Known(c, id) ? Adventure.PlaceName(c, id) : Unfamiliar);
    private static bool Known(Campaign c, string id) => c.PlaceNames is null || WorldRoutes.PublicPlace(c, id) || Ways(c).Any(w => w.Exit.Target == id && Signed(w.Exit)) || Heard(c, id);
    // The host names the place the party stands in, or the one it is about to set out for. A name made up from its looks gives
    // way to a better one: the records that went by the old name follow.
    public static void Name(Campaign c, string? name, string? id = null)
    {
        id ??= c.SceneId;
        if (string.IsNullOrWhiteSpace(name) || c.PlaceNames is null) return;
        name = name.Trim().Trim('「', '」', '。');
        string? old = c.PlaceNames.GetValueOrDefault(id);
        if (name == old || name.Length is 0 or > 24 || name.Any(char.IsControl)) return;
        c.PlaceNames[id] = name;
        if (old is null) return;
        var index = WorldMemoryIndex.For(c);
        foreach (var record in WorldMemories.Read(c, [old], "place", limit: WorldMemories.SnapshotLimit, scenes: [id]).Entries.Where(e => e.Name == old && !index.NameExists("place", name, e.Id)))
            index.Upsert(record with { Name = name, Revision = record.Revision + 1, UpdatedSequence = c.Version });
    }
    // The story said what a place is really called: whoever told it wrote the adventure's own title, and the made-up name goes.
    public static void Called(Campaign c, string[] said)
    {
        foreach (var place in (c.Adventure?.Scenes ?? []).Where(s => c.PlaceNames?.ContainsKey(s.Id) == true && said.Any(x => x.Trim() == s.Title))) Name(c, place.Title, place.Id);
    }
    // Titles of the adventure that nobody at the table has read or heard, and what the players call the place instead.
    public static bool Untold(Campaign c, string id) => c.PlaceNames is not null && PublicPlace(c, id) != Adventure.PlaceName(c, id);
    // The host works from the titles, and one slips out now and then: in what the players read, the place goes by the name they
    // know. As a record's whole name any title is one; in running text those the adventure says give the place away.
    public static Func<string, string> Veil(Campaign c, string[] said)
    {
        var titles = (c.Adventure?.Scenes ?? []).Where(s => !said.Any(x => x.Trim() == s.Id || x.Trim() == s.Title) && Untold(c, s.Id)).Select(s => (s.Title, s.TellingTitle, Shown: PublicPlace(c, s.Id))).OrderByDescending(t => t.Title.Length).ToArray();
        return titles.Length == 0 ? text => text : text => text is null ? text! : titles.FirstOrDefault(t => t.Title == text.Trim()) is { Title: not null } whole ? whole.Shown
            : titles.Where(t => t.TellingTitle).Aggregate(text, (all, t) => all.Replace(t.Title, t.Shown, StringComparison.Ordinal));
    }

    // What a way leads to can be told from here when it stands in sight, as the houses along a street do, or when the way opened
    // only once the party had learned of it. Not so the next room behind its door, nor what lies far down a road: nobody knows what
    // that is until they look or are told. Those still unnamed stand together as one entry beside the place that leads to them.
    private const int StepsAway = 120, InSight = 300;
    private static bool Signed(ContentExit way) => way.Seconds > StepsAway && (way.Seconds <= InSight || way.When.All.Length + way.When.Any.Length > 0);
    private static (string From, ContentExit Exit)[] Ways(Campaign c) => c.VisitedScenes.Prepend(c.SceneId).Distinct(StringComparer.Ordinal)
        .SelectMany(from => WorldRoutes.Exits(c, from).Select(e => (from, e))).ToArray();
    public static bool Nameless(Campaign c, string id) => c.PlaceNames?.ContainsKey(id) == false && !c.VisitedScenes.Contains(id) && id != c.SceneId && !Known(c, id);
    private const string Beyond = "beyond:";
    private static Dictionary<string, string> Unnamed(Campaign c)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (PartyEngine.IsHost(c) || !ContentRuntime.Ready(c)) return result;
        var been = c.VisitedScenes.Prepend(c.SceneId).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var room in Ways(c).Where(w => !been.Contains(w.Exit.Target) && c.PlaceNames?.ContainsKey(w.Exit.Target) != true && !WorldRoutes.PublicPlace(c, w.Exit.Target)).GroupBy(w => w.Exit.Target))
            if (room.All(w => !Signed(w.Exit)) && !Heard(c, room.Key)) result[room.Key] = room.First().From;
        return result;
    }
    // A way somebody found and was told of alone is theirs to speak of: nobody else's list has it before it is used.
    private static bool FoundApart(Campaign c, string room)
    {
        if (PartyEngine.IsHost(c) || !ContentRuntime.Ready(c) || c.VisitedScenes.Contains(room)) return false;
        var ways = c.VisitedScenes.Prepend(c.SceneId).Distinct(StringComparer.Ordinal).SelectMany(from => WorldRoutes.Exits(c, from)).Where(e => e.Target == room).ToArray();
        return ways.Length > 0 && ways.All(way => way.When.All.Any(fact => c.Events.LastOrDefault(e => e.Resolution?.Changes.Contains(fact) == true) is { Resolution.IntentId: { Length: > 0 } intent } found &&
            found.ActorId != c.ActingActorId && c.Events.Where(e => e.Resolution?.IntentId == intent && e.PrivateMessages is { Length: > 0 }).ToArray() is { Length: > 0 } kept &&
            kept.All(e => PrivateStories.Parts(c, e).Length == 0 && e.Narrative.Length == 0)));
    }
    // Two sites may each have an 警卫营房: then the site's name stands with it.
    private static string BeyondTitle(Campaign c, string from, Dictionary<string, string> unnamed)
    {
        bool far = WorldRoutes.Exits(c, from).Where(e => unnamed.GetValueOrDefault(e.Target) == from).All(e => e.Seconds > StepsAway);
        string title = Place(c, from), room = title.Split('·')[^1];
        bool shared = c.VisitedScenes.Any(id => id != from && Place(c, id).Split('·')[^1] == room);
        return (shared ? title : room) + (far ? "往前的路" : "旁没去过的地方");
    }

    public static ActionChoice[] Ways(Campaign c, ActionChoice[] choices)
    {
        var unnamed = Unnamed(c);
        choices = choices.Where(a => a.Kind != "travel" || !FoundApart(c, a.Target)).ToArray();
        return unnamed.Count == 0 ? choices : choices.Select(a => a.Kind != "travel" || !unnamed.TryGetValue(a.Target, out var from) ? a
            : a with { Target = Beyond + from, Label = "前往" + BeyondTitle(c, from, unnamed), Details = a.Details is { } d ? d with { TargetLabel = BeyondTitle(c, from, unnamed) } : null })
            .DistinctBy(a => a.Target.StartsWith(Beyond, StringComparison.Ordinal) ? (object)a.Target : a).ToArray();
    }
    public static ExplorationMap Map(Campaign c, ExplorationMap map)
    {
        var unnamed = Unnamed(c);
        var apart = map.Nodes.Where(n => FoundApart(c, n.Id)).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        if (apart.Count > 0) map = map with { Nodes = map.Nodes.Where(n => !apart.Contains(n.Id)).ToArray(), Edges = map.Edges.Where(e => !apart.Contains(e.From) && !apart.Contains(e.To)).ToArray() };
        if (!PartyEngine.IsHost(c) && c.PlaceNames is not null) map = map with { Nodes = map.Nodes.Select(n => n.State is "current" or "visited" || c.PlaceNames.ContainsKey(n.Id) ? n with { Title = Place(c, n.Id), Unnamed = !c.PlaceNames.ContainsKey(n.Id) && !Known(c, n.Id) } : n).ToArray() };
        if (unnamed.Count == 0) return map;
        string Shown(string id) => unnamed.TryGetValue(id, out var from) ? Beyond + from : id;
        return map with
        {
            Nodes = map.Nodes.OrderByDescending(n => n.CanTravel).GroupBy(n => Shown(n.Id)).Select(g => unnamed.TryGetValue(g.First().Id, out var from)
                ? g.First() with { Id = g.Key, Title = BeyondTitle(c, from, unnamed), Unnamed = true } : g.First()).OrderBy(n => Array.FindIndex(map.Nodes, m => Shown(m.Id) == n.Id)).ToArray(),
            Edges = map.Edges.Select(e => new MapEdge(Shown(e.From), Shown(e.To))).Distinct().ToArray()
        };
    }
    // Going there is put to the table before anyone has seen it: the question names it no better than the list does.
    public static PendingIntentView? Intent(Campaign c, PendingIntentView? view)
    {
        if (view is null || c.PendingIntents.FirstOrDefault(i => i.Id == view.Id) is not { } intent) return view;
        var unnamed = Unnamed(c);
        return view with { Options = view.Options.Select((o, i) => intent.Options.ElementAtOrDefault(i)?.Action is { Kind: "travel" } go && unnamed.TryGetValue(go.Target, out var from)
            ? o with { Label = "前往" + BeyondTitle(c, from, unnamed), Details = o.Details with { TargetLabel = BeyondTitle(c, from, unnamed) } } : o).ToArray() };
    }
    public static PartyAsk? Ask(Campaign c, PartyAsk? ask) =>
        ask is not null && c.PendingIntents.FirstOrDefault(i => i.Id == ask.IntentId)?.Options.FirstOrDefault()?.Action is { Kind: "travel" } go &&
            Unnamed(c) is var unnamed && unnamed.TryGetValue(go.Target, out var from) ? ask with { Label = "前往" + BeyondTitle(c, from, unnamed) } : ask;

    private static ContentEncounter[] Fights(Campaign c, string npcId) =>
        (c.Adventure?.Scenes ?? []).Select(s => s.Encounter).OfType<ContentEncounter>().Where(e => e.Enemies.Any(x => x.NpcId == npcId)).ToArray();
    private static bool Lurking(Campaign c, NpcView person)
    {
        var fights = Fights(c, person.Id);
        return fights.Length > 0 && fights.All(e => !c.AttemptedEncounters.Contains(e.Id) && c.Combat?.DefinitionId != e.Id && (c.CombatAgentSessions ?? []).All(s => s.EncounterId != e.Id)) && !Heard(c, person.Id);
    }
}
