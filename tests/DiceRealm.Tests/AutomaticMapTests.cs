using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class AutomaticMapTests
{
    private sealed class Images(bool hold = false) : IMapImageGenerator
    {
        public bool Enabled => true;
        public string CacheIdentity => "isolated-automatic-map";
        public int Calls;
        public MapGenerationJob? Job;
        public async Task<byte[]> Generate(MapGenerationJob job, CancellationToken ct)
        {
            Job = job; Interlocked.Increment(ref Calls);
            if (hold) await Task.Delay(Timeout.Infinite, ct);
            return AssetTests.Png; // A fixture pixel, never claimed as generated artwork.
        }
    }
    private static AutomaticMapResponse Read(HarnessToolOutcome outcome)
    {
        var result = System.Text.Json.Nodes.JsonNode.Parse(outcome.Reply.Content)!.AsObject(); result.Remove("protocol");
        return HarnessJson.Read<AutomaticMapResponse>(HarnessJson.Element(result));
    }
    private static Task<HarnessToolOutcome> Request(Host h, CreatedCampaign owner, HarnessAuthorization auth, string command, string fingerprint,
        int? version = null, bool read = true, string kind = "region") =>
        h.App.Services.GetRequiredService<GameService>().HarnessTool(owner.Snapshot.Id, owner.AccessToken, auth.ActorId, Id(), "PRIVATE_ACTION_SENTINEL",
            version ?? auth.Version, command, fingerprint, new("map_request", HarnessJson.Element(new { kind, purpose = "settlement" }), "map-call"), [], default, auth.Profile,
            contextAlreadyRead: read);
    private static async Task Reject(Func<Task> operation, string code)
    {
        try { await operation(); throw new Exception("Expected rejection " + code); }
        catch (GameException ex) { Check.Equal(code, ex.Code); }
    }
    public static Task PublicEvidenceIsFrozenAndModelProseExcluded()
    {
        var c = TestContent.Campaign(); c.Version = 500;
        for (int i = 0; i < 270; i++) c.WorldMemory.Add(new("model-" + i, "place", "模型地点" + i, "UNVERIFIED_GEOGRAPHY", "known", "harbor", 1, 1, 400, PartyEngine.HostId, "harness"));
        c.WorldMemory.Add(new("confirmed", "place", "公开地形", "PUBLIC_SPATIAL_CORRECTION", "known", "harbor", 3, 1, 2, PartyEngine.HostId, "dm"));
        c.WorldMemory.Add(new("hidden", "place", "秘密", "PRIVATE_HIDDEN_SENTINEL", "known", "harbor", 1, 1, 401, PartyEngine.HostId, "preparation", Hidden: true));
        c.WorldMemory.Add(new("future", "place", "未揭露", "PRIVATE_FUTURE_SENTINEL", "known", "harbor", 1, 1, 401, PartyEngine.HostId, "preparation", Visibility: "arrival", RevealSceneId: "beacon"));
        var type = typeof(GameService).Assembly.GetType("DiceRealm.Server.Application.HarnessMaps")!;
        var args = Activator.CreateInstance(typeof(GameService).Assembly.GetType("DiceRealm.Server.Application.HarnessMapArgs")!, "battle")!;
        var specificationMethod = type.GetMethod("PublicSpecification", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic,
            null, [typeof(Campaign), args.GetType()], null)!;
        var spec = (MapSpecification)specificationMethod.Invoke(null, [c, args])!;
        Check.True(spec.Prompt.Contains("PUBLIC_SPATIAL_CORRECTION"));
        Check.True(!spec.Prompt.Contains("PRIVATE_") && !spec.Prompt.Contains("UNVERIFIED_GEOGRAPHY"));
        Check.Equal(3, spec.GenerationBasis!.Places.Single().Revision);
        Check.Equal(500, spec.GenerationBasis.StateVersion);
        Check.True(spec.GenerationBasis.Exits.Select(e => e.SceneId).SequenceEqual(Adventure.Exits(c).Select(e => e.Target)));
        // The engine assigns where each route leaves the image; the prompt asks the painter to draw it there.
        Check.True(spec.GenerationBasis.Exits.Select((e, i) => e.Anchor == MapExits.Anchor(i) && e.Position == MapExits.Words(i) && spec.Prompt.Contains(e.Position)).All(x => x));
        Check.True(spec.Grid.Uncalibrated && spec.Grid.Type == "none");
        // Where the summary tells of whoever is there, a drawing is asked for by what the adventure has for it instead.
        var peopled = c.Adventure!;
        c.Adventure = peopled with { Scenes = [.. peopled.Scenes.Select(s => s.Id == c.SceneId ? s with { Summary = "三头狼拴在这里", Ground = "空着的铁链" } : s)] };
        Check.Equal("空着的铁链", ((MapSpecification)specificationMethod.Invoke(null, [c, args])!).GenerationBasis!.Summary); c.Adventure = peopled;
        var saved = HarnessJson.Serialize(spec); c.Version++; c.WorldMemory.Clear();
        Check.Equal(saved, HarnessJson.Serialize(spec));
        var dynamicId = "world-" + Guid.NewGuid().ToString("N");
        c.WorldMemory.Add(new("dynamic-root", "place", "公开谷地", "CONFIRMED_DYNAMIC_SPACE", "known", "", 2, 1, 2, PartyEngine.HostId, "dm"));
        c.WorldAtlas = new() { Places = [new(dynamicId, "dynamic-root")] }; c.SceneId = dynamicId;
        var dynamicSpec = (MapSpecification)specificationMethod.Invoke(null, [c, args])!;
        Check.True(dynamicSpec.Prompt.Contains("CONFIRMED_DYNAMIC_SPACE"));
        Check.Equal("dynamic-root", dynamicSpec.GenerationBasis!.Places.Single().Id);
        Check.Equal(2, dynamicSpec.GenerationBasis.Places.Single().Revision);
        c.WorldMemory[0] = c.WorldMemory[0] with { Source = "harness" };
        dynamicSpec = (MapSpecification)specificationMethod.Invoke(null, [c, args])!;
        Check.True(!dynamicSpec.Prompt.Contains("CONFIRMED_DYNAMIC_SPACE"));
        Check.True(!JsonSerializer.Serialize(AssetTests.Spec(), JsonFiles.Options).Contains("generationBasis"));
        return Task.CompletedTask;
    }
    public static async Task ScriptedPiMapPublishesWithoutHostCommands()
    {
        string? mapId = null;
        var model = new Model((call, request) =>
        {
            var state=HarnessExecutionProtocolTests.Frame(request).GetProperty("map");
            if (call <= 2)
            {
                Check.Equal("missing",state.GetProperty("status").GetString());Check.True(state.GetProperty("generationEnabled").GetBoolean());
                Check.True(request.Tools.Any(t => t.Name == "map_request"));
                return call==1?Tool("context_read"):Tool("map_request", new { kind = "settlement", purpose = "settlement" });
            }
            Check.True(state.GetProperty("status").GetString() is "pending" or "generating" or "ready");
            var map = JsonDocument.Parse(request.Messages.Last(m => m.Name == "map_request" && m.Role == "tool").Content).RootElement.GetProperty("map");
            Check.Equal(3,call);mapId = map.GetProperty("id").GetString();
            return Text("可在地图页查看当前地点示意图；像素不代表真实距离。");
        });
        var configure = Configure(model, extra: builder =>
        {
            builder.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry();
            builder.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>();
        });
        var images = new Images(); var h = await Host.Start(images: images, configure: configure);
        try
        {
            var owner = await Create(h); var guest = await HarnessBoundaryTests.Guest(h, owner);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
            // Talking first opens the causeway, so the map is specified with that route's spot.
            var talked = (await h.Act(guest.Snapshot, "talk")).Snapshot;
            var request = new HarnessInputRequest(Id(), talked.Version, "我沿港口巡视，看看码头和街道如何相连。");
            // Preserve the scene-only request/availability contract frozen before purpose slots.
            var run = await StartSeeded(h, owner.Snapshot.Id, request);
            run = await Settled(h, owner.Snapshot.Id, run.Id, 3000); Check.True(run.Status == "completed", run.Status + "/" + run.Error);
            string endpoint = $"/api/v1/campaigns/{owner.Snapshot.Id}/maps";
            await AssetTests.Until(async () => (await h.Http.GetFromJsonAsync<MapLibraryView>(endpoint))!.Maps.Length == 1);
            var map = (await h.Http.GetFromJsonAsync<MapLibraryView>(endpoint))!.Maps.Single();
            Check.Equal(mapId, map.Id); Check.True(map.Published && map.CurrentScene); Check.Equal("ready", map.Status); Check.Equal("none", map.Grid.Type); Check.True(map.Grid.Uncalibrated);
            Check.True(map.Specification is null && map.SceneIds is null); Check.Equal("generated_schematic", map.Provenance!.Kind);
            Check.True(!HarnessJson.Serialize(map).Contains("generationBasis")); Check.Equal(0, map.Markers.Length); Check.Equal(1, images.Calls);
            Check.Equal(HttpStatusCode.OK, (await h.Http.GetAsync(endpoint + "/" + map.Id + "/image")).StatusCode);
            Check.True((await Post<HarnessRunView>(h, owner.Snapshot.Id, "harness/runs", request)).Replayed); Check.Equal(3, model.Calls);
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, images: images, configure: configure);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
            Check.True((await Post<HarnessRunView>(h, owner.Snapshot.Id, "harness/runs", request)).Replayed);
            Check.Equal(1, (await h.Http.GetFromJsonAsync<MapLibraryView>(endpoint))!.Maps.Length); Check.Equal(1, images.Calls); Check.Equal(3, model.Calls);

            // Back from the causeway, the engine sets the party down inside the spot that route leaves by.
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var there = (await h.Act((await h.Get(owner.Snapshot.Id))!, "travel", "causeway")).Snapshot;
            var back = (await h.Act(there, "travel", "harbor")).Snapshot;
            Check.Equal("harbor", back.Scene.Id);
            var board = (await h.Http.GetFromJsonAsync<BoardView>(endpoint + "/" + mapId + "/board"))!;
            var party = board.Tokens.Where(t => t.ActorId.Length > 0).OrderBy(t => t.Y).ToArray();
            var anchor = MapExits.Anchor(0);
            Check.Equal(2, party.Length);
            Check.True(party.Select((t, i) => t.OnMap && Math.Abs(t.X - MapExits.Arrival(anchor, i, 2).X) < 1e-6 && Math.Abs(t.Y - MapExits.Arrival(anchor, i, 2).Y) < 1e-6).All(x => x),
                string.Join(" ", party.Select(t => t.X + "," + t.Y)));

            // A teammate lying stable and unconscious is carried along and set down with the rest.
            string guestActor = guest.Snapshot.Party!.SelfActorId;
            await h.App.Services.GetRequiredService<CampaignStore>().Access(owner.Snapshot.Id, owner.AccessToken, true, c =>
            {
                var member = PartyEngine.Characters(c).Single(p => p.Id == guestActor).Character;
                PartyEngine.SetCharacter(c, guestActor, member with { HitPoints = 0, Conditions = ["Unconscious", "Prone"], Dying = new(0, 0, true) });
                return Task.FromResult(0);
            });
            var carried = (await h.Act((await h.Get(owner.Snapshot.Id))!, "travel", "causeway")).Snapshot;
            carried = (await h.Act(carried, "travel", "harbor")).Snapshot;
            Check.Equal("harbor", carried.Scene.Id);
            var after = (await h.Http.GetFromJsonAsync<BoardView>(endpoint + "/" + mapId + "/board"))!;
            Check.True(after.Tokens.Single(t => t.ActorId == guestActor).OnMap);

            // A dead teammate stays where they fell and does not keep the living from travelling.
            await h.App.Services.GetRequiredService<CampaignStore>().Access(owner.Snapshot.Id, owner.AccessToken, true, c =>
            {
                PartyEngine.SetCharacter(c, guestActor, GameLifecycle.Kill(PartyEngine.Characters(c).Single(p => p.Id == guestActor).Character, c.ElapsedSeconds));
                return Task.FromResult(0);
            });
            var bereft = (await h.Act((await h.Get(owner.Snapshot.Id))!, "travel", "causeway")).Snapshot;
            Check.Equal("harbor", (await h.Act(bereft, "travel", "harbor")).Snapshot.Scene.Id);
        }
        finally { await h.DisposeAsync(); }
    }
    public static async Task PublicInputsAtomicMapReceiptAndManualWithholding()
    {
        var images = new Images(); var model = new Model((_, _) => throw new Exception("No model calls"));
        await using var h = await Host.Start(images: images, configure: Configure(model));
        var owner = await Create(h, TestContent.Document with { SourceText = "PRIVATE_SOURCE_SENTINEL", InitialKnowledge =
        [new("public-place", "place", "公开码头", "PUBLIC_PLACE_SENTINEL", "harbor", "public"),
            new("host-place", "place", "隐藏地点", "PRIVATE_HOST_SENTINEL", "harbor", "host"),
            new("future-place", "place", "未来地点", "PRIVATE_ARRIVAL_SENTINEL", "beacon", "arrival", "beacon")] });
        var game = h.App.Services.GetRequiredService<GameService>(); var auth = await game.AuthorizeHarness(owner.Snapshot.Id, owner.AccessToken, default);
        string command = Id(), fingerprint = Id();
        await Reject(() => Request(h, owner, auth, command, fingerprint, kind: "private"), "harness_invalid_payload");
        var refresh = await Request(h, owner, auth, Id(), Id(), read: false);
        Check.True(!refresh.Reply.IsError && !refresh.Reply.Stop);
        Check.Equal("refresh_required", JsonDocument.Parse(refresh.Reply.Content).RootElement.GetProperty("protocol").GetProperty("phase").GetString());
        Check.Equal(auth.Version, refresh.Version);
        Check.True(refresh.OfferedIds is null && refresh.OfferedMemoryIds is null);
        await Reject(() => Request(h, owner, auth, Id(), Id(), version: auth.Version + 1, read: false), "stale_version");
        Check.Equal(0, Directory.GetFiles(Path.Combine(h.Root, "maps"), "*.json", SearchOption.AllDirectories).Length);
        string before = JsonSerializer.Serialize((await h.Get(owner.Snapshot.Id))!);
        var first = await Request(h, owner, auth, command, fingerprint); var response = Read(first);
        Check.Equal("pending", response.Map.Status); Check.Equal(auth.Version, first.Version);
        await AssetTests.Until(() => Task.FromResult(images.Calls == 1));
        string prompt = images.Job!.Specification.Prompt;
        Check.True(prompt.Contains("PUBLIC_PLACE_SENTINEL")); Check.True(!prompt.Contains("PRIVATE"));
        Check.Equal(0, images.Job.Specification.ReferenceImages.Length); Check.Equal("player", images.Job.Specification.Edition);
        var basis = images.Job.Specification.GenerationBasis!;
        Check.Equal(owner.Snapshot.Content!.Adventure!.Hash, basis.Adventure.Hash);
        Check.Equal(auth.Version, basis.StateVersion); Check.Equal("harbor", basis.SceneId);
        Check.Equal("public-place", basis.Places.Single().Id); Check.Equal(1, basis.Places.Single().Revision);
        Check.True(basis.Exits.All(e => e.Source == "authored" && e.RouteId == ""));
        var catalog = h.App.Services.GetRequiredService<MapCatalog>();
        await AssetTests.Until(() => Task.FromResult(catalog.Get(owner.Snapshot.Id, response.Map.Id, true).Status == "ready"));
        // This is the crash gap: no campaign/tool receipt was ever written, yet map-owned replay is exact.
        Check.Equal(HarnessJson.Serialize(first), HarnessJson.Serialize(await Request(h, owner, auth, command, fingerprint, version: auth.Version - 1, read: false)));
        await Reject(() => Request(h, owner, auth, command, "different"), "idempotency_conflict");
        Check.Equal(before, JsonSerializer.Serialize((await h.Get(owner.Snapshot.Id))!));
        var again = JsonDocument.Parse((await Request(h, owner, auth, Id(), Id(), kind: "dungeon")).Reply.Content).RootElement;
        Check.Equal("map_selection_required", again.GetProperty("code").GetString()); Check.Equal(response.Map.Id, again.GetProperty("mapId").GetString()); Check.Equal(1, images.Calls);
        Check.Equal("ready", JsonDocument.Parse(first.Reply.Content).RootElement.GetProperty("protocol").GetProperty("phase").GetString());
        Check.Equal(before, JsonSerializer.Serialize((await h.Get(owner.Snapshot.Id))!));
        var map = catalog.Get(owner.Snapshot.Id, response.Map.Id, true);
        catalog.Publish(owner.Snapshot.Id, map.Id, new(Id(), map.Version, false, false));
        var withheld = Read(await Request(h, owner, auth, Id(), Id())); Check.Equal("withheld", withheld.Map.Status); Check.Equal(0, catalog.List(owner.Snapshot.Id, false, false).Maps.Length);
        var archived = await Post<ActionResponse>(h, owner.Snapshot.Id, "archive", new ArchiveCampaignRequest(Id(), auth.Version, true));
        Check.Equal(HarnessJson.Serialize(first), HarnessJson.Serialize(await Request(h, owner, auth, command, fingerprint)));
        await Reject(() => Request(h, owner, auth, Id(), Id(), archived.Snapshot.Version), "campaign_archived");
        Check.Equal(1, images.Calls); Check.Equal(0, model.Calls);
    }
    internal static T CatalogCall<T>(MapCatalog maps, string method, params object[] args)
    {
        try
        {
            var target = typeof(MapCatalog).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            return (T)target.Invoke(maps, args.Concat(Enumerable.Repeat(Type.Missing, target.GetParameters().Length - args.Length)).ToArray())!;
        }
        catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
        { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw(); throw; }
    }
    public static Task CorruptReceiptsRefuseReadsAndGeneration()
    {
        string root = Path.Combine(Path.GetTempPath(), "dicerealm-auto-map-" + Id());
        var config = AssetTests.Config(new() { ["DataPath"] = root });
        using var directory = new DataDirectory(config);
        var images = new Images(); var refs = new SceneReferences(directory);
        var maps = new MapCatalog(directory, images, refs, config);
        string campaign = Id(), actor = Id(), command = Id(), fingerprint = Id();
        var spec = AssetTests.Spec() with { Grid = new() { Uncalibrated = true }, Purpose = "settlement" };
        var original = CatalogCall<AutomaticMapResponse>(maps, "RequestAutomatic", campaign, "harbor", 3, actor, command, fingerprint, spec);
        string path = Directory.GetFiles(Path.Combine(root, "maps"), "*.json", SearchOption.AllDirectories).Single();
        string saved = File.ReadAllText(path);
        foreach (var corrupt in new Action<System.Text.Json.Nodes.JsonObject>[]
        {
            node => node["automaticReceipts"] = null,
            node => node["automaticSceneId"] = null,
            node => node["automaticReceipts"]!.AsObject().First().Value!["response"] = null,
            node => node["automaticReceipts"]!.AsObject().First().Value!["response"]!["map"]!["id"] = Id(),
            node => node["automaticReceipts"]!.AsObject().First().Value!["response"]!["map"]!["published"] = true,
            node => node["specification"]!["grid"]!["uncalibrated"] = false
        })
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(saved)!.AsObject(); corrupt(node);
            string bad = node.ToJsonString(); File.WriteAllText(path, bad);
            Check.Throws<InvalidDataException>(() => CatalogCall<AutomaticMapResponse>(maps, "AutomaticReceipt", campaign, actor, command, fingerprint));
            Check.Throws<InvalidDataException>(() => CatalogCall<AutomaticMapResponse>(maps, "RequestAutomatic", campaign, "harbor", 3, actor, Id(), Id(), spec));
            Check.Throws<InvalidDataException>(() => maps.List(campaign, true, true));
            Check.Throws<InvalidDataException>(() => maps.Get(campaign, original.Map.Id, true));
            Check.Throws<InvalidDataException>(() => maps.Claim());
            Check.Throws<InvalidDataException>(() => new MapCatalog(directory, images, refs, config));
            Check.Equal(bad, File.ReadAllText(path));
        }
        File.WriteAllText(path, saved);
        var job = maps.Claim()!; maps.Fail(job, "fixture-failure");
        var failed = maps.Get(campaign, original.Map.Id, true);
        maps.Generate(campaign, failed.Id, new(Id(), failed.Version, true));
        job = maps.Claim()!; maps.Complete(job, AssetTests.Png);
        Check.True(!maps.Get(campaign, failed.Id, true).Published, "Manual retry must not silently republish an automatic map");
        Check.Equal(original, CatalogCall<AutomaticMapResponse>(maps, "AutomaticReceipt", campaign, actor, command, fingerprint));
        Check.True(!JsonSerializer.Serialize(new MapGrid(), JsonFiles.Options).Contains("uncalibrated"), "Old fingerprints remain unchanged");
        return Task.CompletedTask;
    }
    // The next room's battle map is drawn before the party gets there; neither the players nor a host who plays sees it until then.
    public static Task DrawnAheadStaysHiddenUntilReached()
    {
        string root = Path.Combine(Path.GetTempPath(), "dicerealm-map-ahead-" + Id());
        var config = AssetTests.Config(new() { ["DataPath"] = root });
        using var directory = new DataDirectory(config);
        var maps = new MapCatalog(directory, new Images(), new SceneReferences(directory), config);
        string campaign = Id(); var spec = AssetTests.Spec() with { Grid = new() { Uncalibrated = true }, Purpose = "tactical" };
        AutomaticMapResponse Ask(string scene) => CatalogCall<AutomaticMapResponse>(maps, "RequestAutomatic", campaign, scene, 3, "engine", "encounter-map:" + scene, "encounter-map:" + scene, spec with { Prompt = scene }, Type.Missing, 90d, true);
        void Reach(string scene) => CatalogCall<object?>(maps, "Reached", campaign, scene);
        void Hidden(string id)
        {
            Check.Equal(0, maps.List(campaign, true, true).Maps.Length); Check.Equal(0, maps.List(campaign, false, false).Maps.Length);
            foreach (bool host in new[] { true, false }) { Check.Throws<GameException>(() => maps.Get(campaign, id, host)); Check.Throws<GameException>(() => maps.Image(campaign, id, host)); }
        }
        string pools = Ask("pools").Map.Id; Hidden(pools); Check.True(CatalogCall<bool>(maps, "BattleMapAsked", campaign, "pools") && !CatalogCall<bool>(maps, "BattleMapAsked", campaign, "den"));
        maps.Complete(maps.Claim()!, AssetTests.Png); Hidden(pools);
        Reach("den"); Hidden(pools);
        Reach("pools"); Check.True(maps.Get(campaign, pools, false) is { Published: true, Status: "ready" }); Check.Equal(pools, Ask("pools").Map.Id);
        // The party is quicker than the brush: the picture is published when it is done.
        string den = Ask("den").Map.Id; var job = maps.Claim()!; Reach("den"); maps.Complete(job, AssetTests.Png);
        Check.True(maps.Get(campaign, den, false).Published);
        return Task.CompletedTask;
    }
    // One adventure's place is drawn once: another room, a later version of the adventure or other wording take the same picture.
    public static Task PlacesAreDrawnOncePerAdventure()
    {
        string root = Path.Combine(Path.GetTempPath(), "dicerealm-map-places-" + Id());
        var config = AssetTests.Config(new() { ["DataPath"] = root });
        using var directory = new DataDirectory(config);
        var maps = new MapCatalog(directory, new Images(), new SceneReferences(directory), config);
        MapPublicExit Out(string to) => new(to, to, "authored", "", 0, "左边缘中部", new(.06, .5));
        MapSpecification Place(string version, string summary, params string[] exits) => AssetTests.Spec() with
        {
            Grid = new() { Uncalibrated = true }, Purpose = "tactical", Prompt = version + summary,
            GenerationBasis = new(new("lmop", version, JsonFiles.Hash(version)), "den", 1, "洞穴", summary, [], [.. exits.Select(Out)])
        };
        AutomaticMapResponse Ask(string room, MapSpecification spec) => CatalogCall<AutomaticMapResponse>(maps, "RequestAutomatic", room, "den", 3, "engine", "encounter-map:den", "encounter-map:den", spec, Type.Missing, 90d);
        string first = Id(), second = Id();
        string drawn = Ask(first, Place("1.0", "潮湿的洞穴", "road", "secret")).Map.Id; maps.Complete(maps.Claim()!, AssetTests.Png);
        var again = Ask(second, Place("1.1", "潮湿的洞穴", "hall", "road", "secret"));
        Check.True(again.Map.Status == "ready" && maps.Claim() is null);
        var (one, two) = (maps.Get(first, drawn, true), maps.Get(second, again.Map.Id, true)); Check.Equal(one.ContentHash, two.ContentHash);
        Check.Equal("road,secret", string.Join(",", two.Specification!.GenerationBasis!.Exits.Select(e => e.SceneId)));
        // A picture that shows a way this room has not found is not for it, and a place that has changed is another picture.
        Check.Equal("pending", Ask(Id(), Place("1.1", "潮湿的洞穴", "road")).Map.Status);
        Check.Equal("pending", Ask(Id(), Place("1.1", "洞穴塌了", "road", "secret")).Map.Status);
        // It outlives the room it was drawn for.
        Directory.Delete(Path.Combine(root, "maps", first), true); Directory.Delete(Path.Combine(root, "maps", second), true);
        maps = new MapCatalog(directory, new Images(), new SceneReferences(directory), config);
        Check.Equal("ready", Ask(Id(), Place("2.0", "潮湿的洞穴", "secret", "road")).Map.Status);
        return Task.CompletedTask;
    }
    public static async Task DisabledAndInterruptedNeverRebill()
    {
        var model = new Model((_, _) => throw new Exception("No model calls"));
        await using (var offline = await Host.Start(configure: Configure(model)))
        {
            var owner = await Create(offline); var auth = await offline.App.Services.GetRequiredService<GameService>().AuthorizeHarness(owner.Snapshot.Id, owner.AccessToken, default);
            Check.Equal("refresh_required", JsonDocument.Parse((await Request(offline, owner, auth, Id(), Id())).Reply.Content).RootElement.GetProperty("protocol").GetProperty("phase").GetString());
            Check.Equal(0, Directory.GetFiles(Path.Combine(offline.Root, "maps"), "*.json", SearchOption.AllDirectories).Length);
        }
        var images = new Images(hold: true); var h = await Host.Start(images: images, configure: Configure(model));
        try
        {
            var owner = await Create(h); var auth = await h.App.Services.GetRequiredService<GameService>().AuthorizeHarness(owner.Snapshot.Id, owner.AccessToken, default);
            string command = Id(), fingerprint = Id(); var original = await Request(h, owner, auth, command, fingerprint);
            await AssetTests.Until(() => Task.FromResult(images.Calls == 1));
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, images: images, configure: Configure(model));
            var next = Read(await Request(h, owner, auth, Id(), Id())); Check.Equal("failed", next.Map.Status);
            Check.Equal(HarnessJson.Serialize(original), HarnessJson.Serialize(await Request(h, owner, auth, command, fingerprint)));
            Check.Equal(1, images.Calls); Check.Equal(0, h.App.Services.GetRequiredService<MapCatalog>().List(owner.Snapshot.Id, false, false).Maps.Length);
        }
        finally { await h.DisposeAsync(); }
    }
}
