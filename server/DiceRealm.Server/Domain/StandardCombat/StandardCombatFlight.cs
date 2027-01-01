namespace DiceRealm.Server.Domain;

// Flight. As with surrender, 2024 leaves a creature's nerve to the DM: either the adventure writes when it breaks (an enemy's Flee,
// or the tactic that never means to fight) or the host calls it. From then on it spends its own turns running, by the rules everybody
// moves by: Dash, a Nimble Escape where it has one, Opportunity Attacks from whoever it leaves. It is gone once it steps out at
// a way out; until then it is still in the fight. With no way open it turns and fights.
public sealed partial class StandardCombatEngine
{
    // A way out is drawn at a point near the edge: any edge square this near it leads through.
    private const int Doorway = 2;
    private static bool Edge(CombatState b, int x, int y) => x == 0 || y == 0 || x == b.Width - 1 || y == b.Height - 1;
    // Where a way out is stepped through. A cave or a room is drawn shut in by its own rock and walls, with the way out inside that
    // ring: where no edge square near it is open, the open squares nearest to it lead out instead.
    private static (int X, int Y)[] Doorstep(CombatState b, StandardWay way)
    {
        var solid = b.Cells.Where(s => MapTerrain.Solid(s.Terrain)).Select(s => (s.X, s.Y)).ToHashSet();
        var open = Enumerable.Range(0, b.Height).SelectMany(y => Enumerable.Range(0, b.Width).Select(x => (X: x, Y: y))).Where(s => !solid.Contains(s))
            .ToLookup(s => Math.Max(Math.Abs(way.X - s.X), Math.Abs(way.Y - s.Y)));
        var edge = open.Where(g => g.Key <= Doorway).SelectMany(g => g).Where(s => Edge(b, s.X, s.Y)).ToArray();
        return edge.Length > 0 ? edge : open.MinBy(g => g.Key)?.ToArray() ?? [];
    }
    // The squares inside the map from which the party can leave as from its edge: at the ways out it knows of.
    public static (int X, int Y)[] Doorsteps(CombatState b) => (b.Standard?.Ways ?? []).Where(w => !w.Unfound)
        .SelectMany(w => Doorstep(b, w)).Where(s => !Edge(b, s.X, s.Y)).Distinct().ToArray();
    private static bool Escaped(CombatUnit u) => u.Withdrawn && u.Standard?.Fleeing is not null;

    private static bool Breaks(Campaign c, CombatUnit u)
    {
        if (!CombatGeometry.Hostile(u) || Body(u).Summon is not null) return false;
        ContentEnemy profile;
        try { profile = BoardCombat.EnemyProfile(c, u); } catch (GameException) { return false; }
        if (profile.Tactic == "withdraw") return true;
        if (profile.Flee is not { } flight || Body(u).Half?.From is not null) return false;
        var foes = Board(c).Units.Where(Enemy).ToArray();
        bool Out(CombatUnit z) => Body(z).Dead || Body(z).Yielded || z.HitPoints == 0 || Escaped(z);
        return flight.Bloodied && Bloodied(u) || flight.Left > 0 && foes.Count(z => !Out(z)) <= flight.Left ||
            flight.Fallen is { Length: > 0 } fallen && fallen.All(id => foes.Where(z => BoardCombat.EnemyProfile(c, z).Id == id).ToArray() is { Length: > 0 } them && them.All(Out));
    }
    private static void Bolt(Campaign c, CombatUnit u, string to)
    {
        Body(u).Fleeing = to;
        Add(c, "flee", u.Id, u.Name + "无心再战，转身要逃。", displayText: u.Name + "无心再战，转身要逃。");
    }

    // For the hosts, who know where everybody is: where this one runs to, and where one that got away has gone.
    public static string? RunsTo(Campaign c, string unitId) => c.Combat?.Units.FirstOrDefault(u => u.Id == unitId) is { Withdrawn: false, Standard.Fleeing: { } to } ? to.Length > 0 ? to : "最近的出口" : null;
    public static string? FledTo(Campaign c, string unitId) => c.Combat?.Units.FirstOrDefault(u => u.Id == unitId) is { } unit && Escaped(unit)
        ? c.Escaped?.LastOrDefault(e => e.EncounterId == c.Combat!.DefinitionId && e.EnemyId == BoardCombat.EnemyProfile(c, unit).Id)?.To is { Length: > 0 } to ? to : "不知去向" : null;

