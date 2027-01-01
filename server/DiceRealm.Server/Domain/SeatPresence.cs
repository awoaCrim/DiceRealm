using System.Collections.Concurrent;

namespace DiceRealm.Server.Domain;

// Which seats are at the table: a player's page always has one waiting read open and renews it within half a minute, so a
// seat heard from in that time is online. Kept in memory only; just after a start nobody can be called away yet.
public static class SeatPresence
{
    private sealed class Seat { public DateTimeOffset At; public bool Watched; }
    private static readonly ConcurrentDictionary<string, Seat> Seen = new(StringComparer.Ordinal);
    private static readonly DateTimeOffset Started = TimeProvider.System.GetUtcNow();
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(30);
    public static TimeProvider Clock { get; set; } = TimeProvider.System;
    // Told the campaign whenever a seat arrives or has gone quiet, so every page reads the table again.
    public static Action<string>? Changed { get; set; }

    // True when the seat has just come to the table.
    public static bool Saw(string campaign, string actor)
    {
        bool arrived = !Online(campaign, actor), watch;
        var seat = Seen.GetOrAdd(campaign + ":" + actor, _ => new());
        lock (seat) { seat.At = Clock.GetUtcNow(); watch = !seat.Watched; seat.Watched = true; }
        if (arrived) Changed?.Invoke(campaign);
        if (watch) _ = Watch(campaign, actor, seat);
        // Just after a start nobody is called away; once that can be told, the table reads it.
        if (arrived && Started + Window - Clock.GetUtcNow() is var left && left > TimeSpan.Zero)
            _ = Task.Delay(left + TimeSpan.FromMilliseconds(200)).ContinueWith(_ => Changed?.Invoke(campaign), TaskScheduler.Default);
        return arrived;
    }
    public static bool Online(string campaign, string actor) =>
        Seen.TryGetValue(campaign + ":" + actor, out var seat) && Clock.GetUtcNow() - seat.At < Window;
    // For the table's eyes: null while the server has not been up long enough to know.
    public static bool? Known(string campaign, string actor) =>
        Online(campaign, actor) ? true : !Seen.ContainsKey(campaign + ":" + actor) && Clock.GetUtcNow() - Started < Window ? null : false;

    // Somebody who has the room's number and password and is still making a character: their page asks again while it is open.
    private const string Maker = ":making:";
    public static void Making(string campaign, string user) => Saw(campaign, Maker + user);
    public static void Made(string campaign, string user) { if (Seen.TryGetValue(campaign + ":" + Maker + user, out var seat)) lock (seat) seat.At = default; }
    public static int Makers(string campaign) => Seen.Count(s => s.Key.StartsWith(campaign + ":" + Maker, StringComparison.Ordinal) && Clock.GetUtcNow() - s.Value.At < Window);

    private static async Task Watch(string campaign, string actor, Seat seat)
    {
        while (true)
        {
            var left = seat.At + Window - Clock.GetUtcNow();
            if (left > TimeSpan.Zero) { await Task.Delay(left + TimeSpan.FromMilliseconds(200)); continue; }
            lock (seat)
            {
                if (Clock.GetUtcNow() - seat.At < Window) continue;
                seat.Watched = false;
            }
            Changed?.Invoke(campaign); return;
        }
    }
}
