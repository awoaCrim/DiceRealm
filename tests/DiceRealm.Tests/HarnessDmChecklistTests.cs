using System.Net.Http.Json;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;
using static DiceRealm.Tests.HarnessExecutionProtocolTests;

namespace DiceRealm.Tests;

internal static class HarnessDmChecklistTests
{
    internal static JsonElement AssertRequest(HarnessModelRequest request)
    {
        Check.Equal(Preset.SystemPrompt, request.System);
        int frames = 0;
        foreach (var message in request.Messages.Where(m => m.Role == "user"))
        {
            try
            {
                using var doc = JsonDocument.Parse(message.Content);
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("kind", out var kind) &&
                    kind.GetString() == "execution_state") frames++;
            }
            catch (JsonException) { }
        }
        Check.Equal(1, frames); // Parent projection must not accumulate in the SDK history.
        return AssertFrame(Frame(request));
    }

    internal static JsonElement AssertFrame(JsonElement frame)
    {
        var checklist = frame.GetProperty("dmChecklist");
        // v63 keeps the standing instructions in the rule book, not in the frame.
        Check.True(!checklist.TryGetProperty("instructions", out _));
        var progress = checklist.GetProperty("progress");
        Check.Equal(frame.GetProperty("version").GetInt32(), progress.GetProperty("version").GetInt32());
        Check.True(!progress.TryGetProperty("remainingActions", out _), "Do not invent a semantic plan from absent receipts");
        return progress;
    }

    public static async Task RealPiSeparatesUnspokenIntentFromCharacterKnowledge()
    {
        string[] inputs = ["直接掉头，回去搬救兵", "我大声说：我要回去搬救兵。", "我转身，想让对方误以为我要逃跑。"];
        string[] boundaries = ["输入给DM不等于角色说出口", "可观察行为", "推断可能出错", "回去搬救兵", "已经实际成立"];
        var model = new Model((call, request) =>
        {
            Check.Equal(Preset.SystemPrompt, request.System);
            var frame = Frame(request);
            // v63 states the rule once, in the rule book sent with every request.
            Check.True(!frame.TryGetProperty("narrativeContract", out _) && !frame.GetProperty("dmChecklist").TryGetProperty("instructions", out _));
            foreach (string boundary in new[] { "不等于角色说出口", "可以猜测", "回去搬救兵", "亲眼看到、亲耳听到" })
                Check.Equal(1, System.Text.RegularExpressions.Regex.Matches(request.Rules, boundary).Count);
            foreach (string boundary in boundaries)
            {
                Check.True(HarnessDmChecklist.InstructionsFor(true).Contains(boundary, StringComparison.Ordinal), "Missing combat boundary: " + boundary);
            }
            Check.True(request.Messages.Any(m => m.Role == "user" && m.Content.Contains(inputs[call - 1], StringComparison.Ordinal)), "Player input must remain intact");
            return Tool("world_record", new NarrativeHarnessArgs("对方仍站在原处。", []));
        });
        var dice = new SequenceDice();
        var configure = Configure(model, extra: b =>
        {
            b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry();
            b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>();
        });
        var h = await Host.Start(dice: dice, configure: configure);
        try
        {
            var owner = await Create(h); string id = owner.Snapshot.Id;
            var originals = new Dictionary<string, string>();
            foreach (string input in inputs)
            {
                var snapshot = (await h.Get(id))!;
                var run = await Settled(h, id, (await Start(h, snapshot, input)).Id, 3000);
                Check.True(run.Status == "completed", run.Status + "/" + run.Error);
                var saved = h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!;
                Check.Equal(HarnessTools.CurrentVersion, saved.ToolContractVersion);
                Check.Equal(input, saved.Input);
                originals.Add(run.Id, HarnessJson.Serialize(saved));
            }
            Check.Equal(inputs.Length, model.Calls); Check.Equal(0, dice.Count);
            string root = h.Root; await h.DisposeAsync();
            h = await Host.Start(root, dice: dice, configure: Configure(model, extra: b => b.Configuration["Harness:Enabled"] = "false"));
            foreach (var original in originals)
                Check.Equal(original.Value, HarnessJson.Serialize(h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, original.Key)!));
            Check.Equal(inputs.Length, model.Calls); Check.Equal(0, dice.Count);
        }
        finally { await h.DisposeAsync(); }
    }

    // A room under way outlives a rewording of our own instructions and a tool that is gone.
    public static async Task SavedStepsOutliveRewordedRulesAndRetiredTools()
    {
        var model = new Model((call, _) => call == 1 ? Tool("actions_list") : Tool("world_record", new NarrativeHarnessArgs("你环顾四周。", [])));
        var configure = Configure(model); var h = await Host.Start(configure: configure);
        try
        {
            var owner = await Create(h); string id = owner.Snapshot.Id;
            var run = await StartSeeded(h, id, new HarnessInputRequest(Id(), owner.Snapshot.Version, "我环顾四周。"));
            Check.Equal("completed", (await Settled(h, id, run.Id)).Status);
            var saved = h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!;
            for (int i = 0; i < saved.Steps.Count; i++)
            {
                var step = saved.Steps[i];
                if (step.ExecutionFrame is { } frame)
                    step.ExecutionFrame = frame with
                    {
                        AvailableTools = [.. frame.AvailableTools, "retired_tool"], NarrativeContract = "旧的叙事约定",
                        History = frame.History! with { Notice = "旧的历史说明" }, KnownInformation = frame.KnownInformation! with { Notice = "旧的已知说明" },
                        DmChecklist = new("旧的主持检查", frame.DmChecklist!.Progress with { Notice = "旧的进度说明",
                            ToolReceipts = [.. frame.DmChecklist.Progress.ToolReceipts.Select(r => r with { Tool = "retired_tool" })] })
                    };
                if (step.ToolName != "actions_list") continue;
                var renamed = step.ToolRequest! with { Name = "retired_tool" };
                saved.Steps[i] = new()
                {
                    Id = step.Id, Kind = step.Kind, CommandId = step.CommandId, Status = step.Status, Result = step.Result, Outcome = step.Outcome,
                    ToolName = "retired_tool", ToolRequest = renamed,
                    Fingerprint = HarnessJson.Fingerprint(HarnessJson.Element(new { runId = saved.Id, stepId = step.Id, step.Kind, Payload = renamed }))
                };
            }
            h.App.Services.GetRequiredService<HarnessRunStore>().Save(saved);
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, configure: configure);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            Check.Equal("retired_tool", h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!.Steps.First(s => s.Kind == "tool").ToolName);
            Check.True((await h.Http.GetAsync($"/api/v1/campaigns/{id}/adventure")).IsSuccessStatusCode, "The room still opens");
            var next = await StartSeeded(h, id, new HarnessInputRequest(Id(), (await h.Get(id))!.Version, "我接着往前走。"));
            Check.Equal("completed", (await Settled(h, id, next.Id)).Status);
        }
        finally { await h.DisposeAsync(); }
    }

    public static async Task RealPiProgressThroughReadsRejectionAnswerAndDice()
    {
        int initialVersion = 0;
        var model = new Model((call, request) =>
        {
            var p = AssertRequest(request);
            var steps = p.GetProperty("recordedSteps").EnumerateArray().ToArray();
            var receipts = p.GetProperty("toolReceipts").EnumerateArray().ToArray();
            Check.Equal(0, p.GetProperty("pending").GetArrayLength());
            switch (call)
            {
                case 1:
                    initialVersion = p.GetProperty("version").GetInt32();
                    Check.Equal(0, steps.Length); Check.Equal(0, receipts.Length);
                    return Tool("checks_result", new { scope = "scene" });
                case 2:
                    Check.Equal(initialVersion, p.GetProperty("version").GetInt32());
                    Check.Equal(0, steps.Length); Check.Equal("checks_result", receipts.Single().GetProperty("tool").GetString());
                    Check.True(receipts[0].GetProperty("applied").GetBoolean()); // A read is not a completed player action.
                    return Tool("ask_player", new { question = "要查看近处线索还是远处通路？" });
                case 3:
                    Check.Equal(initialVersion, p.GetProperty("version").GetInt32());
                    Check.True(request.Messages.Any(m => m.Role == "user" && m.Content.Contains("近处线索", StringComparison.Ordinal)));
                    Check.Equal("player", receipts.Last().GetProperty("waitAtCall").GetProperty("kind").GetString());
                    return Tool("actions_propose", new { candidateId = Choice(request, "观察") });
                case 4:
                    Check.Equal(initialVersion + 2, p.GetProperty("version").GetInt32());
                    Check.Equal("observe", steps.Single().GetProperty("result").GetProperty("kind").GetString());
                    return Tool("world_record", new NarrativeHarnessArgs("此非法提议不得保存。",
                        [new("invented-id", "clue", "非法引用", "不写入", "known", "harbor")], Complete: false));
                case 5:
                    Check.Equal(initialVersion + 2, p.GetProperty("version").GetInt32());
                    Check.Equal(1, steps.Length);
                    Check.True(receipts.Last().GetProperty("isError").GetBoolean());
                    Check.True(!receipts.Last().GetProperty("applied").GetBoolean());
                    return Tool("actions_propose", new { candidateId = Choice(request, "调查"), before = "动静突然变了。" });
                case 6:
                    Check.Equal(1, steps.Count(s => s.GetProperty("result").GetProperty("kind").GetString() == "observe"));
                    Check.Equal(1, steps.Count(s => s.GetProperty("result").TryGetProperty("check", out var check) && check.ValueKind == JsonValueKind.Object));
                    Check.True(request.Messages.Any(m => m.Role == "user" && m.Content.Contains("confirmedResult", StringComparison.Ordinal)));
                    Check.Equal("roll", receipts.Last().GetProperty("waitAtCall").GetProperty("kind").GetString());
                    return Tool("world_record", new NarrativeHarnessArgs("按已经保存的观察与调查结果回应。", []));
                default: throw new Exception("Unexpected model call " + call);
            }
        });
        var dice = new SequenceDice(18);
        var configure = Configure(model, extra: b =>
        { b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); });
        var h = await Host.Start(dice: dice, configure: configure);
        try
        {
            var owner = await Create(h); string id = owner.Snapshot.Id;
            var original = new HarnessInputRequest(Id(), owner.Snapshot.Version, "查看那个目标");
            var run = await StartSeeded(h, id, original);
            run = await Settled(h, id, run.Id, 3000); Check.Equal("waiting", run.Status); Check.Equal("player", run.Wait!.Kind);
            Check.Equal(2, model.Calls); Check.Equal(0, dice.Count);
            await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), run.Version, "近处线索"));
            run = await Settled(h, id, run.Id, 3000); Check.Equal("waiting", run.Status); Check.Equal("roll", run.Wait!.Kind);
            Check.Equal(5, model.Calls); Check.Equal(0, dice.Count);
            var stored = h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!;
            var game = h.App.Services.GetRequiredService<GameService>();
            string dbPath = Path.Combine(h.Root, "campaigns", id + ".sqlite"); byte[] before = File.ReadAllBytes(dbPath);
            var waitingFrame = await game.ReadHarnessExecution(id, owner.AccessToken, PartyEngine.HostId, stored.IntentId,
                stored.Input, run.Version, default);
            Check.True(waitingFrame.DmChecklist!.Progress.Pending.Any(w => w.Kind == "roll" && w.Id == run.Wait.Id));
            Check.Equal(0, dice.Count); Check.True(before.SequenceEqual(File.ReadAllBytes(dbPath)));
            var roll = new RollResponseRequest(Id(), run.Version, run.Wait.Id, "roll");
            var rolled = await Post<ActionResponse>(h, id, "rolls/respond", roll); Check.Equal(1, dice.Count);
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: configure);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var resume = new HarnessResumeRequest(Id(), rolled.Snapshot.Version);
            await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", resume);
            run = await Settled(h, id, run.Id, 3000); Check.Equal("completed", run.Status); Check.Equal(6, model.Calls); Check.Equal(1, dice.Count);
            var saved = h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!;
            Check.Equal(HarnessTools.CurrentVersion, saved.ToolContractVersion);
            Check.Equal(6, saved.Steps.Count(s => s.Kind == "model")); Check.True(saved.Steps.Single(s => s.ExecutionFrame is not null).ExecutionFrame!.DmChecklist is not null);
            string savedJson = HarnessJson.Serialize(saved);
            Check.True((await Post<HarnessRunView>(h, id, "harness/runs", original)).Replayed);
            Check.True((await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", resume)).Replayed);
            Check.True((await Post<ActionResponse>(h, id, "rolls/respond", roll)).Replayed);
            Check.Equal(savedJson, HarnessJson.Serialize(h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!));
            Check.Equal(6, model.Calls); Check.Equal(1, dice.Count);
            var activity = (await h.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{id}/activity"))!;
            Check.True(!HarnessJson.Serialize(activity).Contains("完整主持行动检查", StringComparison.Ordinal));
            Check.True(!HarnessJson.Serialize(activity).Contains("此非法提议不得保存", StringComparison.Ordinal));

            var guest = await HarnessBoundaryTests.Guest(h, owner);
            game = h.App.Services.GetRequiredService<GameService>();
            var auth = await game.AuthorizeHarness(id, guest.AccessToken, default);
            before = File.ReadAllBytes(dbPath);
            try
            {
                await game.ReadHarnessExecution(id, guest.AccessToken, auth.ActorId, saved.IntentId, saved.Input, auth.Version, default);
                throw new Exception("Accepted another seat's action progress");
            }
            catch (GameException e) { Check.Equal("harness_profile_changed", e.Code); }
            var ownFrame = await game.ReadHarnessExecution(id, guest.AccessToken, auth.ActorId, Id(), "另一个本人的输入", auth.Version, default);
            Check.Equal(0, ownFrame.DmChecklist!.Progress.RecordedSteps.Length);
            Check.Equal(0, ownFrame.DmChecklist.Progress.Pending.Length);
            Check.True(before.SequenceEqual(File.ReadAllBytes(dbPath))); Check.Equal(6, model.Calls);
        }
        finally { await h.DisposeAsync(); }
    }
}
