using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public sealed record StartOpeningRequest(string RequestId, int ExpectedVersion);
public sealed record OpeningReadyRequest(bool Ready);
public sealed record OpeningNarrativeArgs([property: System.Text.Json.Serialization.JsonConverter(typeof(StoryTextConverter))] string Public,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? PlaceName = null,
    // Whom the opening shows and what it tells of by name (NarrativeHarnessArgs).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Seen = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Heard = null);
// All the writer of the opening is given. It is made of what the players may read themselves: the script's hidden foes, its own
// name for the place and the chapter's text are not in it, so there is nothing to let slip.
public sealed record HarnessOpeningTask(string Adventure, string Place, string? Clock, string? Weather, string Scene, ContentBrief[] Brief,
    HarnessOpeningMember[] Party, HarnessOpeningPerson[] People);
public sealed record HarnessOpeningMember(string Name, string Kind, string? Pronouns);
public sealed record HarnessOpeningPerson(string Id, string Name, string? Introduction);
// Journals of openings written before contract 82 hold more than this; what is no longer read is passed over.
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip)]
public sealed record HarnessOpeningContext(string SceneId, bool Generating,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessOpeningTask? Task = null);

public static class HarnessOpenings
{
    public const string Input = "呈现入场开场；只交代已经成立的现场和本人相关前情，不接受任务或执行任何行动。";
    public static bool Allows(string tool) => tool == "opening_commit";
    public static HarnessOpeningContext Capture(Campaign c)
    {
        Require(c);
        var scene = Adventure.Current(c);
        return new(c.SceneId, true, new(c.Adventure!.Name, Revealed.PublicPlace(c, c.SceneId), WorldClock.Text(c),
            WorldClock.Weather(c) is { } weather ? WorldClock.Weathers[weather] : null, scene.Arrival.Length > 0 ? scene.Arrival : scene.Summary, AdventureOpenings.Brief(c),
            PartyEngine.Characters(c).Select(p => HarnessPartyMember.Introduce(p.Character)).ToArray(),
            Revealed.People(c, ContentRuntime.World(c).Npcs).Where(n => n.SceneId == c.SceneId).Select(n => new HarnessOpeningPerson(n.Id, n.PublicName, n.Introduction)).ToArray()));
    }
    public static void Require(Campaign c)
    {
        if (!AdventureOpenings.Needed(c)) throw HarnessJson.Conflict("opening_completed");
        if (CombatEngine.InCombat(c) || c.SceneId != c.Opening!.SceneId) throw HarnessJson.Conflict("opening_context_changed");
    }
    public static void RequireCaptain(Campaign c)
    {
        Require(c);
        if (AdventureOpenings.Captain(c) is { } captain && captain != c.ActingActorId)
            throw new GameException("opening_captain", "由" + PartyEngine.CharacterFor(c, captain).Name + "开始。", 409);
    }
}

public sealed partial class GameService
{
    // Said or taken back before play begins; the same word twice changes nothing.
    public Task<AdventureOpeningView> ReadyForOpening(string id, string token, bool ready, CancellationToken ct) => store.Access(id, token, true, c =>
    {
        RequireActive(c); CharacterReviews.RequireApproved(c); PartyEngine.RequireCharacter(c);
        HarnessOpenings.Require(c);
        var seats = c.Opening!.Ready ??= [];
        if (ready == seats.Contains(c.ActingActorId)) return Task.FromResult(OpeningView(c)!);
        if (ready) seats.Add(c.ActingActorId); else seats.Remove(c.ActingActorId);
        c.Version++; c.StateOnlyVersions.Add(c.Version);
        return Task.FromResult(OpeningView(c)!);
    }, ct);
    private (HarnessToolOutcome Outcome, Resolution Resolution) CommitOpening(Campaign c, OpeningNarrativeArgs args)
    {
        HarnessOpenings.Require(c);
        var opening = c.Opening!;
        string publicText = args.Public is null ? "" : WorldMemories.Breaks(args.Public).Trim();
        if (publicText.Length == 0) throw new GameException("harness_invalid_payload", "开场的 public 要有正文。");
        publicText = WorldMemories.Text(publicText, 4096, multiline: true);
        // One narrative-only event, without an invented player intent, action, clock advance,
        // world memory proposal, fact, inventory change or movement.
        (publicText, var newcomers) = Named(c, publicText, c.Version + 1);
        Revealed.Name(c, args.PlaceName);
        c.Version++;
        WorldMemories.Apply(c, newcomers);
        string eventId = Guid.NewGuid().ToString();
        var resolution = new Resolution("resolved", "story.opening", publicText, null, []);
        c.Events.Add(new(eventId, c.Version, "story.opening", resolution.Summary, publicText, "harness",
            DateTimeOffset.UtcNow, resolution, c.ActingActorId));
        opening.PublicText = publicText; opening.PublicSequence = c.Version; opening.Ready = null;
        opening.Entries.AddRange(PartyEngine.Characters(c).Select(p => new AdventureOpeningEntry(p.Id, eventId, c.Version, "")));
        c.HarnessSceneNarration = new(c.SceneId, c.Version);
        Show(c, publicText, args.Seen, args.Heard, null);
        var outcome = ToolOutcome(c, new { version = c.Version, opening = OpeningView(c), resolution });
        return (outcome with { Reply = outcome.Reply with { Stop = true }, CompletedNarrative = publicText }, resolution);
    }
}
