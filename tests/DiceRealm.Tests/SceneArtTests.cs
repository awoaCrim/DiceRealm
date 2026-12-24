using System.Collections.Concurrent;
using System.Net;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Tests;

internal static class SceneArtTests
{
    private sealed class Images : IMapImageGenerator
    {
        public bool Enabled => true;
        public string CacheIdentity => "scene-art-test-v1";
        public ConcurrentQueue<string> Prompts { get; } = new();
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<byte[]> Generate(MapGenerationJob job, CancellationToken ct) => throw new Exception("Scene art must not be a map job");
        public async Task<byte[]> Generate(ImageGenerationRequest image, CancellationToken ct)
        {
            Check.Equal(SceneArt.Width, image.Width); Check.Equal(SceneArt.Height, image.Height);
            Prompts.Enqueue(image.Prompt);
            await Gate.Task.WaitAsync(ct);
            return SharedBoardTests.MapPng(1536, 1024);
        }
    }

    // Reaching a place queues it and its neighbours without waiting; the finished picture appears in the
    // snapshot, is served only to the room, and a second room on the same module reuses it.
    public static async Task QueuedSharedAndServed()
    {
        var images = new Images(); string root;
        await using (var host = await Host.Start(images: images))
        {
            root = host.Root;
            var first = await host.Create(); var s = first.Snapshot;
            Check.True(s.SceneArt is null); // Nothing waits for the painter.
            await AssetTests.Until(() => Task.FromResult(images.Prompts.Count > 0));
            Check.True(images.Prompts.All(p => p.Contains("No foreground characters") && p.Contains("\"place\"")));
            images.Gate.SetResult();
            await AssetTests.Until(async () => (await host.Get(s.Id))!.SceneArt is not null);
            var art = (await host.Get(s.Id))!.SceneArt!;
            Check.Equal(1536, art.Width);
            var route = $"/api/v1/campaigns/{s.Id}/scene-art/{art.Id}?contentHash={art.ContentHash}";
            var bytes = await host.Http.GetByteArrayAsync(route);
            Check.True(AssetTests.ServedMap(bytes));
            Check.Equal(HttpStatusCode.NotFound, (await host.Http.GetAsync($"/api/v1/campaigns/{s.Id}/scene-art/{art.Id}?contentHash={JsonFiles.Hash("other")}")).StatusCode);
            await AssetTests.Until(() => Task.FromResult(Directory.GetFiles(Path.Combine(root, "scene-art")).All(f => File.ReadAllText(f).Contains("\"ready\""))));
            var before = images.Prompts.Count;
            var second = await host.Create("Second");
            Check.Equal(art.Id, second.Snapshot.SceneArt?.Id);
            await Task.Delay(700); Check.Equal(before, images.Prompts.Count);
            host.Http.DefaultRequestHeaders.Authorization = null;
            Check.Equal(HttpStatusCode.Unauthorized, (await host.Http.GetAsync(route)).StatusCode);
        }
        await using var restarted = await Host.Start(root, images: images);
        Check.Equal(0, Directory.GetFiles(Path.Combine(root, "scene-art")).Count(f => File.ReadAllText(f).Contains("\"pending\"")));
    }
}
