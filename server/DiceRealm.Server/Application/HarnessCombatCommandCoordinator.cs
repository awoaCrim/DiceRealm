using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

// A turn that has passed, to be told: filed under the last deed it covers, never a player's utterance.
internal sealed record CombatCommandContext(CombatAgentSession Session, string ActorId, string? TimelineId,
    CombatCommandSource Source, string Fingerprint, string Input, Resolution Result, ActionOrigin? Origin);

internal static class HarnessCombatCommands
{
    internal const string Instruction = "这是一个回合过去以后的叙事，不是新的玩家输入；战斗没有停下来等你，玩家可能已经在做下一件事。先看敌人会不会就此停手（combat_truce），有没有谁照剧本就此投降或逃跑（combat_yield），再用一次 world_record 写完 tell.deeds：每一次攻击、伤害、倒下、投降、逃走都按先后写到；deeds 之后发生的事（战场状态和历史里可能已经看得到）由下一段写。骰点、消耗和结果都已保存，不替任何人行动或决定。";

    internal static bool Allows(string tool) => tool is "context_read" or "actions_list" or "checks_result" or "world_record" or
        "narrative_commit" or "combat_truce" or "combat_yield" or "combat_history_read" or "ctx_search" or "ctx_expand" or "story_shared_read" or
        "rules_search" or "rules_read" or HarnessToolShelf.Open or "token_read" or "encounter_read";

    // The calls that carry out what a player said in a fight. The words end with them, unless the host says more of them is left.
    internal static bool CarriesOut(string tool) => tool is "actions_propose" or "combat_yield" or "combat_condition" or "combat_truce";
    internal static (HarnessToolRequest Request, bool More) More(HarnessToolRequest request)
    {
        if (request.Arguments.ValueKind != System.Text.Json.JsonValueKind.Object || !request.Arguments.TryGetProperty("more", out var more)) return (request, false);
        var arguments = System.Text.Json.Nodes.JsonObject.Create(request.Arguments)!; arguments.Remove("more");
        return (request with { Arguments = HarnessJson.Element(arguments) }, more.ValueKind == System.Text.Json.JsonValueKind.True);
    }

    internal static string Id(string purpose, string session, string actor, string request) =>
        new Guid(Convert.FromHexString(JsonFiles.Hash(purpose + ":" + session + ":" + actor + ":" + request))[..16]).ToString();
}

public sealed partial class HarnessRunService
{
    // Caller holds the scheduling gate. The telling of a fight runs beside it: nobody's action waits on it, nor it on theirs.
    // One at a time to a room; what passes while it is written is told together by the next.
    private async Task Tell(string campaign, string token, bool again = false)
    {
        if (stopping || active.Values.Any(a => a.Campaign == campaign && a.Tells)) return;
        var telling = await game.ReadTelling(campaign, token, CancellationToken.None);
        if (telling is null) return;
        // One that failed is not tried over and over: its records go with the next turn's, or it is told when a player next does or says something.
        string Id() => HarnessCombatCommands.Id("combat-command", telling.Session.Id, telling.ActorId, telling.Source.RequestId);
        for (string first = telling.Source.RequestId; runs.Read(campaign, telling.ActorId, Id()) is not null;)
        {
            if (!again) return;
            telling = telling with { Source = telling.Source with { RequestId = HarnessCombatCommands.Id("again", first, telling.ActorId, telling.Source.RequestId) } };
        }
        string id = Id();
        RequireEnabled(await game.AuthorizeHarness(campaign, token, CancellationToken.None));
        if (active.Count >= Capacity) { crowded.Add(campaign); return; }
        var session = await game.AcceptTelling(campaign, token, telling, CancellationToken.None);
        var reference = session.Inputs.Single(i => i.ActorId == telling.ActorId && i.RunId == id);
        var run = CreateCombatRun(campaign, session, reference, timelineId: telling.TimelineId);
        if (run.Status == "running") Schedule(run, token);
    }
}

