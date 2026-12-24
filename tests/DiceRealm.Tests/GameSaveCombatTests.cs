using System.Net.Http.Json;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;
using static DiceRealm.Tests.CombatFlow;
using static DiceRealm.Tests.GameSaveTests;

namespace DiceRealm.Tests;

internal static class GameSaveCombatTests
{
    private sealed class MissingChild : IHarnessRuntime
    {
        public bool Fault = true;
        private readonly Loop loop = new();
        public Task<HarnessCompletion> Execute(HarnessExecution execution, Func<HarnessCallback, CancellationToken, Task<JsonElement>> callback, CancellationToken ct) =>
            loop.Execute(execution, async (call, token) =>
            {
                var result = await callback(call, token);
                if (Fault && execution.Turns.Any(t => t.Contains("\"combatReturn\"")) && call.Turn == execution.Turns.Length - 1 && call.Kind == "tool" &&
                    HarnessJson.Read<HarnessToolRequest>(call.Payload).Name == "combat_delegate") throw new IOException("isolated durable delegation before child");
                return result;
            }, ct);
    }
    private static async Task<CreatedCampaign> CreateBattle(Host h, AdventureDocument document)
    {
        var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("读档战斗", "Arden", document,
            Preset with { CombatSystemPrompt = "独立战斗" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
        Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; Auth(h, owner.AccessToken); return owner;
    }
    private static HarnessModelReply Propose(HarnessModelRequest request, string label) => Tool("actions_propose", new { candidateId = HarnessExecutionProtocolTests.Frame(request)
        .GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray().Single(c => c.GetProperty("label").GetString() == RuleNames.Label(label)).GetProperty("id").GetString()! });

    public static async Task ALoadedFightHandsBackToItsStoryAgain()
    {
        var document = StandardCombatTests.Document(); string label = document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel;
        int parentCalls = 0, proposals = 0;
        var model = new Model((_, request) =>
        {
            var agent = HarnessExecutionProtocolTests.Frame(request).GetProperty("agent");
            if (agent.GetProperty("role").GetString() == "exploration")
                return ++parentCalls == 1 ? Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "交锋", []))
                    : Tool("world_record", new NarrativeHarnessArgs("战斗结束，继续探索。"));
            return Narration(request) ?? (++proposals == 1 ? Propose(request, label) : Tool("world_record", new NarrativeHarnessArgs("战斗结束，继续探索。")));
        });
        var dice = new SequenceDice(20, 1, 20, 1);
        await using var h = await Host.Start(dice: dice, configure: Configure(model)); var owner = await CreateBattle(h, document); string id = owner.Snapshot.Id;
        // Child narration calls vary with the battle; the assertions count parent calls and the one proposal.
        var parent = await StartSeeded(h, id, new(Id(), owner.Snapshot.Version, "调查现场")); await Settled(h, id, parent.Id); var battle = await Current(h, owner);
        await Settled(h, id, battle.Inputs[0].RunId); Check.Equal(1, parentCalls); Check.Equal(1, proposals);
        var save = await Save(h, id, "战斗待先攻"); var entry = await Entry(h, id, save.GetProperty("saveId").GetString()!);
        await EndBattle(h, owner); var told = await Settled(h, id, parent.Id); Check.True(told.Status == "completed", told.Status + "/" + told.Error); Check.Equal(2, parentCalls);
        await Load(h, id, entry); var runs = h.App.Services.GetRequiredService<HarnessRunStore>();
        Check.Equal("delegated", runs.Read(id, PartyEngine.HostId, parent.Id)!.Status); Check.Equal(2, parentCalls);
        // From where it was saved the fight is fought again, and the story takes it back and tells what came of it.
        await EndBattle(h, owner); Check.Equal("completed", (await Settled(h, id, parent.Id)).Status);
        var restored = runs.Read(id, PartyEngine.HostId, parent.Id)!;
        Check.Equal(1, restored.CombatReturns!.Count); Check.Equal(1, restored.Turns.Count(t => t.Contains("\"combatReturn\""))); Check.Equal(3, parentCalls); Check.Equal(4, dice.Count);
        Check.True(await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
            c => Task.FromResult(c.CombatAgentSessions!.Single().ReturnConsumed && c.CombatAgentSessions!.Single().Phase == "returned")));
        var next = await Start(h, (await h.Get(id))!, "在交锋结束后观察四周。"); Check.Equal("completed", (await Settled(h, id, next.Id)).Status); Check.Equal(4, parentCalls);
    }

    public static async Task ALoadedHandoffStartsItsFightHost()
    {
        foreach (bool recoverFirst in new[] { true, false })
        {
            var document = StandardCombatTests.Document(); document = document with { Scenes = document.Scenes.Select(s => s.Encounter is null ? s : s with { Encounter = s.Encounter with { Repeatable = true } }).ToArray() };
            string label = document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel;
            int parentCalls = 0, proposals = 0;
            var model = new Model((_, request) =>
            {
                var agent = HarnessExecutionProtocolTests.Frame(request).GetProperty("agent");
                if (agent.GetProperty("role").GetString() == "exploration")
                {
                    parentCalls++; return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "交锋", []));
                }
                var narration = Narration(request); if (narration is not null) return narration;
                proposals++; return Propose(request, label);
            });
            var runtime = new MissingChild(); var dice = new SequenceDice(20, 1);
            await using var h = await Host.Start(dice: dice, configure: Configure(model, runtime)); var owner = await CreateBattle(h, document); string id = owner.Snapshot.Id;
            var parent = await StartSeeded(h, id, new(Id(), owner.Snapshot.Version, "调查现场")); await Settled(h, id, parent.Id); var battle = await Current(h, owner);
            await Settled(h, id, battle.Inputs[0].RunId); await EndBattle(h, owner); Check.Equal("interrupted", (await Settled(h, id, parent.Id)).Status);
            battle = await Current(h, owner); string first = battle.Inputs[0].RunId; var runs = h.App.Services.GetRequiredService<HarnessRunStore>();
            Check.True(runs.Read(id, PartyEngine.HostId, first) is null); Check.Equal(2, parentCalls); Check.Equal(1, proposals);
            var save = await Save(h, id, "委派后尚无子运行"); var entry = await Entry(h, id, save.GetProperty("saveId").GetString()!);
            runtime.Fault = false;
            await Post<HarnessRunView>(h, id, $"harness/runs/{parent.Id}/resume", new HarnessResumeRequest(Id(), (await h.Get(id))!.Version));
            Check.Equal("waiting", (await Settled(h, id, first)).Status); Check.Equal(2, proposals);
            await Load(h, id, entry); Check.True(runs.Read(id, PartyEngine.HostId, first) is null); Check.Equal(2, proposals);
            var view = (await h.Http.GetFromJsonAsync<HarnessRunView>(Url(id, $"harness/runs/{parent.Id}")))!; Check.Equal("delegation", view.Recovery);
            if (recoverFirst)
            {
                await Post<HarnessRunView>(h, id, $"harness/runs/{parent.Id}/resume", new HarnessResumeRequest(Id(), (await h.Get(id))!.Version));
                Check.Equal("waiting", (await Settled(h, id, first)).Status); Check.Equal(3, proposals); Check.Equal(2, parentCalls); Check.Equal(battle.Id, (await Current(h, owner)).Id);
                continue;
            }
            Check.True((await h.Http.PostAsync(Url(id, $"harness/runs/{parent.Id}/cancel"), null)).IsSuccessStatusCode);
            var next = await Start(h, (await h.Get(id))!, "继续应对当前战斗。"); Check.Equal("waiting", (await Settled(h, id, next.Id)).Status);
            Check.Equal(3, proposals); Check.Equal(2, parentCalls); Check.Equal(2, dice.Count); Check.Equal(battle.Id, (await Current(h, owner)).Id);
            var terminal = runs.Read(id, PartyEngine.HostId, first)!; Check.Equal("cancelled", terminal.Status); Check.Equal(0, terminal.Steps.Count);
        }
    }
}
