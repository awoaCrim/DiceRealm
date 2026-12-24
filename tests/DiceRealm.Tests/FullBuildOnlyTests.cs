using System.Net;
using System.Net.Http.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Application;
using DiceRealm.Server.Infrastructure;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace DiceRealm.Tests;

internal static class FullBuildOnlyTests
{
    public static async Task AllCreationRoutesRequireBuild()
    {
        var model = new HarnessTests.Model((_, _) => throw new Exception("Creation may not call a model"));
        await using var h = await Host.Start(configure: HarnessTests.Configure(model));
        var build = FullCreationTests.Named("Ada");
        object Harness(CharacterBuild? b, CharacterCreationChoices? old) => new CreateHarnessCampaignRequest("New", "Ada", TestContent.Document, HarnessTests.Preset, Creation: old, Build: b);
        object Business(CharacterBuild? b, CharacterCreationChoices? old) => new CreateCampaignFromContentRequest("New", "Ada", TestContent.Document, "User-authored prompt", [], Creation: old, Build: b);
        foreach (var (kind, make) in new (Fixture, Func<CharacterBuild?, CharacterCreationChoices?, object>)[]
            { (Fixture.Harness, Harness), (Fixture.Content, Business) })
        {
            foreach (var body in new[] { make(null, null), make(null, CharacterCreation.Catalog().Templates[0].Defaults), make(new(), null), make(build, CharacterCreation.Catalog().Templates[0].Defaults) })
            {
                var before = Directory.GetFiles(h.Root, "*", SearchOption.AllDirectories).Order().ToArray();
                Check.Equal(HttpStatusCode.BadRequest, (await h.Seed(kind, body)).StatusCode);
                Check.True(before.SequenceEqual(Directory.GetFiles(h.Root, "*", SearchOption.AllDirectories).Order()));
            }
            var response = await h.Seed(kind, make(build, null));
            Check.Equal(HttpStatusCode.Created, response.StatusCode);
            Check.True((await response.Content.ReadFromJsonAsync<CreatedCampaign>())!.Snapshot.Character.Required().Build is not null);
        }
        Check.Equal(0, model.Calls);
    }

    private static string Id() => Guid.NewGuid().ToString();
    private static Task<string> State(Host h, string id, string token) =>
        h.App.Services.GetRequiredService<CampaignStore>().Access(id, token, false, c => Task.FromResult(JsonSerializer.Serialize(c, JsonFiles.Options)));
    public static async Task JoinAndReplacementAreAtomic()
    {
        await using var h = await Host.Start(); var owner = await h.Create(); string id = owner.Snapshot.Id;
        string room = await h.OpenRoom(owner.AccessToken, id), player = h.Player("guest");
        var request = new JoinRoomRequest(room, Host.RoomPassword, Id(), null);
        string before = await State(h, id, owner.AccessToken);
        foreach (var rejected in new[] { request, request with { Build = new() } })
        {
            Check.Equal(HttpStatusCode.BadRequest, (await h.JoinRoom(player, rejected)).StatusCode);
            Check.Equal(before, await State(h, id, owner.AccessToken));
        }
        request = request with { Build = FullCreationTests.Named("Guest") };
        var guest = await Host.Joined(player, await h.JoinRoom(player, request));
        string actor = guest.Snapshot.Party!.SelfActorId;
        Check.Equal("approved", guest.Snapshot.Party.Members.Single(m => m.Id == actor).Review!.Status);
        before = await State(h, id, owner.AccessToken);
        Check.Equal(HttpStatusCode.OK, (await h.JoinRoom(player, request)).StatusCode);
        Check.Equal(before, await State(h, id, owner.AccessToken));
    }

    public static async Task CreationRequiresCompleteBuild()
    {
        await using var host = await Host.Start();
        var draft = new CreateCampaignRequest("Full build only", "Ada");
        var valid = FullCreationTests.Complete() with { Identity = new() { Name = "Ada" } };
        var cases = new[]
        {
            draft,
            draft with { TemplateId = CharacterEngine.Wizard },
            draft with { Creation = CharacterCreation.Catalog().Templates[0].Defaults },
            draft with { Build = new() { Identity = new() { Name = "Ada" } } },
            draft with { Build = valid, Creation = CharacterCreation.Catalog().Templates[0].Defaults },
            draft with { Build = valid, TemplateId = CharacterEngine.Wizard },
            draft with { Build = valid, CharacterName = "Someone else" }
        };
        foreach (var request in cases)
        {
            var before = Directory.GetFiles(host.Root, "*", SearchOption.AllDirectories).Order().ToArray();
            var response = await host.Seed(Fixture.Campaign, request);
            Check.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Check.True(before.SequenceEqual(Directory.GetFiles(host.Root, "*", SearchOption.AllDirectories).Order()), "Rejected creation wrote files");
        }
        var accepted = await host.Seed(Fixture.Campaign, draft with { Build = valid });
        Check.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var result = (await accepted.Content.ReadFromJsonAsync<CreatedCampaign>())!;
        Check.True(result.Snapshot.Character.Required().Build is not null);
        Check.Equal("host_creation", result.Snapshot.Party!.Members[0].Review!.Source);
        Check.Equal(HttpStatusCode.Gone, (await host.Http.GetAsync("/api/v1/character-creation")).StatusCode);
        Check.Equal(HttpStatusCode.Gone, (await host.Http.PostAsJsonAsync("/api/v1/character-creation/preview", new { })).StatusCode);
    }
}
