using System.Text.Json;
using System.Threading.Channels;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

// What the players have just read, waiting to be checked against the packs: one passage, or several nobody got round to.
// Since: where the story stood when the first of its runs began.
public sealed record ToldPassage(string CampaignId, string Token, string TimelineId, string[] RunIds, int Since, string Text);

// One desk a room. The packs change under nobody's hands: a passage is read only while the host writes nothing there, and the next
// round waits a moment for the reading. One that takes longer is dropped, nothing of it is booked, and its passage is read again
// together with the next. So is one that could not be read or booked, by itself after a moment if the room stays quiet: no passage
// is lost to a crowded table.
public sealed class ToldPassages
{
    public TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(8);
    public TimeSpan Again { get; init; } = TimeSpan.FromSeconds(5);
    private const int Longest = 12_000, Retries = 5;
    private sealed class Desk
    {
        // What waits, oldest first: short passages are read together, a long fight's in several.
        public readonly List<ToldPassage> Kept = [];
        public ToldPassage? Open;
        public DateTimeOffset OpenedAt;
        public CancellationTokenSource Reading = new();
        public bool Booking, Calm;
        public int Failed;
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
        lock (gate)
        {
            var kept = At(passage.CampaignId).Kept;
            // Another story's passages (a save was loaded) are nothing to this one's packs.
            kept.RemoveAll(p => p.TimelineId != passage.TimelineId);
            if (kept.Count > 0 && Joined(kept[^1], passage) is { } one) kept[^1] = one; else kept.Add(passage);
        }
    }
    // Nobody writes in this room now.
    public void Quiet(string campaign)
    {
        lock (gate) if (desks.TryGetValue(campaign, out var desk)) { desk.Calm = true; desk.Failed = 0; Next(campaign, desk); }
    }
    private void Next(string campaign, Desk desk)
    {
        if (!Attended || !desk.Calm || desk.Open is not null || desk.Kept.Count == 0) return;
        (desk.Open, desk.OpenedAt, desk.Booking, desk.Reading) = (desk.Kept[0], DateTimeOffset.UtcNow, false, new());
        desk.Kept.RemoveAt(0); calls.Writer.TryWrite(campaign);
    }
    // How long the next round has still to wait here. Zero: it goes ahead, and a reading not done by then is given up.
    public TimeSpan Hold(string campaign)
    {
        lock (gate)
        {
            if (!desks.TryGetValue(campaign, out var desk)) return TimeSpan.Zero;
            if (desk.Open is null) { desk.Calm = false; return TimeSpan.Zero; }
            var left = desk.OpenedAt + Patience - DateTimeOffset.UtcNow;
            if (left > TimeSpan.Zero) return left;
            if (desk.Booking) return TimeSpan.FromMilliseconds(100);
            desk.Reading.Cancel(); Back(desk, desk.Open); desk.Open = null; desk.Calm = false;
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
    // again: it could not be read or booked this time.
    public void Done(ToldPassage passage, bool booked, bool again = false)
    {
        bool later = false;
        lock (gate)
        {
            if (!desks.TryGetValue(passage.CampaignId, out var desk) || !ReferenceEquals(desk.Open, passage)) return;
            desk.Open = null; desk.Booking = false;
            if (again) { Back(desk, passage); later = ++desk.Failed <= Retries; }
        }
        Checked?.Invoke(passage, booked);
        if (later) _ = Task.Delay(Again).ContinueWith(_ => Resume(passage.CampaignId), TaskScheduler.Default);
        else if (!again) Resume(passage.CampaignId);
    }
    private void Resume(string campaign) { lock (gate) if (desks.TryGetValue(campaign, out var desk)) Next(campaign, desk); }
    // The story that was left has nothing more to check.
    public void Forget(string campaign)
    {
        lock (gate) if (desks.Remove(campaign, out var desk)) desk.Reading.Cancel();
    }
    private Desk At(string campaign) => desks.TryGetValue(campaign, out var desk) ? desk : desks[campaign] = new();
    private static void Back(Desk desk, ToldPassage passage)
    {
        if (desk.Kept.Count > 0 && Joined(passage, desk.Kept[0]) is { } one) desk.Kept[0] = one;
        else if (desk.Kept.Count == 0 || desk.Kept[0].TimelineId == passage.TimelineId) desk.Kept.Insert(0, passage);
    }
    private static ToldPassage? Joined(ToldPassage first, ToldPassage then) => first.TimelineId != then.TimelineId || first.Text.Length + then.Text.Length > Longest ? null
        : then with { RunIds = [.. first.RunIds, .. then.RunIds], Since = Math.Min(first.Since, then.Since), Text = first.Text + "\n\n" + then.Text };
}
// Got: into a member's hands to keep. Down: set down or put back. Gone: used up, lost, given away. Gave: into a teammate's hands.
// Anew: for one just like it on record a little earlier, the words that say it is given once more.
public sealed record LedgerMove(string Who, string Kind, string Id, string Name, int Quantity, string To, string Look, string Quote, string Anew = "");
public sealed record LedgerPack(string ActorId, string Name, LedgerThing[] Items);
public sealed record LedgerThing(string Id, string Name, int Quantity);
public sealed record LedgerPage(LedgerPack[] Party, string[] Booked, StorySupply[] Supplies, int Version = 0, LedgerThing[]? Stores = null,
    // What the players said they do, and the deals just carried out: a passage that only says 「钱袋」 had its sum agreed there.
    string[]? Terms = null,
    // Booked shortly before this passage was begun, told by another: rounds run side by side, and the second mentions the same pay again.
    string[]? Earlier = null);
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
        核对账目：passage 是刚写给全桌看的正文，party 是每位队员此刻身上的东西，booked 是从写这段起已经记好的账，earlier 是写这段之前不久记好的账，supplies 是这里可以拿的东西和剩下的数量，terms 是玩家自己说的话和刚了结的约定。
        找出正文里明明白白已经发生、账上却还没记的东西易手：
        - got：队员把东西拿到手并且带着（捡起、抽出、收下、买下、搜到）。
        - down：队员把自己身上的东西放在这里、搁下或放回原处；放进 stores 里的货车、箱子，to 写它的 id。
        - gone：队员身上的东西用完、吃掉、毁掉、丢了、送人或卖掉。
        - gave：队员把自己身上的东西交给另一位队员，to 写他的 actorId。
        钱也算：付出、送出、交罚金是 gone，收到、捡到是 got，交给队友是 gave，id 写 party 里钱币的 id（金币 gold-piece，银币 silver-piece，铜币 copper-piece），quantity 写正文里说明的枚数；正文只说「钱袋」「那笔钱」的，照 terms 里说定的数；都没写明就不记。一个人身上的钱不够付，几位队员按各人有的（银币、铜币折成金币算）分几条凑足。
        不算的：booked 里已经有的（用几种钱币凑出、找开的，按总数对）；earlier 里那一笔又被正文提到（工钱先前已经付过，这里还在说把他那份推过来、收好）；打算、邀请、谈价、还没答应的；只是看见、摸到、指着、用了一下还在身上的；拿着自己本来就有的东西；NPC 之间的事。
        战斗里射出去的箭、喝掉的药水、施法的材料、掉落又捡起的兵器，服务器已经算过，不记；从敌人手里夺来、打完搜走并带着的照记。
        who 写队员的 actorId。东西在 party 或 supplies 里有，id 照抄那里的 id；没有就留空，name 写它的名字，look 从 looks 里挑样子最接近的。quote 从 passage 里一字不差地抄出说明这件事的那半句。
        quantity 写正文里这个人这样东西一共易手了几件；其中一部分 booked 里已经记过的也照总数写，服务器会减掉。同一件事只写一次：交给队友的只写 gave，不再替收下的人写 got。
        anew 平时留空。earlier 里已经有同一个人、同样东西、同样数目的一笔，而正文写明这是另外又一次（「又数出十枚」「再喝一瓶」），才从 passage 里一字不差地抄出说明「又一次」的那半句；没有这样的话，服务器就当是先前那一笔，不再记。
        没有漏记就给空数组。只输出 JSON：{"moves":[{"who":"","kind":"got","id":"","name":"","quantity":1,"to":"","look":"","quote":"","anew":""}]}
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
        // Nothing booked because the packs kept changing hands meanwhile: it is read again.
        try { int found = await Check(told, either.Token, () => passages.Claim(told)); booked = found > 0; again = found < 0; }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            // Given up by a round that went ahead, it is with the next passage already.
            again = !reading.IsCancellationRequested;
            logger.LogWarning("Passage of run {RunId} not checked against the packs ({ErrorType})", told.RunIds[^1], (ex as GameException)?.Code ?? ex.GetType().Name);
        }
        finally { passages.Done(told, booked, again); }
    }

    // How many bookings were missing; less than none when the packs never held still long enough to say. claim: whether the packs may still be written to.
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
                    [new("user", Task + "\n" + HarnessProviderJson.Serialize(new { passage = told.Text, terms = page.Terms, booked = page.Booked, earlier = page.Earlier, party = page.Party, supplies = page.Supplies.Select(HarnessProviderContext.Good), stores = page.Stores, looks = ItemLooks.All }))], [], 4000) { Thinking = "low" },
                    told.CampaignId, timeout.Token);
                var moves = Read(reply.Text, told.Text, page);
                if (moves.Length == 0) { Note("clean"); return 0; }
                if (claim?.Invoke() == false) throw new OperationCanceledException();
                if (await game.BookPassage(told, moves, page.Version, CancellationToken.None) is not { } entries) continue;
                Note("booked", entries);
                return entries.Count(e => e.Refused == "");
            }
            Note("moved"); return -1;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stop.IsCancellationRequested) { Note("failed"); throw; }
        catch (OperationCanceledException) { Note("overtaken"); throw; }
    }

    // An answer that cannot be read says nothing of the packs: it is no clean bill, and the passage is read again.
    public static LedgerMove[] Read(string reply, string passage, LedgerPage page)
    {
        int from = reply.IndexOf('{'), to = reply.LastIndexOf('}'); LedgerMove[]? moves = null;
        if (from >= 0 && to > from)
            try { moves = JsonSerializer.Deserialize<Reply>(reply[from..(to + 1)], JsonFiles.Options)?.Moves; }
            catch (JsonException) { }
        if (moves is null) throw new GameException("ledger_reply_unreadable", "记账的回答读不出来。");
        string words = Bare(passage);
        return [.. moves.Where(m => m is { Kind: "got" or "down" or "gone" or "gave", Quantity: >= 1 } && m.Quantity <= (Purse.IsCoin(m.Id ?? "") ? 9999 : 99) && Bare(m.Quote ?? "") is { Length: >= 4 } quote && words.Contains(quote, StringComparison.Ordinal) &&
            page.Party.Any(p => p.ActorId == m.Who) && (m.Kind != "gave" || m.To != m.Who && page.Party.Any(p => p.ActorId == m.To)) && (m.Kind != "down" || !Purse.IsCoin(m.Id ?? "") && (m.To is not { Length: > 0 } || page.Stores?.Any(s => s.Id == m.To) == true)) && (m.Id is { Length: > 0 } || m.Name is { Length: > 0 and <= 60 }))
            // Words that are not in the passage, or only the booking's own quote over again, say nothing of a second time.
            .Select(m => Bare(m.Anew ?? "") is { Length: >= 2 } anew && words.Contains(anew, StringComparison.Ordinal) && anew != Bare(m.Quote) ? m : m with { Anew = "" }).Take(8)];
    }
    private static string Bare(string text) => string.Concat(text.Where(ch => !char.IsWhiteSpace(ch)));
    private sealed record Reply(LedgerMove[]? Moves);
}