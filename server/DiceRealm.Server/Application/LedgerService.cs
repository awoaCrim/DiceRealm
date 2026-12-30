using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

// The packs as the clerk reads them, and what it found missing put on record (LedgerClerk).
public sealed partial class GameService
{
    internal Task<LedgerPage> ReadLedger(ToldPassage told, CancellationToken ct) => store.Access(told.CampaignId, told.Token, false, c => System.Threading.Tasks.Task.FromResult(new LedgerPage(
        [.. PartyEngine.Characters(c).Select(p => new LedgerPack(p.Id, p.Character.Name, [.. p.Character.Inventory.Where(i => i.Quantity > 0).Select(i => new LedgerThing(i.Id, RuleNames.Text(i.Name), i.Quantity))]))],
        [.. Written(c, told).SelectMany(e => e.Origin?.Changes ?? []).Where(x => x.Operation == "inventory").Select(x => $"{RuleNames.Text(x.Label)} {x.Before} → {x.After}")],
        StorySupplies.Current(c), c.Version, [.. StoryStores.All(c).Where(x => StoryStores.IsHere(c, x.Place, x.Written)).Select(x => new LedgerThing(x.Place.Id, x.Place.Name, 1))])), ct);

    // All that was put on record while the passage was written and since, from the store: a long fight outgrows the events at hand.
    private List<GameEvent> Written(Campaign c, ToldPassage told)
    {
        var found = c.Events.Where(e => e.Sequence <= told.Since && told.RunIds.Contains(e.Resolution?.IntentId)).ToList();
        found.AddRange(Since(c, told.Since));
        return found;
    }
    private IEnumerable<GameEvent> Since(Campaign c, int sequence)
    {
        for (int after = sequence; store.ReadEvents(c, after, 200) is { Length: > 0 } page; after = page[^1].Sequence)
            foreach (var e in page) yield return e;
    }

    // What is on record already is taken off what the clerk reports, by count and not by the clerk's word: a passage read twice, or
    // one the host booked itself, books nothing again. Coins of all kinds count together at their worth, as change is given in others.
    private sealed class LedgerTally
    {
        private sealed class Line { public required string Actor, Key, Name; public required bool In; public long Left; }
        private readonly List<Line> lines = [];
        private const string Coins = "coins";
        public LedgerTally(IEnumerable<GameEvent> written)
        {
            foreach (var e in written)
                foreach (var one in (e.Origin?.Changes ?? []).Where(x => x.Operation == "inventory")
                    .Select(x => (x.ActorId, Coin: Purse.IsCoin(x.Key), x.Key, Name: RuleNames.Text(x.Label[(x.Label.LastIndexOf(" · ", StringComparison.Ordinal) + 3)..]), By: long.Parse(x.After) - long.Parse(x.Before)))
                    .GroupBy(x => (x.ActorId, Key: x.Coin ? Coins : x.Key)))
                    Add(one.Key.ActorId, one.Key.Key, one.First().Name, one.Sum(x => x.Coin ? x.By * Purse.Worth(x.Key) : x.By));
        }
        public void Add(string actor, string key, string name, long by)
        {
            if (by != 0) lines.Add(new() { Actor = actor, Key = Purse.IsCoin(key) ? Coins : key, Name = name, In = by > 0, Left = Math.Abs(by) });
        }
        // How many of these are still to be booked.
        public int Missing(string actor, string key, string name, bool comes, int quantity)
        {
            bool coin = Purse.IsCoin(key); long worth = coin ? Purse.Worth(key) : 1, open = quantity * worth;
            foreach (var line in lines.Where(l => l.Actor == actor && l.In == comes && l.Left > 0 && (coin ? l.Key == Coins : l.Key == key || l.Name == name)))
            { long taken = Math.Min(open, line.Left); line.Left -= taken; open -= taken; }
            return (int)(open / worth);
        }
    }

