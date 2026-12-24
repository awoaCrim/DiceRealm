using System.Collections.Concurrent;

namespace DiceRealm.Server.Infrastructure;

// A per-campaign change counter for this server process. Every durable write a player
// can see (campaign state, harness runs, maps, portraits, art, restores) signals it, and
// clients wait on it instead of polling. The number means nothing across restarts, so a
// waiter whose number differs from the current one returns at once.
public static class CampaignChanges
{
    private sealed class Entry
    {
        public long Number;
        public TaskCompletionSource Next = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private static readonly ConcurrentDictionary<string, Entry> entries = new();
    // Distinct per process, so a restarted server never repeats a number a client still holds.
    private static readonly long start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000;

    private static Entry For(string campaignId) => entries.GetOrAdd(campaignId, _ => new Entry { Number = start });

    public static void Signal(string campaignId)
    {
        var entry = For(campaignId);
        TaskCompletionSource done;
        lock (entry) { entry.Number++; done = entry.Next; entry.Next = new(TaskCreationOptions.RunContinuationsAsynchronously); }
        done.SetResult();
    }

    public static long Current(string campaignId) { var entry = For(campaignId); lock (entry) return entry.Number; }

    public static async Task<long> Wait(string campaignId, long seen, TimeSpan timeout, CancellationToken ct)
    {
        var entry = For(campaignId);
        Task next;
        lock (entry) { if (entry.Number != seen) return entry.Number; next = entry.Next.Task; }
        try { await next.WaitAsync(timeout, ct); }
        catch (TimeoutException) { }
        catch (OperationCanceledException) { }
        return Current(campaignId);
    }
}