    // The host's call, between decisions, like a surrender (Yield).
    public Resolution Flee(Campaign c, string unitId, string? to, string reason)
    {
        var unit = Breakable(c, unitId, reason);
        if (Body(unit).Fleeing is not null) throw new GameException("invalid_yield", unit.Name + "已经在逃了，轮到他就会往外跑。", 409);
        if (!string.IsNullOrEmpty(to) && c.Adventure?.Scenes.Any(s => s.Id == to) != true && WorldRoutes.Scene(c, to) is null)
            throw new GameException("invalid_yield", "没有「" + to + "」这个地点。这里的出口：" + string.Join("、", WorldRoutes.Exits(c, c.SceneId).Select(e => e.Target)) + "；不写就走最近的出口。", 409);
        int before = Board(c).LogSequence;
        Bolt(c, unit, string.IsNullOrEmpty(to) ? BoardCombat.EnemyProfile(c, unit).Flee?.To ?? "" : to);
        BoardCombat.Commit(c);
        return Result(c, "combat.flee", before);
    }

    // The way it runs: to the way out that leads where it wants to go, else to another, by a path nobody can strike at when that is
    // no slower. Null: not running, or nowhere to run.
    private static List<(int X, int Y)>? WayOut(Campaign c, CombatUnit u)
    {
        if (Body(u).Fleeing is not { } to) return null;
        var b = Board(c); var through = Through(c, u); var threats = Threats(c, u); int reach = u.MovementRemaining + Speed(c, u);
        int Cost(List<(int X, int Y)> path) => path.Sum(s => CombatGeometry.StepCost(b, u, s.X, s.Y));
        List<(int X, int Y)>? Path(StandardWay[]? ways, Func<CombatUnit, bool> past)
        {
            var steps = ways?.SelectMany(w => Doorstep(b, w)).ToHashSet();
            bool Out(int x, int y) => steps?.Contains((x, y)) ?? Edge(b, x, y);
            if (Out(u.X, u.Y)) return [];
            // Off the map is out of reach as well: the last step counts like the others.
            var safe = CombatGeometry.Path(b, u, (x, y) => Out(x, y) && !threats.Any(t => t.Cells.Contains((x, y))), past, (from, next) => threats.Any(t => t.Leaves(from, next)));
            if (safe.Count > 0 && Cost(safe) <= reach) return safe;
            return CombatGeometry.Path(b, u, Out, past) is { Count: > 0 } any ? any : null;
        }
        if (b.Standard!.Ways is { Length: > 0 } known)
        {
            var toward = Toward(c, to);
            if (known.Where(w => toward.Contains(w.SceneId)).ToArray() is { Length: > 0 } wanted && Path(wanted, through) is { } there) return there;
            if (Path(known, through) is { } anywhere) return anywhere;
            // Shut in by those who stand in the way it fights on; a picture whose ways out nobody could walk to has no say.
            if (Path(known, _ => true) is not null) return null;
        }
        return Path(null, through);
    }
    // The ways out of here that begin the shortest road there. Those who live here know them all, walked by the party or not.
    private static HashSet<string> Toward(Campaign c, string to)
    {
        IEnumerable<string> From(string scene) => (c.Adventure?.Scenes.FirstOrDefault(s => s.Id == scene)?.Exits ?? []).Select(e => e.Target)
            .Concat(WorldRoutes.Exits(c, scene).Select(e => e.Target)).Distinct(StringComparer.Ordinal);
        var first = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); var near = new List<string>();
        foreach (string way in From(c.SceneId)) { first[way] = [way]; near.Add(way); }
        while (to.Length > 0 && near.Count > 0 && !first.ContainsKey(to))
        {
            var next = new List<string>();
            foreach (string at in near) foreach (string way in From(at))
                if (way == c.SceneId) continue;
                else if (!first.TryGetValue(way, out var led)) { first[way] = [.. first[at]]; next.Add(way); }
                else if (next.Contains(way)) led.UnionWith(first[at]);
            near = next;
        }
        return first.GetValueOrDefault(to) ?? [];
    }
    // Off the map: alive and away, with what its getting away settles.
    private static void GotAway(Campaign c, CombatUnit u)
    {
        var profile = BoardCombat.EnemyProfile(c, u); string to = Body(u).Fleeing!;
        if (to.Length == 0 && Board(c).Standard!.Ways?.MinBy(w => Math.Max(Math.Abs(w.X - u.X), Math.Abs(w.Y - u.Y))) is { } way) to = way.SceneId;
        EscapedFoes.Record(c, new(Board(c).DefinitionId, profile.Id, u.Name, u.Kind ?? "", c.SceneId, to, u.HitPoints, u.MaxHitPoints, c.ElapsedSeconds));
        ContentRuntime.Apply(c, profile.Flee?.Effects ?? []);
        Add(c, "combat.retreat", u.Id, u.Name + "逃离了战场。", displayText: u.Name + "逃走了。");
    }
}
