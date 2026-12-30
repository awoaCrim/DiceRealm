using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    private void PrepareBoardCombat(Campaign c, Intent? intent, bool useCurrentBoardMap)
    {
        if (intent?.Kind != "combat.start") return;
        if (ContentRuntime.AvailableEncounter(c) is { } authored && ContentRuntime.WrittenHere(c).Any(e => e.Id == authored.Id))
        {
            c.BoardMapContext = LayEncounter(c, authored); c.OpenField = c.BoardMapContext is null && authored.Cells.Length == 0;
            if (c.BoardMapContext is not null) _ = BoardCombat.Prepare(c, authored, c.BoardMapContext);
            return;
        }
        if (c.Board is null) return;
        string? selected = SharedBoard.SelectedMapId(c);
        var map = useCurrentBoardMap ? mapCatalog.SelectedPlayerMap(c.Id, c.SceneId, selected,
            allowFallback: !CombatEngine.InCombat(c) || c.Combat?.BoardLayout is null) : null;
        if (useCurrentBoardMap && map is null)
            throw new GameException("board_combat_map_required", "当前场景没有可读取的已发布玩家底图；不能改用角色最后操作的另一张图开战。", 409);
        var entity = c.Board.Entities.FirstOrDefault(e => e.ActorId == c.ActingActorId);
        // Old runs/consents retain their placement-based preparation. New actions use the
        // same effective current map as the library and model, even without a saved selection.
        var placement = useCurrentBoardMap ? SharedBoard.PlacementOn(entity, map!.Id)
            : selected is null ? entity?.Placement : SharedBoard.PlacementOn(entity, selected);
        if (placement is not { OnMap: true })
            throw new GameException("board_combat_placement_required", "当前角色尚未由DM放到所选场景地图；须先保存真实站位，不能补造战斗出生点。", 409);
        c.BoardMapContext = Ground(map ?? BoardMap(c, placement.MapId, publicOnly: true));
        if (ContentRuntime.AvailableEncounter(c) is { } encounter)
            _ = BoardCombat.Prepare(c, encounter, c.BoardMapContext);
    }

    // The engine lays out an authored encounter; nobody picks a map or places a token by hand. On the
    // place's tactical map the party stays where it stands (anyone missing goes to the middle) and the
    // enemies take the encounter's own layout, turned to face the party from the map's open side.
    // Without a tactical map the fight runs on open ground of the same size; with authored terrain, on the encounter's own grid.
    private MapAssetView[] ScenePlayerMaps(Campaign c) => mapCatalog.List(c.Id, true, false, false, c.SceneId).Maps
        .Where(m => m.CurrentScene && m.Status == "ready" && m.Published && m.Edition == "player").ToArray();

    // The ground of this place's tactical maps is read before a fight needs it. Asked again when somebody comes to the table:
    // a server that stopped while it was reading has forgotten that it was.
    private bool WantGround(Campaign c)
    {
        var drawn = ScenePlayerMaps(c).Where(m => m.Purpose == "tactical").ToArray();
        foreach (var map in drawn) mapCatalog.WantTerrain(c.Id, map);
        return drawn.Length > 0;
    }

    // A place where an authored fight waits has its tactical map drawn in the background as the party
    // arrives, so the fight never waits on an image. The engine sets its purpose and scale.
    private void PrepareEncounterMap(Campaign c)
    {
        PrepareNextDoor(c);
        if (ContentRuntime.AvailableEncounter(c) is not { Cells.Length: 0 } encounter || ContentRuntime.WrittenHere(c).All(e => e.Id != encounter.Id)) return;
        if (WantGround(c)) return;
        var args = new HarnessMapRequestArgs("battle", "tactical", new(EncounterMapFeet));
        try
        {
            mapCatalog.RequestAutomatic(c.Id, c.SceneId, c.Version, "engine", "encounter-map:" + encounter.Id, "encounter-map:" + encounter.Id,
                HarnessMaps.PublicSpecification(c, args), adventureLibrary, EncounterMapFeet);
        }
        catch (GameException error) { logger.LogWarning("Encounter map not queued ({Code})", error.Code); }
    }
    // A picture and its ground take minutes, and the party may storm the next room the moment it gets there: the places one
    // step on where a fight waits are drawn and read from here. The table sees them once the party arrives (MapCatalog.Reached).
    private void PrepareNextDoor(Campaign c)
    {
        if (!ContentRuntime.Ready(c)) return;
        foreach (string room in Adventure.Exits(c).Select(e => e.Target).Distinct(StringComparer.Ordinal))
        {
            if (c.Adventure!.Scenes.FirstOrDefault(s => s.Id == room)?.Encounter is not { Cells.Length: 0 } waiting || !ContentRuntime.Open(c, waiting) ||
                mapCatalog.BattleMapAsked(c.Id, room)) continue;
            try
            {
                mapCatalog.RequestAutomatic(c.Id, room, c.Version, "engine", "encounter-map:" + waiting.Id, "encounter-map:" + waiting.Id,
                    HarnessMaps.PublicSpecification(c, new HarnessMapRequestArgs("battle", "tactical", new(EncounterMapFeet)), room), adventureLibrary, EncounterMapFeet, ahead: !c.VisitedScenes.Contains(room));
            }
            catch (GameException error) { logger.LogWarning("Next room's map not queued ({Code})", error.Code); }
        }
    }
    // Eighteen squares by twelve on a landscape picture: with its walls drawn, a room of about fourteen by ten is left to
    // fight in, more than one move across.
    private const double EncounterMapFeet = 90;

    // What a passage has shown and told of, as the host says beside it; whoever speaks in it is there to be seen. A passage only
    // some may read is known to them alone.
    private void Show(Campaign c, string narrative, string[]? seen, string[]? heard, PrivateStoryMessage[]? kept = null)
    {
        string[] shown = [.. StoryBlocks.Speech(narrative).Select(s => s.Speaker).Concat(seen ?? []).Select(x => Revealed.Meant(c, x)).OfType<string>().Distinct(StringComparer.Ordinal)];
        Revealed.Learn(c, shown.Concat((heard ?? []).Select(x => Revealed.Meant(c, x)).OfType<string>()),
            narrative.Length > 0 || kept is not { Length: > 0 } ? null : [.. kept.SelectMany(m => m.RecipientIds).Distinct(StringComparer.Ordinal)]);
        if (narrative.Length > 0) Revealed.Called(c, heard ?? []);
        if (narrative.Length > 0) ShowPeople(c, shown);
    }
    // Whoever the story has shown stands on the map: the people and foes of this place that have no piece yet are set down
    // before the party, with those who stand with them. A foe lying in ambush is not shown by a name let slip.
    private void ShowPeople(Campaign c, string[] shown)
    {
        if (shown.Length == 0 || CombatEngine.InCombat(c) || !ContentRuntime.Ready(c)) return;
        var foes = ContentRuntime.WrittenHere(c).Where(e => !e.Hidden && ContentRuntime.Open(c, e) && (shown.Contains(e.Id) || e.Enemies.Any(x => x.NpcId is { } id && shown.Contains(id))))
            .SelectMany(e => e.Enemies.Select(x => (Source: new BoardSource("enemy", x.Id, e.Id), Name: NpcNames.InstanceName(c, e, x))));
        var fought = c.Adventure!.Scenes.SelectMany(s => s.Encounter?.Enemies ?? []).Select(e => e.NpcId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var people = ContentRuntime.World(c).Npcs.Where(n => n.SceneId == c.SceneId && !fought.Contains(n.Id) && shown.Contains(n.Id)).Select(n => (new BoardSource("npc", n.Id), n.PublicName));
        ShowPieces(c, foes.Concat(people));
    }

    private void ShowPieces(Campaign c, IEnumerable<(BoardSource Source, string Name)> pieces)
    {
        if (mapCatalog.SelectedPlayerMap(c.Id, c.SceneId, SharedBoard.SelectedMapId(c)) is not { } map) return;
        SettleParty(c, map);
        BoardPoint? At(BoardEntity e) => SharedBoard.PlacementOn(e, map.Id) is { OnMap: true } p ? new(p.X, p.Y) : null;
        BoardEntity? Held(BoardSource s) => c.Board?.Entities.FirstOrDefault(e => e.Source.Kind == s.Kind && e.Source.Id == s.Id && e.Source.EncounterId == s.EncounterId);
        var missing = pieces.Where(p => Held(p.Source) is not { } held || At(held) is null).ToArray();
        if (missing.Length == 0) return;
        var taken = (c.Board?.Entities ?? []).Select(At).OfType<BoardPoint>().ToList();
        var party = (c.Board?.Entities ?? []).Where(e => e.ActorId.Length > 0).Select(At).OfType<BoardPoint>().ToArray();
        var from = party.Length == 0 ? new BoardPoint(.5, .5) : new BoardPoint(party.Average(p => p.X), party.Average(p => p.Y));
        var spawns = missing.Select(piece =>
        {
            var at = MapExits.Facing(from, taken); taken.Add(at);
            return Held(piece.Source) is { } held ? new BoardSpawn(held.Id, "creature", new("existing"), held.Appearance, at.X, at.Y)
                : new BoardSpawn("", "creature", piece.Source, new(piece.Name), at.X, at.Y);
        }).ToArray();
        SharedBoard.Execute(c, map, new(Guid.NewGuid().ToString(), c.Version, map.Id, "spawn", Spawns: spawns), narrator: true, controlPlayers: true, arrival: true);
    }

    // Null: the map is no battle map, or its ground is still unread.
    private MapFooting? Footing(MapAssetView map)
    {
        if (mapCatalog.Terrain(map) is not { } terrain) return null;
        try { return new(BoardCombat.Layout(map), terrain.Cells()); } catch (GameException) { return null; }
    }
    private MapAssetView Ground(MapAssetView map) => map with { Terrain = mapCatalog.Terrain(map)?.Cells() ?? [] };
    private MapAssetView? LayEncounter(Campaign c, ContentEncounter encounter)
    {
        if (encounter.Cells.Length > 0) return null;
        // The map on show if it holds a 5-foot grid, otherwise the place's tactical map.
        string? selected = SharedBoard.SelectedMapId(c);
        (MapAssetView Map, BoardCombatLayout Layout)? chosen = null;
        foreach (var candidate in ScenePlayerMaps(c).OrderBy(m => m.Id == selected ? 0 : m.Specification?.Purpose == "tactical" ? 1 : 2))
        {
            try { chosen = (candidate, BoardCombat.Layout(RuntimeEncounters.TacticalMap(c, candidate))); break; }
            catch (GameException) { }
        }
        if (chosen is not { } found) return null;
        var (map, layout) = found;
        map = Ground(map);
        var footing = new MapFooting(layout, map.Terrain);
        var spawns = new List<BoardSpawn>();
        (int X, int Y)? On(BoardEntity? entity) => SharedBoard.PlacementOn(entity, map.Id) is { OnMap: true } p ? footing.At(new(p.X, p.Y)) : null;
        // A piece set down before the ground was read may stand in a wall: it steps to the nearest floor.
        var fighters = (c.Board?.Entities ?? []).Where(e => e.ActorId != "" || e.Source.Kind == "enemy" && e.Source.EncounterId == encounter.Id).ToArray();
        footing.Taken.UnionWith(fighters.Select(On).OfType<(int X, int Y)>());
        foreach (var piece in fighters)
            if (On(piece) is { } stood && footing.Solid(stood))
            {
                var at = footing.Centre(footing.Take(stood));
                SharedBoard.Execute(c, map, new(Guid.NewGuid().ToString(), c.Version, map.Id, "move", piece.Id, Destination: new(at.X, at.Y)), narrator: true, controlPlayers: true);
            }
        var party = new List<(int X, int Y)>();
        foreach (var member in PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)))
        {
            var cell = On(c.Board?.Entities.FirstOrDefault(e => e.ActorId == member.Id));
            if (cell is null)
            {
                cell = footing.Take((layout.Width / 2, layout.Height / 2));
                var at = footing.Centre(cell.Value);
                spawns.Add(new("", "creature", new("player", member.Id), new(member.Character.Name), at.X, at.Y, member.Id));
            }
            footing.Taken.Add(cell.Value); party.Add(cell.Value);
        }
        var anchor = (X: (int)Math.Round(party.Average(p => p.X)), Y: (int)Math.Round(party.Average(p => p.Y)));
        double vx = (layout.Width - 1) / 2.0 - anchor.X, vy = (layout.Height - 1) / 2.0 - anchor.Y;
        var facing = Math.Abs(vx) >= Math.Abs(vy) ? (X: vx < 0 ? -1 : 1, Y: 0) : (X: 0, Y: vy < 0 ? -1 : 1);
        foreach (var enemy in encounter.Enemies)
        {
            var placed = (c.Board?.Entities ?? []).Where(e => e.Source.Kind == "enemy" && e.Source.EncounterId == encounter.Id && e.Source.Id == enemy.Id)
                .Select(On).FirstOrDefault(cell => cell is not null);
            if (placed is not null) { footing.Taken.Add(placed.Value); continue; }
            // The encounter's grid has the party at (1,2) facing +x; turn that layout toward the open side.
            int dx = enemy.X - 1, dy = enemy.Y - 2;
            var (rx, ry) = facing switch { (1, 0) => (dx, dy), (-1, 0) => (-dx, -dy), (0, 1) => (-dy, dx), _ => (dy, -dx) };
            var at = footing.Centre(footing.Take((anchor.X + rx, anchor.Y + ry)));
            spawns.Add(new("", "creature", new("enemy", enemy.Id, encounter.Id), new(NpcNames.InstanceName(c, encounter, enemy)), at.X, at.Y, ""));
        }
        if (spawns.Count > 0)
            SharedBoard.Execute(c, map, new(Guid.NewGuid().ToString(), c.Version, map.Id, "spawn", Spawns: spawns.ToArray()), narrator: true, controlPlayers: true);
        return map;
    }

    private (BoardCommandResult Result, Resolution? Resolution) ExecuteBoardCommand(Campaign c, MapAssetView map,
        BoardCommandRequest command, bool narrator = false, bool controlPlayers = false, int namingVersion = NpcNames.Version)
    {
        if (command.ExpectedMapVersion != map.Version)
            throw new GameException("stale_board_map", "地图版本或标定已变化，请重新读取后选择；不会按新网格执行旧意图。", 409);
        if (command.Operation != "move" || !CombatEngine.InCombat(c))
            return (SharedBoard.Execute(c, map, command, narrator, controlPlayers, namingVersion), null);
        SharedBoard.ValidateCommand(command);
        ContextualRolls.RequireNoPending(c);
        // Combat uses the same movement/continuation engine as the ordinary action entry.
        // It never applies a preview as a free exploration placement or changes the acting seat.
        var resolution = BoardCombat.ResolveMove(c, map, command, combat);
        string status = resolution.Status == "resolved" ? "applied" : "pending";
        return (new(status, [command.EntityId], Guid.NewGuid().ToString(), resolution.RulingId,
            resolution.Summary + " 实际落点以返回棋盘为准；未结算的预览不代表已经移动。"), resolution);
    }
}
