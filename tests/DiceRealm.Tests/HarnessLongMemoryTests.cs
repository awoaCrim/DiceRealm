using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class HarnessLongMemoryTests
{
    private static PendingIntent Entry(int sequence, string narrative, string actor = PartyEngine.HostId) => new()
    {
        Id = Id(), ActorId = actor, Text = "记录旅途 " + sequence, RootSequence = sequence, Version = sequence + 1,
        Status = "completed", Published = true, Source = "harness", Narrative = narrative, NarrativeSource = "harness",
        Result = new("narrated", "adventure.narrate", "已记录", null, [])
    };
    private static void Error(string code, Action action)
    {
        try { action(); } catch (GameException error) { Check.Equal(code, error.Code); return; }
        throw new Exception("Expected " + code);
    }
    private static async Task Error(string code, Func<Task> action)
    {
        try { await action(); } catch (GameException error) { Check.Equal(code, error.Code); return; }
        throw new Exception("Expected " + code);
    }
    public static Task ArchiveSelectionOverLongHistory()
    {
        var c = TestContent.Campaign("harbor", "Long memory"); c.Version = 5000;
        var oldest = Entry(2, "守卫说明暗号是青灯。我们尚未救出囚犯，不得把计划当作成功。"); c.PendingIntents.Add(oldest);
        for (int i = 2; i <= 1200; i++) c.PendingIntents.Add(Entry(i * 2, "沿途见闻记录第" + i + "次，海面平静。"));
        var hidden = Entry(2410, "passphrase PRIVATE-DRAFT"); hidden.Published = false; c.PendingIntents.Add(hidden);
        c.PendingIntents.Add(Entry(2412, "passphrase OTHER-SEAT", "other"));
        var pending = Entry(2414, "passphrase UNSETTLED"); pending.Status = "pending"; c.PendingIntents.Add(pending);
        string before = HarnessJson.Serialize(c);
        var snapshot = HarnessLongMemory.ForRun(c, "还记得口令吗？");
        Check.True(snapshot.Archive!.Selected.Any(e => e.IntentId == oldest.Id));
        Check.Equal(1188, snapshot.Archive.TotalOlderActions);
        Check.True(Encoding.UTF8.GetByteCount(HarnessJson.Serialize(snapshot)) <= HarnessMemories.MaximumBytes);
        Check.Equal(before, HarnessJson.Serialize(c));
        c.AdventureCorrections.Add(new(oldest.RootSequence, "公开更正：该守卫从未提供密语。", "HOST-REASON-PRIVATE", PartyEngine.HostId, DateTimeOffset.UtcNow, c.Version));
        Check.True(!HarnessJson.Serialize(HarnessLongMemory.ForRun(c, "守卫")).Contains("HOST-REASON"));
        var large = TestContent.Campaign("harbor", "UTF-8 summary budget"); large.Version = 200;
        for (int i = 1; i <= 35; i++) large.PendingIntents.Add(Entry(i * 2, new string('文', 4096)));
        var bounded = HarnessLongMemory.ForRun(large, "旧记录");
        Check.True(bounded.Archive!.Selected.Length > 0);
        Check.Equal(35 - bounded.Entries.Length, bounded.Archive.TotalOlderActions);
        Check.True(Encoding.UTF8.GetByteCount(HarnessJson.Serialize(bounded)) <= HarnessMemories.MaximumBytes);
        return Task.CompletedTask;
    }
    public static async Task CompactedUnknownAndCorruption()
    {
        var model = new Model((n, _) => n < 7 ? Tool("skills_read", new { id = "long" }, "read-" + n)
            : throw new HttpRequestException("Synthetic possibly-sent failure after compaction"));
        var configure = Configure(model); var host = await Host.Start(configure: configure);
        try
        {
            var owner = await Create(host, skills: [new("long", "大文本夹具", new string('文', 12000))]);
            string id = owner.Snapshot.Id; var request = new HarnessInputRequest(Id(), owner.Snapshot.Version, "有界整理不能重复外发");
            var run = await StartSeeded(host, id, request); run = await Settled(host, id, run.Id);
            Check.Equal("unknown", run.Status); Check.Equal(7, model.Calls);
            var saved = host.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id)!;
            Check.True(saved.Steps.Last().ContextPlan is not null && saved.Steps.Last().Status == "started");
            Check.Equal(7, saved.ModelAttempts);
            string root = host.Root; await host.DisposeAsync(); host = await Host.Start(root, configure: configure);
            host.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            Check.Equal("unknown", (await Settled(host, id, run.Id)).Status);
            Check.True((await Post<HarnessRunView>(host, id, "harness/runs", request)).Replayed); Check.Equal(7, model.Calls);
            var response = await host.Http.PostAsJsonAsync($"/api/v1/campaigns/{id}/harness/runs/{run.Id}/resume", new HarnessResumeRequest(Id(), run.Version));
            Check.Equal(System.Net.HttpStatusCode.Conflict, response.StatusCode); Check.Equal(7, model.Calls);
            string file = Directory.EnumerateFiles(Path.Combine(root, "harness"), run.Id + ".json", SearchOption.AllDirectories).Single();
            var json = JsonNode.Parse(File.ReadAllBytes(file))!;
            json["steps"]!.AsArray().Last()!["contextPlan"]!["policy"] = "forged-policy";
            byte[] corrupt = JsonSerializer.SerializeToUtf8Bytes(json); File.WriteAllBytes(file, corrupt);
            Error("harness_corrupt_run", () => host.App.Services.GetRequiredService<HarnessRunStore>().Read(id, PartyEngine.HostId, run.Id));
            Check.True(corrupt.SequenceEqual(File.ReadAllBytes(file)));
        }
        finally { await host.DisposeAsync(); }
    }

}
