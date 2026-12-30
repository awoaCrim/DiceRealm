using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Application;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class StandardMissileHttpTests
{
    private static void Auth(Host h, string token) => h.Http.DefaultRequestHeaders.Authorization = new("Bearer", token);
    private static async Task<CampaignSnapshot> Confirm(Host h, CampaignSnapshot s) =>
        (await Post<ActionResponse>(h, s.Id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"))).Snapshot;
    public static async Task AllocationsAndForeignShieldRestartExactlyOnce()
    {
        var dice = new SequenceDice(20, 19, 1, 3); var h = await Host.Start(dice: dice);
        try
        {
            var build = StandardSpellTests.Wizard(false).Build!;
            var created = await h.Seed(Fixture.Campaign, new CreateCampaignRequest("飞弹隔离验收", build.Identity.Name,
                Adventure: StandardCombatTests.Document() with { StartSceneId = "harbor" }, Prompts: TestContent.Prompts, StartImmediately: true, Build: build));
            Check.Equal(HttpStatusCode.Created, created.StatusCode); var owner = (await created.Content.ReadFromJsonAsync<CreatedCampaign>())!;
            string id = owner.Snapshot.Id; Auth(h, owner.AccessToken); var s = (await h.Get(id))!;
            var guest = await h.Guest(owner, StandardSpellTests.Wizard().Build!); string guestId = guest.Snapshot.Party!.SelfActorId;
            Auth(h, owner.AccessToken); s = (await h.Get(id))!; s = (await h.Act(s, "talk")).Snapshot; s = (await h.Act(s, "travel", "causeway")).Snapshot;
            s = (await h.Act(s, "combat.start")).Snapshot; s = await Confirm(h, s);
            Auth(h, guest.AccessToken); s = (await h.Get(id))!; s = await Confirm(h, s); Check.Equal(3, dice.Count);
            Auth(h, owner.AccessToken); s = (await h.Get(id))!; var spell = s.AvailableActions.First(a => a.Label.StartsWith("Magic Missile /", StringComparison.Ordinal));
            s = (await h.Act(s, spell.Kind, spell.Target)).Snapshot;
            Check.True(s.PendingRoll is null); Check.Equal("missile-allocation", s.Combat!.Standard!.Wait!.Kind);
            Check.Equal(2, CharacterEngine.Value(s.Character.Required(), "Spell Slots (1st)")); Check.Equal(3, dice.Count);
            s = (await h.Act(s, "combat.missile_allocate", "one/guardian")).Snapshot;
            s = (await h.Act(s, "combat.missile_allocate", "all/" + guestId)).Snapshot;
            Auth(h, guest.AccessToken); s = (await h.Get(id))!;
            Check.Equal(HttpStatusCode.Conflict, (await h.Send(id, new ActionRequest(Id(), s.Version, "combat.missile_cast"))).StatusCode);
            Auth(h, owner.AccessToken); s = (await h.Get(id))!; var cast = new ActionRequest(Id(), s.Version, "combat.missile_cast");
            s = (await (await h.Send(id, cast)).Content.ReadFromJsonAsync<ActionResponse>())!.Snapshot;
            // The volley is let go with the click that confirms the plan: nothing more to roll by hand.
            Check.True(s.PendingRoll is null); string root = h.Root; Check.Equal(3, dice.Count); Check.Equal(1, CharacterEngine.Value(s.Character.Required(), "Spell Slots (1st)"));
            Check.Equal("reaction", s.Combat!.Standard!.Wait!.Kind); Check.Equal(guestId, s.Combat.Standard.Wait.ActorId);
            Check.Equal(50, s.Combat.Units.Single(u => u.Id == "guardian").HitPoints);
            Auth(h, guest.AccessToken); s = (await h.Get(id))!; int hp = s.Character.Required().HitPoints;
            spell = s.AvailableActions.First(a => a.Kind == "combat.react" && a.Label.Split('（')[0] == "Shield");
            // Shield rolls none of the caster's dice, so choosing it casts it: no roll consent in between.
            var shield = new ActionRequest(Id(), s.Version, spell.Kind, spell.Target);
            await h.DisposeAsync(); h = await Host.Start(root, dice: dice); Auth(h, owner.AccessToken);
            Check.True(!(await h.Send(id, shield)).IsSuccessStatusCode);
            Auth(h, guest.AccessToken);
            var requests = new[] { shield, shield with { RequestId = Id() } };
            var raced = await Task.WhenAll(requests.Select(r => h.Send(id, r)));
            Check.Equal(1, raced.Count(r => r.IsSuccessStatusCode)); Check.Equal(1, raced.Count(r => r.StatusCode == HttpStatusCode.Conflict));
            int winner = Array.FindIndex(raced, r => r.IsSuccessStatusCode); var response = (await raced[winner].Content.ReadFromJsonAsync<ActionResponse>())!; s = response.Snapshot;
            Check.Equal(4, dice.Count); Check.Equal(hp, s.Character.Required().HitPoints);
            // The guest reads how hurt it looks, the host's seat its hit points.
            Check.True(s.Combat!.Units.Single(u => u.Id == "guardian") is { HitPoints: 0, ArmorClass: 0, Wound: "hurt" });
            Auth(h, owner.AccessToken); Check.Equal(46, (await h.Get(id))!.Combat!.Units.Single(u => u.Id == "guardian").HitPoints); Auth(h, guest.AccessToken);
            Check.Equal(2, s.Combat.Log.Count(e => e.Kind == "missile_blocked")); Check.Equal(1, s.Combat.Log.Count(e => e.Kind == "missile_damage"));
            Check.Equal(1, CharacterEngine.Value(s.Character, "Spell Slots (1st)")); Check.True(s.Combat.Standard!.Wait is null);
            await h.DisposeAsync(); h = await Host.Start(root, dice: dice); Auth(h, guest.AccessToken);
            var replay = (await (await h.Send(id, requests[winner])).Content.ReadFromJsonAsync<ActionResponse>())!; Check.True(replay.Replayed);
            Check.Equal(HarnessJson.Serialize(response.Resolution), HarnessJson.Serialize(replay.Resolution));
            Auth(h, owner.AccessToken); Check.True((await (await h.Send(id, cast)).Content.ReadFromJsonAsync<ActionResponse>())!.Replayed); Check.Equal(4, dice.Count);
        }
        finally { await h.DisposeAsync(); }
    }
}
