namespace DiceRealm.Server.Domain;

// Someone who goes with the party without being of it: a freed captive, a hired guide, a prisoner led along. Id is the
// adventure's person or a person's world memory; Home is where the adventure has them (a rescued dwarf's town), where they stay once
// the party gets there.
public sealed record Companion(string Id, string Home);

public static class Companions
{
    public const int Maximum = 8;

    // Everyone who goes with the party from now on, as the host rules it: ids or names. Whoever is not listed stays behind here.
    // The step's own records count: one written down in it is known, and one nobody wrote down yet (a goblin who gave up and leads
    // the way) gets a record. Returns the records to save with the step.
    public static WorldMemoryEntry[] Set(Campaign c, string[] who, WorldMemoryEntry[]? records = null, int originSequence = 0)
    {
        records ??= [];
        if (who.Length > Maximum) throw Invalid("同行的人太多。");
        var members = PartyEngine.Characters(c).SelectMany(p => new[] { p.Id, p.Character.Id, p.Character.Name }).ToHashSet(StringComparer.Ordinal);
        var next = new List<Companion>();
        foreach (string named in who.Where(w => !string.IsNullOrWhiteSpace(w)).Select(w => w.Trim()).Where(w => !members.Contains(w)))
        {
            string id = named.StartsWith("npc:", StringComparison.Ordinal) ? named[4..] : named.StartsWith("memory:", StringComparison.Ordinal) ? named[7..] : named;
            var companion = Written(c, id) is { } npc ? new Companion(npc.Id, Home(c, npc))
                : new Companion((records.FirstOrDefault(r => r.Kind == "npc" && (r.Id == id || r.Name == id)) ?? Remembered(c, id) ?? Newcomer(id)).Id, "");
            if (next.All(x => x.Id != companion.Id)) next.Add(companion);
        }
        var left = (c.Companions ?? []).Where(x => next.All(n => n.Id != x.Id)).ToArray();
        c.Companions = next.Count > 0 ? next : null;
        // Whoever belongs elsewhere has gone back there, and off this place's map.
        foreach (var x in left.Where(x => x.Home.Length > 0 && x.Home != c.SceneId)) SharedBoard.TakeOff(c, x.Id);
        Follow(c);
        return records.Select(r => r.Kind == "npc" && With(c, r.Id) ? r with { SceneId = c.SceneId } : r).ToArray();

        WorldMemoryEntry Newcomer(string name)
        {
            if (name.All(char.IsAscii) || (c.Adventure?.Npcs ?? []).Any(n => NpcNames.Mentioned(name, n.Name, true)))
                throw Invalid($"「{name}」不是这一路见过的人物；用 workingContext.people 里的 id，或这个人的名字。");
            var entry = WorldMemories.Plan(c, [new("", "npc", name, name + "，跟着队伍同行。", "known", c.SceneId)], new HashSet<string>(), new HashSet<string> { c.SceneId }, originSequence, "harness").Single();
            records = [.. records, entry];
            return entry;
        }
    }

    // The party has come to another place: those with it are here too, and whoever the adventure has at home here has arrived.
    public static void Arrived(Campaign c)
    {
        if (c.Companions is null) return;
        c.Companions.RemoveAll(x => x.Home == c.SceneId);
        if (c.Companions.Count == 0) { c.Companions = null; return; }
        Follow(c);
    }

    // Where a person of the adventure is while they go with the party; null: where the adventure has them. Once the story gives them
    // another place of their own, that one holds.
    public static string? Along(Campaign c, string npcId, string home) =>
        c.Companions?.Any(x => x.Id == npcId && x.Home == home) == true ? c.SceneId : null;

    public static bool With(Campaign c, string id) => c.Companions?.Any(x => x.Id == id) == true;

    private static void Follow(Campaign c)
    {
        foreach (var x in c.Companions ?? [])
            if (WorldMemories.Find(c, x.Id) is { Kind: "npc" } entry && entry.SceneId != c.SceneId)
                WorldMemories.Apply(c, [entry with { SceneId = c.SceneId, Revision = entry.Revision + 1, UpdatedSequence = c.Version + 1 }]);
    }
    private static string Home(Campaign c, ContentNpc npc) => c.Companions?.FirstOrDefault(x => x.Id == npc.Id)?.Home ?? ContentRuntime.WrittenPlace(c, npc);
    // By id or whole name; a part of a name will do when it is one person's. A family shares its surname.
    private static ContentNpc? Written(Campaign c, string named)
    {
        var met = (c.Adventure?.Npcs ?? []).Where(n => ContentRuntime.Matches(c, n.Visible) &&
            n.Locations.Select(l => l.SceneId).Append(n.SceneId).Any(s => c.VisitedScenes.Contains(s))).ToArray();
        if (met.FirstOrDefault(n => n.Id == named || ContentRuntime.PublicName(c, n) == named) is { } exact) return exact;
        var like = met.Where(n => NpcNames.Mentioned(named, ContentRuntime.PublicName(c, n), true)).ToArray();
        return like.Length < 2 ? like.FirstOrDefault() : throw Invalid($"「{named}」可以指" + string.Join("、", like.Select(n => ContentRuntime.PublicName(c, n))) + "；写全名或 id。");
    }
    private static WorldMemoryEntry? Remembered(Campaign c, string named) =>
        WorldMemories.Find(c, named) is { Kind: "npc" } entry && WorldMemories.IsPublic(c, entry) ? entry
            : WorldMemories.Read(c, [named], "npc", limit: 8).Entries.FirstOrDefault(e => e.Name == named);
    private static GameException Invalid(string message) => new("invalid_companions", message);
}
