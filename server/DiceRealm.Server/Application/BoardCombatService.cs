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
        // On a map of a town or a country a person would stand as tall as three houses, and in no place anybody knows: it shows where
        // the party is, not who is in the room with it.
        if (map.Purpose is "region" or "settlement" || Standing(c, map, 0, 1) is null) return;
        // On an overview of many places a room is no larger than a few pieces, and nobody knows its walls: only who travels along is
        // there, in one row with the party on the mark.
        bool overview = Overview(map);
        if (overview) pieces = pieces.Where(p => p.Source.Kind == "npc" && Companions.With(c, p.Source.Id));
        BoardPoint? At(BoardEntity e) => SharedBoard.PlacementOn(e, map.Id) is { OnMap: true } p ? new(p.X, p.Y) : null;
        BoardEntity? Held(BoardSource s) => c.Board?.Entities.FirstOrDefault(e => e.Source.Kind == s.Kind && e.Source.Id == s.Id && e.Source.EncounterId == s.EncounterId);
        var missing = pieces.Where(p => Held(p.Source) is not { } held || At(held) is null).ToArray();
        if (missing.Length == 0) return;
        var taken = (c.Board?.Entities ?? []).Select(At).OfType<BoardPoint>().ToList();
        var party = (c.Board?.Entities ?? []).Where(e => e.ActorId.Length > 0).Select(At).OfType<BoardPoint>().ToArray();
        var from = party.Length == 0 ? new BoardPoint(.5, .5) : new BoardPoint(party.Average(p => p.X), party.Average(p => p.Y));
        // A band that is seen before it is fought stands where the adventure has it, as it would when the fight began.
        var ground = missing.Any(p => p.Source.Kind == "enemy") ? BattleGround(c, map) : null;
        if (ground is { } open) foreach (var at in taken) if (open.Footing.At(at) is { } cell) open.Footing.Taken.Add(cell);
        var ranks = ground is { } laid ? party.Select(laid.Footing.At).OfType<(int X, int Y)>().ToArray() : [];
        BoardPoint? Written(BoardSource source) => ground is { } g && Posted(c, source, ranks, g.Layout) is { } post ? g.Footing.Centre(g.Footing.Take(post)) : null;
        BoardPoint? Row() => Enumerable.Range(party.Length, 12).Select(i => Standing(c, map, i, Math.Max(1, party.Length))).FirstOrDefault(p => p is not null && taken.All(t => Math.Abs(t.X - p.X) > .045 || Math.Abs(t.Y - p.Y) > .045));
        var spawns = missing.Select(piece =>
        {
            var at = Written(piece.Source) ?? (overview ? Row() : null) ?? MapExits.Facing(from, taken); taken.Add(at);
            return Held(piece.Source) is { } held ? new BoardSpawn(held.Id, "creature", new("existing"), held.Appearance, at.X, at.Y)
                : new BoardSpawn("", "creature", piece.Source, new(piece.Name), at.X, at.Y);
        }).ToArray();
        SharedBoard.Execute(c, map, new(Guid.NewGuid().ToString(), c.Version, map.Id, "spawn", Spawns: spawns), narrator: true, controlPlayers: true, arrival: true);
    }

    // Where the adventure has this foe stand, seen from where the party does.
    private static (int X, int Y)? Posted(Campaign c, BoardSource source, (int X, int Y)[] party, BoardCombatLayout layout) => party.Length > 0 && source.Kind == "enemy" &&
        c.Adventure?.Scenes.Select(s => s.Encounter).FirstOrDefault(e => e?.Id == source.EncounterId && e.Cells.Length == 0)?.Enemies.FirstOrDefault(e => e.Id == source.Id) is { } enemy
            ? Post(enemy, party, layout) : null;

    // The party has been away. Whoever the last talk or fight left right where it now comes in is back at their post, also when the
    // matter was settled by a deal; anybody further off is where the story last had them, and those who gave themselves up stay put.
    private void BackToPosts(Campaign c)
    {
        var close = (Standing(c) ?? []).Where(s => s.Feet <= 10).Select(s => s.Who).ToHashSet(StringComparer.Ordinal);
        Walk(c, [.. (c.Board?.Entities ?? []).Where(e => e.Source.Kind == "enemy" && close.Contains(e.Appearance.Name) && ContentRuntime.FindEncounter(c, e.Source.EncounterId) is { } band &&
            e.Statistics?.Surrendered != true && band.Enemies.FirstOrDefault(x => x.Id == e.Source.Id) is { } foe && !NpcNames.Fallen(c, band, foe)).Select(e => new HarnessMoved([e.Id], "post"))]);
    }

    internal static readonly string[] Directions = ["stays", "away", "front", "back", "fire", "post", "entrance"];
    // Who stands on this map's squares while no fight is on; null where nobody can be set beside anybody.
    private string[]? Walkers(Campaign c)
    {
        if (CombatEngine.InCombat(c) || c.Board is not { } board || mapCatalog.SelectedPlayerMap(c.Id, c.SceneId, SharedBoard.SelectedMapId(c)) is not { } map || BattleGround(c, map) is null) return null;
        var names = board.Entities.Where(e => SharedBoard.CanView(c, e, true) && SharedBoard.PlacementOn(e, map.Id) is { OnMap: true } &&
            !(e.ActorId.Length > 0 ? GameLifecycle.Dead(c, e.ActorId) : e.Source.Kind == "enemy" && ContentRuntime.FindEncounter(c, e.Source.EncounterId) is { } band &&
                band.Enemies.FirstOrDefault(x => x.Id == e.Source.Id) is { } foe && NpcNames.Fallen(c, band, foe)))
            .Select(e => e.Appearance.Name).Distinct(StringComparer.Ordinal).ToArray();
        return names.Length > 1 ? names : null;
    }

    // Where each of them stands, in the words the host moves them with (Directions): what is within a square of them, and how far
    // from whoever speaks. The coordinates say neither where the fire is nor who is beside whom.
    private HarnessStanding[]? Standing(Campaign c)
    {
        if (Walkers(c) is not { } names || mapCatalog.SelectedPlayerMap(c.Id, c.SceneId, SharedBoard.SelectedMapId(c)) is not { } map || BattleGround(c, map) is not { } ground) return null;
        var footing = ground.Footing;
        var cells = c.Board!.Entities.Where(e => names.Contains(e.Appearance.Name) && SharedBoard.CanView(c, e, true) && SharedBoard.PlacementOn(e, map.Id) is { OnMap: true })
            .Select(e => (e.ActorId, Name: e.Appearance.Name, At: SharedBoard.PlacementOn(e, map.Id) is { } p ? footing.At(new(p.X, p.Y)) : null))
            .Where(e => e.At is not null).Select(e => (e.ActorId, e.Name, At: e.At!.Value)).DistinctBy(e => e.Name).ToArray();
        static int Squares((int X, int Y) a, (int X, int Y) b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        var self = cells.Where(e => e.ActorId == c.ActingActorId).Select(e => ((int X, int Y)?)e.At).FirstOrDefault();
        var door = Entrance(c, map) is { } way ? footing.At(MapExits.Arrival(way, 0, 1)) : null;
        return [.. cells.Select(e => new HarnessStanding(e.Name,
            [.. footing.Fires.Any(f => Squares(f, e.At) <= 1) ? ["fire"] : Array.Empty<string>(), .. door is { } d && Squares(d, e.At) <= 1 ? ["entrance"] : Array.Empty<string>(),
                .. cells.Where(o => o.Name != e.Name && Squares(o.At, e.At) <= 1).Select(o => o.Name)],
            self is { } from && e.ActorId != c.ActingActorId ? Squares(from, e.At) * 5 : null))];
    }

    // Whom the story has walking about the room: their pieces go along. The host says next to whom, or one of a few plain
    // directions, and the engine finds the square. In a fight the rules move people, and on a map without squares nobody can be
    // set beside anybody; a name that has no piece here moves nothing, and never holds up the passage it came with.
    private void Walk(Campaign c, HarnessMoved[]? moved)
    {
        if (moved is not { Length: > 0 } || CombatEngine.InCombat(c) || c.Board is not { } board) return;
        if (mapCatalog.SelectedPlayerMap(c.Id, c.SceneId, SharedBoard.SelectedMapId(c)) is not { } map || BattleGround(c, map) is not { } ground) return;
        SettleParty(c, map);
        var (layout, footing) = ground;
        var cells = new Dictionary<string, (BoardEntity Piece, (int X, int Y) At)>(StringComparer.Ordinal);
        foreach (var e in board.Entities.Where(e => SharedBoard.CanView(c, e, true)))
            if (SharedBoard.PlacementOn(e, map.Id) is { OnMap: true } p && footing.At(new(p.X, p.Y)) is { } stands) cells[e.Id] = (e, stands);
        footing.Taken.UnionWith(cells.Values.Select(x => x.At));
        string? Piece(string said) => cells.Values.Select(x => x.Piece).FirstOrDefault(e => e.Id == said || e.ActorId == said || e.Appearance.Name == said)?.Id;
        // Away from the other side: four squares more between them, or toward the open middle when they stand on one spot.
        (int X, int Y)? Away(BoardEntity piece, (int X, int Y) from)
        {
            var others = cells.Values.Where(x => x.Piece.ActorId.Length > 0 != piece.ActorId.Length > 0).Select(x => x.At).ToArray();
            if (others.Length == 0) return null;
            double dx = from.X - others.Average(o => o.X), dy = from.Y - others.Average(o => o.Y);
            if (Math.Abs(dx) + Math.Abs(dy) < .5) (dx, dy) = (layout.Width / 2.0 - from.X, layout.Height / 2.0 - from.Y);
            double far = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            return ((int)Math.Round(from.X + dx / far * 4), (int)Math.Round(from.Y + dy / far * 4));
        }
        // Before or behind their own side as the nearest foe sees it: one square past whoever of those close by stands furthest that way.
        (int X, int Y)? Rank(BoardEntity piece, (int X, int Y) from, int way)
        {
            bool Foe(BoardEntity e) => e.Source.Kind == "enemy";
            var own = cells.Values.Where(x => x.Piece.Id != piece.Id && Foe(x.Piece) == Foe(piece) && Math.Max(Math.Abs(x.At.X - from.X), Math.Abs(x.At.Y - from.Y)) <= 6).Select(x => x.At).ToArray();
            var against = cells.Values.Where(x => Foe(x.Piece) != Foe(piece)).Select(x => x.At).ToArray();
            if (own.Length == 0 || against.Length == 0) return null;
            double cx = own.Average(o => o.X), cy = own.Average(o => o.Y);
            var foe = against.MinBy(o => (o.X - cx) * (o.X - cx) + (o.Y - cy) * (o.Y - cy));
            double dx = foe.X - cx, dy = foe.Y - cy, far = Math.Sqrt(dx * dx + dy * dy);
            if (far < .5) return null;
            (dx, dy) = (dx / far * way, dy / far * way);
            double reach = own.Max(o => (o.X - cx) * dx + (o.Y - cy) * dy) + 1;
            return ((int)Math.Round(cx + dx * reach), (int)Math.Round(cy + dy * reach));
        }
        var spawns = new List<BoardSpawn>();
        // Who stands before or behind the others does so once the others have walked.
        foreach (var step in moved.Where(m => m is { Who: not null, To: not null }).SelectMany(m => m.Who.OfType<string>().Select(who => (Who: who, m.To))).OrderBy(m => m.To.Trim() is "front" or "back"))
        {
            if (Piece(step.Who.Trim()) is not { } id || spawns.Any(s => s.ExistingId == id)) continue;
            var (piece, from) = cells[id]; string to = step.To.Trim();
            (int X, int Y)? want = to switch
            {
                "away" => Away(piece, from),
                "front" => Rank(piece, from, 1),
                "back" => Rank(piece, from, -1),
                "post" => Posted(c, piece.Source, [.. cells.Values.Where(x => x.Piece.ActorId.Length > 0).Select(x => x.At)], layout),
                "fire" => footing.Fires.OrderBy(f => (f.X - from.X) * (f.X - from.X) + (f.Y - from.Y) * (f.Y - from.Y)).Select(f => ((int X, int Y)?)f).FirstOrDefault(),
                "entrance" => Entrance(c, map) is { } door ? footing.At(MapExits.Arrival(door, 0, 1)) : null,
                _ => Piece(to) is { } beside && beside != id ? cells[beside].At : null
            };
            if (want is not { } goal) continue;
            footing.Taken.Remove(from);
            var cell = footing.Take(goal); cells[id] = (piece, cell);
            var at = footing.Centre(cell);
            spawns.Add(new(piece.Id, "creature", new("existing"), piece.Appearance, at.X, at.Y));
        }
        if (spawns.Count > 0)
            SharedBoard.Execute(c, map, new(Guid.NewGuid().ToString(), c.Version, map.Id, "spawn", Spawns: [.. spawns]), narrator: true, controlPlayers: true, arrival: true);
    }

    // The squares of a map fights are fought on; null for any other map.
    private (BoardCombatLayout Layout, MapFooting Footing)? BattleGround(Campaign c, MapAssetView map)
    {
        try { var layout = BoardCombat.Layout(RuntimeEncounters.TacticalMap(c, map)); return (layout, new(layout, Ground(map).Terrain)); }
        catch (GameException) { return null; }
    }
    // The encounter's grid has the party at (1,2) facing +x; that layout is turned from the party toward the open side of the map.
    private static (int X, int Y) Post(ContentEnemy enemy, (int X, int Y)[] party, BoardCombatLayout layout)
    {
        var anchor = (X: (int)Math.Round(party.Average(p => p.X)), Y: (int)Math.Round(party.Average(p => p.Y)));
        double vx = (layout.Width - 1) / 2.0 - anchor.X, vy = (layout.Height - 1) / 2.0 - anchor.Y;
        var facing = Math.Abs(vx) >= Math.Abs(vy) ? (X: vx < 0 ? -1 : 1, Y: 0) : (X: 0, Y: vy < 0 ? -1 : 1);
        int dx = enemy.X - 1, dy = enemy.Y - 2;
        var (rx, ry) = facing switch { (1, 0) => (dx, dy), (-1, 0) => (-dx, -dy), (0, 1) => (-dy, dx), _ => (dy, -dx) };
        return (anchor.X + rx, anchor.Y + ry);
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
        var ranks = party.ToArray();
        foreach (var enemy in encounter.Enemies.Where(e => !EscapedFoes.Away(c, encounter.Id, e.Id)))
        {
            var placed = (c.Board?.Entities ?? []).Where(e => e.Source.Kind == "enemy" && e.Source.EncounterId == encounter.Id && e.Source.Id == enemy.Id)
                .Select(On).FirstOrDefault(cell => cell is not null);
            if (placed is not null) { footing.Taken.Add(placed.Value); continue; }
            var at = footing.Centre(footing.Take(Post(enemy, ranks, layout)));
            // One who had run and is back is the one who ran, with the wounds it took along.
            spawns.Add(NpcNames.Piece(c, encounter, enemy) is { } back && SharedBoard.PlacementOn(back, map.Id) is { OnMap: false } && !NpcNames.Fallen(c, encounter, enemy)
                ? new(back.Id, "creature", new("existing"), back.Appearance, at.X, at.Y, "")
                : new("", "creature", new("enemy", enemy.Id, encounter.Id), new(NpcNames.InstanceName(c, encounter, enemy)), at.X, at.Y, ""));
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
