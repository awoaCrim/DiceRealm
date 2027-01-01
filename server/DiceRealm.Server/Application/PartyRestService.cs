using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    public Task<PartyRestView> ReadPartyRest(string id, string token, CancellationToken ct) =>
        store.Access(id, token, false, c => Task.FromResult(PartyRest.View(c)), ct);

    public Task<ActionResponse> RestParty(string id, string token, PartyRestRequest request, CancellationToken ct) =>
        HostCommand(id, token, request.RequestId, request.ExpectedVersion, "party.rest", request,
            c => PartyRest.Apply(c, request.Kind, rules), ct);

    // The host moves the whole party along a known route; the engine walks it and sets everyone down.
    public Task<ActionResponse> TravelParty(string id, string token, PartyTravelRequest request, CancellationToken ct) =>
        HostCommand(id, token, request.RequestId, request.ExpectedVersion, "party.travel", request, c =>
        {
            if (!ContentRuntime.Ready(c)) throw new GameException("content_required", "请先导入并启用剧本与提示词包。", 409);
            if (c.Opening is { PublicSequence: 0 }) throw new GameException("opening_required", "请先完成入场开场，再离开初始地点。", 409);
            if (CombatEngine.InCombat(c)) throw new GameException("travel_unavailable", "请先结束战斗。", 409);
            ContextualRolls.RequireNoPending(c);
            if (PartyEngine.TravelBlock(c) is { Length: > 0 } block) throw new GameException("travel_unavailable", block, 409);
            return MoveParty(c, request.Target);
        }, ct, before: ClearToLeave);

    // How long the table waits before the others may agree to go on without somebody; the host need not wait.
    public static readonly TimeSpan SkipAfter = TimeSpan.FromMinutes(2);
    // What stands between a seat's wish to go on and going on: whether it is the host's, what the one waited for owes, and who else is at the table.
    internal sealed record SkipCall(bool Host, string Voter, AdventureSeat? Wait, string[] Table, ActionResponse? Settled, CampaignSnapshot Now);
    internal Task<SkipCall> ReadSkip(string id, string token, PartySkipRequest request, CancellationToken ct)
    {
        RequestId(request.RequestId);
        return store.Access(id, token, false, c =>
        {
            RequireActive(c);
            if (!PartyEngine.IsHost(c) && !PartyEngine.HasCharacter(c)) throw new GameException("player_character_required", "入座后才能表态。", 403);
            var settled = store.FindReceipt(c, request.RequestId) is { } receipt ? new ActionResponse(Snapshot(c), receipt.Resolution, true) : null;
            return Task.FromResult(new SkipCall(PartyEngine.IsHost(c), c.ActingActorId, Waits(c).Seats.FirstOrDefault(s => s.ActorId == request.ActorId),
                [.. PartyEngine.Characters(c).Select(p => p.Id).Where(p => p != request.ActorId && (p == c.ActingActorId || SeatPresence.Online(c.Id, p)))], settled, Snapshot(c)));
        }, ct);
    }

    // The table moves on past a player who does not answer: whatever it waits on them for is settled the plain way
    // (the fight's safe course, the roll thrown, the party's proposal agreed to, their own open choice dropped).
    // agreed: the others have voted for it (HarnessRunService.SkipPlayer); without that it is the host's to say.
    public Task<ActionResponse> SkipPlayer(string id, string token, PartySkipRequest request, bool asked, bool agreed, CancellationToken ct)
    {
        RequestId(request.RequestId);
        return store.Access(id, token, true, async c =>
        {
            if (!agreed) PartyEngine.RequireHost(c);
            string fingerprint = JsonFiles.Hash("party.skip:" + JsonSerializer.Serialize(request, JsonFiles.Options));
            if (store.FindReceipt(c, request.RequestId) is { } receipt)
            {
                if (receipt.Fingerprint != fingerprint) throw new GameException("idempotency_conflict", "请求 ID 已用于另一份请求。", 409);
                return new ActionResponse(Snapshot(c), receipt.Resolution, true);
            }
            RequireActive(c);
            if (PartyEngine.Characters(c).All(p => p.Id != request.ActorId)) throw new GameException("invalid_seat", "队伍里没有这名队员。", 409);
            string host = c.ActingActorId; Resolution result;
            try
            {
                c.ActingActorId = request.ActorId; c.SkippedBy = agreed ? "同伴" : "主持";
                if (StandardCombatEngine.Choices(c).FirstOrDefault(a => a.Kind == "combat.cover" && a.Target == request.ActorId) is not null)
                    result = await ExecuteAction(c, new(request.RequestId, c.Version, "combat.cover", request.ActorId), new("combat.cover", request.ActorId), true, []);
                else if (c.PendingRolls.LastOrDefault(r => r.ActorId == request.ActorId && r.Status == "pending" && !r.Confirmed) is { } roll)
                    result = await RespondToRollCore(c, new(request.RequestId, c.Version, roll.Id, "roll"));
                else if (c.PendingIntents.FirstOrDefault(i => i.Status == "pending" && i.ActorId != request.ActorId && i.Consent?.Any(v => v.ActorId == request.ActorId && v.Answer == "") == true) is { } ask)
                    result = await AnswerAsk(c, new(request.RequestId, ask.Id, true));
                else if (ActionUnderstanding.Current(c) is { } own) result = await RespondToIntentCore(c, new(request.RequestId, c.Version, own.Id, "cancel"));
                else if (asked) result = new("recorded", "party.skip", "不等" + PartyEngine.CharacterFor(c, request.ActorId).Name + "回答了。", null, []);
                else throw new GameException("nothing_to_skip", "现在没有在等这名队员。", 409);
            }
            finally { c.ActingActorId = host; c.SkippedBy = null; }
            c.Receipts.Add(new(request.RequestId, fingerprint, result, c.ActingActorId));
            return new ActionResponse(Snapshot(c), result, false);
        }, ct);
    }

    private Resolution MoveParty(Campaign c, string target)
    {
        var resolution = Resolve(c, new Intent("travel", target));
        ForgetShortRest(c);
        return resolution;
    }
    private static void ForgetShortRest(Campaign c)
    {
        foreach (var (actor, ch) in PartyEngine.Characters(c).ToArray())
            PartyEngine.SetCharacter(c, actor, ch with { ShortRestDiceAvailable = false,
                PlayState = ch.PlayState is null ? null : ch.PlayState with { PreparationOpen = false } });
    }

    // A captive party goes where its captors take it; nobody asks it, and the way they went is no road it knows afterwards.
    // Captors march nobody armed, leave the dead lying, and those who come along (the encounter waiting here) are there with it.
    private async Task<Resolution> TakeParty(Campaign c, HarnessPartyTakenArgs args)
    {
        if (CombatEngine.InCombat(c)) throw Untaken("请先结束战斗。");
        if (string.IsNullOrWhiteSpace(args.Reason) || args.Reason.Length > 300) throw Untaken("写明谁押着他们、为什么走。");
        if (!PartyConditions.Captive(c)) throw Untaken("队里还有人行动自由，押不走全队：先动手，或先把他们制住。");
        if (PartyEngine.Characters(c).Any(p => ExplorationDying.Dying(p.Character))) throw Untaken("有人还在濒死，先给他止血。");
        if (args.SceneId == c.SceneId || c.Adventure!.Scenes.All(s => s.Id != args.SceneId) && !WorldRoutes.PublicPlace(c, args.SceneId)) throw Untaken("sceneId 填剧本正文里列出的另一个地点。");
        if (args.Seconds is < 1 or > 604800) throw Untaken("seconds 写一路走多久，1 到 604800 秒。");
        var escort = args.Escorted ? ContentRuntime.AvailableEncounter(c) : null;
        if (args.Escorted && (escort is null || ContentRuntime.WrittenHere(c).All(e => e.Id != escort.Id))) throw Untaken("这里没有剧本写定的敌人可以跟去：escorted 填 false。");
        await ClearToLeave(c);
        string from = c.SceneId;
        var seized = PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).Select(p => PartyGear.Take(c, p.Id, "押送的人")).Where(line => line.Length > 0).ToArray();
        if (escort is not null) EncounterMove.Set(c, escort.Id, args.SceneId);
        var led = Journeys.Led(c, args.SceneId, args.Seconds);
        PlaceArrivingParty(c, from);
        if (escort is not null) ShowPieces(c, escort.Enemies.Select(e => (new BoardSource("enemy", e.Id, escort.Id), NpcNames.InstanceName(c, escort, e))));
        PrepareEncounterMap(c);
        ForgetShortRest(c);
        return seized.Length == 0 ? led : led with { Summary = string.Join("；", seized) + "。" + led.Summary };
    }
    private static GameException Untaken(string message) => new("invalid_party_taken", message + "没有移动任何人。");
}
