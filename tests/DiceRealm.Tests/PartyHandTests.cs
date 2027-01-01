using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace DiceRealm.Tests;

internal static class PartyHandTests
{
    private static string Id() => Guid.NewGuid().ToString();
    private static void Auth(Host h, string token) => h.Http.DefaultRequestHeaders.Authorization = new("Bearer", token);
    private static int Count(Character ch, string id) => ch.Inventory.Where(i => i.Id == id).Sum(i => i.Quantity);

    // Everything settled among the players without the model: given, taken from the common things, split and told to one alone.
    public static async Task HandsOverWithoutTheHost()
    {
        var model = new HarnessTests.Model((_, _) => throw new Exception("The players' own hands must not call a model"));
        var h = await Host.Start(configure: HarnessTests.Configure(model));
        var owner = await HarnessTests.Create(h);
        var a = await HarnessBoundaryTests.Guest(h, owner); var b = await HarnessBoundaryTests.Guest(h, owner);
        string id = owner.Snapshot.Id, one = a.Snapshot.Party!.SelfActorId, two = b.Snapshot.Party!.SelfActorId;
        var store = h.App.Services.GetRequiredService<CampaignStore>();
        await store.Access(id, owner.AccessToken, true, c =>
        {
            Character With(string actor, params Item[] items) => PartyEngine.CharacterFor(c, actor) with { Inventory = [.. PartyEngine.CharacterFor(c, actor).Inventory.Where(i => !Purse.IsCoin(i.Id) && items.All(x => x.Id != i.Id)), .. items] };
            PartyEngine.SetCharacter(c, one, With(one, new("potion-of-healing", "Potion of Healing", 3, false), new("gold-piece", "Gold Piece", 10, false)));
            PartyEngine.SetCharacter(c, two, With(two, new Item("silver-piece", "Silver Piece", 5, false)));
            return Task.FromResult(0);
        }, default);
        Task<HttpResponseMessage> Try(PartyHandRequest request) => h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/party/hand", request);
        async Task<ActionResponse> Hand(PartyHandRequest request)
        {
            var response = await Try(request); Check.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<ActionResponse>())!;
        }
        Auth(h, a.AccessToken);
        var gift = new PartyHandRequest(Id(), "give", "potion-of-healing", 2, To: two);
        var given = await Hand(gift); Check.Equal(1, Count(given.Snapshot.Character!, "potion-of-healing"));
        // Asked twice, it is done once.
        Check.True((await Hand(gift)).Replayed);
        Check.Equal(HttpStatusCode.Conflict, (await Try(gift with { RequestId = Id() })).StatusCode);
        Check.Equal(HttpStatusCode.Conflict, (await Try(new(Id(), "give", "gold-piece", 1, To: two))).StatusCode);
        Check.Equal(HttpStatusCode.Conflict, (await Try(new(Id(), "give", "potion-of-healing", 1, To: one))).StatusCode);
        await Hand(new(Id(), "give", Cp: 150, To: two));

        Auth(h, b.AccessToken);
        var got = (await h.Get(id))!; Check.Equal(2, Count(got.Character!, "potion-of-healing"));
        Check.Equal(2, got.Handed!.Length); Check.Equal(("potion-of-healing", 2), (got.Handed[0].ItemId, got.Handed[0].Quantity)); Check.Equal(150L, got.Handed[1].Cp);
        // What is kept for everybody shows to the others and can be taken; the holder's own things cannot.
        Check.Equal(HttpStatusCode.Conflict, (await Try(new(Id(), "take", "potion-of-healing", 1, From: one))).StatusCode);
        Auth(h, a.AccessToken); await Hand(new(Id(), "share", "potion-of-healing"));
        Auth(h, b.AccessToken);
        Check.True((await h.Get(id))!.Party!.Members.Single(m => m.Id == one).Character!.Inventory.Any(i => i.Id == "potion-of-healing" && i.Shared));
        var taken = await Hand(new(Id(), "take", "potion-of-healing", 1, From: one));
        Check.True(taken.Snapshot.Character!.Inventory.Single(i => i.Id == "potion-of-healing") is { Quantity: 3, Shared: false });

