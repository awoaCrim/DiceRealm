using DiceRealm.Server.Application;

namespace DiceRealm.Server.Infrastructure;

// Paints the art catalogs' pending pictures one at a time: scene backdrops first, then NPC portraits.
public sealed class ArtWorker(SceneArtCatalog scenes, NpcPortraitCatalog portraits, IMapImageGenerator generator,
    ILogger<ArtWorker> logger, IConfiguration configuration) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                ArtCatalog catalog = scenes;
                var job = scenes.Claim();
                if (job is null) { catalog = portraits; job = portraits.Claim(); }
                if (job is null) { await Task.Delay(500, stoppingToken); continue; }
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    timeout.CancelAfter(RuntimeSettings.Seconds(configuration, "ImageAi:TimeoutSeconds"));
                    var png = await generator.Generate(job.Request, timeout.Token).WaitAsync(timeout.Token);
                    catalog.Complete(job, png);
                }
                catch (OperationCanceledException)
                {
                    // Going down over it: the catalog finds it unfinished when it opens again.
                    if (stoppingToken.IsCancellationRequested) return;
                    catalog.Fail(job, "art_unconfirmed", unknown: true);
                }
                catch (ProviderQuotaException) { catalog.Fail(job, "image_quota_exceeded"); }
                catch (ImageGenerationException ex)
                {
                    logger.LogWarning("Art refused ({Code}), art {ArtId}: {Detail}", ex.Code, job.Id, ex.Detail);
                    catalog.Fail(job, ex.Code);
                }
                catch (NotSupportedException) { catalog.Fail(job, "art_provider_unsupported"); }
                catch (Exception ex)
                {
                    logger.LogWarning("Art generation unconfirmed ({ErrorType}), art {ArtId}", ex.GetType().Name, job.Id);
                    catalog.Fail(job, "art_unconfirmed", unknown: true);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogError("Art queue iteration failed ({ErrorType})", ex.GetType().Name);
                // Only wait for storage recovery. A generating/unknown task is never reclaimed.
                try { await Task.Delay(1000, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            }
        }
    }
}
