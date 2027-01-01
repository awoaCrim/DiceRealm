using System.Net;
using System.Net.Http.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static DiceRealm.Tests.HarnessTests;

namespace DiceRealm.Tests;

internal static class SharedBoardCombatTests
{
    private static Task<T> Post<T>(Host h, string id, string path, object request) => SharedBoardTests.BoardPost<T>(h, id, path, request);
    private sealed class Dice : IDice
    {
        public int Count;
        public int Roll(int sides) { Count++; return sides == 20 ? 15 : Math.Min(4, sides); }
    }
    private static BoardPoint Point(int x, int y) => new((16 + (x + .5) * 64) / 768, (y + .5) * 64 / 512);
    private static async Task<CampaignSnapshot> Confirm(Host h, CampaignSnapshot s) =>
        (await Post<ActionResponse>(h, s.Id, "rolls/respond", new RollResponseRequest(Id(), s.Version, s.PendingRoll!.Id, "roll"))).Snapshot;
    private static Task<BoardView?> Board(Host h, string id, string map) => h.Http.GetFromJsonAsync<BoardView>($"/api/v1/campaigns/{id}/maps/{map}/board");

    private sealed class TacticalImages : IMapImageGenerator
    {
        public bool Enabled => true;
        public string CacheIdentity => "isolated-encounter-map";
        public int Calls;
        public Task<byte[]> Generate(MapGenerationJob job, CancellationToken ct) { Interlocked.Increment(ref Calls); return Task.FromResult(SharedBoardTests.MapPng(768, 512)); }
    }

    // Arriving where an authored fight waits draws its tactical map in the background, once; the fight is laid on it.
    public static async Task ArrivalDrawsTheFightsMap()
    {
        var images = new TacticalImages(); Host h = await Host.Start(dice: new Dice(), images: images);
        try
        {
            var document = StandardCombatTests.Document() with { StartSceneId = TestContent.Document.StartSceneId };
            var response = await h.Seed(Fixture.Campaign, new CreateCampaignRequest("到达预生战术图", "Arden", Adventure: document,
                Prompts: TestContent.Prompts, StartImmediately: true, Build: FullCreationTests.Named("Arden")));
            var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; string id = owner.Snapshot.Id;
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var s = (await h.Act(owner.Snapshot, "talk")).Snapshot;
            s = (await h.Act(s, "travel", "causeway")).Snapshot; Check.Equal("causeway", s.Scene.Id);
            string endpoint = $"/api/v1/campaigns/{id}/maps";
            await AssetTests.Until(async () => (await h.Http.GetFromJsonAsync<MapLibraryView>(endpoint))!.Maps.Any(m => m.Status == "ready" && m.Published));
            var map = (await h.Http.GetFromJsonAsync<MapLibraryView>(endpoint))!.Maps.Single();
            Check.True(map.CurrentScene); Check.Equal(1, images.Calls);
            s = (await h.Act((await h.Get(id))!, "travel", TestContent.Document.StartSceneId)).Snapshot;
            s = (await h.Act(s, "travel", "causeway")).Snapshot;
            await Task.Delay(200); Check.Equal(1, images.Calls);
            s = await Confirm(h, (await h.Act(s, "combat.start")).Snapshot);
            Check.Equal(map.Id, s.Combat!.BoardLayout!.MapId); Check.Equal(18, s.Combat.Width);
        }
        finally { await h.DisposeAsync(); }
    }

