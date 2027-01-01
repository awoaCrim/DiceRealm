using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace DiceRealm.Tests;

internal static class RoomTests
{
    private const string Password = "fixture-password-one", ChangedPassword = "fixture-password-two";
    private static string Id() => Guid.NewGuid().ToString();
    private static async Task<CreatedCampaign> Create(Host h)
    {
        var response = await h.Seed(Fixture.Campaign, new { name = "Room test" });
        Check.Equal(HttpStatusCode.Created, response.StatusCode);
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!;
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        return owner;
    }
    private static Task<RoomView?> Room(Host h, string id) => h.Http.GetFromJsonAsync<RoomView>($"/api/v1/campaigns/{id}/room");
    private static async Task<ActionResponse> Configure(Host h, string id, int version, bool enabled, string password = "")
    {
        var response = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/room", new ConfigureRoomRequest(Id(), version, enabled, password));
        Check.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ActionResponse>())!;
    }
    private static Task<string> State(Host h, CreatedCampaign owner) => h.App.Services.GetRequiredService<CampaignStore>()
        .Access(owner.Snapshot.Id, owner.AccessToken, false, c => Task.FromResult(JsonSerializer.Serialize(c, JsonFiles.Options)));
    private static JoinRoomRequest Request(string number) => new(number, Password, Id(), FullCreationTests.Named("Room guest"));
    private static int players;
    private static string Player(Host h) => h.Player("player" + Interlocked.Increment(ref players));

    private static async Task<HttpResponseMessage> Check_(Host h, string account, string number, string password)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/rooms/check") { Content = JsonContent.Create(new RoomCheckRequest(number, password)) };
        message.Headers.Authorization = new("Bearer", account);
        return await h.Http.SendAsync(message);
    }
    // The join form is checked before a character is built; a seated account goes straight in.
    public static async Task CheckBeforeBuilding()
    {
        await using var h = await Host.Start(); var owner = await Create(h); string id = owner.Snapshot.Id;
        string number = await h.OpenRoom(owner.AccessToken, id), player = Player(h);
        string before = await State(h, owner);
        var wrong = await Check_(h, player, number, "not-the-password");
        Check.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Check.Equal("room_access_denied", JsonDocument.Parse(await wrong.Content.ReadAsStringAsync()).RootElement.GetProperty("code").GetString());
        Check.Equal(HttpStatusCode.Unauthorized, (await Check_(h, player, "00000000", Host.RoomPassword)).StatusCode);
        Check.Equal(HttpStatusCode.Forbidden, (await Check_(h, (await AccountTests.Login(h)).AccessToken, number, Host.RoomPassword)).StatusCode);
        var open = await Check_(h, player, number, Host.RoomPassword);
        Check.Equal(HttpStatusCode.OK, open.StatusCode); Check.True((await open.Content.ReadFromJsonAsync<RoomCheck>())!.CampaignId is null);
        Check.Equal(before, await State(h, owner));
        // The table counts whoever is still making a character, until they have come in.
        Check.Equal(1, SeatPresence.Makers(id));
        Check.Equal(HttpStatusCode.OK, (await h.JoinRoom(player, new(number, Host.RoomPassword, Id(), FullCreationTests.Named("Checked")))).StatusCode);
        Check.Equal(0, SeatPresence.Makers(id));
        var seated = await Check_(h, player, number, Host.RoomPassword);
        Check.Equal(id, (await seated.Content.ReadFromJsonAsync<RoomCheck>())!.CampaignId);
    }

    // Only the admin deletes a room; everything kept under its id goes, and its number stops admitting.
    public static async Task AdminDeletesRoom()
    {
        await using var h = await Host.Start(); var owner = await Create(h); string id = owner.Snapshot.Id;
        string number = await h.OpenRoom(owner.AccessToken, id), player = Player(h);
        Check.Equal(HttpStatusCode.OK, (await h.JoinRoom(player, Request(number) with { Password = Host.RoomPassword })).StatusCode);
        string[] parts = ["maps", "harness", "harness-issued", "references", "workspaces"];
        foreach (string part in parts) Directory.CreateDirectory(Path.Combine(h.Root, part, id, "x"));
        async Task<HttpResponseMessage> Delete(string token)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/accounts/campaigns/{id}/delete");
            message.Headers.Authorization = new("Bearer", token);
            return await h.Http.SendAsync(message);
        }
        Check.Equal(HttpStatusCode.Forbidden, (await Delete(player)).StatusCode);
        Check.True(File.Exists(Path.Combine(h.Root, "campaigns", id + ".sqlite")));
        string admin = (await AccountTests.Login(h)).AccessToken;
        Check.Equal(HttpStatusCode.OK, (await Delete(admin)).StatusCode);
        Check.True(!Directory.EnumerateFiles(Path.Combine(h.Root, "campaigns"), id + "*").Any());
        foreach (string part in parts) Check.True(!Directory.Exists(Path.Combine(h.Root, part, id)), part);
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        var list = await h.Http.GetFromJsonAsync<JsonElement>("/api/v1/accounts/campaigns");
        Check.True(list.GetProperty("campaigns").EnumerateArray().All(c => c.GetProperty("id").GetString() != id));
        Check.Equal(HttpStatusCode.NotFound, (await h.Http.GetAsync($"/api/v1/campaigns/{id}")).StatusCode);
        Check.Equal(HttpStatusCode.Unauthorized, (await h.JoinRoom(player, Request(number) with { Password = Host.RoomPassword })).StatusCode);
        Check.Equal(HttpStatusCode.NotFound, (await Delete(admin)).StatusCode);
    }

    public static async Task LifecycleReplayAndRestart()
    {
        var h = await Host.Start(); string root = h.Root;
        CreatedCampaign owner; JoinRoomRequest request; string number, player;
        try
        {
            owner = await Create(h); string id = owner.Snapshot.Id;
            var initial = (await Room(h, id))!;
            Check.Equal("", initial.RoomNumber); Check.True(!initial.Enabled);
            Check.True(!File.Exists(Path.Combine(root, "rooms.sqlite")), "Reads must not initialize room storage");
            var configure = new ConfigureRoomRequest(Id(), initial.Version, true, Password);
            var set = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/room", configure); Check.Equal(HttpStatusCode.OK, set.StatusCode);
            var room = (await Room(h, id))!; number = room.RoomNumber;
            Check.True(number.Length == 8 && number.All(char.IsAsciiDigit)); Check.True(room.Enabled);
            var replay = await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/room", configure);
            Check.True((await replay.Content.ReadFromJsonAsync<ActionResponse>())!.Replayed);
            Check.Equal(room.Version, (await Room(h, id))!.Version);
            request = Request(number); player = Player(h);
            string admin = (await AccountTests.Login(h)).AccessToken;
            Check.Equal(HttpStatusCode.Forbidden, (await h.JoinRoom(admin, request)).StatusCode);
            Check.Equal(HttpStatusCode.Unauthorized, (await h.JoinRoom("", request)).StatusCode);
            var join = await h.JoinRoom(player, request); Check.Equal(HttpStatusCode.OK, join.StatusCode);
            var guest = await Host.Joined(player, join);
            // Admitted at once: no review stands between joining and playing.
            Check.Equal("approved", guest.Snapshot.Party!.Members.Single().Review!.Status); Check.True(!guest.Snapshot.Party.IsHost);
            var publicJson = JsonSerializer.Serialize(guest.Snapshot, JsonFiles.Options);
            Check.True(!publicJson.Contains(Password) && !publicJson.Contains("passwordHash") && !publicJson.Contains("roomJoin") && !publicJson.Contains(number));
            string stored = await State(h, owner);
            Check.True(stored.Contains("passwordHash") && !stored.Contains(Password));
            // The player's account plays its own seat, lists only rooms it sits in, and opens none.
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", player);
            Check.Equal(guest.Snapshot.Party.SelfActorId, (await h.Get(id))!.Party!.SelfActorId);
            var mine = await h.Http.GetFromJsonAsync<JsonElement>("/api/v1/accounts/campaigns");
            Check.Equal(id, mine.GetProperty("campaigns").EnumerateArray().Single().GetProperty("id").GetString());
            Check.Equal("Room guest", mine.GetProperty("campaigns")[0].GetProperty("character").GetString());
            Check.Equal(HttpStatusCode.Forbidden, (await h.Http.PostAsJsonAsync("/api/v1/accounts/rooms", new { name = "x", libraryId = "x" })).StatusCode);
            Check.Equal(HttpStatusCode.Forbidden, (await h.Http.PostAsJsonAsync("/api/v1/accounts/campaigns", new { name = "x" })).StatusCode);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", Player(h));
            Check.Equal(HttpStatusCode.Forbidden, (await h.Http.GetAsync($"/api/v1/campaigns/{id}")).StatusCode);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", player);
            Check.Equal(HttpStatusCode.Forbidden, (await h.Http.GetAsync($"/api/v1/campaigns/{id}/room")).StatusCode);
            Check.Equal(HttpStatusCode.Forbidden, (await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/room", new ConfigureRoomRequest(Id(), guest.Snapshot.Version, false))).StatusCode);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var changed = await Configure(h, id, guest.Snapshot.Version, true, ChangedPassword);
            Check.Equal(number, (await Room(h, id))!.RoomNumber);
            Check.Equal(HttpStatusCode.Unauthorized, (await h.JoinRoom(Player(h), Request(number))).StatusCode);
            var disabled = await Configure(h, id, changed.Snapshot.Version, false);
            Check.Equal(HttpStatusCode.Unauthorized, (await h.JoinRoom(Player(h), Request(number) with { Password = ChangedPassword })).StatusCode);
            var acceptedReplay = await h.JoinRoom(player, request); Check.Equal(HttpStatusCode.OK, acceptedReplay.StatusCode);
            var restored = await Host.Joined(player, acceptedReplay);
            Check.Equal(guest.Snapshot.Party.SelfActorId, restored.Snapshot.Party!.SelfActorId);
            Check.Equal(disabled.Snapshot.Version, restored.Snapshot.Version);
            Check.Equal(HttpStatusCode.Conflict, (await h.JoinRoom(player, request with { Password = ChangedPassword })).StatusCode);
        }
        finally { await h.DisposeAsync(); }
        await using var restarted = await Host.Start(root);
        var recovered = await restarted.JoinRoom(player, request); Check.Equal(HttpStatusCode.OK, recovered.StatusCode);
        var result = await Host.Joined(player, recovered);
        restarted.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        Check.Equal(number, (await Room(restarted, owner.Snapshot.Id))!.RoomNumber);
        Check.Equal(HttpStatusCode.OK, (await restarted.Http.PostAsJsonAsync($"/api/v1/campaigns/{owner.Snapshot.Id}/seats/revoke", new RevokeSeatRequest(Id(), result.Snapshot.Version, result.Snapshot.Party!.SelfActorId))).StatusCode);
        Check.Equal(HttpStatusCode.Unauthorized, (await restarted.JoinRoom(player, request)).StatusCode);
        restarted.Http.DefaultRequestHeaders.Authorization = new("Bearer", player);
        Check.Equal(HttpStatusCode.Forbidden, (await restarted.Http.GetAsync($"/api/v1/campaigns/{owner.Snapshot.Id}")).StatusCode);
    }
    // Whoever runs the room also sits at the table: a second sign-in of the same account plays a seat with no host rights,
    // and the host's own moves the table on past a player who does not answer.
    public static async Task TheHostPlaysAndMovesPastTheSilent()
    {
        await using var h = await Host.Start(); var owner = await Create(h); string id = owner.Snapshot.Id;
        void As(string token) => h.Http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var other = await h.Guest(owner, "Silent"); string silent = other.Snapshot.Party!.SelfActorId;
        string admin = (await AccountTests.Login(h)).AccessToken; As(admin);
        var seat = (await (await h.Http.PostAsync("/api/v1/accounts/player-session", null)).Content.ReadFromJsonAsync<DiceRealm.Server.Application.AccountLoginResponse>())!;
        Check.True(!seat.User.IsAdmin && seat.AccessToken != admin);
        var joined = await h.JoinRoom(seat.AccessToken, new(await h.OpenRoom(owner.AccessToken, id), Host.RoomPassword, Id(), FullCreationTests.Named("Host's own"))); Check.Equal(HttpStatusCode.OK, joined.StatusCode);
        As(seat.AccessToken); var mine = (await h.Get(id))!;
        Check.True(!mine.Party!.IsHost && mine.Character!.Name == "Host's own");
        Check.Equal(HttpStatusCode.Forbidden, (await h.Http.GetAsync("/api/v1/accounts/users")).StatusCode);
        Check.Equal(HttpStatusCode.Forbidden, (await h.Http.PostAsync("/api/v1/accounts/player-session", null)).StatusCode);
        As(admin); Check.True((await h.Get(id))!.Party!.IsHost);

        await h.App.Services.GetRequiredService<CampaignStore>().Access(id, admin, true, c =>
        {
            c.PendingRolls.Add(new() { Id = Id(), ActorId = silent, Label = "检定", Description = "", Version = c.Version, SceneCheck = new(c.SceneId, "wisdom", "Perception", 12, "normal", c.SceneId, "") });
            return Task.FromResult(0);
        }, default);
        Task<HttpResponseMessage> Skip() => h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/party/skip", new PartySkipRequest(Id(), silent));
        // A player's own word is one voice, and there is nothing to vote on before the wait has lasted.
        As(seat.AccessToken); Check.Equal(HttpStatusCode.Conflict, (await Skip()).StatusCode);
        As(admin); var skipped = await Skip(); Check.True(skipped.IsSuccessStatusCode, await skipped.Content.ReadAsStringAsync());
        As(other.AccessToken); Check.True((await h.Get(id))!.PendingRoll is null);
        As(admin); Check.Equal(HttpStatusCode.Conflict, (await Skip()).StatusCode);
    }
    public static async Task RejectionsAreAtomicAndConcurrentJoinIsSingle()
    {
        await using var h = await Host.Start(); var owner = await Create(h); string id = owner.Snapshot.Id;
        await Configure(h, id, owner.Snapshot.Version, true, Password); string number = (await Room(h, id))!.RoomNumber;
        var request = Request(number); string before = await State(h, owner), player = Player(h);
        foreach (var bad in new[] { request with { Build = null }, request with { Build = new() }, request with { Build = request.Build! with { BackgroundBonuses = [0,0,0,0,0,0] } } })
        {
            Check.Equal(HttpStatusCode.BadRequest, (await h.JoinRoom(player, bad)).StatusCode);
            Check.Equal(before, await State(h, owner));
        }
        var wrong = await h.JoinRoom(player, request with { Password = ChangedPassword });
        var unknown = await h.JoinRoom(player, request with { RoomNumber = "00000000" });
        Check.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode); Check.Equal(wrong.StatusCode, unknown.StatusCode);
        Check.Equal(await wrong.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
        Check.Equal(before, await State(h, owner));
        using (var extra = new HttpRequestMessage(HttpMethod.Post, "/api/v1/rooms/join") { Content = JsonContent.Create(new { request.RoomNumber, request.Password, request.RequestId, request.Build, templateId = "fighter" }) })
        {
            extra.Headers.Authorization = new("Bearer", player);
            Check.Equal(HttpStatusCode.BadRequest, (await h.Http.SendAsync(extra)).StatusCode);
        }
        Check.Equal(before, await State(h, owner));
        var concurrent = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => h.JoinRoom(player, request)));
        var members = new List<CreatedCampaign>();
        foreach (var response in concurrent) { Check.Equal(HttpStatusCode.OK, response.StatusCode); members.Add(await Host.Joined(player, response)); }
        Check.Equal(1, members.Select(m => m.Snapshot.Character!.Id).Distinct().Count());
        Check.Equal(1, members.Select(m => m.Snapshot.Version).Distinct().Count());
        Check.Equal(1, members[0].Snapshot.Party!.Members.Length);
        // One seat per player: a second request from a seated player is refused.
        var again = await h.JoinRoom(player, request with { RequestId = Id() });
        Check.Equal(HttpStatusCode.Conflict, again.StatusCode); Check.True((await again.Content.ReadAsStringAsync()).Contains("already_joined"));
        // Other players use the same shared password without consuming an invitation.
        for (int i = 1; i < PartyEngine.Seats; i++) Check.Equal(HttpStatusCode.OK, (await h.JoinRoom(Player(h), Request(number))).StatusCode);
        string full = await State(h, owner);
        Check.Equal(HttpStatusCode.Conflict, (await h.JoinRoom(Player(h), Request(number))).StatusCode);
        Check.Equal(full, await State(h, owner));
    }
    public static async Task ReservationSurvivesOuterFailureWithoutAdmission()
    {
        var h = await Host.Start(); string root = h.Root, reserved = "";
        CreatedCampaign owner;
        try
        {
            owner = await Create(h);
            var store = h.App.Services.GetRequiredService<CampaignStore>();
            string before = await State(h, owner);
            try
            {
                await store.Access(owner.Snapshot.Id, owner.AccessToken, true, c =>
                {
                    reserved = (string)typeof(CampaignStore).GetMethod("ReserveRoom", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(store, [c])!;
                    c.Version++; // A failed outer transaction must discard this mutation too.
                    throw new IOException("Simulated failure before campaign commit");
#pragma warning disable CS0162
                    return Task.FromResult(0);
#pragma warning restore CS0162
                });
            }
            catch (IOException) { }
            Check.True(reserved.Length == 8); Check.Equal(before, await State(h, owner));
            string player = Player(h);
            Check.Equal(HttpStatusCode.Unauthorized, (await h.JoinRoom(player, Request(reserved))).StatusCode);
            // An index pointing at a missing campaign remains indistinguishable from a wrong password.
            var index = typeof(CampaignStore).GetField("rooms", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(store)!;
            string missing = (string)index.GetType().GetMethod("Reserve", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(index, [Id()])!;
            var denied = await h.JoinRoom(player, Request(missing));
            var unknown = await h.JoinRoom(player, Request("00000000"));
            Check.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
            Check.Equal(await unknown.Content.ReadAsStringAsync(), await denied.Content.ReadAsStringAsync());
        }
        finally { await h.DisposeAsync(); }
        await using var restarted = await Host.Start(root);
        restarted.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        await Configure(restarted, owner.Snapshot.Id, owner.Snapshot.Version, true, Password);
        Check.Equal(reserved, (await Room(restarted, owner.Snapshot.Id))!.RoomNumber);
        using var oversized = new HttpRequestMessage(HttpMethod.Post, "/api/v1/rooms/join") { Content = new StringContent(new string(' ', 65537), System.Text.Encoding.UTF8, "application/json") };
        oversized.Headers.Authorization = new("Bearer", Player(restarted));
        Check.Equal(HttpStatusCode.RequestEntityTooLarge, (await restarted.Http.SendAsync(oversized)).StatusCode);
        Check.Equal(0, (await restarted.Get(owner.Snapshot.Id))!.Party!.Members.Length);
    }
    public static async Task AdmissionBoundariesAndReservations()
    {
        await using var h = await Host.Start(); var owner = await Create(h); string id = owner.Snapshot.Id;
        string before = await State(h, owner);
        foreach (string password in new[] { "short", "        ", "has\nnewline", new string('x', 129) })
            Check.Equal(HttpStatusCode.BadRequest, (await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/room", new ConfigureRoomRequest(Id(), owner.Snapshot.Version, true, password))).StatusCode);
        Check.Equal(before, await State(h, owner)); Check.True(!File.Exists(Path.Combine(h.Root, "rooms.sqlite")));
        string player = Player(h);
        for (int i = 0; i < 40; i++)
            Check.Equal(HttpStatusCode.Unauthorized, (await h.JoinRoom(player, Request("invalid"))).StatusCode);
        var limited = await h.JoinRoom(player, Request("invalid"));
        Check.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode); Check.True(limited.Headers.RetryAfter is not null);
        Check.Equal(before, await State(h, owner));
        // The join limiter does not throttle authenticated management or ordinary reads.
        await Configure(h, id, owner.Snapshot.Version, true, Password); Check.True((await Room(h, id))!.Enabled);
    }
}
