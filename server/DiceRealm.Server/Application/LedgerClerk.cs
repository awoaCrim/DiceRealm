using System.Text.Json;
using System.Threading.Channels;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

// What the players have just read, waiting to be checked against the packs: one passage, or several nobody got round to.
public sealed record ToldPassage(string CampaignId, string Token, string TimelineId, string[] RunIds, int Since, string Text);

// One desk a room. The packs change under nobody's hands: a passage is read only while the host writes nothing there, and the next
// round waits a moment for the reading. One that takes longer is dropped, nothing of it is booked, and its passage is read again
// together with the next.
public sealed class ToldPassages
{
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(8);
    private const int Longest = 12_000;
    private sealed class Desk
    {
        public ToldPassage? Kept, Open;
        public DateTimeOffset OpenedAt;
        public CancellationTokenSource Reading = new();
        public bool Booking;
    }
    private readonly object gate = new();
    private readonly Dictionary<string, Desk> desks = new(StringComparer.Ordinal);
    private readonly Channel<string> calls = Channel.CreateUnbounded<string>();
    // Without a clerk there is nothing to wait for.
    public bool Attended { get; set; }
    // The desk is free again; whether something was booked.
    public event Action<ToldPassage, bool>? Checked;
    public IAsyncEnumerable<string> Calls(CancellationToken stop) => calls.Reader.ReadAllAsync(stop);

    public void Keep(ToldPassage passage)
    {
        lock (gate) { var desk = At(passage.CampaignId); desk.Kept = Joined(desk.Kept, passage); }
    }
    // Nobody writes in this room now.
    public void Quiet(string campaign)
    {
        lock (gate)
        {
            if (!Attended || !desks.TryGetValue(campaign, out var desk) || desk.Open is not null || desk.Kept is null) return;
            (desk.Open, desk.Kept, desk.OpenedAt, desk.Booking, desk.Reading) = (desk.Kept, null, DateTimeOffset.UtcNow, false, new());
            calls.Writer.TryWrite(campaign);
        }
    }
    // How long the next round has still to wait here. Zero: it goes ahead, and a reading not done by then is given up.
    public TimeSpan Hold(string campaign)
    {
        lock (gate)
        {
            if (!desks.TryGetValue(campaign, out var desk) || desk.Open is null) return TimeSpan.Zero;
            var left = desk.OpenedAt + Patience - DateTimeOffset.UtcNow;
            if (left > TimeSpan.Zero) return left;
            if (desk.Booking) return TimeSpan.FromMilliseconds(100);
            desk.Reading.Cancel(); desk.Kept = Joined(desk.Open, desk.Kept); desk.Open = null;
            return TimeSpan.Zero;
        }
    }
    public (ToldPassage Passage, CancellationToken Reading)? Take(string campaign)
    {
        lock (gate) return desks.TryGetValue(campaign, out var desk) && desk.Open is { } open ? (open, desk.Reading.Token) : null;
    }
    // From here on the round waits until it is written down.
    public bool Claim(ToldPassage passage)
    {
        lock (gate) return desks.TryGetValue(passage.CampaignId, out var desk) && ReferenceEquals(desk.Open, passage) && (desk.Booking = true);
    }
    // again: it could not be read this time.
    public void Done(ToldPassage passage, bool booked, bool again = false)
    {
        lock (gate)
        {
            if (!desks.TryGetValue(passage.CampaignId, out var desk) || !ReferenceEquals(desk.Open, passage)) return;
            desk.Open = null; desk.Booking = false;
            if (again) desk.Kept = Joined(passage, desk.Kept);
        }
        Checked?.Invoke(passage, booked);
    }
    // The story that was left has nothing more to check.
    public void Forget(string campaign)
    {
        lock (gate) if (desks.Remove(campaign, out var desk)) desk.Reading.Cancel();
    }
    private Desk At(string campaign) => desks.TryGetValue(campaign, out var desk) ? desk : desks[campaign] = new();
    private static ToldPassage Joined(ToldPassage? first, ToldPassage? then)
    {
        if (first is null || then is null || first.TimelineId != then.TimelineId || first.Text.Length + then.Text.Length > Longest) return then ?? first!;
        return then with { RunIds = [.. first.RunIds, .. then.RunIds], Since = Math.Min(first.Since, then.Since), Text = first.Text + "\n\n" + then.Text };
    }
}
// Got: into a member's hands to keep. Down: set down or put back. Gone: used up, lost, given away. Gave: into a teammate's hands.
public sealed record LedgerMove(string Who, string Kind, string Id, string Name, int Quantity, string To, string Look, string Quote);
public sealed record LedgerPack(string ActorId, string Name, LedgerThing[] Items);
public sealed record LedgerThing(string Id, string Name, int Quantity);
public sealed record LedgerPage(LedgerPack[] Party, string[] Booked, StorySupply[] Supplies, int Version = 0);
// What became of one of them: the event it is on record as, or why it was not booked.
public sealed record LedgerEntry(LedgerMove Move, int Sequence, string Refused = "");
// One line of the clerk's own journal (harness/<room>/ledger.jsonl).
public sealed record LedgerNote(DateTimeOffset At, string Result, int Milliseconds, string[] RunIds, LedgerEntry[] Moves);

