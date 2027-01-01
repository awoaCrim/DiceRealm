using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

// Said by a teammate and taken up in the same round as the words a run began with.
public sealed record HarnessTableWord(string Id, string ActorId, string Name, string Text);
// What the frame shows of the table besides the input itself. Late: these words came while the last passage was being written.
public sealed record HarnessTable(
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessSpoken[]? Words = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessAsked[]? Asked = null,
    // What a teammate proposes for the whole party, waiting for the speaker's yes or no.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessProposal? Proposal = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Late = false,
    // What others said that the host is answering in another round right now; Beside: this is the lighter of the two, which only answers.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessSpoken[]? Meanwhile = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Beside = false,
    // What others have set out to do that hangs on a die they have yet to throw, or have just thrown: nothing of it has been told so far.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessSpoken[]? Rolling = null,
    // What a teammate proposed and the speaker has already agreed to: it waits for the others.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessProposal? Underway = null);
public sealed record HarnessProposal(string Name, string What);
public sealed record HarnessAsked(string Name, string Words, string Question,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Table = false);
// Who the table is and what it is about to do. Closing: the fight is over and its end is
// still to be told, and the story goes on from there; Turn: whom the fight waits on, Active: whose turn it is; Held: seats that owe a roll or a choice.
// Ambushed: the fight was sprung on the party by foes nobody had met.
internal sealed record HarnessTableState(int Version, bool Fight, bool Closing, string Turn, string Active, string[] Held, Dictionary<string, string> Names, PartyAsk? Proposal, bool Ambushed, PartyAsk? Underway = null)
{
    // In a fight only the one whose turn it is speaks with the host, or the one it waits on; what others say is read by the
    // whole table and comes before the host in their own turn.
    public bool OutOfTurn(string actor) => Fight && Turn.Length > 0 && actor != Turn && actor != Active;
}

// What is said at the table, from the moment it is said. Everyone reads a line at once; the host takes up whatever is waiting
// when it is free, all of it together, and answers it in one telling. A line is kept here until what came of it is on record,
// and on disk beside it (TableWords): after a restart it waits on, and goes to the host once a page of the table is back.
public sealed partial class HarnessRunService
{
    private const int Capacity = 4;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4), WritingFor = TimeSpan.FromSeconds(6);
    private sealed class Line(string id, string actorId, string token, string fingerprint, string text)
    {
        public string Id { get; } = id;
        public string ActorId { get; } = actorId;
        // Empty after a restart until the speaker's page has asked for something (Welcome).
        public string Token { get; set; } = token;
        public string Fingerprint { get; } = fingerprint;
        public string Text { get; } = text;
        public DateTimeOffset SaidAt { get; private init; } = DateTimeOffset.UtcNow;
        // The run it leads is known by this; taken up a second time it is another run.
        public string RequestId { get; private set; } = id;
        public string ActionId { get; set; } = id;
        public string? RunId { get; set; }
        // The answer to this run's question.
        public string? Answers { get; set; }
        // In a fight: a deed for the speaker's own turn.
        public bool OwnTurn { get; set; }
        // The host has read it and set it apart, to be taken up by itself.
        public bool Apart { get; set; }
        // Looked at beside the story and found to belong in it: it waits for the main round. So does what hangs on a teammate's roll.
        public bool Main { get; set; }
        // Always a new one: words that began a fight went from the run they led to the fight's own (StartDelegatedChild).
        public void Return() { if (RunId is not null) RequestId = Guid.NewGuid().ToString(); RunId = null; ActionId = Id; }
        public SavedWord Saved => new(Id, ActorId, Fingerprint, Text, SaidAt, RequestId, ActionId, RunId, Answers, OwnTurn, Apart, Main);
        public static Line From(SavedWord w) => new(w.Id, w.ActorId, "", w.Fingerprint, w.Text)
            { SaidAt = w.SaidAt, RequestId = w.RequestId, ActionId = w.ActionId, RunId = w.RunId, Answers = w.Answers, OwnTurn = w.OwnTurn, Apart = w.Apart, Main = w.Main };
    }
    private readonly Dictionary<string, List<Line>> table = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> writing = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> lastStory = new(StringComparer.Ordinal);
    // Rooms the host could not get to because it is busy with others.
    private readonly HashSet<string> crowded = new(StringComparer.Ordinal);

    // Caller holds the scheduling gate, as for everything below.
    private List<Line> Lines(string campaign) => table.TryGetValue(campaign, out var lines) ? lines : table[campaign] = [];
    private void Keep(string campaign) => kept.Keep(campaign, table.TryGetValue(campaign, out var lines) ? [.. lines.Select(l => l.Saved)] : []);
    // The server is back. Words whose round went down with it are settled as any round's that ended; nothing is sent to a model here.
    private void Reseat()
    {
        foreach (var (campaign, words) in kept.All())
        {
            kept.Loaded(campaign, words);
            table[campaign] = [.. words.Select(Line.From)];
            foreach (string id in words.Select(w => w.RunId).OfType<string>().Distinct(StringComparer.Ordinal).ToArray())
                try
                {
                    var run = words.Select(w => w.ActorId).Distinct(StringComparer.Ordinal).Select(actor => runs.Read(campaign, actor, id)).FirstOrDefault(r => r is not null);
                    if (run is null) foreach (var line in Lines(campaign).Where(l => l.RunId == id)) line.Return();
                    else { LoseAnswer(run); Settle(run, down: true); }
                }
                catch (GameException error) { logger.LogWarning("The round of words at a table could not be read ({Code})", error.Code); }
            Keep(campaign);
        }
    }
    // The model was answering when the server went down: that answer is lost, and the run ends as one whose answer never came.
    private bool LoseAnswer(HarnessRun run)
    {
        if (run is not { Status: "running", CancelRequested: false } || active.ContainsKey(Key(run.CampaignId, run.ActorId, run.Id)) || !run.Steps.Any(s => s.Kind == "model" && s.Status != "done")) return false;
        run.Status = "unknown"; run.Error = "harness_model_unknown"; run.ExecutionStartedAt = null; runs.Save(run);
        return true;
    }
    // A page of this seat is here: what it had said before the restart is taken up. Not a call sent again: none was ever made for it.
    private async Task Welcome(string campaign, string actor, string token)
    {
        if (!table.TryGetValue(campaign, out var lines) || lines.Where(l => l.ActorId == actor && l.Token.Length == 0).ToArray() is not { Length: > 0 } back) return;
        foreach (var line in back) line.Token = token;
        if (stopping || !model.Enabled || !configuration.GetValue("Harness:Enabled", false)) return;
        try { await NextRound(campaign); }
        catch (Exception error) { LogCombatContinuation(error); }
    }
    private Line? Spoken(string campaign, string actor, string id) =>
        table.TryGetValue(campaign, out var lines) ? lines.FirstOrDefault(l => l.Id == id && l.ActorId == actor) : null;
    // A run that decides something holds the story, or the turn, to itself; the telling of a fight and the answers given
    // to others meanwhile go on beside it.
    private bool Deciding(string campaign) => active.Values.Any(a => a.Campaign == campaign && !a.Tells);
    private static HarnessRunView View(Line line, int version, bool replayed = false) => new(line.Id, "queued", version, null, "", "", 0, 0, replayed, Input: line.Text);

    private async Task<HarnessRunView> Say(string campaign, string token, HarnessAuthorization auth, HarnessInputRequest request, string fingerprint, CancellationToken ct)
    {
        await game.MaySpeak(campaign, token, ct);
        var line = new Line(request.RequestId, auth.ActorId, token, fingerprint, request.Text);
        Lines(campaign).Add(line);
        if (writing.TryGetValue(campaign, out var pens)) pens.Remove(auth.ActorId);
        CampaignChanges.Signal(campaign);
        if (await game.ReadCombatSession(campaign, token, ct) is not null) { tellers[campaign] = token; await Tell(campaign, token, again: true); }
        await NextRound(campaign, line);
        return runs.Read(campaign, auth.ActorId, line.Id) is { } run ? View(run) : View(line, auth.Version);
    }

    // The host turns to what has been said. `own`: the line of the request being answered, whose refusal is that request's.
    private async Task NextRound(string campaign, Line? own = null)
    {
        try { await TakeUp(campaign); await TakeRounds(campaign, own); }
        finally { Keep(campaign); }
    }
    // Actions whose wait somebody else has a say in: a teammate's word on a proposal, a player the table moved on past. What a player
    // settles on their own page is taken up again by that page; here theirs may be closed, and the story goes on without it.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> settledElsewhere = new(StringComparer.Ordinal);
    private async Task TakeUp(string campaign)
    {
        if (stopping || Deciding(campaign) || !table.TryGetValue(campaign, out var lines)) return;
        foreach (var line in lines.Where(l => l is { RunId: not null, Token.Length: > 0 }).ToArray())
        {
            if (runs.Read(campaign, line.ActorId, line.RunId!) is not { Status: "waiting", CancelRequested: false, Wait.Kind: "intent" or "roll" } run || !settledElsewhere.ContainsKey(run.IntentId)) continue;
            try
            {
                var auth = await game.AuthorizeHarness(campaign, line.Token, CancellationToken.None);
                var request = new HarnessResumeRequest(Guid.NewGuid().ToString(), auth.Version, "");
                await Continue(campaign, line.Token, auth, run, request, HarnessJson.Fingerprint(HarnessJson.Element(request)), CancellationToken.None);
                settledElsewhere.TryRemove(run.IntentId, out _);
                return;
            }
            catch (GameException error) when (error.Code is "harness_waiting_consent" or "harness_busy") { }
            catch (GameException error) { settledElsewhere.TryRemove(run.IntentId, out _); logger.LogWarning("A round whose wait is over could not go on ({Code})", error.Code); }
        }
    }
    // A teammate's answer to a proposal. The last one settles it, and the round that made it goes on.
    public async Task<ActionResponse> AnswerPartyAsk(string campaign, string token, PartyAnswerRequest request, CancellationToken ct)
    {
        campaign = JsonFiles.CampaignId(campaign);
        var answered = await game.AnswerPartyAsk(campaign, token, request, ct);
        settledElsewhere[request.IntentId] = true;
        await scheduling.WaitAsync(CancellationToken.None);
        try { await NextRound(campaign); }
        catch (Exception error) { LogCombatContinuation(error); } // the answer itself stands
        finally { scheduling.Release(); }
        return answered;
    }
    private async Task TakeRounds(string campaign, Line? own)
    {
        while (!stopping && table.TryGetValue(campaign, out var lines) && lines.FirstOrDefault(l => l is { RunId: null, Token.Length: > 0 }) is { } first)
        {
            if (active.Count >= Capacity) { crowded.Add(campaign); return; }
            Line lead = first;
            try
            {
                var state = await game.ReadTable(campaign, first.Token, CancellationToken.None);
                if (state.Closing) return;
                foreach (var line in lines.Where(l => l.RunId is null)) line.OwnTurn = state.OutOfTurn(line.ActorId) || line.OwnTurn && state.Fight && (state.Turn != state.Active || line.ActorId != state.Active);
                foreach (var line in lines.Where(l => l.RunId is null && l.Answers is { } asked && !Asks(runs.Read(campaign, l.ActorId, asked)))) { line.Answers = null; line.Return(); }
                bool Ready(Line l) => l is { RunId: null, Token.Length: > 0 } && !l.OwnTurn && !state.Held.Contains(l.ActorId) &&
                    (l.Answers is not null || !runs.ListActive(campaign, l.ActorId).Any(r => r is { Status: "waiting", CancelRequested: false }));
                // While the host is busy with one player, what others say is answered beside it, unless it turns out to belong there.
                var busy = active.Where(a => a.Value.Campaign == campaign && !a.Value.Tells).Select(a => a.Key.Split(':')[1]).ToArray();
                bool beside = busy.Length > 0;
                if (beside && (state.Fight || active.Values.Any(a => a.Campaign == campaign && a.Tells))) return;
                bool Fits(Line l) => Ready(l) && !(l.Main && state.Names.Keys.Any(seat => seat != l.ActorId && Rolling(campaign, seat).Length > 0)) && (!beside || l is { Main: false, Apart: false, Answers: null } && !busy.Contains(l.ActorId)) &&
                    (l.ActorId != state.Active || state.Turn == state.Active);
                var next = lines.FirstOrDefault(Fits);
                if (next is null) return;
                lead = next;
                // What was just told is still being checked against the packs: the round begins with them as they then are.
                if (told.Hold(campaign) is var hold && hold > TimeSpan.Zero) { Later(campaign, hold); return; }
                if (lead.Answers is { } id)
                {
                    await Continue(campaign, lead.Token, await game.AuthorizeHarness(campaign, lead.Token, CancellationToken.None), RequireRun(runs.Read(campaign, lead.ActorId, id)),
                        new(lead.Id, state.Version, lead.Text), lead.Fingerprint, CancellationToken.None);
                    lead.RunId = id; continue;
                }
                // Someone else is about to say something too: what they say belongs to the same round.
                var wait = lead.SaidAt + Patience - DateTimeOffset.UtcNow;
                if (!state.Fight && wait > TimeSpan.Zero && Writing(campaign).Any(actor => actor != lead.ActorId)) { Later(campaign, wait); return; }
                var others = lines.Where(l => l != lead && l is { RunId: null, OwnTurn: false, Answers: null } && (!beside && !l.Main || Fits(l)) && (state.Turn.Length == 0 || l.ActorId == lead.ActorId)).ToArray();
                await Begin(campaign, lead, others, state, beside);
            }
            catch (GameException error) when (lead != own)
            {
                logger.LogWarning("Words at the table could not be taken up ({Code})", error.Code);                lines.Remove(lead); CampaignChanges.Signal(campaign);
            }
            catch when (lead.RunId is null) { lines.Remove(lead); CampaignChanges.Signal(campaign); throw; }
        }
    }

    private async Task Begin(string campaign, Line lead, Line[] others, HarnessTableState state, bool beside)
    {
        HarnessRun run;
        var words = others.Select(l => Word(l, state)).ToList();
        if (await game.ReadCombatSession(campaign, lead.Token, CancellationToken.None) is { } fight)
        {
            if (runs.Read(campaign, fight.Inputs[0].ActorId, fight.Inputs[0].RunId) is null)
            {
                var parent = RequireRun(runs.Read(campaign, fight.ParentActorId, fight.ParentRunId));
                if (!parent.CancelRequested) throw HarnessJson.Conflict("combat_delegation_recovery_required");
                // A fresh explicit input may replace stopped generation, not erase the
                // committed delegation. Record the abandoned first input without a call.
                CreateCombatRun(campaign, fight, fight.Inputs[0], cancelled: true, timelineId: parent.TimelineId);
            }
            var auth = await game.AuthorizeHarness(campaign, lead.Token, CancellationToken.None);
            fight = await game.AcceptCombatInput(campaign, lead.Token, fight.Id, new(lead.RequestId, state.Version, lead.Text), lead.Fingerprint, CancellationToken.None);
            run = CreateCombatRun(campaign, fight, fight.Inputs.Single(i => i.ActorId == lead.ActorId && i.RunId == lead.RequestId), timelineId: auth.TimelineId, words: words);
        }
        else
        {
            var context = await game.ValidateHarnessStart(campaign, lead.Token, null, CancellationToken.None, lead.Text);
            run = NewRun(campaign, lead.ActorId, lead.RequestId, lead.Fingerprint, lead.Text, context, aside: beside);
            if (words.Count > 0) run.Words = words;
            run.Late = lead is { Apart: false, Main: false } && lastStory.TryGetValue(campaign, out var told) && lead.SaidAt < told;
            runs.Create(run);
        }
        lead.RunId = run.Id; lead.ActionId = run.IntentId;
        foreach (var line in others) line.RunId = run.Id;
        foreach (var line in others.Append(lead)) line.Apart = false; // taken up now; only this run can set it apart again
        Schedule(run, lead.Token);
    }
    // A question about what to do in a turn goes with the turn: the player has gone on without answering.
    private void Lapse(string campaign, HarnessTableState state)
    {
        if (!state.Fight || state.Turn.Length == 0) return;
        foreach (string seat in state.Names.Keys.Where(state.OutOfTurn))
            foreach (var run in runs.ListActive(campaign, seat).Where(r => Asks(r) && r.CombatSessionId is not null))
                Drop(run);
    }
    // Who wants to go on without whom, for as long as the table waits on that seat for the same thing. In memory only: after a restart it is asked again.
    private sealed record Impatience(AdventureSeat For, HashSet<string> By);
    private readonly Dictionary<string, Impatience> impatient = new(StringComparer.Ordinal);
    private static int Majority(int others) => others / 2 + 1;
    private static bool Same(AdventureSeat was, AdventureSeat now) => was.State == now.State && was.What == now.What && was.Since == now.Since;
    // What the page needs to offer it: from when, who has agreed, and how many it takes.
    private AdventureSeat Skippable(string campaign, AdventureSeat seat, string[] party) => seat.Since is not { } since || seat.Done ? seat
        : seat with { SkipAt = since + GameService.SkipAfter, SkipNeed = Majority(party.Count(p => p != seat.ActorId && SeatPresence.Online(campaign, p))),
            SkipVotes = impatient.TryGetValue(campaign + ":" + seat.ActorId, out var wish) && Same(wish.For, seat) ? [.. wish.By.Order(StringComparer.Ordinal)] : null };

    // The table moves on past a player who does not answer: at the host's word at once, at the players' once more than half of the
    // others at the table agree and the wait has grown long. Whatever the engine waits on them for is settled the plain way
    // (GameService.SkipPlayer), and the question put to them is dropped with the action it was about.
    public async Task<ActionResponse> SkipPlayer(string campaign, string token, PartySkipRequest request, CancellationToken ct)
    {
        campaign = JsonFiles.CampaignId(campaign);
        await scheduling.WaitAsync(ct);
        try
        {
            var call = await game.ReadSkip(campaign, token, request, ct);
            if (call.Settled is { } before) return before;
            string wished = campaign + ":" + request.ActorId;
            if (!call.Host)
            {
                if (request.ActorId == call.Voter || call.Wait is not { Since: { } since, Done: false } wait) throw new GameException("nothing_to_skip", "现在没有在等这名队员。", 409);
                if (SeatPresence.Clock.GetUtcNow() < since + GameService.SkipAfter) throw new GameException("skip_too_soon", "再等一会儿。", 409);
                if (!impatient.TryGetValue(wished, out var wish) || !Same(wish.For, wait)) impatient[wished] = wish = new(wait, new(StringComparer.Ordinal));
                wish.By.Add(call.Voter);
                // Whoever has left meanwhile neither counts nor is counted.
                int agreed = wish.By.Count(call.Table.Contains), need = Majority(call.Table.Length);
                if (agreed < need)
                {
                    CampaignChanges.Signal(campaign);
                    return new(call.Now, new("recorded", "party.skip.vote", $"{agreed}/{need}", null, []), false);
                }
            }
            var asked = runs.ListActive(campaign, request.ActorId).Where(Asks).ToArray();
            var skipped = await game.SkipPlayer(campaign, token, request, asked.Length > 0, !call.Host, ct);
            impatient.Remove(wished);
            foreach (var run in asked) Drop(run);
            foreach (var run in runs.ListActive(campaign, request.ActorId).Where(r => r.Status == "waiting")) settledElsewhere[run.IntentId] = true;
            if (asked.Length > 0) CampaignChanges.Signal(campaign);
            await NextRound(campaign);
            return skipped;
        }
        finally { scheduling.Release(); }
    }
    private void Drop(HarnessRun run) { run.Status = "completed"; run.Wait = null; run.Error = ""; runs.Save(run); Settle(run); }
    private static HarnessTableWord Word(Line line, HarnessTableState state) => new(line.Id, line.ActorId, state.Names.GetValueOrDefault(line.ActorId, ""), line.Text);

    // Before each request: what has been said since goes into the same round of the story.
    private async Task Hear(HarnessRun run, string token, CancellationToken ct)
    {
        if (run.Opening || run.Aside || run.CombatSessionId is not null) return;
        await scheduling.WaitAsync(ct);
        try
        {
            if (!table.TryGetValue(run.CampaignId, out var lines) || !lines.Any(l => l is { RunId: null, OwnTurn: false, Answers: null })) return;
            var state = await game.ReadTable(run.CampaignId, token, ct);
            foreach (var line in lines.Where(l => l is { RunId: null, OwnTurn: false, Answers: null, Apart: false } && !(l.Main && state.Names.Keys.Any(seat => seat != l.ActorId && Rolling(run.CampaignId, seat).Length > 0))))
            {
                line.RunId = run.Id;
                (run.Words ??= []).Add(Word(line, state));
            }
            Keep(run.CampaignId);
        }
        finally { scheduling.Release(); }
    }

    // The table as this request shows it.
    private async Task<HarnessTable?> Table(HarnessRun run, string token, CombatRunAuthority? authority, CancellationToken ct)
    {
        if (run.Opening) return null;
        var state = await game.ReadTable(run.CampaignId, token, ct, authority);
        var asked = run.CombatSessionId is null ? Asked(run, state) : [];
        // What the host is answering at this moment in its other round, so that neither tells the other's part.
        HarnessSpoken[] meanwhile = [];
        if (run.CombatSessionId is null)
        {
            await scheduling.WaitAsync(ct);
            try
            {
                if (table.TryGetValue(run.CampaignId, out var lines)) meanwhile = lines.Where(l => l.RunId is { } other && other != run.Id && active.ContainsKey(Key(run.CampaignId, l.ActorId, other)))
                    .Select(l => new HarnessSpoken(state.Names.GetValueOrDefault(l.ActorId, ""), l.Text)).ToArray();
            }
            finally { scheduling.Release(); }
        }
        // What a teammate is about to roll for hangs in the air: whoever speaks meanwhile finds it undecided. Once thrown it is that
        // teammate's passage which tells it, whoever is answered first.
        var rolling = run.CombatSessionId is null && !state.Fight ? state.Names.Where(n => n.Key != run.ActorId).SelectMany(n => Rolling(run.CampaignId, n.Key).Select(r => new HarnessSpoken(n.Value, r.Input, !state.Held.Contains(n.Key)))).ToArray() : [];
        HarnessProposal? Told(PartyAsk? ask) => ask is null ? null : new(state.Names.GetValueOrDefault(ask.ProposerId, ""), ask.Label);
        HarnessProposal? proposal = Told(state.Proposal), underway = Told(state.Underway);
        if (run.Words is not { Count: > 0 } && asked.Length == 0 && proposal is null && underway is null && !run.Late && meanwhile.Length == 0 && rolling.Length == 0 && !run.Aside) return null;
        return new(run.Words is { Count: > 0 } words ? words.Select(w => new HarnessSpoken(w.Name, w.Text)).ToArray() : null,
            asked.Length > 0 ? asked.Select(a => new HarnessAsked(a.Name, a.Run.Input, a.Run.Wait!.Question, a.Run.Wait.Table)).ToArray() : null, proposal, run.Late, meanwhile.Length > 0 ? meanwhile : null, run.Aside, rolling.Length > 0 ? rolling : null, underway);
    }
    // What a round beside the story may use: it looks things up and speaks.
    private static bool Answers(string tool) => tool is "world_record" or "narrative_commit" or "context_read" or "adventure_read" or "world_search" or "memory_read" or
        "ctx_search" or "ctx_expand" or "rules_search" or "rules_read" or "dm_reference" or "story_shared_read" or HarnessToolShelf.Look;
    private static bool Asks(HarnessRun? run) => run is { Status: "waiting", Wait.Kind: "player", CancelRequested: false };
    private HarnessRun[] Rolling(string campaign, string actor) => [.. runs.ListActive(campaign, actor).Where(r => r is { Status: "waiting", Wait.Kind: "roll", CancelRequested: false, CombatSessionId: null })];
    private (HarnessRun Run, string Name)[] Asked(HarnessRun run, HarnessTableState state) =>
        state.Names.Where(n => n.Key != run.ActorId).SelectMany(n => runs.ListActive(run.CampaignId, n.Key)
            .Where(r => Asks(r) && r.CombatSessionId is null).Select(r => (r, n.Value))).ToArray();

    // What the host said of the words with its passage: set apart for a round of their own, or answering what was asked of another.
    private static string[] Names(HarnessToolRequest request, string field) =>
        request.Arguments.ValueKind == System.Text.Json.JsonValueKind.Object && request.Arguments.TryGetProperty(field, out var names) && names.ValueKind == System.Text.Json.JsonValueKind.Array
            ? names.EnumerateArray().Where(n => n.ValueKind == System.Text.Json.JsonValueKind.String).Select(n => n.GetString()!).ToArray() : [];
    // Whose words the host sets apart, by their full names. A name that fits nobody is refused, for taking the passage without it
    // would count those words as answered and drop them; a teammate who said nothing this round has nothing to lose.
    private async Task<(HarnessToolRequest Request, string[] Left, string? Refusal)> SetApart(HarnessRun run, string token, CombatRunAuthority? authority, HarnessToolRequest request, string leadName, CancellationToken ct)
    {
        string[] written = Names(request, "left");
        if (written.Length == 0) return (request, [], null);
        string[] speakers = [.. (run.Words ?? []).Select(w => w.Name).Append(leadName).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal)];
        var left = new List<string>(); string[]? party = null;
        foreach (string name in written)
        {
            if (speakers.Contains(name)) { left.Add(name); continue; }
            party ??= [.. (await game.ReadTable(run.CampaignId, token, ct, authority)).Names.Values];
            if (!party.Contains(name)) return (request, [], $"left 里的「{name}」对不上这一轮说过话的人，只能写：{string.Join("、", speakers)}。什么都没有保存；改好 left 再交一次，正文照旧。");
        }
        var arguments = System.Text.Json.Nodes.JsonNode.Parse(request.Arguments.GetRawText())!.AsObject();
        arguments["left"] = new System.Text.Json.Nodes.JsonArray(left.Distinct(StringComparer.Ordinal).Select(n => (System.Text.Json.Nodes.JsonNode?)n).ToArray());
        return (request with { Arguments = HarnessJson.Element(arguments) }, [.. left.Distinct(StringComparer.Ordinal)], null);
    }
    private async Task Sort(HarnessRun run, string leadName, string[] left, bool rolling, (HarnessRun Run, string Name)[] answered, CancellationToken ct)
    {
        if (left.Length == 0 && answered.Length == 0) return;
        await scheduling.WaitAsync(ct);
        try
        {
            foreach (var line in Lines(run.CampaignId).Where(l => l.RunId == run.Id))
                if (left.Contains(line.ActorId == run.ActorId ? leadName : run.Words?.FirstOrDefault(w => w.Id == line.Id)?.Name ?? ""))
                {
                    line.Apart = true;
                    // Set apart with a teammate's roll still open, it is that roll it waits for.
                    line.Main |= rolling;
                }
            run.Words?.RemoveAll(w => left.Contains(w.Name));
            foreach (var (asked, _) in answered)
                if (runs.Read(asked.CampaignId, asked.ActorId, asked.Id) is { } open && Asks(open))
                { open.Status = "completed"; open.Wait = null; open.Error = ""; runs.Save(open); Settle(open); }
            Keep(run.CampaignId);
        }
        finally { scheduling.Release(); }
    }

    // A run is over: its words are on record. What the host set apart, and whatever went down with a run that failed, waits again.
    // The words a failed run began with, and the answers to its questions, stay with it, on the speaker's page; a player who stops a run takes back all they said in it.
    // down: the server went down under it. Nothing had come of it yet, only a question to the model was open: its words are simply said
    // again to the host when the server is back, in a new round, and this one is put away.
    private void Settle(HarnessRun run, bool down = false)
    {
        if (down && run is { Status: "unknown" or "cancelled", CancelRequested: false, Opening: false, CombatSessionId: null, Wait: null } && run.Steps.All(s => s.Kind == "model") &&
            table.TryGetValue(run.CampaignId, out var cut) && cut.Where(l => l.RunId == run.Id).ToArray() is { Length: > 0 } again)
        {
            foreach (var line in again) { line.Return(); if (run.Aside) line.Apart = false; }
            run.Status = "completed"; run.Error = ""; runs.Save(run);
            Keep(run.CampaignId); CampaignChanges.Signal(run.CampaignId);
            return;
        }
        if (run.Status is "running" or "waiting" || run is { Status: "delegated", CancelRequested: false } || !table.TryGetValue(run.CampaignId, out var lines)) return;
        foreach (var line in lines.Where(l => l.RunId == run.Id).ToArray())
        {
            // Cut short by the server going down is nobody taking their words back.
            bool stopped = run.CancelRequested || run.Status == "cancelled" && !stopping, own = line.ActorId == run.ActorId;
            bool apart = line.Apart && !(stopped && own);
            if (!apart && (run.Status is "completed" or "delegated" || line.RequestId == run.Id || line.Answers == run.Id || stopped && own)) { lines.Remove(line); continue; }
            line.Return(); line.OwnTurn = apart && run.CombatSessionId is not null;
            if (run.Aside) { line.Main = true; line.Apart = false; }
        }
        if (lines.Count == 0) table.Remove(run.CampaignId);
        Keep(run.CampaignId);
        CampaignChanges.Signal(run.CampaignId);
        if (run is { Status: "completed", CombatSessionId: null } && run.Text.Length > 0) lastStory[run.CampaignId] = DateTimeOffset.UtcNow;
    }

    // Who is writing something at this moment, as their pages tell; a page that falls silent stops counting by itself.
    private string[] Writing(string campaign) => writing.TryGetValue(campaign, out var pens)
        ? pens.Where(p => p.Value > DateTimeOffset.UtcNow).Select(p => p.Key).Order(StringComparer.Ordinal).ToArray() : [];
    public async Task Write(string campaign, string token, bool on, CancellationToken ct)
    {
        campaign = JsonFiles.CampaignId(campaign);
        await scheduling.WaitAsync(ct);
        try
        {
            string actor = (await game.AuthorizeHarness(campaign, token, ct)).ActorId;
            bool before = Writing(campaign).Contains(actor);
            if (on)
            {
                if (!writing.TryGetValue(campaign, out var pens)) writing[campaign] = pens = new(StringComparer.Ordinal);
                pens[actor] = DateTimeOffset.UtcNow + WritingFor;
                if (!before) { CampaignChanges.Signal(campaign); Silent(campaign, actor); }
            }
            else if (writing.TryGetValue(campaign, out var pens) && pens.Remove(actor) && before)
            {
                CampaignChanges.Signal(campaign);
                await NextRound(campaign);
            }
        }
        finally { scheduling.Release(); }
    }
    private void Silent(string campaign, string actor) => _ = Task.Run(async () =>
    {
        while (true)
        {
            await Task.Delay(WritingFor);
            await scheduling.WaitAsync();
            try
            {
                if (stopping || !writing.TryGetValue(campaign, out var pens) || !pens.TryGetValue(actor, out var until)) return;
                if (until > DateTimeOffset.UtcNow) continue;
                pens.Remove(actor); CampaignChanges.Signal(campaign);
                return;
            }
            finally { scheduling.Release(); }
        }
    });
    // The packs have been checked: whoever waited is taken up, and the save made when the passage ended is made again with them right.
    private void TakeUp(ToldPassage passage, bool booked) => _ = Task.Run(async () =>
    {
        await scheduling.WaitAsync();
        try
        {
            if (stopping) return;
            using var timeline = CampaignTimeline.Bind(passage.TimelineId, mutation: true);
            if (booked && !CampaignExecuting(passage.CampaignId)) await game.AutoSave(passage.CampaignId, passage.Token, runs, CancellationToken.None);
            await NextRound(passage.CampaignId);
        }
        catch (Exception error) { LogCombatContinuation(error); }
        finally { scheduling.Release(); }
    });
    private void Later(string campaign, TimeSpan wait) => _ = Task.Run(async () =>
    {
        await Task.Delay(wait + TimeSpan.FromMilliseconds(50));
        await scheduling.WaitAsync();
        try { await NextRound(campaign); }
        catch (Exception error) { LogCombatContinuation(error); }
        finally { scheduling.Release(); }
    });
}

