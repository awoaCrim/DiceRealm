namespace DiceRealm.Server.Domain;

// Travel over the routes the party already knows, settled by the engine leg by leg: each leg spends its
// time and moves the whole party. A journey passes only through places already visited and stops on its
// own where the world holds the party — a place reached for the first time or an encounter that is ready and
// that the party has not yet stood before. One it faced and walked away from lets later journeys by.
public static class Journeys
{
    // Fewest-leg route to every reachable place, over the exits that are open now.
    public static IReadOnlyList<(string Target, ContentExit[] Legs)> Routes(Campaign c)
    {
        var found = new List<(string, ContentExit[])>();
        var legs = new Dictionary<string, ContentExit[]>(StringComparer.Ordinal) { [c.SceneId] = [] };
        var queue = new Queue<string>([c.SceneId]);
        while (queue.Count > 0)
        {
            var at = queue.Dequeue();
            if (at != c.SceneId && !c.VisitedScenes.Contains(at)) continue; // never route through an unvisited place
            foreach (var exit in WorldRoutes.Exits(c, at))
            {
                if (legs.ContainsKey(exit.Target)) continue;
                legs[exit.Target] = [.. legs[at], exit];
                found.Add((exit.Target, legs[exit.Target]));
                queue.Enqueue(exit.Target);
            }
        }
        // Beyond the next step a destination must be a place the party knows of.
        var known = WorldRoutes.KnownScenes(c);
        return found.Where(r => r.Item2.Length == 1 || known.Contains(r.Item1)).ToArray();
    }

    public static ContentExit[]? Route(Campaign c, string target) => Routes(c).FirstOrDefault(r => r.Target == target).Legs;

    public static Resolution Walk(Campaign c, string target)
    {
        var route = Route(c, target) ?? throw new GameException("action_unavailable", "当前路线已不可用。", 409);
        var passed = new List<string>();
        var changes = new List<string>();
        Face(c);
        for (int i = 0; i < route.Length; i++)
        {
            var leg = route[i];
            Remains.PickUp(c);
            bool first = Enter(c, leg.Target, leg.Seconds);
            if (i == 0) ActionUnderstanding.WithdrawPartyProposals(c);
            changes.Add("scene:" + leg.Target);
            var scene = Adventure.Current(c);
            bool last = i == route.Length - 1;
            var waiting = ContentRuntime.AvailableEncounter(c);
            if (!last && !first && (waiting is null || c.FacedEncounters.Contains(waiting.Id))) { passed.Add(Revealed.PublicPlace(c, scene.Id)); continue; }
            Face(c);
            string here = Sight(scene, first);
            string via = passed.Count > 0 ? "途经" + string.Join("、", passed) + "。" : "";
            // One nobody has a name for yet is only a stop on the way: its title is the host's.
            string stop = last ? "" : Revealed.PublicPlace(c, scene.Id) is var place && place == Revealed.Unfamiliar ? "队伍在半路停下。" : "路上要经过" + place + "，队伍先在这里停下。";
            return new("resolved", "travel", via + stop + here, null, changes.ToArray());
        }
        throw new InvalidOperationException("A route always ends.");
    }

    // Marched there by captors. The way is theirs: the party stops nowhere on it and it opens no road.
    public static Resolution Led(Campaign c, string target, int seconds)
    {
        Remains.LeaveBehind(c); StoryStores.LeaveBehind(c);
        bool first = Enter(c, target, seconds);
        ActionUnderstanding.WithdrawPartyProposals(c);
        Face(c);
        return new("resolved", "travel", "被押着走了" + PartyRest.Span(seconds) + "。" + Sight(Adventure.Current(c), first), null, ["scene:" + target]);
    }

    private static bool Enter(Campaign c, string target, int seconds)
    {
        CharacterEngine.Advance(c, seconds);
        bool first = !c.VisitedScenes.Contains(target);
        c.SceneId = target;
        c.Pressure = null; // whoever stood in their way stands there still, but the wait begins anew
        c.HarnessSceneNarration = null;
        // A teammate's share of a hazard not rolled yet stays behind with the place: it could no longer be rolled,
        // and it would keep their seat from acting.
        foreach (var roll in c.PendingRolls.Where(r => r.Status == "pending" && ContextualRolls.Standing(r) && r.SceneCheck is { } check && check.SceneId != c.SceneId))
            roll.Status = "cancelled";
        // Places the party already knew by their titles keep them.
        if (first && c.Harness is not null) c.PlaceNames ??= c.VisitedScenes.Distinct(StringComparer.Ordinal).ToDictionary(id => id, id => Adventure.PlaceName(c, id));
        if (first) c.VisitedScenes.Add(target);
        return first;
    }
    // The arrival text tells what happens the first time; a return finds the place as it is.
    private static string Sight(SceneDefinition scene, bool first) => first && scene.Arrival.Length > 0 ? scene.Arrival : scene.Summary;

    // The party stands before what waits here (or leaves it behind): it knows of it from now on.
    private static void Face(Campaign c)
    {
        if (ContentRuntime.AvailableEncounter(c) is { } waiting && !c.FacedEncounters.Contains(waiting.Id)) c.FacedEncounters.Add(waiting.Id);
    }

    public static int Seconds(ContentExit[] legs) => legs.Sum(l => l.Seconds);
}
