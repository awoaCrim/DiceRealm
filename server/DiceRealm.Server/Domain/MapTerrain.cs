using System.Text.Json;

namespace DiceRealm.Server.Domain;

// The ground of a drawn battle map, read off the picture once: a row of the grid is a line, a square is a sign. It belongs to
// the picture and its grid, so every room that uses the same picture has it.
public sealed record MapTerrain(double CellPixels, double OffsetX, double OffsetY, int Width, int Height, string[] Rows)
{
    // "gap": a pit, a chasm. Nobody walks there, and it hides nobody.
    private static readonly Dictionary<char, string> Signs = new()
    { ['#'] = "blocked", ['o'] = "three-quarters-cover", ['-'] = "half-cover", ['~'] = "difficult", ['_'] = "gap", ['^'] = "fire", ['*'] = "topple" };
    public static readonly string[] Kinds = [.. Signs.Values];
    public static bool Solid(string terrain) => terrain is not ("difficult" or "fire");

    public static string Request(int width, int height) => $"""
        这是一张从正上方看的战斗地图，上面叠了 {width} 列 × {height} 行的方格，每格 5 尺，格子左上角写着“列,行”。
        把每一格用一个字符记下。先看大块：水面、岩壁、树丛、道路各占哪些格，整块填上，再补上零散的东西。看一眼定下来就写，不逐格推敲；拿不准的格子记 .
        逐格的字符：
        . 能站人、好走的地面：地板、门口、通道、楼梯、地毯、稻草、路、草地、平地
        # 站不了人、也看不过去：墙、岩体、峭壁、房屋、图外的黑边或白边
        o 站不了人、能挡住大半个身子：柱子、树干、书架、叠高的箱子、铁栅
        - 站不了人、只挡得住下半身：床、桌子、柜台、木桶、单只箱子、矮墙、井沿
        ~ 走得过去但费力：水、碎石堆、密实的灌木和树丛、烂泥、残骸
        _ 深坑、裂隙、悬崖外：走不过去，但不挡视线
        ^ 火：火堆、火盆、炉火、熔岩，踩进去会烧伤
        * 站不了人、一推就倒能砸到人的一堆：摞高的木桶、酒桶架、叠高的货箱、松动的柴堆石堆
        画成斜视角时，墙面、崖壁、岩石的立面都站不了人，记 #；上下两层之间只有楼梯和坡道能走，崖沿那一排格也记 #。
        一格里有几样东西时，按占得最多的算；墙只擦到格子边缘的，仍算地面。出入口和通道要留通，不要封死。
        只输出 JSON：{"{"}"rows":["第0行的{width}个字符", …共{height}行]{"}"}
        """;

