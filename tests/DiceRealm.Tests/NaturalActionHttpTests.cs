using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class NaturalActionHttpTests
{
    private static string Select(HarnessModelRequest request, string category, string text)
    {
        using var body = JsonDocument.Parse(request.Messages.Last(m => m.Name == "context_read").Content);
        return body.RootElement.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
            .First(c => c.GetProperty("category").GetString() == category && c.GetProperty("label").GetString()!.Contains(RuleNames.Text(text)))
            .GetProperty("id").GetString()!;
    }
    private static void Auth(Host h, string token) => h.Http.DefaultRequestHeaders.Authorization = new("Bearer", token);
    public static async Task RealPiHealsOnceAndReplays()
    {
        var dice = new SequenceDice(4); var model = new Model((n, r) => n switch
        {
            1 => Tool("context_read"),
            2 => Tool("actions_propose", new { candidateId = Select(r, "effect", "Second Wind") }),
            3 => Text("已经完成回气，体力有所恢复。"),
            _ => throw new Exception("Unexpected model call " + n)
        });
        var configure = Configure(model, extra: b =>
        {
            b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>();
        });
        var h = await Host.Start(dice: dice, configure: configure);
        try
        {
            var owner = await Create(h); var guest = await HarnessBoundaryTests.Guest(h, owner);
            Auth(h, owner.AccessToken); string id = owner.Snapshot.Id;
            var s = (await h.Get(id))!;
            s = (await Post<ActionResponse>(h, id, "characters/adjust", new AdjustCharacterRequest(Id(), s.Version, "player", "隔离治疗验证", "夹具",
                [new("hp", "", 1)]))).Snapshot;
            var initial = s; var input = new HarnessInputRequest(Id(), s.Version, "回气 Second Wind，治疗我自己");
            var run = await Post<HarnessRunView>(h, id, "harness/runs", input); run = await Settled(h, id, run.Id, 3000);
            // Named by the player, the feature is used: no second question, one die, one use, six seconds.
            Check.True(run.Status == "completed", run.Status + "/" + run.Error); Check.Equal(3, model.Calls); Check.Equal(1, dice.Count);
            s = (await h.Get(id))!; Check.True(s.PendingIntent is null); Check.Equal(6, s.Character.Required().HitPoints); Check.Equal(1, CharacterEngine.Value(s.Character.Required(), "Second Wind"));
            Check.Equal(6L, s.ElapsedSeconds); Check.Equal(0, s.PendingRulings.Length);
            Check.Equal(HarnessJson.Serialize(initial.Party!.Members.Single(m => m.Id != "player").Character),
                HarnessJson.Serialize(s.Party!.Members.Single(m => m.Id != "player").Character));
            var page = (await h.Http.GetFromJsonAsync<ActivityPage>($"/api/v1/campaigns/{id}/activity"))!;
            var entry = page.Entries.Single(e => e.Origin?.Input == input.Text);
            Check.True(entry.Steps!.Any(step => step.Result.Kind == "character.execute" && step.Origin!.Changes.Any(x => x.Operation == "hp" && x.Before == "1" && x.After == "6")));
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: configure); Auth(h, owner.AccessToken);
            Check.True((await Post<HarnessRunView>(h, id, "harness/runs", input)).Replayed);
            Check.Equal(1, dice.Count); Check.Equal(3, model.Calls); Check.Equal(6, (await h.Get(id))!.Character.Required().HitPoints);
            Console.WriteLine("NATURAL real Pi/MCP: source effect said -> healed once -> restart -> replay; 3 fake calls, 0 real calls.");
        }
        finally { await h.DisposeAsync(); }
    }
    // A spell with a skill to pick is one line with the skills under it, and choosing one of them casts it.
    public static async Task ASkillIsPickedUnderOneLine()
    {
        string line = "";
        var model = new Model((n, r) =>
        {
            if (n == 1) return Tool("context_read");
            if (n > 2) return Text("掌心微光一闪，落在自己肩上。");
            using var body = JsonDocument.Parse(r.Messages.Last(m => m.Name == "context_read").Content);
            var guide = body.RootElement.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray().First(c => c.TryGetProperty("choices", out _));
            line = guide.GetRawText();
            return Tool("actions_propose", new { candidateId = guide.GetProperty("choices").GetProperty(RuleNames.Label("Perception")).GetString() });
        });
        var h = await Host.Start(dice: new SequenceDice(), configure: Configure(model, extra: b =>
        {
            b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>();
        }));
        try
        {
            var owner = await Create(h); Auth(h, owner.AccessToken); string id = owner.Snapshot.Id;
            await h.App.Services.GetRequiredService<CampaignStore>().Access(id, owner.AccessToken, true, c =>
            {
                c.Character = SpellCardTests.Caster("cleric", [], ["guidance"]); return Task.FromResult(0);
            });
            var s = (await h.Get(id))!;
            var run = await Settled(h, id, (await Post<HarnessRunView>(h, id, "harness/runs", new HarnessInputRequest(Id(), s.Version, "我给自己念神导术，留神听动静"))).Id, 3000);
            Check.True(run.Status == "completed", run.Status + "/" + run.Error + " " + line);
            Check.True((await h.Get(id))!.Character!.Effects!.Single(e => e.Id == "guidance").Hold!.Mods is { GuideSkill: "Perception" }, line);
        }
        finally { await h.DisposeAsync(); }
    }
    public static async Task StoryConsequenceIsConfirmed()
    {
        var model = new Model((_, _) => throw new Exception("No model expected")); var dice = new SequenceDice();
        var h = await Host.Start(dice: dice, configure: Configure(model));
        try
        {
            var owner = await Create(h); string id = owner.Snapshot.Id; var store = h.App.Services.GetRequiredService<CampaignStore>();
            var game = h.App.Services.GetRequiredService<GameService>();
            var profile = new HarnessProfile(Preset, HarnessJson.ProfileHash(Preset, []), []);
            async Task<HarnessToolOutcome> Call(string run, int version, string name, object arguments, string[]? offered = null) =>
                await game.HarnessTool(id, owner.AccessToken, "player", run, "回气并治疗自身", version, Id(), Id(), new(name, HarnessJson.Element(arguments), Id()), offered ?? [],
                    CancellationToken.None, profile, contextAlreadyRead: true);
            var state = (await h.Get(id))!;
            state = (await Post<ActionResponse>(h, id, "characters/adjust", new AdjustCharacterRequest(Id(), state.Version, "player", "隔离验证", "夹具", [new("hp", "", 1)]))).Snapshot;
            // A fixture creates the already-settled exact root; only the public confirmation commits effects.
            string rootId = Id();
            await store.Access(id, owner.AccessToken, true, c =>
            {
                var fixture = NaturalActionTests.StoryFixture(); c.Adventure = fixture.Adventure;
                c.Version++; c.Events.Add(new(Id(), c.Version, "fixture", "隔离检定结果", "", "fixture", DateTimeOffset.UtcNow, null));
                c.PendingIntents.Add(new() { Id = rootId, ActorId = "player", RootSequence = c.Version, Text = "核对线索", Published = true, Status = "completed" });
                c.PendingRulings.Add(fixture.PendingRulings[0] with { Id = Id(), OriginSequence = c.Version });
                return Task.FromResult(true);
            });
            state = (await h.Get(id))!;
            var readStory = await Call(rootId, state.Version, "context_read", new { });
            using var storyBody = JsonDocument.Parse(readStory.Reply.Content);
            string storyOption = storyBody.RootElement.GetProperty("context").GetProperty("intent").GetProperty("candidates").EnumerateArray()
                .Single(c => c.GetProperty("category").GetString() == "story").GetProperty("id").GetString()!;
            await Call(rootId, state.Version, "actions_propose", new { candidateId = storyOption }, readStory.OfferedIds);
            state = (await h.Get(id))!; Check.True(!state.Character.Required().Inventory.Any(i => i.Id == "medal")); Check.Equal(0, dice.Count);
            var confirmation = new IntentResponseRequest(Id(), state.Version, rootId, "choose", state.PendingIntent!.Options.Single().Id);
            var applied = await Post<ActionResponse>(h, id, "intents/respond", confirmation);
            Check.Equal("story.verified", applied.Resolution.Kind); Check.Equal(1, applied.Snapshot.Character.Required().Inventory.Single(i => i.Id == "medal").Quantity);
            Check.Equal(0, dice.Count); Check.True(applied.Snapshot.PendingRulings.Single().Story is not null);
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, dice: dice, configure: Configure(model)); Auth(h, owner.AccessToken);
            Check.True((await Post<ActionResponse>(h, id, "intents/respond", confirmation)).Replayed);
            Check.Equal(1, (await h.Get(id))!.Character.Required().Inventory.Single(i => i.Id == "medal").Quantity); Check.Equal(0, dice.Count); Check.Equal(0, model.Calls);
        }
        finally { await h.DisposeAsync(); }
    }
}