public sealed partial class GameService
{
    internal Task<HarnessTableState> ReadTable(string id, string token, CancellationToken ct, CombatRunAuthority? authority = null) => AccessHarness(id, token, false, c =>
    {
        var seats = PartyEngine.Characters(c).ToArray();
        string Seat(string id) => seats.Any(s => s.Id == id) ? id : "";
        return Task.FromResult(new HarnessTableState(c.Version, CombatAgentSessions.Current(c) is not null,
            CombatAgentSessions.Current(c) is { BattleId: { } fought } && c.Combat is { Status: not "active" } over && over.Id == fought && StandardCombatEngine.NarrationPending(c),
            Seat(c.Combat is { Status: "active" } waited ? waited.Standard?.Wait?.ActorId ?? waited.ActiveActorId : ""),
            Seat(c.Combat is { Status: "active" } battle ? battle.ActiveActorId : ""),
            seats.Select(s => s.Id).Where(actor => ContextualRolls.Current(c, actor) is not null || c.PendingIntents.Any(i => i.ActorId == actor && i.Status == "pending")).ToArray(),
            seats.ToDictionary(s => s.Id, s => s.Character.Name, StringComparer.Ordinal),
            ActionUnderstanding.Asked(c) is { } ask && ask.Consent.Any(v => v.ActorId == c.ActingActorId && v.Answer == "") ? ask : null,
            CombatAgentSessions.Current(c) is { Handoff.Met: not true } sprung && c.Adventure?.Scenes.Any(s => s.Encounter is { Hidden: true } hidden && hidden.Id == sprung.EncounterId) == true,
            ActionUnderstanding.Asked(c) is { } said && said.Consent.Any(v => v.ActorId == c.ActingActorId && v.Answer == "yes") ? said : null));
    }, ct, authority);

