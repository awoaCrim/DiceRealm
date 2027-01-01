using System.Text;
using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

// What the adventure's book says about where the party stands, with the ids the engine knows its places, actions and
// progress by: the place itself in full, the ones next to it in a line, the rest by name (adventure_read opens any of them).
// It rides after the rule book in the system prompt: the same for as long as the party stays where it is.
public sealed record HarnessAdventureBook(string ChapterId, string Text, string[] Facts)
{
    private const int Brief = 140;

    // placeOnly: a fight's host needs the ground it stands on, not the ways on from there.
    public static HarnessAdventureBook? Capture(Campaign c, bool placeOnly = false)
    {
        if (c.Adventure?.Chapters is not { Length: > 0 } chapters) return null;
        // At a place found in play, the last written place they came from still holds.
        string? here = c.VisitedScenes.Append(c.SceneId).LastOrDefault(id => chapters.Any(p => p.SceneIds.Contains(id)));
        if (chapters.Any(p => p.SceneIds.Contains(c.SceneId))) here = c.SceneId;
        var chapter = chapters.FirstOrDefault(p => here is not null && p.SceneIds.Contains(here)) ?? chapters[0];
        if (placeOnly)
            return here is not null && Places(chapter).GetValueOrDefault(here) is { Length: > 0 } ground
                ? new(chapter.Id, "# 这一处的剧本正文（只有你能看到）\n\n" + ground, []) : null;
        return new(chapter.Id, Page(c.Adventure, chapter, here), StoryAdvance.Facts(c).Where(c.Facts.Contains).ToArray());
    }

    // What adventure_read answers: only what the system prompt does not already hold. The place the party is in is all there;
    // another place of the same chapter comes without the chapter around it.
    public static string Read(Campaign c, string id)
    {
        if (id == c.SceneId && c.Adventure!.Chapters?.Any(p => p.SceneIds.Contains(id)) == true) return Known;
        return c.Adventure!.Chapters?.FirstOrDefault(p => p.SceneIds.Contains(c.SceneId)) is { } chapter && chapter.SceneIds.Contains(id)
            ? Page(c.Adventure, chapter, id, placeOnly: true) : Page(c.Adventure, id);
    }
    public const string Known = "队伍就在这里：这一处的正文、出口和进展 id 都在系统提示的剧本正文里，照那里写。";
    // A page read before the party came to the place it is about.
    public static bool About(string page, string sceneId) => page.Contains("\n## ", StringComparison.Ordinal) && page.Contains("（sourceId=" + sceneId + "）\n", StringComparison.Ordinal);

    // One place in full, or a chapter as its overview and the list of its places.
    public static string Page(AdventureDocument document, string id) =>
        document.Chapters?.FirstOrDefault(p => p.Id == id) is { } chapter ? Page(document, chapter, null)
        : document.Chapters?.FirstOrDefault(p => p.SceneIds.Contains(id)) is { } home ? Page(document, home, id)
        : throw new GameException("invalid_chapter", "没有这个地点或章节，用剧本正文里列出的 id。", 409);

    // A passage the host quotes from the book, by the chapter's id or by the place's.
    public static bool Says(AdventureDocument? document, string id, string quote) => document?.Chapters?.Any(p =>
        p.Id == id && Quotations.Said(p.Text, quote) ||
        p.SceneIds.Contains(id) && Places(p).TryGetValue(id, out var place) && Quotations.Said(place, quote)) == true;

    // A chapter's text is its overview, then one "### name（scene id）" passage per place. "" is the overview.
    private static Dictionary<string, string> Places(ContentChapter chapter)
    {
        var places = new Dictionary<string, StringBuilder>(StringComparer.Ordinal) { [""] = new() };
        string at = "";
        foreach (string line in chapter.Text.Split('\n'))
        {
            string head = line.TrimEnd();
            if (head.StartsWith("### ", StringComparison.Ordinal) && chapter.SceneIds.FirstOrDefault(id => head.EndsWith("（" + id + "）", StringComparison.Ordinal)) is { } id)
            { at = id; places.TryAdd(at, new()); }
            else places[at].Append(line).Append('\n');
        }
        return places.ToDictionary(p => p.Key, p => p.Value.ToString().Trim(), StringComparer.Ordinal);
    }

