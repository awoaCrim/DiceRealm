using System.Net.Http.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

// The combat host tells a turn once it has passed, beside whatever the players do next.
internal static class CombatFlow
{
    // Close with one story record; null when the request is not a narration call.
    internal static HarnessModelReply? Narration(HarnessModelRequest request)
    {
        if (!HarnessExecutionProtocolTests.Frame(request).GetProperty("agent").TryGetProperty("narration", out var narration)) return null;
        if (narration.GetProperty("pending").GetBoolean())
        {
            // What a passage has to tell is asked for once (tell.deeds): neither the raw records nor the battle's log go along with it.
            Check.True(!narration.TryGetProperty("records", out _), "the records again");
            Check.True(request.Messages.Where(m => m.Role == "user").All(m => !m.Content.Contains("\"combatLog\"", StringComparison.Ordinal)), "the log again");
        }
        return narration.GetProperty("pending").GetBoolean() ? Tool("world_record", new NarrativeHarnessArgs("战斗结束，继续探索。")) : null;
    }

    // A scripted model whose script index and Scripted count skip narration calls.
    internal static Model Script(Func<int, HarnessModelRequest, HarnessModelReply> script)
    {
        int narrated = 0;
        return new Model((i, request) =>
        {
            if (Narration(request) is { } reply) { Interlocked.Increment(ref narrated); return reply; }
            return script(i - Volatile.Read(ref narrated), request);
        }) { Narrated = () => Volatile.Read(ref narrated) };
    }

    internal static async Task<CombatAgentSession?> CurrentOrNull(Host h, CreatedCampaign owner) => await h.App.Services.GetRequiredService<CampaignStore>()
        .Access(owner.Snapshot.Id, owner.AccessToken, false, c => Task.FromResult(CombatAgentSessions.Current(c)));
    internal static async Task<CombatAgentSession> Current(Host h, CreatedCampaign owner) => (await CurrentOrNull(h, owner))!;

    // The nth turn told in this fight, settled.
    internal static async Task<HarnessRunView> Telling(Host h, CreatedCampaign owner, int nth = 1, CreatedCampaign? guest = null)
    {
        for (int i = 0; i < 400; i++)
        {
            if ((await Current(h, owner)).Inputs.Where(x => x.Command is not null).ElementAtOrDefault(nth - 1) is { } told)
            {
                var asked = h.Http.DefaultRequestHeaders.Authorization;
                h.Http.DefaultRequestHeaders.Authorization = new("Bearer", (guest is not null && told.ActorId == guest.Snapshot.Party!.SelfActorId ? guest : owner).AccessToken);
                try { return await Settled(h, owner.Snapshot.Id, told.RunId, 3000); }
                finally { h.Http.DefaultRequestHeaders.Authorization = asked; }
            }
            await Task.Delay(25);
        }
        throw new Exception("The turn was not told");
    }

    // Waits until the newest combat input run has settled.
    internal static async Task Narrated(Host h, CreatedCampaign owner)
    {
        for (int i = 0; i < 400; i++)
        {
            if (await CurrentOrNull(h, owner) is not { } session) return;
            var last = session.Inputs.Last();
            var response = await h.Http.GetAsync($"/api/v1/campaigns/{owner.Snapshot.Id}/harness/runs/{last.RunId}");
            var run = response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<HarnessRunView>() : null;
            if (run is null || run.Status is not ("running" or "cancelling")) return;
            await Task.Delay(25);
        }
        throw new Exception("Narration did not settle");
    }

    // Answers the pending initiative roll, then disengages, moves to the edge and retreats.
    internal static async Task EndBattle(Host h, CreatedCampaign owner)
    {
        string id = owner.Snapshot.Id;
        var s = (await h.Get(id))!;
        s = (await Post<ActionResponse>(h, id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"))).Snapshot;
        string childId = (await Current(h, owner)).Inputs.Last().RunId;
        var childResponse = await h.Http.GetAsync($"/api/v1/campaigns/{id}/harness/runs/{childId}");
        var child = childResponse.IsSuccessStatusCode ? await childResponse.Content.ReadFromJsonAsync<HarnessRunView>() : null;
        if (child?.Status == "waiting") await Post<HarnessRunView>(h, id, $"harness/runs/{childId}/resume", new HarnessResumeRequest(Id(), s.Version));
        else await Settled(h, id, (await Start(h, (await h.Get(id))!, "继续应对当前战斗。")).Id, 3000);
        await Narrated(h, owner);
        s = (await h.Act((await h.Get(id))!, "combat.disengage")).Snapshot; await Narrated(h, owner);
        s = (await h.Act((await h.Get(id))!, "combat.move", "0," + s.Combat!.Units.Single(u => u.Id == "player").Y)).Snapshot; await Narrated(h, owner);
        await h.Act((await h.Get(id))!, "combat.retreat"); await Narrated(h, owner);
        var fled = (await h.Get(id))!;
        Check.Equal("retreated", fled.Combat!.Status);
        // The survivors are still there: the party can take the fight up again.
        Check.True(await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, false, c => Task.FromResult(Adventure.Choices(c).Any(a => a.Kind == "combat.start"))));
    }
}
