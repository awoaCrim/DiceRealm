using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public sealed record StartOpeningRequest(string RequestId, int ExpectedVersion);
public sealed record OpeningNarrativeArgs(string Public,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Private = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] PrivateMessageRequest[]? PrivateMessages = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PlaceName = null);
// WriteArrival (v58): a later entrant, after the shared opening is saved, may add a short public line of
// their own arrival so the others see them join. Absent on older contracts and on history frames.
public sealed record HarnessOpeningContext(string SceneId, string PublicText, string PrivateText, bool Generating, bool WritePublic, string Instruction,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? WriteArrival = null);

public static class HarnessOpenings
{
    public const string Input = "呈现入场开场；只交代已经成立的现场和本人相关前情，不接受任务或执行任何行动。";
    public const int ArrivalMaximum = 200;
    public static bool Allows(string tool) => tool is "opening_commit" or "context_read" or "skills_list" or "skills_read" or
        "token_spawn" or "token_read";
    // Only for the run that writes it: once delivered it is history, and is told with the history.
    public static HarnessOpeningContext Capture(Campaign c)
    {
        Require(c);
        bool first = c.Opening!.PublicSequence == 0;
        return new(c.SceneId, c.Opening.PublicText, "", true, first, HarnessFrameTexts.Entry, first ? null : true);
    }
    public static void Require(Campaign c)
    {
        if (!AdventureOpenings.Needed(c)) throw HarnessJson.Conflict("opening_completed");
        if (CombatEngine.InCombat(c) || c.Opening!.PublicSequence == 0 && c.SceneId != c.Opening.SceneId)
            throw HarnessJson.Conflict("opening_context_changed");
    }
    public static HarnessExecutionFrame Restrict(HarnessExecutionFrame frame, HarnessOpeningContext opening) => frame with
    {
        Opening = opening,
        WorkingContext = frame.WorkingContext is not { } working ? null : working with
        {
            DmOnly = [], Coverage = working.Coverage with { DmOnly = new(0, 0, 0, 0) },
            Guidance = "入场只采用公开现场与本人已确认前情。当前图没有本人站位时，DM先用token_spawn保存本人初始位置，不让玩家选点或批准。已有位置不重置；无图时保持坐标未知。不授予发现、不执行行动；然后opening_commit保存纯剧情。"
        },
        AvailableTools = frame.AvailableTools.Where(t => Allows(t)).Append("opening_commit").Distinct(StringComparer.Ordinal).ToArray()
    };
}

public sealed partial class GameService
{
    private (HarnessToolOutcome Outcome, Resolution Resolution) CommitOpening(Campaign c, OpeningNarrativeArgs args)
    {
        HarnessOpenings.Require(c);
        if (mapCatalog.CapturePlayerBoard(c.Id, c.SceneId, MapMarkers.Targets(c), SharedBoard.SelectedMapId(c)) is { } board &&
            c.Board?.Entities.Any(e => e.ActorId == c.ActingActorId && SharedBoard.PlacementOn(e, board.Map.Id) is { OnMap: true }) != true)
            throw new GameException("opening_placement_required", "当前地图已有依据；先由DM用token_spawn保存本人初始站位，再提交开场。", 409);
        var opening = c.Opening!;
        string publicText = args.Public is null ? throw new GameException("harness_invalid_payload", "开场需要 public 与 private 字符串。") : WorldMemories.Breaks(args.Public).Trim();
        string privateText = ActionUnderstanding.NormalizePrivate(args.Private, 1024, "harness_invalid_payload");
        var privateMessages = PrivateStories.Plan(c, args.PrivateMessages, privateText);
        if (privateMessages?.Any(m => (publicText.Length > 0 && m.Text.Trim() == publicText) ||
            (opening.PublicText.Length > 0 && m.Text.Trim() == opening.PublicText.Trim())) == true)
            throw new GameException("harness_invalid_payload", "私人消息重复了公共开场；没有独有新增信息时请省略。");
        if (privateMessages?.Any(m => m.DiscoveryIds is { Length: > 0 }) == true)
            throw new GameException("harness_invalid_payload", "入场只交付已经成立的个人前情，不创建或呈现新发现。");
        if (opening.PublicSequence == 0 && publicText.Length > 0) publicText = WorldMemories.Text(publicText, 4096, multiline: true);
        else if (publicText.Length > HarnessOpenings.ArrivalMaximum || publicText.Any(char.IsControl))
            throw new GameException("harness_invalid_payload", "后加入的公开到场只写本人加入的一两句，不超过 200 字。");
        // One narrative-only event, without an invented player intent, action, clock advance,
        // world memory proposal, fact, inventory change or movement.
        Revealed.Name(c, args.PlaceName);
        c.Version++;
        string eventId = Guid.NewGuid().ToString();
        var resolution = new Resolution("resolved", "story.opening", publicText, null, []);
        c.Events.Add(new(eventId, c.Version, "story.opening", resolution.Summary, publicText, "harness",
            DateTimeOffset.UtcNow, resolution, c.ActingActorId, PrivateText: privateText, PrivateMessages: privateMessages));
        if (opening.PublicSequence == 0) { opening.PublicText = publicText; opening.PublicSequence = c.Version; }
        opening.Entries.Add(new(c.ActingActorId, eventId, c.Version, privateText));
        c.HarnessSceneNarration = new(c.SceneId, c.Version);
        var outcome = ToolOutcome(c, new { version = c.Version, opening = OpeningView(c), resolution });
        return (outcome with { Reply = outcome.Reply with { Stop = true }, CompletedNarrative = publicText }, resolution);
    }
}
