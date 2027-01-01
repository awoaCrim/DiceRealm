using System.Collections.Concurrent;
using System.Text.Json.Serialization;

namespace DiceRealm.Server.Infrastructure;

public sealed record TableSignalRequest(string Kind, string? MapId = null, double X = 0, double Y = 0, string? Word = null, string[]? To = null);
// Kind: "ping" (a place on MapId, as shares of the picture; Word look or danger), "word" (one of Words) or "call" (the
// table waits on the seats in To: their pages ring).
public sealed record TableSignal(string Id, string ActorId, string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MapId, double X, double Y,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Word, DateTimeOffset At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? To = null);

// What players show each other without a word to the host. In memory only: a sign lives for a few seconds and a seat has one
// of each kind at a time.
public static class TableSignals
{
    public static readonly string[] Words = ["wait", "agree", "hold", "first"];
    public static readonly TimeSpan Shown = TimeSpan.FromSeconds(6);
    private static readonly ConcurrentDictionary<string, TableSignal[]> Held = new(StringComparer.Ordinal);

    public static TableSignal Add(string campaign, TableSignal signal)
    {
        Held.AddOrUpdate(campaign, [signal], (_, old) => [.. Fresh(old).Where(s => s.ActorId != signal.ActorId || s.Kind != signal.Kind), signal]);
        CampaignChanges.Signal(campaign);
        return signal;
    }
    public static TableSignal[] Read(string campaign) => Held.TryGetValue(campaign, out var held) ? Fresh(held) : [];
    private static TableSignal[] Fresh(TableSignal[] held) => [.. held.Where(s => DateTimeOffset.UtcNow - s.At < Shown)];
}