    // The engine lays out an authored encounter: on the place's tactical map the party stays put and the
    // enemies take the encounter's layout turned toward the party; with no map the encounter's own grid.
    // A picture that came with the adventure shows many places: the party stands on the mark of the one it is at, and nowhere when
    // nobody has marked it. A band that is seen before the fight stands where the fight will have it.
    public static async Task PiecesStandWhereTheyAreWritten()
    {
        await using var h = await Host.Start();
        var response = await h.Seed(Fixture.Campaign, new CreateCampaignRequest("写好的位置", "Arden", Adventure: StandardCombatTests.Document(),
            Prompts: TestContent.Prompts, StartImmediately: true, Build: FullCreationTests.Named("Arden")));
        var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; string id = owner.Snapshot.Id;
        h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
        var maps = h.App.Services.GetRequiredService<MapCatalog>(); var store = h.App.Services.GetRequiredService<CampaignStore>();
        var game = h.App.Services.GetRequiredService<GameService>();
        string first = owner.Snapshot.Scene.Id, other = first == "harbor" ? "causeway" : "harbor";
        var targets = await store.Access(id, owner.AccessToken, false, c => Task.FromResult(MapMarkers.Targets(c)));
        var map = maps.Create(id, new(Id(), ImportedMapTests.Spec())); map = maps.Import(id, map.Id, new(Id(), map.Version), SharedBoardTests.MapPng(768, 512));
        map = maps.ConfigureScenes(id, map.Id, new(Id(), map.Version, [first, other]), [first, other]);
        map = maps.ConfigureMarkers(id, map.Id, new(Id(), map.Version, [new(Id(), "scene", first, .2, .3, "player")]), targets);
        map = maps.Publish(id, map.Id, new(Id(), map.Version, true, true));
        async Task<(double X, double Y)?> Party() => (await Board(h, id, map.Id))?.Tokens.SingleOrDefault(t => t.ActorId.Length > 0 && t.OnMap) is { } t ? (t.X, t.Y) : null;
        void Private(string method, params object[] args) => typeof(GameService).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(game, args);
        Task Arrive(string scene) => store.Access(id, owner.AccessToken, true, c => { string from = c.SceneId; c.SceneId = scene; Private("PlaceArrivingParty", c, from); return Task.FromResult(true); });
        // Drawn after they got here: they are on it all the same, as the same piece in every read.
        Check.Equal((.2, .3), (await Party())!.Value); Check.Equal((await Board(h, id, map.Id))!.Tokens.Single().Id, (await Board(h, id, map.Id))!.Tokens.Single().Id);
        await Arrive(other); Check.True(await Party() is null, "an unmarked place");
        await Arrive(first); Check.Equal((.2, .3), (await Party())!.Value);
        await Arrive(other); Check.True(await Party() is null, "gone from the mark");
        await Arrive("causeway");

        map = maps.ConfigureScenes(id, map.Id, new(Id(), map.Version, []), [first, other]);
        map = maps.Create(id, new(Id(), ImportedMapTests.Spec())); map = maps.Import(id, map.Id, new(Id(), map.Version), SharedBoardTests.MapPng(768, 512));
        map = maps.ConfigureScenes(id, map.Id, new(Id(), map.Version, ["causeway"]), ["causeway"]);
        map = maps.ConfigureGrid(id, map.Id, new(Id(), map.Version, new() { Type = "square", CellPixels = 64, OffsetX = 16, OffsetY = 0, Distance = 5, Units = "feet", Uncalibrated = false }, "tactical"));
        map = maps.Publish(id, map.Id, new(Id(), map.Version, true, true));
        var at = Point(9, 3);
        await Post<BoardCommandResponse>(h, id, "board/commands", new BoardCommandRequest(Id(), (await h.Get(id))!.Version, map.Id, "spawn", Spawns:
            [new("", "creature", new("player", "player"), new("self"), at.X, at.Y, "player")]));
        var enemy = await store.Access(id, owner.AccessToken, true, c =>
        {
            c.Adventure = c.Adventure! with { Scenes = c.Adventure.Scenes.Select(s => s.Encounter is null ? s : s with { Encounter = s.Encounter with { Enemies = s.Encounter.Enemies.Select((e, i) => i == 0 ? e with { X = 5, Y = 3 } : e).ToArray() } }).ToArray() };
            var fight = c.Adventure.Scenes.Single(s => s.Id == c.SceneId).Encounter!;
            Private("ShowPeople", c, new[] { fight.Id });
            return Task.FromResult(c.Board!.Entities.Single(e => e.Source.Kind == "enemy" && e.Source.Id == fight.Enemies[0].Id));
        });
        var stands = SharedBoard.PlacementOn(enemy, map.Id)!; Check.True(Math.Abs(stands.X - Point(5, 2).X) < 1e-9 && Math.Abs(stands.Y - Point(5, 2).Y) < 1e-9, stands.X + "," + stands.Y);
        // Told to walk up to somebody, a piece stands beside them; drawing back it is out of reach again; a name nobody bears moves nothing.
        var (near, back, still) = await store.Access(id, owner.AccessToken, true, c =>
        {
            BoardPlacement Spot(string piece) => SharedBoard.PlacementOn(c.Board!.Entities.Single(e => e.Id == piece), map.Id)!;
            int Squares() { var (a, b) = (Spot(enemy.Id), Spot(c.Board!.Entities.Single(e => e.ActorId == "player").Id)); return (int)Math.Round(Math.Max(Math.Abs(a.X - b.X) * 768, Math.Abs(a.Y - b.Y) * 512) / 64); }
            void Walk(string who, string to) => Private("Walk", c, (object)new[] { new HarnessMoved([who], to) });
            string hero = c.Board!.Entities.Single(e => e.ActorId == "player").Appearance.Name;
            HarnessStanding Stands() => ((HarnessStanding[])typeof(GameService).GetMethod("Standing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, [typeof(Campaign)])!.Invoke(game, [c])!).Single(s => s.Who == enemy.Appearance.Name);
            Walk(enemy.Appearance.Name, hero); int beside = Squares();
            Check.True(Stands() is { Feet: 5 } close && close.Near.Contains(hero), "stands beside " + hero);
            Walk(enemy.Appearance.Name, "away"); int away = Squares();
            Walk(enemy.Appearance.Name, "post"); Check.True(Squares() is 4 or 5, "post " + Squares());
            // One who guards the others stands between them and the foe, one who shelters stands past them.
            var self = c.Board!.Entities.Single(e => e.ActorId == "player"); var home = self.Placement; var third = Point(7, 5);
            c.Board.Entities.Add(self with { Id = "ally", ActorId = "", Source = new("custom", "ally"), Appearance = new("同伴"), Placement = home! with { X = third.X, Y = third.Y } });
            double Far(string piece) { var (a, b) = (Spot(piece), Spot(enemy.Id)); return Math.Pow((a.X - b.X) * 768, 2) + Math.Pow((a.Y - b.Y) * 512, 2); }
            Walk(hero, "front"); Check.True(Far(self.Id) < Far("ally"), "guards"); Walk(hero, "back"); Check.True(Far(self.Id) > Far("ally"), "shelters");
            c.Board.Entities.RemoveAll(e => e.Id == "ally"); int mine = c.Board.Entities.FindIndex(e => e.Id == self.Id); c.Board.Entities[mine] = self;
            var before = Spot(enemy.Id); Walk("无此人", hero); Walk(enemy.Appearance.Name, "无此人"); Walk(enemy.Appearance.Name, "fire");
            return Task.FromResult((beside, away, Spot(enemy.Id) == before));
        });
        Check.Equal(1, near); Check.True(back >= 3, "backed off " + back); Check.True(still);
        // Whoever arrives does not land on a piece that is there already.
        bool apart = await store.Access(id, owner.AccessToken, true, c =>
        {
            BoardPlacement Spot(BoardEntity e) => SharedBoard.PlacementOn(e, map.Id)!;
            BoardEntity Hero() => c.Board!.Entities.Single(e => e.ActorId == "player");
            Private("PlaceArrivingParty", c, c.SceneId); var door = Spot(Hero());
            int foe = c.Board!.Entities.FindIndex(e => e.Id == enemy.Id); var there = c.Board.Entities[foe];
            c.Board.Entities[foe] = there with { Placement = Spot(there) with { X = door.X, Y = door.Y } };
            Private("PlaceArrivingParty", c, c.SceneId);
            var (a, b) = (Spot(Hero()), Spot(c.Board.Entities.Single(e => e.Id == enemy.Id)));
            return Task.FromResult(Math.Abs(a.X - b.X) > 1e-9 || Math.Abs(a.Y - b.Y) > 1e-9);
        });
        Check.True(apart, "arrived on top of a piece");
        // One name by itself reads as a list of one.
        Check.Equal("甲", HarnessJson.Read<HarnessMoved>(System.Text.Json.JsonDocument.Parse("""{"who":"甲","to":"fire"}""").RootElement).Who.Single());
        Check.Equal(2, HarnessJson.Read<HarnessMoved>(System.Text.Json.JsonDocument.Parse("""{"who":["甲","乙"],"to":"fire"}""").RootElement).Who.Length);
    }

    public static async Task EngineLaysOutAuthoredEncounter()
    {
        var dice = new Dice(); Host h = await Host.Start(dice: dice);
        try
        {
            AdventureDocument Document() { var d = StandardCombatTests.Document(); return d with { Scenes = d.Scenes.Select(s => s.Encounter is null ? s : s with
                { Encounter = s.Encounter with { Enemies = [.. s.Encounter.Enemies, new("second", "第二名", 5, 4, 50, 12, 20, AttackBonus: 3, Tactic: "engage", Kind: "夹具")] } }).ToArray() }; }
            async Task<(CreatedCampaign Owner, string Id)> Seed(string name)
            {
                var response = await h.Seed(Fixture.Campaign, new CreateCampaignRequest(name, "Arden", Adventure: Document(),
                    Prompts: TestContent.Prompts, StartImmediately: true, Build: FullCreationTests.Named("Arden")));
                var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!;
                h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
                return (owner, owner.Snapshot.Id);
            }
            var (owner, id) = await Seed("引擎布阵");
            var maps = h.App.Services.GetRequiredService<MapCatalog>();
            var map = maps.Create(id, new(Id(), ImportedMapTests.Spec()));
            map = maps.Import(id, map.Id, new(Id(), map.Version), SharedBoardTests.MapPng(768, 512));
            map = maps.ConfigureScenes(id, map.Id, new(Id(), map.Version, ["causeway"]), ["causeway"]);
            map = maps.ConfigureGrid(id, map.Id, new(Id(), map.Version, new() { Type = "square", CellPixels = 64, OffsetX = 16, OffsetY = 0, Distance = 5, Units = "feet", Uncalibrated = false }, "tactical"));
            map = maps.Publish(id, map.Id, new(Id(), map.Version, true, true));
            var at = Point(9, 3);
            await Post<BoardCommandResponse>(h, id, "board/commands", new BoardCommandRequest(Id(), owner.Snapshot.Version, map.Id, "spawn", Spawns:
                [new("", "creature", new("player", "player"), new("self"), at.X, at.Y, "player")]));
            var s = await Confirm(h, (await h.Act((await h.Get(id))!, "combat.start")).Snapshot);
            Check.Equal(map.Id, s.Combat!.BoardLayout!.MapId); Check.Equal(11, s.Combat.Width);
            var units = s.Combat.Units.ToDictionary(u => u.Name);
            // The party stands on the right, so the layout that faces +x is turned to face -x.
            var self = s.Combat.Units.Single(u => u.Id == "player"); Check.Equal((9, 3), (self.X, self.Y));
            Check.Equal((8, 3), (units["标准遭遇夹具"].X, units["标准遭遇夹具"].Y));
            Check.Equal((5, 1), (units["第二名"].X, units["第二名"].Y));
            var board = (await Board(h, id, map.Id))!;
            Check.True(Math.Abs(board.Tokens.Single(t => t.Name == "第二名").X - Point(5, 1).X) < 1e-9);

            // The ground read off the picture: walls stop, a crate gives cover, nobody starts inside either, and a closed-off corner is no floor.
            string[] rows = ["###########", "#....o....#", "#....o....#", "#.........#", "#..~~..-..#", "#.........#", "####...####", "#.#.....#.#"];
            var layout = s.Combat.BoardLayout!; string Reply(string[] lines) => "好的：{\"rows\":[" + string.Join(",", lines.Select(l => "\"" + l + "\"")) + "]}";
            Check.True(MapTerrain.Read("看不清", layout) is null && MapTerrain.Read(Reply(rows[1..]), layout) is null && MapTerrain.Read(Reply([.. rows.Select(_ => "###########")]), layout) is null);
            var ground = MapTerrain.Read(Reply(rows), layout)!; Check.Equal("###.....###", ground.Rows[7]);
            (owner, id) = await Seed("看图布阵");
            map = maps.Create(id, new(Id(), ImportedMapTests.Spec())); map = maps.Import(id, map.Id, new(Id(), map.Version), SharedBoardTests.MapPng(768, 512));
            map = maps.ConfigureScenes(id, map.Id, new(Id(), map.Version, ["causeway"]), ["causeway"]);
            map = maps.ConfigureGrid(id, map.Id, new(Id(), map.Version, new() { Type = "square", CellPixels = 64, OffsetX = 16, OffsetY = 0, Distance = 5, Units = "feet", Uncalibrated = false }, "tactical"));
            map = maps.Publish(id, map.Id, new(Id(), map.Version, true, true)); Check.True(maps.Terrain(map) is null);
            var reader = new Model((call, asked) =>
            {
                Check.Equal("image/jpeg", asked.Messages.Single().Images.Single().MediaType); Check.True(asked.Messages[0].Content.Contains("11 列 × 8 行"));
                return new(call == 1 ? "这张图看不清" : Reply(rows), [], 1, 1);
            });
            var surveyor = new MapSurveyor(maps, reader, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapSurveyor>.Instance);
            Check.True(await surveyor.Survey(id, map, default)); Check.Equal(2, reader.Calls); Check.True(maps.Terrain(map)!.Rows.SequenceEqual(ground.Rows));
            Check.True(await surveyor.Survey(id, map, default)); Check.Equal(2, reader.Calls);
            at = Point(10, 3); // in the wall
            await Post<BoardCommandResponse>(h, id, "board/commands", new BoardCommandRequest(Id(), owner.Snapshot.Version, map.Id, "spawn", Spawns:
                [new("", "creature", new("player", "player"), new("self"), at.X, at.Y, "player")]));
            s = await Confirm(h, (await h.Act((await h.Get(id))!, "combat.start")).Snapshot);
            var solid = s.Combat!.Cells.Where(cell => MapTerrain.Solid(cell.Terrain)).Select(cell => (cell.X, cell.Y)).ToHashSet();
            Check.True(solid.Contains((10, 3)) && solid.Contains((7, 4)) && s.Combat.Cells.Count(cell => cell.Terrain == "difficult") == 2 && s.Combat.Units.All(u => !solid.Contains((u.X, u.Y))));
            Check.Equal((9, 3), (s.Combat.Units.Single(u => u.Id == "player").X, s.Combat.Units.Single(u => u.Id == "player").Y));

            // A picture read only after the fight began: its walls stand from then on, and whoever is in one has a way out.
            var late = new Campaign { Id = Id(), Name = "late", TokenHash = "x", Character = CharacterEngine.Create("Late", CharacterEngine.Fighter) }; string shelf = Path.Combine(Path.GetTempPath(), "dr-terrain-" + Guid.NewGuid().ToString("N"));
            var lateLayout = s.Combat.BoardLayout!;
            CombatUnit Stand(string who, string team, int x, int y) => new() { Id = who, Team = team, Name = who, X = x, Y = y };
            late.Combat = new() { Status = "active", Width = lateLayout.Width, Height = lateLayout.Height, BoardLayout = lateLayout, Units = [Stand("player", "party", 10, 3), Stand("foe", "enemy", 5, 5)] };
            TerrainShelf.Settle(shelf, late); Check.Equal(0, late.Combat.Cells.Length);
            TerrainShelf.Save(shelf, lateLayout.ContentHash, lateLayout, ground);
            late.StandardCombatFlow = new() { Steps = [new() { Kind = "move", ActorId = "foe", X = 4, Y = 5 }] };
            TerrainShelf.Settle(shelf, late); Check.Equal(0, late.Combat.Cells.Length);
            late.StandardCombatFlow = null; TerrainShelf.Settle(shelf, late);
            Check.True(CombatGeometry.Obstacle(late.Combat, 0, 3) && CombatGeometry.Obstacle(late.Combat, 5, 1) && !CombatGeometry.Obstacle(late.Combat, 10, 3) && !CombatGeometry.Obstacle(late.Combat, 9, 3));
            Directory.Delete(shelf, true);
            // Walls all the way round: the way in, behind the one of the party nearest the edge, is open.
            var shutIn = Enumerable.Range(0, 6).SelectMany(x => Enumerable.Range(0, 5).Select(y => (x, y))).Where(p => p.x is 0 or 5 || p.y is 0 or 4).Select(p => new BattleCell(p.x, p.y, "blocked")).ToArray();
            var opened = MapTerrain.Around(shutIn, 6, 5, [Stand("player", "party", 1, 2), Stand("foe", "enemy", 4, 2)]);
            Check.Equal((0, 2), shutIn.Except(opened).Select(cell => (cell.X, cell.Y)).Single());

            // Dry floor before water, water before nothing; a wall never; straight across before a corner.
            var footing = new MapFooting(layout, ground.Cells());
            Check.Equal((3, 3), footing.Take((3, 4))); Check.Equal((2, 4), footing.Take((3, 4)));
            var flooded = new MapFooting(layout, Enumerable.Range(0, layout.Height).SelectMany(y => Enumerable.Range(0, layout.Width).Select(x => new BattleCell(x, y, x == 0 ? "blocked" : "difficult"))));
            Check.Equal((4, 4), flooded.Take((4, 4))); Check.Equal((1, 4), flooded.Take((0, 4)));

            // No tactical map: open ground as large as one, nothing waits for an image.
            (owner, id) = await Seed("格位开战");
            s = await Confirm(h, (await h.Act((await h.Get(id))!, "combat.start")).Snapshot);
            Check.True(s.Combat!.BoardLayout is null); Check.Equal((18, 12), (s.Combat.Width, s.Combat.Height));
            Check.Equal((12, 10), (s.Combat.Units.Single(u => u.Name == "第二名").X, s.Combat.Units.Single(u => u.Name == "第二名").Y));
        }
        finally { await h.DisposeAsync(); }
    }

    // Pieces sharing a square or standing in the image's partial edge do not stop a fight: each takes the nearest
    // open whole square (the first keeps its place), and the board shows them there.
    public static async Task CrowdedPiecesTakeTheNearestOpenSquares()
    {
        var dice = new Dice(); Host h = await Host.Start(dice: dice);
        try
        {
            var document = StandardCombatTests.Document("withdraw");
            document = document with { Scenes = document.Scenes.Select(s => s.Encounter is null ? s : s with
            { Encounter = s.Encounter with { OnStart = [], Victory = new("隔离遭遇结束", []) } }).ToArray() };
            var response = await h.Seed(Fixture.Campaign, new CreateCampaignRequest("拥挤的开战位置", "Arden", Adventure: document,
                Prompts: TestContent.Prompts, StartImmediately: true, Build: FullCreationTests.Named("Arden")));
            var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; string id = owner.Snapshot.Id;
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var maps = h.App.Services.GetRequiredService<MapCatalog>();
            var map = maps.Create(id, new(Id(), ImportedMapTests.Spec()));
            map = maps.Import(id, map.Id, new(Id(), map.Version), SharedBoardTests.MapPng(768, 512));
            map = maps.ConfigureScenes(id, map.Id, new(Id(), map.Version, ["causeway"]), ["causeway"]);
            map = maps.ConfigureGrid(id, map.Id, new(Id(), map.Version, new() { Type = "square", CellPixels = 64, OffsetX = 16, OffsetY = 0, Distance = 5, Units = "feet", Uncalibrated = false }, "tactical"));
            map = maps.Publish(id, map.Id, new(Id(), map.Version, true, true));
            string encounter = document.Scenes.Single(s => s.Id == "causeway").Encounter!.Id;
            var shared = Point(3, 2); var edge = new BoardPoint(8.0 / 768, Point(0, 5).Y);
            var created = await Post<BoardCommandResponse>(h, id, "board/commands", new BoardCommandRequest(Id(), owner.Snapshot.Version, map.Id, "spawn", Spawns:
                [new("", "creature", new("player", "player"), new("self"), shared.X, shared.Y, "player"),
                 new("", "creature", new("enemy", "guardian", encounter), new("同格 A"), shared.X, shared.Y),
                 new("", "creature", new("enemy", "guardian", encounter), new("边缘 B"), edge.X, edge.Y)]));
            string a = created.Result.EntityIds[1], b = created.Result.EntityIds[2];
            var s = (await h.Get(id))!;
            s = (await h.Act(s, "combat.start")).Snapshot; s = await Confirm(h, s);
            var units = s.Combat!.Units;
            Check.Equal((3, 2), (units.Single(u => u.Id == "player").X, units.Single(u => u.Id == "player").Y));
            Check.Equal((2, 1), (units.Single(u => u.Id == a).X, units.Single(u => u.Id == a).Y));
            Check.Equal((0, 5), (units.Single(u => u.Id == b).X, units.Single(u => u.Id == b).Y));
            var board = (await Board(h, id, map.Id))!;
            Check.True(Math.Abs(Point(2, 1).X - board.Tokens.Single(t => t.Id == a).X) < 1e-9 && Math.Abs(Point(2, 1).Y - board.Tokens.Single(t => t.Id == a).Y) < 1e-9);
            Check.True(Math.Abs(Point(0, 5).X - board.Tokens.Single(t => t.Id == b).X) < 1e-9);
        }
        finally { await h.DisposeAsync(); }
    }

    public static async Task ActualMapEncounterAndReentry()
    {
        var dice = new Dice(); Host h = await Host.Start(dice: dice);
        try
        {
            var document = StandardCombatTests.Document("withdraw");
            document = document with { Scenes = document.Scenes.Select(s => s.Encounter is null ? s : s with
            { Encounter = s.Encounter with { Repeatable = true, OnStart = [], Victory = new("隔离遭遇结束", []) } }).ToArray() };
            var response = await h.Seed(Fixture.Campaign, new CreateCampaignRequest("共享棋盘战斗", "Arden", Adventure: document,
                Prompts: TestContent.Prompts, StartImmediately: true, Build: FullCreationTests.Named("Arden")));
            Check.Equal(HttpStatusCode.Created, response.StatusCode);
            var owner = (await response.Content.ReadFromJsonAsync<CreatedCampaign>())!; string id = owner.Snapshot.Id;
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            var maps = h.App.Services.GetRequiredService<MapCatalog>();
            var map = maps.Create(id, new(Id(), ImportedMapTests.Spec()));
            map = maps.Import(id, map.Id, new(Id(), map.Version), SharedBoardTests.MapPng(768, 512));
            map = maps.ConfigureScenes(id, map.Id, new(Id(), map.Version, ["causeway"]), ["causeway"]);
            map = maps.ConfigureGrid(id, map.Id, new(Id(), map.Version, new() { Type = "square", CellPixels = 64, OffsetX = 16, OffsetY = 0, Distance = 5, Units = "feet", Uncalibrated = false }, "tactical"));
            map = maps.Publish(id, map.Id, new(Id(), map.Version, true, true));
            string encounter = document.Scenes.Single(s => s.Id == "causeway").Encounter!.Id;
            var startPoint = Point(1, 2); var aPoint = Point(3, 2); var bPoint = Point(8, 5);
            var created = await Post<BoardCommandResponse>(h, id, "board/commands", new BoardCommandRequest(Id(), owner.Snapshot.Version, map.Id, "spawn", Spawns:
                [new("", "creature", new("player", "player"), new("self"), startPoint.X, startPoint.Y, "player"),
                 new("", "creature", new("enemy", "guardian", encounter), new("同模板 A"), aPoint.X, aPoint.Y),
                 new("", "creature", new("enemy", "guardian", encounter), new("同模板 B"), bPoint.X, bPoint.Y)]));
            string player = created.Result.EntityIds[0], a = created.Result.EntityIds[1], b = created.Result.EntityIds[2];
            var s = (await h.Get(id))!;
            var proposed = await h.Act(s, "combat.start"); s = proposed.Snapshot;
            Check.Equal("awaiting_roll", proposed.Resolution.Status); Check.Equal(0, dice.Count); Check.True(s.Combat is null);
            s = await Confirm(h, s); Check.Equal(3, dice.Count);
            Check.Equal(11, s.Combat!.Width); Check.Equal(8, s.Combat.Height); Check.Equal(map.Id, s.Combat.BoardLayout!.MapId);
            Check.Equal(player, s.Combat.Units.Single(u => u.Id == "player").BoardEntityId);
            Check.True(s.Combat.Units.Any(u => u.Id == a) && s.Combat.Units.Any(u => u.Id == b));
            Check.Equal(startPoint.X, (await Board(h, id, map.Id))!.Tokens.Single(t => t.Id == player).X);
            var destination = Point(2, 2);
            var move = new BoardCommandRequest(Id(), s.Version, map.Id, "move", player, Destination: destination);
            var moved = await Post<BoardCommandResponse>(h, id, "board/commands", move);
            Check.Equal("applied", moved.Result.Status); Check.True(Math.Abs(destination.X - moved.Board.Tokens.Single(t => t.Id == player).X) < 1e-12);
            s = (await h.Get(id))!; Check.Equal(2, s.Combat!.Units.Single(u => u.Id == "player").X);
            Check.Equal(25, s.Combat.Units.Single(u => u.Id == "player").MovementRemaining); Check.Equal(3, dice.Count);
            Check.True((await Post<BoardCommandResponse>(h, id, "board/commands", move)).Replayed); Check.Equal(3, dice.Count);
            var attacked = await h.Act(s, "combat.attack", a); s = attacked.Snapshot; Check.True(s.PendingRoll is null, "the blow falls with the click");
            var activeBoard = (await Board(h, id, map.Id))!; int hp = activeBoard.Tokens.Single(t => t.Id == a).HitPoints!.Value;
            Check.True(hp is > 0 and < 50); Check.Equal(50, activeBoard.Tokens.Single(t => t.Id == b).HitPoints);
            var detail = (await h.Http.GetFromJsonAsync<BoardTokenDetail>($"/api/v1/campaigns/{id}/board/tokens/{a}"))!;
            Check.Equal(hp, detail.Statistics!.HitPoints); Check.Equal(hp, s.Combat!.Units.Single(u => u.Id == a).HitPoints);
            int count = dice.Count; string root = h.Root; await h.DisposeAsync(); h = await Host.Start(root, dice: dice);
            h.Http.DefaultRequestHeaders.Authorization = new("Bearer", owner.AccessToken);
            s = (await h.Get(id))!; Check.Equal(hp, s.Combat!.Units.Single(u => u.Id == a).HitPoints); Check.Equal(count, dice.Count);
            for (int step = 0; step < 20 && s.Combat!.Status == "active"; step++)
            {
                var action = s.Combat.Standard?.Wait is not null ? new Intent("combat.react", "pass") : new Intent("combat.end_turn", "");
                s = (await h.Act(s, action.Kind, action.Target)).Snapshot;
            }
            Check.Equal("victory", s.Combat!.Status);
            var closed = (await Board(h, id, map.Id))!;
            Check.Equal(hp, closed.Tokens.Single(t => t.Id == a).HitPoints); Check.Equal(50, closed.Tokens.Single(t => t.Id == b).HitPoints);
            Check.True(!closed.Tokens.Single(t => t.Id == a).OnMap && !closed.Tokens.Single(t => t.Id == b).OnMap);
            Check.True(Math.Abs(destination.X - closed.Tokens.Single(t => t.Id == player).X) < 1e-12);
            var returned = await Post<BoardCommandResponse>(h, id, "board/commands", new BoardCommandRequest(Id(), s.Version, map.Id, "spawn", Spawns:
                [new(a, "creature", new("existing"), new("ignored"), aPoint.X, aPoint.Y), new(b, "creature", new("existing"), new("ignored"), bPoint.X, bPoint.Y)]));
            Check.Equal(hp, returned.Board.Tokens.Single(t => t.Id == a).HitPoints);
            s = (await h.Get(id))!; s = (await h.Act(s, "combat.start")).Snapshot; Check.Equal(count, dice.Count);
            s = await Confirm(h, s); Check.Equal(count + 3, dice.Count);
            Check.Equal(hp, s.Combat!.Units.Single(u => u.Id == a).HitPoints); Check.Equal(50, s.Combat.Units.Single(u => u.Id == b).HitPoints);
            Check.Equal(2, s.Combat.Units.Single(u => u.Id == "player").X);
        }
        finally { await h.DisposeAsync(); }
    }
}
