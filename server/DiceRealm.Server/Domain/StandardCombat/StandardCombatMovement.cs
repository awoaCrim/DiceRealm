namespace DiceRealm.Server.Domain;

// A player walks to any cell this turn's movement reaches in one go. The neighbouring cells stay in
// Choices; the farther ones are offered to the player's own page, and a model gets the walks up to a foe.
public sealed partial class StandardCombatEngine
{
    public static ActionChoice[] FarMoves(Campaign c)
    {
        // Its own turn, even with every neighbouring space taken: the way may lead through an ally.
        if (!Choices(c).Any(a => a.Kind == "combat.end_turn")) return [];
        var b = Board(c); var p = Unit(c, c.ActingActorId);
        if (!Able(p)) return [];
        var threats = Threats(c, p);
        var result = new List<ActionChoice>();
        for (int y = 0; y < b.Height; y++)
        for (int x = 0; x < b.Width; x++)
        {
            if (Math.Max(Math.Abs(x - p.X), Math.Abs(y - p.Y)) is var far && (far < 2 || far * 5 > p.MovementRemaining)) continue;
            var path = Route(c, p, x, y, threats);
            int cost = path.Sum(s => CombatGeometry.StepCost(b, p, s.X, s.Y));
            if (path.Count == 0 || cost > p.MovementRemaining) continue;
            result.Add(Step(c, p, x, y, cost, path, threats) with { Path = [.. path.Select(s => new[] { s.X, s.Y })] });
        }
        return Constrained(c, p, result.ToArray());
    }

    // For a model: one walk up to each foe the acting unit cannot strike from where it stands.
    public static ActionChoice[] Approaches(Campaign c)
    {
        var far = FarMoves(c);
        if (far.Length == 0) return [];
        var b = Board(c); var p = Unit(c, c.ActingActorId); var result = new List<ActionChoice>();
        foreach (var foe in b.Units.Where(z => Opposed(z, p) && Standing(z) && PresentedTarget(c, p, z) && !CanMelee(c, p, z)))
        {
            if (CombatGeometry.Steps(b, p).Any(s => CombatGeometry.StepCost(b, p, s.X, s.Y) <= p.MovementRemaining && Strikes(c, p, foe, $"{s.X},{s.Y}"))) continue;
            if (far.Where(m => !result.Any(r => r.Target == m.Target) && Strikes(c, p, foe, m.Target)).OrderBy(m => m.Risks is not null)
                    .ThenBy(m => m.Feet).FirstOrDefault() is { } walk)
                result.Add(walk with { Label = "移动到" + foe.Name + "身旁" });
        }
        return result.ToArray();
    }
    private static bool Strikes(Campaign c, CombatUnit p, CombatUnit foe, string cell)
    {
        var start = (p.X, p.Y); var xy = cell.Split(',').Select(int.Parse).ToArray(); (p.X, p.Y) = (xy[0], xy[1]);
        bool reached = CanMelee(c, p, foe); (p.X, p.Y) = start;
        return reached;
    }
    // For a model: ground a spell covers can be laid on every square in range. One placement for each group of creatures it
    // reaches is told, and one on bare ground only where it reaches nobody anywhere; the map offers the rest.
    public static ActionChoice[] Placed(ActionChoice[] choices)
    {
        var told = new HashSet<string>(StringComparer.Ordinal);
        string Spell(ActionChoice a) => a.Subject + "|" + (a.Details is { TargetLabel.Length: > 0 } d ? a.Label.Replace(d.TargetLabel, "") : a.Label) + "|" + a.Details?.Cost;
        var reaching = choices.Where(a => a.Area is { Targets.Length: > 0 }).Select(Spell).ToHashSet(StringComparer.Ordinal);
        return choices.Where(a => a.Kind != "combat.cast" || a.Area is not { } area ||
            (area.Targets.Length > 0 || !reaching.Contains(Spell(a))) && told.Add(Spell(a) + "|" + a.Details?.TargetLabel + "|" + string.Join(",", area.Targets.Order(StringComparer.Ordinal)))).ToArray();
    }
    // A walk nobody can strike at on the way costs nothing but movement the player asked to spend.
    public static bool SafeMove(Campaign c, string target) => IsStandard(c) &&
        Choices(c).Concat(FarMoves(c)).Any(a => a.Kind == "combat.move" && a.Target == target && a.Risks is null);