    // Null: the packs are not as they were read (read).
    public Task<LedgerEntry[]?> BookPassage(ToldPassage told, LedgerMove[] moves, int read, CancellationToken ct) => store.Access(told.CampaignId, told.Token, true, c =>
    {
        RequireActive(c);
        if (Since(c, read).Any(e => e.Origin?.Changes.Any(x => x.Operation == "inventory") == true)) return System.Threading.Tasks.Task.FromResult<LedgerEntry[]?>(null);
        var entries = new List<LedgerEntry>(); string runId = told.RunIds[^1]; var tally = new LedgerTally(Written(c, told));
        string Kept(LedgerMove m, string id) => StorySupplies.Current(c).FirstOrDefault(s => s.Id == id) is { } supply ? supply.ItemId is { Length: > 0 } known ? known : "" : id;
        string Called(LedgerMove m) => StorySupplies.Current(c).FirstOrDefault(s => s.Id == m.Id)?.Name ?? PartyEngine.CharacterFor(c, m.Who).Inventory.FirstOrDefault(i => i.Id == m.Id)?.Name ?? m.Name;
        string Item(LedgerMove m) => HarnessContextReads.IdOf(m.Id, m.Name, null, c.Adventure?.Items);
        // One thing handed over is told from both ends now and then: what one gives, the other does not get once more. So the giving is
        // settled first, and only what did change hands counts for the taker; a giving that could not be booked stands in nobody's way.
        bool SameThing(LedgerMove a, LedgerMove b) => Kept(a, Item(a)) is { Length: > 0 } known && known == Kept(b, Item(b)) || RuleNames.Text(Called(a)) == RuleNames.Text(Called(b));
        var order = Enumerable.Range(0, moves.Length).OrderBy(n => moves[n].Kind != "got" ? n
            : Enumerable.Range(n, moves.Length - n).Where(i => moves[i].Kind == "gave" && moves[i].To == moves[n].Who && SameThing(moves[i], moves[n])).DefaultIfEmpty(n).Max()).ThenBy(n => moves[n].Kind == "got").ToArray();
        foreach (int n in order)
        {
            var move = moves[n]; string item = Item(move), called = RuleNames.Text(Called(move));
            int missing = tally.Missing(move.Who, Kept(move, item), called, move.Kind == "got", move.Quantity);
            if (missing == 0) { entries.Add(new(move, 0, "booked")); continue; }
            move = move with { Quantity = missing };
            var intent = new PendingIntent { Id = $"{runId}:ledger:{n}", ActorId = move.Who, Text = "", RootSequence = c.Version };
            var before = ActivityRecords.Capture(c); string summary;
            try
            {
                bool coins = Purse.IsCoin(item);
                summary = (move.Kind == "gone" && coins
                    ? PartyAwards.Pay(c, intent, new(move.Who, move.Quote, Cp: (int)(move.Quantity * Purse.Worth(item))))
                    : move.Kind == "got"
                    ? PartyAwards.Grant(c, intent, new(move.Quote, 0, [new(move.Who, StorySupplies.Current(c).Any(s => s.Id == item) ? "" : item, move.Name, move.Quantity, item.Length > 0 ? item : PartyAwards.Loot, move.Look ?? "")]))
                    : PartyAwards.Pay(c, intent, new(move.Who, move.Quote, Spent: [new(item.Length > 0 ? item : move.Name, move.Quantity, move.Kind == "gave" ? move.To : move.Kind == "down" ? StoryStores.Here(c, move.To)?.Id ?? StorySupplies.Here : "")]), RuleNames.Text)).Summary;
            }
            // Not in that pack, or not so many left: the passage is no booking for it.
            catch (GameException refused) { entries.Add(new(move, 0, refused.Code)); continue; }
            var changes = ActivityRecords.Changes(before, c);
            if (changes.Length == 0) { entries.Add(new(move, 0, "unchanged")); continue; }
            if (move.Kind == "gave") tally.Add(move.To, item, called, move.Quantity * (Purse.IsCoin(item) ? Purse.Worth(item) : 1));
            // Each thing that changed hands is a line of its own, as the page shows one fact to a line.
            var scene = Adventure.Current(c); c.Version++; entries.Add(new(move, c.Version));
            var resolution = new Resolution("resolved", PartyHand.Kind, summary[..(summary.IndexOf('。') + 1)], null, [.. changes.Select(x => "inventory:" + x.ActorId).Distinct()], Receipt: new(runId, move.Quote));
            c.Events.Add(new(Guid.NewGuid().ToString(), c.Version, PartyHand.Kind, resolution.Summary, "", "system", DateTimeOffset.UtcNow, resolution, c.ActingActorId,
                Origin: new("", "", PartyHand.Kind, "", c.ActingCharacter.Name, scene.Id, scene.Title, changes, c.ElapsedSeconds, c.ElapsedSeconds)));
        }
        return System.Threading.Tasks.Task.FromResult<LedgerEntry[]?>([.. entries]);
    }, ct);
}
