using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    public Task<ActionResponse> RevokeSeat(string id, string token, RevokeSeatRequest request, CancellationToken ct) =>
        HostCommand(id, token, request.RequestId, request.ExpectedVersion, "party.revoke", request, c =>
        {
            if (CombatEngine.InCombat(c)) throw new GameException("party_unavailable", "请先结束战斗再撤销席位；队长不能替其他成员消耗回合。", 409);
            var seat = c.PartyMembers.FirstOrDefault(m => m.Id == request.ActorId && !m.Revoked)
                ?? throw new GameException("invalid_seat", "无法撤销此席位。", 409);
            seat.Revoked = true;
            return new("resolved", "party.revoke", "已撤销 " + seat.Character.Name + " 的访问权限。角色和审计记录保留，不能靠重复加入生成额外物品。", null, ["revoked:" + seat.Id]);
        }, ct, allowArchived: true);

    public Task<ActionResponse> ResolveRuling(string id, string token, ResolveRulingRequest request, CancellationToken ct) =>
        HostCommand(id, token, request.RequestId, request.ExpectedVersion, "ruling.resolve", request, c => ResolveBoardRuling(c, request), ct);

    private Task<ActionResponse> HostCommand<T>(string id, string token, string requestId, int version, string kind, T request,
        Func<Campaign, Resolution> execute, CancellationToken ct, bool allowArchived = false, string reviewActorId = "", bool hostOnly = false,
        Func<Campaign, string>? authorizedFingerprint = null, Func<Campaign, Task>? before = null)
    {
        RequestId(requestId);
        if (version < 1) throw new GameException("invalid_input", "需要 expectedVersion。", 400);
        return store.Access(id, token, true, async c =>
        {
            PartyEngine.RequireHost(c);
            string fingerprint = authorizedFingerprint?.Invoke(c) ?? JsonFiles.Hash(kind + ":" + JsonSerializer.Serialize(request, JsonFiles.Options));
            var receipt = store.FindReceipt(c, requestId);
            if (receipt is not null)
            {
                if (receipt.Fingerprint != fingerprint) throw new GameException("idempotency_conflict", "请求 ID 已用于另一份请求。", 409);
                return new ActionResponse(Snapshot(c), receipt.Resolution, true);
            }
            if (c.Version != version) throw new GameException("stale_version", "状态已更新，请刷新后重新选择。", 409);
            if (!allowArchived) RequireActive(c);
            if (before is not null) await before(c);
            var resolution = ExperienceAwards.Settle(c, execute(c));
            c.Version++;
            c.Events.Add(new(Guid.NewGuid().ToString(), c.Version, resolution.Kind, resolution.Summary, "", "system", DateTimeOffset.UtcNow, resolution, c.ActingActorId, ReviewActorId: reviewActorId, HostOnly: hostOnly));
            c.Receipts.Add(new(requestId, fingerprint, resolution, c.ActingActorId));
            return new ActionResponse(Snapshot(c), resolution, false);
        }, ct);
    }
    private static void RequestId(string value)
    {
        if (!Guid.TryParseExact(value, "D", out _)) throw new GameException("invalid_input", "需要合法的 requestId。", 400);
    }
}
