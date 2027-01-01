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

    // The party leaves together: a die somebody had yet to throw where they stood is put away, and the table reads why.
    public static async Task LeavingPutsAwayWhatWasYetToBeRolled()
    {
        var model = new Model((_, request) => Tool("actions_propose", new { candidateId = HarnessExecutionProtocolTests.Choice(request, "调查"), before = "动静突然变了。" }));
        await using var h = await Host.Start(configure: Configure(model, new Loop()));
        var owner = await Create(h); var guest = await HarnessBoundaryTests.Guest(h, owner); var at = new Table(h, owner, guest);
        at.As(owner); await h.Act((await h.Get(at.Id))!, "talk"); // opens the way
        await at.Say(guest, "我仔细调查"); await at.Until(async () => { at.As(guest); return (await h.Get(at.Id))!.PendingRoll is not null; }, "a roll is asked for");
        at.As(owner); var left = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{at.Id}/party/travel", new PartyTravelRequest(Guid.NewGuid().ToString(), (await h.Get(at.Id))!.Version, "causeway"));
        Check.True(left.IsSuccessStatusCode, await left.Content.ReadAsStringAsync());
        at.As(guest); Check.True((await h.Get(at.Id))!.PendingRoll is null, "no dead card is left behind");
        Check.True((await at.Story(owner)).SelectMany(e => (e.Steps ?? []).Select(s => s.Result.Outcome).Append(e.InitialResult?.Outcome)).Any(o => o?.EndsWith("没掷：队伍动身了。") == true), "the table reads why");
    }

    // What a teammate says along with their yes stands at the table while another has yet to answer, and joins the record once the proposal settles.
    public static async Task WordsToAProposalStandTillItSettles()
    {
        int rests = 0; bool again = false; string refused = "", underway = "";
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request);
            bool asked = frame.TryGetProperty("table", out var t) && t.ValueKind == JsonValueKind.Object && t.TryGetProperty("proposal", out var p) && p.ValueKind == JsonValueKind.Object;
            if (again && refused == "")
            {
                if (request.Messages.Any(m => m.Content.Contains("already_proposed"))) { refused = "already_proposed"; again = false; return Tool("world_record", new { narrative = "", talk = true }); }
                underway = t.ValueKind == JsonValueKind.Object ? t.GetRawText() : ""; return Tool("party_rest", new { kind = "short" });
            }
            return asked ? Tool("world_record", new { narrative = "", agree = true }) : rests++ == 0 ? Tool("context_read") : rests == 2 ? Tool("party_rest", new { kind = "short" }) : Text("众人歇了一会儿。");
        });
        await using var h = await Host.Start(configure: Configure(model, new Loop()));
        var owner = await AdventureBusinessTests.CreateFromContent(h, "直接回应。\n"); var guest = await HarnessBoundaryTests.Guest(h, owner); var third = await HarnessBoundaryTests.Guest(h, owner);
        var at = new Table(h, owner, guest);
        await at.Say(owner, "我们歇一会儿吧"); await at.Until(async () => { at.As(guest); return (await h.Get(at.Id))!.PartyAsk is not null; }, "the others are asked");
        await at.Say(guest, "好，我先给大家烧点水"); await at.Until(async () => (await at.Board(guest)).Seats!.Count(s => s.State == "consent") == 1, "the yes is taken");
        foreach (var seat in new[] { owner, guest, third })
            Check.Equal("我们歇一会儿吧,好，我先给大家烧点水", string.Join(",", (await at.Board(seat)).Words!.Select(w => w.Text)));
        // Whoever has agreed and says so once more opens no second vote: the host is told it stands already.
        again = true; await at.Say(guest, "那我们歇着吧，我靠着树坐"); await at.Until(() => Task.FromResult(refused.Length > 0), "the second proposal is answered");
        Check.True(refused.Contains("already_proposed") && underway.Contains("全队短休 1 小时"), refused + underway);
        await at.Until(async () => (await at.Board(guest)).Sessions.Length == 0, "the talk is done"); at.As(third); Check.Equal(owner.Snapshot.Party!.SelfActorId, (await h.Get(at.Id))!.PartyAsk!.ProposerId);
        at.As(third); Check.Equal(HttpStatusCode.OK, (await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{at.Id}/intents/answer", new PartyAnswerRequest(Guid.NewGuid().ToString(), (await h.Get(at.Id))!.PartyAsk!.IntentId, true))).StatusCode);
        Check.Equal("好，我先给大家烧点水", (await at.Story(third)).SelectMany(e => e.Voices ?? []).Single().Text);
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

    // A die not yet thrown is open to everybody: whoever speaks meanwhile finds it so, what hangs on it waits for it, and the rest goes on.
    public static async Task WhatHangsOnARollWaitsForIt()
    {
        string guestName = "", rolled = ""; int guestRounds = 0; var order = new List<string>();
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request); string input = frame.GetProperty("context").GetProperty("intent").GetProperty("text").GetString()!;
            JsonElement[] rolling = frame.TryGetProperty("table", out var table) ? table.Listed("rolling") : [];
            if (input == "我仔细调查")
            {
                if (frame.GetProperty("dmChecklist").GetProperty("progress").Listed("recordedSteps").Length == 0)
                    return Tool("actions_propose", new { candidateId = HarnessExecutionProtocolTests.Choice(request, "调查"), before = "动静突然变了。" });
                // The story went on while the die lay there: the passage goes on from now, and knows what has been done since.
                string next = frame.GetProperty("next").GetString()!; Check.True(next.Contains("「我去喂马」") && !next.Contains("停在"), next);
                order.Add("rolled:" + string.Join("/", (table.ValueKind == JsonValueKind.Object ? table.Listed("words") : []).Select(w => w.GetProperty("text").GetString()))); return Text("看清楚了，两个人一前一后跟了过去。");
            }
            if (input == "我等看清了再关门")
            {
                // The die has been thrown and nobody has told what it brought: this is not the place to tell it, and what waits for it goes on waiting.
                if (order.Any(o => o.StartsWith("rolled:"))) { Check.Equal(0, rolling.Length); order.Add("door"); return Text("门关上了。"); }
                Check.True(rolling.Single().GetProperty("landed").GetBoolean()); order.Add("held"); return Tool("world_record", new { narrative = "", left = new[] { guestName } });
            }
            if (input == "我去喂马") { Check.True(!rolling.Single().TryGetProperty("landed", out var early)); Check.Equal(1, rolling.Length); order.Add("horses"); return Text("马吃上了草。"); }
            Check.Equal("我跟着他的发现走", input);
            // The die is cast and the host was already writing: the line gets its own answer right after.
            if (++guestRounds > 1) { Check.Equal(0, rolling.Length); order.Add((table.ValueKind == JsonValueKind.Object ? string.Concat(table.Listed("words").Select(w => w.GetProperty("text").GetString() + "/")) : "") + "我跟着他的发现走"); return Text("跟了上去。"); }
            rolled = rolling.Single().GetProperty("text").GetString()!; return Tool("world_record", new { narrative = "", left = new[] { guestName } });
        });
        await using var h = await Host.Start(dice: new SequenceDice(18), configure: Configure(model, new Loop()));
        var owner = await Create(h); var guest = await HarnessBoundaryTests.Guest(h, owner);
        var at = new Table(h, owner, guest); at.As(guest); guestName = (await h.Get(at.Id))!.Character!.Name;
        await at.Say(owner, "我仔细调查"); at.As(owner);
        await at.Until(async () => { at.As(owner); return (await h.Get(at.Id))!.PendingRoll is not null; }, "a roll is asked for");
        await at.Say(guest, "我跟着他的发现走"); await at.Until(() => Task.FromResult(guestRounds == 1), "the guest is heard");
        await Task.Delay(500); Check.Equal(1, guestRounds); Check.Equal("我仔细调查", rolled); Check.Equal("我跟着他的发现走", (await at.Board(guest)).Words!.Single(w => w.State == "waiting").Text);
        await at.Say(guest, "我去喂马"); await at.Until(async () => (await at.Story(guest)).Any(e => e.Narrative == "马吃上了草。"), "what has nothing to do with it goes on"); Check.Equal(1, guestRounds);
        at.As(owner); var state = (await h.Get(at.Id))!;
        Check.True((await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{at.Id}/rolls/respond", new RollResponseRequest(Guid.NewGuid().ToString(), state.Version, state.PendingRoll!.Id, "roll"))).IsSuccessStatusCode);
        string open = (await at.Board(owner)).Sessions[0].SessionId;
        await at.Say(guest, "我等看清了再关门"); await at.Until(() => Task.FromResult(order.Contains("held")), "what hangs on a die just thrown waits for its telling"); at.As(owner);
        // The page asks again while the host is still at the other's words.
        await at.Until(async () => (await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{at.Id}/adventure/sessions/{open}/continue", new AdventureActionRequest(Guid.NewGuid().ToString(), (await h.Get(at.Id))!.Version, ""))).IsSuccessStatusCode, "the story of the roll goes on");
        // Told together with what the roll found, or right after it: taken up either way, once, and never before the die is cast.
        await at.Until(async () => await at.Board(owner) is { Words: null, Sessions.Length: 0 } && order.Any(o => o.EndsWith("我跟着他的发现走")), "taken up once the die is cast");
        await at.Until(() => Task.FromResult(order.Any(o => o == "door" || o.Contains("我等看清了再关门"))), "with it or after it: " + string.Join("|", order));
        Check.Equal("horses,held", string.Join(",", order.Take(2))); Check.True(order[2].StartsWith("rolled:")); Check.Equal(1, order.Count(o => o.EndsWith("我跟着他的发现走")));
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

    // The players go on without somebody once more than half of the others want to and the wait has grown long; it is the plain way that is
    // taken for them. The vote is about this one wait: whoever acts, or is asked for something else, starts afresh.
    public static async Task TheTableVotesToGoOn()
    {
        await using var h = await Host.Start(configure: Configure(new Model((_, _) => Text("无事。")), new Loop()));
        var owner = await AdventureBusinessTests.CreateFromContent(h, "直接回应。\n"); var guest = await HarnessBoundaryTests.Guest(h, owner); var second = await HarnessBoundaryTests.Guest(h, owner); var slow = await HarnessBoundaryTests.Guest(h, owner);
        var at = new Table(h, owner, guest); string silent = slow.Snapshot.Party!.SelfActorId;
        foreach (var seat in new[] { owner, guest, second, slow }) { at.As(seat); await h.Get(at.Id); }
        Task Ask(TimeSpan ago) => Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<DiceRealm.Server.Infrastructure.CampaignStore>(h.App.Services).Access(at.Id, owner.AccessToken, true, c =>
        {
            foreach (var old in c.PendingRolls) old.Status = "cancelled";
            string roll = Guid.NewGuid().ToString(); c.Version++;
            c.PendingRolls.Add(new() { Id = roll, ActorId = silent, Label = "检定", Description = "", Version = c.Version, SceneCheck = new(c.SceneId, "wisdom", "Perception", 12, "normal", c.SceneId, "") });
            c.Events.Add(new(Guid.NewGuid().ToString(), c.Version, "roll.request", "", "", "system", DateTimeOffset.UtcNow - ago, new("pending", "roll.request", "", null, [], RollId: roll), silent));
            return Task.FromResult(0);
        }, default);
        async Task<(HttpStatusCode Code, string Body)> Skip(CreatedCampaign seat, string? request = null)
        { at.As(seat); var r = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{at.Id}/party/skip", new PartySkipRequest(request ?? Guid.NewGuid().ToString(), silent)); return (r.StatusCode, await r.Content.ReadAsStringAsync()); }
        async Task<AdventureSeat> Seat() => (await at.Board(guest)).Seats!.Single(s => s.ActorId == silent);
        await Ask(TimeSpan.FromSeconds(30));
        var early = await Skip(guest); Check.True(early.Code == HttpStatusCode.Conflict && early.Body.Contains("skip_too_soon"), early.Body);
        await Ask(GameService.SkipAfter + TimeSpan.FromSeconds(1));
        var own = await Skip(slow); Check.True(own.Code == HttpStatusCode.Conflict && own.Body.Contains("nothing_to_skip"), own.Body);
        // Three others are at the table: two of them carry it, and one of them asking twice does not.
        Check.True(await Seat() is { SkipNeed: 2, SkipVotes: null, SkipAt: not null });
        Check.Equal(HttpStatusCode.OK, (await Skip(guest)).Code); Check.Equal(HttpStatusCode.OK, (await Skip(guest)).Code);
        Check.Equal(at.GuestId, string.Join(",", (await Seat()).SkipVotes!)); at.As(slow); Check.True((await h.Get(at.Id))!.PendingRoll is not null, "one voice settles nothing");
        // Asked for something else since: the voices were about the other wait.
        await Ask(GameService.SkipAfter + TimeSpan.FromSeconds(5)); Check.True((await Seat()).SkipVotes is null);
        Check.Equal(HttpStatusCode.OK, (await Skip(guest)).Code);
        string carried = Guid.NewGuid().ToString(); Check.Equal(HttpStatusCode.OK, (await Skip(second, carried)).Code);
        at.As(slow); Check.True((await h.Get(at.Id))!.PendingRoll is null, "it is thrown for them");
        // Sent again it is answered, not done again.
        Check.True((await Skip(second, carried)) is { Code: HttpStatusCode.OK } replay && replay.Body.Contains("\"replayed\":true"));
        Check.Equal(HttpStatusCode.Conflict, (await Skip(second)).Code);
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

    // A teammate's dice landing at the very moment the host takes up somebody's words: the round reads again, the words are not thrown back.
    public static async Task DiceLandingMeanwhileThrowNothingBack()
    {
        var model = new Model((_, request) => Text("守卫点点头。"));
        await using var h = await Host.Start(configure: Configure(model, new Loop()));
        var owner = await AdventureBusinessTests.CreateFromContent(h, "直接回应。\n"); var guest = await HarnessBoundaryTests.Guest(h, owner);
        var at = new Table(h, owner, guest); var failed = new List<string>();
        for (int i = 1; i <= 12; i++)
        {
            using var over = new CancellationTokenSource();
            var said = await at.Say(guest, "我向守卫打听第" + i + "件事");
            var dice = Task.Run(async () => { while (!over.IsCancellationRequested) await GameSaveTests.Mutate(h, owner, _ => { }); });
            for (int k = 0; k < 200; k++)
            {
                var run = await h.Http.GetFromJsonAsync<HarnessRunView>($"/api/v1/campaigns/{at.Id}/harness/runs/{said.SessionId}");
                if (run!.Status is "running" or "queued") { await Task.Delay(10); if (k > 20) over.Cancel(); continue; }
                if (run.Status != "completed") failed.Add(run.Status + " " + run.Error); break;
            }
            over.Cancel(); await dice;
        }
        Check.Equal("", string.Join(", ", failed)); int kept = 0;
        await GameSaveTests.Mutate(h, owner, c => kept = c.PendingIntents.Count(i => i.Narrative == "守卫点点头。")); Check.Equal(12, kept);
    }

    // The server goes down in the middle of a round nothing has come of yet: it is begun again by itself when a page is back, and
    // what waited behind it is not lost either.
    public static async Task WordsWaitThroughARestart()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); bool back = false; var heard = new List<string>();
        var model = new Model(async (_, request, ct) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request); var table = frame.TryGetProperty("table", out var t) ? t : default;
            bool beside = table.ValueKind == JsonValueKind.Object && table.TryGetProperty("beside", out var b) && b.GetBoolean();
            string said = frame.GetProperty("context").GetProperty("intent").GetProperty("text").GetString()!;
            if (back) { heard.Add(said); return Text("守卫点点头。"); }
            // The guest's words belong in the story, whose round has not ended when the server goes down.
            if (beside) return Tool("world_record", new { narrative = "", left = new[] { frame.GetProperty("self").GetProperty("name").GetString() } });
            entered.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); throw new Exception("never");
        });
        var h = await Host.Start(configure: Configure(model, new Loop()));
        try
        {
            var owner = await AdventureBusinessTests.CreateFromContent(h, "直接回应。\n"); var guest = await HarnessBoundaryTests.Guest(h, owner);
            var at = new Table(h, owner, guest);
            await at.Say(owner, "我向守卫打听"); await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await at.Say(guest, "我也去打听");
            await at.Until(async () => (await at.Board(owner)).Words is { Length: 2 } now && now[1].State == "waiting", "the words wait");
            string root = h.Root, file = Directory.GetFiles(Path.Combine(root, "table")).Single(), written = File.ReadAllText(file);
            Check.True(!written.Contains(guest.AccessToken) && !written.Contains(owner.AccessToken), "No seat's key is written down");
            await h.DisposeAsync(); back = true;
            h = await Host.Start(root, configure: Configure(model, new Loop())); at = new Table(h, owner, guest);
            // Nobody's page is back: both lines are there, and nothing is asked of the model.
            await Task.Delay(200); Check.Equal(0, heard.Count);
            using (var saved = JsonDocument.Parse(File.ReadAllText(file))) Check.Equal("我向守卫打听,我也去打听", string.Join(",", saved.RootElement.EnumerateArray().Select(w => w.GetProperty("text").GetString())));
            // The first page back has the round begun again, and what waited behind it is answered along with it.
            await at.Until(async () => (await at.Board(owner)).Words is null, "everything said is on record");
            var told = (await at.Story(guest)).Single(e => e.Narrative == "守卫点点头。");
            Check.Equal("我向守卫打听", told.Origin!.Input); Check.Equal("我也去打听", told.Voices!.Single().Text);
            Check.Equal("我向守卫打听", string.Join(",", heard)); Check.True(!File.Exists(file), "nothing is left behind");
            at.As(owner);
            var save = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{at.Id}/adventure/saves", new SaveGameRequest(Guid.NewGuid().ToString(), (await h.Get(at.Id))!.Version, "重启之后"));
            Check.True(save.IsSuccessStatusCode, await save.Content.ReadAsStringAsync());
        }
        finally { await h.DisposeAsync(); }
    }

    // Called out of turn, a deed waits for its turn by itself and is then done without anyone asking again.
    public static async Task ADeedCalledOutOfTurnIsDoneInTurn()
    {
        var document = StandardCombatTests.Document();
        string start = RuleNames.Label(document.Scenes.Single(s => s.Id == "causeway").Encounter!.StartLabel), dash = RuleNames.Text("Dash");
        int tellings = 0, deeds = 0; var told = new List<string>();
        static string Deeds(System.Text.Json.JsonElement frame) => frame.TryGetProperty("tell", out var tell) ? tell.GetProperty("deeds").GetRawText() : "";
        var model = new Model((_, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request); var agent = frame.GetProperty("agent");
            if (agent.GetProperty("role").GetString() == "exploration")
                return Tool("combat_delegate", new CombatDelegateArgs(agent.GetProperty("encounterId").GetString()!, "守卫拦路。", []));
            if (CombatFlow.Narration(request) is { } narration) { tellings++; told.Add("turn " + Deeds(frame)); return narration; }
            if (request.Messages.Any(m => m.Content.Contains("放下武器", StringComparison.Ordinal)))
            { told.Add("answer " + Deeds(frame)); return Tool("world_record", new { narrative = "他跑到守卫跟前，喝令放下武器。守卫没有动。", complete = true }); }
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
        // Words that want an answer after a deed: the answer is given the deed to tell, and the turn's own telling leaves it out.
        await at.Say(guest, "守卫，放下武器！");
        await at.Until(async () => (await at.Story(owner)).Any(e => e.Narrative.Contains("守卫没有动")), "the words are answered in the turn");
        Check.True(told[^1].StartsWith("answer", StringComparison.Ordinal) && told[^1].Contains("疾走"), told[^1]);
        at.As(guest); now = (await h.Get(at.Id))!; await Post<ActionResponse>(h, at.Id, "actions/propose", new ActionRequest(Id(), now.Version, "combat.end_turn"));
        await at.Until(async () => (await h.Get(at.Id))!.Combat!.ActiveActorId == at.OwnerId, "the turn goes on");
        await Task.Delay(300); Check.True(told.Where(t => t.StartsWith("turn", StringComparison.Ordinal)).All(t => !t.Contains("疾走")), string.Join("\n", told));
    }
}
