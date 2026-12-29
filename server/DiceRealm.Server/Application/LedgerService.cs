using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

// The packs as the clerk reads them, and what it found missing put on record (LedgerClerk).
public sealed partial class GameService
{
    internal Task<LedgerPage> ReadLedger(ToldPassage told, CancellationToken ct) => store.Access(told.CampaignId, told.Token, false, c => System.Threading.Tasks.Task.FromResult(new LedgerPage(
        [.. PartyEngine.Characters(c).Select(p => new LedgerPack(p.Id, p.Character.Name, [.. p.Character.Inventory.Where(i => i.Quantity > 0 && !Purse.IsCoin(i.Id)).Select(i => new LedgerThing(i.Id, RuleNames.Text(i.Name), i.Quantity))]))],
        [.. c.Events.Where(e => e.Sequence > told.Since || told.RunIds.Contains(e.Resolution?.IntentId)).SelectMany(e => e.Origin?.Changes ?? []).Where(x => x.Operation == "inventory").Select(x => $"{RuleNames.Text(x.Label)} {x.Before} → {x.After}")],
        StorySupplies.Current(c), c.Version)), ct);

    // Null: the packs are not as they were read (read).
    internal Task<LedgerEntry[]?> BookPassage(ToldPassage told, LedgerMove[] moves, int read, CancellationToken ct) => store.Access(told.CampaignId, told.Token, true, c =>
    {
        RequireActive(c);
        if (c.Events.Any(e => e.Sequence > read && e.Origin?.Changes.Any(x => x.Operation == "inventory") == true)) return System.Threading.Tasks.Task.FromResult<LedgerEntry[]?>(null);
        var entries = new List<LedgerEntry>(); string runId = told.RunIds[^1];
        for (int n = 0; n < moves.Length; n++)
        {
            var move = moves[n]; string item = HarnessContextReads.IdOf(move.Id, move.Name, null, c.Adventure?.Items);
            var intent = new PendingIntent { Id = $"{runId}:ledger:{n}", ActorId = move.Who, Text = "", RootSequence = c.Version };
            var before = ActivityRecords.Capture(c); string summary;
            try
            {
                summary = (move.Kind == "got"
                    ? PartyAwards.Grant(c, intent, new(move.Quote, 0, [new(move.Who, StorySupplies.Current(c).Any(s => s.Id == item) ? "" : item, move.Name, move.Quantity, item.Length > 0 ? item : PartyAwards.Loot, move.Look ?? "")]))
                    : PartyAwards.Pay(c, intent, new(move.Who, move.Quote, Spent: [new(item.Length > 0 ? item : move.Name, move.Quantity, move.Kind == "gave" ? move.To : move.Kind == "down" ? StorySupplies.Here : "")]), RuleNames.Text)).Summary;
            }
            // Not in that pack, or not so many left: the passage is no booking for it.
            catch (GameException refused) { entries.Add(new(move, 0, refused.Code)); continue; }
            var changes = ActivityRecords.Changes(before, c);
            if (changes.Length == 0) { entries.Add(new(move, 0, "unchanged")); continue; }
            // Each thing that changed hands is a line of its own, as the page shows one fact to a line.
            var scene = Adventure.Current(c); c.Version++; entries.Add(new(move, c.Version));
            var resolution = new Resolution("resolved", PartyHand.Kind, summary[..(summary.IndexOf('。') + 1)], null, [.. changes.Select(x => "inventory:" + x.ActorId).Distinct()], Receipt: new(runId, move.Quote));
            c.Events.Add(new(Guid.NewGuid().ToString(), c.Version, PartyHand.Kind, resolution.Summary, "", "system", DateTimeOffset.UtcNow, resolution, c.ActingActorId,
                Origin: new("", "", PartyHand.Kind, "", c.ActingCharacter.Name, scene.Id, scene.Title, changes, c.ElapsedSeconds, c.ElapsedSeconds)));
        }
        return System.Threading.Tasks.Task.FromResult<LedgerEntry[]?>([.. entries]);
    }, ct);
}
