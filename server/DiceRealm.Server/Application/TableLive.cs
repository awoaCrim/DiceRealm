using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

// A player's hand over the battle map as it is now: where the pointer is (shares of the picture Map) and what they are
// weighing up. Kind: move (Path), act (by oneself), strike or cast (Targets; Cells or Box [left, top, right, bottom] of its area), in squares.
public sealed record LivePlan(string Kind, string? Name = null, int[][]? Path = null, string[]? Targets = null, int[][]? Cells = null, int[]? Box = null);
public sealed record LiveHand(string Map, double[]? At = null, LivePlan? Plan = null);
public sealed record LiveHello(string Token);
// Hand null: they have left.
public sealed record LiveSeat(string ActorId, LiveHand? Hand);

// Passes each hand straight on to the other seats. In memory only, never saved, never told to the host's model. A message is
// the whole hand, so one that is lost is put right by the next.
public static class TableLive
{
    private const int MaximumBytes = 8192, Squares = 400;
    private static readonly TimeSpan Greeting = TimeSpan.FromSeconds(10), Recheck = TimeSpan.FromSeconds(30);
    private sealed record Seat(string Campaign, string ActorId, Channel<byte[]> Out);
    private static readonly ConcurrentDictionary<Guid, Seat> Seats = new();

    // seat: who holds this token now (it throws once they may no longer sit there).
    public static async Task Sit(WebSocket socket, Func<string, Task<(string Campaign, string ActorId)>> seat, CancellationToken ct)
    {
        Guid key = Guid.NewGuid(); Seat? me = null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task sending = Task.CompletedTask;
        try
        {
            string token;
            using (var hello = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                hello.CancelAfter(Greeting);
                token = (await Read<LiveHello>(socket, hello.Token))?.Token ?? "";
            }
            var (campaign, actor) = await seat(token); var seen = DateTimeOffset.UtcNow;
            me = new(campaign, actor, Channel.CreateBounded<byte[]>(new BoundedChannelOptions(32) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true }));
            Seats[key] = me;
            sending = Send(socket, me.Out.Reader, stop.Token);
            while (await Read<LiveHand>(socket, ct) is { } hand)
            {
                if (!Sound(hand)) throw new GameException("invalid_input", "示意格式不对。", 400);
                if (DateTimeOffset.UtcNow - seen > Recheck) { await seat(token); seen = DateTimeOffset.UtcNow; }
                Pass(key, me, hand);
            }
        }
        catch (GameException ex) { await Close(socket, ex.Code); }
        catch (JsonException) { await Close(socket, "invalid_input"); }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
        finally
        {
            Seats.TryRemove(key, out _); stop.Cancel();
            try { await sending; } catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
            // Another page of the same player may still be open.
            if (me is not null && !Seats.Values.Any(s => s.Campaign == me.Campaign && s.ActorId == me.ActorId)) Pass(key, me, null);
        }
    }

    private static void Pass(Guid from, Seat me, LiveHand? hand)
    {
        byte[] message = JsonSerializer.SerializeToUtf8Bytes(new LiveSeat(me.ActorId, hand), JsonFiles.Options);
        foreach (var (key, other) in Seats) if (key != from && other.Campaign == me.Campaign && other.ActorId != me.ActorId) other.Out.Writer.TryWrite(message);
    }
    private static async Task Send(WebSocket socket, ChannelReader<byte[]> messages, CancellationToken ct)
    {
        await foreach (var message in messages.ReadAllAsync(ct)) await socket.SendAsync(message, WebSocketMessageType.Text, true, ct);
    }
    // Null once the other side has closed.
    private static async Task<T?> Read<T>(WebSocket socket, CancellationToken ct) where T : class
    {
        var buffer = new byte[MaximumBytes]; int length = 0;
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(length), ct);
            if (part.MessageType == WebSocketMessageType.Close) return null;
            length += part.Count;
            if (part.EndOfMessage) return JsonSerializer.Deserialize<T>(buffer.AsSpan(0, length), JsonFiles.Options) ?? throw new JsonException();
            if (length == buffer.Length) throw new JsonException();
        }
    }
    private static async Task Close(WebSocket socket, string why)
    {
        using var brief = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try { if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived) await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, why, brief.Token); }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
    }
    private static bool Sound(LiveHand hand)
    {
        bool square(int[]? s) => s is { Length: 2 } && s.All(v => v is >= 0 and < 1000);
        return hand.Map is { Length: > 0 and <= 64 } && (hand.At is null || hand.At.Length == 2 && hand.At.All(v => v is >= 0 and <= 1)) &&
            (hand.Plan is not { } plan || plan.Kind is "move" or "strike" or "cast" or "act" && (plan.Name?.Length ?? 0) <= 40 &&
                (plan.Path is null || plan.Path.Length <= Squares && plan.Path.All(square)) && (plan.Cells is null || plan.Cells.Length <= Squares && plan.Cells.All(square)) &&
                (plan.Targets is null || plan.Targets.Length <= 40 && plan.Targets.All(t => t is { Length: > 0 and <= 80 })) &&
                (plan.Box is null || plan.Box.Length == 4 && plan.Box.All(v => v is >= 0 and < 1000)));
    }
}