    // The cheapest way that draws no Opportunity Attack when this turn's movement allows one, else the cheapest.
    private static List<(int X, int Y)> Route(Campaign c, CombatUnit p, int x, int y, List<Threat> threats)
    {
        var b = Board(c); var through = Through(c, p);
        var safe = CombatGeometry.Path(b, p, (px, py) => px == x && py == y, through, (from, next) => threats.Any(t => t.Leaves(from, next)));
        return safe.Count > 0 && safe.Sum(s => CombatGeometry.StepCost(b, p, s.X, s.Y)) <= p.MovementRemaining ? safe
            : CombatGeometry.Path(b, p, (px, py) => px == x && py == y, through);
    }
    // Whose space a creature may cross: an ally's, an Incapacitated one's, a Tiny one's, that of one two sizes larger or
    // smaller; Halfling Nimbleness adds anyone a size larger.
    private static Func<CombatUnit, bool> Through(Campaign c, CombatUnit u)
    {
        int Rank(CombatUnit z) => Array.IndexOf(SizeOrder, Size(c, z));
        int own = Rank(u); bool nimble = !Npc(u) && Halfling(PartyEngine.CharacterFor(c, u.Id));
        return z => !Opposed(u, z) || Incapacitated(z) || Rank(z) is var size && (size == 0 || Math.Abs(size - own) >= 2 || nimble && size > own);
    }
    // As much of a way as the movement pays for, ending in a space of one's own.
    private static List<(int X, int Y)> Afforded(CombatState b, CombatUnit u, IEnumerable<(int X, int Y)> path, int budget)
    {
        var walk = new List<(int X, int Y)>(); int free = 0;
        foreach (var cell in path)
        {
            if ((budget -= CombatGeometry.StepCost(b, u, cell.X, cell.Y)) < 0) break;
            walk.Add(cell); if (!Shared(b, u, cell.X, cell.Y)) free = walk.Count;
        }
        return walk[..free];
    }
    // Where a step left it, as the table would say it: by whom it stands, or how far the nearest foe it can see is.
    private static string Beside(Campaign c, CombatUnit u) =>
        Board(c).Units.Where(z => Opposed(z, u) && Standing(z) && (Npc(u) || PresentedTarget(c, u, z))).MinBy(z => CombatGeometry.Distance(u, z)) is not { } near ? ""
            : CombatGeometry.Distance(u, near) is var feet && feet <= 5 ? "，紧挨着" + near.Name : $"，离{near.Name}{feet}尺";
    private static bool Shared(CombatState b, CombatUnit u, int x, int y) => CombatGeometry.Occupants(b, u, x, y).Any();
    // A turn that ends in another creature's space leaves one Prone, unless one is Tiny or the larger.
    private static void Crowded(Campaign c, CombatUnit u)
    {
        if (u.Withdrawn || Body(u).Dead || Body(u).Conditions.Contains("Prone") || Size(c, u) == "T") return;
        int own = Array.IndexOf(SizeOrder, Size(c, u));
        if (CombatGeometry.Occupants(Board(c), u, u.X, u.Y).FirstOrDefault(z => Array.IndexOf(SizeOrder, Size(c, z)) >= own) is not { } other) return;
        Prone(c, u);
        if (Body(u).Conditions.Contains("Prone"))
            Add(c, "combat.crowded", u.Id, $"{u.Name}的回合结束在{other.Name}的空间里，倒地。", target: other.Id, displayText: $"{u.Name}和{other.Name}挤在一处，摔倒了。");
    }