    // What each seat is waited on for, as the whole table may know it: never what a hidden matter is about, only what is rolled.
    // Voices: what was said to a proposal the table has yet to settle; its record stays shut till then, so they stand among the words.
    internal Task<(AdventureSeat[] Seats, string Proposal, TableVoice[] Voices)> SeatWaits(string id, string token, CancellationToken ct) => store.Access(id, token, false, c => Task.FromResult(Waits(c)), ct);
    private static (AdventureSeat[] Seats, string Proposal, TableVoice[] Voices) Waits(Campaign c)
    {
        var ask = c.PendingIntents.FirstOrDefault(i => i.Status == "pending" && i.Consent is { Length: > 0 });
        bool Nods(string actor) => ask?.Consent!.Any(v => v.ActorId == actor && v.Answer == "") == true;
        var fight = c.Combat is { Status: "active" } b ? b : null;
        // A check the party makes together is waited on until its last roll: whoever has rolled is shown as done till then.
        static string Together(PendingRoll roll) => roll.JoinsRollId ?? roll.Id;
        var open = PartyEngine.Characters(c).Select(p => ContextualRolls.Current(c, p.Id)).OfType<PendingRoll>().Where(r => r.SceneCheck is not null).Select(Together).ToHashSet(StringComparer.Ordinal);
        DateTimeOffset? Waited(AdventureSeat s) => s.Done || s.State == "proposed" ? null : (s.State switch
        {
            "roll" or "initiative" => ContextualRolls.Current(c, s.ActorId) is { } roll ? c.Events.LastOrDefault(e => e.Resolution?.RollId == roll.Id && e.Kind == "roll.request") : null,
            "consent" => c.Events.FirstOrDefault(e => e.Resolution?.IntentId == ask!.Id),
            "choice" => c.PendingIntents.LastOrDefault(i => i.ActorId == s.ActorId && i.Status == "pending" && i != ask) is { } own ? c.Events.FirstOrDefault(e => e.Resolution?.IntentId == own.Id) : null,
            _ => c.Events.LastOrDefault(e => e.Kind.StartsWith("combat.", StringComparison.Ordinal))
        })?.CreatedAt;
        var seats = PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(p.Character)).Select(p =>
        {
            AdventureSeat Checked(SceneCheckSpecification check, bool done) => new(p.Id, "roll", check.Skill is { Length: > 0 } skill ? skill : check.Ability, check.CheckType == "save", done, !done && Nods(p.Id));
            if (ContextualRolls.Current(c, p.Id) is { } roll)
                return roll.GroupId != "" ? new AdventureSeat(p.Id, "initiative", Done: roll.Confirmed)
                    : roll.SceneCheck is { } check ? Checked(check, false)
                    : new(p.Id, "roll", roll.Intent?.Kind is "combat.death_save" or "character.death_save" ? "death" : null);
            // The host is done with whoever proposed: the table is waiting for the others.
            if (ask?.ActorId == p.Id) return new(p.Id, "proposed");
            if (Nods(p.Id)) return new(p.Id, "consent");
            if (c.PendingIntents.Any(i => i.ActorId == p.Id && i.Status == "pending" && i != ask)) return new(p.Id, "choice");
            if (fight?.Standard?.Wait is { } wait) return wait.ActorId == p.Id ? new(p.Id, "react", wait.Kind) : null;
            if (fight?.ActiveActorId == p.Id) return new(p.Id, "turn");
            return c.PendingRolls.LastOrDefault(r => r.ActorId == p.Id && r.Status == "resolved" && r.SceneCheck is not null && open.Contains(Together(r)))?.SceneCheck is { } rolled ? Checked(rolled, true) : null;
        }).OfType<AdventureSeat>().Select(s => s with { Since = Waited(s) }).ToArray();
        return (seats, ask?.Id ?? "", ask is { Published: false, PrivateRoot: false } ? ask.Voices ?? [] : []);
    }

    // Whether this seat has a say now; what comes of its words is judged when the host takes them up.
    internal Task MaySpeak(string id, string token, CancellationToken ct) => store.Access(id, token, false, c =>
    {
        RequireActive(c); CharacterReviews.RequireApproved(c); GameLifecycle.RequireAction(c);
        if (!ContentRuntime.Ready(c)) throw new GameException("content_required", "请先导入并启用剧本与提示词包。", 409);
        if (AdventureOpenings.Needed(c)) throw HarnessJson.Conflict("opening_required");
        if (ActionUnderstanding.Current(c) is not null) throw HarnessJson.Conflict("intent_pending");
        ContextualRolls.RequireNoPending(c);
        GameLifecycle.RequireFree(c);
        return Task.FromResult(true);
    }, ct);
}
