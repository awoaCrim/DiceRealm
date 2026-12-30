using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class NpcNamingTests
{
    private static string Json(object value) => JsonSerializer.Serialize(value, JsonFiles.Options);
    private static BoardSpawn Custom(string name, string kind = "creature") => new("", kind, new("custom"), new(name), .3, .4);
    private static MapAssetView Map() => new(Id(), "命名隔离图", "scene", "player", 3, "ready", true,
        768, 512, 768, 512, new() { Type = "square", CellPixels = 64, Distance = 5, Units = "feet" }, "", "fixture-image", "", 0, default, CurrentScene: true) { Purpose = "tactical" };
    private static AdventureDocument Document(bool standard = true)
    {
        var document = standard ? StandardCombatTests.Document() : TestContent.Document;
        return document with { StartSceneId = "causeway", Scenes = document.Scenes.Select(s => s.Id != "causeway" ? s : s with
        { Encounter = s.Encounter! with { When = new(), OnStart = [], Enemies = s.Encounter.Enemies.Select(e => e with { Name = "堤道守卫", Kind = null }).ToArray() } }).ToArray() };
    }

    public static Task RuntimeNamesAndHiddenIdentity()
    {
        var map = Map(); var c = TestContent.Campaign("causeway");
        c.Adventure = c.Adventure! with { Scenes = c.Adventure.Scenes.Select(s => s with { Encounter = null }).ToArray() };
        SharedBoard.Execute(c, map, new(Id(), c.Version, map.Id, "spawn", Spawns:
            [new("", "creature", new("player", c.ActingActorId), new("ignored"), .125, .3125, c.ActingActorId)]));
        var placements = new[] {
            TestMonsters.Place("monster:xmm:goblin-warrior", "地精伏兵", "ranged", new(5.5 / 12, 2.5 / 8), "three-quarters-cover", "隔离夹具：处于密集掩护后的视线外"),
            TestMonsters.Place("monster:xmm:goblin-warrior", "地精伏兵", "ranged", new(5.5 / 12, 4.5 / 8), "three-quarters-cover", "隔离夹具：处于密集掩护后的视线外") };
        var grid = MapScale.TacticalGrid(map);
        var terrain = new[] { new BattleCell(3, 2, "three-quarters-cover"), new BattleCell(3, 3, "three-quarters-cover") };
        var dice = new SequenceDice(15, 12, 20, 1); string before = Json(c);
        var setup = RuntimeEncounters.Prepare(c, map, grid, "交锋", c.SceneId, "夹具依据", "夹具标尺", placements, terrain);
        Check.Equal(before, Json(c)); Check.Equal(0, dice.Count);
        var names = setup.Definition.Enemies.Select(e => e.Name).ToArray();
        Check.True(names.Distinct().Count() == 2 && names[0][0] != names[1][0] && names.All(NpcNames.FromTables), string.Join("、", names));
        Check.True(setup.Definition.Enemies.All(e => e.Kind == "地精伏兵"));
        setup = RuntimeEncounters.Establish(c, map, setup, placements, new RulesEngine(dice)); c.Version++;
        Check.Equal(2, dice.Count); Check.Equal(1, SharedBoard.Project(c, map, true).Tokens.Length);
        Check.True(c.Board!.Entities.Where(e => e.Source.Kind == "enemy").Select(e => e.Appearance.Name).SequenceEqual(names));
        var restored = JsonSerializer.Deserialize<Campaign>(Json(c), JsonFiles.Options)!;
        RuntimeEncounters.ValidateState(restored); SharedBoard.ValidateState(restored);
        Check.True(restored.RuntimeEncounters![0].Definition.Enemies.Select(e => e.Name).SequenceEqual(names));
        restored.RuntimeEncounters[0] = restored.RuntimeEncounters[0] with { EngagementReason = "隔离测试明确交锋" };
        restored.BoardMapContext = map;
        new CombatEngine(dice).Resolve(restored, "combat.start", "");
        Check.Equal(4, dice.Count); // two original Hide checks + PC and shared identical-monster initiative
        Check.True(restored.Combat!.Units.Where(u => u.Team == "enemy").Select(u => u.Name).SequenceEqual(names));
        string saved = Json(restored); _ = SharedBoard.Project(restored, map, true); Check.Equal(saved, Json(restored));
        return Task.CompletedTask;
    }

    // A person goes by what the party has learned: an alias until their name comes out, the introduction for what
    // they are. The host's view keeps the true name and the host's summary; a fight names them as known when it begins.
    public static async Task PeopleAsThePartyKnowsThem()
    {
        var c = TestContent.Campaign();
        var npc = c.Adventure!.Npcs[0] with { Alias = "蒙面人", Named = new() { Any = ["unmasked"] }, Introduction = "戴着面具的人。" };
        c.Adventure = c.Adventure with { Npcs = [npc, .. c.Adventure.Npcs.Skip(1)] };
        ContentValidator.Validate(c.Adventure);
        var view = ContentRuntime.ProjectNpc(c, npc);
        Check.Equal(npc.Name, view.Name); Check.Equal(npc.Summary, view.Summary); Check.Equal("蒙面人", view.KnownAs);
        var seen = view.Public();
        Check.Equal("蒙面人", seen.Name); Check.Equal("戴着面具的人。", seen.Summary); Check.True(seen.KnownAs is null && seen.Introduction is null);
        var enemy = StandardCombatTests.Document().Scenes.First(s => s.Encounter is not null).Encounter!.Enemies[0] with { NpcId = npc.Id, Name = npc.Name };
        Check.Equal("蒙面人", NpcNames.EncounterInstances(c, new() { Enemies = [enemy] })[0].Name);
        // The host knows the true name and is told what the party calls them, in every people list it reads.
        var hosting = TestContent.Campaign(npc.SceneId); hosting.Adventure = c.Adventure; hosting.Facts.AddRange(c.Facts);
        foreach (var f in npc.Visible.All ?? []) hosting.Facts.Add(f);
        var intent = IntentContexts.Build(hosting, "和" + npc.Name + "说话", [], []);
        Check.Equal("蒙面人", intent.Context.People.Single(p => p.Name == npc.Name).KnownAs);
        Check.Equal("蒙面人", HarnessSceneContexts.Build(hosting, AdventureDirecting.Build(hosting, intent)).People.Single(p => p.Name == npc.Name).KnownAs);
        // Whoever the adventure only says the kind of gets a name of their own; a person and somebody it names keep theirs.
        var camp = StandardCombatTests.Document().Scenes.First(s => s.Encounter is not null).Encounter!;
        ContentEnemy Foe(string id, string name, string? who = null) => enemy with { Id = id, Name = name, NpcId = who, Kind = null };
        camp = camp with { Enemies = [Foe("a", "持弓地精"), Foe("b", "路旁地精"), Foe("c", "持弓地精"), Foe("d", "地精"), Foe("e", "格格") with { Kind = "地精" }, Foe("f", npc.Name, npc.Id)] };
        var called = NpcNames.EncounterInstances(c, camp);
        Check.Equal("格格、蒙面人", string.Join("、", called.Skip(4).Select(e => e.Name)));
        Check.Equal("持弓地精、路旁地精、持弓地精、地精、地精", string.Join("、", called.Take(5).Select(e => e.Kind)));
        Check.True(called.Take(4).All(e => NpcNames.FromTables(e.Name)) && called.Take(4).Select(e => e.Name[0]).Distinct().Count() == 4, string.Join("、", called.Select(e => e.Name)));
        Check.True(called.Select(e => e.Name).SequenceEqual(NpcNames.EncounterInstances(c, camp).Select(e => e.Name)), "the same names come out until they are kept");
        c.Facts.Add("unmasked");
        Check.True(ContentRuntime.ProjectNpc(c, npc).KnownAs is null);
        Check.Equal(npc.Name, ContentRuntime.ProjectNpc(c, npc).Public().Name);
        Check.Equal(npc.Name, NpcNames.EncounterInstances(c, new() { Enemies = [enemy] })[0].Name);

        Check.Throws<GameException>(() => ContentValidator.Validate(c.Adventure with { Npcs = [npc with { Named = null }, .. c.Adventure.Npcs.Skip(1)] }));
        var standard = StandardCombatTests.Document();
        Check.Throws<GameException>(() => ContentValidator.Validate(standard with { Scenes = standard.Scenes.Select(s => s.Encounter is null ? s : s with
            { Encounter = s.Encounter with { Enemies = s.Encounter.Enemies.Select(e => e with { NpcId = "nobody" }).ToArray() } }).ToArray() }));

        await using var h = await Host.Start();
        var owner = await h.Create("People");
        var s = owner.Snapshot;
        s = (await h.Act(s, "talk")).Snapshot; s = (await h.Act(s, "travel", "causeway")).Snapshot;
        s = (await h.Act(s, "travel", "beacon")).Snapshot; s = (await h.Act(s, "talk")).Snapshot;
        s = (await h.Act(s, "story.talk", "iven")).Snapshot;
        var hosted = s.World!.Npcs.Single(n => n.Id == "iven");
        Check.True(hosted.Summary.Length > 0);
        var guest = await h.Guest(owner, "Bo");
        var known = guest.Snapshot.World!.Npcs.Single(n => n.Id == "iven");
        Check.Equal(hosted.Name, known.Name); Check.Equal("", known.Summary);
    }

    public static async Task HttpIdentityReplayAndRestart()
    {
        var dice = new SequenceDice(); var h = await Host.Start(dice: dice);
        try
        {
            var owner = await h.Create(); string id = owner.Snapshot.Id; var map = SharedBoardTests.Install(h, id);
            var npc = TestContent.Document.Npcs.First();
            var request = new BoardCommandRequest(Id(), owner.Snapshot.Version, map.Id, "spawn", Spawns:
                [Custom("伏兵1"), Custom("铁匠"), Custom("Twin"), Custom("Twin"), Custom("吕三2"), Custom("守卫1", "object"),
                 new("", "creature", new("npc", npc.Id), new("ignored display"), .4, .5),
                 new("", "creature", new("custom"), new("地精"), .5, .5, Build: FullCreationTests.Named("具名构筑")),
                 new("", "creature", new("player", "player"), new("ignored player"), .1, .1, "player")], ExpectedMapVersion: map.Version);
            var created = await SharedBoardTests.BoardPost<BoardCommandResponse>(h, id, "board/commands", request);
            string[] ids = created.Result.EntityIds; string[] names = ids.Select(key => created.Board.Tokens.Single(t => t.Id == key).Name).ToArray();
            Check.Equal("伏兵1", names[0]); Check.Equal("铁匠", names[1]); Check.Equal("Twin", names[2]); Check.Equal("Twin", names[3]); Check.True(ids[2] != ids[3]);
            Check.Equal("吕三2", names[4]); Check.Equal("守卫1", names[5]); Check.Equal(npc.Name, names[6]); Check.Equal("具名构筑", names[7]);
            Check.Equal(owner.Snapshot.Character!.Name, names[8]);
            var respawn = new BoardCommandRequest(Id(), created.Board.Version, map.Id, "spawn", Spawns:
                [new(ids[0], "creature", new("existing"), new("另一名字"), .7, .7)], ExpectedMapVersion: map.Version);
            var same = await SharedBoardTests.BoardPost<BoardCommandResponse>(h, id, "board/commands", respawn);
            Check.Equal(names[0], same.Board.Tokens.Single(t => t.Id == ids[0]).Name);
            string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, dice: dice);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var replay = await SharedBoardTests.BoardPost<BoardCommandResponse>(h, id, "board/commands", request);
            Check.True(replay.Replayed); Check.True(ids.SequenceEqual(replay.Result.EntityIds));
            Check.True(names.SequenceEqual(ids.Select(key => replay.Board.Tokens.Single(t => t.Id == key).Name)));
            var snapshot = (await h.Get(id))!;
            _ = await h.Http.GetFromJsonAsync<BoardView>($"/api/v1/campaigns/{id}/maps/{map.Id}/board");
            Check.Equal(snapshot.Version, (await h.Get(id))!.Version); Check.Equal(0, dice.Count);
        }
        finally { await h.DisposeAsync(); }
    }

    public static Task CombatRenameAndLegacyStart()
    {
        foreach (bool standard in new[] { false, true })
        {
            var c = TestContent.Campaign("causeway"); c.Adventure = Document(standard);
            var dice = new SequenceDice(20, 1, 1, 1); string source = Json(c.Adventure);
            new CombatEngine(dice).Resolve(c, "combat.start", "");
            var enemy = c.Combat!.Units.First(u => u.Team == "enemy");
            Check.True(NpcNames.FromTables(enemy.Name) && enemy.Kind == "堤道守卫", enemy.Name); Check.Equal(source, Json(c.Adventure));
            Check.Equal(1 + c.Adventure.Scenes.Single(s => s.Id == "causeway").Encounter!.Enemies.Length, dice.Count);
        }
        var map = Map(); var boardCampaign = TestContent.Campaign();
        var spawn = SharedBoard.Execute(boardCampaign, map, new(Id(), boardCampaign.Version, map.Id, "spawn", Spawns: [Custom("Twin"), Custom("Twin")]));
        var a = spawn.EntityIds[0]; var b = spawn.EntityIds[1];
        boardCampaign.Combat = new() { Id = Id(), Status = "active", Units = [new() { Id = a, BoardEntityId = a, Name = "Twin", Team = "enemy" },
            new() { Id = b, BoardEntityId = b, Name = "Twin", Team = "enemy" }], Log = [new(1, 1, "attack", a, "Twin原战报")] };
        string history = Json(boardCampaign.Combat.Log);
        SharedBoard.Execute(boardCampaign, map, new(Id(), boardCampaign.Version, map.Id, "update", a, Appearance: new("铁齿·格鲁克")));
        Check.Equal("铁齿·格鲁克", boardCampaign.Combat.Units[0].Name); Check.Equal("Twin", boardCampaign.Combat.Units[1].Name);
        Check.Equal(history, Json(boardCampaign.Combat.Log));
        SharedBoard.Execute(boardCampaign, map, new(Id(), boardCampaign.Version, map.Id, "update", a, Appearance: new("旧版外观名")), namingVersion: 40);
        Check.Equal("铁齿·格鲁克", boardCampaign.Combat.Units[0].Name);
        boardCampaign.Combat.Status = "victory";
        SharedBoard.Execute(boardCampaign, map, new(Id(), boardCampaign.Version, map.Id, "update", a, Appearance: new("后来的名字")));
        Check.Equal("铁齿·格鲁克", boardCampaign.Combat.Units[0].Name); Check.Equal(history, Json(boardCampaign.Combat.Log));
        return Task.CompletedTask;
    }

    // Names given in one room are kept, whatever is read or restarted, and an older fight's nameless foes get theirs in place.
    public static Task NamesAreKept()
    {
        var c = TestContent.Campaign("causeway"); c.Adventure = Document();
        var encounter = c.Adventure.Scenes.Single(s => s.Id == "causeway").Encounter!; string before = Json(c);
        string first = NpcNames.InstanceName(c, encounter, encounter.Enemies[0]); Check.Equal(before, Json(c));
        new CombatEngine(new SequenceDice(20, 1, 1, 1)).Resolve(c, "combat.start", "");
        var unit = c.Combat!.Units.First(u => u.Team == "enemy"); Check.Equal(first, unit.Name);
        (unit.Name, unit.Kind) = ("堤道守卫甲", null); c.GivenNames = null;
        NpcNames.Settle(c);
        Check.Equal(first, unit.Name); Check.Equal("堤道守卫", unit.Kind); Check.Equal(first, c.GivenNames!.First().Name);
        var restored = JsonSerializer.Deserialize<Campaign>(Json(c), JsonFiles.Options)!; restored.Character = restored.Character.Required() with { Name = first };
        Check.Equal(first, NpcNames.InstanceName(restored, encounter, encounter.Enemies[0]));
        string settled = Json(c); NpcNames.Settle(c); Check.Equal(settled, Json(c));
        // A name out of the adventure is one it lists, not two characters that stand somewhere in its text.
        c.Adventure = c.Adventure! with { Chapters = [new("ch", "一", [c.SceneId], "塞尔·登德拉尔的铺子空着，门上挂着铁锁。")], People = ["塞尔·登德拉尔", "塞尔"] }; ContentValidator.Validate(c.Adventure);
        Check.True(GameService.Proper(c, "塞尔") && GameService.Proper(c, "塞尔·登德拉尔") && !GameService.Proper(c, "铺子") && !GameService.Proper(c, "门") && !GameService.Proper(c, "德拉") && !GameService.Proper(c, "堤道守卫"));
        c.PendingIntents.Add(new() { Id = "named", ActorId = "player", Text = "以后就叫你小黑。" }); Check.True(GameService.Proper(c, "小黑") && !GameService.Proper(c, "你")); c.PendingIntents.Clear();
        // Whoever fell in an earlier fight is neither announced nor counted for the next.
        c = TestContent.Campaign("causeway"); var three = Document().Scenes.Single(s => s.Id == "causeway").Encounter!;
        three = three with { Enemies = [.. Enumerable.Range(0, 3).Select(i => three.Enemies[0] with { Id = "g" + i, X = 3 + i })] };
        c.Adventure = Document() with { Scenes = [.. Document().Scenes.Select(s => s.Id == "causeway" ? s with { Encounter = three } : s)] };
        var map = Map(); var laid = SharedBoard.Execute(c, map, new(Id(), c.Version, map.Id, "spawn", Spawns: [new("", "creature", new("enemy", "g1", three.Id), new("谁"), .3, .4)]));
        var piece = c.Board!.Entities.Single(e => e.Id == laid.EntityIds[0]); Check.Equal(NpcNames.InstanceName(c, three, three.Enemies[1]), piece.Appearance.Name);
        Check.Equal("堤道守卫×3", Revealed.Fight(c, three, ahead: true)); Check.Equal(3, NpcNames.Foes(c).Count());
        Check.Equal("堤道守卫×2", Revealed.Fight(c, three, units: ["player", "g0", piece.Id])); Check.Equal("堤道守卫×3", Revealed.Fight(c, three));
        c.Board.Entities[c.Board.Entities.IndexOf(piece)] = piece with { Statistics = piece.Statistics! with { HitPoints = 0 } };
        Check.Equal("堤道守卫×2", Revealed.Fight(c, three, ahead: true)); Check.Equal(2, NpcNames.Foes(c).Count());
        Check.True(NpcNames.Spare(c).Count == 6 && NpcNames.Spare(c).Values.All(names => names.Length == 4 && !names.Contains(piece.Appearance.Name)));
        return Task.CompletedTask;
    }

    // Nobody comes on, speaks or goes on record without a name: the host is told who is here and which names are free.
    public static async Task RealPiNamesWhoeverComesOn()
    {
        string mapId = "", name = "", other = "", entityId = "";
        var model = new Model((call, request) =>
        {
            var frame = HarnessExecutionProtocolTests.Frame(request);
            if (call == 1) return Tool("token_spawn", new { mapId, spawns = new[] { new { name = "守卫1", x = .3, y = .4 } } });
            var tokens = frame.GetProperty("board").GetProperty("state").GetProperty("tokens").EnumerateArray().ToArray();
            if (call == 2)
            {
                Check.Equal(0, tokens.Length);
                var spare = frame.GetProperty("names").GetProperty("spare").GetProperty("粗犷").EnumerateArray().Select(n => n.GetString()!).ToArray(); (name, other) = (spare[0], spare[1]);
                return Tool("token_spawn", new { mapId, spawns = new[] { new { name, x = .3, y = .4 } } });
            }
            Check.Equal(name, tokens.Single().GetProperty("name").GetString()); entityId = tokens.Single().GetProperty("id").GetString()!;
            object[] Says(string who) => [new { text = "路边有人招手。" }, new { speaker = who, text = "站住。" }];
            if (call == 3) return Tool("world_record", new { narrative = Says("守卫"), memory = Array.Empty<object>() });
            if (call == 4) return Tool("world_record", new { narrative = Says(name), memory = new[] { new { name = "铁匠", kind = "npc", summary = "路边遇见的铁匠。", status = "known", sceneId = "harbor" } } });
            Check.Equal(5, call);
            return Tool("world_record", new { narrative = Says(other), memory = new[] { new { name, kind = "npc", summary = "路边遇见的守卫。", status = "known", sceneId = "harbor", named = true } } });
        });
        var configure = Configure(model, extra: b => { b.Configuration["Harness:AgentHostPath"] = HarnessPiTests.Entry(); b.Services.AddSingleton<IHarnessRuntime, PiHarnessRuntime>(); });
        var h = await Host.Start(configure: configure);
        try
        {
            var owner = await Create(h); string id = owner.Snapshot.Id; mapId = SharedBoardTests.Install(h, id).Id;
            var input = new HarnessInputRequest(Id(), owner.Snapshot.Version, "隔离命名协议回归");
            var run = await StartSeeded(h, id, input); run = await Settled(h, id, run.Id, 2400);
            Check.True(run.Status == "completed", run.Status + "/" + run.Error); Check.Equal(5, model.Calls);
            var state = (await h.Get(id))!;
            Check.True(state.WorldMemory!.Single(m => m.Name == name) is { Kind: "npc", Named: true } && state.WorldMemory!.Single(m => m.Name == other) is { Kind: "npc", Named: true } && state.WorldMemory!.All(m => m.Name != "铁匠"));
            var detail = (await h.Http.GetFromJsonAsync<BoardTokenDetail>($"/api/v1/campaigns/{id}/board/tokens/{entityId}"))!; Check.Equal(name, detail.Name);
        }
        finally { await h.DisposeAsync(); }
    }
}
