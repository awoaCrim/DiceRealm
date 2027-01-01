using System.Net;
using System.Net.Http.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class AdventureOpeningTests
{
    private static AdventureDocument Document => new()
    {
        Id = "opening-fixture", Version = "1", Name = "开场隔离夹具", StartSceneId = "main",
        Opening = new("main", ["far", "near"]),
        Scenes = [
            new() { Id = "main", Title = "主线入口", Summary = "未接受的委托所在地", Arrival = "前方是通往山谷的道路。" },
            new() { Id = "far", Title = "远处驿站", Arrival = "远处驿站公共厅。", SafeRest = true, Exits = [new("main", new(), 600)] },
            new() { Id = "near", Title = "附近旅店", Summary = "旅店公共厅，老板正在柜台后接待客人。", Arrival = "旅店公共厅里，老板站在柜台后。门外通向山谷的道路上行人不多。老板正询问是否有人愿意听一件委托。", SafeRest = true, Exits = [new("main", new(), 60)] }
        ],
        InitialKnowledge = [new("secret", "clue", "主持秘密", "HOST_OPENING_SECRET", "near", "host")]
    };
    // The table gathers without a word from the model; the captain begins once, for everybody; whoever comes later is told nothing anew.
    public static async Task OneSharedOpeningBegunByTheCaptain()
    {
        var model = new Model((call, request) =>
        {
            if (call > 1)
            {
                var frame = HarnessExecutionProtocolTests.Frame(request);
                bool guides = frame.GetProperty("workingContext").GetProperty("guidance").GetString()!.Contains("开场之后才加入的");
                Check.Equal(call == 2, guides);
                // What everybody read before setting out goes on being known to the host.
                Check.Equal("每人 10 金币", frame.GetProperty("brief")[0].GetProperty("text").GetString());
                return Tool("world_record", new NarrativeHarnessArgs(call == 2 ? "Late从门外走进来，在柜台边停下。" : "老板点了点头。", []));
            }
            // An errand of its own: its rules, the public facts, one tool. No state of play, no host's book, nothing hidden.
            Check.Equal(HarnessRuleBook.Opening, request.System); Check.Equal("", request.Rules);
            Check.Equal("opening_commit", string.Join(',', request.Tools.Select(t => t.Name)));
            Check.Equal(1, request.Messages.Length); Check.Equal(0, request.Messages[0].Images?.Length ?? 0);
            string payload = request.Messages[0].Content;
            Check.True(!payload.Contains("HOST_OPENING_SECRET") && !payload.Contains("execution_state") && !payload.Contains("memory"));
            using var json = System.Text.Json.JsonDocument.Parse(payload); var task = json.RootElement.GetProperty("opening");
            Check.Equal(Document.Scenes[2].Arrival, task.GetProperty("scene").GetString());
            Check.Equal("报酬", task.GetProperty("brief")[0].GetProperty("label").GetString());
            Check.Equal(2, task.GetProperty("party").GetArrayLength());
            return Tool("opening_commit", new OpeningNarrativeArgs("旅店公共厅里，老板抬头看向来客。"));
        });
        var dice = new SequenceDice();
        var h = await Host.Start(dice: dice, configure: Configure(model, extra: b =>
        {
            b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry();
            b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>();
        }));
        try
        {
            var owner = await Create(h, Document with { Opening = new("main", ["far", "near"], [new("报酬", "每人 10 金币")], ["main"]) }); string id = owner.Snapshot.Id;
            // What the brief names, whoever has read it knows by name.
            await GameSaveTests.Mutate(h, owner, c => { Check.Equal(Adventure.PlaceName(c, "main"), Revealed.PublicPlace(c, "main")); Check.Equal(Revealed.Unfamiliar, Revealed.PublicPlace(c, "far")); });
            Check.Equal("near", owner.Snapshot.Scene.Id); Check.True(owner.Snapshot.Opening!.Needed);
            var guest = await HarnessBoundaryTests.Guest(h, owner); string guestId = guest.Snapshot.Party!.SelfActorId;
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken); await h.Get(id); // the owner has the page open
            async Task Ready(bool ready) => (await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/adventure/ready", new OpeningReadyRequest(ready))).EnsureSuccessStatusCode();
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
            await Ready(true); await Ready(true);
            var gathering = (await h.Get(id))!.Opening!;
            Check.Equal(PartyEngine.HostId, gathering.Captain); Check.Equal(guestId, string.Join(',', gathering.Ready!)); Check.Equal("每人 10 金币", gathering.Brief!.Single().Text);
            await Ready(false); Check.Equal(0, (await h.Get(id))!.Opening!.Ready!.Length);
            var early = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/adventure/opening", new StartOpeningRequest(Id(), (await h.Get(id))!.Version));
            Check.Equal(HttpStatusCode.Conflict, early.StatusCode); Check.True((await early.Content.ReadAsStringAsync()).Contains("opening_captain"));
            Check.Equal(0, model.Calls); // joining, reading, getting ready: the model is not asked
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var before = (await h.Get(id))!;
            // Nobody has to be ready, and a page a version behind may still begin.
            var request = new StartOpeningRequest(Id(), before.Version - 1);
            var accepted = await Post<AdventureSessionView>(h, id, "adventure/opening", request);
            var run = await Settled(h, id, accepted.SessionId, 3000);
            Check.True(run.Status == "completed", run.Status + "/" + run.Error); Check.True(run.Opening);
            var after = (await h.Get(id))!;
            Check.Equal(before.Version + 1, after.Version); Check.Equal(before.ElapsedSeconds, after.ElapsedSeconds); Check.Equal(0, dice.Count);
            Check.Equal(HarnessJson.Serialize(before.Facts), HarnessJson.Serialize(after.Facts));
            Check.True(!after.Opening!.Needed && after.Opening.Fresh && after.Opening.Captain is null && after.Opening.Ready is null); Check.Equal("每人 10 金币", after.Opening.Brief!.Single().Text);
            var activity = (await h.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{id}/activity?after=0&limit=100"))!;
            Check.True(activity.Entries.All(e => e.Kind != "story.opening"), "Opening is not a player action root");
            Check.True((await Post<AdventureSessionView>(h, id, "adventure/opening", request)).Replayed);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
            Check.Equal(after.Opening.PublicText, (await h.Get(id))!.Opening!.PublicText); Check.True(!(await h.Get(id))!.Opening!.Needed);
            // A late arrival reads what is there; the host brings them in with their own first action.
            var late = await HarnessBoundaryTests.Guest(h, owner);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", late.AccessToken);
            var arrived = (await h.Get(id))!; Check.True(!arrived.Opening!.Needed); Check.Equal(after.Opening.PublicText, arrived.Opening.PublicText); Check.Equal(1, model.Calls);
            foreach (string words in new[] { "我跟老板打招呼", "我再问一句" })
            {
                var spoken = await HarnessTests.Start(h, (await h.Get(id))!, words);
                Check.Equal("completed", (await Settled(h, id, spoken.Id, 3000)).Status);
            }
            Check.Equal(3, model.Calls);
            string root = h.Root; await h.DisposeAsync();
            h = await Host.Start(root, configure: Configure(model, extra: b => b.Configuration["Harness:Enabled"] = "false"));
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            Check.True((await Post<AdventureSessionView>(h, id, "adventure/opening", request)).Replayed);
            Check.Equal(after.Opening.PublicText, (await h.Get(id))!.Opening!.PublicText);
        }
        finally { await h.DisposeAsync(); }
    }
    // An adventure without a brief of its own is introduced by what everybody knows; what is the host's stays out.
    public static void BriefFallsBackToPublicKnowledge()
    {
        var c = TestContent.Campaign();
        c.Adventure = Document with { InitialKnowledge = [.. Document.InitialKnowledge!, new("open", "quest", "口信", "有人约你们在旅店见面。", "near", "public")] };
        Check.Equal("口信", AdventureOpenings.Brief(c).First().Label);
        Check.True(AdventureOpenings.Brief(c).All(b => !b.Text.Contains("HOST_OPENING_SECRET")));
    }
    public static async Task FailedOpeningIsDiscoverableWithoutAutomaticRetry()
    {
        var model = new Model((_, _) => Text("没有使用开场提交工具。"));
        var h = await Host.Start(configure: Configure(model));
        try
        {
            var owner = await Create(h, Document); var request = new StartOpeningRequest(Id(), owner.Snapshot.Version);
            var accepted = await Post<AdventureSessionView>(h, owner.Snapshot.Id, "adventure/opening", request);
            var run = await Settled(h, owner.Snapshot.Id, accepted.SessionId);
            Check.Equal("failed", run.Status); Check.Equal("opening_commit_required", run.Error);
            Check.True((await h.Get(owner.Snapshot.Id))!.Opening!.Needed); Check.Equal(1, model.Calls);
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, configure: Configure(model));
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var board = (await h.Http.GetFromJsonAsync<AdventureBoard>($"/api/v1/campaigns/{owner.Snapshot.Id}/adventure"))!;
            Check.True(board.Sessions.Single().Opening); Check.Equal("failed", board.Sessions.Single().Phase);
            Check.True((await Post<AdventureSessionView>(h, owner.Snapshot.Id, "adventure/opening", request)).Replayed);
            Check.Equal(1, model.Calls);
        }
        finally { await h.DisposeAsync(); }
    }
    public static async Task OpeningCannotExecuteActionsOrRewritePublic()
    {
        var model = new Model((_, _) => throw new Exception("Direct boundary tests never call model"));
        await using var h = await Host.Start(configure: Configure(model));
        var owner = await Create(h, Document); string id = owner.Snapshot.Id;
        var guest = await HarnessBoundaryTests.Guest(h, owner);
        var game = h.App.Services.GetRequiredService<GameService>();
        async Task<HarnessToolOutcome> Call(string token, string name, object args, bool opening = true)
        {
            var auth = await game.AuthorizeHarness(id, token, default);
            return await game.HarnessTool(id, token, auth.ActorId, Id(), HarnessOpenings.Input, auth.Version, Id(), Id(),
                new(name, HarnessJson.Element(args), "fixture"), [], default, auth.Profile, contextAlreadyRead: true, opening: opening);
        }
        async Task Reject(Func<Task> operation)
        { try { await operation(); throw new Exception("Expected rejection"); } catch (GameException e) { Check.True(e.Code is "harness_tool_unavailable" or "harness_invalid_payload" or "opening_completed"); } }
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        var before = (await h.Get(id))!;
        var travel = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/actions", new ActionRequest(Id(), before.Version, "travel", "main", ""));
        Check.Equal(HttpStatusCode.Conflict, travel.StatusCode);
        Check.True((await travel.Content.ReadAsStringAsync()).Contains("opening_required"));
        Check.Equal(before.Version, (await h.Get(id))!.Version);
        await Reject(() => Call(owner.AccessToken, "world_record", new NarrativeHarnessArgs("假装已经答应", [])));
        await Reject(() => Call(owner.AccessToken, "opening_commit", new OpeningNarrativeArgs("现场"), opening: false));
        await Reject(() => Call(owner.AccessToken, "opening_commit", new OpeningNarrativeArgs("  ")));
        await Call(owner.AccessToken, "opening_commit", new OpeningNarrativeArgs("共同现场"));
        await Reject(() => Call(owner.AccessToken, "opening_commit", new OpeningNarrativeArgs("重写")));
        await Reject(() => Call(guest.AccessToken, "opening_commit", new OpeningNarrativeArgs("另一位旅人推门进来。")));
        Check.Equal("共同现场", (await h.Get(id))!.Opening!.PublicText);
        var legacy = game.Create(new CreateCampaignRequest("旧引擎显式开局配置", "旧玩家", Adventure: Document, Prompts: TestContent.Prompts, StartImmediately: true, Build: FullCreationTests.Named("旧玩家")));
        Check.True(legacy.Snapshot.Opening is null, "Legacy content must not wait for an unavailable Harness opening");
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", legacy.AccessToken);
        Check.Equal("main", (await h.Act(legacy.Snapshot, "travel", "main")).Snapshot.Scene.Id);
        Check.Equal(0, model.Calls);
        var wrong = Document with { Opening = new("main", ["far"]) };
        Check.Equal("far", AdventureOpenings.SelectScene(wrong));
        var tied = Document with { Scenes = Document.Scenes.Select(s => s.Id == "far" ? s with { Exits = [new("main", new(), 60)] } : s).ToArray() };
        Check.Equal("far", AdventureOpenings.SelectScene(tied));
        Check.Equal(Document.StartSceneId, AdventureOpenings.SelectScene(Document with { Opening = null }));
        var blocked = Document with { Scenes = Document.Scenes.Select(s => s with { Exits = [] }).ToArray() };
        try { ContentValidator.Validate(blocked); throw new Exception("Disconnected opening accepted"); }
        catch (GameException e) { Check.Equal("invalid_content", e.Code); }
    }
}