        var split = await Hand(new(Id(), "split"));
        long[] purses = await store.Access(id, owner.AccessToken, false, c => Task.FromResult(PartyEngine.Characters(c).Select(p => Purse.Held(p.Character)).ToArray()), default);
        Check.True(purses.Max() - purses.Min() < purses.Length, string.Join(",", purses));
        Check.True(split.Snapshot.Events.All(e => e.Kind != PartyHand.Kind || e.Resolution!.Status == "resolved"));
        await h.App.StopAsync();
    }

    // Someone proficient standing by gives the next check of that skill Advantage, once.
    public static Task HelpLiftsTheNextCheck()
    {
        var c = TestContent.Campaign("harbor"); string self = c.ActingActorId;
        c.Character = PlayResources.Ensure(CharacterEngine.Create("Arden", CharacterEngine.Fighter));
        c.PartyMembers.Add(new() { Id = "guest", TokenHash = "fixture", Character = PlayResources.Ensure(CharacterEngine.Create("Lyra", CharacterEngine.Wizard)) with { Skills = ["Arcana"] } });
        c.ActingActorId = "guest"; PartyHand.Settle(c, new(Id(), "help", To: self)); c.ActingActorId = self;
        PendingRoll Roll(string skill) => new() { Id = Id(), ActorId = self, Label = "检定", Description = "", SceneCheck = new(c.SceneId, "intelligence", skill, 12, "normal", c.SceneId, "") };
        Check.True(RollAids.ForRoll(c, Roll("arcana")).Any(x => x.Id == "help:guest"));
        // A helper who has not learned the skill is shown on the card, of no use.
        Check.True(RollAids.ForRoll(c, Roll("stealth")).Single(x => x.Id == "help:guest") is { Off: true });
        Check.Throws<GameException>(() => RollAids.Begin(c, self, ["help:guest"], RollAids.ForRoll(c, Roll("stealth"))));
        Check.True(RollAids.Lifts(["help:guest"])); Check.True(!RollAids.Lifts([]));
        RollAids.Begin(c, self, ["help:guest"], RollAids.ForRoll(c, Roll("arcana")));
        Check.Equal(0, RollAids.ForRoll(c, Roll("arcana")).Count(x => x.Id == "help:guest"));
        return Task.CompletedTask;
    }

    // A sign across the table lives for a moment, in memory, and one seat has one of each kind.
    public static async Task SignalsReachTheTable()
    {
        var h = await Host.Start(configure: HarnessTests.Configure(new HarnessTests.Model((_, _) => throw new Exception("no model"))));
        var owner = await HarnessTests.Create(h); var a = await HarnessBoundaryTests.Guest(h, owner);
        string id = owner.Snapshot.Id; Auth(h, a.AccessToken); int version = (await h.Get(id))!.Version;
        Task<HttpResponseMessage> Send(TableSignalRequest r) => h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/party/signal", r);
        Check.Equal(HttpStatusCode.OK, (await Send(new("word", Word: "wait"))).StatusCode);
        Check.Equal(HttpStatusCode.OK, (await Send(new("word", Word: "agree"))).StatusCode);
        Check.Equal(HttpStatusCode.OK, (await Send(new("ping", "map-1", .25, .5, "danger"))).StatusCode);
        Check.Equal(HttpStatusCode.BadRequest, (await Send(new("ping", "map-1", 2, .5, "danger"))).StatusCode);
        Check.Equal(HttpStatusCode.BadRequest, (await Send(new("word", Word: "随便说句话"))).StatusCode);
        Check.Equal(HttpStatusCode.OK, (await Send(new("call", To: ["player"]))).StatusCode);
        Check.Equal(HttpStatusCode.BadRequest, (await Send(new("call", To: []))).StatusCode);
        Check.Equal("player", TableSignals.Read(id).Single(s => s.Kind == "call").To!.Single());
        var signals = TableSignals.Read(id).Where(s => s.Kind != "call").ToArray(); Check.Equal(2, signals.Length); Check.Equal("agree", signals[0].Word);
        Check.Equal(version, (await h.Get(id))!.Version);
        await h.App.StopAsync();
    }

    // Where a teammate points and what they weigh up goes straight to the others at the table, and to nobody else.
    public static async Task HandsOverTheMapAreSeen()
    {
        var h = await Host.Start(configure: HarnessTests.Configure(new HarnessTests.Model((_, _) => throw new Exception("no model"))));
        var owner = await HarnessTests.Create(h); var a = await HarnessBoundaryTests.Guest(h, owner); var b = await HarnessBoundaryTests.Guest(h, owner);
        var address = new Uri(h.Http.BaseAddress!.ToString().Replace("http://", "ws://") + $"api/v1/campaigns/{owner.Snapshot.Id}/table/live");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        async Task Say(ClientWebSocket s, object message) => await s.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, JsonFiles.Options), WebSocketMessageType.Text, true, limit.Token);
        async Task<ClientWebSocket> Sit(string token) { var s = new ClientWebSocket(); await s.ConnectAsync(address, limit.Token); await Say(s, new LiveHello(token)); return s; }
        async Task<LiveSeat?> Hear(ClientWebSocket s)
        {
            var buffer = new byte[8192]; var got = await s.ReceiveAsync(buffer, limit.Token);
            return got.MessageType == WebSocketMessageType.Close ? null : JsonSerializer.Deserialize<LiveSeat>(buffer.AsSpan(0, got.Count), JsonFiles.Options);
        }
        string one = a.Snapshot.Party!.SelfActorId;
        using var watching = await Sit(b.AccessToken); using var hand = await Sit(a.AccessToken);
        // Seated as soon as something said comes through.
        var heard = Hear(watching); var plan = new LivePlan("cast", "火球术", Targets: ["g1"], Box: [1, 1, 4, 4]);
        while (!heard.IsCompleted) { await Say(hand, new LiveHand("map-1", [.25, .5], plan)); await Task.WhenAny(heard, Task.Delay(100)); }
        var seen = (await heard)!; Check.Equal(one, seen.ActorId); Check.Equal(.25, seen.Hand!.At![0]); Check.Equal("火球术", seen.Hand.Plan!.Name); Check.Equal(4, seen.Hand.Plan.Box![3]);
        // What is no such hand ends the connection, and the others are told that it is gone.
        await Say(hand, new LiveHand("map-1", [2, .5])); Check.True(await Hear(hand) is null); Check.Equal("invalid_input", hand.CloseStatusDescription);
        LiveSeat? last; do last = await Hear(watching); while (last!.Hand is not null); Check.Equal(one, last.ActorId);
        using var stranger = await Sit(new string('0', 64)); Check.True(await Hear(stranger) is null);
        await h.App.StopAsync();
    }

    // Private news passed on to one teammate is read by those two and nobody else.
    public static async Task TellsOneTeammateAlone()
    {
        var h = await Host.Start(configure: HarnessTests.Configure(new HarnessTests.Model((_, _) => throw new Exception("no model"))));
        var owner = await HarnessTests.Create(h);
        var a = await HarnessBoundaryTests.Guest(h, owner); var b = await HarnessBoundaryTests.Guest(h, owner); var third = await HarnessBoundaryTests.Guest(h, owner);
        string id = owner.Snapshot.Id, runId = Id(); var game = h.App.Services.GetRequiredService<GameService>();
        var auth = await game.AuthorizeHarness(id, a.AccessToken, default);
        await game.HarnessTool(id, a.AccessToken, auth.ActorId, runId, "原行动", auth.Version, Id(), Id(),
            new("world_record", HarnessJson.Element(new NarrativeHarnessArgs("公共回应。", [], "门后有人。ONLY_FOR_B")), "call"), [], default, auth.Profile, contextAlreadyRead: true);
        async Task<string> Activity(string token) { Auth(h, token); return await h.Http.GetStringAsync($"/api/v1/campaigns/{id}/activity"); }
        Auth(h, a.AccessToken);
        var part = (await h.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{id}/activity"))!.Entries.SelectMany(e => e.PrivateParts ?? []).Single();
        var told = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/adventure/story/share", new SharePrivateStoryRequest(Id(), part.Source, To: b.Snapshot.Party!.SelfActorId));
        Check.True(told.IsSuccessStatusCode, await told.Content.ReadAsStringAsync());
        Check.True((await Activity(b.AccessToken)).Contains("ONLY_FOR_B")); Check.True(!(await Activity(third.AccessToken)).Contains("ONLY_FOR_B"));
        Check.True(!HarnessJson.Serialize((await h.Get(id))!).Contains("ONLY_FOR_B"));
        await h.App.StopAsync();
    }
}
