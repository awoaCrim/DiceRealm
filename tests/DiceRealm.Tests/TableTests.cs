using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

// What the players say to one another and to the host: on every page at once, answered together, a deed kept for its turn.
internal static class TableTests
{
    private sealed class Table(Host h, CreatedCampaign owner, CreatedCampaign guest)
    {
        public string Id => owner.Snapshot.Id;
        public string OwnerId => owner.Snapshot.Party!.SelfActorId;
        public string GuestId => guest.Snapshot.Party!.SelfActorId;
        public void As(CreatedCampaign seat) => h.Http.DefaultRequestHeaders.Authorization = new("Bearer", seat.AccessToken);
        public async Task<AdventureSessionView> Say(CreatedCampaign seat, string text)
        {
            As(seat);
            var response = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{Id}/adventure/actions", new AdventureActionRequest(Guid.NewGuid().ToString(), (await h.Get(Id))!.Version, text));
            Check.True(response.StatusCode == HttpStatusCode.Accepted, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<AdventureSessionView>())!;        }
        public async Task<AdventureBoard> Board(CreatedCampaign seat) { As(seat); return (await h.Http.GetFromJsonAsync<AdventureBoard>($"/api/v1/campaigns/{Id}/adventure"))!; }
        public async Task<ActivityEntry[]> Story(CreatedCampaign seat) { As(seat); return (await h.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{Id}/activity"))!.Entries; }
        public async Task Until(Func<Task<bool>> met, string what)
        {
            for (int i = 0; i < 400; i++) { if (await met()) return; await Task.Delay(25); }
            throw new Exception("Did not come about: " + what);
        }
    }

    public static async Task WordsAreSharedAndAnsweredTogether()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string[] heard = []; bool late = false; string guestName = "", meanwhile = ""; int rounds = 0, answers = 0;
        var model = new Model(async (_, request, ct) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request);
            var table = frame.TryGetProperty("table", out var t) ? t : default;
            if (table.ValueKind == JsonValueKind.Object && table.TryGetProperty("beside", out var b) && b.GetBoolean())
            {
                // Beside the story: it knows what the other round is about, speaks, and has nothing to act with.
                meanwhile = table.GetProperty("meanwhile")[0].GetProperty("text").GetString()!;
                Check.True(!request.Tools.Any(x => x.Name is "actions_propose" or "ask_player" or "check_request" or "party_award" or "token_move"), "An answer given beside the story does nothing");
                return ++answers == 1 ? Text("掌柜说只剩一间房。") : Tool("world_record", new { narrative = "", left = new[] { guestName } });
            }
            if (++rounds == 1) { entered.TrySetResult(); await release.Task.WaitAsync(ct); return Text("守卫抬起头。"); }
            if (rounds == 2)
            {
                heard = table.GetProperty("words").EnumerateArray().Select(w => w.GetProperty("text").GetString()!).ToArray();
                return Text("守卫一并答了两个人。");
            }
            late = table.ValueKind == JsonValueKind.Object && table.TryGetProperty("late", out var l) && l.GetBoolean();
            return Tool("world_record", new { narrative = "", talk = true });
        });
        await using var h = await Host.Start(configure: Configure(model, new Loop()));
        var owner = await AdventureBusinessTests.CreateFromContent(h, "直接回应。\n"); var guest = await HarnessBoundaryTests.Guest(h, owner);
        var at = new Table(h, owner, guest); at.As(guest); guestName = (await h.Get(at.Id))!.Character!.Name;
        await at.Say(owner, "我向守卫打听"); await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        // Typing shows, and stops with the words.
        at.As(guest); Check.True((await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{at.Id}/adventure/writing", new AdventureWritingRequest(true))).IsSuccessStatusCode);
        Check.Equal(at.GuestId, (await at.Board(owner)).Writing!.Single()); Check.True((await at.Board(guest)).Writing is null);
        // While the host is busy with one, the other is answered beside it.
        await at.Say(guest, "我问掌柜还有没有房");
        await at.Until(async () => (await at.Story(owner)).Any(e => e.Narrative == "掌柜说只剩一间房。"), "an answer beside the story");
        Check.Equal("我向守卫打听", meanwhile); Check.True((await at.Board(owner)).Writing is null);
        // What belongs to the story after all is handed back to it.
        await at.Say(guest, "我也去打听");
        await at.Until(async () => string.Join(",", (await at.Board(owner)).Words!.Select(w => w.State)) == "heard,waiting", "handed back");
        var board = await at.Board(owner);
        Check.Equal("我向守卫打听,我也去打听", string.Join(",", board.Words!.Select(w => w.Text)));
        // What has not been taken up can be taken back; the rest is answered in one go.
        var undone = await at.Say(guest, "算了我走了");
        Check.True((await h.Http.PostAsync($"/api/v1/campaigns/{at.Id}/adventure/sessions/{undone.SessionId}/stop", null)).IsSuccessStatusCode);
        await at.Say(owner, "顺便问问价钱");
        Check.Equal(3, (await at.Board(guest)).Words!.Length);
        release.TrySetResult();
        await at.Until(async () => (await at.Board(owner)).Words is null, "everything said is on record");
        Check.Equal(2, rounds); Check.Equal(1, heard.Length);
        Check.True((await at.Story(owner)).Any(e => e.Narrative == "守卫抬起头。"), "A passage told meanwhile does not void the story's own");
        foreach (var seat in new[] { owner, guest })
        {
            var told = (await at.Story(seat)).Single(e => e.Narrative == "守卫一并答了两个人。");
            Check.Equal("我也去打听", told.Origin!.Input); Check.Equal("顺便问问价钱", told.Voices!.Single().Text); Check.Equal(at.OwnerId, told.Voices!.Single().ActorId);
        }
        // Players talking among themselves: kept as said, with nothing told.
        await at.Say(guest, "你信他吗？"); await at.Until(async () => (await at.Board(owner)).Words is null, "the talk is on record");
        Check.True(!late); Check.True((await at.Story(owner)).Any(e => e.Origin?.Input == "你信他吗？" && e.Narrative == ""));
    }

    // A question about what one player means to do is that player's: the table reads it, a teammate's words do not settle it, and the
    // room's host can go on without them. A question put to the whole table is settled by whoever answers.
    public static async Task AQuestionIsAnsweredByWhomItIsPutTo()
    {
        bool toAll = false; string ownerName = ""; bool? mayAnswer = null;
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request);
            string input = frame.GetProperty("context").GetProperty("intent").GetProperty("text").GetString()!;
            if (input.StartsWith("我要", StringComparison.Ordinal)) return Tool("ask_player", toAll ? new { question = "你们今晚在哪儿过夜？", table = true } : (object)new { question = "你要从哪扇门进？" });
            mayAnswer = request.Tools.Single(t => t.Name == "world_record").InputSchema.GetRawText().Contains("\"answered\"");
            return mayAnswer == true ? Tool("world_record", new { narrative = "众人在旅店住下。", answered = new[] { ownerName } }) : Text("守卫看了看两边。");
        });
        await using var h = await Host.Start(configure: Configure(model, new Loop()));
        var owner = await AdventureBusinessTests.CreateFromContent(h, "直接回应。\n"); var guest = await HarnessBoundaryTests.Guest(h, owner);
        var at = new Table(h, owner, guest); at.As(owner); ownerName = (await h.Get(at.Id))!.Character!.Name;
        async Task Asked() => await at.Until(async () => (await at.Board(guest)).OthersAsked is { Length: 1 }, "the question");
        await at.Say(owner, "我要进屋"); await Asked();
        var question = (await at.Board(guest)).OthersAsked!.Single(); Check.True(!question.Table && question.Question == "你要从哪扇门进？");
        await at.Say(guest, "走后门吧"); await at.Until(async () => (await at.Story(owner)).Any(e => e.Narrative == "守卫看了看两边。"), "an answer to the teammate");
        Check.Equal(false, mayAnswer); Check.Equal(1, (await at.Board(guest)).OthersAsked!.Length);
        // The room's host goes on without the answer; there is nothing left to skip then.
        string admin = (await AccountTests.Login(h)).AccessToken;
        Task<HttpResponseMessage> Skip() { h.Http.DefaultRequestHeaders.Authorization = new("Bearer", admin); return h.Http.PostAsJsonAsync($"/api/v1/campaigns/{at.Id}/party/skip", new PartySkipRequest(Guid.NewGuid().ToString(), at.OwnerId)); }
        var skipped = await Skip(); Check.True(skipped.IsSuccessStatusCode, await skipped.Content.ReadAsStringAsync());
        Check.True((await at.Board(guest)).OthersAsked is null or []); Check.Equal(HttpStatusCode.Conflict, (await Skip()).StatusCode);
        toAll = true; await at.Say(owner, "我要歇脚"); await Asked(); Check.True((await at.Board(guest)).OthersAsked!.Single().Table);
        await at.Say(guest, "就住旅店"); await at.Until(async () => (await at.Board(guest)).OthersAsked is null or [], "settled by a teammate");
        Check.Equal(true, mayAnswer);
    }

    // Nobody's words get lost on the way: a name the host wrote wrongly is sent back to it, and
    // what went down with a round that failed comes up again.
    public static async Task WordsOutliveAWrongNameAndAFailedRound()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string guestName = "", refusal = ""; int main = 0, beside = 0; var heard = new List<string>();
        var model = new Model(async (_, request, ct) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request);
            var table = frame.TryGetProperty("table", out var t) ? t : default;
            if (table.ValueKind == JsonValueKind.Object && table.TryGetProperty("beside", out var b) && b.GetBoolean())
            {
                if (++beside == 1) return Tool("world_record", new { narrative = "掌柜擦着杯子。", left = new[] { "没这个人" } });
                refusal = JsonDocument.Parse(request.Messages.Last(m => m.Role == "tool").Content).RootElement.GetProperty("reason").GetString()!;
                return Tool("world_record", new { narrative = "", left = new[] { guestName } }, "tool-2");
            }
            if (++main == 1) { entered.TrySetResult(); await release.Task.WaitAsync(ct); return Tool("context_read", new { scope = "scene" }); }
            // The second request of the round has everyone's words in it, and the round fails.
            if (main == 2) throw new HttpRequestException("harness_model_quota_exceeded");
            heard.Add(frame.GetProperty("context").GetProperty("intent").GetProperty("text").GetString()!);
            if (table.ValueKind == JsonValueKind.Object && table.TryGetProperty("words", out var words)) heard.AddRange(words.EnumerateArray().Select(w => w.GetProperty("text").GetString()!));
            return Text("守卫一一答了。");
        });
        await using var h = await Host.Start(configure: Configure(model, new Loop()));
        var owner = await AdventureBusinessTests.CreateFromContent(h, "直接回应。\n"); var guest = await HarnessBoundaryTests.Guest(h, owner);
        var at = new Table(h, owner, guest); at.As(guest); guestName = (await h.Get(at.Id))!.Character!.Name;
        await at.Say(owner, "我向守卫打听"); await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await at.Say(guest, "我也去打听");
        await at.Until(async () => beside == 2 && (await at.Board(owner)).Words is { Length: 2 } now && now[1].State == "waiting", "the misnamed words are handed back");
        Check.True(refusal.Contains("没这个人") && refusal.Contains(guestName), refusal);
        Check.True(!(await at.Story(owner)).Any(e => e.Narrative == "掌柜擦着杯子。"), "nothing of the refused passage is kept");
        await at.Say(owner, "顺便问问价钱"); release.TrySetResult();
        await at.Until(async () => (await at.Board(owner)).Words is null, "everything else said is on record");
        Check.Equal("我也去打听,顺便问问价钱", string.Join(",", heard.Order(StringComparer.Ordinal).Distinct()));
    }

    // Called out of turn, a deed waits for its turn by itself and is then done without anyone asking again.
    public static async Task ADeedCalledOutOfTurnIsDoneInTurn()
    {
        var document = StandardCombatTests.Document();
        string start = RuleNames.Label(document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel), dash = RuleNames.Text("Dash");
        int tellings = 0, deeds = 0;
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request); var agent = frame.GetProperty("agent");
            if (agent.GetProperty("role").GetString() == "exploration")
                return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "守卫拦路。", []));
            if (CombatFlow.Narration(request) is { } narration) { tellings++; return narration; }
            var candidates = frame.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                .ToDictionary(c => c.GetProperty("id").GetString()!, c => c.GetProperty("label").GetString()!);
            if (candidates.FirstOrDefault(c => c.Value == start).Key is { } begin) return Tool("actions_propose", new { candidateId = begin });
            deeds++;
            return Tool("actions_propose", new { candidateId = candidates.First(c => c.Value.Contains(dash, StringComparison.Ordinal) || c.Value.Contains("疾走", StringComparison.Ordinal)).Key });
        });
        await using var h = await Host.Start(dice: new SequenceDice([20, 19, 1, .. Enumerable.Repeat(1, 40)]), configure: Configure(model));
        var response = await h.Seed(Fixture.Harness, new CreateHarnessCampaignRequest("预约动作", "Arden", document,
            Preset with { CombatSystemPrompt = "独立战斗提示" }, Build: FullCreationTests.Named("Arden", CharacterEngine.Fighter)));
        Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; var guest = await HarnessBoundaryTests.Guest(h, owner);
        var at = new Table(h, owner, guest); at.As(owner);
        Check.Equal("delegated", (await Settled(h, at.Id, (await StartSeeded(h, at.Id, new(Id(), (await h.Get(at.Id))!.Version, "我拔剑冲上去。"))).Id)).Status);
        var opening = await Settled(h, at.Id, (await CombatFlow.Current(h, owner)).Inputs[0].RunId); Check.Equal("waiting", opening.Status);
        foreach (var seat in new[] { guest, owner })
        {
            at.As(seat); var s = (await h.Get(at.Id))!;
            await Post<ActionResponse>(h, at.Id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"));
        }
        await Post<HarnessRunView>(h, at.Id, $"harness/runs/{opening.Id}/resume", new HarnessResumeRequest(Id(), (await h.Get(at.Id))!.Version));
        Check.Equal("completed", (await Settled(h, at.Id, opening.Id)).Status); Check.Equal(1, tellings);
        await at.Say(guest, "轮到我就跑过去！");
        await at.Until(async () => (await at.Board(owner)).Words is [{ State: "turn" }], "the deed waits for its turn, for all to see");
        await Task.Delay(200); Check.Equal(0, deeds);
        at.As(owner); var now = (await h.Get(at.Id))!; Check.Equal(at.OwnerId, now.Combat!.ActiveActorId);
        await Post<ActionResponse>(h, at.Id, "actions/propose", new ActionRequest(Id(), now.Version, "combat.end_turn"));
        await at.Until(async () => (await h.Get(at.Id))!.Combat!.Log.Any(e => e.Kind == "combat.dash" && e.ActorId == at.GuestId), "the deed is done in its turn");
        await at.Until(async () => (await at.Board(owner)).Words is null, "and is no longer waiting");
        await Task.Delay(200); Check.Equal(1, deeds);
        at.As(guest); Check.True((await h.Get(at.Id))!.PendingIntent is null, "No one is asked again"); Check.True(tellings <= 2, "A turn is told once: " + tellings);
    }
}
