using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

// Who is called what here, for the host: the foes on the spot under their own names, and names nobody has yet, by manner, for the
// passers-by it brings in.
public sealed record HarnessNames(HarnessNamed[]? Here, Dictionary<string, string[]> Spare)
{
    // The opening is told without the foes, and so is a place where they lie in wait: it cannot let one slip.
    public static HarnessNames Capture(Campaign c, bool opening) =>
        new(opening || ContentRuntime.AvailableEncounter(c) is { } fight && Revealed.Awaited(c, fight) ? null : NpcNames.Foes(c).Select(f => new HarnessNamed(f.Name, f.Kind == f.Name ? null : f.Kind)).ToArray() is { Length: > 0 } here ? here : null, NpcNames.Spare(c));
}
public sealed record HarnessNamed(string Name,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Kind = null);

public sealed partial class GameService
{
    // Whoever speaks does so under the name everybody reads. Somebody new needs one: from the tables, or written down beside the passage
    // as a person with a name. New people who speak are put on record; the entries come back to be saved with the passage.
    private static (string Story, WorldMemoryEntry[] Newcomers) Named(Campaign c, string story, int originSequence, WorldMemoryProposal[]? noted = null)
    {
        foreach (var p in (noted ?? []).Where(p => p is { Kind: "npc", Name: not null } && NpcNames.Called(c, p.Name) is null && !(p.Named && (Kept(c, p) || Proper(c, p.Name.Trim()))))) throw Nameless(c, p.Name);
        var beside = (noted ?? []).Where(p => p is { Kind: "npc", Name: not null }).Select(p => p.Name.Trim()).ToHashSet(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal); var fresh = new List<string>();
        foreach (string speaker in StoryBlocks.Speech(story).Select(s => s.Speaker).Distinct(StringComparer.Ordinal))
        {
            string? name = NpcNames.Called(c, speaker) ?? (beside.Contains(speaker) ? speaker : null);
            if (name is null && NpcNames.FromTables(speaker)) fresh.Add(name = speaker);
            names[speaker] = name ?? throw Nameless(c, speaker);
        }
        var newcomers = WorldMemories.Plan(c, [.. fresh.Take(WorldMemories.MaximumProposals).Select(n => new WorldMemoryProposal("", "npc", n, "在" + Revealed.PublicPlace(c, c.SceneId) + "碰到过。", "known", c.SceneId, Named: true))],
            new HashSet<string>(), new HashSet<string> { c.SceneId }, originSequence, "harness");
        return (StoryBlocks.Renamed(story, s => names[s]), newcomers);
    }
    // A record written again under the name it has; one that may not be written at all is refused as such (WorldMemories.Plan).
    private static bool Kept(Campaign c, WorldMemoryProposal p) => p.Id is { Length: > 0 } &&
        (WorldMemories.Find(c, p.Id) is not { } record || !WorldMemories.IsPublic(c, record) || record.Name == p.Name.Trim());
    // That a name is one is not the model's word alone: it comes from the tables, or the adventure or a player wrote it. What the
    // adventure calls a kind of foe is nobody's name, wherever it stands.
    private static bool Proper(Campaign c, string name) => name.Length > 0 && (NpcNames.FromTables(name) || !NpcNames.IsKind(c, name) && (
        (c.Adventure?.Chapters ?? []).Any(p => p.Text.Contains(name, StringComparison.Ordinal)) ||
        (c.Adventure?.Scenes ?? []).Any(s => s.Summary.Contains(name, StringComparison.Ordinal) || s.Arrival.Contains(name, StringComparison.Ordinal)) ||
        (c.Adventure?.Npcs ?? []).Any(n => n.Summary.Contains(name, StringComparison.Ordinal)) ||
        c.PendingIntents.Any(i => i.Text.Contains(name, StringComparison.Ordinal))));
    private static GameException Nameless(Campaign c, string said) => new("harness_invalid_payload",
        $"「{said}」没有正式名字，什么也没有保存。出场的人都要有名字：在场的有{string.Join("、", NpcNames.Foes(c).Select(f => f.Name + (f.Kind == f.Name ? "" : "（" + f.Kind + "）")).Concat(ContentRuntime.World(c).Npcs.Where(n => n.SceneId == c.SceneId).Select(n => n.PublicName)).DefaultIfEmpty("（没有别人）"))}；" +
        $"新来的人从这里挑：{string.Join("；", NpcNames.Spare(c).Select(s => s.Key + "：" + string.Join("、", s.Value)))}。他是干什么的写进 memory 的 summary（named=true）。");
}
