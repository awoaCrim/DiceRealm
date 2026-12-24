namespace DiceRealm.Server.Domain;

// What being Bloodied (at half its Hit Points or fewer) sets off in a stat block (MonsterFeatures): a jelly splits in two,
// a gnoll rampages. Advantage while Bloodied is read by FeatureAdvantage and SaveAdvantage, a swarm's lesser bite by SetUpAttack.
public sealed partial class StandardCombatEngine
{
    private static bool Frenzied(Campaign c, CombatUnit u) => Bloodied(u) && Features(c, u)?.Advantage.Contains("bloodied-saves") == true;

    // Split, a reaction: the creature becomes two, each a size smaller with half its Hit Points left, acting on its initiative.
    // It stays as one of them; the other lives only in the fight, like a summoned creature, with no piece on the shared board.
    private static void Split(Campaign c, CombatUnit u, int before, string[] types)
    {
        if (u.HitPoints == 0 || Features(c, u)?.Split is not { } split || !Reacts(u) || u.HitPoints < split.HitPoints || !split.Sizes.Contains(Size(c, u)) ||
            Modded(u, m => m.Sealed).Any() || !(Bloodied(u) && before > u.MaxHitPoints / 2) && !types.Any(split.Damage.Contains)) return;
        var b = Board(c);
        bool Free(int x, int y) => CombatGeometry.Inside(b, x, y) && !CombatGeometry.Obstacle(b, x, y) && !b.Units.Any(o => !o.Withdrawn && !Body(o).Dead && o.X == x && o.Y == y);
        if (b.Units.Count(x => x.Team != "ally") >= BoardCombat.MaximumUnits ||
            Enumerable.Range(1, Math.Max(b.Width, b.Height)).SelectMany(r => Block(u.X - r, u.Y - r, 2 * r + 1)).FirstOrDefault(xy => Free(xy[0], xy[1])) is not { } spot) return;
        string size = SizeOrder[Array.IndexOf(SizeOrder, Size(c, u)) - 1], root = Body(u).Half?.From ?? u.Id;
        int whole = u.HitPoints, share = whole / 2;
        u.ReactionAvailable = false; u.HitPoints = u.MaxHitPoints = share; Body(u).Half = new(size, Body(u).Half?.From);
        int others = b.Units.Count(x => Body(x).Half?.From == root) + 1;
        var half = new CombatUnit
        {
            Id = $"split-{b.LogSequence + 1}", Team = u.Team, Name = Unit(c, root).Name + "（裂体" + (others > 1 ? others : "") + "）", X = spot[0], Y = spot[1],
            HitPoints = share, MaxHitPoints = share, ArmorClass = u.ArmorClass, Speed = u.Speed, InitiativeRoll = u.InitiativeRoll,
            InitiativeModifier = u.InitiativeModifier, Initiative = u.Initiative, ReactionAvailable = false, Standard = new() { Half = new(size, root) }
        };
        int at = Array.IndexOf(b.TurnOrder, u.Id) + 1;
        b.Units = [.. b.Units, half]; b.TurnOrder = [.. b.TurnOrder[..at], half.Id, .. b.TurnOrder[at..]];
        Measure(c);
        Add(c, "monster_reaction", u.Id, $"{u.Name}分裂：反应，剩余的{whole}点生命平分为两个{share}HP的个体，新个体在({half.X},{half.Y})，先攻相同。",
            target: half.Id, displayText: $"{u.Name}裂成了两团。");
    }
    // The fight is over and not won: the halves still alive flow back into the one that has a piece on the board.
    private static void Rejoin(Campaign c)
    {
        var b = Board(c);
        foreach (var u in b.Units.Where(u => Body(u).Half is { From: null }).ToArray())
        {
            var halves = b.Units.Where(x => Body(x).Half?.From == u.Id).ToArray();
            int left = u.HitPoints + halves.Sum(x => x.HitPoints);
            Body(u).Half = null; u.HitPoints = left; u.MaxHitPoints = Math.Max(left, BoardCombat.EnemyProfile(c, u).HitPoints);
            if (left > 0 && Body(u).Dead)
            {
                Body(u).Dead = Body(u).ZeroHitPointUnconscious = false;
                Body(u).Conditions = Body(u).Conditions.Except(["Dead", "Unconscious", "Prone"]).ToArray();
            }
            b.Units = b.Units.Except(halves).ToArray(); b.TurnOrder = b.TurnOrder.Except(halves.Select(x => x.Id)).ToArray();
        }
    }

    // Rampage, a Bonus Action right after hurting a creature that was already Bloodied: up to half its Speed, then one attack
    // on the nearest it can get to. With no one in that reach the use is kept.
    private void Rampage(Campaign c, CombatUnit u)
    {
        var b = Board(c);
        if (b.ActiveActorId != u.Id || !u.BonusActionAvailable || !Able(u) || Features(c, u)?.Rampage is not { } rampage ||
            rampage.Uses > 0 && Body(u).Used.Count(x => x == rampage.Name) >= rampage.Uses) return;
        int budget = Speed(c, u) / 2, reach = StandardMonsters.Attack(BoardCombat.EnemyProfile(c, u), rampage.Attack)!.Reach; var prey = Prey(b, u);
        bool Strikes(int x, int y, CombatUnit z) => CombatGeometry.Reach(b, new CombatUnit { Id = u.Id, Team = u.Team, X = x, Y = y }, z, reach);
        var next = b.Units.Where(prey).Select(z => (Unit: z, Path: Strikes(u.X, u.Y, z) ? [] : CombatGeometry.Path(b, u, (x, y) => Strikes(x, y, z), Through(c, u)), Near: Strikes(u.X, u.Y, z)))
            .Where(x => x.Near || x.Path.Count > 0).Select(x => (x.Unit, x.Path, Cost: x.Path.Sum(s => CombatGeometry.StepCost(b, u, s.X, s.Y))))
            .Where(x => x.Cost <= budget).OrderBy(x => x.Cost).FirstOrDefault();
        if (next.Unit is null) return;
        u.BonusActionAvailable = false; Body(u).Used = [.. Body(u).Used, rampage.Name];
        u.MovementRemaining = Math.Max(u.MovementRemaining, 0) + budget; Body(u).AttacksRemaining++;
        Add(c, "monster_action", u.Id, $"{u.Name}以附赠动作{rampage.Label}：移动至多{budget}尺，再攻击一次。", target: next.Unit.Id, displayText: $"{u.Name}见血发狂，扑向{next.Unit.Name}。");
        c.StandardCombatFlow!.Steps.InsertRange(0, [.. next.Path.Select(s => new StandardCombatStep { Kind = "move", ActorId = u.Id, X = s.X, Y = s.Y }),
            new() { Kind = "attack", ActorId = u.Id, TargetId = next.Unit.Id, MonsterAttack = rampage.Attack }]);
    }
}
