using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    private (HarnessBoardContext Context, byte[] Png) CaptureHarnessBoard(Campaign c)
    {
        var capture = mapCatalog.CapturePlayerBoard(c.Id, c.SceneId, MapMarkers.Targets(c), SharedBoard.SelectedMapId(c),
            allowFallback: !CombatEngine.InCombat(c) || c.Combat?.BoardLayout is null);
        if (capture is null)
        {
            var unavailable = HarnessBoardContext.Unavailable(c.Version, c.SceneId);
            return (unavailable with
            {
                Maps = mapCatalog.List(c.Id, false, false, true, c.SceneId, MapMarkers.Targets(c)).Maps
                    .Where(m => m.CurrentScene && m.Status == "ready").Select(m => BoardMapOption(RuntimeEncounters.TacticalMap(c, m))).ToArray()
            }, []);
        }
        SettleParty(c, capture.Map);
        var board = SharedBoard.Project(c, capture.Map, publicOnly: true);
        // CanView has already filtered this exact actor. A personally discovered GM
        // token is not globally public; preserve that distinction in the v36 model frame.
        board = board with { Tokens = board.Tokens.Select(t => t.Visibility == "gm" ? t with { Visibility = "actor" } : t).ToArray() };
        var context = new HarnessBoardContext(c.Version, c.SceneId, "image_failed", board, BoardSources(c), [], HarnessBoardContext.CoordinateContract,
            (capture.Map.Provenance?.Layout ?? "") + " Tokens with visibility=actor are this actor’s personal discoveries, not public information; never publish them as shared knowledge." +
            " Both state.map.grid and maps[].grid are the effective grid for this scene, derived without changing the original asset calibration. A square grid does not mean the encounter layout is bound. Terrain uses zero-based local cells; cover cells obstruct occupancy and must lie between an observer and the concealed unit, not under that unit.");
        context = context with { Maps = capture.Maps.Where(m => m.Status == "ready" || m.Id == capture.Map.Id).Select(m => BoardMapOption(RuntimeEncounters.TacticalMap(c, m))).ToArray() };
        return (context, capture.Png);
    }
    private static HarnessBoardContext RenderHarnessBoard(HarnessBoardContext context, byte[] png)
    {
        if (context.State is null || png.Length == 0) return context;
        try
        {
            return context with { Status = "ready", Images = BoardRenderer.Render(context.State, png),
                Notice = "Images and token summaries are frozen from this exact campaign/map version and content hash. Only actual on-map positions are drawn; pending previews are not committed locations. Full details are available through token_read. Template sources do not grant mechanics. " + context.Notice };
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or TypeInitializationException or DllNotFoundException)
        {
            return context with { Status = "image_failed", Images = [], Notice = "Board rendering failed. No image was attached; use explicit coordinates and do not claim visual understanding. No provider/model switch was performed. " + context.Notice };
        }
    }
    private static BoardMapView BoardMapOption(MapAssetView map) =>
        new(map.Id, map.Title, map.Version, map.ContentHash, map.ImageUrl, map.Width, map.Height, map.Grid) { Purpose = map.Purpose };

    private BoardSourceOption[] BoardSources(Campaign c)
    {
        var sources = new List<BoardSourceOption>();
        sources.AddRange(PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(p.Character)).Select(p => new BoardSourceOption("player", p.Id, "", p.Character.Name, "Approved actual party character; DM chooses placement, never clone or reset.")));
        foreach (var npc in ContentRuntime.World(c).Npcs.Where(n => n.SceneId == c.SceneId))
            sources.Add(new("npc", npc.Id, "", npc.PublicName, "One actual person; an existing instance is reused."));
        if (ContentRuntime.AvailableEncounter(c) is { } encounter && c.RuntimeEncounters?.Any(e => e.Definition.Id == encounter.Id) != true)
            foreach (var enemy in encounter.Enemies)
                sources.Add(new("enemy", enemy.Id, encounter.Id, enemy.NpcId is { } npcId && c.Adventure?.Npcs.FirstOrDefault(n => n.Id == npcId) is { } person
                    ? ContentRuntime.PublicName(c, person) : enemy.Name, "Imported encounter template; each new spawn creates a distinct instance. Use existing IDs when reappearing."));
        var sourceMaps = mapCatalog.List(c.Id, false, false, true, c.SceneId).Maps.Where(m => m.CurrentScene && m.Status == "ready").Select(m => m.Id).ToArray();
        // A person whose piece was taken off and who is elsewhere now is not here to be placed.
        bool Gone(BoardEntity e) => e.Source.Kind == "npc" && sourceMaps.All(id => SharedBoard.PlacementOn(e, id) is not { OnMap: true }) && sources.All(s => s.Kind != "npc" || s.Id != e.Source.Id);
        foreach (var e in (c.Board?.Entities ?? []).Where(e => sourceMaps.Any(id => SharedBoard.PlacementOn(e, id) is not null) && SharedBoard.CanView(c, e, true) && !Gone(e)))
            sources.Add(new("existing", e.Id, "", e.Appearance.Name, "Already in play; all state is retained."));
        return sources.Take(128).ToArray();
    }
    // Who an id means here: a member (by seat, character or the piece they already have), a piece in play, a foe or a person of this place.
    private BoardSpawn[] PlaceOnBoard(Campaign c, HarnessSpawn[] spawns)
    {
        var sources = BoardSources(c);
        return (spawns ?? []).Select(spawn =>
        {
            if (spawn is null) throw new GameException("invalid_board_command", "缺少要摆放的单位。");
            var look = new BoardAppearance(spawn.Name, spawn.Summary, spawn.IconKey);
            if (spawn.Id.Length == 0)
                return spawn.Name.Trim().Length > 0 ? new BoardSpawn("", spawn.Kind, new("custom"), look, spawn.X, spawn.Y)
                    : throw new GameException("invalid_board_command", "没有 id 的新单位要写 name。");
            var piece = c.Board?.Entities.FirstOrDefault(e => e.Id == spawn.Id);
            string member = PartyEngine.Characters(c).FirstOrDefault(p => p.Id == spawn.Id || p.Character.Id == spawn.Id || piece is { ActorId.Length: > 0 } && p.Id == piece.ActorId).Id ?? "";
            var source = sources.Where(s => s.Id == (member.Length > 0 ? member : spawn.Id)).MinBy(s => Array.IndexOf(["player", "existing", "enemy", "npc"], s.Kind))
                ?? throw new GameException("board_source_unavailable", $"这里没有 id 为「{spawn.Id}」的单位。能摆的有：{string.Join("、", sources.Select(s => s.Name + "=" + s.Id))}；剧本里没有的新单位不填 id，写 name。", 409);
            // A foe or a person already in play is moved, not made twice.
            string held = source.Kind == "existing" ? source.Id : source.Kind is "enemy" or "npc"
                ? c.Board?.Entities.FirstOrDefault(e => e.Source.Kind == source.Kind && e.Source.Id == source.Id && e.Source.EncounterId == source.EncounterId)?.Id ?? "" : "";
            return held.Length > 0 ? new BoardSpawn(held, "creature", new("existing"), look, spawn.X, spawn.Y)
                : new BoardSpawn("", "creature", new(source.Kind, source.Id, source.EncounterId), look with { Name = spawn.Name.Trim().Length > 0 ? spawn.Name : source.Name }, spawn.X, spawn.Y,
                    source.Kind == "player" ? source.Id : "");
        }).ToArray();
    }
    private (HarnessToolOutcome Outcome, Resolution? Resolution) ExecuteHarnessBoard(Campaign c, string runId, string input,
        string commandId, HarnessToolRequest request, BoardMapView? suppliedMap, bool opening = false)
    {
        if (request.Name == HarnessToolShelf.Look)
        {
            HarnessJson.Read<EmptyHarnessArgs>(request.Arguments);
            return (ToolOutcome(c, new { version = c.Version, map = CaptureHarnessBoard(c).Context.State?.Map.Title ?? throw new GameException("map_unavailable", "当前地点还没有地图。", 409), note = "图片附在下一份状态里，直到这条输入结束。" }), null);
        }
        if (request.Name == "token_read")
        {
            var args = HarnessJson.Read<HarnessTokenArgs>(request.Arguments);
            var entity = SharedBoard.Find(c, args.EntityId);
            var mapIds = mapCatalog.List(c.Id, false, false, true, c.SceneId).Maps.Where(m => m.CurrentScene && m.Status == "ready").Select(m => m.Id).ToArray();
            if (!mapIds.Any(mapId => SharedBoard.PlacementOn(entity, mapId) is not null))
                throw new GameException("board_token_not_found", "当前场景未提供此单位。", 404);
            return (ToolOutcome(c, SharedBoard.Detail(c, args.EntityId, publicOnly: true)), null);
        }
        BoardCommandRequest command = request.Name switch
        {
            "token_spawn" => Spawn(HarnessJson.Read<HarnessSpawnArgs>(request.Arguments)),
            "token_move" => Move(HarnessJson.Read<HarnessMoveArgs>(request.Arguments)),
            "token_update" => Update(HarnessJson.Read<HarnessUpdateArgs>(request.Arguments)),
            "token_remove" => Remove(HarnessJson.Read<HarnessRemoveArgs>(request.Arguments)),
            _ => throw HarnessJson.Conflict("harness_tool_unavailable")
        };
        BoardCommandRequest Spawn(HarnessSpawnArgs a) => new(commandId, c.Version, a.MapId, "spawn", Spawns: PlaceOnBoard(c, a.Spawns));
        BoardCommandRequest Move(HarnessMoveArgs a) => new(commandId, c.Version, a.MapId, "move", a.EntityId, Destination: a.Destination, Path: a.Path, Snap: a.Snap);
        BoardCommandRequest Update(HarnessUpdateArgs a) => new(commandId, c.Version, a.MapId, "update", a.EntityId, Appearance: a.Appearance);
        BoardCommandRequest Remove(HarnessRemoveArgs a) => new(commandId, c.Version, a.MapId, "remove", a.EntityId);
        var map = BoardMap(c, command.MapId, publicOnly: true);
        if (!map.CurrentScene) throw new GameException("board_scene_mismatch", "AI只能操作当前场景的公开棋盘。", 409);
        if (suppliedMap is null || suppliedMap.Id != map.Id || suppliedMap.Version != map.Version)
            throw new GameException("stale_board_map", "棋盘依据的地图版本已变化，请刷新。", 409);
        command = command with { ExpectedMapVersion = suppliedMap.Version };
        SharedBoard.ValidateCommand(command);
        if (opening)
        {
            HarnessOpenings.Require(c);
            if (command.Operation != "spawn" || command.Spawns is not { Length: 1 } first ||
                first[0].ExistingId.Length != 0 || first[0].Source.Kind != "player" || first[0].ActorId != c.ActingActorId ||
                c.Board?.Entities.Any(e => e.ActorId == c.ActingActorId && SharedBoard.PlacementOn(e, map.Id) is { OnMap: true }) == true)
                throw new GameException("opening_placement_unavailable", "入场只能为本人补充一次当前图初始位置，不能改动既有站位或其他单位。", 409);
            var (initial, _) = ExecuteBoardCommand(c, map, command, narrator: true, controlPlayers: true);
            c.Version++;
            c.StateOnlyVersions.Add(c.Version);
            return (ToolOutcome(c, new { version = c.Version, result = initial, board = SharedBoard.Project(c, map, publicOnly: true) }),
                new Resolution("resolved", "board.spawn", "DM已保存初始站位。", null, []));
        }
        var (result, combatResolution) = ExecuteBoardCommand(c, map, command, narrator: true, controlPlayers: command.Operation != "update");
        var (intent, root) = HarnessRoot(c, runId, input);
        var resolution = combatResolution is not null ? combatResolution with { IntentId = runId } : new Resolution(result.Status == "pending" ? "needs_adjudication" : "resolved", "board." + command.Operation,
            result.Status == "pending" ? "移动意图待结算，实际位置未改变。" : HarnessHistorySources.BoardNote, null, [], result.RulingId, IntentId: runId);
        RecordIntent(c, intent, resolution, root ? "intent.request" : resolution.Kind);
        ActionUnderstanding.Complete(c, resolution, intent.ResultOrigin);
        return (ToolOutcome(c, new { version = c.Version, result, board = SharedBoard.Project(c, map, publicOnly: true) }, WaitFor(resolution)), resolution);
    }
}
