using System.Collections.Concurrent;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Infrastructure;

// Reads the ground of each battle map once, in the background, before anyone fights on it. A map that cannot be read is open
// ground, as it is until the answer comes.
public sealed class MapSurveyor(MapCatalog catalog, IHarnessModel model, ILogger<MapSurveyor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
            try
            {
                if (!catalog.Unsurveyed.TryDequeue(out var map)) { await Task.Delay(500, stoppingToken); continue; }
                bool read = false;
                try { read = await Survey(map.CampaignId, map.Map, stoppingToken); }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning("Battle map {MapId} not surveyed ({ErrorType})", map.Map.Id, (ex as HarnessModelNotSentException)?.Code ?? ex.GetType().Name); }
                if (read) { missed.Remove(map.Map.ContentHash); continue; }
                // The model may be away: asked again after a minute, then ever longer. One that cannot read it is not asked for good.
                int times = missed[map.Map.ContentHash] = missed.GetValueOrDefault(map.Map.ContentHash) + 1;
                if (times < Tries) _ = Later(map, TimeSpan.FromMinutes(1 << (2 * (times - 1))), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogWarning("Battle map not surveyed ({ErrorType})", ex.GetType().Name); }
    }

    private const int Tries = 4;
    private readonly Dictionary<string, int> missed = [];
    private async Task Later((string CampaignId, MapAssetView Map) map, TimeSpan wait, CancellationToken stop)
    {
        try { await Task.Delay(wait, stop); catalog.WantTerrain(map.CampaignId, map.Map); }
        catch (OperationCanceledException) { }
    }

    public async Task<bool> Survey(string campaignId, MapAssetView map, CancellationToken stop)
    {
        if (catalog.Terrain(map) is not null) return true;
        var asked = model.Capture();
        if (!asked.Enabled) return false;
        var layout = BoardCombat.Layout(map);
        var image = new HarnessImage("image/jpeg", Convert.ToBase64String(BoardRenderer.Gridded(catalog.Pixels(map), layout)));
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop); timeout.CancelAfter(TimeSpan.FromMinutes(4));
            var reply = await asked.Complete(new("你替桌面角色扮演游戏看战斗地图，只按要求输出 JSON。",
                [new("user", MapTerrain.Request(layout.Width, layout.Height)) { Images = [image] }], [], 16000) { Thinking = "low" }, campaignId, timeout.Token);
            if (MapTerrain.Read(reply.Text, layout) is { } terrain) { catalog.SaveTerrain(map, terrain); CampaignChanges.Signal(campaignId); return true; }
        }
        logger.LogWarning("Battle map {MapId} not surveyed: no usable answer", map.Id);
        return false;
    }
}