public sealed partial class GameService
{
    internal Task<CombatCommandContext?> ReadTelling(string id, string token, CancellationToken ct) =>
        store.Access<CombatCommandContext?>(id, token, false, c =>
        {
            CombatCommandContext? none = null;
            if (c.Harness is null || CombatAgentSessions.Current(c) is not { Phase: "active", BattleId: { } battleId } session ||
                c.Combat?.Id != battleId || !session.Members.Contains(c.ActingActorId) || !CombatNarrationDue(c)) return Task.FromResult(none);
            int told = c.StandardCombatFlow!.NarratedThrough!.Value, through = StandardCombatEngine.NarratableThrough(c), began = Began(c);
            // The words the fight began with are still on their way to telling its opening.
            if (session.Inputs.Any(i => i.Command is null && i.AcceptedVersion < began &&
                historyRuns.Read(c.Id, i.ActorId, i.RunId) is { Status: "running" or "waiting", CancelRequested: false })) return Task.FromResult(none);
            var original = c.Events.LastOrDefault(e => e.Resolution?.CombatLog?.Any(l => l.Sequence > told && l.Sequence <= through) == true);
            if (original?.Resolution is not { } result) return Task.FromResult(none);
            var intent = c.PendingIntents.FirstOrDefault(i => i.Id == result.IntentId);
            var source = new CombatCommandSource(original.Id, battleId, original.Sequence, intent is { RootSequence: > 0 } ? Math.Min(intent.RootSequence, original.Sequence) : original.Sequence);
            if (!source.Valid(c.Version)) return Task.FromResult(none);
            string fingerprint = HarnessJson.Fingerprint(HarnessJson.Element(new { source, actor = c.ActingActorId, sessionId = session.Id }));
            // Never import another seat's unpublished natural input into this model's run.
            bool open = intent is null ? original.ActorId == c.ActingActorId : intent.ActorId == c.ActingActorId || intent is { Published: true, PrivateRoot: false };
            var origin = open ? CombatVisibility.ProjectOrigin(c, original.Origin, result, publicOnly: true) : null;
            return Task.FromResult<CombatCommandContext?>(new(session, c.ActingActorId, c.TimelineId, source, fingerprint,
                origin?.Label is { Length: > 0 } label ? label : "这一回合", result, origin));
        }, ct);

    internal Task<CombatAgentSession> AcceptTelling(string id, string token, CombatCommandContext telling, CancellationToken ct) =>
        store.Access(id, token, true, c =>
        {
            CampaignTimeline.Require(c, telling.TimelineId);
            var session = CombatAgentSessions.Require(c, telling.Session.Id);
            if (c.ActingActorId != telling.ActorId || session.BattleId != telling.Source.BattleId || c.Combat?.Id != session.BattleId)
                throw HarnessJson.Conflict("combat_session_changed");
            // Others may have acted since: the telling starts from the present and covers whatever is still untold.
            HarnessContext(c, telling.ActorId, c.Version);
            if (session.Phase != "active" || session.SceneId != c.SceneId || !session.Members.Contains(c.ActingActorId) || !CombatNarrationDue(c))
                throw HarnessJson.Conflict("combat_session_unavailable");
            string run = HarnessCombatCommands.Id("combat-command", session.Id, telling.ActorId, telling.Source.RequestId);
            string intent = HarnessCombatCommands.Id("combat-command-intent", session.Id, telling.ActorId, telling.Source.RequestId);
            // Establish current-intent progress without emitting intent.request or repeating
            // the original player utterance. The immutable source event remains untouched.
            var narrationResult = telling.Result with { IntentId = intent };
            c.PendingIntents.Add(new PendingIntent
            {
                Id = intent, ActorId = telling.ActorId, Text = telling.Input, RootSequence = telling.Source.RootSequence,
                Version = c.Version, Status = "completed", Published = true, Source = "combat_command",
                Result = narrationResult, ResultOrigin = telling.Origin,
                HarnessSteps = [new(telling.Source.Sequence, narrationResult, telling.Origin)]
            });
            session.Inputs.Add(new(telling.ActorId, run, intent, telling.Fingerprint, telling.Input, c.Version,
                HarnessTools.CurrentVersion, telling.Source));
            return Task.FromResult(session);
        }, ct);
}
