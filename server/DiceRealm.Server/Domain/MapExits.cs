namespace DiceRealm.Server.Domain;

// Where each known route leaves a scene's map. The engine assigns the spots when the map is specified,
// the image is drawn to match, and arrivals are set down there: nobody picks a place by hand. An exit whose side
// the adventure gives leaves on that side (north is up); the others take the spots left over.
public static class MapExits
{
    private static readonly (BoardPoint Point, string Words)[] Spots =
    [
        (new(0.06, 0.5), "左边缘中部"), (new(0.94, 0.5), "右边缘中部"), (new(0.5, 0.06), "上边缘中部"), (new(0.5, 0.94), "下边缘中部"),
        (new(0.06, 0.2), "左边缘偏上"), (new(0.94, 0.8), "右边缘偏下"), (new(0.06, 0.8), "左边缘偏下"), (new(0.94, 0.2), "右边缘偏上"),
        (new(0.2, 0.06), "上边缘偏左"), (new(0.8, 0.94), "下边缘偏右"), (new(0.8, 0.06), "上边缘偏右"), (new(0.2, 0.94), "下边缘偏左"),
        (new(0.06, 0.06), "左上角"), (new(0.94, 0.94), "右下角"), (new(0.94, 0.06), "右上角"), (new(0.06, 0.94), "左下角"),
    ];
    public static int Capacity => Spots.Length;
    public static BoardPoint Anchor(int index) => Spots[index].Point;
    public static string Words(int index) => Spots[index].Words;

    // The side an adventure writes, the spot it means, and what the host reads.
    public static readonly IReadOnlyDictionary<string, (int Spot, string Words)> Sides = new Dictionary<string, (int, string)>(StringComparer.Ordinal)
    {
        ["west"] = (0, "西"), ["east"] = (1, "东"), ["north"] = (2, "北"), ["south"] = (3, "南"),
        ["northwest"] = (4, "西北"), ["southeast"] = (5, "东南"), ["southwest"] = (6, "西南"), ["northeast"] = (7, "东北")
    };

    // One spot for each exit, in their order: a side's own spot to the first who asks for it, the nearest one left to
    // the others on that side, then whatever is free to those without a side.
    public static int[] Assign(IReadOnlyList<string?> sides)
    {
        var spots = Enumerable.Repeat(-1, sides.Count).ToArray(); var free = Enumerable.Range(0, Spots.Length).ToList();
        int? Home(int exit) => sides[exit] is { } side && Sides.TryGetValue(side, out var known) ? known.Spot : null;
        void Give(int exit, int spot) { spots[exit] = spot; free.Remove(spot); }
        double Apart(int a, int b) => Math.Pow(Spots[a].Point.X - Spots[b].Point.X, 2) + Math.Pow(Spots[a].Point.Y - Spots[b].Point.Y, 2);
        for (int i = 0; i < spots.Length; i++) if (Home(i) is { } home && free.Contains(home)) Give(i, home);
        for (int i = 0; i < spots.Length; i++) if (spots[i] < 0 && Home(i) is { } home) Give(i, free.MinBy(s => Apart(s, home)));
        for (int i = 0; i < spots.Length; i++) if (spots[i] < 0) Give(i, free[0]);
        return spots;
    }

    // The next free place before someone: a few steps toward the middle of the map, then outward in rows.
    public static BoardPoint Facing(BoardPoint from, IReadOnlyList<BoardPoint> taken)
    {
        double vx = .5 - from.X, vy = .5 - from.Y;
        var (fx, fy) = Math.Max(Math.Abs(vx), Math.Abs(vy)) < .1 ? (0, -1) : Math.Abs(vx) >= Math.Abs(vy) ? (Math.Sign(vx), 0) : (0, Math.Sign(vy));
        for (int row = 0; row < 12; row++)
            foreach (int side in new[] { 0, 1, -1, 2, -2, 3, -3 })
            {
                double ahead = .1 + row * .06, along = side * .06;
                var at = new BoardPoint(from.X + fx * ahead + (fx == 0 ? along : 0), from.Y + fy * ahead + (fy == 0 ? along : 0));
                if (at.X is >= .03 and <= .97 && at.Y is >= .03 and <= .97 && taken.All(t => Math.Abs(t.X - at.X) > .045 || Math.Abs(t.Y - at.Y) > .045)) return at;
            }
        return new(Math.Clamp(from.X, .03, .97), Math.Clamp(from.Y, .03, .97));
    }

    // On a spot marked on the picture itself they stand side by side, their middle on it.
    public static BoardPoint Around(BoardPoint spot, int member, int members) =>
        new(Math.Clamp(spot.X + (member - (members - 1) / 2.0) * 0.05, 0.02, 0.98), Math.Clamp(spot.Y, 0.02, 0.98));

    // Party members stand just inside the spot, side by side along its edge. A map without the
    // route's spot sets them down at its centre.
    public static BoardPoint Arrival(BoardPoint? anchor, int member, int members)
    {
        var at = anchor ?? new BoardPoint(0.5, 0.5);
        double spread = (member - (members - 1) / 2.0) * 0.05;
        bool side = at.X is < 0.15 or > 0.85, end = at.Y is < 0.15 or > 0.85;
        double inX = side ? (at.X < 0.5 ? 0.06 : -0.06) : 0, inY = !side && end ? (at.Y < 0.5 ? 0.06 : -0.06) : 0;
        return new(Math.Clamp(at.X + inX + (side ? 0 : spread), 0.02, 0.98), Math.Clamp(at.Y + inY + (side ? spread : 0), 0.02, 0.98));
    }
}
