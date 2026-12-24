namespace DiceRealm.Server.Domain;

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
        choice.Kind == "combat.start" ? ContentRuntime.AvailableEncounter(c) is { } fight ? "与" + Fight(c, fight) + "交战" : choice.Label :
        ContentRuntime.IsContentKind(choice.Kind) && ContentRuntime.FindAction(c, choice.Kind, choice.Target)?.Check is not null ? Check : choice.Label;

    public const string Unseen = "没现身的敌人";
    // Nobody has shown themselves yet: that a fight can begin here is the host's to know, never an option on a player's page.
    public static bool Ambush(Campaign c) => ContentRuntime.AvailableEncounter(c) is { } fight && (fight.Hidden || Fight(c, fight) == Unseen);

    // A fight goes by who is fought, as the party knows them: its title in the script (双子池守卫) names a place nobody has heard of.
    // Nor whoever still hides from the party.
    public static string Fight(Campaign c, ContentEncounter encounter) => encounter.Enemies.Where(e => c.Board?.Entities.FirstOrDefault(p =>
            p.Source.Kind == "enemy" && p.Source.EncounterId == encounter.Id && p.Source.Id == e.Id) is not { } piece || SharedBoard.CanView(c, piece, true)).Select(e => NpcNames.EnemyName(c, e)).GroupBy(NpcNames.Kind, StringComparer.Ordinal)
        .Select(alike => alike.Count() > 1 ? alike.Key + "×" + alike.Count() : alike.First()).ToArray() switch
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

    // What was earned is known at once; whom it was earned from only by a name the players have heard (解决诺斯怪).
    public static string[]? Awards(Campaign c, string[]? lines) => lines is null || PartyEngine.IsHost(c) ? lines : lines.Select(line =>
        Names(c).Any(name => NpcNames.Mentioned(line, name, true) && !Told(c, (text, _) => NpcNames.Mentioned(text, name, true))) || UnheardPlace(c, line)
            ? line[(line.LastIndexOf('：') + 1)..] : line).ToArray();
    // A line may shorten a place's title (克拉摩窝点 for 克拉摩窝点洞口): four letters and more in common are that place's name.
    private const int PlaceLetters = 4;
    private static bool UnheardPlace(Campaign c, string line) => (c.Adventure?.Scenes ?? []).Select(s => s.Title).Any(title =>
    {
        string shared = "";
        for (int from = 0; from < title.Length; from++)
            for (int length = title.Length - from; length > Math.Max(shared.Length, PlaceLetters - 1); length--)
                if (line.Contains(title.Substring(from, length), StringComparison.Ordinal)) { shared = title.Substring(from, length); break; }
        return shared.Length > 0 && !Told(c, (text, _) => text.Contains(shared, StringComparison.Ordinal));
    });
    private static IEnumerable<string> Names(Campaign c) => (c.Adventure?.Npcs ?? []).Select(n => n.Name)
        .Concat((c.Adventure?.Scenes ?? []).Where(s => s.Encounter is not null).SelectMany(s => s.Encounter!.Enemies).Select(e => e.Name))
        .Where(n => n.Length > 1).Distinct(StringComparer.Ordinal);

    // A place by the name the players know: the one the host gave it, or its title once they have read it.
    public const string Unfamiliar = "陌生的地方";
    public static string Place(Campaign c, string id) => c.PlaceNames?.GetValueOrDefault(id) is { } named ? named
        : PartyEngine.IsHost(c) ? Adventure.ForScene(c, id).Title : Known(c, id) ? Adventure.PlaceName(c, id) : Unfamiliar;
    // The same for whoever reads it (a save's name); a place nobody has named yet, for the host to name.
    public static string PublicPlace(Campaign c, string id) => c.PlaceNames?.GetValueOrDefault(id) ?? (Known(c, id) ? Adventure.PlaceName(c, id) : Unfamiliar);
    private static bool Known(Campaign c, string id) => c.PlaceNames is null || !c.VisitedScenes.Contains(id) && id != c.SceneId || WorldRoutes.PublicPlace(c, id) ||
        Ways(c).Any(w => w.Exit.Target == id && Signed(w.Exit)) || Told(c, (text, scene) => NamesPlace(c, id, text, scene));
    // The host names the place the party stands in, or the one it is about to set out for.
    public static void Name(Campaign c, string? name, string? id = null)
    {
        id ??= c.SceneId;
        if (string.IsNullOrWhiteSpace(name) || c.PlaceNames is null || c.PlaceNames.ContainsKey(id)) return;
        name = name.Trim().Trim('「', '」', '。');
        if (name.Length is > 0 and <= 16 && !name.Any(char.IsControl)) c.PlaceNames[id] = name;
    }

    // What a way leads to can be told from here when it stands in sight, as the houses along a street do, or when the way opened
    // only once the party had learned of it. Not so the next room behind its door, nor what lies far down a road: nobody knows what
    // that is until they look or are told. Those still unnamed stand together as one entry beside the place that leads to them.
    private const int StepsAway = 120, InSight = 300;
    private static bool Signed(ContentExit way) => way.Seconds > StepsAway && (way.Seconds <= InSight || way.When.All.Length + way.When.Any.Length > 0);
    private static (string From, ContentExit Exit)[] Ways(Campaign c) => c.VisitedScenes.Prepend(c.SceneId).Distinct(StringComparer.Ordinal)
        .SelectMany(from => WorldRoutes.Exits(c, from).Select(e => (from, e))).ToArray();
    public static bool Nameless(Campaign c, string id) => c.PlaceNames is not null && !c.PlaceNames.ContainsKey(id) && !c.VisitedScenes.Contains(id) && id != c.SceneId &&
        !WorldRoutes.PublicPlace(c, id) && Ways(c).Where(w => w.Exit.Target == id).All(w => !Signed(w.Exit)) && !Told(c, (text, scene) => NamesPlace(c, id, text, scene));
    private const string Beyond = "beyond:";
    private static Dictionary<string, string> Unnamed(Campaign c)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (PartyEngine.IsHost(c) || !ContentRuntime.Ready(c)) return result;
        var been = c.VisitedScenes.Prepend(c.SceneId).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var room in Ways(c).Where(w => !been.Contains(w.Exit.Target) && c.PlaceNames?.ContainsKey(w.Exit.Target) != true && !WorldRoutes.PublicPlace(c, w.Exit.Target)).GroupBy(w => w.Exit.Target))
            if (room.All(w => !Signed(w.Exit)) && !Told(c, (text, scene) => NamesPlace(c, room.Key, text, scene))) result[room.Key] = room.First().From;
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
        if (!PartyEngine.IsHost(c) && c.PlaceNames is not null) map = map with { Nodes = map.Nodes.Select(n => n.State is "current" or "visited" || c.PlaceNames.ContainsKey(n.Id) ? n with { Title = Place(c, n.Id) } : n).ToArray() };
        if (unnamed.Count == 0) return map;
        string Shown(string id) => unnamed.TryGetValue(id, out var from) ? Beyond + from : id;
        return map with
        {
            Nodes = map.Nodes.OrderByDescending(n => n.CanTravel).GroupBy(n => Shown(n.Id)).Select(g => unnamed.TryGetValue(g.First().Id, out var from)
                ? g.First() with { Id = g.Key, Title = BeyondTitle(c, from, unnamed) } : g.First()).OrderBy(n => Array.FindIndex(map.Nodes, m => Shown(m.Id) == n.Id)).ToArray(),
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

    // By its whole title, or by the room's own name (红标帮窝点·军械库) where the site itself is what is being told of: every inn has a common room.
    private static bool NamesPlace(Campaign c, string id, string text, string? scene)
    {
        string title = Adventure.PlaceName(c, id);
        if (text.Contains(title, StringComparison.Ordinal)) return true;
        int dot = title.IndexOf('·');
        return dot > 0 && dot < title.Length - 2 && text.Contains(title[(dot + 1)..], StringComparison.Ordinal) && scene is { Length: > 0 } &&
            (c.Adventure!.Scenes.FirstOrDefault(s => s.Id == scene)?.Title ?? "").StartsWith(title[..(dot + 1)], StringComparison.Ordinal);
    }

    private static bool Lurking(Campaign c, NpcView person)
    {
        var fights = (c.Adventure?.Scenes ?? []).Select(s => s.Encounter).OfType<ContentEncounter>().Where(e => e.Enemies.Any(x => x.NpcId == person.Id)).ToArray();
        return fights.Length > 0 && fights.All(e => !c.AttemptedEncounters.Contains(e.Id) && c.Combat?.DefinitionId != e.Id && (c.CombatAgentSessions ?? []).All(s => s.EncounterId != e.Id)) &&
            !Told(c, (text, _) => NpcNames.Mentioned(text, person.PublicName, true));
    }

    // Whether anything this viewer could read tells of it; the text comes with the place it was told in. The latest events are at
    // hand; what was told before them stays with the action it answered.
    private static bool Told(Campaign c, Func<string, string?, bool> tells)
    {
        bool Tells(string? text, string? scene) => text is { Length: > 0 } && tells(text, scene);
        return c.PendingIntents.Any(i => i.Published && !i.PrivateRoot && Tells(i.Narrative, i.ResultOrigin?.SceneId)) ||
            c.Events.Any(e => (Tells(e.Narrative, e.Origin?.SceneId) || Tells(e.Text, e.Origin?.SceneId) || Tells(e.PrivateText, e.Origin?.SceneId) ||
                (e.PrivateMessages ?? []).Any(m => Tells(m.Text, e.Origin?.SceneId))) && Read(e)) ||
            (c.SharedStories ?? []).Any(s => Tells(s.Text, null));
        bool Read(GameEvent e)
        {
            if (!ActionUnderstanding.VisibleTo(c, e)) return false;
            var seen = ActionUnderstanding.Telling(c, e); string? scene = e.Origin?.SceneId;
            return Tells(seen.Narrative, scene) || Tells(seen.Text, scene) || Tells(seen.PrivatePart?.Text, scene) || (seen.PrivateParts ?? []).Any(p => Tells(p.Text, scene));
        }
    }
}
