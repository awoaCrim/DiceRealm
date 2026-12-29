using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class WorldRouteTests
{
    private const string Place = "old-mill", Secret = "secret-place";
    private static AdventureDocument Document() => TestContent.Document with { InitialKnowledge =
    [
        new(Place, "place", "旧磨坊", "村民指明了一条往返各需三分钟的小路，未说明地图坐标。", "", "public"),
        new(Secret, "place", "SECRET-HOME", "SECRET-BODY", "", "host"),
        new("arrival-place", "place", "ARRIVAL-HOME", "ARRIVAL-BODY", "", "arrival", "beacon")
    ] };
    private static Campaign Campaign()
    {
        var c = TestContent.Campaign(); c.Adventure = Document(); WorldMemories.Seed(c, 1); return c;
    }
    private static WorldRouteRequest Way(string scene = "", string? memory = null, int seconds = 180, bool both = true, bool open = true) =>
        new([new(scene, memory ?? (scene == "" ? Place : ""), seconds, both, open)], "村民已说明往返小路及各三分钟的步行时间。");
    private static string Serialize(object c) => HarnessJson.Serialize(c);
    private static void Reject(string code, Action call)
    {
        try { call(); } catch (GameException error) { Check.Equal(code, error.Code); return; }
        throw new Exception("Expected " + code);
    }
    private static async Task Reject(string code, Func<Task> call)
    {
        try { await call(); } catch (GameException error) { Check.Equal(code, error.Code); return; }
        throw new Exception("Expected " + code);
    }
    private static void Set(Campaign c, WorldRouteRequest? request = null)
    {
        WorldRoutes.Set(c, request ?? Way()); c.Version++; WorldRoutes.ValidateState(c);
    }
    public static Task PurePlansTopologyAndVisibility()
    {
        var c = Campaign(); string authored = Serialize(c.Adventure!);
        var knownRoutes = WorldRoutes.KnownRoutes(c);
        Check.Equal(Adventure.Exits(c).Length, knownRoutes.Length);
        Check.True(knownRoutes.All(r => r.Source == "authored" && r.Id == "" && r.CanTravel && !r.Editable));
        Check.True(!knownRoutes.Any(r => r.To == "beacon"), "Locked authored destinations must not leak");
        Check.True(c.WorldAtlas is null);
        Set(c); string target = c.WorldAtlas!.Routes[0].To;
        Check.Equal(authored, Serialize(c.Adventure!)); Check.Equal(1, c.WorldAtlas.Routes.Count);
        Check.Equal(0L, c.ElapsedSeconds); Check.Equal("harbor", c.SceneId);
        var routeRead = WorldRoutes.KnownRoutes(c).Single(r => r.Source == "dynamic");
        Check.Equal(c.WorldAtlas.Routes[0].Id, routeRead.Id); Check.True(routeRead.CanTravel && routeRead.Editable && routeRead.Bidirectional);
        var map = Adventure.Map(c, Adventure.Choices(c));
        Check.True(map.Nodes.Single(n => n.Id == target).Unlocated);
        Check.True(map.Nodes.Single(n => n.Id == target).CanTravel);
        Check.Equal(180, Adventure.Exits(c).Single(e => e.Target == target).Seconds);
        Check.Equal("旧磨坊", Adventure.ForScene(c, target).Title);
        Check.True(!Serialize(map).Contains("SECRET"));
        c.SceneId = target; c.VisitedScenes.Add(target);
        Check.True(!ContentRuntime.SafeRest(c)); Check.Equal(0, ContentRuntime.Choices(c).Length);
        Check.Equal("harbor", Adventure.Exits(c).Single().Target);
        Check.True(Adventure.Map(c, Adventure.Choices(c)).Edges.Any(e => e.From == "harbor" && e.To == target));
        Check.Equal("旧磨坊", ActionInformation.Build(c, Adventure.Choices(c)).Single(a => a.Kind == "observe").Details!.TargetLabel);
        // The same pair is one way, settled again from wherever the party stands; one-way runs from there.
        c.SceneId = "harbor"; Set(c, Way(seconds: 240, both: false));
        Check.Equal(1, c.WorldAtlas.Routes.Count); Check.Equal(2, c.WorldAtlas.Routes[0].Revision);
        c.SceneId = target; Check.Equal(0, Adventure.Exits(c).Length);
        Check.True(!WorldRoutes.KnownRoutes(c).Single().CanTravel, "Incoming-only routes are not outbound travel");
        Check.True(!WorldRoutes.KnownRoutes(c).Single().Bidirectional);
        c.SceneId = "harbor";
        Check.Equal(240, Adventure.Exits(c).Single(e => e.Target == target).Seconds);
        Set(c, Way(target, seconds: 240, open: false));
        Check.True(!Adventure.Choices(c).Any(a => a.Kind == "travel" && a.Target == target));
        Check.True(!WorldRoutes.View(c).Single().Open);
        Check.True(!WorldRoutes.KnownRoutes(c).Single(r => r.Source == "dynamic").CanTravel);
        Set(c, Way());
        // A same-source correction updates the real scene; it never changes geometry or time.
        WorldMemories.Correct(c, new(Id(), c.Version, Place, 1, "老磨坊", "门口现有公开告示。", "active", false, "核对名称")); c.Version++;
        Check.Equal("老磨坊", Adventure.ForScene(c, target).Title);
        WorldMemories.Correct(c, new(Id(), c.Version, Place, 2, "HIDDEN-MILL", "HIDDEN-MILL-BODY", "active", true, "隐去错误信息")); c.Version++;
        Check.True(!Adventure.Map(c, Adventure.Choices(c)).Nodes.Any(n => n.Id == target));
        Check.True(!Adventure.Choices(c).Any(a => a.Kind == "travel" && a.Target == target));
        Check.Equal(0, WorldRoutes.View(c).Length);
        c.SceneId = target;
        Check.Equal("未公开地点", Adventure.Current(c).Title);
        Check.Equal("harbor", Adventure.Exits(c).Single().Target); // can safely return, no soft lock
        Check.True(!Serialize(Adventure.Map(c, Adventure.Choices(c))).Contains("HIDDEN-MILL"));
        Check.Equal(authored, Serialize(c.Adventure!));
        Check.True(HarnessTools.All.Any(t => t.Name == "world_route_set"));
        return Task.CompletedTask;
    }
    public static Task TheHostsWordStandsOverTheScript()
    {
        var c = Campaign(); string before = Serialize(c);
        foreach (var p in new[] { Way(memory: Secret), Way(memory: "arrival-place"), Way(memory: "foreign"), Way(seconds: 0), Way(seconds: 604801),
            Way("harbor", Place), Way(memory: ""), Way("harbor"), Way("nowhere"), Way() with { Ways = [] },
            // One bad way and none is opened; the same place cannot be settled twice at once.
            Way() with { Ways = [.. Way("causeway").Ways, .. Way("nowhere").Ways] }, Way() with { Ways = [.. Way("causeway").Ways, .. Way("causeway").Ways] } })
            Reject("invalid_world_route", () => WorldRoutes.Set(c, p));
        Check.Equal(before, Serialize(c));
        // A way the script keeps shut behind a condition, and one it does not have at all, to places never seen.
        Check.True(!Adventure.Exits(c).Any(e => e.Target is "causeway" or "beacon"));
        Set(c, Way() with { Ways = [.. Way("causeway", seconds: 90).Ways, .. Way("beacon", seconds: 90).Ways] });
        foreach (string to in new[] { "causeway", "beacon" })
        {
            Check.True(Adventure.Choices(c).Any(a => a.Kind == "travel" && a.Target == to)); Check.True(WorldRoutes.KnownScenes(c).Contains(to));
        }
        Journeys.Walk(c, "beacon"); Check.Equal("beacon", c.SceneId); Check.Equal(90L, c.ElapsedSeconds);
        Check.True(Adventure.Exits(c).Any(e => e.Target == "harbor"));
        // One the script has open, barred by what happened; the condition that opens it later does not undo that.
        c.SceneId = "harbor"; Set(c, Way("causeway", open: false)); c.Facts.Add("safe-route");
        Check.True(!Adventure.Exits(c).Any(e => e.Target == "causeway"));
        Set(c, Way("causeway")); Check.Equal(1, Adventure.Exits(c).Count(e => e.Target == "causeway"));
        c.WorldAtlas!.Routes[0] = c.WorldAtlas.Routes[0] with { Seconds = 0 };
        Reject("invalid_world_atlas", () => WorldRoutes.ValidateState(c));
        return Task.CompletedTask;
    }
    public static Task TheStoryAdvancesByTheHostsRuling()
    {
        var c = TestContent.Campaign(); string before = Serialize(c);
        StoryAdvanceRequest Rule(string key, bool present = true, params string[] retry) => new("依据", key == "" ? [] : [new(key, present)], retry);
        foreach (var bad in new[] { Rule("no-such-fact"), Rule("visited:beacon"), Rule("safe-route", false), Rule("", true, "harbor-investigate"), Rule("safe-route") with { Reason = " " } })
            Reject("invalid_story_advance", () => StoryAdvance.Apply(c, bad));
        Check.Equal(before, Serialize(c));
        // What the engine derives follows the fact: the way opens, and the authored check is not asked twice.
        Check.True(!Adventure.Exits(c).Any(e => e.Target == "causeway"));
        var ruled = StoryAdvance.Apply(c, Rule("safe-route")); Check.Equal("story.advance", ruled.Kind);
        Check.True(!ruled.Summary.Contains("safe-route"), "The players' line gives no secret away"); Check.True(Adventure.Exits(c).Any(e => e.Target == "causeway"));
        Reject("invalid_story_advance", () => StoryAdvance.Apply(c, Rule("safe-route")));
        StoryAdvance.Apply(c, Rule("safe-route", false)); Check.True(!Adventure.Exits(c).Any(e => e.Target == "causeway"));
        // A lost one-time check can be tried again once something has changed.
        bool Offered() => ContentRuntime.Choices(c).Any(a => a.Kind == "investigate");
        c.CompletedContentActions.Add("harbor-investigate"); Check.True(!Offered());
        ruled = StoryAdvance.Apply(c, Rule("", true, "harbor-investigate")); Check.True(Offered()); Check.True(ruled.Summary.StartsWith("可以再试一次：", StringComparison.Ordinal));
        // Foes that were talked down turn on the party after all: the written fight can be begun again, once.
        c = StandardCombatTests.Campaign(); string foes = ContentRuntime.WrittenHere(c).Single().Id;
        bool Fight() => Adventure.Choices(c).Any(a => a.Kind == "combat.start");
        Check.True(Fight()); Reject("invalid_story_advance", () => StoryAdvance.Apply(c, Rule("", true, foes)));
        EncounterSettlement.Settle(c, foes, "谈妥了"); Check.True(!Fight());
        StoryAdvance.Apply(c, Rule("", true, foes)); Check.True(Fight());
        EncounterSettlement.Settle(c, foes, "又谈妥了"); Check.True(!Fight() && c.ReopenedEncounters!.Count == 0);
        return Task.CompletedTask;
    }
    public static Task TheChapterRidesWithTheRules()
    {
        var document = TestContent.Document with { Chapters = [new("coast", "雾港", ["harbor", "causeway"], "堤道在退潮时可以走，DC 15 察觉能看出暗桩。"),
            new("tower", "灯塔", ["beacon"], "塔顶的门没有锁。")] };
        ContentValidator.Validate(document);
        foreach (var bad in new ContentChapter[] { new("coast", "重复", [], "x"), new("harbor", "撞地点", [], "x"), new("more", "同一地点", ["harbor"], "x"), new("more", "没有的地点", ["nowhere"], "x"), new("more", "空", [], " ") })
            Check.Throws<GameException>(() => ContentValidator.Validate(document with { Chapters = [.. document.Chapters!, bad] }));
        var c = TestContent.Campaign(); Check.True(HarnessAdventureBook.Capture(c) is null); c.Adventure = document; c.Facts.Add("safe-route");
        var book = HarnessAdventureBook.Capture(c)!;
        Check.Equal("coast", book.ChapterId); Check.True(book.Facts.SequenceEqual(["safe-route"]));
        Check.True(book.Text.Contains("DC 15 察觉") && book.Text.Contains("harbor-investigate") && book.Text.Contains("causeway（要 safe-route）") && book.Text.Contains("tower「灯塔」"));
        Check.True(!book.Text.Contains("塔顶的门")); Check.True(HarnessAdventureBook.Page(document, "tower").Contains("塔顶的门没有锁"));
        Reject("invalid_chapter", () => HarnessAdventureBook.Page(document, "nowhere"));
        c.SceneId = "beacon"; Check.Equal("tower", HarnessAdventureBook.Capture(c)!.ChapterId);
        return Task.CompletedTask;
    }
    // The host has the place the party stands in, whole; what lies next to it, in a line; everything else by name.
    public static Task TheBookOpensWhereThePartyStands()
    {
        string far = "塔里的守灯人其实是走私头目。" + new string('暗', 200) + "密道在第三级台阶下。";
        string Greets(string id) => id switch { "harbor" => "你们走进港口。", "causeway" => "堤道没入水里。", "beacon" => "灯塔亮着。", _ => "" };
        var document = TestContent.Document with { Scenes = TestContent.Document.Scenes.Select(s => s with { Arrival = Greets(s.Id) }).ToArray(), Chapters = [new("coast", "雾港", ["harbor", "causeway", "beacon"],
            "雾港常年起雾。\n\n### 港口（harbor）\n入场：你们走进港口。\n雾港常年起雾。\n码头工头欠着一笔债，DC 12 说服能问出来。\n\n### 堤道（causeway）\n入场：堤道没入水里。\n暗桩只在退潮时露出来。\n\n### 灯塔（beacon）\n入场：灯塔亮着。\n" + far)] };
        ContentValidator.Validate(document);
        var c = TestContent.Campaign(); c.Adventure = document;
        string text = HarnessAdventureBook.Capture(c)!.Text;
        Check.True(text.Contains("码头工头欠着一笔债") && text.Contains("harbor-investigate"), "the place itself, with what the engine knows there");
        Check.Equal(2, text.Split("雾港常年起雾。").Length); // the overview once, though the place repeats it
        Check.True(text.Contains("causeway「") && text.Contains("暗桩只在退潮时露出来") && !text.Contains("堤道没入水里"), "next door in a line, without its greeting");
        Check.True(text.Contains("beacon「") && !text.Contains("密道在第三级台阶下"), "nothing further away is spelled out");
        Check.True(HarnessAdventureBook.Page(document, "beacon").Contains("密道在第三级台阶下"));
        string chapter = HarnessAdventureBook.Page(document, "coast"); Check.True(chapter.Contains("各处梗概") && !chapter.Contains("密道在第三级台阶下"));
        // A quote may name the place or its chapter, and only where it stands.
        Check.True(HarnessAdventureBook.Says(document, "harbor", "DC 12 说服") && HarnessAdventureBook.Says(document, "coast", "DC 12 说服") && !HarnessAdventureBook.Says(document, "causeway", "DC 12 说服"));
        // Who waits next door is named, so that a host who meets them early does not invent them again.
        c.Adventure = document with { Scenes = document.Scenes.Select(s => s.Id != "causeway" ? s : s with { Encounter = new() { Id = "causeway-watch", Title = "堤道哨兵",
            When = new() { None = ["watch-gone"] }, Enemies = [new("w1", "守堤人", 1, 1), new("w2", "守堤人", 2, 1)], Victory = new("", [new("fact", "watch-gone")]) } }).ToArray() };
        Check.True(HarnessAdventureBook.Capture(c)!.Text.Contains("【遭遇 causeway-watch：守堤人×2，被动察觉 10（没有 watch-gone），解决后 → watch-gone】"));
        c.SceneId = "causeway"; Check.True(HarnessAdventureBook.Capture(c)!.Text.Contains("堤道没入水里"));
        return Task.CompletedTask;
    }
    public static async Task AuthorityAndAtomicReceipts()
    {
        var dice = new SequenceDice(); var model = new Model((_, _) => throw new Exception("No provider expected"));
        var host = await Host.Start(dice: dice, configure: Configure(model));
        try
        {
            var owner = await Create(host, Document()); string id = owner.Snapshot.Id;
            var guest = await HarnessBoundaryTests.Guest(host, owner);
            host.Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
            var game = host.App.Services.GetRequiredService<GameService>();
            var auth = await game.AuthorizeHarness(id, guest.AccessToken, default);
            var state = (await host.Get(id))!; int version = state.Version; string runId = Id(), command = Id(), fingerprint = Id();
            Task<HarnessToolOutcome> Call(string name, object args, bool read = true, string[]? refs = null) => game.HarnessTool(id,
                guest.AccessToken, auth.ActorId, runId, "从这里通往旧磨坊的小路，各需三分钟", version, command, fingerprint,
                new(name, HarnessJson.Element(args), "route"), [], default, auth.Profile, read, refs);
            string path = Path.Combine(host.Root, "campaigns", id + ".sqlite"); byte[] before = File.ReadAllBytes(path);
            Check.True((await Call("world_route_set", Way(), read: false)).Reply.Content.Contains("refresh_required"));
            Check.True((await Call("world_route_set", Way(memory: Secret))).Reply.Content.Contains("invalid_world_route"));
            await Reject("harness_invalid_payload", () => Call("world_route_set", new { ways = Way().Ways, reason = "test", hp = 100 }));
            Check.True(before.SequenceEqual(File.ReadAllBytes(path)));
            // The host rules and it holds at once: nobody is asked, nobody moves.
            var outcome = await Call("world_route_set", Way());
            Check.True(outcome.Wait is null); Check.Equal(version + 1, outcome.Version);
            Check.Equal(Serialize(outcome), Serialize(await Call("world_route_set", Way())));
            // What one step changed is told by that step alone, not again by the ones after it.
            (version, command, fingerprint) = (outcome.Version, Id(), Id());
            outcome = await Call("party_award", new PartyAwardRequest("村民的谢礼", 0, [new(auth.ActorId, "gold-piece", "金币", 5)]));
            (version, command, fingerprint) = (outcome.Version, Id(), Id());
            await Call("story_advance", new StoryAdvanceRequest("村民松了口", [new("safe-route", true)], []));
            var told = (await host.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{id}/activity?after=0&limit=100"))!.Entries.Last();
            Check.Equal("party.award,story.advance", string.Join(",", told.Steps!.TakeLast(2).Select(s => s.Result.Kind)));
            Check.Equal(1, told.Steps!.Sum(s => s.Origin?.Changes.Count(x => x.Key == "gold-piece") ?? 0));
            Check.Equal(1, told.Origin!.Changes.Count(x => x.Key == "gold-piece"));
            state = (await host.Get(id))!; Check.True(state.PendingIntent is null); Check.Equal(0L, state.ElapsedSeconds);
            string target = state.Map.Nodes.Single(n => n.Title == "旧磨坊").Id;
            Check.True(state.AvailableActions.Any(a => a.Kind == "travel" && a.Target == target));
            Check.Equal(0, dice.Count); Check.Equal(0, model.Calls);
            var root = host.Root; await host.DisposeAsync(); host = await Host.Start(root, dice: dice, configure: Configure(model));
            host.Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
            state = (await host.Get(id))!;
            // Going there is the host's.
            host.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var travel = new ActionRequest(Id(), state.Version, "travel", target);
            var moved = await Post<ActionResponse>(host, id, "actions/propose", travel);
            Check.Equal(180L, moved.Snapshot.ElapsedSeconds); Check.Equal(target, moved.Snapshot.Scene.Id);
            Check.Equal("旧磨坊", moved.Snapshot.Scene.Title); Check.True(moved.Snapshot.Map.Nodes.Single(n => n.Id == target).Unlocated);
            Check.True((await Post<ActionResponse>(host, id, "actions/propose", travel)).Replayed);
            state = (await host.Act(moved.Snapshot, "travel", "harbor")).Snapshot; Check.Equal(360L, state.ElapsedSeconds);
            Check.Equal(0, dice.Count); Check.Equal(0, model.Calls);
        }
        finally { await host.DisposeAsync(); }
    }
    public static async Task RealPiRulesTravelsAndReplays()
    {
        string target = "";
        var model = new Model((n, request) =>
        {
            if (n == 1) return Tool("context_read");
            if (n == 2) return Tool("world_route_set", Way());
            if (n == 3) return Tool("context_read");
            if (n == 4) return Tool("actions_propose", new { candidateId = Candidate(request, "前往旧磨坊") });
            if (n == 5) return Tool("world_routes");
            Check.Equal(6, n);
            using var result = JsonDocument.Parse(request.Messages.Last(m => m.Name == "world_routes").Content);
            var route = result.RootElement.GetProperty("routes")[0]; target = route.GetProperty("to").GetString()!;
            Check.Equal(180, route.GetProperty("seconds").GetInt32());
            return Text("沿小路抵达旧磨坊，往返路线可用，地图坐标仍未知。");
        });
        var configure = Configure(model, extra: b => { b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); });
        var dice = new SequenceDice(); var host = await Host.Start(dice: dice, configure: configure);
        try
        {
            var owner = await Create(host, Document()); string id = owner.Snapshot.Id;
            var req = new AdventureActionRequest(Id(), owner.Snapshot.Version, "确认村民说的三分钟往返小路，之后去旧磨坊。");
            var started = await Post<AdventureSessionView>(host, id, "adventure/actions", req);
            var run = await Settled(host, id, started.SessionId, 3000);
            Check.True(run.Status == "completed", run.Status + "/" + run.Error); Check.Equal(6, model.Calls);
            var state = (await host.Get(id))!; Check.Equal(target, state.Scene.Id); Check.Equal(180L, state.ElapsedSeconds); Check.Equal(0, dice.Count);
            var root = host.Root; await host.DisposeAsync(); host = await Host.Start(root, dice: dice, configure: configure);
            host.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            Check.True((await Post<AdventureSessionView>(host, id, "adventure/actions", req)).Replayed);
            Check.Equal(6, model.Calls); Check.True(model.Requests.All(r => !Serialize(r).Contains("SECRET") && !Serialize(r).Contains("ARRIVAL-HOME")));
        }
        finally { await host.DisposeAsync(); }
    }
}
