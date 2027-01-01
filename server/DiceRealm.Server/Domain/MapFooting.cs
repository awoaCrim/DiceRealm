namespace DiceRealm.Server.Domain;

// Where pieces can be set down on a battle map once its ground has been read: never in a wall, and on dry open floor
// rather than in water or fire when there is some close by.
public sealed class MapFooting(BoardCombatLayout layout, IEnumerable<BattleCell> ground)
{
    private const int Wade = 4;
    private readonly Dictionary<(int X, int Y), string> rough = ground.ToDictionary(t => (t.X, t.Y), t => t.Terrain);
    public HashSet<(int X, int Y)> Taken { get; } = [];
    public IEnumerable<(int X, int Y)> Fires => rough.Where(t => t.Value == "fire").Select(t => t.Key);

    public bool Solid((int X, int Y) cell) => rough.TryGetValue(cell, out string? terrain) && MapTerrain.Solid(terrain);
    public BoardPoint Centre((int X, int Y) cell) => new(
        (layout.Grid.OffsetX + (layout.FirstColumn + cell.X + .5) * layout.Grid.CellPixels) / layout.ImageWidth,
        (layout.Grid.OffsetY + (layout.FirstRow + cell.Y + .5) * layout.Grid.CellPixels) / layout.ImageHeight);
    public (int X, int Y)? At(BoardPoint point)
    {
        try { return BoardCombat.NormalizedToGrid(layout, point); } catch (GameException) { return null; }
    }

    // The free cell nearest to the one wanted, taken from then on.
    public (int X, int Y) Take((int X, int Y) want)
    {
        want = (Math.Clamp(want.X, 0, layout.Width - 1), Math.Clamp(want.Y, 0, layout.Height - 1));
        ((int X, int Y) Cell, int Away)? wet = null;
        for (int r = 0; r < Math.Max(layout.Width, layout.Height) && (wet is null || r < wet.Value.Away + Wade); r++)
            // Straight across before the corners: who was meant to stand far off does not end up nearer than need be.
            foreach (var (dx, dy) in Ring(r).OrderBy(d => d.X * d.X + d.Y * d.Y))
            {
                var cell = (X: want.X + dx, Y: want.Y + dy);
                if (cell.X < 0 || cell.Y < 0 || cell.X >= layout.Width || cell.Y >= layout.Height || Taken.Contains(cell) || Solid(cell)) continue;
                if (!rough.ContainsKey(cell)) { Taken.Add(cell); return cell; }
                wet ??= (cell, r);
            }
        if (wet is not { } last) throw new GameException("board_combat_bounds", "战术图放不下这场遭遇的全部参与者。", 409);
        Taken.Add(last.Cell); return last.Cell;
    }
    private static IEnumerable<(int X, int Y)> Ring(int r) => from y in Enumerable.Range(-r, 2 * r + 1) from x in Enumerable.Range(-r, 2 * r + 1)
        where Math.Max(Math.Abs(x), Math.Abs(y)) == r select (x, y);
}
