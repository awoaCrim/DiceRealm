using System.Net.Http.Json;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class CombatNarrationHttpTests
{
    public static async Task RealPiSequentialBeatsReceiptsAndHistory()
    {
        await Scenario(false);
        await Scenario(true);
    }

    public static async Task StandaloneActionKeepsFreshInput()
    {
        await Scenario(false, standalone: true);
        await Scenario(true, standalone: true);
    }

    public static async Task TerminalBeatBeforeReturn()
    {
        var document = StandardCombatTests.Close(StandardCombatTests.Document(damageBonus: 20));
        string start = document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel;
        int stories = 0;
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request); var agent = frame.GetProperty("agent");
            if (agent.GetProperty("role").GetString() == "exploration")
                return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "进攻已经发生。", []));
            if (agent.TryGetProperty("narration", out var narration))
            {
                if (narration.GetProperty("pending").GetBoolean()) return Tool("world_record", new NarrativeHarnessArgs("结局剧情" + ++stories));
            }
            string candidate = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                .Single(c => c.GetProperty("label").GetString() == RuleNames.Label(start)).GetProperty("id").GetString()!;
            return Tool("actions_propose", new { candidateId = candidate });
        });
        var dice = new SequenceDice(1, 20, 20, 4, 4);
        await using var h = await Host.Start(dice: dice, configure: Configure(model, extra: b =>
        { b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); }));
        var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("终局叙述隔离", "Arden", document,
            Preset with { CombatSystemPrompt = "战斗终局提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
        Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; string id = owner.Snapshot.Id;
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        var parent = await Start(h, owner.Snapshot); parent = await Settled(h, id, parent.Id, 3000);
        var store = h.App.Services.GetRequiredService<CampaignStore>();
        var session = await store.Access(id, owner.AccessToken, false, c => Task.FromResult(CombatAgentSessions.Current(c)!));
        var child = await Settled(h, id, session.Inputs[0].RunId, 3000); Check.Equal("waiting", child.Status);
        var snapshot = (await h.Get(id))!;
        var confirmed = await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), snapshot.Version, snapshot.PendingRoll!.Id, "roll"));
        Check.Equal(5, dice.Count);
        await Post<HarnessRunView>(h, id, $"harness/runs/{child.Id}/resume", new HarnessResumeRequest(Id(), confirmed.Snapshot.Version));
        child = await Settled(h, id, child.Id, 3000); Check.True(child.Status == "completed", child.Status + ":" + child.Error);
        // The fall and the defeat came in one go and are told in one piece.
        Check.Equal(1, stories);
        var page = (await h.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{id}/activity"))!;
        Check.True(page.Entries.Any(e => e.Narrative == "结局剧情1"));
        for (int i = 0; i < 100; i++)
        {
            session = await store.Access(id, owner.AccessToken, false, c => Task.FromResult(c.CombatAgentSessions!.Single()));
            if (session.ReturnConsumed) break;
            await Task.Delay(25);
        }
        Check.True(session.ReturnConsumed && session.Return!.Status == "defeated");
        Check.True(session.Return!.Story!.Any(s => s.Text == "结局剧情1"));
        int calls = model.Calls; snapshot = (await h.Get(id))!;
        var denied = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/harness/runs", new HarnessInputRequest(Id(), snapshot.Version, "再次攻击"));
        Check.Equal(System.Net.HttpStatusCode.Conflict, denied.StatusCode); Check.Equal(calls, model.Calls); Check.Equal(5, dice.Count);
    }

    public static async Task MovementNarrationRefreshesOriginalInput()
    {
        foreach (var (plainText, singleMove, answered) in new[] { (false, false, false), (true, false, false), (false, true, false), (false, false, true) })
        {
            bool struck = false;
            var document = StandardCombatTests.Close();
            document = document with { Scenes = document.Scenes.Select(s => s.Id != "causeway" ? s : s with
            { Encounter = s.Encounter! with { Enemies = s.Encounter.Enemies.Select(e => e with { X = 5 }).ToArray() } }).ToArray() };
            string start = document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel;
            string input = singleMove ? "只往前走一格，然后停住。" : "靠近对面的敌人，进入巨剑范围后挥剑攻击，不结束回合。";
            bool moving = false, ending = false, refused = false;
            int stories = 0;
            var model = new Model((_, request) =>
            {
                var frame = HarnessExecutionProtocolTests.Frame(request); var agent = frame.GetProperty("agent");
                if (agent.GetProperty("role").GetString() == "exploration")
                    return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "迎战。", []));
                if (agent.TryGetProperty("narration", out var narration) && narration.GetProperty("pending").GetBoolean())
                {
                    string text = "本段实际动作已交付。" + ++stories;
                    return plainText ? Text(text) : Tool("world_record", new NarrativeHarnessArgs(text, Complete: true));
                }
                var candidates = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray().ToArray();
                string label = start;
                if (ending)
                {
                    if (!refused) { refused = true; return Tool("world_record", new NarrativeHarnessArgs("他站住了。", EndsTurn: true)); }
                    Check.True(request.Messages.Any(m => m.Content.Contains("turn_not_ended")), "A turn the player ended is not left standing");
                    label = "结束回合";
                }
                else if (moving)
                {
                    Check.True(request.Messages.Any(m => m.Content.Contains(input, StringComparison.Ordinal)), "The original compound input stays in the same Run");
                    var self = frame.GetProperty("combat").GetProperty("units").EnumerateArray().Single(u => u.GetProperty("id").GetString() == "player");
                    if (struck) return Tool("world_record", new NarrativeHarnessArgs("他一剑砍中，喝问对方降不降，对方啐了一口。"));
                    int x = self.GetProperty("x").GetInt32();
                    label = x < 4 ? $"移动至 {x + 1},2" : "Greatsword";
                }
                struck = answered && label == "Greatsword";
                bool more = moving && !singleMove && (struck || label != "Greatsword");
                string candidate = candidates.Single(c => c.GetProperty("label").GetString()!.Contains(RuleNames.Text(label), StringComparison.Ordinal)).GetProperty("id").GetString()!;
                return more ? Tool("actions_propose", new { candidateId = candidate, more }) : Tool("actions_propose", new { candidateId = candidate });
            });
            var dice = new SequenceDice(20, 1, 15, 3, 4, 3, 4);
            var configure = Configure(model, extra: b =>
            { b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); });
            var h = await Host.Start(dice: dice, configure: configure);
            try
            {
                var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("移动续接隔离", "Arden", document,
                    Preset with { CombatSystemPrompt = "独立战斗提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
                Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
                var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; string id = owner.Snapshot.Id;
                h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
                var parent = await Start(h, owner.Snapshot);
                await Settled(h, id, parent.Id, 3000);
                var session = await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
                    c => Task.FromResult(CombatAgentSessions.Current(c)!));
                var run = await Settled(h, id, session.Inputs[0].RunId, 3000);
                var s = (await h.Get(id))!;
                var initiative = await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"));
                await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), initiative.Snapshot.Version));
                run = await Settled(h, id, run.Id, 3000);
                Check.Equal("completed", run.Status); moving = true; s = (await h.Get(id))!;
                run = await Settled(h, id, (await Start(h, s, input)).Id, 3000);
                // Walks no enemy can strike at run on their own; the same input goes on to the attack.
                s = (await h.Get(id))!;
                if (singleMove)
                {
                    Check.Equal("completed", run.Status); Check.True(s.PendingRoll is null && s.PendingIntent is null);
                    Check.Equal(2, s.Combat!.Units.Single(u => u.Id == "player").X); Check.Equal(2, dice.Count);
                }
                else
                {
                    Check.True(run.Status == "completed", run.Status + "/" + run.Error);
                    // A blow told in the answer to the words it came with is not told again when the turn has passed.
                    Check.Equal(!answered, await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
                        c => Task.FromResult(StandardCombatEngine.NarrationPending(c))));
                    Check.True(s.PendingRoll is null && s.PendingIntent is null); Check.Equal(7, dice.Count);
                    int calls = model.Calls; string root = h.Root, snapshot = HarnessJson.Serialize(s);
                    await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: configure);
                    h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
                    Check.Equal(snapshot, HarnessJson.Serialize((await h.Get(id))!)); Check.Equal(calls, model.Calls); Check.Equal(7, dice.Count);
                    Check.Equal(3, s.Combat!.Log.Count(e => e.Kind == "combat.move" && e.ActorId == "player"));
                    Check.Equal(1, s.Combat.Log.Count(e => e.Kind == "attack" && e.ActorId == "player"));
                }
                Check.Equal("player", s.Combat!.ActiveActorId); Check.Equal(1, s.Combat.Round);
                Check.True(!s.Combat.Log.Any(e => e.Kind == "combat.end_turn"));
                if (!singleMove) continue;
                ending = true; run = await Settled(h, id, (await Start(h, s, "就站在这儿，结束回合。")).Id, 3000);
                Check.True(refused && run.Status == "completed", run.Status + "/" + run.Error);
                Check.Equal(1, (await h.Get(id))!.Combat!.Log.Count(e => e.Kind == "combat.end_turn" && e.ActorId == "player"));
            }
            finally { await h.DisposeAsync(); }
        }
    }

    // A foe who gives up to the words ends the fight, and what is left of them ends with it: the end is told once, by its own telling.
    public static async Task YieldThatEndsTheFightIsToldOnce()
    {
        var document = StandardCombatTests.Close();
        string start = document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel;
        bool talking = false, yielded = false, again = false; int stories = 0;
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request); var agent = frame.GetProperty("agent");
            if (agent.GetProperty("role").GetString() == "exploration")
                return agent.TryGetProperty("encounterId", out var encounter) && encounter.GetString() is { } waiting && !yielded
                    ? Tool("combat_delegate", new CombatDelegateArgs(waiting, "迎战。", [])) : Tool("world_record", new NarrativeHarnessArgs("堤道上静了下来。"));
            if (agent.TryGetProperty("narration", out var narration) && narration.GetProperty("pending").GetBoolean())
            { if (!yielded) return Tool("world_record", new NarrativeHarnessArgs("两边拔了刀。")); stories++; return Tool("world_record", new NarrativeHarnessArgs("他把刀一扔，跪了下来。")); }
            if (talking)
            {
                if (yielded) { again = true; return Tool("world_record", new NarrativeHarnessArgs("他把刀一扔，跪了下来，又讲了一遍。")); }
                yielded = true;
                string foe = frame.GetProperty("combat").GetProperty("units").EnumerateArray().Single(u => u.GetProperty("team").GetString() == "enemy").GetProperty("id").GetString()!;
                return Tool("combat_yield", new { unitId = foe, reason = "他不想死。", more = true });
            }
            return Tool("actions_propose", new { candidateId = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                .Single(c => c.GetProperty("label").GetString()!.Contains(RuleNames.Text(start), StringComparison.Ordinal)).GetProperty("id").GetString()! });
        });
        await using var h = await Host.Start(dice: new SequenceDice([20, 1, .. Enumerable.Repeat(1, 20)]), configure: Configure(model));
        var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("投降收场隔离", "Arden", document,
            Preset with { CombatSystemPrompt = "独立战斗提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
        Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; string id = owner.Snapshot.Id;
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        await Settled(h, id, (await Start(h, owner.Snapshot)).Id, 3000);
        var store = h.App.Services.GetRequiredService<CampaignStore>();
        var session = await store.Access(id, owner.AccessToken, false, c => Task.FromResult(CombatAgentSessions.Current(c)!));
        var run = await Settled(h, id, session.Inputs[0].RunId, 3000);
        var s = (await h.Get(id))!;
        var initiative = await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"));
        await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), initiative.Snapshot.Version));
        Check.Equal("completed", (await Settled(h, id, run.Id, 3000)).Status);
        talking = true;
        run = await Settled(h, id, (await Start(h, (await h.Get(id))!, "把刀扔了，不杀你！")).Id, 3000);
        Check.True(run.Status == "completed" && yielded, run.Status + "/" + run.Error);
        for (int i = 0; i < 200 && await store.Access(id, owner.AccessToken, false, c => Task.FromResult(StandardCombatEngine.NarrationPending(c))); i++) await Task.Delay(25);
        Check.True(!again, "The words were carried out; the end of the fight is not theirs to tell"); Check.Equal(1, stories);
        Check.Equal(1, (await h.Get(id))!.Events.Count(e => e.Narrative.Contains("跪了下来")));
    }

    // The foes are quicker and put the speaker down before the first turn: the opening is still told, beside the death save.
    public static async Task StruckDownBeforeTheFirstTurn()
    {
        var document = StandardCombatTests.Close(StandardCombatTests.Document(damageBonus: 8));
        document = document with { Scenes = document.Scenes.Select(s => s.Id != "causeway" ? s : s with
        { Encounter = s.Encounter! with { Enemies = Enumerable.Range(0, 3).Select(i =>
            new ContentEnemy("foe" + i, "敌人" + i, 2, 1 + i, 50, 12, 20, AttackBonus: 3, DamageBonus: 8, Tactic: "engage")).ToArray() } }).ToArray() };
        string start = document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel;
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request); var agent = frame.GetProperty("agent");
            if (agent.GetProperty("role").GetString() == "exploration")
                return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "迎战。", []));
            if (agent.TryGetProperty("narration", out var narration) && narration.GetProperty("pending").GetBoolean())
                return Tool("world_record", new NarrativeHarnessArgs("他们抢先扑上来，把他打翻在地。"));
            return Tool("actions_propose", new { candidateId = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                .Single(c => c.GetProperty("label").GetString()!.Contains(RuleNames.Text(start), StringComparison.Ordinal)).GetProperty("id").GetString()! });
        });
        var dice = new SequenceDice([1, 20, 19, 18, 19, 3, 19, 3, .. Enumerable.Repeat(1, 20)]);
        await using var h = await Host.Start(dice: dice, configure: Configure(model));
        var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("先手倒地隔离", "Arden", document,
            Preset with { CombatSystemPrompt = "独立战斗提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
        Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; string id = owner.Snapshot.Id;
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        Check.Equal("delegated", (await Settled(h, id, (await Start(h, owner.Snapshot)).Id, 3000)).Status);
        var session = await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false, c => Task.FromResult(CombatAgentSessions.Current(c)!));
        var run = await Settled(h, id, session.Inputs[0].RunId, 3000); var s = (await h.Get(id))!;
        s = (await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"))).Snapshot;
        Check.Equal(0, s.Character!.HitPoints); Check.True(s.PendingRoll is { Available: true }, "The death save waits");
        await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), s.Version));
        run = await Settled(h, id, run.Id, 3000); Check.True(run.Status == "completed", run.Status + "/" + run.Error);
        s = (await h.Get(id))!; Check.True(s.Events.Any(e => e.Narrative.Contains("把他打翻在地")) && s.PendingRoll is { Available: true });
        s = (await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"))).Snapshot;
        Check.True(s.Combat!.Units.Single(u => u.Id == "player").Standard!.DeathFailures > 0 || s.Combat.Status != "active");
    }

    public static async Task AutomaticDeathSaveContinuesNarratedBattle()
    {
        foreach (bool direct in new[] { false, true })
        {
            var document = StandardCombatTests.Close(StandardCombatTests.Document(damageBonus: 8));
            document = document with { Scenes = document.Scenes.Select(s => s.Id != "causeway" ? s : s with
            { Encounter = s.Encounter! with { Enemies = Enumerable.Range(0, 3).Select(i =>
                new ContentEnemy("foe" + i, "敌人" + i, 2, 1 + i, 50, 12, 20, AttackBonus: 3, DamageBonus: 8, Tactic: "engage")).ToArray() } }).ToArray() };
            string start = document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel;
            bool ending = false, endChosen = false;
            int beats = 0;
            var model = new Model((_, request) =>
            {
                var frame = HarnessExecutionProtocolTests.Frame(request); var agent = frame.GetProperty("agent");
                if (agent.GetProperty("role").GetString() == "exploration")
                    return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "迎战。", []));
                if (agent.TryGetProperty("narration", out var narration))
                {
                    if (narration.GetProperty("pending").GetBoolean()) return Tool("world_record", new NarrativeHarnessArgs("死亡豁免流程剧情" + ++beats));
                }
                string label = ending ? "结束回合" : start;
                Check.True(!ending || !endChosen, "No second end-turn or manual death-save choice");
                if (ending) endChosen = true;
                string candidate = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                    .Single(c => c.GetProperty("label").GetString()!.Contains(RuleNames.Text(label), StringComparison.Ordinal)).GetProperty("id").GetString()!;
                return Tool("actions_propose", new { candidateId = candidate });
            });
            // Once the player is down the other foes swing at them (advantage: two d20s each); natural 1s miss.
            var dice = new SequenceDice(20, 1, 1, 1, 15, 4, 1, 1, 1, 1, 10, 1, 1, 1, 1, 1, 1, 20);
            var configure = Configure(model, extra: b =>
            { b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); });
            var h = await Host.Start(dice: dice, configure: configure);
            try
            {
                var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("自动死亡豁免隔离", "Arden", document,
                    Preset with { CombatSystemPrompt = "独立战斗提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
                Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
                var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; string id = owner.Snapshot.Id;
                h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
                async Task<CombatAgentSession> Session() => await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
                    c => Task.FromResult(CombatAgentSessions.Current(c)!));
                var parent = await Settled(h, id, (await Start(h, owner.Snapshot)).Id, 3000);
                Check.Equal("delegated", parent.Status);
                var run = await Settled(h, id, (await Session()).Inputs[0].RunId, 3000);
                var s = (await h.Get(id))!;
                var initiative = await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"));
                await Post<HarnessRunView>(h, id, $"harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), initiative.Snapshot.Version));
                run = await Settled(h, id, run.Id, 3000); Check.Equal("completed", run.Status); Check.Equal(4, dice.Count);
                ending = true; s = (await h.Get(id))!;
                if (direct)
                {
                    // A choice inside the seat's own turn resolves at once and waits for the turn's narration.
                    int turnCalls = model.Calls;
                    var step = s.ActionOptions!.First(o => o.Kind == "combat.switch");
                    var swap = new ActionRequest(Id(), s.Version, "combat.switch", step.Target);
                    s = (await Post<ActionResponse>(h, id, "actions/propose", swap)).Snapshot;
                    Check.True(s.AvailableActions.Any(a => a.Kind == "combat.end_turn"), "the turn goes on");
                    Check.True((await Session()).Inputs.All(i => i.Command is null)); Check.Equal(turnCalls, model.Calls);
                    var command = new ActionRequest(Id(), s.Version, "combat.end_turn");
                    await Post<ActionResponse>(h, id, "actions/propose", command);
                }
                else
                {
                    run = await Settled(h, id, (await Start(h, s, "结束我的回合")).Id, 3000);
                    Check.True(run.Status == "completed", run.Status + "/" + run.Error);
                }
                run = await CombatFlow.Telling(h, owner); Check.True(run.Status == "completed", run.Status + "/" + run.Error);
                s = (await h.Get(id))!;
                Check.Equal(10, dice.Count); Check.Equal(0, s.Character!.HitPoints); Check.True(s.PendingRoll is { Available: true });
                string first = s.PendingRoll!.Id;
                int callsBeforeSave = model.Calls;
                await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), s.Version, first, "roll"));
                run = await CombatFlow.Telling(h, owner, 2); Check.True(run.Status == "completed", run.Status + "/" + run.Error);
                Check.Equal(1, model.Calls - callsBeforeSave);
                s = (await h.Get(id))!;
                Check.Equal(17, dice.Count); Check.Equal(3, s.Combat!.Round);
                Check.Equal(1, s.Combat.Units.Single(u => u.Id == "player").Standard!.DeathSuccesses);
                Check.True(s.PendingRoll is { Available: true } && s.PendingRoll.Id != first, "The next round automatically asks for the next death save");
                Check.Equal(1, s.Combat.Log.Count(e => e.Kind == "combat.end_turn"));
                int calls = model.Calls; string snapshot = HarnessJson.Serialize(s), root = h.Root;
                await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: configure);
                h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
                Check.Equal(snapshot, HarnessJson.Serialize((await h.Get(id))!)); Check.Equal(calls, model.Calls); Check.Equal(17, dice.Count);
                var wake = new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll");
                // Waking on the seat's own turn is told with the rest of that turn.
                int wakeCalls = model.Calls; await Post<ActionResponse>(h, id, "rolls/respond", wake);
                Check.Equal(2, (await Session()).Inputs.Count(i => i.Command is not null)); Check.Equal(wakeCalls, model.Calls);
                s = (await h.Get(id))!; Check.Equal(18, dice.Count); Check.Equal(1, s.Character!.HitPoints);
                Check.Equal(3, s.Combat!.Round); Check.Equal("player", s.Combat.ActiveActorId);
                Check.True(s.PendingRoll is null && s.Combat.Standard!.Wait is null);
                Check.True(s.Combat.Units.Single(u => u.Id == "player").ActionAvailable);
                calls = model.Calls;
                Check.True((await Post<ActionResponse>(h, id, "rolls/respond", wake)).Replayed);
                Check.Equal(calls, model.Calls); Check.Equal(18, dice.Count);
                Console.WriteLine("Death-save continuation: three NPC turns (missed finishing swings) told in 1 fake-model call, one confirmed save, all turn logs retained; restart and receipt replay add zero calls/dice.");
            }
            finally { await h.DisposeAsync(); }
        }
    }

    public static async Task DirectCommandContinuesWithoutNewInput()
    {
        await Scenario(false, direct: true);
        await Scenario(true, direct: true);
    }

    // Opening, editing and cancelling a Magic Missile plan spends nothing: no story beat, no model
    // call, and the next edit is offered at once. The paid cast narrates the volley it fires.
    public static async Task MissilePlanEditsAreNotNarrated()
    {
        var document = StandardCombatTests.Close();
        string start = document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel;
        var narrated = new List<string>();
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request);
            var agent = frame.GetProperty("agent");
            if (agent.GetProperty("role").GetString() == "exploration")
                return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "法师迎战。", []));
            if (agent.TryGetProperty("narration", out var narration))
            {
                if (narration.GetProperty("pending").GetBoolean())
                {
                    if (frame.TryGetProperty("tell", out var tell)) narrated.AddRange(tell.GetProperty("deeds").EnumerateArray().Select(d => d.GetString()!));
                    return Tool("world_record", new NarrativeHarnessArgs("战斗剧情段" + narrated.Count));
                }
            }
            string candidate = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                .Single(c => c.GetProperty("label").GetString() == RuleNames.Label(start)).GetProperty("id").GetString()!;
            return Tool("actions_propose", new { candidateId = candidate });
        });
        var dice = new SequenceDice(20, 1, 2, 2, 2);
        await using var h = await Host.Start(dice: dice, configure: Configure(model, extra: b =>
        {
            b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>();
        }));
        var owner = await Create(h, document, CharacterEngine.Wizard); string id = owner.Snapshot.Id;
        var parent = await Settled(h, id, (await Start(h, owner.Snapshot)).Id, 3000);
        Check.Equal("delegated", parent.Status);
        async Task<CombatAgentSession> Session() => await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
            c => Task.FromResult(CombatAgentSessions.Current(c)!));
        var child = await Settled(h, id, (await Session()).Inputs[0].RunId, 3000);
        Check.Equal("waiting", child.Status);
        var s = (await h.Get(id))!;
        s = (await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"))).Snapshot;
        await Post<HarnessRunView>(h, id, $"harness/runs/{child.Id}/resume", new HarnessResumeRequest(Id(), s.Version));
        child = await Settled(h, id, child.Id, 3000); Check.Equal("completed", child.Status);

        int calls = model.Calls, inputs = (await Session()).Inputs.Count;
        s = (await h.Get(id))!; string guardian = s.Combat!.Units.Single(u => u.Team == "enemy").Id;
        async Task<CampaignSnapshot> Button(string kind, string target = "")
        {
            var current = (await h.Get(id))!;
            return (await Post<ActionResponse>(h, id, "actions/propose", new ActionRequest(Id(), current.Version, kind, target))).Snapshot;
        }
        s = await Button("combat.cast", s.AvailableActions.Single(a => a.Kind == "combat.cast" && a.Label.StartsWith("Magic Missile /", StringComparison.Ordinal)).Target);
        Check.Equal("missile-allocation", s.Combat!.Standard!.Wait!.Kind);
        foreach (string target in new[] { "one/" + guardian, "undo", "one/" + guardian })
        {
            Check.True(s.AvailableActions.Any(a => a.Kind == "combat.missile_allocate" && a.Target == target), "Each edit is offered at once: " + target);
            s = await Button("combat.missile_allocate", target);
        }
        s = await Button("combat.missile_allocate", "all/" + guardian);
        Check.True(s.AvailableActions.Any(a => a.Kind == "combat.missile_cast"));
        Check.Equal(inputs, (await Session()).Inputs.Count); Check.Equal(calls, model.Calls); Check.Equal(2, dice.Count);
        Check.True(s.Combat!.Log.Count(l => l.Kind == "missile_allocation") == 5, "The plan stays in the battle log.");

        s = await Button("combat.missile_cast");
        Check.True(s.PendingRoll is null);
        Check.Equal(5, dice.Count); Check.Equal(41, s.Combat!.Units.Single(u => u.Id == guardian).HitPoints);
        // The cast is told when the turn passes, with the volley it fired.
        Check.True((await Session()).Inputs.All(i => i.Command is null));
        var end = new ActionRequest(Id(), s.Version, "combat.end_turn");
        await Post<ActionResponse>(h, id, "actions/propose", end);
        // The guardian strikes back and the wizard is asked about Shield: the turn is told once that is answered.
        s = (await h.Get(id))!; Check.Equal("reaction", s.Combat!.Standard!.Wait!.Kind); Check.True((await Session()).Inputs.All(i => i.Command is null));
        await Button("combat.react", s.AvailableActions.First(a => a.Kind == "combat.react" && a.Label.Contains("Shield", StringComparison.Ordinal)).Target);
        Check.Equal("completed", (await CombatFlow.Telling(h, owner)).Status);
        Check.True(narrated.Count(d => d.Contains("力场")) > 0, string.Join(",", narrated));
        Check.True(!narrated.Any(d => d.Contains("分配")), "Plan edits never reach the story: " + string.Join(",", narrated));
    }

    private static async Task Scenario(bool plainText, bool standalone = false, bool direct = false)
    {
        // All three enemy turns run in one batch and are told in one beat, once the player's turn has passed.
        const int total = 10, bonus = 1;
        var document = StandardCombatTests.Close(StandardCombatTests.Document(damageBonus: bonus));
        document = document with { Scenes = document.Scenes.Select(s => s.Id != "causeway" ? s : s with
        {
            Encounter = s.Encounter! with { Enemies = Enumerable.Range(0, 3).Select(i =>
                new ContentEnemy("foe" + i, "敌人" + i, 2, 1 + i, 50, 12, 20, AttackBonus: 3, DamageBonus: bonus, Tactic: "engage")).ToArray() }
        }).ToArray() };
        string start = document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel;
        var dice = new SequenceDice(20, 1, 1, 1, 15, 1, 15, 1, 15, 1);
        var beatActors = new List<string>();
        bool endTurn = false, duplicateSent = false;
        int beat = 0;
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request);
            var agent = frame.GetProperty("agent");
            if (direct && endTurn)
            {
                // Only what has passed is there to write: no words to answer, nothing to choose, and the page of a report.
                Check.True(!frame.GetProperty("context").EnumerateObject().Any(p => p.Name == "intent") && !frame.EnumerateObject().Any(p => p.Name is "dmChecklist" or "board" or "map"));
                Check.True(request.Report && request.Rules.StartsWith(HarnessRuleBook.Report, StringComparison.Ordinal));
                Check.True(!request.Tools.Any(t => t.Name is "actions_propose" or "ask_player"));
            }
            if (agent.GetProperty("role").GetString() == "exploration")
                return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "对方开始进攻。", []));
            if (agent.TryGetProperty("narration", out var narration))
            {
                if (narration.GetProperty("pending").GetBoolean())
                {
                    Check.True(!request.Tools.Any(t => t.Name is "actions_propose" or "ask_player"));
                    var deeds = frame.TryGetProperty("tell", out var tell) ? tell.GetProperty("deeds").EnumerateArray().Select(d => d.GetString()!).ToArray() : [];
                    var actors = frame.GetProperty("combat").GetProperty("units").EnumerateArray().Where(u => u.GetProperty("team").GetString() == "enemy")
                        .Select(u => u.GetProperty("name").GetString()!).Where(name => deeds.Any(d => d.Contains(name))).ToArray();
                    if (endTurn && !duplicateSent)
                    {
                        duplicateSent = true;
                        return Tool("world_record", new NarrativeHarnessArgs("相同公开正文",
                            PrivateMessages: [new(["player"], "相同公开正文")]));
                    }
                    if (actors.Length > 0)
                    {
                        beatActors.AddRange(actors);
                        Check.Equal(total, dice.Count); Check.Equal(3, actors.Length);
                    }
                    string story = "逐行动剧情段" + ++beat;
                    return plainText ? Text(story) : Tool("world_record", new NarrativeHarnessArgs(story));
                }
            }
            var candidates = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray();
            string candidate = candidates.Single(c => c.GetProperty("label").GetString() == RuleNames.Label(endTurn ? "结束回合" : start)).GetProperty("id").GetString()!;
            return Tool("actions_propose", new { candidateId = candidate });
        });
        var configure = Configure(model, extra: b =>
        {
            if (direct) b.Logging.AddConsole().SetMinimumLevel(LogLevel.Warning);
            b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry();
            b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>();
        });
        var h = await Host.Start(dice: dice, configure: configure);
        try
        {
            var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("逐行动叙述隔离", "Arden", document,
                Preset with { CombatSystemPrompt = "独立战斗提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
            Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!;
            string id = owner.Snapshot.Id; h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var parent = await Start(h, owner.Snapshot);
            parent = await Settled(h, id, parent.Id, 3000);
            Check.Equal("delegated", parent.Status);
            var session = await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
                c => Task.FromResult(CombatAgentSessions.Current(c)!));
            var child = await Settled(h, id, session.Inputs[0].RunId, 3000);
            Check.True(child.Status == "waiting", child.Status + ":" + child.Error); Check.Equal(0, dice.Count);
            var snapshot = (await h.Get(id))!;
            var consent = new RollResponseRequest(Id(), snapshot.Version, snapshot.PendingRoll!.Id, "roll");
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: configure);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var confirmed = await Post<ActionResponse>(h, id, "rolls/respond", consent);
            await Post<HarnessRunView>(h, id, $"harness/runs/{child.Id}/resume", new HarnessResumeRequest(Id(), confirmed.Snapshot.Version));
            child = await Settled(h, id, child.Id, 3000); Check.True(child.Status == "completed", child.Status + ":" + child.Error);
            Check.Equal(4, dice.Count); Check.Equal(1, beat);
            session = await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
                c => Task.FromResult(CombatAgentSessions.Current(c)!));
            Check.Equal(1, session.Inputs.Count); // the original roll owner resumes; no competing automatic run
            snapshot = (await h.Get(id))!;
            if (standalone)
            {
                var button = new ActionRequest(Id(), snapshot.Version, "combat.dash");
                var action = await Post<ActionResponse>(h, id, "actions/propose", button);
                Check.Equal("resolved", action.Resolution.Status); Check.Equal(4, dice.Count);
                var buttonSession = await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
                    c => Task.FromResult(CombatAgentSessions.Current(c)!));
                // A button inside the seat's own turn waits for the turn's narration.
                Check.True(buttonSession.Inputs.All(i => i.Command is null)); Check.Equal(1, beat);
                await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: configure);
                h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
                var buttonReplay = await Post<ActionResponse>(h, id, "actions/propose", button);
                Check.True(buttonReplay.Replayed); Check.Equal(4, dice.Count);
                snapshot = (await h.Get(id))!;
            }
            endTurn = true;
            var input = new HarnessInputRequest(Id(), snapshot.Version, "结束我的回合。");
            HarnessRunView run;
            var directCommand = new ActionRequest(Id(), snapshot.Version, "combat.end_turn");
            if (direct)
            {
                var accepted = await Post<ActionResponse>(h, id, "actions/propose", directCommand);
                Check.Equal("resolved", accepted.Resolution.Status);
                session = await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
                    c => Task.FromResult(CombatAgentSessions.Current(c)!));
                var commandInput = session.Inputs.SingleOrDefault(i => i.Command is not null);
                Check.True(commandInput is not null, "The committed button command must schedule its narration automatically.");
                run = (await h.Http.GetFromJsonAsync<HarnessRunView>($"/api/v1/campaigns/{id}/harness/runs/{commandInput!.RunId}"))!;
                Check.Equal("", run.Input);
                var replayCommand = await Post<ActionResponse>(h, id, "actions/propose", directCommand);
                Check.True(replayCommand.Replayed);
            }
            else
            {
                run = await Post<HarnessRunView>(h, id, "harness/runs", input);
                // The words are carried out and end there; the turn is told by itself.
                run = await Settled(h, id, run.Id, 3000); Check.Equal("completed", run.Status); Check.Equal("", run.Text);
                run = await CombatFlow.Telling(h, owner);
                session = await CombatFlow.Current(h, owner);
            }
            run = await Settled(h, id, run.Id, 3000);
            Check.True(run.Status == "completed", run.Status + ":" + run.Error);
            int expectedBeats = 2;
            Check.Equal(3, beatActors.Distinct().Count()); Check.Equal(total, dice.Count); Check.Equal(expectedBeats, beat);
            var stored = h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, "player", run.Id)!;
            Check.Equal(HarnessTools.CurrentVersion, stored.ToolContractVersion);
            Check.Equal(HarnessTools.CurrentVersion, session.ToolContractVersion);
            Check.True(stored.Steps.Any(s => s.ToolRequest?.Name == "world_record" && s.Result!.Value.GetRawText().Contains("harness_invalid_payload")));
            var page = (await h.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{id}/activity?after=0&limit=100"))!;
            var entries = page.Entries.Where(e => e.Narrative.StartsWith("逐行动剧情段")).ToArray();
            Check.Equal(expectedBeats, entries.Length);
            Check.True(entries.Select(e => e.Narrative).SequenceEqual(Enumerable.Range(1, expectedBeats).Select(i => "逐行动剧情段" + i)));
            Check.True(!HarnessJson.Serialize(page).Contains("相同公开正文"));
            // Either way it is filed under the turn that passed, never under the words.
            Check.True(entries[1].ContinuationOf > 0);
            foreach (var entry in entries)
            {
                var detail = (await h.Http.GetFromJsonAsync<ActivityEntry>($"/api/v1/campaigns/{id}/activity/{entry.Sequence}"))!;
                Check.Equal(entry.Narrative, detail.Narrative);
            }
            int calls = model.Calls;
            async Task Replay()
            {
                if (direct) Check.True((await Post<ActionResponse>(h, id, "actions/propose", directCommand)).Replayed);
                else Check.True((await Post<HarnessRunView>(h, id, "harness/runs", input)).Replayed);
            }
            await Replay();
            await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: configure);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            await Replay();
            if (direct)
            {
                var restored = await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
                    c => Task.FromResult(CombatAgentSessions.Current(c)!));
                Check.Equal(1, restored.Inputs.Count(i => i.Command is not null));
                Check.Equal(2, restored.Inputs.Count);
                Check.True(!page.Entries.Any(e => e.Origin?.Input == "结束我的回合。"));
                Check.Equal(directCommand.ExpectedVersion + 1, entries[1].ContinuationOf);
            }
            var reopened = (await h.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{id}/activity?after=0&limit=100"))!;
            Check.Equal(HarnessJson.Serialize(page), HarnessJson.Serialize(reopened));
            // After a hundred later events the telling still reads the same.
            await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, true, c =>
            {
                for (int i = 0; i < 105; i++) c.Events.Add(new(Id(), ++c.Version, "fixture", "public", "", "fixture", DateTimeOffset.UtcNow, null));
                return Task.FromResult(0);
            });
            foreach (var entry in entries)
            {
                var cold = (await h.Http.GetFromJsonAsync<ActivityEntry>($"/api/v1/campaigns/{id}/activity/{entry.Sequence}"))!;
                Check.Equal(entry.Narrative, cold.Narrative); Check.Equal(entry.ContinuationOf, cold.ContinuationOf);
            }
            Check.Equal(calls, model.Calls); Check.Equal(total, dice.Count);
            Console.WriteLine("Narration actual Node/Pi/MCP: three enemies told in one beat, duplicate rejection, own consent restart, ordered activity/detail and receipt replay; zero real-provider calls.");
        }
        finally { await h.DisposeAsync(); }
    }
}
