namespace DiceRealm.Server.Domain;

// Shapes that leave the caster, listed cell by cell (5-foot cells).
public sealed partial class StandardCombatEngine
{
    private static readonly (int X, int Y)[] Directions = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];
    private static int[][] Block(int x, int y, int size) => (from dy in Enumerable.Range(0, size) from dx in Enumerable.Range(0, size) select new[] { x + dx, y + dy }).ToArray();
    // A cube of n cells with one face on the caster: n positions along each side, one on each corner.
    private static IEnumerable<int[][]> CubePlacements(CombatUnit p, int n)
    {
        foreach (var (dx, dy) in Directions)
        {
            if (dx != 0 && dy != 0) { yield return Block(dx > 0 ? p.X + 1 : p.X - n, dy > 0 ? p.Y + 1 : p.Y - n, n); continue; }
            for (int shift = 1 - n; shift <= 0; shift++)
                yield return dx != 0 ? Block(dx > 0 ? p.X + 1 : p.X - n, p.Y + shift, n) : Block(p.X + shift, dy > 0 ? p.Y + 1 : p.Y - n, n);
        }
    }
}
