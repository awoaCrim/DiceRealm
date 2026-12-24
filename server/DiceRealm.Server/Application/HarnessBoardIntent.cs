using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    private Resolution ExecuteConfirmedBoard(Campaign c, PendingIntent intent, BoardCommandRequest frozen, string requestId)
    {
        // The caller has checked this actor's saved intent/version and exact offered option ID.
        // The player cannot supply new coordinates, source IDs or a replacement map version.
        var map = BoardMap(c, frozen.MapId, publicOnly: true);
        if (!map.CurrentScene) throw new GameException("board_scene_mismatch", "当前场景已变化，请放弃旧位置提议。", 409);
        var (result, combatResult) = ExecuteBoardCommand(c, map, frozen with { RequestId = requestId, ExpectedVersion = c.Version }, narrator: true,
            namingVersion: intent.NpcNamingVersion);
        var resolution = combatResult is not null ? combatResult with { IntentId = intent.Id } : new Resolution(
            result.Status == "pending" ? "needs_adjudication" : "resolved", "board." + frozen.Operation, result.Notice, null, [], result.RulingId, IntentId: intent.Id);
        RecordIntent(c, intent, resolution, resolution.Kind);
        ActionUnderstanding.Complete(c, resolution, IntentOrigin(c, intent));
        return resolution;
    }
}
