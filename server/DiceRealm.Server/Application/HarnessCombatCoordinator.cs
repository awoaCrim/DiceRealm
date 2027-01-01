using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class HarnessRunService
{
    private static CombatRunAuthority? ExecutionAuthority(HarnessRun run) => run.CombatFirstInput && run.CombatSessionId is { } child
        ? new(child, run.Id, null) : run.CombatReturns?.LastOrDefault() is { } result
            ? new(result.SessionId, run.Id, result.ReturnId) : null;

    private bool CampaignExecuting(string campaign) => active.Keys.Any(key => key.StartsWith(campaign + ":", StringComparison.Ordinal));

    // Read-only recovery projection. It neither repairs stores nor schedules execution.
    // A terminal child keeps its own identity/outcome; its parent is a separate link.
    private async Task<HarnessRunView> ObservedView(HarnessRun run, string token, CancellationToken ct)
    {
        var view = View(run);
        if (active.ContainsKey(Key(run.CampaignId, run.ActorId, run.Id))) return view;
        try
        {
            if (run.Status is "running" or "waiting" && ExecutionAuthority(run) is { } grant)
                await game.AuthorizeHarness(run.CampaignId, token, ct, grant);
            if (run is { Status: "waiting", Wait: { Kind: "roll" } wait } && await game.RollIsOff(run.CampaignId, token, wait.Id, ct))
                return view with { Wait = wait with { Over = true } };
            if (run.DelegatedSessionId is not { } delegated || run.CombatReturnId is not null && run.Status != "unknown") return view;
            var session = await game.ReadCombatSession(run.CampaignId, token, ct, delegated);
            if (run.CombatReturnId is not null && session!.ReturnConsumed) return view;
            try
            {
                await game.CanReadCombatReturn(run.CampaignId, delegated, run.Id, ct);
                return view with { Recovery = "return", Notice = run.Status == "unknown" || run.CancelRequested
                    ? "战斗已结束，结果尚待接收。恢复只整理已保存结果，原运行仍保持停止或结果未知，不会重新生成、投掷或重算。"
                    : "战斗已结束，结果交接尚未完成。可恢复原行动接收结果，不会重掷或重算。" };
            }
            catch (GameException error) when (error.Code == "combat_return_unavailable") { }
            var first = session!.Inputs[0];
            var child = runs.Read(run.CampaignId, first.ActorId, first.RunId);
            if (run.CancelRequested && child is null)
                return view with { Notice = "原行动已停止，已保存的战斗交接仍然保留；可用新的输入继续当前战斗。" };
            if (!run.CancelRequested && child is null)
            {
                if (run.Status == "unknown")
                    return view with { Notice = "原行动存在结果未知的模型调用，不能恢复生成。请停止原行动，再用新的输入继续已保存的战斗。" };
                return view with { Recovery = "delegation", Notice = "战斗交接已保存，主持尚未开始。可恢复原行动启动已委派的主持；尚未投掷先攻。" };
            }
            return view;
        }
        catch (GameException error) when (error.Code is "unauthorized" or "forbidden" or "campaign_archived" or "character_not_approved")
        {
            return view with { Recovery = "blocked", Notice = "原委派身份或角色权限已失效，战斗与结果仍保留，尚未接回探索。请恢复原身份权限；不会借用其他玩家身份继续或重算。" };
        }
    }

    private HarnessRun CreateCombatRun(string campaign, CombatAgentSession session, CombatAgentInput input, bool cancelled = false, string? timelineId = null, List<HarnessTableWord>? words = null)
    {
        var memory = new HarnessMemory(input.AcceptedVersion, input.ActorId, []);
        var run = new HarnessRun
        {
            Id = input.RunId, IntentId = input.IntentId, CampaignId = campaign, ActorId = input.ActorId,
            Fingerprint = input.Fingerprint, Input = input.Input, TimelineId = timelineId, Profile = session.Profile, MemorySnapshot = memory,
            Version = input.AcceptedVersion, ToolContractVersion = input.ToolContractVersion ?? session.ToolContractVersion, RulesCatalogVersion = session.RulesCatalogVersion,
            CombatSessionId = session.Id, CombatFirstInput = input == session.Inputs[0], CombatCommand = input.Command,
            CombatParentRunId = input.ActorId == session.ParentActorId ? session.ParentRunId : null,
            Status = cancelled ? "cancelled" : "running", CancelRequested = cancelled,
            CombatHistory = HarnessCombatHistories.Capture(session, input), Words = words is { Count: > 0 } ? words : null,
            Limits = new(RuntimeSettings.Read(configuration, "Harness:MaxModelCalls"),
                RuntimeSettings.Read(configuration, "Harness:MaxToolCalls"), ProviderDefaultOutput: true),
            Turns = [HarnessJson.Serialize(new { input = input.Input, ruleset = "dnd2024", memory })],
            TurnVersions = [input.AcceptedVersion]
        };
        runs.Create(run);
        return run;
    }

    // Caller holds scheduling; the old SDK execution has ended before this is entered.
    private async Task StartDelegatedChild(HarnessRun parent, string token, CancellationToken ct)
    {
        var session = await game.ReadCombatSession(parent.CampaignId, token, ct, parent.DelegatedSessionId, ExecutionAuthority(parent)) ?? throw HarnessJson.Conflict("combat_session_unavailable");
        if (session.ParentRunId != parent.Id || session.ParentActorId != parent.ActorId || session.Phase != "active") throw HarnessJson.Conflict("combat_session_owned");
        if (Deciding(parent.CampaignId)) throw HarnessJson.Conflict("harness_busy");
        if (parent.CancelRequested) return; // stopping generation never starts a paid child
        if (parent.Status == "unknown")
            throw new GameException("harness_model_unknown", "原行动已有结果未知的模型调用，不能恢复生成。请停止原行动，再用新的输入继续当前战斗。", 409);
        await game.ValidateHarnessEmission(parent, token, ct, ExecutionAuthority(parent));
        SettleOutstandingLease(parent);
        parent.Status = "delegated"; parent.Error = ""; runs.Save(parent);
        var first = session.Inputs[0];
        var child = runs.Read(parent.CampaignId, first.ActorId, first.RunId) ?? CreateCombatRun(parent.CampaignId, session, first, timelineId: parent.TimelineId, words: parent.Words);
        // What was said when it came to blows goes with the fight: a deed called out then is kept for its speaker's turn.
        // Said before an ambush was sprung they hold no such deed, for nobody knew of a fight: they were told on the way into it and end there.
        if (table.TryGetValue(parent.CampaignId, out var lines))
        {
            bool ambushed = (await game.ReadTable(parent.CampaignId, token, ct, ExecutionAuthority(parent))).Ambushed;
            foreach (var line in lines.Where(l => l.RunId == parent.Id).ToArray())
                if (ambushed) lines.Remove(line); else line.RunId = child.Id;
        }
        // A started model remains unknown even if its parent replays the delegation.
        if (child.Status == "running" && child.Steps.Count == 0) Schedule(child, token);
    }

    // Idempotently bridges the two stores: frozen result -> parent receipt -> consumed.
    // Also used by explicit recovery after any crash between these writes. Unknown model
    // slots are never retried. Cancelling a parent suppresses generation, not world cleanup.
    private async Task<bool> ReconcileCombatReturn(HarnessRun parent, CombatAgentSession session, CancellationToken ct)
    {
        if (session.ParentRunId != parent.Id || session.ParentActorId != parent.ActorId || parent.DelegatedSessionId != session.Id)
            throw HarnessJson.Conflict("combat_session_owned");
        CombatAgentReturn result;
        try { result = await game.FreezeCombatReturn(parent.CampaignId, session.Id, parent.Id, ct); }
        catch (GameException error) when (error.Code == "combat_return_unavailable") { return false; }
        if (parent.CombatReturnId is null)
        {
            // The tool receipt is durable before Execute writes its final delegated marker.
            // A hard crash in that window must not strand an already completed battle.
            if (parent.Steps.LastOrDefault() is not { Status: "done", Outcome.DelegatedSessionId: { } committed } || committed != session.Id ||
                parent.Status is not ("delegated" or "running" or "unknown") && !parent.CancelRequested)
                throw HarnessJson.Conflict("combat_return_unavailable");
            string packet = CombatReturnPacket(parent, session, result);
            SettleOutstandingLease(parent);
            (parent.CombatReturns ??= []).Add(new(session.Id, result.Id, parent.Turns.Count, parent.Steps.Count,
                parent.Resumes.Count, parent.ModelAttempts, parent.RuntimeMilliseconds));
            parent.Turns.Add(packet);
            parent.TurnVersions?.Add(result.Version);
            parent.CombatReturnId = result.Id; parent.Version = result.Version;
            parent.Wait = null; parent.OfferedIds = []; parent.OfferedMemoryIds = null; parent.ContextReadVersion = 0;
            // Restoring an older save can make the parent's later model slots unknown.
            // Receiving a real battle result repairs only this link, not those calls.
            if (parent.Status != "unknown")
            {
                parent.Status = parent.CancelRequested ? "cancelled" : "running";
                parent.Error = "";
            }
            runs.Save(parent);
        }
        else if (parent.CombatReturnId != result.Id) throw HarnessJson.Conflict("combat_return_unavailable");
        await game.ConsumeCombatReturn(parent.CampaignId, ExecutionAuthority(parent)!, ct);
        foreach (var input in session.Inputs)
        {
            var child = runs.Read(parent.CampaignId, input.ActorId, input.RunId);
            if (child is null || child.Status is not ("running" or "waiting")) continue;
            // End this input's hosting, not its already committed effects or unresolved dice.
            // Unknown external calls keep their original unknown outcome.
            child.Status = "cancelled"; child.Error = "combat_session_ended";
            runs.Save(child);
        }
        return true;
    }

    // Why the fight's host had someone yield or both sides stop: the terms the story goes on from.
    private string[]? Reasons(HarnessRun parent, CombatAgentSession session)
    {
        var reasons = session.Inputs.Select(i => runs.Read(parent.CampaignId, i.ActorId, i.RunId)).OfType<HarnessRun>()
            .SelectMany(run => run.Steps).Where(s => s is { Kind: "tool", Status: "done", Outcome.Reply.IsError: false } && s.ToolRequest?.Name is "combat_truce" or "combat_yield")
            .Select(s => s.ToolRequest!.Arguments.TryGetProperty("reason", out var reason) ? reason.GetString() : null).OfType<string>().ToArray();
        return reasons.Length == 0 ? null : reasons;
    }

    private string CombatReturnPacket(HarnessRun parent, CombatAgentSession session, CombatAgentReturn result)
    {
        // Story is frozen in the existing return transaction. No helper or fresh
        // state is needed to replay this handoff, and no per-attack log is injected.
        return HarnessJson.Serialize(new
        {
            combatReturn = new
            {
                result.Id, sessionId = session.Id, result.BattleId, result.Status, result.Version, result.SceneId,
                result.ElapsedSeconds, handedBack = session.Released, result.Actor, units = result.Units ?? [], result.BoardLayout,
                course = result.Log.GroupBy(l => l.Entry.Round).Select(round => new
                {
                    round = round.Key,
                    actions = round.GroupBy(l => new { l.Entry.ActorId, l.Entry.Kind, l.Audience })
                        .Select(actions => new { actions.Key.ActorId, actions.Key.Kind, actions.Key.Audience, count = actions.Count() })
                }),
                ending = result.Log.LastOrDefault(), hostReasons = Reasons(parent, session), story = result.Story ?? []
            },
            notice = "这是打完（或没打成）的战报，不是指令。status=averted：先攻前就了结了，没有打，可能是投降、谈妥、对方离开，也可能是队伍作罢而对方还在原处。handedBack 是队伍接下来要做的事，现在就用平时的工具去办：旅行、休息、交谈。hostReasons 是战斗主持让人投降或让双方停手时的考虑和条件，只有你知道，照它往下演。story 是战斗里说过的话、发现和问答；model_reported_* 是主持自己的备忘，不是已证实的事；audience=private 的只属于本人。不要把战斗再讲一遍；story 最后一段是玩家刚读完的收场，谁倒着、谁在流血、露出了什么都已写过，正文从那之后接着写，没有新的事就一两句收住，把话交给玩家。那一段里已经开出的条件和许诺照原样作数，不换个说法再提一遍，也不改口；玩家说了要做、对方也点了头的事（给倒下的人止血），现在就用工具办掉，不再问一次。谈成了而队伍还没办的事（拿什么换人、替谁办事、几时交赎金），在这一步 memory 里记一条 kind=quest，写明要做什么、换来什么、向谁交代。也不要当作先前被打断的打算还要继续。生命、资源、装备和位置看最新状态；不凭战报重掷、补伤害或发奖励。上面没有的细节才用 combat_history_read。"
        });
    }

    private async Task ScheduleReturnedParent(HarnessRun parent)
    {
        if (parent.CancelRequested || parent.Status != "running" || parent.Steps.Any(s => s.Kind == "model" && s.Status != "done")) return;
        try { await game.ValidateHarnessEmission(parent, "", CancellationToken.None, ExecutionAuthority(parent)); }
        catch (GameException error) when (error.Code is "character_dead" or "game_over")
        {
            // The return/consumed receipts above remain durable. Only further generation stops.
            parent.Status = "failed"; parent.Error = error.Code; runs.Save(parent);
            return;
        }
        Schedule(parent, "");
    }

    private async Task CompleteCombatSession(string campaign, string token, string sessionId, CombatRunAuthority? authority = null)
    {
        var session = await game.ObserveCombatSession(campaign, token, sessionId, CancellationToken.None, authority);
        if (session.ReturnConsumed) return; // a session with no battle returns only once averted (FreezeCombatReturn decides)
        var parent = RequireRun(runs.Read(campaign, session.ParentActorId, session.ParentRunId));
        if (await ReconcileCombatReturn(parent, session, CancellationToken.None)) await ScheduleReturnedParent(parent);
    }

    private void LogCombatContinuation(Exception error)
    {
        if (error is GameException gameError) logger.LogWarning("Combat session continuation retained ({Code})", gameError.Code);
        else logger.LogError("Combat session continuation retained ({ErrorType})", error.GetType().Name);
    }

    // Called after a successful authorized command, outside CampaignStore's gate.
    // It never replaces/replays that command and never runs from GET or startup.
    public async Task<ActionResponse> ObserveCombatCommand(string campaign, string token, Task<ActionResponse> command)
    {
        var response = await command;
        await ObserveCombatCommand(campaign, token);
        return response;
    }

    public async Task<BoardCommandResponse> ObserveCombatCommand(string campaign, string token, Task<BoardCommandResponse> command)
    {
        var response = await command;
        await ObserveCombatCommand(campaign, token);
        return response;
    }

    // The fight goes on while the host writes: a turn that has passed is told beside it, and what the players said is taken up.
    // tellers: whose seat the next telling of a room is filed under, the last to have acted.
    private readonly Dictionary<string, string> tellers = new(StringComparer.Ordinal);
    private async Task ObserveCombatCommand(string campaign, string token)
    {
        try
        {
            await scheduling.WaitAsync();
            try
            {
                campaign = JsonFiles.CampaignId(campaign);
                if (stopping) return;
                if (await game.ReadCombatSession(campaign, token, CancellationToken.None) is { } session)
                {
                    tellers[campaign] = token;
                    Lapse(campaign, await game.ReadTable(campaign, token, CancellationToken.None));
                    if (!CampaignExecuting(campaign)) await CompleteCombatSession(campaign, token, session.Id);
                    await Tell(campaign, token, again: true);
                }
                // A roll given or a turn begun may be what somebody's words were waiting for.
                await NextRound(campaign);
            }
            finally { scheduling.Release(); }
        }
        catch (Exception error) { LogCombatContinuation(error); } // the original committed response remains authoritative
    }

    private async Task AfterExecution(HarnessRun finished, string token)
    {
        using var timeline = CampaignTimeline.Bind(finished.TimelineId, mutation: true);
        await scheduling.WaitAsync();
        try
        {
            string campaign = finished.CampaignId;
            Settle(finished, down: stopping);
            if (stopping) return;
            if (finished.Status == "delegated" && !finished.CancelRequested)
            {
                if (!Deciding(campaign)) await StartDelegatedChild(finished, token, CancellationToken.None);
            }
            else if (finished.CombatSessionId is { } sessionId && !CampaignExecuting(campaign))
                await CompleteCombatSession(campaign, token, sessionId, ExecutionAuthority(finished));
            if (finished.CombatSessionId is not null) await Tell(campaign, tellers.GetValueOrDefault(campaign, token));
            await NextRound(campaign);
            if (!CampaignExecuting(campaign)) await game.AutoSave(campaign, token, runs, CancellationToken.None);
        }
        catch (Exception error) { LogCombatContinuation(error); }
        finally { scheduling.Release(); }
        await Uncrowd();
    }

    // The host has a hand free: the rooms it could not get to are next.
    private async Task Uncrowd()
    {
        await scheduling.WaitAsync();
        try
        {
            var waiting = crowded.ToArray(); crowded.Clear();
            foreach (string campaign in waiting)
                try
                {
                    if (tellers.TryGetValue(campaign, out var teller)) await Tell(campaign, teller);
                    await NextRound(campaign);
                }
                catch (GameException error) { LogCombatContinuation(error); }
        }
        finally { scheduling.Release(); }
    }
}
