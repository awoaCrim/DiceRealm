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
        Check.Equal(84, HarnessTools.CurrentVersion);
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
    // What a run leaves out when it is saved must not be asked for when it is opened again, or the room is locked for good: the first
    // word said where a foe with a name of its own stood did that. Every record a run holds is looked at, not only the one that failed.
    public static Task WhatIsSavedOpensAgain()
    {
        var seen = new HashSet<Type>(); var wrong = new List<string>(); var next = new Queue<Type>([typeof(HarnessRun)]); HarnessJson.Options.MakeReadOnly(true);
        while (next.TryDequeue(out var type))
        {
            if (!seen.Add(type) || type.IsPrimitive || type == typeof(string) || type == typeof(JsonElement)) continue;
            var info = HarnessJson.Options.GetTypeInfo(type);
            if (info.ElementType is { } element) next.Enqueue(element);
            foreach (var p in info.Properties)
            {
                next.Enqueue(Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType);
                if (p.IsRequired && p.ShouldSerialize is not null) wrong.Add(type.Name + "." + p.Name);
            }
        }
        Check.True(seen.Contains(typeof(HarnessNamed)) && seen.Contains(typeof(HarnessExecutionFrame))); Check.Equal("", string.Join(", ", wrong));
        var named = new HarnessNames([new("耶米克"), new("洛克什", "地精")], new()); var back = HarnessJson.Read<HarnessNames>(HarnessJson.Element(named));
        Check.True(back.Here!.SequenceEqual(named.Here!)); return Task.CompletedTask;
    }
    // A passage that has somebody come away with a thing is kept only once the thing is on their sheet.
    // The cart holds what the adventure says it holds: taking a thing takes it from there, putting it back returns it, and what a
    // telling left out is found by a second reader and booked in one quiet line.
    public static async Task WhatIsTakenLeavesTheCart()
    {
        var model = new Model((_, _) => Text());
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h); string id = owner.Snapshot.Id;
        var game = h.App.Services.GetRequiredService<GameService>(); var store = h.App.Services.GetRequiredService<CampaignStore>();
        Task<T> With<T>(Func<Campaign, T> act, bool write = true) => store.Access(id, owner.AccessToken, write, c => { var done = act(c); if (write) c.Events.Add(new(Id(), ++c.Version, "check", "", "", "system", DateTimeOffset.UtcNow, null)); return Task.FromResult(done); });
        await With(c =>
        {
            c.Adventure = c.Adventure! with { Stocks = [new("cart", "货车", [c.SceneId], new(), [new("shovel", 2, "把"), new("", 1, "袋", "面粉", "sack")])] };
            ContentValidator.Validate(c.Adventure); return true;
        });
        int Held(Campaign c, string item) => PartyEngine.CharacterFor(c, PartyEngine.HostId).Inventory.Where(i => i.Id == item || i.Name == item).Sum(i => i.Quantity);
        int Left(Campaign c, string item) => StorySupplies.Current(c).Single(s => s.ItemId == item || s.Name == item).Remaining;
        PendingIntent Step(int n) => new() { Id = "step" + n, ActorId = PartyEngine.HostId, Text = "" };
        PartyAwardRequest Take(int n, string from = PartyAwards.Loot) => new("从车上抽的", 0, [new(PartyEngine.HostId, "shovel", "", n, from)]);
        await With(c =>
        {
            // Named by the stock or not, the only shovels here are the cart's.
            PartyAwards.Grant(c, Step(1), Take(1)); Check.Equal((1, 1), (Held(c, "shovel"), Left(c, "shovel")));
            PartyAwards.Grant(c, Step(2), Take(1, "stock:cart:shovel")); Check.Equal((2, 0), (Held(c, "shovel"), Left(c, "shovel")));
            Check.Throws<GameException>(() => PartyAwards.Grant(c, Step(3), Take(1)));
            PartyAwards.Pay(c, Step(4), new(PartyEngine.HostId, "放回车上", Spent: [new("shovel", 1, StorySupplies.Here)])); Check.Equal((1, 1), (Held(c, "shovel"), Left(c, "shovel")));
            PartyAwards.Grant(c, Step(5), new("扛一袋面粉", 0, [new(PartyEngine.HostId, "", "面粉", 1, StorySupplies.Current(c).Single(s => s.Name == "面粉").Id)]));
            Check.Equal("sack", PartyEngine.CharacterFor(c, PartyEngine.HostId).Inventory.Single(i => i.Name == "面粉").Look);
            // A thing of one's own set down stays in this place, to be taken up again.
            PartyAwards.Grant(c, Step(6), new("路边捡的", 0, [new(PartyEngine.HostId, "", "缺角的木梳", 1)])); Check.Equal(ItemLooks.Default, PartyEngine.CharacterFor(c, PartyEngine.HostId).Inventory.Single(i => i.Name == "缺角的木梳").Look);
            PartyAwards.Pay(c, Step(7), new(PartyEngine.HostId, "放在脚边", Spent: [new("缺角的木梳", 1, StorySupplies.Here)])); Check.Equal((0, 1), (Held(c, "缺角的木梳"), Left(c, "缺角的木梳")));
            PartyAwards.Grant(c, Step(8), new("又拿起来", 0, [new(PartyEngine.HostId, "", "缺角的木梳", 1)])); Check.Equal((1, 0), (Held(c, "缺角的木梳"), Left(c, "缺角的木梳")));
            return true;
        });
        // The clerk: a passage that says it and books nothing.
        string told = "阿登从车上又抽出一把铁锹，把木梳搁在路边。"; string run = Id();
        var journal = h.App.Services.GetRequiredService<LedgerJournal>();
        int readings = 0;
        var clerk = new LedgerClerk(new(), game, new Model((_, asked) =>
        {
            // Somebody moves a thing on the sheet while it is read: it is read once more, with the packs as they are now.
            if (++readings == 1) With(c =>
            {
                var before = ActivityRecords.Capture(c); PartyAwards.Pay(c, Step(9), new(PartyEngine.HostId, "放下面粉", Spent: [new("面粉", 1, StorySupplies.Here)]));
                c.Events.Add(new(Id(), c.Version + 1, PartyHand.Kind, "", "", "system", DateTimeOffset.UtcNow, null, Origin: new("", "", PartyHand.Kind, "", "", c.SceneId, "", ActivityRecords.Changes(before, c), 0, 0)));
                c.Version++; return true;
            }).GetAwaiter().GetResult();
            Check.True(!asked.Writing && asked.Messages.Single().Content.Contains(told) && asked.Messages.Single().Content.Contains("stock:cart:shovel"), asked.Messages.Single().Content);
            return new(HarnessJson.Serialize(new { moves = new object[]
            {
                new { who = PartyEngine.HostId, kind = "got", id = "stock:cart:shovel", name = "铁锹", quantity = 1, to = "", look = "shovel", quote = "从车上又抽出一把铁锹" },
                new { who = PartyEngine.HostId, kind = "down", id = "", name = "缺角的木梳", quantity = 1, to = "", look = "", quote = "把木梳搁在路边" },
                new { who = PartyEngine.HostId, kind = "got", id = "", name = "金杯", quantity = 1, to = "", look = "trinket", quote = "捡起一只金杯" },
                new { who = "nobody", kind = "got", id = "", name = "绳子", quantity = 1, to = "", look = "rope", quote = "从车上又抽出一把铁锹" }
            } }), [], 1, 1);
        }), journal, Microsoft.Extensions.Logging.Abstractions.NullLogger<LedgerClerk>.Instance);
        string line = await With(c => c.TimelineId ?? "", write: false);
        int since = await With(c => c.Version, write: false);
        Check.Equal(2, await clerk.Check(new(id, owner.AccessToken, line, [run], since, told), default));
        // Every booking says which words it comes from, and the reading is in the clerk's journal.
        Check.Equal(2, readings);
        await With(c => { Check.Equal("从车上又抽出一把铁锹|把木梳搁在路边", string.Join("|", c.Events.TakeLast(2).Select(e => e.Resolution!.Receipt!.Quote))); return true; }, write: false);
        var note = JsonDocument.Parse(File.ReadAllLines(journal.PathFor(id)).Single()).RootElement;
        Check.True(note.GetProperty("result").GetString() == "booked" && note.GetProperty("moves").GetArrayLength() == 2 && note.GetProperty("runIds")[0].GetString() == run, note.GetRawText());
        await With(c =>
        {
            Check.Equal((2, 0, 0, 1, 0), (Held(c, "shovel"), Left(c, "shovel"), Held(c, "缺角的木梳"), Left(c, "缺角的木梳"), Held(c, "金杯")));
            Check.True(c.Events.TakeLast(2).All(e => e.Kind == PartyHand.Kind && e.Narrative == "" && e.Origin!.Changes.Length == 1 && e.Text.EndsWith('。') && !e.Text.Contains('；')), "one line for each thing"); return true;
        }, write: false);
        Check.True(!(await h.Get(id))!.Events.Any(e => e.Narrative.Contains("金杯")));
        // Read once more, alone or joined with the next passage, by a clerk that reports it all again: nothing is booked twice.
        var again = new ToldPassage(id, owner.AccessToken, line, [run], since, told);
        async Task<string> Packs() => await With(c => string.Join(",", PartyEngine.CharacterFor(c, PartyEngine.HostId).Inventory.OrderBy(i => i.Id).Select(i => i.Id + i.Quantity)) + "|" + Purse.Held(PartyEngine.CharacterFor(c, PartyEngine.HostId)) + "|" + string.Join(",", StorySupplies.Current(c).Select(s => s.Id + s.Remaining)), write: false);
        string packs = await Packs(); Check.Equal(0, await clerk.Check(again, default)); Check.Equal(packs, await Packs());
        Check.Equal(0, await clerk.Check(again with { RunIds = [run, Id()] }, default)); Check.Equal(packs, await Packs());

        // Coin and spoils: the host booked part of it while telling it, the clerk names the whole, and the rest is booked, once.
        string spoils = "阿登从死者的钱袋里倒出十二枚金币，又收起三把弯刀，付给船夫五枚银币。"; string second = Id(); int from = await With(c => c.Version, write: false);
        await With(c =>
        {
            void Book(Action act) { var before = ActivityRecords.Capture(c); act(); c.Version++; c.Events.Add(new(Id(), c.Version, "party.award", "", "", "system", DateTimeOffset.UtcNow, null, Origin: new("", "", "party.award", "", "", c.SceneId, "", ActivityRecords.Changes(before, c), 0, 0))); }
            Book(() => PartyAwards.Grant(c, Step(20), new("钱袋", 0, [new(PartyEngine.HostId, "gold-piece", "", 12)])));
            Book(() => PartyAwards.Grant(c, Step(21), new("弯刀", 0, [new(PartyEngine.HostId, "scimitar", "", 1)])));
            return true;
        });
        long held = await With(c => Purse.Held(PartyEngine.CharacterFor(c, PartyEngine.HostId)), write: false);
        object Move(string kind, string item, string name, int quantity, string quote) => new { who = PartyEngine.HostId, kind, id = item, name, quantity, to = "", look = "", quote };
        var purse = new LedgerClerk(new(), game, new Model((_, _) => new(HarnessJson.Serialize(new { moves = new[] {
            Move("got", "gold-piece", "金币", 12, "从死者的钱袋里倒出十二枚金币"), Move("got", "scimitar", "弯刀", 3, "又收起三把弯刀"), Move("gone", "silver-piece", "银币", 5, "付给船夫五枚银币") } }), [], 1, 1)),
            journal, Microsoft.Extensions.Logging.Abstractions.NullLogger<LedgerClerk>.Instance);
        var haul = new ToldPassage(id, owner.AccessToken, line, [second], from, spoils);
        Check.Equal(2, await purse.Check(haul, default));
        await With(c => { Check.Equal((3, held - 50), (Held(c, "scimitar"), Purse.Held(PartyEngine.CharacterFor(c, PartyEngine.HostId)))); return true; }, write: false);
        packs = await Packs(); Check.Equal(0, await purse.Check(haul, default)); Check.Equal(0, await purse.Check(haul with { RunIds = [second, Id()] }, default)); Check.Equal(packs, await Packs());
        // A giving that could not be booked stands in nobody's way: what the other end says it got is booked. One that was, counts for both.
        await With(c => { c.PartyMembers.Add(new() { Id = "guest", TokenHash = "fixture", Character = PlayResources.Ensure(CharacterEngine.Create("Lyra", CharacterEngine.Wizard)) }); return true; });
        LedgerMove Of(string who, string kind, string name, int n, string to = "") => new(who, kind, "", name, n, to, "", "原文里的半句话");
        int now = await With(c => c.Version, write: false); var bells = new ToldPassage(id, owner.AccessToken, line, [Id()], now, "铜铃");
        var entries = (await game.BookPassage(bells, [Of(PartyEngine.HostId, "got", "铜铃", 1), Of("guest", "gave", "铜铃", 1, PartyEngine.HostId)], now, default))!;
        Check.Equal("gave:invalid_party_payment,got:", string.Join(",", entries.Select(e => e.Move.Kind + ":" + e.Refused))); await With(c => { Check.Equal(1, Held(c, "铜铃")); return true; }, write: false);
        now = await With(c => c.Version, write: false); bells = bells with { RunIds = [Id()], Since = now };
        entries = (await game.BookPassage(bells, [Of("guest", "got", "铜铃", 1), Of(PartyEngine.HostId, "gave", "铜铃", 1, "guest")], now, default))!;
        Check.Equal("gave:,got:booked", string.Join(",", entries.Select(e => e.Move.Kind + ":" + e.Refused))); await With(c => { Check.Equal((0, 1), (Held(c, "铜铃"), PartyEngine.CharacterFor(c, "guest").Inventory.Single(i => i.Name == "铜铃").Quantity)); return true; }, write: false);
        // Paid in one round, and handed over once more in the telling of the next, which ran beside it: that is the same pay. Only words that
        // say so make it a second one, and the clerk's own quote over again is no such word.
        await With(c => { var before = ActivityRecords.Capture(c); PartyAwards.Grant(c, Step(25), new("说好的工钱", 0, [new("guest", "gold-piece", "", 10)])); c.Version++;
            c.Events.Add(new(Id(), c.Version, "party.award", "", "", "system", DateTimeOffset.UtcNow, null, Origin: new("", "", "party.award", "", "", c.SceneId, "", ActivityRecords.Changes(before, c), 0, 0))); return true; });
        now = await With(c => c.Version, write: false); string wages = "掌柜把靠边那一摞十枚往她手边推了推。后来他又数出十枚，说是谢礼。";
        LedgerMove Ten(string anew) => new("guest", "got", "gold-piece", "金币", 10, "", "", "把靠边那一摞十枚往她手边推了推", anew);
        async Task<string> Paid(string anew) { var read = LedgerClerk.Read(HarnessJson.Serialize(new { moves = new[] { Ten(anew) } }), wages, new([new("guest", "Lyra", [])], [], []));
            int at = await With(c => c.Version, write: false); return (await game.BookPassage(new(id, owner.AccessToken, line, [Id()], now, wages), read, at, default))!.Single().Refused; }
        Check.Equal("earlier", await Paid("")); Check.Equal("earlier", await Paid("把靠边那一摞十枚往她手边推了推")); Check.Equal("earlier", await Paid("正文里没有的话"));
        Check.Equal("", await Paid("后来他又数出十枚"));
        await With(c => { Check.True(c.Events[^1] is { ActorId: "guest", Origin.ActorName: "Lyra" }, "filed under whoever it came to, whoever spoke"); return true; }, write: false);
        packs = await Packs();
        // Out of a pack still closed: opening it is one thing, what was taken out another, and that one is on record. A pack handed on whole was not opened.
        int shut = await With(c => c.Version, write: false); string fed = "几块口粮眨眼就被三头饿狼吞进了肚子。";
        await With(c =>
        {
            PartyEngine.SetCharacter(c, "guest", PartyEngine.CharacterFor(c, "guest") with { Inventory = [new("priest-s-pack", "Priest's Pack", 2, false)] });
            var before = ActivityRecords.Capture(c); PartyAwards.Pay(c, Step(26), new("guest", "喂狼", Spent: [new("rations", 1)])); var fromPack = ActivityRecords.Changes(before, c);
            Check.Equal("7>6", string.Join(",", fromPack.Where(x => x.Operation == "inventory").Select(x => x.Before + ">" + x.After))); Check.True(fromPack.Any(x => x is { Operation: "unpacked", Key: "priest-s-pack", Before: "2", After: "1" }));
            c.Version++; c.Events.Add(new(Id(), c.Version, "party.pay", "", "", "system", DateTimeOffset.UtcNow, null, Origin: new("", "", "party.pay", "", "", c.SceneId, "", fromPack, 0, 0)));
            before = ActivityRecords.Capture(c); PartyAwards.Pay(c, Step(27), new("guest", "送出去", Spent: [new("priest-s-pack", 1)]));
            Check.Equal("priest-s-pack1>0", string.Join(",", ActivityRecords.Changes(before, c).Select(x => x.Key + x.Before + ">" + x.After)));
            return true;
        });
        now = await With(c => c.Version, write: false);
        Check.Equal("booked", (await game.BookPassage(new(id, owner.AccessToken, line, [Id()], shut, fed), [new("guest", "gone", "rations", "口粮", 1, "", "", "几块口粮眨眼就被三头饿狼吞进了肚子")], now, default))!.Single().Refused);
        packs = await Packs();
        // Hundreds of lines later the bookings are still found.
        await With(c => { for (int i = 0; i < 260; i++) { c.Version++; c.Events.Add(new(Id(), c.Version, "story", "", "", "system", DateTimeOffset.UtcNow, null)); } return true; });
        Check.Equal(0, await purse.Check(haul, default)); Check.Equal(packs, await Packs());
        // So are those of one long round, whose own first bookings are no longer among the events at hand when it is told.
        int began = await With(c => c.Version, write: false); string third = Id();
        await With(c =>
        {
            void Book(Action act) { var before = ActivityRecords.Capture(c); act(); c.Version++; c.Events.Add(new(Id(), c.Version, "party.award", "", "", "system", DateTimeOffset.UtcNow, new("resolved", "party.award", "", null, []), Origin: new("", "", "party.award", "", "", c.SceneId, "", ActivityRecords.Changes(before, c), 0, 0))); }
            Book(() => PartyAwards.Grant(c, Step(30), new("死者身上", 0, [new(PartyEngine.HostId, "gold-piece", "", 12), new(PartyEngine.HostId, "scimitar", "", 3)])));
            Book(() => PartyAwards.Pay(c, Step(31), new(PartyEngine.HostId, "船钱", Sp: 5)));
            for (int i = 0; i < 260; i++) { c.Version++; c.Events.Add(new(Id(), c.Version, "story", "", "", "system", DateTimeOffset.UtcNow, null)); } return true;
        });
        packs = await Packs(); await With(c => { Check.True(c.Events[0].Sequence > began + 2, "the booking is out of the events at hand"); return true; }, write: false);
        await purse.Check(new(id, owner.AccessToken, line, [third], began, spoils), default); Check.Equal(packs, await Packs());
        // An answer that cannot be read is no clean bill.
        var mute = new LedgerClerk(new(), game, new Model((_, _) => new("{\"moves\":[{\"who\":", [], 1, 1)), journal, Microsoft.Extensions.Logging.Abstractions.NullLogger<LedgerClerk>.Instance);
        try { await mute.Check(haul, default); throw new InvalidOperationException("read as clean"); } catch (GameException error) { Check.Equal("ledger_reply_unreadable", error.Code); }
        Check.Equal("failed", JsonDocument.Parse(File.ReadAllLines(journal.PathFor(id))[^1]).RootElement.GetProperty("result").GetString());
        // And packs that changed hands so long ago that the event is no longer at hand have changed all the same.
        await With(c => { Check.True(c.Events[0].Sequence > now + 2, "the change is out of the events at hand"); return true; }, write: false);
        Check.True(await game.BookPassage(bells with { RunIds = [Id()] }, [Of(PartyEngine.HostId, "got", "纸条", 1)], now, default) is null);
    }
    // A real round that books what it tells: the passage it leaves for the clerk knows of it, and a clerk that reports it all the
    // same books nothing again.
    public static async Task WhatTheHostBookedIsNotBookedAgain()
    {
        const string told = "Arden从死者腰间解下一把弯刀，别在自己身上。"; string asked = "";
        var model = new Model((_, request) =>
        {
            if (request.Tools.Length == 0)
            {
                asked = request.Messages.Single().Content;
                return new(HarnessJson.Serialize(new { moves = new[] { new { who = PartyEngine.HostId, kind = "got", id = "scimitar", name = "弯刀", quantity = 1, to = "", look = "", quote = "从死者腰间解下一把弯刀" } } }), [], 1, 1);
            }
            return new("", [new("award", "party_award", HarnessJson.Element(new { reason = "从死者身上解下弯刀", experience = 0, items = new[] { new { actorId = PartyEngine.HostId, itemId = "scimitar", name = "弯刀", quantity = 1, from = PartyAwards.Loot } } })),
                new("tell", "world_record", HarnessJson.Element(new { narrative = new[] { new { text = told } }, complete = true }))], 1, 1);
        });
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h); string id = owner.Snapshot.Id;
        var desk = h.App.Services.GetRequiredService<ToldPassages>(); desk.Attended = true;
        var run = await Start(h, owner.Snapshot, "我解下死者的弯刀带走"); run = await Settled(h, id, run.Id); Check.Equal("completed", run.Status);
        for (int i = 0; i < 200 && desk.Take(id) is null; i++) await Task.Delay(10);
        var clerk = new LedgerClerk(new(), h.App.Services.GetRequiredService<GameService>(), model, h.App.Services.GetRequiredService<LedgerJournal>(), Microsoft.Extensions.Logging.Abstractions.NullLogger<LedgerClerk>.Instance);
        Check.Equal(0, await clerk.Check(desk.Take(id)!.Value.Passage, default));
        Check.True(asked.Contains("0 → 1"), asked);
        Check.Equal(1, (await h.Get(id))!.Character!.Inventory.Single(i => i.Id == "scimitar").Quantity);
    }
    // What somebody says while the last passage is still being checked against the packs waits for that, but not for long, and a
    // reading the round did not wait for books nothing: its passage is read again with the next.
    public static async Task TheNextRoundWaitsForThePacks()
    {
        var model = new Model((_, _) => Text());
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h); string id = owner.Snapshot.Id;
        var desk = h.App.Services.GetRequiredService<ToldPassages>(); desk.Attended = true;
        var first = await Start(h, owner.Snapshot, "我抽一把铁锹"); await Settled(h, id, first.Id);
        for (int i = 0; i < 200 && desk.Take(id) is null; i++) await Task.Delay(10);
        var open = desk.Take(id)!.Value; Check.Equal(first.Id, open.Passage.RunIds.Single()); int calls = model.Calls;
        var second = await Start(h, (await h.Get(id))!, "我用铁锹挖土"); Check.Equal("queued", second.Status);
        await Task.Delay(200); Check.Equal(calls, model.Calls);
        Check.True(desk.Claim(open.Passage)); desk.Done(open.Passage, false);
        Check.Equal("completed", (await Settled(h, id, second.Id)).Status); Check.True(model.Calls > calls);
        // Given up.
        var short_ = new ToldPassages { Attended = true, Patience = TimeSpan.Zero };
        ToldPassage Told(string run, string text) => new("room", "", "line", [run], 1, text);
        short_.Keep(Told("a", "一")); short_.Quiet("room"); var late = short_.Take("room")!.Value;
        Check.Equal(TimeSpan.Zero, short_.Hold("room")); Check.True(late.Reading.IsCancellationRequested && !short_.Claim(late.Passage) && short_.Take("room") is null);
        short_.Done(late.Passage, false); short_.Keep(Told("b", "二")); short_.Quiet("room");
        Check.Equal(("a,b", "一\n\n二"), (string.Join(",", short_.Take("room")!.Value.Passage.RunIds), short_.Take("room")!.Value.Passage.Text));
        // Already writing it down, it is waited for.
        Check.True(short_.Claim(short_.Take("room")!.Value.Passage) && short_.Hold("room") > TimeSpan.Zero);
    }
    // Only a round that does nothing but write runs warm: whatever judges, picks or calls tools does not.
    public static async Task OnlyWritingRunsWarm()
    {
        HarnessModelRequest? asked = null; var model = new Model((_, request) => { asked = request; return Text(); });
        await using var h = await Host.Start(configure: Configure(model)); var owner = await Create(h);
        var run = await Start(h, owner.Snapshot, "观察"); await Settled(h, owner.Snapshot.Id, run.Id);
        Check.True(!asked!.Writing);
        var award = asked.Tools.First(t => t.Name == "party_award").InputSchema.GetProperty("properties").GetProperty("items").GetProperty("items").GetProperty("properties");
        Check.Equal(ItemLooks.All.Length, award.GetProperty("look").GetProperty("enum").GetArrayLength()); Check.True(award.GetProperty("from").GetProperty("enum").EnumerateArray().Any(e => e.GetString() == PartyAwards.Loot));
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
        // While somebody presses the party every passage has to say how that stands.
        bool Asks(bool pressed) => HarnessExecutionProtocol.Project(initial, frame with { Pressed = pressed }).Tools.Single(t => t.Name == "world_record").InputSchema.GetProperty("required").EnumerateArray().Any(x => x.GetString() == "pressure");
        Check.True(Asks(true) && !Asks(false));
        // And then it does not say in the same breath that it may be left out.
        string Said(bool pressed) => HarnessExecutionProtocol.Project(initial, frame with { Pressed = pressed }).Tools.Single(t => t.Name == "world_record").InputSchema.GetProperty("properties").GetProperty("pressure").GetProperty("description").GetString()!;
        Check.True(Said(false).Contains("就不写") && !Said(true).Contains("就不写"));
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
            if (call == 1) return new("", [new("check", "actions_propose", HarnessJson.Element(new { candidateId = Choice(request, "调查"), before = new[] { new { text = "动静突然变了。" } } })),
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
