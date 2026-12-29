using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class HarnessHistoryTests
{
    private static PendingIntent Intent(string actor, int sequence, string text, bool privateRoot = false) => new()
    {
        Id = Id(), ActorId = actor, RootSequence = sequence, Version = sequence + 1, Text = text,
        Source = "harness", Published = true, PrivateRoot = privateRoot, Status = "completed",
        Result = new("narrated", "adventure.narrate", "已记录", null, []), NarrativeSource = "harness"
    };
    private static GameEvent Event(PendingIntent intent, int sequence, string narrative, PrivateStoryMessage[]? privateMessages = null) =>
        new(Id(), sequence, "adventure.narrate", "已记录", narrative, "harness", DateTimeOffset.UtcNow,
            intent.Result! with { IntentId = intent.Id }, intent.ActorId, PrivateMessages: privateMessages);
    private static T Body<T>(JsonElement value)
    {
        var body = System.Text.Json.Nodes.JsonNode.Parse(value.GetRawText())!.AsObject();
        body.Remove("protocol");
        return HarnessJson.Read<T>(HarnessJson.Element(body));
    }
    private static void Error(string code, Action action)
    {
        try { action(); throw new Exception("Expected " + code); }
        catch (GameException ex) { Check.Equal(code, ex.Code); }
    }

    // Forty gold paid twice is two payments; each thing is told where it happened, the words before what came of them.
    public static Task EachOccurrenceHasItsOwnRefPlaceAndTurn()
    {
        var c = TestContent.Campaign("harbor", "两次付款"); c.Version = 40; string owner = c.ActingActorId;
        var stay = Intent(owner, 10, "我去旅馆，付钱住一晚。"); stay.Version = 13; stay.Clarifications.Add(new("", "就住一晚。"));
        stay.Continuity = [new("promise", "付了钱住了一夜。")]; stay.Narrative = "他们住下了。";
        c.PendingIntents.Add(stay);
        GameEvent Settled(int sequence, string kind, string summary, string[] changes, string began = "harbor") => new(Id(), sequence, kind, summary, "", "system", DateTimeOffset.UtcNow,
            new("resolved", kind, summary, null, changes, IntentId: sequence < 10 ? "" : stay.Id), owner, Origin: new("", "", "", "", "甲", began, "", []));
        var events = new[] { Settled(2, "travel", "到了港口。", ["scene:harbor"]), Settled(5, "party.pay", "甲 付出 40 金币。", []), Settled(10, "travel", "到了旅馆。", ["scene:inn"]),
            Settled(11, "party.pay", "甲 付出 40 金币。", []), Settled(12, "story.advance", "剧情有了进展。", []), Event(stay, 13, "他们住下了。") };
        var sources = HarnessHistorySources.Capture(c, events);
        var paid = sources.Where(s => s.Text == "甲 付出 40 金币。").ToArray();
        Check.Equal(2, paid.Length); Check.True(HarnessHistorySources.Ref(paid[0].Source) != HarnessHistorySources.Ref(paid[1].Source));
        Check.Equal("harbor", paid[0].SceneId); Check.Equal("inn", paid[1].SceneId);
        Check.Equal("harbor", sources.Single(s => s.Kind == "player_input").SceneId); Check.Equal("inn", sources.Single(s => s.Kind == "narration").SceneId);
        // What the player answered is part of what they said, before everyone; the note of what was settled is not told again.
        var told = HarnessProviderContext.Lean(sources).Where(s => s.Source.Sequence >= 10 && s.Text != "已记录").ToArray();
        Check.Equal("player_input,player_answer,settled_result,settled_result,narration", string.Join(",", told.Select(s => s.Kind)));
        Check.True(told.All(s => s.Audience == "public"));
        // Of a fight the reader gets the blows and where a walk led, not each square and turn mark.
        HarnessHistoryFragment Fought(params (string Kind, string Text, int? Feet)[] log) => paid[0] with { Text = string.Join("\n", log.Select(l => l.Text)) + HarnessHistorySources.SettledMarker +
            HarnessJson.Serialize(new { CombatLog = log.Select(l => new CombatEntry(1, 1, l.Kind, "a", l.Text, Feet: l.Feet)) }) };
        Check.Equal("甲移动至(3,2)，走了10尺，紧挨着乙。\n甲攻击乙：未命中。", HarnessProviderContext.Lean([Fought(("turn", "第1轮 · 甲的回合。", null), ("combat.move", "甲移动至(2,2)，消耗5尺，离乙10尺。", 5),
            ("combat.move", "甲移动至(3,2)，消耗5尺，紧挨着乙。", 5), ("attack", "甲攻击乙：未命中。", null), ("combat.end_turn", "结束当前回合。", null))]).Single().Text);
        Check.Equal(1, HarnessProviderContext.Lean([Fought(("combat.end_turn", "结束当前回合。", null), ("turn", "第1轮 · 乙的回合。", null)), paid[1]]).Length);
        // The host reads of an answer until a passage tells what came of it.
        string[] Kinds(HarnessHistoryFragment[] from) => HarnessProviderContext.History(HarnessHistoryContexts.Build(c.Version, owner, new("", "exploration", from, []), "继续", []))["audiences"]!.AsArray()
            .SelectMany(a => a!["raw"]!.AsArray()).Select(f => f!["kind"]!.GetValue<string>()).ToArray();
        Check.True(!Kinds(sources).Contains("player_answer") && Kinds(sources).Contains("player_input")); Check.True(Kinds([.. sources.Where(s => s.Kind != "narration")]).Contains("player_answer"));
        return Task.CompletedTask;
    }
    public static Task SourcePartsClosureAndPublicAudience()
    {
        var c = TestContent.Campaign("harbor", "历史边界"); c.Version = 40;
        string owner = c.ActingActorId, peer = "guest";
        var shared = Intent(peer, 2, "另一位角色说：我可以考虑，但还没有接受。");
        var privateRoot = Intent(peer, 5, "PEER-PRIVATE-INPUT", privateRoot: true);
        var unfinished = Intent(peer, 8, "UNFINISHED-INPUT"); unfinished.Status = "pending";
        var current = Intent(owner, 10, "CURRENT-INPUT");
        var draft = Intent(peer, 12, "UNPUBLISHED-INPUT"); draft.Published = false;
        shared.Continuity = [new("promise", "PEER-PRIVATE-NOTE")];
        var noted = Intent(owner, 14, "保留交涉事项");
        noted.Continuity = [new("promise", "只在修桥后考虑，未答应。"), new("open_question", "对方尚未回答何时回来。")];
        c.PendingIntents.AddRange([shared, privateRoot, unfinished, current, draft, noted]);
        string ours = Id(), theirs = Id(), common = Id();
        var mixed = Event(shared, 3, "商人声称桥边安全；角色并未答应今晚出发。",
            [new(ours, [owner], "仅本人知道的条件。"), new(theirs, [peer], "PEER-PRIVATE-BODY"), new(common, [owner, peer], "两人共同知道，但尚未公开。")]);
        var secret = Event(privateRoot, 5, "", [new(Id(), [peer], "PEER-ROOT-BODY")]);
        var publishedLater = Event(privateRoot, 6, "后来公开说了一句话。");
        var host = Event(shared, 7, "HOST-ONLY") with { HostOnly = true };
        var waiting = Event(unfinished, 9, "UNFINISHED-RESULT");
        var ownCurrent = Event(current, 11, "CURRENT-RESULT");
        var unpublished = Event(draft, 13, "UNPUBLISHED-RESULT");
        var events = new[] { mixed, secret, publishedLater, host, waiting, ownCurrent, unpublished };
        c.AdventureCorrections.Add(new(shared.RootSequence, "更正：桥边尚未确认安全。", "HOST-REASON", owner, DateTimeOffset.UtcNow, 20));
        var sources = HarnessHistorySources.Capture(c, events, current.Id);
        string serialized = HarnessJson.Serialize(sources);
        foreach (string omitted in new[] { "PEER-PRIVATE", "PEER-ROOT", "HOST-ONLY", "HOST-REASON", "UNFINISHED-INPUT", "CURRENT-", "UNPUBLISHED" })
            Check.True(!serialized.Contains(omitted), omitted);
        // What a waiting action has already done before everyone is known to whoever hosts the next one.
        Check.True(sources.Any(s => s.Text.Contains("UNFINISHED-RESULT") && s.Audience == "public"));
        Check.True(sources.Any(s => s.Kind == "player_input" && s.Text == shared.Text && s.Audience == "public"));
        Check.True(sources.Any(s => s.Text == publishedLater.Narrative && s.Audience == "public"));
        Check.True(sources.Any(s => s.Source.Part == "private:" + ours && s.Audience == owner));
        Check.True(sources.Any(s => s.Source.Part == "private:" + common && s.Audience == owner));
        Check.True(sources.All(s => s.Source.Part != "private:" + theirs));
        Check.True(sources.Any(s => s.Text == mixed.Narrative)); // immutable original remains available
        Check.True(sources.Any(s => s.Kind == "published_correction_of_intent:" + shared.Id));
        var source = sources.Single(s => s.Source.Part == "narrative" && s.Source.Id == mixed.Id);
        Check.Equal(source.Text, HarnessHistorySources.Expand(c.Version, sources, new(HarnessHistorySources.Ref(source.Source))).Text);
        Error("harness_memory_unavailable", () => HarnessHistorySources.Expand(c.Version, sources, new(HarnessHistorySources.Ref(source.Source with { Revision = new string('0', 64) }))));
        Error("harness_memory_unavailable", () => HarnessHistorySources.Expand(c.Version, sources,
            new(HarnessHistorySources.Ref(new("event", mixed.Id, mixed.Sequence, "private:" + theirs, PrivateStories.Revision("PEER-PRIVATE-BODY"))))));
        var note = sources.Single(s => s.Kind == "model_reported_promise");
        Check.Equal(owner, note.Audience); Check.Equal(noted.Id, note.Source.Id);
        Check.Equal("只在修桥后考虑，未答应。", HarnessHistorySources.Expand(c.Version, sources, new(HarnessHistorySources.Ref(note.Source))).Text);
        Check.True(sources.Any(s => s.Kind == "model_reported_open_question" && s.Audience == owner));
        var page = HarnessHistorySources.Search(c.Version, null, sources, new("可以考虑"));
        Check.True(page.Entries.Any(s => s.Source.Kind == "intent" && s.Source.Id == shared.Id));
        Check.Equal(0, HarnessHistorySources.Search(c.Version, null, sources, new("PEER-PRIVATE-BODY")).Total);
        var unicode = source with { Text = "甲😀乙", Source = source.Source with { Revision = PrivateStories.Revision("甲😀乙") } };
        Check.Equal("甲", HarnessHistorySources.Expand(c.Version, [unicode], new(HarnessHistorySources.Ref(unicode.Source), Limit: 2)).Text);
        Check.Equal("😀", HarnessHistorySources.Expand(c.Version, [unicode], new(HarnessHistorySources.Ref(unicode.Source), 1, 2)).Text);
        Error("harness_invalid_payload", () => HarnessHistorySources.Expand(c.Version, [unicode], new(HarnessHistorySources.Ref(unicode.Source), 2)));
        return Task.CompletedTask;
    }

    public static Task StoryEligibilityAndExactSettledResults()
    {
        var c = TestContent.Campaign("harbor", "历史用途"); c.Version = 60;
        string owner = c.ActingActorId;
        var admin = new[] { "content.draft", "content.adventure", "content.prompts", "content.initial-adventure",
            "party.invite", "party.join", "party.revoke", "party.revoke_invite", "party.room", "character.review", "character.resubmit" }
            .Select((kind, index) => new GameEvent(Id(), index + 1, kind, "ADMIN-当时等待审核", "", "system", DateTimeOffset.UtcNow,
                new("resolved", kind, "ADMIN-当时等待审核", null, []), owner)).ToArray();
        var arrival = new GameEvent(Id(), 20, "content.activate", "你来到了旧码头。", "", "system", DateTimeOffset.UtcNow,
            new("resolved", "content.activate", "你来到了旧码头。", null, []), owner);
        var check = new DiceCheck("dexterity", "Stealth", [4], 4, 2, 6, 10, false, "normal");
        var result = new GameEvent(Id(), 21, "check", "行动检定已完成", "", "harness", DateTimeOffset.UtcNow,
            new("resolved", "check", "行动检定已完成", check, []), owner);
        var logs = new[] {
            new CombatEntry(1, 1, "move", owner, "PUBLIC-MOVE", null, null),
            new CombatEntry(2, 1, "damage", "known", "OWN-RESULT-19", null, null) { Audience = [owner] },
            new CombatEntry(3, 1, "attack", "secret", "PEER-SECRET", null, null) { Audience = ["peer"] } };
        var combat = new GameEvent(Id(), 22, "combat.attack", "PUBLIC-MOVE\nOWN-RESULT-19\nPEER-SECRET", "", "harness", DateTimeOffset.UtcNow,
            new("resolved", "combat.attack", "PUBLIC-MOVE\nOWN-RESULT-19\nPEER-SECRET", null, [], CombatLog: logs), owner);
        var events = admin.Concat(new[] { arrival, result, combat }).ToArray();
        string before = HarnessJson.Serialize(events);
        var current = HarnessHistorySources.Capture(c, events);
        Check.True(current.All(s => !s.Text.Contains("ADMIN-")));
        Check.True(current.Any(s => s.Source.Id == arrival.Id && s.Text == arrival.Text));
        var precise = current.Single(s => s.Source.Id == result.Id);
        Check.True(precise.Text.Contains("\"total\":6") && precise.Text.Contains("\"dc\":10"));
        Check.Equal(precise.Text, HarnessHistorySources.Expand(c.Version, current, new(HarnessHistorySources.Ref(precise.Source))).Text);
        Check.Equal(0, HarnessHistorySources.Search(c.Version, null, current, new("ADMIN-")).Total);
        Check.True(!HarnessJson.Serialize(current.Where(s => s.Audience == "public")).Contains("OWN-RESULT"));
        Check.True(!HarnessJson.Serialize(current).Contains("PEER-SECRET"));
        Check.True(current.Any(s => s.Audience == owner && s.Text.Contains("OWN-RESULT-19")));
        Check.Equal(before, HarnessJson.Serialize(events));
        return Task.CompletedTask;
    }

    public static async Task PublicPeerSearchAndExactExpansionThroughPi()
    {
        string expected = "来客声称认识看守；若桥修好才考虑带路，目前没有接受委托。";
        string found = "", peerId = "";
        var model = new Model((n, request) =>
        {
            if (n == 1) return Tool("ctx_search", new { query = "来客" });
            if (n == 2)
            {
                using var output = JsonDocument.Parse(request.Messages.Last(m => m.Name == "ctx_search").Content);
                var page = HarnessJson.Read<HarnessRecallTests.SentRow[]>(output.RootElement.GetProperty("entries"));
                var fragment = page.Single(s => s.Text == expected);
                Check.Equal("来客", fragment.ActorName);
                found = fragment.Ref;
                return Tool("ctx_expand", new { @ref = found, limit = 10 });
            }
            if (n == 3)
            {
                using var output = JsonDocument.Parse(request.Messages.Last(m => m.Name == "ctx_expand").Content);
                Check.Equal(expected[..10], output.RootElement.GetProperty("text").GetString());
                Check.Equal(10, output.RootElement.GetProperty("nextOffset").GetInt32());
                return Tool("ctx_expand", new { @ref = found, offset = 10 });
            }
            using var last = JsonDocument.Parse(request.Messages.Last(m => m.Name == "ctx_expand").Content);
            Check.Equal(expected[10..], last.RootElement.GetProperty("text").GetString());
            return Tool("world_record", new NarrativeHarnessArgs("已找到原话，尚未接受委托。", []));
        });
        var dice = new SequenceDice();
        await using var h = await Host.Start(dice: dice, configure: Configure(model, extra: builder =>
        {
            builder.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry();
            builder.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>();
        }));
        var owner = await Create(h); string id = owner.Snapshot.Id;
        var guest = await h.Guest(owner, "来客"); peerId = guest.Snapshot.Party!.SelfActorId;
        var store = h.App.Services.GetRequiredService<CampaignStore>();
        await store.Access(id, owner.AccessToken, true, c =>
        {
            var intent = Intent(peerId, c.Version + 1, "来客想了解委托");
            c.PendingIntents.Add(intent);
            c.Events.Add(Event(intent, ++c.Version, expected, [new(Id(), [peerId], "NEVER-TO-HOST-MODEL")]));
            c.Events.Add(Event(intent, ++c.Version, "此事暂告一段落。"));
            return Task.FromResult(true);
        });
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        var snapshot = (await h.Get(id))!;
        var input = new HarnessInputRequest(Id(), snapshot.Version, "回顾来客提出的条件");
        var run = await Post<HarnessRunView>(h, id, "harness/runs", input);
        // This path starts a real SDK worker; use the existing real-Pi observation
        // window rather than the fake-loop 12s polling default (product deadline unchanged).
        run = await Settled(h, id, run.Id, maximumPolls: 3000);
        Check.True(run.Status == "completed", run.Status + "/" + run.Error);
        Check.Equal(4, model.Calls); Check.Equal(0, dice.Count);
        Check.Equal(snapshot.Version + 1, run.Version);
        var saved = h.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!;
        Check.True(saved.Steps.Where(s => s.ToolName is "ctx_search" or "ctx_expand").All(s => s.Outcome!.Version == snapshot.Version));
        Check.True(!HarnessJson.Serialize(saved.Steps.Where(s => s.ToolName is "ctx_search" or "ctx_expand")).Contains("NEVER-TO-HOST-MODEL"));
        Check.True((await Post<HarnessRunView>(h, id, "harness/runs", input)).Replayed);
        Check.Equal(4, model.Calls);
    }
}
