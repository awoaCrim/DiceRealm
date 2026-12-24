namespace DiceRealm.Server.Domain;

// What the ground of a fight can be used for: a fire to push someone into, an edge to push them over, a stack to bring down
// on them. The squares come from the drawn map (MapTerrain) or from the written encounter.
public sealed partial class StandardCombatEngine
{
    // Hazards as the 2024 DMG improvises them: burned by coals or hit by a falling bookcase 1d10; a fall 1d6 for each 10 feet.
    private const int HazardDie = 10, FallDice = 2;
    private static string Ground(CombatState b, int x, int y) => b.Cells.FirstOrDefault(cell => cell.X == x && cell.Y == y)?.Terrain ?? "";
    private static bool Airborne(Campaign c, CombatUnit u) => Modded(u, m => m.Fly > 0 || m.Aloft).Any() ||
        Npc(u) && !Incapacitated(u) && !Body(u).Conditions.Contains("Prone") && BoardCombat.EnemyProfile(c, u).Stats?.Speed.GetValueOrDefault("fly") > 0;

    private void Scorched(Campaign c, CombatUnit u, string how)
    {
        if (Ground(Board(c), u.X, u.Y) != "fire" || u.Withdrawn || Body(u).Dead || Airborne(c, u)) return;
        int amount = Roll(HazardDie);
        Add(c, "ground_fire", u.Id, $"{u.Name}{how}火里：1d{HazardDie} [{amount}] Fire伤害。", displayText: $"{u.Name}{how}火里，被烧伤。");
        Damage(c, u, u.Id, amount, "Fire");
    }
    // Over the edge: the fall hurts, and whoever survives it has crawled back to the brink, Prone.
    private void Falls(Campaign c, CombatUnit u, string by)
    {
        int[] rolls = [.. Enumerable.Range(0, FallDice).Select(_ => Roll(6))];
        Add(c, "ground_fall", u.Id, $"{u.Name}跌下边缘：{FallDice}d6 [{string.Join(",", rolls)}] Bludgeoning伤害，倒在边沿。", target: by, displayText: $"{u.Name}摔了下去，挣扎着攀回边沿。");
        Prone(c, u); Damage(c, u, by, rolls.Sum(), "Bludgeoning");
    }
    // What a push of one square would send this creature into: "fire", "gap" or nothing.
    private static string PushedInto(Campaign c, CombatUnit a, CombatUnit z)
    {
        int x = z.X + Math.Sign(z.X - a.X), y = z.Y + Math.Sign(z.Y - a.Y); var b = Board(c);
        return CombatGeometry.Inside(b, x, y) && !Airborne(c, z) && Ground(b, x, y) is "fire" or "gap" ? Ground(b, x, y) : "";
    }

    // A stack comes down on the three squares behind it, as seen from whoever pushes.
    private static (int X, int Y)[] Under(CombatState b, CombatUnit p, BattleCell stack)
    {
        int dx = Math.Sign(stack.X - p.X), dy = Math.Sign(stack.Y - p.Y);
        (int X, int Y)[] cells = dx != 0 && dy != 0 ? [(stack.X + dx, stack.Y + dy), (stack.X + dx, stack.Y), (stack.X, stack.Y + dy)]
            : [(stack.X + dx, stack.Y + dy), (stack.X + dx + dy, stack.Y + dy + dx), (stack.X + dx - dy, stack.Y + dy - dx)];
        return [.. cells.Where(xy => CombatGeometry.Inside(b, xy.X, xy.Y))];
    }
    private static CombatUnit[] Beneath(Campaign c, CombatUnit p, BattleCell stack) => [.. Under(Board(c), p, stack)
        .SelectMany(xy => Board(c).Units.Where(u => u.X == xy.X && u.Y == xy.Y && u.Id != p.Id && !u.Withdrawn && !Body(u).Dead))];
    private static ActionChoice[] ToppleChoices(Campaign c, CombatUnit p)
    {
        if (!p.ActionAvailable) return [];
        int dc = ShoveDc(PartyEngine.CharacterFor(c, p.Id));
        return [.. Board(c).Cells.Where(s => s.Terrain == "topple" && Math.Max(Math.Abs(s.X - p.X), Math.Abs(s.Y - p.Y)) == 1)
            .Select(s => (Stack: s, Hit: Beneath(c, p, s))).Where(s => s.Hit.Any(u => Opposed(u, p) && PresentedTarget(c, p, u)))
            .Select(s =>
            {
                var seen = s.Hit.Where(u => !Npc(u) || PresentedTarget(c, p, u)).ToArray(); string names = string.Join("、", seen.Select(u => u.Name));
                return Choice("combat.topple", $"{s.Stack.X},{s.Stack.Y}", "推倒杂物堆 / " + names, names, "1动作",
                    $"砸向{names}：DEX豁免（DC{dc}），失败受1d{HazardDie}钝击伤害并倒地，成功减半。杂物散落一地，成为困难地形。") with { Aim = seen.First(u => Opposed(u, p)).Id };
            })];
    }
    private void Topple(Campaign c, CombatUnit p, string target)
    {
        var b = Board(c); int[] at = [.. target.Split(',').Select(int.Parse)]; var stack = b.Cells.Single(s => s.X == at[0] && s.Y == at[1]);
        int dc = ShoveDc(PartyEngine.CharacterFor(c, p.Id)), amount = Roll(HazardDie); var hit = Beneath(c, p, stack);
        p.ActionAvailable = false;
        b.Cells = [.. b.Cells.Select(s => s == stack ? s with { Terrain = "difficult" } : s)];
        Add(c, "combat.topple", p.Id, $"{p.Name}推倒({stack.X},{stack.Y})的杂物堆：1d{HazardDie} [{amount}]。", displayText: p.Name + "推倒了一旁的杂物堆。");
        foreach (var u in hit)
        {
            DiceCheck check;
            if (Npc(u))
            {
                bool still = Body(u).Conditions.Any(s => s is "Unconscious" or "Stunned" or "Paralyzed" or "Petrified");
                int die = still ? 0 : Roll(20), modifier = StandardMonsters.Save(BoardCombat.EnemyProfile(c, u), "dexterity") ?? 0;
                check = new("dexterity", "Topple", still ? [] : [die], die, modifier, die + modifier, dc, !still && die + modifier >= dc, still ? "automatic-failure" : "normal", TestKind: "save");
            }
            else
            {
                check = new RulesEngine(dice).SheetTest(PartyEngine.CharacterFor(c, u.Id), new("topple", "Topple", "dexterity", "", 0, true), "normal", Lucky(c, u));
                check = check with { Dc = dc, HasDc = true, Success = check.Mode != "automatic-failure" && check.Total >= dc };
            }
            check = SaveDice(c, u, check);
            Add(c, "ground_topple", u.Id, $"{u.Name} DEX豁免 {check.Total} vs DC{dc}；{(check.Success ? "成功，伤害减半。" : "失败，倒地。")}", check: check, target: p.Id,
                displayText: check.Success ? u.Name + "闪开了大半。" : u.Name + "被砸倒在地。");
            if (!check.Success) Prone(c, u);
            Damage(c, u, p.Id, check.Success ? amount / 2 : amount, "Bludgeoning");
        }
    }
}