// The host books what changes hands as it tells it, and now and then tells it without booking. Whoever forgot the booking cannot
// be asked whether they forgot, so a second reader compares each passage with the packs afterwards, on a request of its own that
// nobody waits for, and books what is missing. What it finds has to stand in the passage word for word.
// Each booking carries the words it was read from (Resolution.Receipt), and every reading leaves a line in the journal, those that
// found nothing or were given up as well.
public sealed class LedgerClerk(ToldPassages passages, GameService game, IHarnessModel model, LedgerJournal journal, ILogger<LedgerClerk> logger) : BackgroundService
{
    private const string Task = """
        核对账目：passage 是刚写给全桌看的正文，party 是每位队员此刻身上的东西，booked 是从写这段起已经记好的账，supplies 是这里可以拿的东西和剩下的数量。
        找出正文里明明白白已经发生、账上却还没记的东西易手：
        - got：队员把东西拿到手并且带着（捡起、抽出、收下、买下、搜到）。
        - down：队员把自己身上的东西放在这里、搁下或放回原处。
        - gone：队员身上的东西用完、吃掉、毁掉、丢了、送人或卖掉。
        - gave：队员把自己身上的东西交给另一位队员，to 写他的 actorId。
        不算的：booked 里已经有的；打算、邀请、还没答应的；只是看见、摸到、指着、用了一下还在身上的；拿着自己本来就有的东西；NPC 之间的事；钱；射出去的箭和战斗里的损耗。
        who 写队员的 actorId。东西在 party 或 supplies 里有，id 照抄那里的 id；没有就留空，name 写它的名字，look 从 looks 里挑样子最接近的。quote 从 passage 里一字不差地抄出说明这件事的那半句。
        没有漏记就给空数组。只输出 JSON：{"moves":[{"who":"","kind":"got","id":"","name":"","quantity":1,"to":"","look":"","quote":""}]}
        """;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        passages.Attended = true;
        try { await Parallel.ForEachAsync(passages.Calls(stoppingToken), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = stoppingToken }, async (campaign, stop) => await Take(campaign, stop)); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally { passages.Attended = false; }
    }

    private async Task Take(string campaign, CancellationToken stop)
    {
        if (passages.Take(campaign) is not { } open) return;
        var (told, reading) = open; bool booked = false, again = false;
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, reading);
        try { booked = await Check(told, either.Token, () => passages.Claim(told)) > 0; }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            // Given up by a round that went ahead, it is with the next passage already.
            again = !reading.IsCancellationRequested;
            logger.LogWarning("Passage of run {RunId} not checked against the packs ({ErrorType})", told.RunIds[^1], (ex as GameException)?.Code ?? ex.GetType().Name);
        }
        finally { passages.Done(told, booked, again); }
    }

    // How many bookings were missing. claim: whether the packs may still be written to.
    public async Task<int> Check(ToldPassage told, CancellationToken stop, Func<bool>? claim = null)
    {
        var asked = model.Capture();
        if (!asked.Enabled) return 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Note(string result, params LedgerEntry[] entries) => journal.Add(told.CampaignId, new(DateTimeOffset.UtcNow, result, (int)clock.ElapsedMilliseconds, told.RunIds, entries));
        try
        {
            using var timeline = CampaignTimeline.Bind(told.TimelineId, mutation: true);
            // Somebody who moves things about on the sheet meanwhile has the packs read again.
            for (int reading = 0; reading < 3; reading++)
            {
                var page = await game.ReadLedger(told, stop);
                if (page.Party.Length == 0) return 0;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop); timeout.CancelAfter(TimeSpan.FromMinutes(3));
                ModelRequestScope.Current = new(told.CampaignId, told.RunIds[^1], "核对背包");
                var reply = await asked.Complete(new("你替桌面角色扮演游戏管账，只按要求输出 JSON。",
                    [new("user", Task + "\n" + HarnessProviderJson.Serialize(new { passage = told.Text, booked = page.Booked, party = page.Party, supplies = page.Supplies, looks = ItemLooks.All }))], [], 4000) { Thinking = "low" },
                    told.CampaignId, timeout.Token);
                var moves = Read(reply.Text, told.Text, page);
                if (moves.Length == 0) { Note("clean"); return 0; }
                if (claim?.Invoke() == false) throw new OperationCanceledException();
                if (await game.BookPassage(told, moves, page.Version, CancellationToken.None) is not { } entries) continue;
                Note("booked", entries);
                return entries.Count(e => e.Refused == "");
            }
            Note("moved"); return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested) { Note("failed"); throw; }
        catch (OperationCanceledException) { Note("overtaken"); throw; }
    }

    public static LedgerMove[] Read(string reply, string passage, LedgerPage page)
    {
        int from = reply.IndexOf('{'), to = reply.LastIndexOf('}');
        if (from < 0 || to < from) return [];
        LedgerMove[] moves;
        try { moves = JsonSerializer.Deserialize<Reply>(reply[from..(to + 1)], JsonFiles.Options)?.Moves ?? []; }
        catch (JsonException) { return []; }
        string words = Bare(passage);
        return [.. moves.Where(m => m is { Kind: "got" or "down" or "gone" or "gave", Quantity: >= 1 and <= 99 } && Bare(m.Quote ?? "") is { Length: >= 4 } quote && words.Contains(quote, StringComparison.Ordinal) &&
            page.Party.Any(p => p.ActorId == m.Who) && (m.Kind != "gave" || m.To != m.Who && page.Party.Any(p => p.ActorId == m.To)) && !Purse.IsCoin(m.Id ?? "") && (m.Id is { Length: > 0 } || m.Name is { Length: > 0 and <= 60 })).Take(8)];
    }
    private static string Bare(string text) => string.Concat(text.Where(ch => !char.IsWhiteSpace(ch)));
    private sealed record Reply(LedgerMove[]? Moves);
}
