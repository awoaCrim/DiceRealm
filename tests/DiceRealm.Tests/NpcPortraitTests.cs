using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Tests;

internal static class NpcPortraitTests
{
    private sealed class Images : IMapImageGenerator
    {
        public bool Enabled => true;
        public string CacheIdentity => "npc-portrait-test-v1";
        public ConcurrentQueue<string> Portraits { get; } = new();
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<byte[]> Generate(MapGenerationJob job, CancellationToken ct) => throw new Exception("A portrait is not a map job");
        public async Task<byte[]> Generate(ImageGenerationRequest image, CancellationToken ct)
        {
            if (image.Width != NpcPortraits.Size) return SharedBoardTests.MapPng(image.Width, image.Height); // scene backdrops
            Check.Equal(NpcPortraits.Size, image.Height);
            Portraits.Enqueue(image.Prompt);
            await Gate.Task.WaitAsync(ct);
            return SharedBoardTests.MapPng(1024, 1024);
        }
    }

    // An NPC the table knows of is painted in the background from the module's description; the world
    // view carries the portrait once it is ready, served only to the room. Hidden NPCs are not painted.
    // Every enemy the module's encounters can field is painted ahead, as the encounter names it.
    public static async Task KnownNpcsPainted()
    {
        var images = new Images();
        var npcs = TestContent.Document.Npcs;
        var document = TestContent.Document with
        {
            Npcs = [npcs[0] with { Visible = new(), Appearance = "APPEARANCE_MARKER 灰发老人" }, npcs[1] with { Visible = new() { All = ["never"] } }, ..npcs[2..]]
        };
        await using var host = await Host.Start(images: images);
        var response = await host.Seed(Fixture.Campaign, new CreateCampaignRequest("NPC 头像", "Arden", CharacterEngine.Fighter, document, TestContent.Prompts,
            StartImmediately: true, Build: FullCreationTests.Named("Arden")));
        Check.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!;
        host.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.AccessToken);
        var s = created.Snapshot;
        Check.True(s.World!.Npcs.Single(n => n.Id == npcs[0].Id).Portrait is null); // Nothing waits for the painter.
        await AssetTests.Until(() => Task.FromResult(images.Portraits.Count > 0));
        images.Gate.SetResult();
        var foes = document.Scenes.Select(x => x.Encounter).OfType<ContentEncounter>().SelectMany(e => e.Enemies).Select(e => e.Name).Distinct().ToArray();
        Check.True(foes.Length > 0);
        await AssetTests.Until(() => Task.FromResult(images.Portraits.Count >= 1 + foes.Length));
        var people = images.Portraits.Where(x => x.Contains("non-player character")).ToArray();
        Check.True(people.Single().Contains("APPEARANCE_MARKER") && !people.Single().Contains(npcs[1].Name));
        var hostile = images.Portraits.Where(x => x.Contains("hostile combatant")).ToArray();
        // Two of one kind in a fight do not wear one face, whatever they are called there; how many a kind has is bounded.
        var twins = new[] { "a", "b", "c", "d" }.Select(id => new ContentEnemy(id, "地精", 0, 0)).ToArray();
        Check.Equal(3, Enumerable.Range(0, NpcPortraits.Faces).Select(face => NpcPortraits.DescribeEnemy(twins[0], face).Id).Distinct().Count());
        Check.Equal(NpcPortraits.DescribeEnemy(twins[0]).Id, NpcPortraits.DescribeEnemy(twins[3]).Id);
        // Only the fight where the party stands has its kinds' further faces painted; the rest of the adventure one face a kind.
        var here = document.Scenes.Single(x => x.Id == s.Scene.Id).Encounter;
        Check.Equal(here is null ? 0 : Math.Min(NpcPortraits.Faces, here.Enemies.GroupBy(foe => NpcPortraits.DescribeEnemy(foe).Id).Max(kind => kind.Count())) - 1,
            hostile.Select(x => x.Split("setsApart").Length > 1 ? x.Split("setsApart")[1] : "").Where(x => x != "").Select(x => x[..40]).Distinct().Count());
        Check.True(foes.All(name => hostile.Any(x => x.Contains("\"" + name + "\""))));
        await AssetTests.Until(async () => (await host.Get(s.Id))!.World!.Npcs.Single(n => n.Id == npcs[0].Id).Portrait is not null);
        var portrait = (await host.Get(s.Id))!.World!.Npcs.Single(n => n.Id == npcs[0].Id).Portrait!;
        var route = $"/api/v1/campaigns/{s.Id}/npc-portraits/{portrait.Id}?contentHash={portrait.ContentHash}";
        Check.True(AssetTests.ServedMap(await host.Http.GetByteArrayAsync(route)));
        // Somebody the host brings in is painted once they speak; what is written of them later does not change their face.
        Task Record(string summary, string told) => GameSaveTests.Mutate(host, created, c =>
        {
            var index = WorldMemoryIndex.For(c);
            foreach (var (id, name, named) in new[] { ("patron", "加鲁", true), ("silent", "未开口的人", true), ("passer", "酒客", false) })
                index.Upsert(new(id, "npc", name, summary, "known", c.SceneId, 1, 0, c.Version, PartyEngine.HostId, "harness", Named: named));
            c.Events.Add(new(Guid.NewGuid().ToString(), ++c.Version, "harness.story", "", told, "harness", DateTimeOffset.UtcNow, null));
        });
        await Record("PATRON_MARKER 粗嗓子的酒客", "〔加鲁〕“三个？”\n\n〔酒客〕“是三个。”");
        await AssetTests.Until(async () => (await host.Get(s.Id))!.World!.Faces?.Any(f => f.Name == "加鲁") == true);
        var face = (await host.Get(s.Id))!.World!.Faces!.Single(f => f.Name == "加鲁").Portrait;
        await Record("LATER_MARKER 已经离开", "他走了。");
        Check.Equal(face, (await host.Get(s.Id))!.World!.Faces!.Single(f => f.Name == "加鲁").Portrait);
        Check.True(images.Portraits.Count(x => x.Contains("_MARKER 粗嗓子") || x.Contains("LATER_MARKER")) == 1);
        // Foes the host has shown the party have their names and faces on the page without a piece on any map; those lying in wait do not.
        ContentEncounter shown = null!; string name = "";
        await GameSaveTests.Mutate(host, created, c =>
        {
            shown = c.Adventure!.Scenes.Select(x => x.Encounter).OfType<ContentEncounter>().First(e => e.Enemies.Any(foe => foe.NpcId is null));
            NpcNames.Settle(c); var foe = shown.Enemies.First(foe => foe.NpcId is null); name = NpcNames.InstanceName(c, shown, foe);
            if (c.GivenNames?.Any(g => g.EncounterId == shown.Id) != true) (c.GivenNames ??= []).Add(new(shown.Id, foe.Id, name));
            Check.True(!Revealed.Shown(c, shown)); Revealed.Learn(c, [shown.Id]);
            Check.True(Revealed.Shown(c, shown with { Hidden = false }) && !Revealed.Shown(c, shown with { Hidden = true }));
        });
        if (!shown.Hidden) await AssetTests.Until(async () => (await host.Get(s.Id))!.World!.Faces?.Any(f => f.Name == name) == true);
        host.Http.DefaultRequestHeaders.Authorization = null;
        Check.Equal(HttpStatusCode.Unauthorized, (await host.Http.GetAsync(route)).StatusCode);
    }
}
