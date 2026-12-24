using System.Net;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Tests;

internal static class PartyTests
{
    private static void Auth(Host h, string token) => h.Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    private static async Task<(CreatedCampaign Guest, (string Player, JoinRoomRequest Request) Join)> Add(Host h, CreatedCampaign owner, string template = CharacterEngine.Wizard)
    {
        var guest = await h.Guest(owner, FullCreationTests.Named("Lyra", template));
        Auth(h, guest.AccessToken);
        return (guest, h.LastJoin);
    }
    public static async Task CapabilitiesAndReplay()
    {
        var h = await Host.Start();
        var owner = await h.Create(); var id = owner.Snapshot.Id;
        var (guest, join) = await Add(h, owner);
        var s = guest.Snapshot;
        Check.Equal(2, s.Party!.Members.Length); Check.True(!s.Party.IsHost); Check.Equal("Wizard", s.Character.Required().ClassName);
        Check.True(s.Character.Required().Id != owner.Snapshot.Character.Required().Id);
        // A guest may look around; what the script has waiting here is the host's to know.
        Check.True(s.AvailableActions.Any(a => a.Kind == "observe") && s.AvailableActions.All(a => !ContentRuntime.IsContentKind(a.Kind)));
        var body = JsonSerializer.Serialize(s); Check.True(!body.Contains("TokenHash") && !body.Contains(guest.AccessToken));
        Check.Equal(s.Version, (await h.Rejoin(join)).Snapshot.Version);
        Check.Equal(HttpStatusCode.Conflict, (await h.JoinRoom(join.Player, join.Request with { RequestId = Guid.NewGuid().ToString() })).StatusCode);
        Check.Equal(HttpStatusCode.Conflict, (await h.Send(id, new(Guid.NewGuid().ToString(), s.Version, "travel", "unknown"))).StatusCode);
        Check.Equal(HttpStatusCode.Forbidden, (await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/rulings/resolve",
            new ResolveRulingRequest(Guid.NewGuid().ToString(), s.Version, "anything", "narrative", "reason", "DM"))).StatusCode);
        // Same request UUID in two independent seats never replays the other character's receipt.
        var requestId = Guid.NewGuid().ToString();
        var armor = (await h.Http.GetFromJsonAsync<CharacterSheetView>($"/api/v1/campaigns/{id}/character/sheet"))!.Effects!.Single(e => e.Label.StartsWith("Mage Armor / Lyra", StringComparison.Ordinal));
        var req = new CharacterPlayRequest(requestId, s.Version, "execute", armor.Key);
        var cast = (await (await h.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/character/commands", req)).Content.ReadFromJsonAsync<ActionResponse>())!;
        Check.Equal(14, cast.Snapshot.Character.Required().ArmorClass);
        Auth(h, owner.AccessToken); var hostView = (await h.Get(id))!;
        Check.Equal(16, hostView.Character.Required().ArmorClass); Check.Equal(12, hostView.Character.Required().HitPoints);
        var observe = await h.Send(id, new(requestId, hostView.Version, "observe")); Check.Equal(HttpStatusCode.OK, observe.StatusCode);
        Check.True(!(await observe.Content.ReadFromJsonAsync<ActionResponse>())!.Replayed);
        var root = h.Root; await h.DisposeAsync();
        await using var restarted = await Host.Start(root);
        Auth(restarted, guest.AccessToken);
        var after = (await (await restarted.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/character/commands", req)).Content.ReadFromJsonAsync<ActionResponse>())!;
        Check.True(after.Replayed); Check.Equal(14, after.Snapshot.Character.Required().ArmorClass); Check.Equal(1, CharacterEngine.Value(after.Snapshot.Character.Required(), "Spell Slots (1st)"));
        var persisted = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root, "campaigns", id + ".sqlite")));
        foreach (var secret in new[] { owner.AccessToken, guest.AccessToken }) Check.True(!persisted.Contains(secret));
        Auth(restarted, owner.AccessToken); s = (await restarted.Get(id))!;
        var revoke = new RevokeSeatRequest(Guid.NewGuid().ToString(), s.Version, guest.Snapshot.Party!.SelfActorId);
        Check.Equal(HttpStatusCode.OK, (await restarted.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/seats/revoke", revoke)).StatusCode);
        Auth(restarted, guest.AccessToken);
        Check.Equal(HttpStatusCode.Forbidden, (await restarted.Http.GetAsync($"/api/v1/campaigns/{id}")).StatusCode);
        Check.Equal(HttpStatusCode.Unauthorized, (await restarted.JoinRoom(join.Player, join.Request)).StatusCode);
    }
    private static Campaign Party()
    {
        var c = TestContent.Campaign("causeway", "Party");
        c.Character = CharacterEngine.Create("Arden", CharacterEngine.Fighter);
        c.PartyMembers.Add(new() { Id = "wizard-seat", TokenHash = "test2", Character = CharacterEngine.Create("Lyra", CharacterEngine.Wizard) }); return c;
    }
}
