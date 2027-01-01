namespace DiceRealm.Server.Domain;

public sealed record StoryAdvanceRequest(string Reason, StoryFact[] Facts, string[] Retry);

// The AI host's ruling on how far the story has come. The authored actions are the ways the script foresaw; when the party
// gets there by another, or the text says a thing holds, the host settles the same facts here and the engine does the rest:
// quests, ways and experience follow from them. A lost one-time check can be opened again when something has changed.
public static class StoryAdvance
{
    // A step the party cannot be told by name.
    public const string Unnamed = "剧情有了进展。";
    // Facts the adventure gives a meaning to. What is owed to the shrine is money, settled where money is.
    public static string[] Facts(Campaign c) => StoryConsequences.KnownFacts(c).Where(f => f != Revivals.Owed).ToArray();

    public static Resolution Apply(Campaign c, StoryAdvanceRequest request)
    {
        if (CombatEngine.InCombat(c)) throw Invalid("战斗中不能改剧情进展，先打完或让敌人投降。");
        string reason = request.Reason?.Trim() ?? "";
        if (reason.Length is < 1 or > 500) throw Invalid("写明依据（500 字内）。");
        var facts = request.Facts ?? []; var retry = request.Retry ?? [];
        var known = Facts(c).ToHashSet(StringComparer.Ordinal);
        if (facts.FirstOrDefault(f => f?.Key is null || !known.Contains(f.Key)) is { } unknown) throw Invalid($"剧本里没有「{unknown?.Key}」这个进展，用剧本正文后面列出的 id。");
        if (facts.Select(f => f.Key).Distinct(StringComparer.Ordinal).Count() != facts.Length) throw Invalid("同一个进展只写一次。");
        var foes = ContentRuntime.WrittenHere(c).Where(e => retry.Contains(e.Id) && !ContentRuntime.Open(c, e)).ToArray();
        var again = retry.Except(foes.Select(e => e.Id)).Distinct(StringComparer.Ordinal).Select(id => ContentRuntime.Scene(c)?.Actions.FirstOrDefault(a => a.Id == id && c.CompletedContentActions.Contains(id))
            ?? throw Invalid($"「{id}」不是这里已经用掉的行动，也不是已经了结的遭遇。")).ToArray();
        var changed = facts.Where(f => c.Facts.Contains(f.Key) != f.Present).ToArray();
        if (changed.Length == 0 && again.Length == 0 && foes.Length == 0) throw Invalid("这些进展已经是这样了，没有变化。");

        var finished = Finished(c);
        ContentRuntime.Apply(c, changed.Select(f => new ContentEffect(f.Present ? "fact" : "removeFact", f.Key)).ToArray());
        foreach (var action in again) c.CompletedContentActions.Remove(action.Id);
        if (foes.Length > 0)
        {
            c.ReopenedEncounters = [.. (c.ReopenedEncounters ?? []).Union(foes.Select(e => e.Id))];
            EscapedFoes.Return(c, foes.Select(e => e.Id));
        }
        // The party reads this line; what was settled may still be a secret, so it names only what they see change.
        var lines = Finished(c).Except(finished).Select(title => "任务完成：" + title + "。")
            .Concat(again.Select(a => "可以再试一次：" + a.Label + "。")).ToArray();
        return ExperienceAwards.Settle(c, new("resolved", "story.advance", lines.Length > 0 ? string.Concat(lines) : Unnamed, null,
            [.. changed.Select(f => (f.Present ? "" : "fact:removed:") + f.Key)]));
    }
    private static string[] Finished(Campaign c) => ContentRuntime.World(c).Quests.Where(q => q.Status == "completed").Select(q => q.Title).ToArray();
    private static GameException Invalid(string message) => new("invalid_story_advance", message + "没有改动任何进展。", 409);
}
