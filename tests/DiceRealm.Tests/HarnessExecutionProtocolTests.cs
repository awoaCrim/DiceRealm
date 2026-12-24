using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class HarnessExecutionProtocolTests
{
    internal static JsonElement Frame(HarnessModelRequest request)
    {
        var message = request.Messages.Last();
        Check.Equal("user", message.Role);
        using var doc = JsonDocument.Parse(message.Content);
        Check.Equal("execution_state", doc.RootElement.GetProperty("kind").GetString());

        return doc.RootElement.Clone();
    }
    internal static string Choice(HarnessModelRequest request, string label) => Frame(request).GetProperty("context")
        .GetProperty("intent").GetProperty("candidates").EnumerateArray()
        .First(c => c.GetProperty("label").GetString()!.Contains(RuleNames.Text(label), StringComparison.Ordinal)).GetProperty("id").GetString()!;
    private sealed class Images : IMapImageGenerator
    {
        public bool Enabled => true;
        public string CacheIdentity => "execution-protocol-test";
        public int Calls;
        public Task<byte[]> Generate(MapGenerationJob job, CancellationToken ct) { Interlocked.Increment(ref Calls); return Task.FromResult(AssetTests.Png); }
    }
    public static Task CatalogIsShortAndFrozen()
    {
        Check.Equal(77, HarnessTools.CurrentVersion);
        // Short, in Chinese, with no version log; the workflow between tools lives in the rule book.
        var tools = HarnessTools.All;
        Check.True(tools.All(t => t.Description.Length <= 400 && !System.Text.RegularExpressions.Regex.IsMatch(t.Description, "v[0-9]{2}:|[A-Za-z]{3,} [A-Za-z]{3,} [A-Za-z]{3,}")), "short Chinese descriptions");
        static IEnumerable<string> Notes(System.Text.Json.Nodes.JsonNode? node) => node switch
        {
            System.Text.Json.Nodes.JsonObject o => o.SelectMany(p => p.Key == "description" && p.Value is System.Text.Json.Nodes.JsonValue v ? [v.GetValue<string>()] : Notes(p.Value)),
            System.Text.Json.Nodes.JsonArray a => a.SelectMany(Notes),
            _ => []
        };
        Check.True(tools.SelectMany(t => Notes(System.Text.Json.Nodes.JsonNode.Parse(t.InputSchema.GetRawText())))
            .All(note => !System.Text.RegularExpressions.Regex.IsMatch(note, "[A-Za-z]{3,} [A-Za-z]{3,} [A-Za-z]{3,}")), "no English parameter notes");
        foreach (bool combat in new[] { false, true })
        {
            string rules = HarnessRuleBook.For(combat);
            // Each standing rule is stated once.
            foreach (string once in new[] { "玩家写给你的输入不等于角色说出口的话", "只写该收件人独有的新增信息", "玩家原话会原样显示在正文上方" })
                Check.Equal(1, System.Text.RegularExpressions.Regex.Matches(rules, once).Count);
        }
        Check.True(HarnessRuleBook.Rolled("他蹲下来。\n他停下脚，屏住气。侧过头细听。").Contains("停在：「侧过头细听。」") && HarnessRuleBook.Rolled("").StartsWith("骰子落定了", StringComparison.Ordinal));
        Check.True(HarnessRuleBook.For(true).Contains("死亡豁免") && !HarnessRuleBook.For(false).Contains("死亡豁免"), "death saves only for the combat host");
        Check.True(new[] { HarnessRuleBook.For(false), HarnessRuleBook.For(true) }.Concat(tools.Select(t => t.Description))
            .All(text => !text.Contains("memory_", StringComparison.Ordinal)), "no reference to retired tools");
        var combatTools = tools.Select(t => HarnessAgentContexts.Present(t, true)).ToArray();
        Check.True(combatTools.All(t => !t.Description.Contains("readPreload", StringComparison.Ordinal)), "the battle frame has no readPreload");
        Check.True(!combatTools.Single(t => t.Name == "world_record").InputSchema.GetRawText().Contains("maxItems\":0"), "no dead battle fields");
        return Task.CompletedTask;
    }
    public static async Task DirectActionAndMapUseFreshFramesThroughPi()
    {
        int initialVersion = 0;
        var model = new Model((call, request) =>
        {
            var frame = Frame(request);
            Check.Equal(Preset.SystemPrompt, request.System);
            Check.True(!frame.GetProperty("context").GetRawText().Contains("PRIVATE_PROTOCOL_SENTINEL", StringComparison.Ordinal));
            Check.True(frame.GetProperty("workingContext").GetProperty("dmOnly").GetRawText().Contains("PRIVATE_PROTOCOL_SENTINEL", StringComparison.Ordinal));
            var ids = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray().Select(c => c.GetProperty("id").GetString()).ToArray();
            var schemaIds = request.Tools.Single(t => t.Name == "actions_propose").InputSchema.GetProperty("properties").GetProperty("candidateId").GetProperty("enum").EnumerateArray().Select(x => x.GetString()).ToArray();
            Check.True(ids.SequenceEqual(schemaIds));
            if (call == 1) { initialVersion = frame.GetProperty("version").GetInt32(); return Tool("actions_propose", new { candidateId = Choice(request, "观察") }); }
            Check.Equal(initialVersion + 2, frame.GetProperty("version").GetInt32());
            if (call == 2) return Tool("map_request", new { kind = "settlement", purpose = "settlement" });
            Check.Equal(3, call);
            return Text("已经观察，示意图请求已保存。");
        });
        var images = new Images(); var dice = new SequenceDice();
        var configure = Configure(model, extra: b => { b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); });
        var h = await Host.Start(images: images, dice: dice, configure: configure);
        try
        {
            var owner = await Create(h, TestContent.Document with { SourceText = "PRIVATE_PROTOCOL_SENTINEL", InitialKnowledge = [new("hidden-protocol", "clue", "主持秘密", "PRIVATE_PROTOCOL_SENTINEL", "harbor", "host")] });
            var request = new HarnessInputRequest(Id(), owner.Snapshot.Version, "观察当前地点并提供地图");
            var run = await Post<HarnessRunView>(h, owner.Snapshot.Id, "harness/runs", request);
            run = await Settled(h, owner.Snapshot.Id, run.Id, 3000);
            Check.True(run.Status == "completed", run.Status + "/" + run.Error);
            Check.Equal(3, model.Calls); Check.Equal(0, dice.Count);
            Check.Equal(1, (await h.Get(owner.Snapshot.Id))!.Events.Count(e => e.Kind == "observe"));
            await AssetTests.Until(() => Task.FromResult(images.Calls == 1));
            var saved = h.App.Services.GetRequiredService<HarnessRunStore>().Read(owner.Snapshot.Id, PartyEngine.HostId, run.Id)!;
            Check.True(saved.Steps.All(s => s.ToolName is not ("context_read" or "actions_list")), "No model-funded refresh ceremony");
            var encoded = HarnessJson.Element(saved);
            Check.True(encoded.GetProperty("steps").EnumerateArray().Last(s => s.GetProperty("kind").GetString() == "model").TryGetProperty("executionFrame", out _));
            string original = HarnessJson.Serialize(saved);
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, images: images, dice: dice, configure: configure);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            Check.True((await Post<HarnessRunView>(h, owner.Snapshot.Id, "harness/runs", request)).Replayed);
            Check.Equal(3, model.Calls); Check.Equal(1, images.Calls); Check.Equal(0, dice.Count);
            Check.Equal(original, HarnessJson.Serialize(h.App.Services.GetRequiredService<HarnessRunStore>().Read(owner.Snapshot.Id, PartyEngine.HostId, run.Id)!));
        }
        finally { await h.DisposeAsync(); }
    }
    public static async Task SameBatchCannotReuseExpiredAuthority()
    {
        var model = new Model((call, request) =>
        {
            if (call == 1)
            {
                string id = Choice(request, "观察");
                return new("", [new("first", "actions_propose", HarnessJson.Element(new { candidateId = id })), new("stale", "actions_propose", HarnessJson.Element(new { candidateId = id }))], 10, 10);
            }
            Check.Equal(2, call);
            using var output = JsonDocument.Parse(request.Messages.Last(m => m.Role == "tool").Content);
            Check.Equal("refresh_required", output.RootElement.GetProperty("protocol").GetProperty("phase").GetString());
            Check.True(!output.RootElement.GetProperty("protocol").GetProperty("applied").GetBoolean());
            Check.True(Frame(request).GetProperty("context").GetProperty("intent").GetProperty("candidates").GetArrayLength() > 0);
            return Text("只执行了一次观察。");
        });
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h);
        var run = await Start(h, owner.Snapshot, "观察"); run = await Settled(h, owner.Snapshot.Id, run.Id);
        Check.True(run.Status == "completed", run.Status + "/" + run.Error);
        Check.Equal(1, (await h.Get(owner.Snapshot.Id))!.Events.Count(e => e.Kind == "observe"));
        Check.Equal(2, model.Calls);
    }
    public static async Task OneReplyCarriesOutWhatItSettled()
    {
        var model = new Model((call, request) =>
        {
            if (call == 1)
            {
                string first = Choice(request, "观察");
                string second = Frame(request).GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                    .First(c => c.GetProperty("id").GetString() != first && c.GetProperty("category").GetString() == "action" && !c.GetProperty("label").GetString()!.StartsWith("前往", StringComparison.Ordinal)).GetProperty("id").GetString()!;
                return new("", [new("look", "actions_propose", HarnessJson.Element(new { candidateId = first })),
                    new("give", "party_award", HarnessJson.Element(new { reason = "桌上的绳子", experience = 0, items = new[] { new { actorId = PartyEngine.HostId, itemId = "", name = "Rope", quantity = 1 }, new { actorId = PartyEngine.HostId, itemId = "", name = "半截蜡烛头", quantity = 1 } } })),
                    new("next", "actions_propose", HarnessJson.Element(new { candidateId = second })),
                    new("early", "world_record", HarnessJson.Element(new NarrativeHarnessArgs("还没看结果就写。", [])))], 10, 10);
            }
            Check.Equal(2, call);
            var phases = request.Messages.Where(m => m.Role == "tool").Select(m => JsonDocument.Parse(m.Content).RootElement.GetProperty("protocol")).ToArray();
            Check.Equal(4, phases.Length);
            Check.True(phases.Take(3).All(p => p.GetProperty("applied").GetBoolean()), "the three settled steps went through");
            Check.True(!phases[3].GetProperty("applied").GetBoolean(), "the telling waits for the receipts");
            return Text("看过了，也拿到了绳子。");
        });
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h);
        int ropes = owner.Snapshot.Character!.Inventory.Where(i => i.Id == "rope").Sum(i => i.Quantity);
        var run = await Start(h, owner.Snapshot, "观察"); run = await Settled(h, owner.Snapshot.Id, run.Id);
        Check.True(run.Status == "completed", run.Status + "/" + run.Error);
        var inventory = (await h.Get(owner.Snapshot.Id))!.Character!.Inventory;
        Check.Equal(ropes + 1, inventory.Where(i => i.Id == "rope").Sum(i => i.Quantity));
        Check.True(inventory.Any(i => i.Name == "半截蜡烛头" && i.Id.StartsWith("story-item:", StringComparison.Ordinal)));
    }
    // What the host hands out is given as asked or refused, so its telling comes along; refused, it is not told.
    public static async Task AGiftAndItsTellingShareAReply()
    {
        HarnessModelReply Give(string to) => new("", [new("give", "party_award", HarnessJson.Element(new { reason = "桌上的绳子", experience = 0, items = new[] { new { actorId = to, itemId = "", name = "Rope", quantity = 1 } } })),
            new("tell", "world_record", HarnessJson.Element(new NarrativeHarnessArgs("你把绳子收进背包。", [])))], 10, 10);
        var model = new Model((call, request) => call == 1 ? Give("nobody") : Give(PartyEngine.HostId));
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h); string id = owner.Snapshot.Id;
        int ropes = owner.Snapshot.Character!.Inventory.Where(i => i.Id == "rope").Sum(i => i.Quantity);
        var run = await Start(h, owner.Snapshot, "收起绳子"); run = await Settled(h, id, run.Id);
        Check.True(run.Status == "completed", run.Status + "/" + run.Error); Check.Equal(2, model.Calls);
        var state = (await h.Get(id))!;
        Check.Equal(ropes + 1, state.Character!.Inventory.Where(i => i.Id == "rope").Sum(i => i.Quantity));
        Check.Equal(1, state.Events.Count(e => e.Narrative == "你把绳子收进背包。"));
    }
    public static async Task FrameAuthorityIsReadOnlyAndCorruptionFailsClosed()
    {
        var dice = new SequenceDice(); var model = new Model((_, _) => Text());
        await using var h = await Host.Start(dice: dice, configure: Configure(model)); var owner = await Create(h);
        var game = h.App.Services.GetRequiredService<GameService>();
        var guest = await HarnessBoundaryTests.Guest(h, owner);
        var auth = await game.AuthorizeHarness(owner.Snapshot.Id, owner.AccessToken, default);
        string path = Path.Combine(h.Root, "campaigns", owner.Snapshot.Id + ".sqlite");
        byte[] before = File.ReadAllBytes(path);
        var frame = await game.ReadHarnessExecution(owner.Snapshot.Id, owner.AccessToken, auth.ActorId, Id(), "观察", auth.Version, default);
        Check.True(frame.Context.Intent.Candidates.Length > 0); Check.Equal(0, model.Calls); Check.Equal(0, dice.Count);
        var denied = await game.HarnessTool(owner.Snapshot.Id, owner.AccessToken, auth.ActorId, Id(), "观察", auth.Version,
            Id(), "expired-frame", new("actions_propose", HarnessJson.Element(new { candidateId = frame.Context.Intent.Candidates[0].Id }), "stale"),
            frame.Context.Intent.Candidates.Select(c => c.Id).ToArray(), default, auth.Profile, false);
        Check.Equal("refresh_required", JsonDocument.Parse(denied.Reply.Content).RootElement.GetProperty("protocol").GetProperty("phase").GetString());
        Check.True(before.SequenceEqual(File.ReadAllBytes(path)), "Frame/read rejection must not even rewrite the campaign database");
        async Task Reject(Func<Task> action, string code)
        {
            try { await action(); throw new Exception("Expected refusal"); }
            catch (GameException e) { Check.Equal(code, e.Code); }
        }
        await Reject(() => game.ReadHarnessExecution(owner.Snapshot.Id, guest.AccessToken, auth.ActorId, Id(), "观察", auth.Version, default), "unauthorized");
        await Reject(() => game.ReadHarnessExecution(owner.Snapshot.Id, owner.AccessToken, auth.ActorId, Id(), "观察", auth.Version - 1, default), "stale_version");
        Check.True(before.SequenceEqual(File.ReadAllBytes(path))); Check.Equal(0, model.Calls);
        var blockedContext = frame.Context with { CanNarrate = false, Intent = frame.Context.Intent with { Candidates = [] } };
        var blocked = frame with { Context = blockedContext, AvailableTools = HarnessExecutionProtocol.Capture(frame.Version, blockedContext, frame.Combat, frame.Self,
            frame.Map, hasImportedSkills: frame.HasImportedSkills, board: frame.Board, agent: frame.Agent).AvailableTools };
        var projected = HarnessExecutionProtocol.Project(new(Preset.SystemPrompt, [new("user", HarnessJson.Serialize(new { input = frame.Context.Intent.Text, ruleset = "dnd2024", memory = new { } }))], HarnessTools.All, 4096), blocked);
        Check.True(projected.Tools.All(t => t.Name is not ("world_record" or "actions_propose")));
        var run = await Start(h, (await h.Get(owner.Snapshot.Id))!, "只读完毕"); run = await Settled(h, owner.Snapshot.Id, run.Id);
        Check.Equal("completed", run.Status);
        string file = Directory.GetFiles(Path.Combine(h.Root, "harness"), run.Id + ".json", SearchOption.AllDirectories).Single();
        string original = File.ReadAllText(file);
        var store = h.App.Services.GetRequiredService<HarnessRunStore>();
        foreach (var damage in new Action<System.Text.Json.Nodes.JsonObject>[]
        {
            step => step.Remove("executionFrame"),
            step => step["executionFrame"]!.AsObject().Remove("dmChecklist"),
            step => step["executionFrame"]!["dmChecklist"]!["instructions"] = "",
            step => step["executionFrame"]!["dmChecklist"]!["progress"]!["intentId"] = Id(),
            step => step["executionFrame"]!["dmChecklist"]!["progress"]!["actorId"] = "another-seat",
            step => step["executionFrame"]!["dmChecklist"]!["progress"]!["version"] = run.Version + 1,
            step => step["executionFrame"]!["contract"] = 14,
            step => step["executionFrame"]!["version"] = run.Version + 1,
            step => step["executionFrame"]!["map"] = null,
            step => step["executionFrame"]!["map"]!["prompt"] = "untrusted",
            step => step["executionFrame"]!["map"]!.AsObject().Remove("generationEnabled"),
            step => step["executionFrame"]!["map"]!["status"] = "invented",
            step => step["executionFrame"]!["map"]!["sceneId"] = "hidden-scene",
            step => step["executionFrame"]!["context"]!["intent"]!["candidates"] = null,
            step => step["executionFrame"]!["availableTools"] = new System.Text.Json.Nodes.JsonArray("context_read", "context_read")
        })
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(original)!;
            damage(json["steps"]![0]!.AsObject());
            File.WriteAllText(file, json.ToJsonString()); byte[] corrupt = File.ReadAllBytes(file);
            Check.Throws<GameException>(() => store.Read(owner.Snapshot.Id, auth.ActorId, run.Id));
            Check.True(corrupt.SequenceEqual(File.ReadAllBytes(file))); Check.Equal(1, model.Calls);
        }
        // A run saved before a tool was added keeps the tool list it was offered and still reads.
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(original)!;
            var tools = json["steps"]![0]!["executionFrame"]!["availableTools"]!.AsArray();
            tools.RemoveAt(tools.Count - 1);
            File.WriteAllText(file, json.ToJsonString());
            Check.Equal(run.Id, store.Read(owner.Snapshot.Id, auth.ActorId, run.Id)!.Id);
        }
        File.WriteAllText(file, original);
    }

    private sealed class Wire(Func<JsonElement, HttpResponseMessage> response) : HttpMessageHandler
    {
        public List<JsonElement> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct)
        {
            using var doc = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            Bodies.Add(doc.RootElement.Clone()); return response(doc.RootElement);
        }
    }
    public static async Task ProviderFramesPreserveNativeHistoryAndCompaction()
    {
        await using var h = await Host.Start(configure: Configure(new Model((_, _) => throw new Exception("No game model"))));
        var owner = await Create(h); var game = h.App.Services.GetRequiredService<GameService>();
        var frame = await game.ReadHarnessExecution(owner.Snapshot.Id, owner.AccessToken, PartyEngine.HostId, Id(), "观察中文", owner.Snapshot.Version, default);
        var initial = new HarnessModelRequest(Preset.SystemPrompt, [new("user", HarnessJson.Serialize(new { input = "观察中文", ruleset = "dnd2024", memory = new { } }))],
            HarnessTools.All, 4096);
        string original = HarnessJson.Serialize(initial);
        foreach (string protocol in new[] { "gemini", "openai-chat" })
        {
            var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DataPath"] = Path.Combine(Path.GetTempPath(), "execution-provider-" + Id()),
                ["HarnessAi:BaseUrl"] = "http://127.0.0.1:1/v1", ["HarnessAi:Endpoint"] = protocol,
                ["HarnessAi:Model"] = "isolated-model", ["HarnessAi:ApiKey"] = "fake-execution-key", ["HarnessAi:RetryCount"] = "0"
            }).Build();
            using var data = new DataDirectory(config); var budget = new ProviderBudget(data, config);
            object[] parts = [new { text = "私有模拟thought", thought = true, thoughtSignature = "c2lnbg==" },
                new { functionCall = new { id = "scope", name = "encounter_read", args = new { } }, thoughtSignature = "c2lnbg==" }];
            using var wire = new Wire(_ => new(HttpStatusCode.OK) { Content = JsonContent.Create(protocol == "gemini" ?
                (object)new { candidates = new[] { new { finishReason = "STOP", content = new { role = "model", parts } } } } :
                new { choices = new[] { new { finish_reason = "tool_calls", message = new { content = "", tool_calls = new[] { new { id = "scope", type = "function", function = new { name = "encounter_read", arguments = "{}" } } } } } } }) });
            using var http = new HttpClient(wire);
            IHarnessModel adapter = protocol == "gemini" ? new GeminiHarnessModel(http, config, budget) : new OpenAiHarnessModel(http, config, budget);
            var projected = HarnessExecutionProtocol.Project(initial, frame);
            HarnessDmChecklistTests.AssertRequest(projected);
            var reply = await adapter.Complete(projected, Id(), default);
            var firstMessages = wire.Bodies[0].GetProperty(protocol == "gemini" ? "contents" : "messages");
            string firstText = protocol == "gemini" ? firstMessages[firstMessages.GetArrayLength() - 1].GetProperty("parts")[0].GetProperty("text").GetString()! : firstMessages[firstMessages.GetArrayLength() - 1].GetProperty("content").GetString()!;
            using var firstFrame = JsonDocument.Parse(firstText);
            Check.True(firstFrame.RootElement.TryGetProperty("self", out var firstSelf));
            Check.Equal(owner.Snapshot.Character!.Id, firstSelf.GetProperty("id").GetString());
            Check.Equal(owner.Snapshot.Character.Inventory.Length, firstSelf.GetProperty("inventory").GetArrayLength());
            HarnessDmChecklistTests.AssertFrame(firstFrame.RootElement);
            // SDK transcript does not contain the transient execution frame from the first call.
            var sdk = initial with { Messages = [.. initial.Messages, new("assistant", reply.Text, reply.ToolCalls), new("tool", "{}", ToolCallId: "scope", Name: "encounter_read")],
                ProviderHistory = [new(reply, reply.ProviderContinuation)] };
            var next = HarnessExecutionProtocol.Project(sdk, frame);
            HarnessDmChecklistTests.AssertRequest(next);
            await adapter.Complete(next, Id(), default);
            var sent = wire.Bodies.Last();
            var messages = sent.GetProperty(protocol == "gemini" ? "contents" : "messages");
            string last = protocol == "gemini" ? messages[messages.GetArrayLength() - 1].GetProperty("parts")[0].GetProperty("text").GetString()! : messages[messages.GetArrayLength() - 1].GetProperty("content").GetString()!;
            using var current = JsonDocument.Parse(last); Check.Equal("execution_state", current.RootElement.GetProperty("kind").GetString());
            HarnessDmChecklistTests.AssertFrame(current.RootElement);
            Check.True(last.Contains("观察中文", StringComparison.Ordinal));
            Check.Equal(firstSelf.GetRawText(), current.RootElement.GetProperty("self").GetRawText());
            var declarations = protocol == "gemini" ? sent.GetProperty("tools")[0].GetProperty("functionDeclarations") : sent.GetProperty("tools");
            var action = declarations.EnumerateArray().Select(t => protocol == "gemini" ? t : t.GetProperty("function")).Single(t => t.GetProperty("name").GetString() == "actions_propose");
            Check.True(action.GetProperty(protocol == "gemini" ? "parametersJsonSchema" : "parameters").GetProperty("properties").GetProperty("candidateId").GetProperty("enum").GetArrayLength() > 0);
            if (protocol == "gemini") Check.Equal(HarnessJson.Fingerprint(HarnessJson.Element(parts)), HarnessJson.Fingerprint(messages[1].GetProperty("parts")));
            Check.Equal(original, HarnessJson.Serialize(initial));
        }
        var history = new List<HarnessModelExchange>(); var transcript = initial.Messages.ToList();
        for (int i = 0; i < 8; i++)
        {
            var reply = Tool("skills_read", new { id = "test-skill" }, "large-" + i);
            transcript.Add(new("assistant", reply.Text, reply.ToolCalls)); transcript.Add(new("tool", new string('文', 8000), ToolCallId: "large-" + i, Name: "skills_read"));
            history.Add(new(reply, null));
        }
        var full = initial with { Messages = transcript.ToArray(), ProviderHistory = history.ToArray() };
        string unchanged = HarnessJson.Serialize(full);
        var compacted = HarnessContextCompactor.PreserveCurrent(HarnessExecutionProtocol.Project(full, frame));
        HarnessDmChecklistTests.AssertRequest(compacted.Request);
        Check.True(compacted.Plan is not null); HarnessContextCompactor.Validate(compacted.Plan!);
        Check.Equal(frame.Version, Frame(compacted.Request).GetProperty("version").GetInt32());
        Check.True(Frame(compacted.Request).TryGetProperty("self", out _));
        Check.Equal(unchanged, HarnessJson.Serialize(full)); Check.Equal(Preset.SystemPrompt, compacted.Request.System);
    }

    // A death save the host offered is told before the next one is asked for, or its run would find the state moved on.
    public static async Task ADeathSaveIsToldBeforeTheNext()
    {
        var dice = new SequenceDice(15);
        Action fall = () => { };
        var model = new Model((call, request) =>
        {
            // As when the fight this action called has just ended with the character down.
            if (call == 1) { fall(); return Tool("actions_list", new { }); }
            return call == 2 ? Tool("actions_propose", new { candidateId = Choice(request, "死亡豁免") }) : Text("铁锈味里，呼吸又稳了一分。");
        });
        await using var h = await Host.Start(dice: dice, configure: Configure(model)); var owner = await Create(h); string id = owner.Snapshot.Id;
        fall = () => h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, true, c =>
        { c.Character = ExplorationDyingTests.Down(c.Character!); CharacterEngine.Sync(c); return Task.FromResult(true); }).GetAwaiter().GetResult();
        var run = await Start(h, (await h.Get(id))!, "我咬牙撑着。"); run = await Settled(h, id, run.Id);
        Check.True(run.Status == "waiting", run.Status + "/" + run.Error);
        var state = (await h.Get(id))!;
        var rolled = await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), state.Version, run.Wait!.Id, "roll"));
        Check.True(rolled.Snapshot.PendingRoll is null, "nothing comes between the save and its telling");
        await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), rolled.Snapshot.Version));
        run = await Settled(h, id, run.Id); Check.True(run.Status == "completed", run.Status + "/" + run.Error);
        Check.True((await h.Get(id))!.PendingRoll is not null, "the next save is asked for once it is told");
    }
    public static async Task ConsentStopsBatchAndResumeRefreshesWithoutRead()
    {
        var dice = new SequenceDice(18);
        var model = new Model((call, request) =>
        {
            if (call == 1) return new("", [new("check", "actions_propose", HarnessJson.Element(new { candidateId = Choice(request, "调查"), before = "动静突然变了。" })),
                new("forbidden-followup", "world_record", HarnessJson.Element(new NarrativeHarnessArgs("不可提前保存。", [])))], 10, 10);
            Check.Equal(2, call); Frame(request);
            Check.True(request.Messages.Any(m => m.Role == "user" && m.Content.Contains("confirmedResult", StringComparison.Ordinal)));
            return Text("仅根据真实确认结果继续。");
        });
        var configure = Configure(model, extra: b => { b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); });
        var h = await Host.Start(dice: dice, configure: configure);
        try
        {
            var owner = await Create(h); string id = owner.Snapshot.Id;
            var run = await Start(h, owner.Snapshot, "调查"); run = await Settled(h, id, run.Id, 3000);
            Check.True(run.Status == "waiting", run.Status + "/" + run.Error); Check.Equal(0, dice.Count); Check.Equal(1, model.Calls);
            var waiting = h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!;
            Check.Equal(0, waiting.ContextReadVersion); Check.Equal(0, waiting.OfferedIds.Length); Check.True(waiting.OfferedMemoryIds is null);
            var waitingProtocol = JsonDocument.Parse(waiting.Steps.Single(s => s.ToolName == "actions_propose").Outcome!.Reply.Content).RootElement.GetProperty("protocol");
            Check.Equal("awaiting_player", waitingProtocol.GetProperty("phase").GetString());
            Check.Equal(run.Wait!.Id, waitingProtocol.GetProperty("wait").GetProperty("id").GetString());
            Check.Equal(HttpStatusCode.Conflict, (await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), run.Version))).StatusCode);
            var state = (await h.Get(id))!;
            Check.True(state.Events.All(e => e.Narrative != "不可提前保存。"));
            var rolled = await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), state.Version, run.Wait!.Id, "roll"));
            Check.Equal(1, dice.Count); Check.Equal(1, model.Calls);
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: configure);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var resume = new HarnessResumeRequest(Id(), rolled.Snapshot.Version);
            await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", resume);
            run = await Settled(h, id, run.Id, 3000); Check.True(run.Status == "completed", run.Status + "/" + run.Error);
            Check.Equal(2, model.Calls); Check.Equal(1, dice.Count);
            Check.True((await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", resume)).Replayed);
            Check.Equal(2, model.Calls);
        }
        finally { await h.DisposeAsync(); }
    }
}