    // Null: not what was asked for, or a picture nobody could fight on.
    public static MapTerrain? Read(string reply, BoardCombatLayout layout)
    {
        int from = reply.IndexOf('{'), to = reply.LastIndexOf('}');
        if (from < 0 || to < from) return null;
        string[] rows;
        try
        {
            using var document = JsonDocument.Parse(reply[from..(to + 1)]);
            rows = [.. document.RootElement.GetProperty("rows").EnumerateArray().Select(r => r.GetString() ?? "")];
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
        if (rows.Length != layout.Height || rows.Any(r => r.Length != layout.Width || r.Any(ch => ch != '.' && !Signs.ContainsKey(ch)))) return null;
        var terrain = new MapTerrain(layout.Grid.CellPixels, layout.Grid.OffsetX, layout.Grid.OffsetY, layout.Width, layout.Height, rows);
        var floor = terrain.Floor();
        // A quarter of the picture at least, and room for both sides, hangs together.
        if (floor.Count < Math.Max(12, layout.Width * layout.Height / 4)) return null;
        // What cannot be reached from there is no place to stand.
        return terrain with { Rows = [.. rows.Select((row, y) => string.Concat(row.Select((ch, x) => ch is '.' or '~' or '^' && !floor.Contains((x, y)) ? '#' : ch)))] };
    }
    public bool Fits(BoardCombatLayout layout) => Width == layout.Width && Height == layout.Height && Rows.Length == Height && Rows.All(r => r.Length == Width) &&
        Math.Abs(CellPixels - layout.Grid.CellPixels) < 1e-6 && Math.Abs(OffsetX - layout.Grid.OffsetX) < 1e-6 && Math.Abs(OffsetY - layout.Grid.OffsetY) < 1e-6;
    public BattleCell[] Cells() => [.. Rows.SelectMany((row, y) => row.Select((ch, x) => (ch, x)).Where(s => Signs.ContainsKey(s.ch)).Select(s => new BattleCell(s.x, y, Signs[s.ch])))];

    // The ground as a fight stands on it. Where somebody stands is floor whatever the reading says, and so is the straight way
    // from there to other floor. When no floor reaches the picture's edge a door was missed: the way in is behind whichever of
    // the party stands nearest an edge, and it is the way out again.
    public static BattleCell[] Around(BattleCell[] cells, int width, int height, IEnumerable<CombatUnit> units)
    {
        var solid = cells.Where(cell => Solid(cell.Terrain)).Select(cell => (cell.X, cell.Y)).ToHashSet();
        if (solid.Count == 0) return cells;
        var shut = new HashSet<(int X, int Y)>(solid); var here = units.Where(u => !u.Withdrawn).ToArray();
        bool Floor(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && !shut.Contains((x, y));
        foreach (var u in here.Where(u => shut.Contains((u.X, u.Y))))
        {
            shut.Remove((u.X, u.Y));
            var near = Enumerable.Range(0, width).SelectMany(x => Enumerable.Range(0, height).Select(y => (X: x, Y: y))).Where(p => !solid.Contains(p))
                .OrderBy(p => Math.Max(Math.Abs(p.X - u.X), Math.Abs(p.Y - u.Y))).ThenBy(p => Math.Abs(p.X - u.X) + Math.Abs(p.Y - u.Y)).First();
            // Square by square and never cornerwise: a corner between two walls is no way through.
            for (var (x, y) = (u.X, u.Y); (x, y) != (near.X, near.Y);) { if (x != near.X) x += Math.Sign(near.X - x); else y += Math.Sign(near.Y - y); shut.Remove((x, y)); }
        }
        bool open = Enumerable.Range(0, width).Any(x => Floor(x, 0) || Floor(x, height - 1)) || Enumerable.Range(0, height).Any(y => Floor(0, y) || Floor(width - 1, y));
        if (!open && here.Where(u => u.Team != "enemy").SelectMany(u => new[] { (u, Dx: -1, Dy: 0, Away: u.X), (u, Dx: 1, Dy: 0, Away: width - 1 - u.X), (u, Dx: 0, Dy: -1, Away: u.Y), (u, Dx: 0, Dy: 1, Away: height - 1 - u.Y) })
            .OrderBy(way => way.Away).Select(way => ((CombatUnit U, int Dx, int Dy, int Away)?)(way.u, way.Dx, way.Dy, way.Away)).FirstOrDefault() is { } door)
            for (int step = 1; step <= door.Away; step++) shut.Remove((door.U.X + door.Dx * step, door.U.Y + door.Dy * step));
        return [.. cells.Where(cell => !solid.Contains((cell.X, cell.Y)) || shut.Contains((cell.X, cell.Y)))];
    }

    // For the host of a fight: the same squares as lines of signs.
    public static object? Drawn(BattleCell[] cells, int width, int height) => cells.Length == 0 ? null : new
    {
        rows = Enumerable.Range(0, height).Select(y => string.Concat(Enumerable.Range(0, width).Select(x =>
            cells.FirstOrDefault(cell => cell.X == x && cell.Y == y) is { } cell ? Signs.First(s => s.Value == cell.Terrain).Key : '.'))).ToArray(),
        signs = "第y行第x个字符：. 平地，# 墙，o 四分之三掩护，- 半掩护，~ 困难地形，_ 深坑边缘外，^ 火，* 能推倒的杂物堆"
    };

    // The largest stretch of ground one can walk without crossing a wall or its corner.
    private HashSet<(int X, int Y)> Floor()
    {
        var ground = new CombatState { Width = Width, Height = Height, Cells = Cells() };
        var solid = ground.Cells.Where(cell => Solid(cell.Terrain)).Select(cell => (cell.X, cell.Y)).ToHashSet();
        var left = Enumerable.Range(0, Height).SelectMany(y => Enumerable.Range(0, Width).Select(x => (X: x, Y: y))).Where(xy => !solid.Contains(xy)).ToHashSet();
        var best = new HashSet<(int, int)>();
        while (left.Count > 0)
        {
            var part = new HashSet<(int X, int Y)> { left.First() }; var next = new Queue<(int X, int Y)>(part);
            while (next.TryDequeue(out var at))
                foreach (var step in left.Where(to => !part.Contains(to) && CombatGeometry.Adjacent(ground, at.X, at.Y, to.X, to.Y)).ToArray()) { part.Add(step); next.Enqueue(step); }
            left.ExceptWith(part);
            if (part.Count > best.Count) best = part;
        }
        return best;
    }
}
