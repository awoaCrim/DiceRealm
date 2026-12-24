namespace DiceRealm.Server.Domain;

// Where each known route leaves a scene's map. The engine assigns the spots when the map is specified,
// the image is drawn to match, and arrivals are set down there: nobody picks a place by hand.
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