    // Cells where an enemy the player can see could strike this unit as it leaves.
    private sealed record Threat(CombatUnit Foe, int Reach, HashSet<(int, int)> Cells)
    {
        public bool Leaves((int X, int Y) from, (int X, int Y) next) =>
            Cells.Contains(from) && Math.Max(Math.Abs(next.X - Foe.X), Math.Abs(next.Y - Foe.Y)) * 5 > Reach;
    }
    private static List<Threat> Threats(Campaign c, CombatUnit p)
    {
        var b = Board(c); var result = new List<Threat>();
        if (p.Disengaging) return result;
        var start = (p.X, p.Y);
        foreach (var foe in b.Units.Where(z => Opposed(z, p) && Able(z) && z.ReactionAvailable && !NoOpportunity(z) && PresentedTarget(c, p, z)))
        {
            int reach = ReachFeet(c, foe), cells = reach / 5; var held = new HashSet<(int, int)>();
            for (int y = foe.Y - cells; y <= foe.Y + cells; y++)
            for (int x = foe.X - cells; x <= foe.X + cells; x++)
            {
                if (x < 0 || y < 0 || x >= b.Width || y >= b.Height) continue;
                (p.X, p.Y) = (x, y);
                if (Sees(c, foe, p) && CanMelee(c, foe, p)) held.Add((x, y));
            }
            (p.X, p.Y) = start;
            result.Add(new(foe, reach, held));
        }
        return result;
    }
    private static ActionChoice Step(Campaign c, CombatUnit p, int x, int y, int feet, IReadOnlyCollection<(int X, int Y)> path, List<Threat> threats)
    {
        string struck = Provoked(p, path, threats), burnt = path.Any(s => Ground(Board(c), s.X, s.Y) == "fire") && !Airborne(c, p) ? "会踏进火里：" + Harm(Hazard(c, "fire")) + "。" : "";
        string[] risks = [.. struck == "" ? Array.Empty<string>() : ["opportunity"], .. burnt == "" ? Array.Empty<string>() : ["fire"]];
        return Choice("combat.move", $"{x},{y}", $"移动至 {x},{y}", $"格子 ({x},{y})", feet + " 尺移动", struck + burnt) with { Feet = feet, Risks = risks.Length == 0 ? null : risks };
    }
    private static string Provoked(CombatUnit p, IEnumerable<(int X, int Y)> path, List<Threat> threats)
    {
        var names = new List<string>(); var at = (p.X, p.Y);
        foreach (var next in path) { names.AddRange(threats.Where(t => t.Leaves(at, next)).Select(t => t.Foe.Name)); at = next; }
        return names.Count == 0 ? "" : "会引发借机攻击：" + string.Join("、", names.Distinct()) + "。";
    }

    // Each step settles before the next; a wait ends the walk there, and so does a reaction or anything else that
    // happens, at the first space that is free to stand in.
    private void Walk(Campaign c, CombatUnit p, int x, int y)
    {
        var b = Board(c); bool disturbed = false;
        foreach (var step in Math.Max(Math.Abs(x - p.X), Math.Abs(y - p.Y)) == 1 ? [(X: x, Y: y)] : Route(c, p, x, y, Threats(c, p)))
        {
            int before = b.LogSequence;
            Queue(c, new() { Kind = "move", ActorId = p.Id, X = step.X, Y = step.Y });
            Continue(c);
            disturbed |= b.Log.Any(e => e.Sequence > before && e.Kind != "combat.move");
            if (b.Status != "active" || b.Standard!.Wait is not null || (p.X, p.Y) != step || !Able(p) || disturbed && !Shared(b, p, p.X, p.Y)) return;
        }
    }

    // A player's own walk during which nothing else happened is not a story beat of its own.
    public static void AcknowledgeWalk(Campaign c, Resolution result)
    {
        if (c.Combat?.Standard?.Wait is null && result.CombatLog is { Length: > 0 } log && log.All(e => e.Kind == "combat.move" && e.ActorId == c.ActingActorId))
            PassOver(c, log[0].Sequence - 1);
    }
}
