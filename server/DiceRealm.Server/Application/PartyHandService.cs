using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    // Judged against what everyone holds now, whatever version the page had read; a repeated request is answered with its receipt.
    public Task<ActionResponse> HandOver(string id, string token, PartyHandRequest request, CancellationToken ct)
    {
        RequestId(request.RequestId);
        return store.Access(id, token, true, c =>
        {
            string fingerprint = JsonFiles.Hash("party.hand:" + JsonSerializer.Serialize(request, JsonFiles.Options));
            if (store.FindReceipt(c, request.RequestId) is { } receipt)
            {
                if (receipt.Fingerprint != fingerprint) throw new GameException("idempotency_conflict", "请求 ID 已用于另一份请求。", 409);
                return Task.FromResult(new ActionResponse(Snapshot(c), receipt.Resolution, true));
            }
            RequireActive(c); CharacterReviews.RequireApproved(c); GameLifecycle.RequireAction(c);
            var scene = Adventure.Current(c); string to = request.To ?? "";
            var before = ActivityRecords.Capture(c);
            var resolution = PartyHand.Settle(c, request);
            c.Version++;
            c.Events.Add(new(Guid.NewGuid().ToString(), c.Version, resolution.Kind, resolution.Summary, "", "system", DateTimeOffset.UtcNow, resolution, c.ActingActorId,
                Origin: new("", "", PartyHand.Kind, request.Operation == "give" ? to : "", c.ActingCharacter.Name, scene.Id, scene.Title,
                    ActivityRecords.Changes(before, c), c.ElapsedSeconds, c.ElapsedSeconds)));
            c.Receipts.Add(new(request.RequestId, fingerprint, resolution, c.ActingActorId));
            return Task.FromResult(new ActionResponse(Snapshot(c), resolution, false));
        }, ct);
    }

    // Whose seat this is, for what players show each other.
    public Task<(string Campaign, string ActorId)> SeatOf(string id, string token, CancellationToken ct) => store.Access(id, token, false, c =>
    {
        RequireActive(c); if (!PartyEngine.HasCharacter(c)) throw new GameException("player_character_required", "入座后才能示意。", 403);
        return Task.FromResult((c.Id, c.ActingActorId));
    }, ct);

    // A finger on the map or a word across the table: everyone's page shows it for a moment, and nothing is kept.
    public async Task<TableSignal> SignalTable(string id, string token, TableSignalRequest request, CancellationToken ct)
    {
        bool ping = request.Kind == "ping" && double.IsFinite(request.X) && double.IsFinite(request.Y) && request.X is >= 0 and <= 1 && request.Y is >= 0 and <= 1 && request.MapId is { Length: > 0 and <= 64 } && request.Word is ("look" or "danger");
        bool call = request.Kind == "call" && request.To is { Length: > 0 and <= 8 } && request.To.All(t => t is { Length: > 0 and <= 64 });
        if (!ping && !call && (request.Kind != "word" || !TableSignals.Words.Contains(request.Word))) throw new GameException("invalid_input", "没有这种示意。", 400);
        (id, string actor) = await SeatOf(id, token, ct);
        return TableSignals.Add(id, new(Guid.NewGuid().ToString(), actor, request.Kind, ping ? request.MapId : null, request.X, request.Y, call ? null : request.Word, DateTimeOffset.UtcNow, call ? request.To : null));
    }
}
