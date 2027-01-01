using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    public Task<ActionResponse> RespondToRuling(string id, string token, ResolveRulingRequest request, CancellationToken ct) =>
        HostCommand(id, token, request.RequestId, request.ExpectedVersion, "ruling.respond", request,
            c => ResolveBoardRuling(c, request, requestRoll: true), ct);

    public Task<ActionResponse> RespondToRoll(string id, string token, RollResponseRequest request, CancellationToken ct)
    {
        RequestId(request.RequestId);
        if (request.ExpectedVersion < 1 || !Guid.TryParseExact(request.RollId, "D", out _) || request.Decision is not ("roll" or "cancel") ||
            request.Use is { Length: > 4 } || request.Use is { Length: > 0 } && request.Decision == "cancel")
            throw new GameException("invalid_roll_response", "需要投掷请求编号、当前版本及 roll/cancel。 ");
        return store.Access(id, token, true, async c =>
        {
            string fingerprint = JsonFiles.Hash("rolls.respond:" + JsonSerializer.Serialize(request, JsonFiles.Options));
            var receipt = store.FindReceipt(c, request.RequestId);
            if (receipt is not null)
            {
                if (receipt.Fingerprint != fingerprint) throw new GameException("idempotency_conflict", "请求 ID 已用于另一份请求。", 409);
                return new ActionResponse(Snapshot(c), ActionUnderstanding.ForViewer(c, receipt.Resolution), true);
            }
            var answered = c.PendingRolls.FirstOrDefault(r => r.Id == request.RollId);
            if (answered is not null && FateOpen(c)) throw new GameException("roll_held", FateWait + "。", 409);
            bool standing = answered is not null && ContextualRolls.Standing(answered); int before = c.Version;
            var result = await RespondToRollCore(c, request);
            // A standing roll settles only its own roller: the party's consent to a fight it interrupts stays current.
            if (standing) foreach (var other in c.PendingRolls.Where(r => r != answered && r.Status == "pending" && r.Version == before)) other.Version = c.Version;
            c.Receipts.Add(new(request.RequestId, fingerprint, result, c.ActingActorId));
            return new ActionResponse(Snapshot(c), ActionUnderstanding.ForViewer(c, result), false);
        }, ct);
    }

    // The whole party is down, and the host at work on the turns that brought it down decides whether the foes stop there
    // (combat_truce). The next death save would let the foes go on, so it waits for that; nothing else in a fight does.
    private bool FateOpen(Campaign c) => StandardCombatEngine.PartyFallen(c) && CombatAgentSessions.Current(c) is { Phase: "active" } session &&
        session.Inputs.Any(i => i.Command is not null && historyRuns.Read(c.Id, i.ActorId, i.RunId) is { Status: "running", CancelRequested: false });
    private const string FateWait = "主持正在决定对面会怎么处置你们";
    private PendingRollView? RollView(Campaign c) => ContextualRolls.View(c) is not { } view ? null
        : view.Available && FateOpen(c) ? view with { Available = false, Reason = FateWait, Held = true } : view;

    private async Task<Resolution> RespondToRollCore(Campaign c, RollResponseRequest request, string? brokenOff = null)
    {
        if (c.Version != request.ExpectedVersion) throw new GameException("stale_version", "状态已更新，请同步后查看待投掷请求。", 409);
        var roll = c.PendingRolls.FirstOrDefault(r => r.Id == request.RollId && r.ActorId == c.ActingActorId && r.Status == "pending")
            ?? throw new GameException("roll_unavailable", "该投掷不属于当前席位，或已处理。", 409);
        string linkedIntentId = roll.GroupId == "" ? roll.IntentId : c.PendingRolls.FirstOrDefault(r => r.Id == roll.GroupId)?.IntentId ?? "";
        Resolution result;
        // A fight handed to the battle host has begun: everyone rolls initiative, no one backs out of it.
        if (request.Decision == "cancel" && roll.GroupId != "" && ContextualRolls.InContext(c, roll) &&
            CombatAgentSessions.Current(c)?.Inputs.Any(i => i.IntentId == linkedIntentId) == true)
            throw new GameException("initiative_required", "战斗已经打响，先攻不能放弃。", 409);
        // What comes at somebody is not called off by them: a save is rolled. One the story has left behind can still be put away.
        if (request.Decision == "cancel" && roll.SceneCheck?.CheckType == "save" && ContextualRolls.InContext(c, roll))
            throw new GameException("save_required", "豁免不能放弃，请投掷。", 409);
        if (request.Decision == "cancel")
        {
            foreach (var member in c.PendingRolls.Where(r => r.Id == roll.Id || roll.GroupId != "" && r.GroupId == roll.GroupId))
                member.Status = "cancelled";
            if (roll.Ruling is { } cancelled)
            {
                int index = c.PendingRulings.FindIndex(r => r.Id == cancelled.RulingId && r.Status == "awaiting_roll");
                if (index >= 0) c.PendingRulings[index] = c.PendingRulings[index] with { Status = "pending", Outcome = "", ResolvedBy = "", ResolvedAt = null, PrivateText = "" };
            }
            result = new("cancelled", "roll.cancel", "已放弃本次投掷。未产生骰点、消耗或成功/失败结果。", null, [], roll.Ruling?.RulingId ?? "", RollId: roll.GroupId == "" ? roll.Id : roll.GroupId, IntentId: linkedIntentId,
                // What the table reads: who let which roll go, or what broke it off.
                Outcome: c.ActingCharacter.Name + (brokenOff is null ? "放弃了" + Asked(roll) : "的" + Asked(roll) + "没掷：" + brokenOff) + "。");
            foreach (var member in c.PendingRolls.Where(r => r.Id == roll.Id || roll.GroupId != "" && r.GroupId == roll.GroupId)) member.Result = result with { RollId = member.Id };
            c.Version++;
            AddRollEvent(c, result);
            ActionUnderstanding.Complete(c, result);
        }
        else
        {
            RequireActive(c);
            CharacterReviews.RequireApproved(c);
            GameLifecycle.RequireAction(c);
            if (!ContextualRolls.InContext(c, roll)) throw new GameException("roll_context_changed", "投掷上下文已变化，请放弃旧请求并重新选择。", 409);
            // What the roller spends on it, checked against what is on offer now (a Luck Point is spent before the dice).
            // The roll that makes the seat's d20 takes it from the campaign (RollAids.Take).
            if (request.Use is { Length: > 0 } use) RollAids.Begin(c, c.ActingActorId, use, RollAids.ForRoll(c, roll));
            c.RollUse = request.Use ?? [];
            try
            {
                if (roll.GroupId != "")
                {
                    if (roll.Confirmed && ContextualRolls.AwaitingTeammates(c, roll))
                        throw new GameException("roll_already_confirmed", "你已确认此遭遇，正在等待其他队员。", 409);
                    roll.Confirmed = true;
                    var group = c.PendingRolls.Where(r => r.GroupId == roll.GroupId && r.Status == "pending").ToArray();
                    if (ContextualRolls.AwaitingTeammates(c, roll))
                    {
                        result = new("awaiting_roll", "roll.ready", "已确认，等待其他队员。尚未掷先攻或开始战斗。", null, [], RollId: roll.Id);
                        c.Version++;
                        foreach (var member in group) member.Version = c.Version;
                        AddRollEvent(c, result);
                    }
                    else
                    {
                        var leader = group.Single(r => r.Id == roll.GroupId);
                        string actor = c.ActingActorId;
                        try
                        {
                            c.ActingActorId = leader.ActorId;
                            if (!Adventure.Choices(c).Any(a => a.Kind == leader.Intent!.Kind && a.Target == leader.Intent.Target))
                                throw new GameException("roll_context_changed", "原遭遇已不可用，请放弃后重新选择。", 409);
                            // Thrown is thrown: the turns that follow may ask the same players for their next roll.
                            foreach (var member in group) member.Status = "resolved";
                            result = await ExecuteAction(c, leader.Action!, leader.Intent, true, leader.PromptCalls.ToList(), leader.Id, leader.IntentId,
                                namingVersion: leader.NpcNamingVersion, useCurrentBoardMap: leader.UseCurrentBoardMap);
                        }
                        finally { c.ActingActorId = actor; }
                        foreach (var member in group) member.Result = result;
                    }
                }
                else if (roll.SceneCheck is not null)
                {
                    var scene = Adventure.Current(c); long started = c.ElapsedSeconds;
                    result = ExperienceAwards.Settle(c, CompleteSceneCheck(c, roll));
                    c.Version++;
                    // A teammate's share of a hazard is its own story entry: who rolled what.
                    AddRollEvent(c, result, roll.IntentId != "" ? null : new ActionOrigin("", roll.Label, "check.party", "", c.ActingCharacter.Name,
                        scene.Id, scene.Title, [], started, c.ElapsedSeconds));
                    roll.Result = result;
                    ActionUnderstanding.Complete(c, result);
                    // With an AI DM the fall is told first; its narration asks for the death save. A teammate's roll has no narration to wait for.
                    if (c.Harness is null || roll.IntentId == "") await PrepareExplorationDeathSaves(c);
                }
                else if (roll.Ruling is not null)
                {
                    // The DM already authorized the immutable specification. The original actor alone
                    // consents to execute it; attribution still names the DM, not a forged player role.
                    result = ExperienceAwards.Settle(c, rulings.CompleteRoll(c, roll) with { RollId = roll.Id });
                    c.Version++;
                    AddRollEvent(c, result);
                    roll.Result = result;
                }
                else
                {
                    var intent = roll.Intent ?? throw new InvalidOperationException("Missing roll intent.");
                    if (!Adventure.Choices(c).Any(a => a.Kind == intent.Kind && a.Target == intent.Target))
                        throw new GameException("roll_context_changed", "原行动已不可用，请放弃后重新选择。", 409);
                    bool systemAction = CombatEngine.Kinds.Contains(intent.Kind) || CharacterEngine.Kinds.Contains(intent.Kind) || GrowthEngine.Kinds.Contains(intent.Kind);
                    roll.Status = "resolved";
                    result = await ExecuteAction(c, roll.Action!, intent, systemAction, roll.PromptCalls.ToList(), roll.Id, roll.IntentId,
                        namingVersion: roll.NpcNamingVersion, useCurrentBoardMap: roll.UseCurrentBoardMap);
                }
            }
            finally { c.RollUse = []; }
            if (roll.GroupId == "") roll.Status = "resolved";
            // The host that offered this save tells it first, and its narration asks for the next one; nothing may come between.
            if (roll.Intent?.Kind == "character.death_save" && (c.Harness is null || roll.IntentId == "")) await PrepareExplorationDeathSaves(c);
        }
        return result;
    }

    // A teammate's share of a check is rolled for them when their seat is empty, as a DM rolls for a player who stepped away.
    private Task RollForTheAbsent(Campaign c) => SettleOthers(c, roll => roll.JoinsRollId is not null && SeatPresence.Known(c.Id, roll.ActorId) == false);
    // A fight opens on where everybody stands: a share of a check not rolled yet is rolled now, and what a teammate was still
    // about to do on their own is broken off. Whoever lies dying makes the next death save on their turn in it.
    private Task ClearForBattle(Campaign c)
    {
        if (CombatEngine.InCombat(c)) return Task.CompletedTask;
        foreach (var roll in c.PendingRolls.Where(r => r.Status == "pending" && r.Intent?.Kind == "character.death_save"))
        {
            roll.Status = "cancelled";
            roll.Result = new("cancelled", "roll.cancel", "打起来了，这次死亡豁免到自己的回合再掷。", null, [], RollId: roll.Id, IntentId: roll.IntentId);
        }
        return SettleOthers(c, roll => roll.GroupId == "", "打起来了");
    }
    // The party leaves together: whatever somebody was about to try where they stood is broken off, a share of a check is rolled there.
    private Task ClearToLeave(Campaign c) => SettleOthers(c, roll => roll.GroupId == "" && roll.Intent?.Kind != "character.death_save", "队伍动身了");
    private static string Asked(PendingRoll roll) => roll.SceneCheck is { } check && RuleNames.Name(check.Skill is { Length: > 0 } skill ? skill : check.Ability) is var name ? name + (check.CheckType == "save" ? "豁免" : "检定") : "这次投掷";
    private async Task SettleOthers(Campaign c, Func<PendingRoll, bool> which, string? brokenOff = null)
    {
        string acting = c.ActingActorId;
        foreach (var roll in c.PendingRolls.Where(r => r.Status == "pending" && r.ActorId != acting && which(r)).ToArray())
        {
            int before = c.Version;
            try { c.ActingActorId = roll.ActorId; await RespondToRollCore(c, new(Guid.NewGuid().ToString(), c.Version, roll.Id, ContextualRolls.Standing(roll) ? "roll" : "cancel"), brokenOff); }
            finally { c.ActingActorId = acting; }
            foreach (var other in c.PendingRolls.Where(r => r.Status == "pending" && r.Version == before)) other.Version = c.Version;
        }
    }

    private async Task<PendingRoll?> PrepareAutomaticDeathSave(Campaign c)
    {
        if (c.Combat is not { Status: "active", Standard.Wait: { Kind: "death" } wait } ||
            c.PendingRolls.Any(r => r.ActorId == wait.ActorId && r.Status == "pending")) return null;
        const string kind = "combat.death_save";
        string requestId = new Guid(Convert.FromHexString(JsonFiles.Hash("death-save:" + c.Combat.Id + ":" + c.Combat.Standard.TurnSerial + ":" + wait.ActorId))[..16]).ToString();
        if (c.PendingRolls.Any(r => r.ActorId == wait.ActorId && r.Intent?.Kind == kind && r.Action?.RequestId == requestId)) return null;
        string actor = c.ActingActorId;
        try
        {
            c.ActingActorId = wait.ActorId;
            var result = await PrepareAction(c, new ActionRequest(requestId, c.Version, kind), new(kind, ""), true, true, []);
            return c.PendingRolls.Single(r => r.Id == result.RollId);
        }
        finally { c.ActingActorId = actor; }
    }

    // Outside a fight: each dying party member without a pending roll is asked for the next death save.
    private async Task PrepareExplorationDeathSaves(Campaign c)
    {
        if (CombatEngine.InCombat(c)) return;
        string actor = c.ActingActorId;
        try
        {
            foreach (var (id, ch) in PartyEngine.Characters(c).ToArray())
            {
                if (!ExplorationDying.Dying(ch) || c.PendingRolls.Any(r => r.ActorId == id && r.Status == "pending")) continue;
                c.ActingActorId = id; var saves = ch.Dying!;
                string requestId = new Guid(Convert.FromHexString(JsonFiles.Hash($"explore-death:{c.Id}:{id}:{c.ElapsedSeconds}:{saves.Successes}:{saves.Failures}"))[..16]).ToString();
                await PrepareAction(c, new ActionRequest(requestId, c.Version, "character.death_save"), new("character.death_save", ""), true, true, []);
            }
        }
        finally { c.ActingActorId = actor; }
    }

    private static void AddRollEvent(Campaign c, Resolution result, ActionOrigin? origin = null) => c.Events.Add(new(Guid.NewGuid().ToString(), c.Version,
        result.Kind, result.Summary, "", "system", DateTimeOffset.UtcNow, result, c.ActingActorId, Origin: origin));
}
