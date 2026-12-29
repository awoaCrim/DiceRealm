using System.Net;
using System.Net.Http.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class HarnessFlowRepairTests
{
    public static async Task OneNarrationHoweverItIsWritten()
    {
        Check.Equal("门开了。\n\n里面很黑。", new NarrativeHarnessArgs(@"门开了。\n\n里面很黑。").PublicText());
        Check.Equal(@"门上刻着 C:\new。", new NarrativeHarnessArgs(@"门上刻着 C:\new。").PublicText());
        Check.Equal("门开了。\n\n里面很黑。", new NarrativeHarnessArgs("", Paragraphs: ["门开了。", "里面很黑。"]).PublicText()); // an older save
        Check.Equal("门开了。", new NarrativeHarnessArgs("门开了。", Paragraphs: ["门开了一条缝。"]).PublicText());
        Check.True(HarnessTools.All.Where(t => t.Name is "world_record" or "opening_commit").All(t => !t.InputSchema.GetRawText().Contains("paragraphs")));
        // What the players read is what the save holds and reads back.
        var model = new Model((_, _) => Tool("world_record", new NarrativeHarnessArgs(@"门开了。\n\n里面很黑。", [])));
        await using var host = await Host.Start(configure: Configure(model));
        var owner = await Create(host); var run = await Start(host, owner.Snapshot, "我推开门"); run = await Settled(host, owner.Snapshot.Id, run.Id);
        Check.True(run.Status == "completed", run.Status + "/" + run.Error); Check.Equal("门开了。\n\n里面很黑。", run.Text);
        Check.Equal(run.Text, host.App.Services.GetRequiredService<HarnessRunStore>().Read(owner.Snapshot.Id, PartyEngine.HostId, run.Id)!.Text);
    }
    public static async Task SceneCheckConsentRestartAndReplay()
    {
        var scene = TestContent.Document.Scenes.Single(s => s.Id == "harbor");
        var model = new Model((call, request) => call switch
        {
            1 => Tool("context_read", new { scope = "context", query = "伏击" }),
            // Contract 50+: an active check fixes its DC (with reason) before the player's consent.
            2 => Tool("check_request", new { ability = "wisdom", skill = "Perception", mode = "normal", dc = 12, reason = "码头嘈杂，辨别附近动静难度中等。", sourceId = scene.Id, quote = scene.Summary }),
            3 => Tool("world_record", new NarrativeHarnessArgs("承接真实检定；没有自动改变剧情事实。\n\n" + @"字面引用 C:\new\notes 和 \n 保留。", [])), 
            _ => throw new Exception("Repeated check/model call")
        });
        var dice = new SequenceDice(16);
        var configure = Configure(model, extra: b =>
        { b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); });
        var h = await Host.Start(dice: dice, configure: configure);
        try
        {
            var owner = await Create(h); string id = owner.Snapshot.Id;
            var run = await Start(h, owner.Snapshot, "我留在原地，仔细搜寻附近的动静。");
            run = await Settled(h, id, run.Id, 3000); Check.Equal("waiting", run.Status); Check.Equal("roll", run.Wait!.Kind);
            var snapshot = (await h.Get(id))!; Check.Equal(0, dice.Count); Check.Equal(0, snapshot.PendingRulings.Length);
            Check.True(snapshot.PendingRoll!.Available); Check.True(!snapshot.PendingRoll.Description.Contains(scene.Summary));
            var preview = snapshot.PendingRoll.Preview!;
            Check.Equal("wisdom", preview.Ability); Check.Equal("Perception", preview.Skill);
            Check.True(preview.HasDc && !preview.Opposed); Check.Equal(12, preview.Dc);
            var response = new RollResponseRequest(Id(), snapshot.Version, run.Wait.Id, "roll");
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: configure);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var rolled = await Post<ActionResponse>(h, id, "rolls/respond", response);
            Check.Equal(1, dice.Count); Check.Equal("check.resolve", rolled.Resolution.Kind); Check.True(rolled.Resolution.Check!.HasDc); Check.True(rolled.Resolution.Check.Success);
            Check.Equal(run.IntentId, rolled.Resolution.IntentId);
            Check.Equal(preview.Modifier, rolled.Resolution.Check.Modifier); Check.Equal(preview.Mode, rolled.Resolution.Check.Mode);
            var replay = await Post<ActionResponse>(h, id, "rolls/respond", response);
            Check.True(replay.Replayed); Check.Equal(1, dice.Count); Check.Equal(rolled.Snapshot.Version, replay.Snapshot.Version);
            await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), rolled.Snapshot.Version));
            run = await Settled(h, id, run.Id, 3000); Check.True(run.Status == "completed", "Run failed: " + run.Error + " calls=" + model.Calls); Check.Equal(3, model.Calls); Check.Equal(1, dice.Count);
            var activity = (await h.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{id}/activity"))!;
            Check.True(activity.Entries.Last(e => e.ActionId == run.IntentId).Steps!.Any(s => s.Result.Kind == "check.resolve"));
            Check.Equal("承接真实检定；没有自动改变剧情事实。\n\n" + @"字面引用 C:\new\notes 和 \n 保留。", run.Text);
            var saved = h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!;
            var original = saved.Steps.Last(s => s.ToolName == "world_record").ToolRequest!.Arguments;
            Check.True(StoryTextConverter.Of(original.GetProperty("narrative"))!.EndsWith(@"字面引用 C:\new\notes 和 \n 保留。", StringComparison.Ordinal));
        }
        finally { await h.DisposeAsync(); }
    }

    public static async Task AnEmptyPageIsNoAnswer()
    {
        var model = new Model((call, request) =>
        {
            if (call == 1) return Tool("world_record", new NarrativeHarnessArgs("", Complete: true));
            Check.True(request.Messages.Last(m => m.Role == "tool").Content.Contains("narrative_required"));
            return Tool("world_record", new NarrativeHarnessArgs("港口的风停了一瞬，没有人应声。", Complete: true));
        });
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h);
        var run = await Start(h, owner.Snapshot, "我朝码头喊了一声。"); run = await Settled(h, owner.Snapshot.Id, run.Id);
        Check.True(run.Status == "completed", run.Status + ":" + run.Error); Check.Equal(2, model.Calls); Check.Equal("港口的风停了一瞬，没有人应声。", run.Text);
    }
    public static async Task CheckBoundariesAndPassiveScore()
    {
        var dice = new SequenceDice(10); var model = new Model((_, _) => throw new Exception("No model calls"));
        await using var h = await Host.Start(dice: dice, configure: Configure(model)); var owner = await Create(h);
        string id = owner.Snapshot.Id; var game = h.App.Services.GetRequiredService<GameService>();
        var scene = TestContent.Document.Scenes.Single(s => s.Id == "harbor");
        async Task<HarnessToolOutcome> Call(HarnessCheckArgs args, string? run = null, string? command = null, string reason = "门口一带安静，目标是察觉动静，难度适中。")
        {
            var auth = await game.AuthorizeHarness(id, owner.AccessToken, default);
            var payload = System.Text.Json.Nodes.JsonNode.Parse(HarnessJson.Serialize(args))!.AsObject(); payload["reason"] = reason;
            return await game.HarnessTool(id, owner.AccessToken, auth.ActorId, run ?? Id(), "判断周围动静", auth.Version,
                command ?? Id(), "fixed-fixture", new("check_request", HarnessTests.Told("check_request", payload), "check"), [], default, auth.Profile, contextAlreadyRead: true);
        }
        var spec = new HarnessCheckArgs("wisdom", "Perception", "normal", scene.Id, scene.Summary, Dc: 12);
        int version = (await h.Get(id))!.Version;
        try { await Call(spec, reason: ""); throw new Exception("A numeric DC outside the quoted source needs the DM's reason"); }
        catch (GameException e) { Check.Equal("invalid_ruling_check", e.Code); } // a DC outside the quoted source needs the DM's reason
        Check.Equal(version, (await h.Get(id))!.Version); Check.Equal(0, dice.Count);
        var unopposed = await Call(spec with { Dc = null, Passive = true });
        using (var unopposedJson = System.Text.Json.JsonDocument.Parse(unopposed.Reply.Content))
        {
            var check = unopposedJson.RootElement.GetProperty("resolution").GetProperty("check");
            Check.True(!check.GetProperty("hasDc").GetBoolean()); Check.True(!check.GetProperty("success").GetBoolean());
        }
        version = (await h.Get(id))!.Version;
        foreach (var bad in new[] { spec with { Dc = 0 }, spec with { Skill = "Athletics" }, spec with { Quote = "not supplied" },
            spec with { SourceId = "causeway" }, spec with { Ability = "strength", Skill = "Athletics", Passive = true } })
        {
            try { await Call(bad); throw new Exception("Accepted invalid scene check"); }
            catch (GameException e) { Check.True(e.Code is "invalid_ruling_check" or "check_source_unavailable"); }
            Check.Equal(version, (await h.Get(id))!.Version); Check.Equal(0, dice.Count);
        }
        var store = h.App.Services.GetRequiredService<CampaignStore>(); int passive = 0;
        await store.Access(id, owner.AccessToken, true, c =>
        {
            PartyEngine.SetCharacter(c, c.ActingActorId, c.ActingCharacter with { Exhaustion = 1, Conditions = ["Poisoned"] });
            // An effect left to the host's judgement (a narrative spell) holds nothing up: no one comes to rule on it.
            c.PendingRulings.Add(new(Id(), "施放侦测魔法", "pending", "效果由主持判断。", c.ActingActorId, c.SceneId));
            passive = RulesEngine.PassivePerception(c.ActingCharacter);
            Check.Equal(10 + RulesEngine.TestModifier(c.ActingCharacter, "wisdom", "Perception", false) - 5, passive);
            Check.Equal(passive + 5, RulesEngine.PassivePerception(c.ActingCharacter, "advantage"));
            return Task.FromResult(true);
        }, default);
        string runId = Id(), commandId = Id();
        var result = await Call(spec with { Skill = "perception", Dc = null, Passive = true }, runId, commandId); // the name's case is no reason to ask again
        Check.True(result.Wait is null); Check.Equal(0, dice.Count);
        var replay = await Call(spec with { Dc = null, Passive = true }, runId, commandId); Check.Equal(result.Version, replay.Version);
        using var json = System.Text.Json.JsonDocument.Parse(result.Reply.Content); var payload = json.RootElement;
        Check.Equal(passive, payload.GetProperty("resolution").GetProperty("check").GetProperty("total").GetInt32());
        Check.Equal(0, payload.GetProperty("resolution").GetProperty("check").GetProperty("rolls").GetArrayLength());
        Check.True((await h.Get(id))!.PendingRoll is null);
        foreach (bool passiveAgain in new[] { true }) // a passive result does not block an explicit active check of the same task
        {
            try { await Call(spec with { Passive = passiveAgain, Dc = 5 }, runId); throw new Exception("Replaced settled passive task"); }
            catch (GameException e) { Check.Equal("check_already_requested", e.Code); }
        }
        string activeRun = Id();
        var active = await Call(spec, activeRun); Check.Equal("roll", active.Wait!.Kind); Check.Equal(0, dice.Count);
        var cancelled = await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), active.Version, active.Wait.Id, "cancel"));
        Check.Equal("cancelled", cancelled.Resolution.Status); Check.Equal(0, dice.Count);
        try { await Call(spec with { Passive = true, Dc = 5 }, activeRun); throw new Exception("Converted cancelled task to passive success"); }
        catch (GameException e) { Check.Equal("check_already_requested", e.Code); }
        await store.Access(id, owner.AccessToken, true, c =>
        {
            PartyEngine.SetCharacter(c, c.ActingActorId, c.ActingCharacter with { Exhaustion = 6, Conditions = [] });
            return Task.FromResult(true);
        }, default);
        try { await Call(spec); throw new Exception("Exhausted actor rolled"); }
        catch (GameException e) { Check.Equal("check_context_unavailable", e.Code); }
        Check.Equal(0, dice.Count);
    }

    public static async Task GroundedThresholdAndParagraphBoundaries()
    {
        const string basis = "洞口的机关需DC 12 Wisdom (Perception)才能察觉。";
        var document = TestContent.Document with { Scenes = TestContent.Document.Scenes.Select(s => s.Id == "harbor"
            ? s with { Summary = basis } : s).ToArray() };
        var dice = new SequenceDice(17);
        var model = new Model((_, _) => throw new Exception("No model expected"));
        var h = await Host.Start(dice: dice, configure: Configure(model));
        try
        {
            var owner = await Create(h, document); string id = owner.Snapshot.Id;
            var game = h.App.Services.GetRequiredService<GameService>();
            async Task<HarnessToolOutcome> ToolCall(string name, object args)
            {
                var auth = await game.AuthorizeHarness(id, owner.AccessToken, default);
                return await game.HarnessTool(id, owner.AccessToken, auth.ActorId, Id(), "观察洞口", auth.Version,
                    Id(), "explicit-grounding", new(name, HarnessTests.Told(name, args), "grounding"), [], default, auth.Profile, contextAlreadyRead: true);
            }
            int before = (await h.Get(id))!.Version;
            foreach (var bad in new[]
            {
                new NarrativeHarnessArgs("", [], Paragraphs: [""]),
                new NarrativeHarnessArgs("", [], Paragraphs: [" "]),
                new NarrativeHarnessArgs("", [], Paragraphs: [null!]),
                new NarrativeHarnessArgs("", [], Paragraphs: [new string('a', 4096), "b"])
            })
            {
                try { await ToolCall("world_record", bad); throw new Exception("Accepted invalid paragraph representation " + HarnessJson.Serialize(bad)); }
                catch (GameException e) { Check.True(e.Code is "harness_invalid_payload" or "invalid_world_memory"); }
                Check.Equal(before, (await h.Get(id))!.Version); Check.Equal(0, dice.Count);
            }
            var spec = new HarnessCheckArgs("wisdom", "Perception", "normal", "harbor", basis, Dc: 16);
            try { await ToolCall("check_request", spec); throw new Exception("Quoted DC12 accepted as DC16"); }
            catch (GameException e) { Check.Equal("check_source_unavailable", e.Code); }
            Check.Equal(before, (await h.Get(id))!.Version);
            var check = await ToolCall("check_request", spec with { Dc = 12 });
            Check.Equal("roll", check.Wait!.Kind); Check.Equal(0, dice.Count);
            var roll = new RollResponseRequest(Id(), check.Version, check.Wait.Id, "roll");
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: Configure(model));
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var resolved = await Post<ActionResponse>(h, id, "rolls/respond", roll);
            Check.Equal(1, dice.Count); Check.True(resolved.Resolution.Check!.HasDc); Check.Equal(12, resolved.Resolution.Check.Dc);
            Check.True(resolved.Resolution.Check.Success);
            var replay = await Post<ActionResponse>(h, id, "rolls/respond", roll); Check.True(replay.Replayed); Check.Equal(1, dice.Count);
        }
        finally { await h.DisposeAsync(); }
    }

    public static async Task NaturalApproachPlacesWithoutSecondConfirmation()
    {
        string mapId = "";
        var model = new Model((call, _) => call switch
        {
            1 or 2 => Tool("token_spawn", new { mapId, spawns = new[] { new { id = call == 1 ? Id() : "player", x = .36, y = .52 } } }),
            3 => Tool("world_record", new NarrativeHarnessArgs("已靠近目标，继续观察。", [])),
            _ => throw new Exception("Unexpected extra action")
        });
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h);
        string id = owner.Snapshot.Id; mapId = SharedBoardTests.Install(h, id).Id;
        var run = await Start(h, owner.Snapshot, "我上前仔细观察目标。"); run = await Settled(h, id, run.Id);
        Check.Equal("completed", run.Status); Check.Equal(3, model.Calls); Check.True((await h.Get(id))!.PendingIntent is null);
        var saved = h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!;
        var rejected = saved.Steps.First(s => s.Kind == "tool").Outcome!;
        Check.True(rejected.Reply.IsError); Check.Equal(owner.Snapshot.Version, rejected.Version);
        Check.True(rejected.Reply.Content.Contains("Nothing was saved") && rejected.Reply.Content.Contains("=player")); // and who can be placed
        var board = (await h.Http.GetFromJsonAsync<BoardView>($"/api/v1/campaigns/{id}/maps/{mapId}/board"))!;
        Check.Equal(.36, board.Tokens.Single().X); Check.Equal(.52, board.Tokens.Single().Y);
        Check.Equal(0, board.RecentOperations.Length);
    }

    // The script's fight waits at the harbor: the host may set its foes out, once each, but does not lay the fight out by hand.
    public static async Task OneIdSaysWhoIsPlaced()
    {
        string mapId = "", character = "";
        var harbor = TestContent.Document.Scenes.Single(s => s.Id == "harbor") with { Encounter = new() { Id = "dock-watch", Title = "码头哨兵", StartLabel = "与哨兵交战", Mode = "standard-2024", Nonlethal = false,
            Enemies = [TestMonsters.Enemy("monster:xmm:goblin-warrior", "独眼", 4, 1) with { Id = "w1", Kind = "地精哨兵" }], Victory = new("哨兵倒下了。", []) } };
        var document = TestContent.Document with { Scenes = TestContent.Document.Scenes.Select(s => s.Id == "harbor" ? harbor : s).ToArray() };
        var model = new Model((call, request) =>
        {
            string last = request.Messages.LastOrDefault(m => m.Role == "tool")?.Content ?? "";
            if (call is 1 or 2) return Tool("token_spawn", new { mapId, spawns = new object[] { new { id = character, x = .3, y = .4 }, new { id = "w1", x = .5 + call * .1, y = .4 }, new { name = "塞缪尔", x = .1, y = .1 } }.Take(call == 1 ? 3 : 2) });
            if (call == 3) return Tool("encounter_prepare", new HarnessEncounterPrepare(mapId, "harbor", harbor.Summary, "哨兵站在栈桥上。", [new("monster:xmm:goblin-warrior", "独眼", "engage", .6, .4)], [], "dock-watch"));
            // Nor is it made anew, or searched as one the host prepared: the reason says what does work.
            Check.True(last.Contains("encounter_is_written") && last.Contains("actions_propose") && last.Contains("hideDc"), last);
            if (call == 4) return Tool("encounter_prepare", new HarnessEncounterPrepare(mapId, "harbor", harbor.Summary, "哨兵站在栈桥上。", [new("monster:xmm:goblin-warrior", "独眼", "engage", .6, .4)], []));
            if (call == 5) return Tool("check_request", new { ability = "wisdom", skill = "Perception", encounterId = "dock-watch", sourceId = "harbor", quote = harbor.Summary, reason = "看看哨兵藏在哪", mode = "normal" });
            return Tool("world_record", new NarrativeHarnessArgs("哨兵在栈桥上来回走动。", []));
        });
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h, document);
        string id = owner.Snapshot.Id; mapId = SharedBoardTests.Install(h, id).Id; character = owner.Snapshot.Character!.Id;
        var run = await Start(h, owner.Snapshot, "我打量栈桥上的哨兵。"); run = await Settled(h, id, run.Id);
        Check.True(run.Status == "completed", run.Status + "/" + run.Error); Check.Equal(6, model.Calls);
        var tokens = (await h.Http.GetFromJsonAsync<BoardView>($"/api/v1/campaigns/{id}/maps/{mapId}/board"))!.Tokens;
        Check.Equal(3, tokens.Length); Check.Equal(.7, tokens.Single(t => t.Name == "独眼").X); Check.True(tokens.Any(t => t.ActorId == "player") && tokens.Any(t => t.Name == "塞缪尔"));
    }

    // However long the host looks things up, the players are told something before the requests run out.
    public static async Task TheLastRequestsAreForTelling()
    {
        var model = new Model((_, request) =>
        {
            if (request.Tools.Any(t => t.Name == "context_read")) return Tool("context_read", new { scope = "scene" });
            Check.True(request.Tools.All(t => t.Name is "world_record" or "actions_propose" or "ask_player")); Check.True(request.Messages.Last().Content.Contains("wrapUp"));
            return Tool("world_record", new NarrativeHarnessArgs("雾里什么也没有出现。", []));
        });
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h);
        var run = await Start(h, owner.Snapshot, "我盯着雾里看。"); run = await Settled(h, owner.Snapshot.Id, run.Id);
        Check.True(run.Status == "completed", run.Status + "/" + run.Error); Check.Equal(14, model.Calls); Check.Equal("雾里什么也没有出现。", run.Text);
    }
}
