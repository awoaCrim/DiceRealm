using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class HarnessEfficiencyTests
{
    private static JsonElement Output(HarnessModelRequest request, string name) =>
        JsonDocument.Parse(request.Messages.Last(m => m.Role == "tool" && m.Name == name).Content).RootElement.Clone();
    private static HarnessModelReply Batch(params string[] names) => new("", names.Select((name, i) =>
        new HarnessToolCall("read-" + i, name, HarnessJson.Element(new { }))).ToArray(), 10, 10);

    public static Task UnchangedMemoryRetainsProvenance()
    {
        var campaign = TestContent.Campaign("harbor", "No-op");
        var original = new WorldMemoryEntry("known-clue", "clue", "路标", "码头有一个路标。", "known", "harbor", 7, 1, 1, "original-actor", "dm");
        campaign.WorldMemory.Add(original);
        var proposal = new WorldMemoryProposal(original.Id, original.Kind, " 路标 ", original.Summary + "\n", original.Status, original.SceneId);
        var ids = new HashSet<string> { original.Id }; var scenes = new HashSet<string> { "harbor" };
        var plan = WorldMemories.Plan(campaign, [proposal], ids, scenes, 3, "harness");
        Check.Equal(0, plan.Length); WorldMemories.Apply(campaign, plan); Check.Equal(original, campaign.WorldMemory.Single());
        Check.Throws<GameException>(() => WorldMemories.Plan(campaign, [proposal, proposal], ids, scenes, 3, "harness"));
        Check.Throws<GameException>(() => WorldMemories.Plan(campaign, [proposal, proposal with { Summary = "实际修改" }], ids, scenes, 3, "harness"));
        Check.Throws<GameException>(() => WorldMemories.Plan(campaign, [proposal], new HashSet<string>(), scenes, 3, "harness"));
        Check.Throws<GameException>(() => WorldMemories.Plan(campaign, [proposal with { SceneId = "unvisited" }], ids, scenes, 3, "harness"));
        plan = WorldMemories.Plan(campaign, [proposal with { Summary = "新增路线说明。" }], ids, scenes, 3, "harness");
        Check.Equal(1, plan.Length); Check.Equal(8, plan[0].Revision); Check.Equal(original.OriginSequence, plan[0].OriginSequence);
        return Task.CompletedTask;
    }

    public static async Task UnchangedMemoryNarrativeReceiptAndRestart()
    {
        WorldMemoryEntry? original = null;
        var model = new Model((i, request) =>
        {
            if (i == 1) return Tool("world_record", new NarrativeHarnessArgs("第一段公开叙事。", [new("", "clue", "记忆幂等", "内容保持不变。", "known", "harbor")], Complete: false));
            if (i == 2)
            {
                original = HarnessJson.Read<WorldMemoryEntry>(Output(request, "world_record").GetProperty("memory")[0]);
                return Tool("context_read"); // contract 3 expires object references on every write
            }
            if (i == 3)
                return Tool("world_record", new NarrativeHarnessArgs("第二段叙事仍须保存。", [new(original!.Id, original.Kind, original.Name, original.Summary, original.Status, original.SceneId)], Complete: false));
            if (i == 4)
            {
                Check.Equal(0, Output(request, "world_record").GetProperty("memory").GetArrayLength());
                return Tool("ask_player", new { question = "下一步？" });
            }
            return Text("已经保存原记忆与新叙事。");
        });
        var host = await Host.Start(configure: Configure(model));
        try
        {
            var owner = await Create(host); string id = owner.Snapshot.Id;
            var request = new HarnessInputRequest(Id(), owner.Snapshot.Version, "记下线索");
            var run = await Post<HarnessRunView>(host, id, "harness/runs", request); run = await Settled(host, id, run.Id);
            Check.True(run.Status == "waiting", run.Status + "/" + run.Error);
            var snapshot = (await host.Get(id))!; Check.Equal(original!, snapshot.WorldMemory!.Single());
            Check.True(snapshot.Events.Any(e => e.Narrative == "第二段叙事仍须保存。"));
            int version = snapshot.Version;
            string root = host.Root; await host.DisposeAsync(); host = await Host.Start(root, configure: Configure(model));
            host.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            Check.True((await Post<HarnessRunView>(host, id, "harness/runs", request)).Replayed);
            Check.Equal(4, model.Calls); Check.Equal(version, (await host.Get(id))!.Version);
            await Post<HarnessRunView>(host, id, $"harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), version, "继续"));
            run = await Settled(host, id, run.Id); Check.Equal("completed", run.Status);
            Check.Equal(original!, (await host.Get(id))!.WorldMemory!.Single()); Check.Equal(5, model.Calls);
        }
        finally { await host.DisposeAsync(); }
    }
}
