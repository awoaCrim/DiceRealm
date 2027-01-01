using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DiceRealm.Server.Api;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DiceRealm.Tests;

internal static class Check
{
    public static void True(bool value, string message = "Assertion failed")
    { if (!value) throw new Exception(message); }
    public static void Equal<T>(T expected, T actual)
    { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}"); }
    public static void Throws<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }
}
internal static class ModelState
{
    // What the model is sent leaves out whatever is empty, as its rule book says: a list that is not there has nothing in it.
    public static JsonElement[] Listed(this JsonElement frame, string name) => frame.TryGetProperty(name, out var list) ? [.. list.EnumerateArray()] : [];
}
internal static class TestCharacterAssertions
{
    // Existing player fixtures require a real character; DM-only tests assert null.
    public static Character Required([System.Diagnostics.CodeAnalysis.NotNull] this Character? value) => value ?? throw new Exception("Expected an actual player character in this fixture");
}
internal sealed class SequenceDice(params int[] rolls) : IDice
{
    private int count;
    public int Count => count;
    public int Roll(int sides)
    {
        var i = Interlocked.Increment(ref count) - 1;
        return rolls.Length > i ? rolls[i] : 10;
    }
}
internal sealed class DisabledImages : IMapImageGenerator
{
    public bool Enabled => false;
    public string CacheIdentity => "disabled-test";
    public Task<byte[]> Generate(MapGenerationJob asset, CancellationToken cancellationToken) => throw new Exception("Must not generate");
}
// The live adapters hold no prompt fallback, so this fake fails the same way: it is only ever
// reached for campaigns that were created with an imported bundle.
internal sealed class BrokenText : IIntentInterpreter, INarrator
{
    public Task<Intent?> Interpret(string text, ActionChoice[] allowed, CancellationToken cancellationToken, string campaignId = "", PromptBundle? prompts = null) => throw new HttpRequestException("offline");
    public Task<Narrative> Narrate(NarrativeContext context, CancellationToken cancellationToken, string campaignId = "", PromptBundle? prompts = null) => throw new HttpRequestException("offline");
}
internal sealed class Host : IAsyncDisposable
{
    public WebApplication App { get; }
    public HttpClient Http { get; }
    public string Root { get; }
    private Host(WebApplication app, HttpClient http, string root) { App = app; Http = http; Root = root; }
    public static async Task<Host> Start(string? root = null, IDice? dice = null, BrokenText? broken = null, IMapImageGenerator? images = null, IIntentInterpreter? interpreter = null, INarrator? narrator = null, Action<WebApplicationBuilder>? configure = null)
    {
        root ??= Path.Combine(Path.GetTempPath(), "dicerealm-tests-" + Guid.NewGuid());
        var app = DiceRealmHost.Build([], builder =>
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration["DataPath"] = root;
            builder.Logging.ClearProviders();
            builder.Services.AddSingleton<IMapImageGenerator>(images ?? new DisabledImages());
            builder.Services.AddSingleton<IIntentInterpreter>(interpreter ?? (broken is null ? new OfflineText() : broken));
            builder.Services.AddSingleton<INarrator>(narrator ?? (broken is null ? new OfflineText() : broken));
            if (dice is not null) builder.Services.AddSingleton(dice);
            // A scripted model answers for the host's calls only; reading a battle map and checking the packs have tests of their own.
            builder.Services.Remove(builder.Services.Single(d => d.ImplementationType == typeof(MapSurveyor)));
            builder.Services.Remove(builder.Services.Single(d => d.ImplementationType == typeof(LedgerClerk)));
            configure?.Invoke(builder);
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new(app, new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(30) }, root);
    }
    // Creates a campaign from the external regression fixture: the imported adventure document and
    // prompt bundle travel with the request, and the scenario starts immediately at the authored
    // arrival scene. No server-side production adventure or prompt text exists to fall back to.
    public async Task<CreatedCampaign> Create(string name = "Test")
    {
        var response = await Seed(Fixture.Campaign,
            new CreateCampaignRequest(name, "Arden", CharacterEngine.Fighter, TestContent.Document, TestContent.Prompts, StartImmediately: true, Build: FullCreationTests.Named("Arden")));
        Check.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!;
        Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", result.AccessToken);
        return result;
    }
    // Explicit old-save fixture for preset-specific mechanics (e.g. retired level-two growth).
    // Never masquerades as successful new-character HTTP creation; behavior is read via HTTP.
    public async Task<CreatedCampaign> LoadLegacyCampaign(string name = "Legacy test", string characterName = "Arden", string template = CharacterEngine.Fighter)
    {
        string token = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var campaign = TestContent.Campaign(name: name, tokenHash: token, character: CharacterEngine.Create(characterName, template));
        campaign.Events.Add(new(Guid.NewGuid().ToString(), 1, "arrival", Adventure.Current(campaign).Arrival, "", "authored", DateTimeOffset.UtcNow, null));
        App.Services.GetRequiredService<CampaignStore>().Create(campaign);
        Http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return new(token, (await Get(campaign.Id))!);
    }
    public async Task<ActionResponse> Act(CampaignSnapshot snapshot, string kind, string target = "", string text = "")
    {
        var request = new ActionRequest(Guid.NewGuid().ToString(), snapshot.Version, kind, target, text);
        var response = await Send(snapshot.Id, request);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new Exception($"{kind}: expected OK, got {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<ActionResponse>())!;
    }
    // Campaigns whose host plays a character are made by service call; no HTTP route creates them.
    // The answer keeps the shape the suite reads: 201 with the created campaign, or the error status.
    public Task<HttpResponseMessage> Seed(Fixture kind, object body) => Task.FromResult(SeedNow(kind, body));
    private HttpResponseMessage SeedNow(Fixture kind, object body)
    {
        try
        {
            string json = JsonSerializer.Serialize(body, JsonFiles.Options);
            var created = kind switch
            {
                Fixture.Campaign => App.Services.GetRequiredService<GameService>().Create(Request<CreateCampaignRequest>(json)),
                Fixture.Harness => App.Services.GetRequiredService<GameService>().CreateHarness(Request<CreateHarnessCampaignRequest>(json)),
                _ => App.Services.GetRequiredService<AdventureSessionService>().CreateFromContent(Request<CreateCampaignFromContentRequest>(json))
            };
            return new(HttpStatusCode.Created) { Content = JsonContent.Create(created) };
        }
        catch (GameException ex) { return new((HttpStatusCode)ex.Status) { Content = JsonContent.Create(new { code = ex.Code, message = ex.Message }) }; }
        catch (JsonException ex) { return new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { code = "invalid_content", message = ex.Message }) }; }
    }
    private static T Request<T>(string json) => JsonSerializer.Deserialize<T>(json, JsonFiles.Options) ?? throw new JsonException("empty");

    private string? admin;
    // A player account the admin made, signed in: what joins a room.
    public string Player(string username)
    {
        var accounts = App.Services.GetRequiredService<AccountStore>();
        if (admin is null)
        {
            try { admin = accounts.Login("admin", AccountTests.AdminPassword).AccessToken; }
            catch (GameException) { AccountTests.SeedAdminFixture(this); admin = accounts.Login("admin", AccountTests.AdminPassword).AccessToken; }
        }
        accounts.Create(admin, username, "player-fixture-password");
        return accounts.Login(username, "player-fixture-password").AccessToken;
    }
    public async Task<HttpResponseMessage> JoinRoom(string player, JoinRoomRequest request)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/rooms/join") { Content = JsonContent.Create(request) };
        message.Headers.Authorization = new("Bearer", player);
        return await Http.SendAsync(message);
    }
    // A player joins the owner's room with this build: the room opens to players first if it is closed.
    public Task<CreatedCampaign> Guest(CreatedCampaign owner, CharacterBuild build) => Guest(owner.AccessToken, owner.Snapshot.Id, build);
    public const string RoomPassword = "fixture-room-password";
    public async Task<CreatedCampaign> Guest(string hostToken, string id, CharacterBuild build)
    {
        LastJoin = (Player("guest-" + Guid.NewGuid().ToString("N")[..12]), new(await OpenRoom(hostToken, id), RoomPassword, Guid.NewGuid().ToString(), build));
        return await Rejoin(LastJoin);
    }
    // Opens the room to players with the fixture password and answers its number.
    public async Task<string> OpenRoom(string hostToken, string id)
    {
        const string password = RoomPassword;
        async Task<HttpResponseMessage> AsHost(HttpMethod method, string path, object? body = null)
        {
            using var message = new HttpRequestMessage(method, $"/api/v1/campaigns/{id}/{path}") { Content = body is null ? null : JsonContent.Create(body) };
            message.Headers.Authorization = new("Bearer", hostToken);
            return await Http.SendAsync(message);
        }
        var room = (await (await AsHost(HttpMethod.Get, "room")).Content.ReadFromJsonAsync<RoomView>())!;
        var opened = await AsHost(HttpMethod.Post, "room", new ConfigureRoomRequest(Guid.NewGuid().ToString(), room.Version, true, password));
        if (opened.StatusCode != HttpStatusCode.OK) throw new Exception("open room: " + opened.StatusCode + " " + await opened.Content.ReadAsStringAsync());
        return (await (await AsHost(HttpMethod.Get, "room")).Content.ReadFromJsonAsync<RoomView>())!.RoomNumber;
    }
    // The last guest's join, to send again as a lost answer would be.
    public (string Player, JoinRoomRequest Request) LastJoin { get; private set; }
    public async Task<CreatedCampaign> Rejoin((string Player, JoinRoomRequest Request) join)
    {
        var joined = await JoinRoom(join.Player, join.Request);
        if (joined.StatusCode != HttpStatusCode.OK) throw new Exception("join: " + joined.StatusCode + " " + await joined.Content.ReadAsStringAsync());
        return await Joined(join.Player, joined);
    }
    public Task<CreatedCampaign> Guest(CreatedCampaign owner, string name) => Guest(owner, FullCreationTests.Named(name));
    // The joined seat as the rest of the tests use it: the player's account token stands in for a seat token.
    public static async Task<CreatedCampaign> Joined(string player, HttpResponseMessage response) =>
        new(player, (await response.Content.ReadFromJsonAsync<JoinedRoom>(JsonFiles.Options))!.Snapshot);
    // A joined guest's current view of the campaign.
    public async Task<CreatedCampaign> ReadGuest(CreatedCampaign guest)
    {
        var previous = Http.DefaultRequestHeaders.Authorization;
        Http.DefaultRequestHeaders.Authorization = new("Bearer", guest.AccessToken);
        var updated = guest with { Snapshot = (await Get(guest.Snapshot.Id))! };
        Http.DefaultRequestHeaders.Authorization = previous;
        return updated;
    }
    public Task<HttpResponseMessage> Send(string id, ActionRequest request) =>
        Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/actions", request);
    public async Task<ActionResponse> Rest(CampaignSnapshot s, string kind)
    {
        var response = await Http.PostAsJsonAsync($"/api/v1/campaigns/{s.Id}/party/rest", new PartyRestRequest(Guid.NewGuid().ToString(), s.Version, kind));
        Check.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ActionResponse>())!;
    }
    public Task<CampaignSnapshot?> Get(string id) => Http.GetFromJsonAsync<CampaignSnapshot>($"/api/v1/campaigns/{id}");
    public async ValueTask DisposeAsync()
    {
        Http.Dispose(); await App.StopAsync(); await App.DisposeAsync();
    }
}
internal sealed class FakeHandler(string content) : HttpMessageHandler
{
    public HttpResponseMessage? Refusal { get; set; }
    public int Calls { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        if (Refusal is { } refused) return Task.FromResult(refused);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(content) });
    }
    public static string Chat(object value) => JsonSerializer.Serialize(new
    {
        choices = new[] { new { message = new { content = JsonSerializer.Serialize(value) } } }
    });
}

public enum Fixture { Campaign, Harness, Content }
