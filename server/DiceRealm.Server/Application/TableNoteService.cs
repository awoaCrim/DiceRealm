using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    // Judged against the board as it is, whatever version the page had read. It is no part of the story: nothing is told of it, and
    // the host's round goes on beside it.
    public Task<ActionResponse> WriteNote(string id, string token, TableNoteRequest request, CancellationToken ct)
    {
        RequestId(request.RequestId);
        return store.Access(id, token, true, c =>
        {
            string fingerprint = JsonFiles.Hash("party.note:" + JsonSerializer.Serialize(request, JsonFiles.Options));
            if (store.FindReceipt(c, request.RequestId) is { } receipt)
            {
                if (receipt.Fingerprint != fingerprint) throw new GameException("idempotency_conflict", "请求 ID 已用于另一份请求。", 409);
                return Task.FromResult(new ActionResponse(Snapshot(c), receipt.Resolution, true));
            }
            RequireActive(c); if (!PartyEngine.IsHost(c)) PartyEngine.RequireCharacter(c);
            if (request.MapId is { Length: > 0 } map) mapCatalog.Get(c.Id, map, host: false);
            var resolution = TableNotes.Settle(c, request);
            c.Version++; c.StateOnlyVersions.Add(c.Version);
            c.Receipts.Add(new(request.RequestId, fingerprint, resolution, c.ActingActorId));
            return Task.FromResult(new ActionResponse(Snapshot(c), resolution, false));
        }, ct);
    }

    // The host's own: a letter or a map into somebody's hands. Whoever alone got it is told so alone.
    private Resolution HandOut(Campaign c, HandoutHarnessArgs args)
    {
        string? map = args.MapId is { Length: > 0 } asked ? mapCatalog.Get(c.Id, asked, host: false).Id : null;
        var note = TableNotes.Give(c, args.Title, args.Text, args.To, map);
        return new("resolved", "party.handout", note.To is null ? $"「{note.Title}」收进了手记。" : string.Join("、", note.To.Select(a => PartyEngine.CharacterFor(c, a).Name)) + "收下了一样东西，写在手记里。", null, ["note:" + note.Id]);
    }
    // Goods by their names in the text: what the catalogue knows goes under its id.
    private static Resolution StockStore(Campaign c, PartyStoreRequest request, Func<string, string, string> catalog) =>
        StoryStores.Set(c, request with { Items = request.Items?.Select(i => i is null ? i! : i with { ItemId = catalog(i.ItemId ?? "", i.Name) }).ToArray() });
}
public sealed record HandoutHarnessArgs(string Title, string Text = "", string[]? To = null, string MapId = "");