    private static string Page(AdventureDocument document, ContentChapter chapter, string? here, bool placeOnly = false)
    {
        static string When(ContentCondition w) => string.Join("，", new[] { w.All.Length > 0 ? "要 " + string.Join("、", w.All) : "",
            w.Any.Length > 0 ? "要其一 " + string.Join("、", w.Any) : "", w.None.Length > 0 ? "没有 " + string.Join("、", w.None) : "" }.Where(x => x.Length > 0));
        static string Note(string when) => when.Length > 0 ? "（" + when + "）" : "";
        static string Sets(IEnumerable<ContentEffect> effects) => string.Join("、", effects.Where(e => e.Op is "fact" or "removeFact").Select(e => (e.Op == "fact" ? "" : "取消 ") + e.Key).Distinct());
        // Where no exit in the whole script leads: the data lost the way, the text and the lie of the land still have it.
        var reached = new HashSet<string>(StringComparer.Ordinal) { document.StartSceneId }; var ahead = new Queue<string>(reached);
        while (ahead.TryDequeue(out string? at))
            foreach (var exit in document.Scenes.FirstOrDefault(s => s.Id == at)?.Exits ?? [])
                if (reached.Add(exit.Target)) ahead.Enqueue(exit.Target);
        // Who waits there and what a creeping party has to beat: a host that looks in early should not make them up.
        // What they fight with is written out: somebody elsewhere who speaks of them has it right.
        static string Arms(ContentEnemy x) => x.Stats?.Attacks is { Length: > 0 } attacks ? "，用" + string.Join("/", attacks.Select(a => a.Label).Distinct(StringComparer.Ordinal)) : "";
        static string Foes(ContentEncounter e, bool notices = true) => string.Join("、", e.Enemies.GroupBy(x => (x.Name, Arms: Arms(x), Notices: HarnessFoe.Notices(x)))
            .Select(g => g.Key.Name + (g.Count() > 1 ? "×" + g.Count() : "") + g.Key.Arms + (notices ? "，被动察觉 " + g.Key.Notices : "")));
        // Who runs by the server's own reckoning: the host need not judge it, and must not write otherwise.
        static string Runs(ContentEncounter e) => string.Concat(e.Enemies.Where(x => x.Flee is { } f && (f.Fallen is { Length: > 0 } || f.Left > 0 || f.Bloodied) || x.Tactic == "withdraw").GroupBy(x =>
        {
            var f = x.Flee; string[] when = x.Tactic == "withdraw" ? ["一开打"] : [.. f!.Fallen is { Length: > 0 } fallen ? new[] { string.Join("、", e.Enemies.Where(y => fallen.Contains(y.Id)).Select(y => y.Name).Distinct()) + "倒下后" } : [],
                .. f.Left > 0 ? new[] { "他们只剩 " + f.Left + " 个时" } : [], .. f.Bloodied ? new[] { "生命只剩一半时" } : []];
            return string.Join("或", when) + "就逃" + (f?.To is { } to ? "往 " + to : "走") + (Sets(f?.Effects ?? []) is { Length: > 0 } sets ? " → " + sets : "");
        }).Select(g => "；" + string.Join("、", g.Select(x => x.Name).Distinct()) + g.Key + "（系统在他的回合自己判定）"));
        static string Harms(ContentScene s) => string.Concat((s.Hazards ?? []).Select(h => "\n- 地形（系统自己结算）：" + StandardCombatEngine.Told(h)));
        string Name(ContentScene s) => s.Id + "「" + s.Title + "」" + (reached.Contains(s.Id) ? "" : "（现有出口都到不了这里，由你接通）");

        var texts = document.Chapters!.Select(Places).SelectMany(p => p).Where(p => p.Key.Length > 0).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        string overview = Places(chapter)[""];
        // What a place is about, without the words that greet the players there.
        string Gist(string id) => texts.GetValueOrDefault(id, "").Split('\n').Where(l => l.Length > 0).OrderBy(l => document.Scenes.FirstOrDefault(s => s.Id == id)?.Arrival is { Length: > 0 } arrival && l.EndsWith(arrival.Split('\n')[0], StringComparison.Ordinal)).FirstOrDefault() is { } line
            ? "：" + (line.Length <= Brief ? line : line[..Brief] + "…") : "";

        var text = new StringBuilder("# 剧本正文：" + chapter.Title + "（sourceId=" + chapter.Id + "，只有你能看到）\n");
        if (overview.Length > 0 && !placeOnly) text.Append('\n').Append(overview).Append('\n');
        var scene = document.Scenes.FirstOrDefault(s => s.Id == here);
        if (scene is not null)
        {
            text.Append("\n## ").Append(scene.Title).Append("（sourceId=").Append(scene.Id).Append("）\n");
            // A place that repeats its chapter's overview says it once.
            foreach (string line in texts.GetValueOrDefault(scene.Id, "").Split('\n').Where(l => l.Length > 0 && !overview.Contains(l, StringComparison.Ordinal))) text.Append(line).Append('\n');
            text.Append("\n系统认得的出口、行动和进展：\n- 出口：").AppendJoin("、", scene.Exits.Select(e => e.Target + (e.Side is { } side ? "在" + MapExits.Sides[side].Words + "边" : "") + Note(When(e.When)))).Append('\n');
            foreach (var a in scene.Actions)
                text.Append("- 行动 ").Append(a.Id).Append("「").Append(a.Label).Append('」').Append(a.Check is { } check ? "DC " + check.Dc : "").Append(Note(When(a.When)))
                    .Append(Sets([.. a.Always, .. a.Success.Effects]) is { Length: > 0 } sets ? " → " + sets : "").Append('\n');
            if (Harms(scene) is { Length: > 0 } ground) text.Append(ground.TrimStart('\n')).Append('\n');
            if (scene.Encounter is { } fight)
                text.Append("- 遭遇 ").Append(fight.Id).Append("「").Append(fight.Title.Length > 0 ? fight.Title : fight.StartLabel).Append("」：").Append(Foes(fight)).Append(Runs(fight)).Append(Note(When(fight.When)))
                    .Append(Sets(fight.Victory.Effects) is { Length: > 0 } sets ? " 解决后 → " + sets : "").Append('\n');
        }
        if (placeOnly) return text.ToString();
        bool Near(ContentScene s) => scene is null ? chapter.SceneIds.Contains(s.Id)
            : scene.Exits.Any(e => e.Target == s.Id) || chapter.SceneIds.Contains(s.Id) && s.Exits.Any(e => e.Target == scene.Id);
        var near = document.Scenes.Where(s => s != scene && Near(s)).ToArray();
        if (near.Length > 0)
        {
            text.Append(scene is null ? "\n## 各处梗概\n" : "\n## 相邻地点的梗概\n");
            foreach (var s in near)
            {
                text.Append("- ").Append(Name(s)).Append(Gist(s.Id));
                if (s.Encounter is { } waiting)
                    text.Append("【遭遇 ").Append(waiting.Id).Append("：").Append(Foes(waiting)).Append(Note(When(waiting.When)))
                        .Append(Sets(waiting.Victory.Effects) is { Length: > 0 } sets ? "，解决后 → " + sets : "").Append('】');
                text.Append('\n');
            }
        }
        if (document.Scenes.Where(s => s != scene && !near.Contains(s) && chapter.SceneIds.Contains(s.Id)).ToArray() is { Length: > 0 } rest)
            text.Append("\n本章其他地点（括号里是那里的敌人，有人说起他们就照这个说）：").AppendJoin("、", rest.Select(s => Name(s) + (s.Encounter is { } there ? "（" + Foes(there, notices: false) + "）" : ""))).Append('\n');
        if (document.Chapters!.Where(p => p != chapter).ToArray() is { Length: > 0 } others)
            text.Append("\n其他章节：").AppendJoin("、", others.Select(p => p.Id + "「" + p.Title + "」")).Append('\n');
        return text.ToString();
    }
}
