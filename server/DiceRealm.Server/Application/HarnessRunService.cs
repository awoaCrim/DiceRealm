using System.Diagnostics;
using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class HarnessRunService(GameService game, HarnessRunStore runs, IHarnessRuntime runtime,
    IHarnessModel model, IConfiguration configuration, ILogger<HarnessRunService> logger, HarnessHistoryManager historyManager, ToldPassages told, TableWords kept) : IHostedService, IDisposable
{
    private readonly SemaphoreSlim scheduling = new(1, 1);
    private readonly Dictionary<string, ActiveRun> active = [];
    private bool stopping;
    private sealed class ActiveRun(string campaign, bool command, bool aside, CancellationTokenSource cancellation)
    {
        public string Campaign { get; } = campaign;
        // The telling of a fight's turn, or an answer to what was said out of turn: it decides nothing and stands in nobody's way.
        public bool Tells { get; } = command || aside;
        public bool Command { get; } = command;
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public Task Task { get; set; } = Task.CompletedTask;
    }
    // Associate trusted adapter evidence with exactly the callback it rejected. A wire error
    // or another unfinished model slot cannot acquire this evidence by matching an error code.
    private sealed class RejectedModelStep(string id, HarnessModelNotSentException rejection) : Exception
    {
        public string Id { get; } = id;
        public string Code { get; } = rejection.Code;
    }
    private static string Key(string campaign, string actor, string id) => campaign + ":" + actor + ":" + id;
    private static void ValidateId(string id)
    {
        if (!Guid.TryParseExact(id, "D", out _)) throw new GameException("invalid_input", "需要合法的 requestId。");
    }
    private void RequireEnabled(HarnessAuthorization auth)
    {
        if (!configuration.GetValue("Harness:Enabled", false) || auth.OfflineTrial || stopping)
            throw HarnessJson.Conflict("harness_disabled");
        if (!model.Enabled) throw new GameException("ai_not_configured", "主持还没有配置 AI 模型，暂时无法推进剧情。", 409);
    }
    private static HarnessRun RequireRun(HarnessRun? run) => run ?? throw new GameException("harness_not_found", "没有当前席位的此运行。", 404);
    private HarnessRunView View(HarnessRun run, bool replayed = false)
    {
        string status = run.Status;
        if (status == "running" && !active.ContainsKey(Key(run.CampaignId, run.ActorId, run.Id))) status = "interrupted";
        if (run.CancelRequested && status is "running" or "waiting") status = "cancelling";
        // Nobody stopped an action whose roll was given up or is off: there is nothing to say about it.
        string notice = run.CancelRequested || status == "cancelled" && run.Error != "harness_consent_cancelled"
            ? run.Wait?.Kind switch
            {
                "roll" => "已停止此运行的后续生成，但没有撤销关联投掷。请读取当前快照，用 rolls/respond、原 rollId 和 decision=cancel 明确放弃；原本人确认仍然有效。",
                "intent" => "已停止此运行的后续生成，但没有撤销关联候选。请读取当前快照，用 intents/respond、原 intentId 和 decision=cancel 明确放弃；原本人确认仍然有效。",
                "ruling" => "已停止此运行的后续生成。已提交的主持裁定请求保留，请在原裁定入口处理。",
                _ => "已停止后续生成；已经提交的游戏效果和可能发生的供应商调用不会撤回。"
            } : status == "delegated" ? "战斗子会话正在主持；请继续使用原行动输入框，探索将在战斗结束后接回结果。" : "";
        if (status == "failed") notice = AdventureSessions.ContextFailureNotice(run.Error);
        if (status == "unknown" && run.CombatReturnId is not null)
            notice = "已保存战斗回传记录；原行动的模型结果仍未知，不会恢复生成。交接完成后可用新的输入继续探索。";
        // Explicit metadata projection only: never serialize Result/Reply, model messages,
        // tool arguments or preset/Skill bodies as "progress". Old steps have no tool label.
        var progress = run.Steps.Select((step, index) => new HarnessProgressStep(index + 1,
            step.Kind, step.Status, step.ToolName ?? "", step.Outcome?.Version, step.Outcome?.Wait?.Kind ?? "")).ToArray();
        var binding = new HarnessRunBinding(run.Profile.Preset.Id, run.Profile.Preset.Version,
            run.Profile.Hash, run.Profile.Skills.Select(skill => skill.Id).ToArray());
        return new(run.Id, status, run.Version, run.Wait, run.Text, run.Error, run.ModelAttempts,
            run.Steps.Count(s => s.Kind == "tool"), replayed, notice, run.Opening || run.CombatCommand is not null ? "" : run.Input, run.Opening ? "" : run.IntentId, binding, progress, run.CombatSessionId ?? run.DelegatedSessionId,
            run.CombatSessionId is null ? "exploration" : "combat", run.CombatParentRunId, Opening: run.Opening, FirstCombatInput: run.CombatFirstInput, Telling: status == "running" && (run.CombatCommand is not null || Settled(run)));
    }
    public async Task<HarnessActiveRuns> ListActive(string campaign, string token, CancellationToken ct)
    {
        campaign = JsonFiles.CampaignId(campaign);
        var auth = await game.AuthorizeHarness(campaign, token, ct);
        await scheduling.WaitAsync(ct);
        try
        {
            await Welcome(campaign, auth.ActorId, token);
            // Discovery is read-only beyond that, including when execution is disabled.
            // Legacy terminal records can remain in the hot directory; do not migrate on GET.
            var unfinished = runs.ListActive(campaign, auth.ActorId)
                .Where(run => (run.Status is "running" or "waiting" or "delegated") && run.CombatCommand is null).ToList();
            // A stopped parent can still own a pending battle return. Include its exact
            // durable reference even when its journal has moved to closed storage.
            var battle = await game.ReadCombatSession(campaign, token, ct);
            if (battle?.ParentActorId == auth.ActorId && unfinished.All(r => r.Id != battle.ParentRunId))
                unfinished.Add(RequireRun(runs.Read(campaign, auth.ActorId, battle.ParentRunId)));
            if (auth.OpeningNeeded)
                foreach (var entry in runs.ListRecent(campaign, auth.ActorId).Where(r => r.Opening))
                    if (unfinished.All(r => r.Id != entry.Id)) unfinished.Add(entry);
            var views = new List<HarnessRunView>();
            foreach (var run in unfinished.OrderBy(r => r.Id, StringComparer.Ordinal)) views.Add(await ObservedView(run, token, ct));
            var others = active.Where(a => a.Value.Campaign == campaign && !a.Value.Command).Select(a => a.Key.Split(':')[1])
                .Where(actor => actor != auth.ActorId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var asked = (auth.Party ?? []).Where(actor => actor != auth.ActorId).SelectMany(actor => runs.ListActive(campaign, actor)
                .Where(Asks).Select(r => new AdventureQuestion(actor, r.Wait!.Question, r.Wait.Table))).ToArray();
            // What the host has in hand comes first; else what the seat itself is waited on for.
            var heard = active.Where(a => a.Value.Campaign == campaign && !a.Value.Command).Select(a => a.Key.Split(':')[1]).ToHashSet(StringComparer.Ordinal);
            if (table.TryGetValue(campaign, out var spoken)) heard.UnionWith(spoken.Where(l => l.RunId is not null && l.Token.Length > 0).Select(l => l.ActorId) // after a restart nothing of theirs goes on until they are back
                .Where(actor => !runs.ListActive(campaign, actor).Any(Asks))); // the host has asked them back: it is their word that is waited for
            var (waits, proposal, voices) = await game.SeatWaits(campaign, token, ct);
            var seats = (auth.Party ?? []).Select(actor => waits.FirstOrDefault(w => w.ActorId == actor && w is not ({ State: "turn" } or { State: "roll", Done: true })) ??
                (heard.Contains(actor) ? new AdventureSeat(actor, "host") : runs.ListActive(campaign, actor).Any(Asks) ? new AdventureSeat(actor, "asked") : waits.FirstOrDefault(w => w.ActorId == actor)))
                .OfType<AdventureSeat>().Select(s => Skippable(campaign, s, auth.Party ?? [])).ToArray();
            var words = table.TryGetValue(campaign, out var lines) ? lines.Select(l => new AdventureWord(l.Id, l.ActorId, l.ActionId, l.Text,
                l.RunId is not null ? "heard" : l.OwnTurn ? "turn" : "waiting", l.Answers is not null)).ToList() : [];
            // What was said to a proposal follows it.
            words.InsertRange(words.FindIndex(w => w.ActionId == proposal) + 1, voices.Where(v => words.All(w => w.Id != v.Id && w.ActionId != v.Id)).Select(v => new AdventureWord(v.Id, v.ActorId, v.Id, v.Text, "heard")));
            string? latest = runs.ListRecent(campaign, auth.ActorId).Where(r => r.CombatCommand is null).OrderByDescending(r => r.Version).ThenByDescending(r => r.Id, StringComparer.Ordinal).FirstOrDefault()?.Id;
            return new(views.ToArray()) { OthersActing = others, OthersAsked = asked, Latest = latest, Words = [.. words], Seats = seats, Telling = active.Values.Any(a => a.Campaign == campaign && a.Command), Writing = Writing(campaign).Where(actor => actor != auth.ActorId).ToArray() };
        }
        finally { scheduling.Release(); }
    }
    public async Task<AdventureProgress> HostProgress(string campaign, string token, CancellationToken ct, string? actorId = null, string? actionId = null)
    {
        campaign = JsonFiles.CampaignId(campaign);
        var actors = await game.AuthorizeHarnessProgress(campaign, token, ct, includeRevoked: actionId is not null);
        if ((actorId is null) != (actionId is null)) throw new GameException("invalid_input", "需要同时提供行动与席位标识。");
        if (actionId is not null) { ValidateId(actionId); actionId = JsonFiles.CampaignId(actionId); }
        await scheduling.WaitAsync(ct);
        try
        {
            if (actionId is not null)
            {
                var actor = actors.FirstOrDefault(a => a.Id == actorId);
                if (actor is null) throw new GameException("harness_not_found", "没有本战役的此行动记录。", 404);
                var saved = runs.ReadAction(campaign, actor.Id, actionId);
                return new(saved is null ? [] : [await Progress(saved, actor)]);
            }
            var progress = new List<AdventureRunProgress>();
            foreach (var actor in actors)
                foreach (var saved in runs.ListRecent(campaign, actor.Id)) progress.Add(await Progress(saved, actor));
            return new(progress.ToArray());
            async Task<AdventureRunProgress> Progress(HarnessRun saved, AdventureProgressActor actor)
            {
                var run = await ObservedView(saved, token, ct);
                return new AdventureRunProgress(run.Id, actor.Id, actor.Name, run.Status,
                    run.Status == "completed" && (saved.Opening || saved.Steps.LastOrDefault()?.Outcome?.CompletedNarrative is not null || !string.IsNullOrWhiteSpace(run.Text)), run.Progress ?? [], saved.Opening ? "" : saved.IntentId, saved.Version, saved.Opening || saved.CombatFirstInput || saved.CombatCommand is not null ? "" : saved.Input, run.Recovery, run.Recovery is not null ? run.Notice : run.Status == "failed" ? AdventureSessions.Notice(run) : null,
                    // Errors stay private; only a run ended by death or the end of the game says so.
                    run.Status == "failed" && run.Error is "game_over" or "character_dead" ? run.Error : null);
            }
        }
        finally { scheduling.Release(); }
    }
    public async Task<AdventureStepDetail> HostStep(string campaign, string token, string actorId, string actionId, int number, CancellationToken ct)
    {
        campaign = JsonFiles.CampaignId(campaign);
        var actors = await game.AuthorizeHarnessProgress(campaign, token, ct, includeRevoked: true);
        ValidateId(actionId); actionId = JsonFiles.CampaignId(actionId);
        if (number < 1) throw new GameException("invalid_input", "执行步骤编号无效。");
        if (!actors.Any(actor => actor.Id == actorId)) throw new GameException("harness_not_found", "没有本战役的此行动记录。", 404);
        await scheduling.WaitAsync(ct);
        try
        {
            var run = RequireRun(runs.ReadAction(campaign, actorId, actionId));
            if (number > run.Steps.Count) throw new GameException("harness_not_found", "没有此执行步骤。", 404);
            var step = run.Steps[number - 1];
            var request = step.ToolRequest;
            // Older journals kept arguments only in the preceding model reply. Match the
            // complete saved callback fingerprint, never tool names or nearest timestamps.
            if (request is null && step.Kind == "tool")
                foreach (var modelStep in run.Steps.Take(number - 1).Where(s => s.Kind == "model" && s.Status == "done"))
                    foreach (var call in HarnessJson.Read<HarnessModelReply>(modelStep.Result!.Value).ToolCalls)
                    {
                        var candidate = new HarnessToolRequest(call.Name, call.Arguments, call.Id);
                        if (step.Fingerprint == HarnessJson.Fingerprint(HarnessJson.Element(new { runId = run.Id, stepId = step.Id, step.Kind, Payload = candidate })))
                            request = candidate;
                    }
            JsonElement? response = step.Status != "done" ? null : step.Kind == "model"
                ? HarnessJson.Element(HarnessJson.Read<HarnessModelReply>(step.Result!.Value))
                : HarnessJson.Element(HarnessJson.Read<HarnessToolReply>(step.Result!.Value));
            return new(run.Id, run.IntentId, run.ActorId, number, step.Kind, step.Status,
                request?.Name ?? step.ToolName ?? "", request?.Arguments, response);
        }
        finally { scheduling.Release(); }
    }
    public async Task<HarnessRunView> Get(string campaign, string token, string id, CancellationToken ct)
    {
        ValidateId(id); id = JsonFiles.CampaignId(id); campaign = JsonFiles.CampaignId(campaign);
        var auth = await game.AuthorizeHarness(campaign, token, ct);
        await scheduling.WaitAsync(ct);
        try { return await ObservedView(RequireRun(runs.Read(campaign, auth.ActorId, id)), token, ct); }
        finally { scheduling.Release(); }
    }
    // The player's answers to this run's DM questions, in order (HarnessGameService.HarnessContinue).
    private static string[] PlayerAnswers(HarnessRun run) => run.Turns.Skip(1).Select(turn =>
    {
        using var json = System.Text.Json.JsonDocument.Parse(turn);
        return json.RootElement.TryGetProperty("playerAnswer", out var answer) ? answer.GetString() : null;
    }).OfType<string>().ToArray();
    public async Task<HarnessRunView> Start(string campaign, string token, HarnessInputRequest request, CancellationToken ct, bool opening = false)
    {
        ValidateId(request.RequestId); GameService.Text(request.Text, 1000, "text");
        request = request with { RequestId = JsonFiles.CampaignId(request.RequestId) }; campaign = JsonFiles.CampaignId(campaign);
        if (request.ExpectedVersion < 1) throw new GameException("invalid_input", "需要 expectedVersion。");
        string fingerprint = opening ? HarnessJson.Fingerprint(HarnessJson.Element(new { purpose = "opening", request }))
            : HarnessJson.Fingerprint(HarnessJson.Element(request));
        await scheduling.WaitAsync(ct);
        try
        {
            // Restore uses this same scheduling gate. Authorize only after acquiring it,
            // so a request queued on the previous timeline cannot touch restored journals.
            var auth = await game.AuthorizeHarness(campaign, token, ct);
            if (runs.Read(campaign, auth.ActorId, request.RequestId) is { } saved)
            {
                if (saved.Fingerprint != fingerprint) throw HarnessJson.Conflict("harness_run_conflict");
                return View(saved, true); // never schedules another execution on request replay
            }
            if (Spoken(campaign, auth.ActorId, request.RequestId) is { } spoken)
            {
                if (spoken.Fingerprint != fingerprint) throw HarnessJson.Conflict("harness_run_conflict");
                return View(spoken, auth.Version, true);
            }
            RequireEnabled(auth);
            // Work of this seat's own that broke off is taken up first. One that broke off while the model was answering (the server went
            // down under it) cannot be: it ends here as any lost answer does, and the new words go on from what had been done.
            foreach (var broken in runs.ListActive(campaign, auth.ActorId).Where(r => r is { Status: "running", CancelRequested: false, CombatCommand: null } && !active.ContainsKey(Key(campaign, auth.ActorId, r.Id))))
            {
                if (!LoseAnswer(broken)) throw HarnessJson.Conflict("harness_run_pending");
                Settle(broken);
            }
            if (!opening) return await Say(campaign, token, auth, request, fingerprint, ct);
            // It is begun once: a second press, from another page too, is shown the one being written.
            if (runs.ListActive(campaign, auth.ActorId).FirstOrDefault(r => r is { Opening: true, Status: "running", CancelRequested: false }) is { } begun) return View(begun, true);
            if (active.Count >= Capacity || CampaignExecuting(campaign)) throw HarnessJson.Conflict("harness_busy");
            if (runs.ListActive(campaign, auth.ActorId).Any(r => r is { Status: "running" or "waiting", CancelRequested: false })) throw HarnessJson.Conflict("harness_run_pending");
            if (await game.ReadCombatSession(campaign, token, ct) is not null) throw HarnessJson.Conflict("opening_context_changed");
            var context = await game.ValidateHarnessStart(campaign, token, request.ExpectedVersion, ct, request.Text, opening);
            var run = NewRun(campaign, auth.ActorId, request.RequestId, fingerprint, request.Text, context, opening);
            runs.Create(run);
            Schedule(run, token);
            // The executor owns the mutable instance after scheduling. Project an atomic
            // persisted copy rather than enumerating Steps while its callback appends.
            return View(RequireRun(runs.Read(campaign, auth.ActorId, run.Id)));
        }
        finally { scheduling.Release(); }
    }
    private HarnessRun NewRun(string campaign, string actor, string id, string fingerprint, string text, HarnessStartContext context, bool opening = false, bool aside = false) => new()
    {
        Id = id, IntentId = Guid.NewGuid().ToString(), CampaignId = campaign, ActorId = actor, Fingerprint = fingerprint,
        Input = text, TimelineId = context.TimelineId, Opening = opening, Aside = aside, Profile = context.Profile, MemorySnapshot = context.Memory, Version = context.Version,
        ToolContractVersion = HarnessTools.CurrentVersion, RulesCatalogVersion = context.RulesCatalogVersion,
        Limits = new(RuntimeSettings.Read(configuration, "Harness:MaxModelCalls"),
            RuntimeSettings.Read(configuration, "Harness:MaxToolCalls"), ProviderDefaultOutput: true),
        Turns = [HarnessJson.Serialize(new { input = text, ruleset = "dnd2024", memory = context.Memory })],
        TurnVersions = [context.Version]
    };
    public async Task<HarnessRunView> Resume(string campaign, string token, string id, HarnessResumeRequest request, CancellationToken ct)
    {
        ValidateId(id); ValidateId(request.RequestId);
        id = JsonFiles.CampaignId(id); campaign = JsonFiles.CampaignId(campaign);
        request = request with { RequestId = JsonFiles.CampaignId(request.RequestId) };
        if (request.ExpectedVersion < 1 || request.Text is null || request.Text.Length > 1000 || request.Text.Any(char.IsControl))
            throw new GameException("invalid_input", "续接内容无效。");
        string fingerprint = HarnessJson.Fingerprint(HarnessJson.Element(request));
        await scheduling.WaitAsync(ct);
        try
        {
            var auth = await game.AuthorizeHarness(campaign, token, ct);
            var run = RequireRun(runs.Read(campaign, auth.ActorId, id));
            if (run.Resumes.FirstOrDefault(r => r.Id == request.RequestId) is { } receipt)
            {
                if (receipt.Fingerprint != fingerprint) throw HarnessJson.Conflict("harness_run_conflict");
                return View(run, true);
            }
            // An answer is said at the table like any other words: everyone reads it, and it waits while the host is busy.
            if (request.Text.Length > 0 && Asks(run))
            {
                if (Spoken(campaign, auth.ActorId, request.RequestId) is null)
                {
                    RequireEnabled(auth);
                    Lines(campaign).Add(new(request.RequestId, auth.ActorId, token, fingerprint, request.Text) { Answers = id, ActionId = run.IntentId });
                    if (writing.TryGetValue(campaign, out var pens)) pens.Remove(auth.ActorId);
                    CampaignChanges.Signal(campaign);
                    await NextRound(campaign, Spoken(campaign, auth.ActorId, request.RequestId));
                }
                return View(RequireRun(runs.Read(campaign, auth.ActorId, id)));
            }
            return await Continue(campaign, token, auth, run, request, fingerprint, ct);
        }
        finally { scheduling.Release(); }
    }
    // Caller holds the scheduling gate.
    private async Task<HarnessRunView> Continue(string campaign, string token, HarnessAuthorization auth, HarnessRun run, HarnessResumeRequest request, string fingerprint, CancellationToken ct)
    {
            string id = run.Id;
            if (ExecutionAuthority(run) is { } returnAuthority)
                await game.AuthorizeHarness(campaign, token, ct, returnAuthority);
            if (run.Status == "running" && !run.CancelRequested &&
                !active.ContainsKey(Key(campaign, auth.ActorId, id)) && run.Steps.LastOrDefault()?.Outcome?.CompletedNarrative is { } accepted)
            {
                // The game and completed tool slot are already durable. Finishing this
                // journal marker is a replay, not new work; unrelated later versions or
                // disabled providers must not strand an accepted final response.
                if (request.Text.Length > 0) throw HarnessJson.Conflict("harness_not_resumable");
                run.Text = accepted; run.Status = "completed"; run.Error = ""; run.Wait = null;
                if (run.ExecutionStartedAt is { } started) run.RuntimeMilliseconds += Math.Max(0, (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
                run.ExecutionStartedAt = null;
                run.Resumes.Add(new(request.RequestId, fingerprint));
                runs.Save(run);
                return View(run);
            }
            // An unknown parent can receive/consume a saved battle return even with the
            // provider disabled. It must never become runnable through this recovery path.
            if (run.Status != "unknown") RequireEnabled(auth);
            if (Deciding(campaign)) throw HarnessJson.Conflict("harness_busy");
            if (run.DelegatedSessionId is { } delegated)
            {
                var session = await game.ObserveCombatSession(campaign, token, delegated, ct);
                if (run.Status == "delegated" || !session.ReturnConsumed || run.CombatReturnId is not null && run.Status == "running" &&
                    !run.Steps.Any(s => s.Id.StartsWith((run.Turns.Count - 1) + ":", StringComparison.Ordinal)))
                {
                    if (request.Text.Length > 0) throw HarnessJson.Conflict("harness_not_resumable");
                    if (await ReconcileCombatReturn(run, session, ct))
                    {
                        if (run.Status != "unknown" && run.Steps.Any(s => s.Kind == "model" && s.Status != "done")) throw HarnessJson.Conflict("harness_model_unknown");
                        run.Resumes.Add(new(request.RequestId, fingerprint)); runs.Save(run);
                        await ScheduleReturnedParent(run);
                    }
                    else
                    {
                        await StartDelegatedChild(run, token, ct);
                        run.Resumes.Add(new(request.RequestId, fingerprint)); runs.Save(run);
                    }
                    return await ObservedView(RequireRun(runs.Read(campaign, auth.ActorId, id)), token, ct);
                }
            }
            if (active.Count >= Capacity || active.ContainsKey(Key(campaign, auth.ActorId, id))) throw HarnessJson.Conflict("harness_busy");
            if (run.CancelRequested || run.Status is not ("waiting" or "running")) throw HarnessJson.Conflict("harness_not_resumable");
            if (run.Steps.Any(s => s.Kind == "model" && s.Status != "done")) throw HarnessJson.Conflict("harness_model_unknown");
            if (run.Resumes.Count >= HarnessGeneration.ResumeLimit(run) || run.Turns.Count >= HarnessGeneration.TurnLimit(run)) throw HarnessJson.Conflict("harness_turn_limit");
            var pendingTool = run.Steps.LastOrDefault(s => s.Kind is "tool" or "final" && s.Status != "done");
            var continuation = await game.HarnessContinue(campaign, token, auth.ActorId, run.IntentId, run.Version, run.Wait, request, ct,
                pendingTool?.CommandId, pendingTool?.Fingerprint, ExecutionAuthority(run), run.CombatSessionId, run.Id,
                more: run.Steps.LastOrDefault(s => s.Kind == "tool")?.ToolRequest is { } last && HarnessCombatCommands.More(last).More);
            run.Version = continuation.Version;
            if (run.Wait is not null) { run.OfferedIds = []; run.ContextReadVersion = 0; run.OfferedMemoryIds = null; }
            run.Resumes.Add(new(request.RequestId, fingerprint));
            if (continuation.Cancelled) { run.Status = "cancelled"; run.Error = "harness_consent_cancelled"; run.Wait = null; }
            else if (continuation.Wait is { } wait) { run.Wait = wait; run.Status = "waiting"; }
            else if (continuation.Settled) { run.Wait = null; run.Status = "completed"; run.Error = ""; }
            else
            {
                if (continuation.Text != "") { run.Turns.Add(continuation.Text); run.TurnVersions?.Add(continuation.Version); }
                run.Wait = null; run.Status = "running"; run.Error = "";
            }
            runs.Save(run);
            if (run.Status == "running") Schedule(run, token);
            else { Settle(run); if (run.CombatSessionId is not null) await Tell(campaign, token); await NextRound(campaign); }
            return View(RequireRun(runs.Read(campaign, auth.ActorId, id)));
    }
    public async Task<HarnessRunView> Cancel(string campaign, string token, string id, CancellationToken ct)
    {
        ValidateId(id); id = JsonFiles.CampaignId(id); campaign = JsonFiles.CampaignId(campaign);
        await scheduling.WaitAsync(ct);
        try
        {
            var auth = await game.AuthorizeHarness(campaign, token, ct);
            if (Spoken(campaign, auth.ActorId, id) is { RunId: null } line)
            {
                // Words not yet taken up are simply taken back.
                Lines(campaign).Remove(line); Keep(campaign); CampaignChanges.Signal(campaign);
                return View(line, auth.Version) with { Status = "cancelled" };
            }
            string key = Key(campaign, auth.ActorId, id);
            active.TryGetValue(key, out var execution);
            var run = runs.Cancel(campaign, auth.ActorId, id, execution is not null);
            execution?.Cancellation.Cancel();
            if (execution is null && run.DelegatedSessionId is { } delegated && (run.CombatReturnId is null || run.Status == "unknown"))
            {
                try
                {
                    var battle = await game.ObserveCombatSession(campaign, token, delegated, ct);
                    await ReconcileCombatReturn(run, battle, ct); // bookkeeping only; cancelled generation stays stopped
                }
                catch (Exception error) { LogCombatContinuation(error); }
            }
            if (execution is null) { Settle(run); await NextRound(campaign); }
            return await ObservedView(run, token, ct);
        }
        finally { scheduling.Release(); }
    }
    private void Schedule(HarnessRun run, string token)
    {
        var entry = new ActiveRun(run.CampaignId, run.CombatCommand is not null, run.Aside, new CancellationTokenSource());
        string key = Key(run.CampaignId, run.ActorId, run.Id);
        active.Add(key, entry);
        entry.Task = Task.Run(async () =>
        {
            try { await Execute(run, token, entry.Cancellation.Token); }
            finally
            {
                await scheduling.WaitAsync();
                try
                {
                    active.Remove(key); entry.Cancellation.Dispose();
                    // Every passage is read once more against the packs, a fight's when the fight is over.
                    if (run is { Status: "completed", Text.Length: > 0 }) told.Keep(new(run.CampaignId, token, run.TimelineId ?? "", [run.Id], run.TurnVersions is [var began, ..] ? began : run.Version, run.Text));
                    if (!CampaignExecuting(run.CampaignId) && run is { Status: not "delegated", CombatSessionId: null }) told.Quiet(run.CampaignId);
                }
                finally { scheduling.Release(); }
            }
            await AfterExecution(run, token);
        });
    }
    private static void SettleOutstandingLease(HarnessRun run)
    {
        if (run.ExecutionStartedAt is not { } started) return;
        run.RuntimeMilliseconds += Math.Max(0, (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
        run.ExecutionStartedAt = null;
    }
    private async Task Execute(HarnessRun run, string token, CancellationToken cancel)
    {
        using var timeline = CampaignTimeline.Bind(run.TimelineId, mutation: true);
        long maximum = RuntimeSettings.Read(configuration, "Harness:TimeoutSeconds") * 1000L;
        // A crash conservatively counts the entire elapsed outstanding lease, never resets it.
        SettleOutstandingLease(run);
        var stopwatch = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1, maximum - HarnessGeneration.RuntimeUsed(run))));
        run.ExecutionStartedAt = DateTimeOffset.UtcNow;
        try
        {
            runs.Save(run);
            if (HarnessGeneration.RuntimeUsed(run) >= maximum) throw HarnessJson.Conflict("harness_time_limit");
            while (true)
            {
            var completed = await runtime.Execute(new(Guid.NewGuid().ToString(), run.Profile.Preset.SystemPrompt, run.Turns.ToArray(), ToolsFor(run), HarnessGeneration.ReplayLimits(run),
                    HarnessContextCompactor.HistoryPolicy),
                (call, ct) => Callback(run, token, call, ct), timeout.Token);
            CheckCancellation(run, timeout.Token);
            if (completed.Stopped)
            {
                var accepted = run.Steps.LastOrDefault()?.Outcome?.CompletedNarrative;
                if (run.Steps.LastOrDefault()?.Outcome?.DelegatedSessionId is { } delegated)
                {
                    run.DelegatedSessionId = delegated; run.Status = "delegated";
                }
                else if (accepted is not null)
                {
                    if (run.Wait is not null)
                        throw HarnessJson.Conflict("harness_invalid_stop");
                    // The narrative and this completion evidence were accepted together in
                    // the original game transaction. Do not generate or save it a second time.
                    run.Text = accepted;
                    run.Status = "completed";
                }
                else
                {
                    if (run.Wait is null) throw HarnessJson.Conflict("harness_invalid_stop");
                    run.Status = "waiting";
                }
            }
            else
            {
                if (run.Wait is not null) throw HarnessJson.Conflict("harness_invalid_stop");
                if (run.Opening) throw HarnessJson.Conflict("opening_commit_required");
                string text = WorldMemories.Text(completed.Text is null ? null : WorldMemories.Breaks(completed.Text), 4096, multiline: true);
                var call = new HarnessCallback((run.Turns.Count - 1) + ":final:0", "final", run.Turns.Count - 1, 0,
                    HarnessJson.Element(new HarnessToolRequest("narrative_commit", HarnessJson.Element(new NarrativeHarnessArgs(text, [])), "final")));
                await Callback(run, token, call, timeout.Token);
                run.Text = text; run.Status = "completed";
            }
            break;
            }
        }
        // The story moved on under an answer given beside it (a fight broke out): its words wait for the main round.
        catch (GameException moved) when (run.Aside && moved.Code == "stale_version")
        {
            if (!run.Steps.Any(s => s is { ToolName: "world_record", Status: "done", Outcome.Reply.IsError: false }))
            {
                await scheduling.WaitAsync();
                try { foreach (var line in Lines(run.CampaignId).Where(l => l.RunId == run.Id)) line.Apart = true; Keep(run.CampaignId); }
                finally { scheduling.Release(); }
            }
            run.Status = "completed"; run.Error = "";
        }
        catch (GameException handed) when (handed.Code == "harness_handed_over")
        {
            run.Text = run.Steps.LastOrDefault(s => s.ToolName == "world_record" && s.Outcome is { Reply.IsError: not true }) is { ToolRequest: { } last }
                ? HarnessJson.Read<NarrativeHarnessArgs>(last.Arguments).Narrative : "";
            run.Status = "completed"; run.Error = "";
        }
        catch (Exception ex)
        {
            var rejected = ex as RejectedModelStep;
            bool unknown = run.Steps.Any(s => s.Kind == "model" && s.Status != "done" && s.Id != rejected?.Id);
            bool recoverableTransport = ex is IOException || ex is GameException { Code: "harness_runtime_failed" or "harness_runtime_eof" };
            run.Status = unknown ? "unknown" : cancel.IsCancellationRequested || run.CancelRequested ? "cancelled" :
                recoverableTransport ? run.Wait is null ? "running" : "waiting" : "failed";
            run.Error = unknown ? "harness_model_unknown" : rejected is not null ? rejected.Code : ex is GameException gameError ? gameError.Code :
                ex is OperationCanceledException ? cancel.IsCancellationRequested ? "harness_cancelled" : "harness_time_limit" : "harness_runtime_failed";
            logger.LogWarning("Harness stopped ({Code}); run {RunId}, error {ErrorType}, last step {StepId}, tool {ToolName}",
                run.Error, run.Id, ex is InvalidDataException ? ex.Message : ex.GetType().Name, run.Steps.LastOrDefault()?.Id ?? "", run.Steps.LastOrDefault()?.ToolName ?? "");
        }
        finally
        {
            run.RuntimeMilliseconds += stopwatch.ElapsedMilliseconds; run.ExecutionStartedAt = null;
            try { runs.Save(run); }
            catch (Exception ex) { logger.LogError("Harness journal finalization failed; run {RunId} ({Error})", run.Id, ex is InvalidDataException or GameException ? ex.Message : ex.GetType().Name); }
        }
    }
    private void CheckCancellation(HarnessRun run, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (run.CancelRequested || runs.Read(run.CampaignId, run.ActorId, run.Id)?.CancelRequested == true)
        { run.CancelRequested = true; throw new OperationCanceledException(); }
    }
    private async Task<JsonElement> Callback(HarnessRun run, string token, HarnessCallback call, CancellationToken ct)
    {
        CheckCancellation(run, ct);
        var authority = ExecutionAuthority(run);
        var auth = await game.AuthorizeHarness(run.CampaignId, token, ct, authority); // including every replay
        RequireEnabled(auth);
        if (auth.ActorId != run.ActorId) throw HarnessJson.Conflict("harness_profile_changed");
        if (call.Turn < 0 || call.Turn >= run.Turns.Count || call.Sequence < 0 || call.Sequence > 64 ||
            call.Kind is not ("model" or "tool" or "final") || call.Id != $"{call.Turn}:{call.Kind}:{call.Sequence}")
            throw HarnessJson.Conflict("harness_invalid_callback");
        BoundCallback(run, call.Payload, call.Kind == "model");
        HarnessPreparedContext? prepared = null;
        IHarnessModel? capturedModel = null;
        HarnessExecutionFrame? executionFrame = null;
        HarnessToolRequest? toolRequest = null;
        bool handed = false;
        if (call.Kind is "tool" or "final")
        {
            toolRequest = HarnessJson.Read<HarnessToolRequest>(call.Payload);
            if (call.Kind == "tool" && !HarnessTools.All.Any(tool => tool.Name == toolRequest.Name) ||
                call.Kind == "final" && toolRequest.Name != "narrative_commit")
                throw HarnessJson.Conflict("harness_tool_unavailable");
        }
        string fingerprint = HarnessJson.Fingerprint(HarnessJson.Element(new { runId = run.Id, stepId = call.Id, call.Kind,
            Payload = call.Kind == "model" ? Said(call.Payload) : call.Payload }));
        var step = run.Steps.FirstOrDefault(s => s.Id == call.Id);
        if (step is not null)
        {
            if (step.Fingerprint != fingerprint) throw HarnessJson.Conflict("harness_replay_mismatch");
            if (step.Status == "done") return step.Result!.Value;
            if (step.Kind == "model") throw HarnessJson.Conflict("harness_model_unknown");
        }
        else
        {
            if (run.Wait is not null || call.Turn != run.Turns.Count - 1) throw HarnessJson.Conflict("harness_replay_mismatch");
            if (run.DelegatedSessionId is not null && run.CombatReturnId is null) throw HarnessJson.Conflict("combat_session_owned");
            if (run.Steps.Any(s => s.Outcome?.CompletedNarrative is not null))
                throw HarnessJson.Conflict("harness_completed");
            if (run.Steps.Count >= HarnessGeneration.StepLimit(run)) throw HarnessJson.Conflict("harness_step_limit");
            if (call.Kind == "model")
            {
                await Hear(run, token, ct);
                if (auth.Version != run.Version && !await AtPresent(run, token, authority, ct) && await HandedOver(run, token, authority, ct)) throw HarnessJson.Conflict("harness_handed_over");
                await Overtaken(run, token, authority, ct, async () => { await game.ValidateHarnessEmission(run, token, ct, authority); return true; });
                auth = auth with { Version = run.Version };
                if (run.ModelAttempts >= HarnessGeneration.ModelLimit(run)) throw HarnessJson.Conflict("harness_model_limit");
                capturedModel = model.Capture();
                var request = HarnessJson.Read<HarnessModelRequest>(call.Payload);
                ValidateModelRequest(run, request);
                var history = run.Steps.Where(s => s.Kind == "model" && s.Status == "done")
                    .Select(s => new HarnessModelExchange(HarnessJson.Read<HarnessModelReply>(s.Result!.Value), s.ProviderContinuation)).ToArray();
                request = request with
                {
                    ProviderHistory = history,
                    PriorProviderIdentities = history.Where(h => h.Continuation is not null).Select(h => h.Continuation!.Identity)
                        .Concat(run.Steps.Where(s => s.ProviderIdentity is not null).Select(s => s.ProviderIdentity!)).Distinct().ToArray()
                };
                executionFrame = await Overtaken(run, token, authority, ct, () => Follow(run, token, authority, ct, () => game.ReadHarnessExecution(run.CampaignId, token, run.ActorId, run.IntentId, run.Input, run.Version, ct, run.Profile.Skills.Length > 0, run.Id, run.CombatSessionId, authority, run.Opening, run.RulesCatalogVersion,
                    everyChoice: run.Steps.Any(s => s is { Kind: "tool", ToolName: "actions_list", Status: "done" }), playerAnswers: PlayerAnswers(run))));
                if (executionFrame.DmChecklist is { } checklist)
                    executionFrame = executionFrame with { DmChecklist = checklist.WithReceipts(run.Steps) };
                executionFrame = executionFrame with { Table = await Table(run, token, authority, ct) };
                // Beside the story words are answered and nothing is done: what takes doing waits for the main round.
                if (run.Aside) executionFrame = executionFrame with { AvailableTools = executionFrame.AvailableTools.Where(Answers).ToArray() };
                executionFrame = HarnessExecutionProtocol.Closing(executionFrame, HarnessGeneration.ModelLimit(run) - run.ModelAttempts);
                (executionFrame, prepared) = PrepareHistoryTransport(run, request, executionFrame);
                prepared ??= HarnessContextCompactor.PreserveCurrent(request);
                if (prepared.Plan is { OmittedExchanges: > 0 })
                {
                    // Summarized historical IDs no longer serve as a model's current context.
                    // A fresh full context/list/search is required after a reduction.
                    run.OfferedIds = []; run.ContextReadVersion = 0; run.OfferedMemoryIds = null;
                }
                if (executionFrame is not null)
                {
                    // Compaction may revoke historical references; the freshly supplied frame
                    // then grants ONLY its current public IDs, never a replayed old frame.
                    run.OfferedIds = executionFrame.Context.Intent.Candidates.SelectMany(c => c.Ids).ToArray();
                    run.ContextReadVersion = executionFrame.Version;
                    var publicIds = executionFrame.Context.KnownMemory.Select(m => m.Id)
                        .Concat(executionFrame.WorkingContext?.PublicEvidence.Select(m => m.Id) ?? []).Distinct(StringComparer.Ordinal).ToArray();
                    run.OfferedMemoryIds = (run.OfferedMemoryIds ?? []).Where(id => !publicIds.Contains(id, StringComparer.Ordinal))
                        .Concat(publicIds).Distinct(StringComparer.Ordinal).TakeLast(256).ToArray();
                }
                run.ModelAttempts++;
            }
            else if (call.Kind == "tool" && run.Steps.Count(s => s.Kind == "tool") >= HarnessGeneration.ToolLimit(run))
                throw HarnessJson.Conflict("harness_tool_limit");
            step = new()
            {
                Id = call.Id, Kind = call.Kind, Fingerprint = fingerprint, CommandId = Guid.NewGuid().ToString(),
                ToolName = call.Kind == "tool" ? toolRequest!.Name : null, ToolRequest = toolRequest,
                ContextPlan = prepared?.Plan, ExecutionFrame = executionFrame
            };
            if (step.Kind == "model") foreach (var earlier in run.Steps) earlier.Supersede();
            run.Steps.Add(step); runs.Save(run); // before any external request or possible state write
        }
        if (call.Kind == "model")
        {
            var request = prepared?.Request ?? throw HarnessJson.Conflict("harness_model_unknown");
            request = request with { BeforeProviderRequest = async (identity, requestCt) =>
            {
                CheckCancellation(run, requestCt);
                await Standing(run, token, authority, requestCt);
                if (identity is not { Length: 64 } || !identity.All(char.IsAsciiHexDigit) ||
                    step.ProviderIdentity is not null && step.ProviderIdentity != identity)
                    throw new HarnessModelNotSentException(HarnessModelRejection.Contract);
                var current = await game.AuthorizeHarness(run.CampaignId, token, requestCt, authority);
                if (current.ActorId != run.ActorId) throw HarnessJson.Conflict("stale_version");
                CheckCancellation(run, requestCt);
                step.ProviderIdentity = identity;
                runs.Save(run); // survives a first request with no saved response/native parts
            }, BeforeProviderRetry = async retryCt =>
            {
                CheckCancellation(run, retryCt);
                await Standing(run, token, authority, retryCt);
                var current = await game.AuthorizeHarness(run.CampaignId, token, retryCt, authority);
                CheckCancellation(run, retryCt);
                RequireEnabled(current);
                if (current.ActorId != run.ActorId) throw HarnessJson.Conflict("harness_profile_changed");
                if (run.ModelAttempts >= HarnessGeneration.ModelLimit(run)) throw HarnessJson.Conflict("harness_model_limit");
                run.ModelAttempts++;
                runs.Save(run); // durable before reserving/sending the next attempt of this slot
            } };
            HarnessModelReply reply;
            ModelRequestScope.Current = new(run.CampaignId, run.Id, run.Input);
            try
            {
                if (Called(run, executionFrame) is { } start) reply = start;
                else
                {
                    var provider = capturedModel ?? model;
                    PrepareHistory(run, token, step, executionFrame, request, authority);
                    reply = await provider.Complete(request, run.CampaignId, ct).WaitAsync(ct);
                }
            }
            catch (HarnessModelNotSentException rejection) { throw new RejectedModelStep(step.Id, rejection); }
            // Keep started/attempts on rejection. No synthetic reply or retry; a crash before
            // terminal persistence remains conservatively unknown on recovery.

            ValidateModelReply(reply, run.Limits);
            if (step.ContextPlan is { Policy: HarnessContextCompactor.HistoryPolicy } plan)
                step.ContextPlan = plan with { ReportedInputTokens = reply.ReportedInputTokens };
            run.Tokens = checked(run.Tokens + reply.InputTokens + reply.OutputTokens);
            reply.ProviderContinuation?.Validate();
            step.Result = HarnessJson.Element(reply);
            step.ProviderContinuation = reply.ProviderContinuation;
        }
        else
        {
            HarnessToolOutcome outcome;
            string chosen = toolRequest!.Name == "actions_propose" && toolRequest.Arguments.ValueKind == JsonValueKind.Object &&
                toolRequest.Arguments.TryGetProperty("candidateId", out var candidate) && candidate.ValueKind == JsonValueKind.String ? candidate.GetString()! : "";
            // The options offered stand for the whole reply; each can be taken once.
            bool goesOn = run.CombatSessionId is null && run.OfferedIds.Length > 0 && HarnessExecutionProtocol.GoesOn(toolRequest.Name) &&
                (chosen == "" || run.OfferedIds.Contains(chosen));
            var shown = run.Steps.LastOrDefault(s => s.Kind == "model" && s.Status == "done")?.ExecutionFrame;
            string[] left = [], replied = [];
            string? misnamed = null;
            if (toolRequest.Name == "world_record") { (toolRequest, left, misnamed) = await SetApart(run, token, authority, toolRequest, shown?.Self?.Name ?? "", ct); replied = Names(toolRequest, "answered"); }
            (HarnessRun Run, string Name)[] answered = [];
            if (replied.Length > 0 && run.CombatSessionId is null)
            {
                var asked = Asked(run, await game.ReadTable(run.CampaignId, token, ct, authority)); 
                // A question put to one player is theirs to answer, whatever a teammate says for them.
                answered = [.. asked.Where(a => a.Run.Wait!.Table && replied.Contains(a.Name))];
            }
            string[] willing = Names(toolRequest, "agreed");
            string[] agreed = [.. (run.Words ?? []).Where(w => willing.Contains(w.Name)).Select(w => w.ActorId)];
            var voices = (run.Words ?? []).Where(w => !left.Contains(w.Name)).Select(w => new TableVoice(w.Id, w.ActorId, w.Text))
                .Concat(answered.Select(a => new TableVoice(a.Run.IntentId, a.Run.ActorId, a.Run.Input))).ToArray();
            try
            {
                outcome = misnamed is not null ? HarnessExecutionProtocol.ArgumentsRejected(run.Version, toolRequest.Name, "unknown_speaker", misnamed)
                    : run.CombatSessionId is null && toolRequest!.Name == "world_record" && toolRequest.Arguments.ValueKind == JsonValueKind.Object &&
                    toolRequest.Arguments.TryGetProperty("narrative", out var passage) && StoryTextConverter.Of(passage) is { Length: > 0 } written &&
                    await game.ToldBeside(run, token, written, ct, authority) is { } beside
                    ? HarnessExecutionProtocol.ArgumentsRejected(beside.Version, toolRequest.Name, "told_meanwhile",
                        "你写这一段的时候，另一边刚写了同一个人物的话，已经在故事里：\n" + beside.Told + "\n接着它往下写，不重复、不矛盾，再交一次。")
                    : run.Aside && !Answers(toolRequest!.Name) ? HarnessExecutionProtocol.ArgumentsRejected(run.Version, toolRequest.Name, "harness_tool_unavailable",
                        "这一轮只回应，不动手：要动手的话写进 world_record 的 left，主持手上那件事办完就轮到它。")
                    : await Carry(() => Follow(run, token, authority, ct, async () => toolRequest!.Name == "combat_history_read"
                    ? await game.ReadCombatHistory(run.CampaignId, token, run.ActorId, run.Version, run.Id, run.CombatSessionId, authority,
                        HarnessJson.Read<CombatHistoryReadArgs>(toolRequest.Arguments), runs, ct)
                    : await game.HarnessTool(run.CampaignId, token, run.ActorId, run.IntentId, run.Input, run.Version,
                    step.CommandId, "harness:" + fingerprint, toolRequest!, run.OfferedIds, ct, run.Profile,
                    goesOn || run.ContextReadVersion == run.Version && (toolRequest!.Name != "actions_propose" || run.OfferedIds.Length > 0), run.OfferedMemoryIds, run.RulesCatalogVersion,
                    shown?.Board?.State?.Map, run.Id, run.CombatSessionId, authority, run.Opening,
                    PlayerAnswers(run), (shown?.Agent?.Narration ?? shown?.Agent?.Done)?.Through, handed, voices, run.Late, agreed),
                    telling: toolRequest!.Name is "world_record" or "narrative_commit", handedOver: () => handed = true));
                // Closing words in plain text cannot be asked for again as a call can: they are kept at the present.
                Task<HarnessToolOutcome> Carry(Func<Task<HarnessToolOutcome>> act) => call.Kind == "final" ? Overtaken(run, token, authority, ct, act) : act();
            }
            catch (GameException error) when (call.Kind == "tool" && error.Code == "stale_version")
            {
                if (await game.CatchUpHarness(run, token, ct, authority) is { } present) outcome = HarnessExecutionProtocol.Overtaken(present);
                else if (await HandedOver(run, token, authority, ct)) { run.Steps.Remove(step); throw HarnessJson.Conflict("harness_handed_over"); }
                else throw;
            }
            catch (GameException error) when (toolRequest!.Name == "world_record" && error.Code == "invalid_world_memory")
            {
                // The game gate has already exited without saving. Never swallow this inside
                // its transaction: even a rejected proposal may have created an in-memory root.
                // Auth/version/IO/unknown failures retain their original terminal semantics.
                outcome = HarnessExecutionProtocol.WorldRecordRejected(run.Version, error.Message);
            }
            catch (GameException error) when (toolRequest!.Name == "world_record" && error.Code == "invalid_story_items")
            {
                outcome = HarnessExecutionProtocol.InventoryRejected(run.Version, error.Message);
            }
            catch (GameException error) when ((toolRequest!.Name is "token_spawn" or "token_move" or "token_update" or "token_remove") &&
                error.Code is "invalid_board_command" or "board_source_unavailable" or "forbidden")
            {
                // The campaign transaction has rolled back. Correctable model arguments
                // must not discard the entire natural action; auth/version/IO errors still fail.
                outcome = HarnessExecutionProtocol.BoardProposalRejected(run.Version, error.Code, error.Message);
            }
            // Whatever the rules or the records refuse, the host hears why and answers the player: too little money, a rest too
            // soon, a source that does not say so. Nothing was saved, for the campaign transaction has rolled back.
            catch (GameException error) when (Refused(error))
            {
                outcome = HarnessExecutionProtocol.ArgumentsRejected(run.Version, toolRequest!.Name, error.Code, error.Message);
            }
            // Arguments that do not fit the tool did nothing either: the host reads the tool's description and calls again.
            catch (GameException error) when (call.Kind == "tool" && error.Code == "harness_invalid_payload")
            {
                outcome = HarnessExecutionProtocol.ArgumentsRejected(run.Version, toolRequest!.Name, error.Code, "参数不符合这个工具的说明，什么都没有执行。按工具说明重新填写。");
            }
            if (!outcome.Reply.IsError) await Sort(run, shown?.Self?.Name ?? "", left, shown?.Table?.Rolling is not null, answered, ct);
            if (!outcome.Reply.IsError && toolRequest!.Name == "world_record" && toolRequest.Arguments.TryGetProperty("agree", out var yes) && yes.ValueKind is JsonValueKind.True or JsonValueKind.False &&
                (await game.ReadTable(run.CampaignId, token, ct, authority)).Proposal is { } proposal)
            {
                await game.AnswerPartyAsk(run.CampaignId, token, new(Guid.NewGuid().ToString(), proposal.IntentId, yes.ValueKind == JsonValueKind.True), ct);
                settledElsewhere[proposal.IntentId] = true;
            }
            if (toolRequest!.Name == "map_request" && !outcome.Reply.IsError &&
                HarnessJson.Read<HarnessMapRequestArgs>(toolRequest.Arguments).Purpose == "tactical")
            {
                using var queued = JsonDocument.Parse(outcome.Reply.Content);
                if (queued.RootElement.TryGetProperty("map", out var map) &&
                    map.GetProperty("status").GetString() is "pending" or "generating")
                    outcome = await game.AwaitHarnessMap(run.CampaignId, token, run.ActorId, run.Version,
                        step.CommandId, "harness:" + fingerprint, ct, authority);
            }
            // A step that came out as the host asked tells it nothing new, so the check or narration it sent along goes through;
            // refused, there is something to read first.
            bool sure = run.CombatSessionId is null && HarnessExecutionProtocol.Sure(toolRequest!.Name) && run.ContextReadVersion == run.Version;
            if (sure && outcome.Wait is null) run.ContextReadVersion = outcome.Reply.IsError ? 0 : outcome.Version;
            else if (outcome.Version != run.Version || outcome.Wait is not null)
            {
                run.OfferedIds = outcome.Wait is null && outcome.DelegatedSessionId is null && !outcome.Reply.IsError && run.CombatSessionId is null
                    ? run.OfferedIds.Where(id => id != chosen).ToArray() : [];
                run.ContextReadVersion = 0; run.OfferedMemoryIds = null;
            }
            run.Version = outcome.Version; run.Wait = outcome.Wait;
            if (outcome.DelegatedSessionId is { } delegated) { run.DelegatedSessionId = delegated; run.CombatReturnId = null; }
            if (outcome.OfferedIds is { } offered) run.OfferedIds = offered;
            if (outcome.OfferedMemoryIds is { } memoryIds)
                run.OfferedMemoryIds = (run.OfferedMemoryIds ?? []).Where(id => !memoryIds.Contains(id, StringComparer.Ordinal)).Concat(memoryIds).Distinct(StringComparer.Ordinal).TakeLast(256).ToArray();
            if (toolRequest!.Name == "context_read" && !outcome.Reply.IsError && HarnessJson.Read<HarnessContextReadArgs>(toolRequest.Arguments).Scope == "context")
                run.ContextReadVersion = outcome.Version;
            step.Outcome = outcome; step.Result = HarnessJson.Element(outcome.Reply);
        }
        step.Status = "done"; runs.Save(run); // durable output before SDK may take another step
        // The story is saved; whatever else the words asked for is the player's own now.
        if (handed && call.Kind == "tool" && step.Outcome is { CompletedNarrative: null, Reply.IsError: not true }) throw HarnessJson.Conflict("harness_handed_over");
        return step.Result.Value;
    }
    // In a fight, a player's words have had their effect: what is left is to tell it, and the player may go on by clicking.
    private static bool Settled(HarnessRun run) => run.CombatSessionId is not null && run.Steps.Any(s => s.Kind == "tool" && s.Status == "done" &&
        s.Outcome is { Reply.IsError: not true } && (s.ToolName == "world_record" || AdventureSessions.Settles(s.ToolName)));
    // The seat went on by itself after its words were settled: nothing more is done in its name, and what is untold comes with
    // the telling of its clicks.
    private async Task<bool> HandedOver(HarnessRun run, string token, CombatRunAuthority? authority, CancellationToken ct) =>
        Settled(run) && await game.CatchUpHarness(run, token, ct, authority, telling: true) is not null;
    // The model may still be asked although the table moved on: a telling holds, and anything else is judged again when its call
    // comes back.
    private async Task Standing(HarnessRun run, string token, CombatRunAuthority? authority, CancellationToken ct)
    {
        try { await game.ValidateHarnessEmission(run, token, ct, authority); }
        catch (GameException error) when (error.Code == "stale_version")
        {
            if (await game.CatchUpHarness(run, token, ct, authority, telling: Settled(run)) is null) throw;
        }
    }
    // Before the model is asked nothing has been decided yet: a teammate's dice landing between two reads only mean reading again.
    private async Task<bool> AtPresent(HarnessRun run, string token, CombatRunAuthority? authority, CancellationToken ct)
    {
        if (await game.CatchUpHarness(run, token, ct, authority) is not { } present) return false;
        run.Version = present; run.OfferedIds = []; run.ContextReadVersion = 0; run.OfferedMemoryIds = null;
        return true;
    }
    private async Task<T> Overtaken<T>(HarnessRun run, string token, CombatRunAuthority? authority, CancellationToken ct, Func<Task<T>> read)
    {
        while (true)
        {
            try { return await read(); }
            catch (GameException error) when (error.Code == "stale_version") { if (!await AtPresent(run, token, authority, ct)) throw; }
        }
    }
    // The fight goes on while the host writes. The telling of a click, and what a fight's own input writes (telling), are about
    // records already settled: overtaken, they are done again at the present, not thought through again.
    private async Task<T> Follow<T>(HarnessRun run, string token, CombatRunAuthority? authority, CancellationToken ct, Func<Task<T>> step, bool telling = false, Action? handedOver = null)
    {
        while (true)
        {
            try { return await step(); }
            // A telling saved meanwhile changes nothing that was decided: the step is simply taken at the present.
            catch (GameException error) when (error.Code == "stale_version" && run.CombatCommand is null)
            {
                if (await game.OnlyTold(run, token, ct, authority) is { } same) { if (run.ContextReadVersion == run.Version) run.ContextReadVersion = same; run.Version = same; continue; }
                if (!telling || run.CombatSessionId is null) throw;
                if (await game.CatchUpHarness(run, token, ct, authority) is not { } now)
                {
                    if (!Settled(run) || await game.CatchUpHarness(run, token, ct, authority, telling: true) is not { } later) throw;
                    handedOver?.Invoke(); now = later;
                }
                run.Version = run.ContextReadVersion = now;
            }
            catch (GameException error) when (error.Code == "stale_version" && run.CombatCommand is not null)
            {
                if (await game.CatchUpHarness(run, token, ct, authority) is not { } present) throw;
                run.Version = run.ContextReadVersion = present;
            }
        }
    }
    // A refusal the host can act on. A seat without the right, a table that is over and faults of the run itself end the run.
    private static bool Refused(GameException error) => error.Status is 400 or 404 or 409 &&
        (error.Code == "harness_invalid_payload" || !error.Code.StartsWith("harness_", StringComparison.Ordinal)) &&
        error.Code is not ("game_over" or "character_dead" or "opening_commit_required" or "rules_catalog_unavailable");
    // What a model step answered, without the tool catalogue sent along: a run that waits for a player's dice while the
    // server is updated goes on afterwards with the tools of the day.
    private static JsonElement Said(JsonElement payload)
    {
        var said = System.Text.Json.Nodes.JsonObject.Create(payload)!; said.Remove("tools");
        return HarnessJson.Element(said);
    }
    private static void BoundCallback(HarnessRun run, JsonElement payload, bool model)
    {
        try { HarnessJson.Bound(payload, model
            ? HarnessContextCompactor.MaximumCallbackBytes : run.Limits.MaxContextBytes); }
        catch (GameException error) when (error.Code == "harness_context_limit")
        { throw HarnessJson.Conflict("harness_transport_limit"); }
    }
    // The agent host checks arguments against the same schemas the model is shown: a battle run gets the combat variants.
    private static HarnessToolDescriptor[] ToolsFor(HarnessRun run) => run.CombatSessionId is null
        ? [.. HarnessTools.All] : [.. HarnessTools.All.Select(t => HarnessAgentContexts.Present(t, true))];
    private static void ValidateModelRequest(HarnessRun run, HarnessModelRequest request)
    {
        if (request.System != run.Profile.Preset.SystemPrompt || request.Messages is null || request.Messages.Length < 1 ||
            request.Tools is null || HarnessJson.Fingerprint(HarnessJson.Element(request.Tools)) != HarnessJson.Fingerprint(HarnessJson.Element(ToolsFor(run))) ||
            request.MaxTokens is < 0 or > 4096 || request.Messages.Any(m => m is null || m.Content is null || m.Role is not ("user" or "assistant" or "tool")))
            throw HarnessJson.Conflict("harness_model_contract");
        BoundCallback(run, HarnessJson.Element(request), model: true);
    }
    // The story host chose to start this written fight, and the handoff carries that very choice. The battle host has nothing to
    // weigh about it: initiative is called at once, and the first request is spent on what the dice brought.
    private static HarnessModelReply? Called(HarnessRun run, HarnessExecutionFrame? frame) =>
        run.CombatSessionId is not null && run.CombatCommand is null && run.Steps.Count == 1 && frame?.Agent?.Handoff?.Reason is { } chosen &&
        frame.Context.Intent.Candidates.Where(c => c.Label == chosen).ToArray() is [var start]
            ? new("", [new("call_" + Guid.NewGuid().ToString("N"), "actions_propose", HarnessJson.Element(new { candidateId = start.Id }))], 0, 0) { ByServer = true } : null;
    private static void ValidateModelReply(HarnessModelReply reply, HarnessLimits limits)
    {
        if (reply is null || reply.Text is null || reply.Text.Length > limits.MaxOutputCharacters || reply.ToolCalls is null || reply.ToolCalls.Length > 8 ||
            reply.Text == "" && reply.ToolCalls.Length == 0 || reply.InputTokens < 0 || reply.OutputTokens < 0 ||
            reply.ToolCalls.Any(t => t is null || string.IsNullOrWhiteSpace(t.Id) || t.Id.Length > 128 || !HarnessTools.All.Any(d => d.Name == t.Name) ||
                t.Arguments.ValueKind != JsonValueKind.Object) || reply.ToolCalls.Select(t => t.Id).Distinct().Count() != reply.ToolCalls.Length)
            throw HarnessJson.Conflict("harness_model_output");
        HarnessJson.Bound(reply);
    }
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        told.Checked += TakeUp;
        runs.InitializeHistory(); // local derived lookup only; never restart or call a model
        await scheduling.WaitAsync(cancellationToken);
        try { Reseat(); }
        finally { scheduling.Release(); }
        if (!configuration.GetValue("Harness:Enabled", false)) return;
        // Load both roles before play. No session, encounter or provider request is created.
        _ = HarnessTools.All;
        _ = HarnessDmChecklist.InstructionsFor(combatAgent: true);
        try { await runtime.Prepare(cancellationToken); }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            // Execute owns normal startup/recovery and reports failure if still unavailable.
            logger.LogWarning("Local AI runtime preparation failed ({ErrorType}); the next action will retry local startup.", error.GetType().Name);
        }
    }
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task[] pending;
        await scheduling.WaitAsync(cancellationToken);
        try { stopping = true; foreach (var run in active.Values) run.Cancellation.Cancel(); pending = active.Values.Select(r => r.Task).ToArray(); }
        finally { scheduling.Release(); }
        await Task.WhenAll(pending).WaitAsync(cancellationToken);
    }
    public void Dispose() => scheduling.Dispose();
}
