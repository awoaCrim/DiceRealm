namespace DiceRealm.Server.Domain;

// Explicit arena policy: flat 5-foot cells, centre-to-centre segments, including touched
// obstacle edges. No hidden elevation, darkness or three-dimensional geometry is inferred.
public static class CombatGeometry
{
    public static bool Inside(CombatState b, int x, int y) => x >= 0 && y >= 0 && x < b.Width && y < b.Height;
    public static bool Obstacle(CombatState b, int x, int y) => b.Cells.Any(c => c.X == x && c.Y == y &&
        MapTerrain.Solid(c.Terrain)) || Walls(b).Any(w => w.Blocks && w.Cells.Any(xy => xy[0] == x && xy[1] == y));
    // Wall of Force and Wall of Stone stop movement and give total cover; Blade Barrier gives three-quarters.
    private static IEnumerable<(int[][] Cells, bool Blocks, int Cover)> Walls(CombatState b) => (b.Standard?.Zones ?? [])
        .Select(z => (z, SpellCards.Get(z.SpellId))).Where(x => x.Item2.ZoneBlocks || x.Item2.ZoneCover > 0)
        .Select(x => (x.z.Cells, x.Item2.ZoneBlocks, x.Item2.ZoneBlocks ? 99 : x.Item2.ZoneCover));
    // Wind Wall: a ranged weapon attack across it misses.
    public static bool Deflected(CombatState b, CombatUnit a, CombatUnit z) => (b.Standard?.Zones ?? []).Any(w => SpellCards.Get(w.SpellId).ZoneDeflects &&
        w.Cells.Any(xy => Crosses(a.X, a.Y, z.X, z.Y, xy[0], xy[1])));
    // On different sides: the enemy's, or the party's with its allies and the foes a spell has turned (Dominate Person).
    public static bool Hostile(CombatUnit u) => u.Team == "enemy" && u.Standard?.Yielded != true && u.Standard?.Holds.Any(h => h.Mods?.Turned == true) != true;
    public static bool Opposed(CombatUnit a, CombatUnit z) => a.Standard?.Yielded != true && z.Standard?.Yielded != true && Hostile(a) != Hostile(z);
    public static int Distance(CombatUnit a, CombatUnit z) => Math.Max(Math.Abs(a.X - z.X), Math.Abs(a.Y - z.Y)) * 5;
    public static bool Adjacent(CombatState b, int x, int y, int nx, int ny) =>
        Math.Max(Math.Abs(nx - x), Math.Abs(ny - y)) == 1 && Inside(b, nx, ny) && !Obstacle(b, nx, ny) &&
        (x == nx || y == ny || !Obstacle(b, nx, y) && !Obstacle(b, x, ny));
    // Levitate: one held aloft and one on the ground can't reach each other.
    private static bool Aloft(CombatUnit u) => u.Standard?.Holds.Any(h => h.Mods?.Aloft == true) == true;
    // A blade goes past what a foot can't step over: a low thing at the corner between two foes is cover, only a wall parts them.
    public static bool Reach(CombatState b, CombatUnit a, CombatUnit z) => Distance(a, z) == 5 && Aloft(a) == Aloft(z) && Cover(b, a, z) != 99;
    // Reach beyond 5 feet (Reach weapons): any clear line within the distance.
    public static bool Reach(CombatState b, CombatUnit a, CombatUnit z, int feet) => feet <= 5 ? Reach(b, a, z) :
        Distance(a, z) == 5 ? Reach(b, a, z) : Distance(a, z) <= feet && Aloft(a) == Aloft(z) && Cover(b, a, z) != 99;
    public static int Cover(CombatState b, CombatUnit a, CombatUnit z)
    {
        int degree = 0;
        foreach (var cell in b.Cells)
        {
            if (!Crosses(a.X, a.Y, z.X, z.Y, cell.X, cell.Y)) continue;
            degree = Math.Max(degree, cell.Terrain switch { "blocked" => 99, "half-cover" or "topple" => 2, "three-quarters-cover" => 5, _ => 0 });
        }
        foreach (var wall in Walls(b))
            if (wall.Cells.Any(xy => Crosses(a.X, a.Y, z.X, z.Y, xy[0], xy[1]))) degree = Math.Max(degree, wall.Cover);
        // One who lies in wait keeps out of the line: cover from nowhere would tell of them.
        if (degree < 2 && b.Units.Any(u => u.Id != a.Id && u.Id != z.Id && !u.Withdrawn && u.Standard?.Dead != true && !StandardCombatEngine.Lurks(u) &&
            Crosses(a.X, a.Y, z.X, z.Y, u.X, u.Y, corner: false))) degree = 2;
        return degree;
    }
    // Whether the straight line between two spaces' centres meets this one. Only touching its corner counts for an obstacle, never
    // for a creature: one beside two that stand diagonally adjacent is not between them.
    internal static bool Crosses(int ax, int ay, int zx, int zy, int x, int y, bool corner = true)
    {
        if (ax == x && ay == y || zx == x && zy == y) return false;
        double first = 0, last = 1;
        bool Clip(double start, double delta, double min, double max)
        {
            if (delta == 0) return start >= min && start <= max;
            double a = (min - start) / delta, z = (max - start) / delta;
            if (a > z) (a, z) = (z, a);
            first = Math.Max(first, a); last = Math.Min(last, z);
            return first <= last;
        }
        return Clip(ax, zx - ax, x - .5, x + .5) && Clip(ay, zy - ay, y - .5, y + .5) && (corner || last - first > 1e-9);
    }
    public static IEnumerable<(int X, int Y)> Steps(CombatState b, CombatUnit u)
    {
        for (int y = u.Y - 1; y <= u.Y + 1; y++)
        for (int x = u.X - 1; x <= u.X + 1; x++)
            if (Adjacent(b, u.X, u.Y, x, y) && !Occupants(b, u, x, y).Any() && !Shut(b, u, x, y))
                yield return (x, y);
    }
    // The living creatures whose space this is, other than the one asking. The party is told of nobody who lies in wait: that
    // space looks free, costs what free ground costs, and whoever steps on it is stopped there (StandardCombatEngine.Blunder).
    public static IEnumerable<CombatUnit> Occupants(CombatState b, CombatUnit u, int x, int y) =>
        b.Units.Where(z => z.Id != u.Id && !z.Withdrawn && z.Standard?.Dead != true && z.X == x && z.Y == y && (u.Team == "enemy" || !StandardCombatEngine.LurksFrom(z, u.Id)));
    // The end of its chain, and Antilife Shell: a step across its edge, for one it doesn't admit.
    private static bool Shut(CombatState b, CombatUnit u, int x, int y) => u.Standard?.Tether is { } t && Math.Max(Math.Abs(x - t.X), Math.Abs(y - t.Y)) * 5 > t.Feet || b.Standard?.Zones.Any(z => z.Admits is { } admits && !admits.Contains(u.Id) &&
        z.Cells.Any(xy => xy[0] == x && xy[1] == y) != z.Cells.Any(xy => xy[0] == u.X && xy[1] == u.Y)) == true;
    // Spirit Guardians halves the Speed of the caster's foes in it: Difficult Terrain for them.
    // So is the space of any creature but an ally or a Tiny one. Freedom of Movement and flight: Difficult Terrain costs nothing extra.
    public static int StepCost(CombatState b, CombatUnit u, int x, int y) =>
        (u.Standard?.Holds.Any(h => h.Mods?.Unhindered == true || h.Mods?.Fly > 0) == true ? 5 :
        Math.Max(CombatEngine.StepCost(b, x, y), Occupants(b, u, x, y).Any(z => Opposed(z, u) && z.Standard?.Tiny != true) || b.Standard?.Zones.Any(z => SpellCards.Get(z.SpellId).ZoneSlow && z.Cells.Any(xy => xy[0] == x && xy[1] == y) &&
            b.Units.FirstOrDefault(caster => caster.Id == z.CasterId) is { } caster && Opposed(caster, u)) == true ||
            // Conjure Minor Elementals: the ground around its caster.
            b.Units.Any(o => !o.Withdrawn && o.Standard?.Dead != true && Opposed(o, u) && o.Standard?.Holds.Any(h => h.Mods?.Mire > 0 && Distance(o, new CombatUnit { X = x, Y = y }) <= h.Mods.Mire) == true)
            ? 10 : 5)) +
        // Crawling, and dragging a creature it has grappled, cost a foot more for each foot.
        (u.Standard!.Conditions.Contains("Prone") ? 5 : 0) + (b.Units.Any(o => o.Standard?.Holds.Any(h => h.SourceId == u.Id && h.Action == StandardCombatEngine.GrappleAction) == true) ? 5 : 0);
    // The cheapest way to a free space that is a goal; of equal ones, the one through the fewest creatures, then the
    // straightest. "through" says whose space it may cross.
    public static List<(int X, int Y)> Path(CombatState b, CombatUnit u, Func<int, int, bool> goal, Func<CombatUnit, bool> through,
        Func<(int X, int Y), (int X, int Y), bool>? avoid = null)
    {
        var start = (u.X, u.Y);
        var distances = new Dictionary<(int, int), (int Cost, int Bends)> { [start] = (0, 0) };
        var prior = new Dictionary<(int, int), (int, int)>();
        var queue = new PriorityQueue<(int X, int Y), (int Cost, int Bends, int Order)>();
        int order = 0;
        queue.Enqueue(start, (0, 0, order++));
        while (queue.TryDequeue(out var cell, out var priority))
        {
            if ((priority.Cost, priority.Bends) != distances[cell]) continue;
            if (goal(cell.X, cell.Y) && (cell == start || !Occupants(b, u, cell.X, cell.Y).Any()))
            {
                var result = new List<(int, int)>();
                while (cell != start) { result.Add(cell); cell = prior[cell]; }
                result.Reverse(); return result;
            }
            var cursor = new CombatUnit { Id = u.Id, X = cell.X, Y = cell.Y, Standard = u.Standard };
            for (int y = cell.Y - 1; y <= cell.Y + 1; y++)
            for (int x = cell.X - 1; x <= cell.X + 1; x++)
            {
                var next = (X: x, Y: y);
                if (!Adjacent(b, cell.X, cell.Y, x, y) || Shut(b, cursor, x, y)) continue;
                var there = Occupants(b, u, x, y).ToArray();
                if (!there.All(through) || avoid?.Invoke(cell, next) == true) continue;
                // Nobody walks through a fire while there is a way round it.
                var cost = (Cost: priority.Cost + StepCost(b, u, x, y) + (b.Cells.Any(s => s.X == x && s.Y == y && s.Terrain == "fire") ? 100 : 0), Bends: priority.Bends + 1000 * there.Length + (x != cell.X && y != cell.Y ? 1 : 0));
                if (distances.TryGetValue(next, out var old) && cost.CompareTo(old) >= 0) continue;
                distances[next] = cost; prior[next] = cell; queue.Enqueue(next, (cost.Cost, cost.Bends, order++));
            }
        }
        return [];
    }
}
