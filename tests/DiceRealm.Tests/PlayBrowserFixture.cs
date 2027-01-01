using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

// Opt-in fixture for the browser player page (/play/): isolated DataPath, real Pi, fake model only.
// Each action asks for one DC15 Athletics check on the harbor steps, then narrates; it proves the page's
// consent, roll and continue path, not free-language judgment.
// The host creates a harness campaign, opens the room, and approves a guest who joined with a full
// build. The guest's private seat connection is written to the state file; "<state>.stop" ends it.
// The room stays open: the state file also carries its number, password and the host token, the guest's own sign-in and
// that of an account with no seat yet, so a browser can come in by the front door (scripts/qa/smoke.mjs).
internal static class PlayBrowserFixture
{
    // opening: the adventure declares an entry, so each seat's page sends its own opening first.
    public static async Task Run(string statePath, bool opening = false)
    {
        statePath = Path.GetFullPath(statePath);
        if (File.Exists(statePath) || File.Exists(statePath + ".stop")) throw new InvalidOperationException("Use a fresh fixture path.");
        var dice = new SequenceDice(14, 6, 17);
        var model = new Model((_, request) =>
        {
            // The clerk reads what was just told against the packs: the step onto the pier picked up a coil of rope that nobody booked.
            if (request.Tools.Length == 0 && request.Messages[^1].Content.Contains("核对账目"))
                return new(JsonSerializer.Serialize(new { moves = Milo(request.Messages[^1].Content) is { } milo && request.Messages[^1].Content.Contains(Coil)
                    ? new[] { new { who = milo, kind = "got", id = "", name = "湿缆绳", quantity = 1, to = "", look = "rope", quote = Coil } } : [] }), [], 1, 1);
            if (request.Tools.Any(t => t.Name == "opening_commit")) return Tool("opening_commit", new OpeningNarrativeArgs("雨水顺着檐角落下，码头上的灯一盏盏亮起。"));
            // An action asking "哪条路" first gets the host's question, so a tour can walk the answer path.
            using (var initial = JsonDocument.Parse(request.Messages.First(m => m.Role == "user").Content))
                if (initial.RootElement.GetProperty("input").GetString()!.Contains("哪条路") && !request.Messages.Any(m => m.Role == "tool" && m.Name == "ask_player"))
                    return Tool("ask_player", new { question = "雨里有两条路：码头的石阶，和鱼市后的窄巷。你要走哪一条？" });
            if (!request.Messages.Any(m => m.Role == "tool" && m.Name == "check_request"))
                return Tool("check_request", NarrativeCheckTests.Proposed());
            var self = HarnessExecutionProtocolTests.Frame(request).GetProperty("self"); string name = self.GetProperty("name").GetString()!;
            return Tool("world_record", new NarrativeHarnessArgs(name + "踏稳湿滑的石阶，松动的碎石从门框落下，擦着肩头滚进雨里。" + (name == "米洛" ? Coil + "。" : ""), [],
                PrivateMessages: [new([self.GetProperty("actorId").GetString()!], "你注意到门框上方的石缝里卡着半截锈蚀的钥匙。")]));
        });
        await using var h = await Host.Start(dice: dice, configure: Configure(model, extra: b =>
        {
            b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry();
            b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); b.Services.AddHostedService<LedgerClerk>();
        }));
        var document = NarrativeCheckTests.Document with { Stocks = [new("cart", "货车", ["harbor"], new(), [new("shovel", 3, "把"), new("", 2, "袋", "面粉", "sack")], "wagon", true)] };
        var owner = await Create(h, opening ? document with { Opening = new("harbor", ["harbor"]) } : document);
        string id = owner.Snapshot.Id;
        var room = (await h.Http.GetFromJsonAsync<RoomView>($"/api/v1/campaigns/{id}/room"))!;
        const string password = "fixture-play-password";
        await Ok(h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/room", new ConfigureRoomRequest(Guid.NewGuid().ToString(), room.Version, true, password)));
        string number = (await h.Http.GetFromJsonAsync<RoomView>($"/api/v1/campaigns/{id}/room"))!.RoomNumber;
        string player = h.Player("milo"), second = h.Player("nora"); h.Player("newcomer");
        var guest = await Host.Joined(player, await Ok(h.JoinRoom(player,
            new JoinRoomRequest(number, password, Guid.NewGuid().ToString(), FullCreationTests.Named("米洛")))));
        // A third at the table: what is for one of them alone has somebody it must not reach.
        var other = await Host.Joined(second, await Ok(h.JoinRoom(second, new JoinRoomRequest(number, password, Guid.NewGuid().ToString(), FullCreationTests.Named("诺拉")))));
        // The owner's seat has long gone quiet: the guest is the table's captain and can begin at once.
        if (opening) SeatPresence.Clock = new Later();
        string baseUrl = h.Http.BaseAddress!.GetLeftPart(UriPartial.Authority);
        JsonFiles.Write(statePath, new { baseUrl, campaignId = id, accessToken = guest.AccessToken, roomNumber = number, password, hostToken = owner.AccessToken, secondToken = other.AccessToken,
            players = new[] { "milo", "nora", "newcomer" }, playerPassword = "player-fixture-password", dataPath = h.Root,
            processId = Environment.ProcessId, fixture = "play-real-pi-fake-model" });
        Console.WriteLine("Play fixture ready: " + baseUrl + "/play/ (guest seat in the state file; fake model, no paid provider).");
        while (!File.Exists(statePath + ".stop"))
        {
            JsonFiles.Write(statePath + ".stats", new { dice = dice.Count, modelCalls = model.Calls, paidProviderCalls = 0 });
            await Task.Delay(500);
        }
    }
    private const string Coil = "他顺手捡起一卷湿缆绳挎在肩上";
    // The packs as the clerk is shown them say who is who.
    private static string? Milo(string asked) => System.Text.RegularExpressions.Regex.Match(asked, "\"actorId\":\"([^\"]+)\",\"name\":\"米洛\"") is { Success: true } found ? found.Groups[1].Value : null;
    private sealed class Later : TimeProvider { public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + SeatPresence.Window + TimeSpan.FromSeconds(1); }
    private static async Task<HttpResponseMessage> Ok(Task<HttpResponseMessage> request)
    {
        var response = await request;
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException((int)response.StatusCode + " " + await response.Content.ReadAsStringAsync());
        return response;
    }
}
