using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

internal static class ActionInformationTests
{
    private sealed class Dice:IDice { public int Calls;public int Roll(int sides){Calls++;return 1;} }
    public static Task BoardAndResources()
    {
        var c=TestContent.Campaign("causeway");c.Character=CharacterEngine.Create("Caster",CharacterEngine.Wizard);
        var dice=new Dice();
        ActionChoice[] Read()
        {
            var before=JsonSerializer.Serialize(c);int calls=dice.Calls;var allowed=Adventure.Choices(c);var result=ActionInformation.Build(c,allowed);
            Check.Equal(before,JsonSerializer.Serialize(c));Check.Equal(calls,dice.Calls);
            Check.Equal(result.Length,result.Select(a=>(a.Kind,a.Target)).Distinct().Count());
            foreach(var a in result)
                Check.True(a.Details is not null&&!string.IsNullOrWhiteSpace(a.Details.TargetLabel)&&!string.IsNullOrWhiteSpace(a.Details.Cost)&&(a.Kind=="travel"||!string.IsNullOrWhiteSpace(a.Details.Range))&&a.Details.UnavailableReason=="");
            return result;
        }
        Check.True(!Read().Any(a => PartyRest.IsInitiation(a.Kind)));
        c.SceneId="harbor";c.Character=c.Character with {NextLongRestAtSeconds=500};
        Check.True(!Read().Any(a => PartyRest.IsInitiation(a.Kind)));
        Check.True(PartyRest.View(c).Options.Single(a => a.Kind == "long").Reason.Contains("约 9 分钟"));
        c.Archived=true;Check.Equal(0,ActionInformation.Build(c,[]).Length);
        return Task.CompletedTask;
    }
    public static async Task HttpContract()
    {
        await using var host=await Host.Start();
        var response=await host.Seed(Fixture.Campaign, TestContent.CreateRequest("Action details","Arden"));
        Check.Equal(HttpStatusCode.Created,response.StatusCode);var created=(await response.Content.ReadFromJsonAsync<CreatedCampaign>())!;
        var s=created.Snapshot;Check.True(s.ActionOptions is {Length:>0});
        Check.True(s.AvailableActions.All(a=>a.Details is not null&&a.Details.UnavailableReason==""));
        Check.Equal(s.AvailableActions.Length,s.ActionOptions!.Length);
        host.Http.DefaultRequestHeaders.Authorization=new("Bearer",created.AccessToken);
        Check.True(!s.ActionOptions!.Any(a=>PartyRest.IsInitiation(a.Kind)));
        var rejected=await host.Send(s.Id,new(Guid.NewGuid().ToString(),s.Version,"rest.short",""));Check.Equal(HttpStatusCode.Conflict,rejected.StatusCode);
        var after=(await host.Http.GetFromJsonAsync<CampaignSnapshot>($"/api/v1/campaigns/{s.Id}"))!;Check.Equal(s.Version,after.Version);
        var observe=(await host.Act(after,"observe")).Snapshot;
        Check.True(observe.AvailableActions.All(a=>a.Details is not null));Check.Equal(s.Version+1,observe.Version);
    }
}
