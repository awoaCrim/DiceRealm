using System.Net;
using System.Net.Http.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class CombatAgentMultiplayerTests
{
    public static async Task GroupConsentScopedContinuationAndSerialization()
    {
        var document = StandardCombatTests.Document();
        document = document with { Scenes = document.Scenes.Select(s => s.Id == "causeway" ? s with { SafeRest = true } : s).ToArray() };
        string startLabel = document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel;
        string providerIdentity = new('c', 64);
        int narrated = 0;
        var model = new Model((call, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request);
            if (CombatFlow.Narration(request) is { } narration) { narrated++; return narration; }
            int n = call - narrated;
            if (n == 1) return Tool("combat_delegate", new CombatDelegateArgs(frame.GetProperty("agent").GetProperty("encounterId").GetString()!, "拦截真实攻击。", []));
            if (n == 2)
            {
                string candidate = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                    .Single(c => c.GetProperty("label").GetString() == RuleNames.Label(startLabel)).GetProperty("id").GetString()!;
                return Tool("actions_propose", new { candidateId = candidate }) with
                    { ProviderContinuation = new(providerIdentity, HarnessJson.Element(new { signature = "A_NATIVE_PRIVATE" })) };
            }
            string body = HarnessJson.Serialize(request);
            if (n == 3)
            {
                Check.True(!request.PriorProviderIdentities.Contains(providerIdentity), "another seat's input does not bind this one to its model");
                Check.Equal(0, request.ProviderHistory.Length); Check.True(!body.Contains("A_NATIVE_PRIVATE"));
                Check.True(!frame.GetProperty("agent").TryGetProperty("handoff", out _));
                return Tool("world_record", new NarrativeHarnessArgs("我方仍守住位置。", [], Private: "B_PRIVATE_DISCOVERY"));
            }
            if (n == 4) return Tool("ask_player", new { question = "你要守住哪位同伴？" });
            Check.True(!body.Contains("B_PRIVATE_DISCOVERY"));
            string sessionId = frame.GetProperty("agent").GetProperty("sessionId").GetString()!;
            if (n == 5) return Tool("combat_history_read", new CombatHistoryReadArgs(sessionId, "events"));
            var recalled = ReadReply<CombatHistoryPage>(request.Messages.Last(m => m.Role == "tool").Content);
            Check.True(recalled.Entries.All(e => e.Kind != "private_discovery"), "Host's playing model cannot recall a peer's private text.");
            if (recalled.HasMore) return Tool("combat_history_read", new CombatHistoryReadArgs(sessionId, recalled.Scope, recalled.NextAfter, recalled.Through));
            if (recalled.Scope == "events") return Tool("combat_history_read", new CombatHistoryReadArgs(sessionId, "inputs"));
            return Tool("world_record", new NarrativeHarnessArgs("你仍在当前战斗中守护同伴。", []));
        });
        // The guest goes first: a seat speaks with the battle host in its own turn.
        var dice = new SequenceDice(19, 20, 1);
        await using var h = await Host.Start(dice: dice, configure: Configure(model));
        var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("多人战斗隔离", "Arden", document,
            Preset with { CombatSystemPrompt = "独立战斗提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
        Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!;
        var guest = await HarnessBoundaryTests.Guest(h, owner);
        string id = owner.Snapshot.Id;
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        // This fixed dialogue script covers legacy consent/history ownership, not v49's
        // additional per-unit narration slots (covered by CombatNarrationHttpTests).
        var parent = await StartSeeded(h, id, new(Id(), (await h.Get(id))!.Version, "我拦住这次攻击。")); parent = await Settled(h, id, parent.Id);
        Check.Equal("delegated", parent.Status);
        var session = await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false, c => Task.FromResult(CombatAgentSessions.Current(c)!));
        var child = await Settled(h, id, session.Inputs[0].RunId); Check.Equal("waiting", child.Status);
        var a = (await h.Get(id))!;
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
        var b = (await h.Get(id))!;
        Check.Equal(session.Id, b.PendingRoll!.BattleSessionId); Check.True(b.PendingRoll.Id != a.PendingRoll!.Id);
        var wrong = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/rolls/respond", new RollResponseRequest(Id(), b.Version, a.PendingRoll.Id, "roll"));
        Check.Equal(HttpStatusCode.Conflict, wrong.StatusCode); Check.Equal(0, dice.Count);
        b = (await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), b.Version, b.PendingRoll.Id, "roll"))).Snapshot;
        Check.Equal(0, dice.Count);
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        a = (await h.Get(id))!;
        await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), a.Version, a.PendingRoll!.Id, "roll"));
        Check.Equal(3, dice.Count);
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
        var spoken = await Start(h, (await h.Get(id))!, "我提醒同伴注意对方的动作。"); spoken = await Settled(h, id, spoken.Id);
        Check.True(spoken.Status == "completed", spoken.Status + ":" + spoken.Error);
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        a = (await h.Get(id))!;
        await Post<HarnessRunView>(h, id, $"harness/runs/{child.Id}/resume", new HarnessResumeRequest(Id(), a.Version));
        child = await Settled(h, id, child.Id); Check.True(child.Status == "completed", child.Status + ":" + child.Error);
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
        await Post<ActionResponse>(h, id, "actions/propose", new ActionRequest(Id(), (await h.Get(id))!.Version, "combat.end_turn"));
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        child = await Settled(h, id, (await Start(h, (await h.Get(id))!, "我护住同伴。")).Id); Check.Equal("player", child.Wait!.Kind);
        a = (await h.Get(id))!;
        await Post<HarnessRunView>(h, id, $"harness/runs/{child.Id}/resume", new HarnessResumeRequest(Id(), a.Version, "守住身边同伴。"));
        child = await Settled(h, id, child.Id); Check.True(child.Status == "completed", child.Status + ":" + child.Error);
        Check.Equal(session.Id, child.BattleSessionId); Check.True(model.Calls >= 8); Check.Equal(3, dice.Count);
        var runs = h.App.Services.GetRequiredService<HarnessRunStore>();
        var saved = runs.Read(id, session.ParentActorId, child.Id)!;
        int answerVersion = saved.TurnVersions!.Last();
        Check.True(answerVersion > session.StartedVersion);
        session = await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false, c => Task.FromResult(CombatAgentSessions.Current(c)!));
        var recall = typeof(HarnessRunService).Assembly.GetType("DiceRealm.Server.Application.HarnessCombatRecall")!;
        var inputs = recall.GetMethod("Inputs", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        List<CombatHistoryItem> Read(int through) => (List<CombatHistoryItem>)inputs.Invoke(null,
            [session, session.ParentActorId, through, null, new Func<CombatAgentInput, HarnessRun?>(i => runs.Read(id, i.ActorId, i.RunId)), new Func<string, bool>(_ => true), false])!;
        Check.True(!Read(answerVersion - 1).Any(i => i.Kind == "player_answer"));
        Check.True(Read(answerVersion).Any(i => i.Kind == "player_answer" && i.Version == answerVersion && i.ReplyTo is not null));
        // A previously invisible source occupies its original cursor slot; later
        // publication cannot shift or repeat the next own item.
        var pageMethod = recall.GetMethod("Page", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        var items = new[] { new CombatHistoryItem("peer", "peer", "unavailable", "player_input", "hidden", answerVersion),
            new CombatHistoryItem("own-a", session.ParentActorId, "actor", "player_input", "first", answerVersion),
            new CombatHistoryItem("own-b", session.ParentActorId, "actor", "player_input", "second", answerVersion) };
        var firstPage = (CombatHistoryPage)pageMethod.Invoke(null, [session.Id, "inputs", answerVersion, 0, 1, items])!;
        Check.Equal("own-a", firstPage.Entries.Single().SourceId);
        items[0] = items[0] with { Audience = "public" };
        var nextPage = (CombatHistoryPage)pageMethod.Invoke(null, [session.Id, "inputs", answerVersion, firstPage.NextAfter, 1, items])!;
        Check.Equal("own-b", nextPage.Entries.Single().SourceId);
    }

    // The words that began a fight may hold a deed for the speaker's turn, which is then taken up as a run of the fight's own. Said
    // before an ambush was sprung they hold none, whatever the host sets apart: they are done, and nobody reads them twice.
    public static async Task WordsThatBeganTheFightAreTakenUpOnce()
    {
        foreach (bool ambush in new[] { false, true })
        {
            var document = StandardCombatTests.Document();
            document = document with { Scenes = document.Scenes.Select(s => s.Id == "causeway" ? s with { Encounter = s.Encounter! with { Hidden = ambush } } : s).ToArray() };
            int told = 0;
            var model = new Model((_, request) =>
            {
                var frame = HarnessExecutionProtocolTests.Frame(request); var agent = frame.GetProperty("agent");
                if (agent.GetProperty("role").GetString() == "exploration")
                    return frame.GetProperty("context").GetProperty("intent").GetProperty("text").GetString() == "我看看四周。" ? Tool("world_record", new { narrative = "路上很静。" })
                        : Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "有人从暗处出来。", []));
                if (CombatFlow.Narration(request) is not null || told > 0) return ++told == 1 ? Tool("world_record", new { narrative = "双方都抄起了兵器。", left = new[] { "Arden" } }) : Tool("world_record", new { narrative = "他站稳了脚。" });
                return Tool("actions_propose", new { candidateId = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                    .First(c => c.GetProperty("label").GetString() is { } label && (label == "开战" || label == RuleNames.Label(document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel))).GetProperty("id").GetString()! });
            });
            await using var h = await Host.Start(dice: new SequenceDice([20, 1, .. Enumerable.Repeat(1, 40)]), configure: Configure(model));
            var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("开战的那句话", "Arden", document,
                Preset with { CombatSystemPrompt = "独立战斗提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
            Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; string id = owner.Snapshot.Id;
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var parent = await StartSeeded(h, id, new(Id(), (await h.Get(id))!.Version, "我看看四周。")); await Settled(h, id, parent.Id);
            parent = await Start(h, (await h.Get(id))!, "我蹲下来翻看鞍囊。"); parent = await Settled(h, id, parent.Id);
            Check.True(parent.Status == "delegated", parent.Status + ":" + parent.Error);
            var child = await Settled(h, id, (await CombatFlow.Current(h, owner)).Inputs[0].RunId); Check.True(child.Status == "waiting", child.Status + ":" + child.Error);
            var now = (await h.Get(id))!;
            await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), now.Version, now.PendingRoll!.Id, "roll"));
            await Post<HarnessRunView>(h, id, $"harness/runs/{child.Id}/resume", new HarnessResumeRequest(Id(), (await h.Get(id))!.Version));
            child = await Settled(h, id, child.Id); Check.True(child.Status == "completed", child.Status + ":" + child.Error);
            await Task.Delay(300); await CombatFlow.Narrated(h, owner);
            var session = await CombatFlow.Current(h, owner); var words = session.Inputs.Where(i => i.Command is null).ToArray();
            Check.Equal(ambush ? 1 : 2, words.Length);
            Check.True((await h.Http.GetFromJsonAsync<AdventureBoard>($"/api/v1/campaigns/{id}/adventure"))!.Words is null or { Length: 0 });
            var runs = h.App.Services.GetRequiredService<HarnessRunStore>();
            foreach (var word in words) Check.True(runs.Read(id, word.ActorId, word.RunId) is { Status: "completed" } run && run.CombatSessionId == session.Id, word.RunId);
            Check.True(words.All(w => w.RunId != parent.Id));
            // And the table still listens.
            var next = await Start(h, (await h.Get(id))!, "我举盾。"); next = await Settled(h, id, next.Id); Check.True(next.Status == "completed", next.Status + ":" + next.Error);
        }
    }

    // The next player acts while the host still tells the last one's turn; that telling covers what it was shown, the next one
    // the rest. Whose turn it is is heard at once; a teammate's words meanwhile go into the next telling.
    public static Task PlayGoesOnWhileTheHostTells() => HeldTelling(flee: false);
    // And that a foe breaks and runs is the telling's to see to in the same way.
    public static Task ATellingMayHaveAFoeRun() => HeldTelling(flee: true);
    private static async Task HeldTelling(bool flee)
    {
        var document = StandardCombatTests.Document();
        string startLabel = RuleNames.Label(document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var told = new List<string[]>(); bool hold = false; string breaks = "", offered = "";
        var model = new Model(async (_, request, ct) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request); var agent = frame.GetProperty("agent");
            if (agent.GetProperty("role").GetString() == "exploration")
                return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "守卫拦路。", []));
            bool narrating = agent.TryGetProperty("narration", out var narration) && narration.ValueKind == System.Text.Json.JsonValueKind.Object;
            if (narrating && narration.GetProperty("pending").GetBoolean())
            {
                if (breaks.Length > 0)
                {
                    offered = string.Join(",", request.Tools.Select(t => t.Name)); string who = breaks; breaks = "";
                    return flee ? Tool("combat_yield", new { unitId = who, flee = true, reason = "剧本写着他见势不妙就跑。" }) : Tool("combat_yield", new { unitId = who, reason = "剧本写着他见势不妙就降。" });
                }
                if (offered.Length > 0) Check.True(frame.GetProperty("combat").GetProperty("units").EnumerateArray().Any(u => flee ? u.TryGetProperty(told.Count == 0 ? "fleeing" : "fledTo", out var runs) && runs.GetString() == (told.Count == 0 ? "最近的出口" : "不知去向")
                    : u.TryGetProperty("yielded", out var gave) && gave.GetBoolean()), "who has laid down arms or runs is seen");
                told.Add(frame.TryGetProperty("tell", out var tell) ? tell.GetProperty("deeds").EnumerateArray().Select(d => d.GetString()![3..]).ToArray() : []);
                if (hold) { hold = false; var gate = release; entered.TrySetResult(); await gate.Task.WaitAsync(ct); }
                return Tool("world_record", new NarrativeHarnessArgs("战况第" + told.Count + "段。"));
            }
            var start = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                .Where(c => c.GetProperty("label").GetString() == startLabel).ToArray();
            return start.Length > 0 ? Tool("actions_propose", new { candidateId = start[0].GetProperty("id").GetString()! })
                : Tool("world_record", new NarrativeHarnessArgs("众人互相提醒。"));
        });
        await using var h = await Host.Start(dice: new SequenceDice([20, 19, 1, .. Enumerable.Repeat(1, 40)]), configure: Configure(model));
        var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("边打边写", "Arden", document,
            Preset with { CombatSystemPrompt = "独立战斗提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
        Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!;
        var guest = await HarnessBoundaryTests.Guest(h, owner);
        string id = owner.Snapshot.Id;
        void As(CreatedCampaign seat) => h.Http.DefaultRequestHeaders.Authorization = new("Bearer", seat.AccessToken);
        Task<CombatAgentSession> Session() => h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false, c => Task.FromResult(CombatAgentSessions.Current(c)!));
        async Task<ActionRequest> End()
        {
            var now = (await h.Get(id))!;
            Check.True(now.AvailableActions.Any(a => a.Kind == "combat.end_turn"), "The seat whose turn it is may act at once");
            var end = new ActionRequest(Id(), now.Version, "combat.end_turn");
            Check.Equal("resolved", (await Post<ActionResponse>(h, id, "actions/propose", end)).Resolution.Status);
            return end;
        }
        async Task<HttpResponseMessage> Say(string text) =>
            await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/harness/runs", new HarnessInputRequest(Id(), (await h.Get(id))!.Version, text));
        As(owner);
        var parent = await StartSeeded(h, id, new(Id(), (await h.Get(id))!.Version, "我拔剑冲上去。")); parent = await Settled(h, id, parent.Id);
        Check.Equal("delegated", parent.Status);
        var child = await Settled(h, id, (await Session()).Inputs[0].RunId); Check.Equal("waiting", child.Status);
        foreach (var seat in new[] { guest, owner })
        {
            As(seat); var s = (await h.Get(id))!;
            await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"));
        }
        async Task Dash()
        {
            var now = (await h.Get(id))!;
            Check.Equal("resolved", (await Post<ActionResponse>(h, id, "actions/propose", new ActionRequest(Id(), now.Version, "combat.dash"))).Resolution.Status);
        }
        // Words that are settled and only being told leave their player free as well: the click stands, the telling is kept.
        hold = true;
        await Post<HarnessRunView>(h, id, $"harness/runs/{child.Id}/resume", new HarnessResumeRequest(Id(), (await h.Get(id))!.Version));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check.True((await h.Http.GetFromJsonAsync<HarnessRunView>($"/api/v1/campaigns/{id}/harness/runs/{child.Id}"))!.Telling);
        await Dash(); release.TrySetResult();
        child = await Settled(h, id, child.Id); Check.True(child.Status == "completed", child.Status + ":" + child.Error);
        Check.Equal(1, told.Count); Check.True(0 < (await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false,
            c => Task.FromResult(c.StandardCombatFlow!.NarratedThrough)))!.Value);
        string[] Dashes(string[] deeds) => deeds.Where(d => d.Contains("移动额度")).ToArray();

        told.Clear(); entered = new(TaskCreationOptions.RunContinuationsAsynchronously); release = new(TaskCreationOptions.RunContinuationsAsynchronously); hold = true;
        await End();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        As(guest);
        await Dash(); await End();
        // The owner is up again and already acts. Both speak while the host writes: the owner is answered now, the guest's
        // words are read by all and come before the host in the guest's own turn.
        As(owner); await Dash(); As(guest);
        var spoken = await Say("我守住左边。"); Check.True(spoken.IsSuccessStatusCode, await spoken.Content.ReadAsStringAsync());
        Check.Equal("queued", (await spoken.Content.ReadFromJsonAsync<HarnessRunView>())!.Status);
        As(owner);
        Check.Equal("我守住左边。", (await h.Http.GetFromJsonAsync<AdventureBoard>($"/api/v1/campaigns/{id}/adventure"))!.Words!.Single().Text);
        spoken = await Say("我守住右边。"); Check.True(spoken.IsSuccessStatusCode, await spoken.Content.ReadAsStringAsync());
        Check.Equal("completed", (await Settled(h, id, (await spoken.Content.ReadFromJsonAsync<HarnessRunView>())!.Id)).Status);
        Check.Equal(1, told.Count); release.TrySetResult();
        var firstTelling = await CombatFlow.Telling(h, owner, 1, guest);
        Check.True(firstTelling.Status == "completed", firstTelling.Status + ":" + firstTelling.Error);
        var secondTelling = await CombatFlow.Telling(h, owner, 2, guest);
        Check.True(secondTelling.Status == "completed", secondTelling.Status + ":" + secondTelling.Error);
        Check.Equal(2, told.Count);
        Check.True(Dashes(told[0]).Length == 1 && Dashes(told[1]).Length == 1 && Dashes(told[0])[0] != Dashes(told[1])[0], "Each dash is told once, by who did it: " + string.Join("|", told.Select(t => string.Join(",", t))));
        var page = (await h.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{id}/activity"))!;
        Check.True(!page.Entries.Any(e => e.Voices is { Length: > 0 }));
        var held = (await h.Http.GetFromJsonAsync<AdventureBoard>($"/api/v1/campaigns/{id}/adventure"))!.Words!.Single();
        Check.Equal("我守住左边。", held.Text); Check.Equal("turn", held.State);
        // The adventure may have a foe give up on what has just come to pass, with nobody asking them to: the telling of that turn sees to it.
        told.Clear(); breaks = (await h.Get(id))!.Combat!.Units.Single(u => u.Team == "enemy").Id;
        As(owner); await End();
        await at(() => told.Count == 1);
        Check.True(offered.Contains("combat_yield") && !offered.Contains("combat_condition") && !offered.Contains("actions_propose"), offered);
        // A surrender ends this fight and is told there and then; one who runs does so in the turn now going on, and is told with it.
        if (flee)
        {
            await CombatFlow.Telling(h, owner, 3, guest); As(guest); await End(); As(owner); // whom it runs past: the blow is theirs to strike or let go
            await Post<ActionResponse>(h, id, "actions/propose", new ActionRequest(Id(), (await h.Get(id))!.Version, "combat.react", "pass"));
            await at(() => told.Count == 2);
            Check.True(told[1].Any(d => d.Contains("逃离了战场") || d.Contains("逃走了")), string.Join("|", told[1]));
        }
        Check.True(told[^1].Any(d => d.Contains(flee ? "转身要逃" : "投降")), string.Join("|", told[^1]));
        static async Task at(Func<bool> met) { for (int i = 0; i < 400 && !met(); i++) await Task.Delay(25); Check.True(met(), "the last telling"); }
    }

    // A teammate who was away when initiative was called speaks up: the call stands, no one can back out of it alone, and when
    // the party backs off the battle host hands the scene back, freeing whoever still waited to roll.
    public static async Task CalledInitiativeOutlivesATeammatesWordsAndIsFreedByAHandBack()
    {
        var document = StandardCombatTests.Document();
        string startLabel = RuleNames.Label(document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel);
        string packet = "";
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request); var agent = frame.GetProperty("agent");
            if (agent.GetProperty("role").GetString() == "exploration")
            {
                if (request.Messages.LastOrDefault(m => m.Role == "user" && m.Content.Contains("\"combatReturn\"")) is not { } returned)
                    return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "守卫拦路。", []));
                using var json = System.Text.Json.JsonDocument.Parse(returned.Content);
                var back = json.RootElement.GetProperty("combatReturn");
                packet = back.GetProperty("status").GetString() + ":" + back.GetProperty("handedBack").GetString();
                return Tool("world_record", new NarrativeHarnessArgs("你们退回路口。", []));
            }
            string input = string.Join("\n", request.Messages.Where(m => m.Role == "user").Select(m => System.Text.RegularExpressions.Regex.Unescape(m.Content)));
            if (request.Messages.Any(m => m.Role == "tool")) return Tool("world_record", new NarrativeHarnessArgs("众人收住脚步。", []));
            if (input.Contains("退回去")) return Tool("combat_return", new { reason = "Lyra 要大家退回去休息。" });
            // A teammate's words while initiative is called: asking for the same fight again is turned down, not fatal.
            return Tool("actions_propose", new { candidateId = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                .Single(c => c.GetProperty("label").GetString() == startLabel).GetProperty("id").GetString()! });
        });
        var dice = new SequenceDice();
        await using var h = await Host.Start(dice: dice, configure: Configure(model));
        var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("先攻与退回", "Arden", document,
            Preset with { CombatSystemPrompt = "独立战斗提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
        Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!;
        var guest = await HarnessBoundaryTests.Guest(h, owner);
        string id = owner.Snapshot.Id;
        void As(CreatedCampaign seat) => h.Http.DefaultRequestHeaders.Authorization = new("Bearer", seat.AccessToken);
        try
        {
            SeatPresence.Clock = new AwayClock();
            As(owner);
            var parent = await StartSeeded(h, id, new(Id(), (await h.Get(id))!.Version, "我拔剑冲上去。")); parent = await Settled(h, id, parent.Id);
            Check.Equal("delegated", parent.Status);
            var session = await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false, c => Task.FromResult(CombatAgentSessions.Current(c)!));
            Check.Equal("waiting", (await Settled(h, id, session.Inputs[0].RunId)).Status);
            As(guest);
            Check.True((await h.Get(id))!.PendingRoll is null, "One away is not asked");
            var spoken = await Start(h, (await h.Get(id))!, "我提醒同伴当心。"); spoken = await Settled(h, id, spoken.Id); Check.True(spoken.Status == "completed", spoken.Status + ":" + spoken.Error);
            As(owner);
            var a = (await h.Get(id))!; Check.True(a.PendingRoll!.Available, a.PendingRoll.Reason);
            var backOut = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/rolls/respond", new RollResponseRequest(Id(), a.Version, a.PendingRoll.Id, "cancel"));
            Check.True((await backOut.Content.ReadAsStringAsync()).Contains("initiative_required"), "The fight has been called");
            As(guest);
            var retreat = await Start(h, (await h.Get(id))!, "别打了，我们退回去休息。"); retreat = await Settled(h, id, retreat.Id); Check.True(retreat.Status == "completed", retreat.Status + ":" + retreat.Error);
            As(owner);
            parent = await Settled(h, id, parent.Id); Check.Equal("completed", parent.Status);
            Check.Equal("averted:Lyra 要大家退回去休息。", packet);
            a = (await h.Get(id))!; Check.True(a.PendingRoll is null && a.Combat is null);
            Check.Equal("cancelled", (await Settled(h, id, session.Inputs[0].RunId)).Status); Check.Equal(0, dice.Count);
            Check.Equal("delegated", (await Settled(h, id, (await StartSeeded(h, id, new(Id(), (await h.Get(id))!.Version, "我还是要打。"))).Id)).Status);
        }
        finally { SeatPresence.Clock = TimeProvider.System; }
    }

    private sealed class AwayClock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + SeatPresence.Window + TimeSpan.FromMinutes(1); }
}
