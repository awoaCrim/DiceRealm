namespace DiceRealm.Server.Domain;

// What the ground of a fight can be used for: a fire to push someone into, an edge to push them over, a stack to bring down
// on them. The squares come from the drawn map (MapTerrain) or from the written encounter.
public sealed partial class StandardCombatEngine
{
    // Hazards as the 2024 DMG improvises them: burned by coals or hit by a falling bookcase 1d10; a fall 1d6 for each 10 feet.
    private static readonly Dictionary<string, RuleDamage> Improvised = new()
        { ["fire"] = new(1, 10, 0, "Fire"), ["gap"] = new(2, 6, 0, "Bludgeoning"), ["topple"] = new(1, 10, 0, "Bludgeoning") };
    // What this place's adventure gives instead.
    private static ContentHazard? Written(Campaign c, string terrain) => ContentRuntime.Scene(c)?.Hazards?.FirstOrDefault(h => h.Terrain == terrain);
    private static RuleDamage Hazard(Campaign c, string terrain) => Written(c, terrain)?.Damage ?? Improvised[terrain];
    private static string Dice(RuleDamage d) => d.Count == 0 ? d.Bonus.ToString() : $"{d.Count}d{d.Die}" + (d.Bonus == 0 ? "" : d.Bonus.ToString("+0;-0"));
    // "1d10火焰伤害", "1点火焰伤害".
    private static string Harm(RuleDamage d) => Dice(d) + (d.Count == 0 ? "点" : "") + Application.RuleNames.Name(d.Type) + "伤害";
    private (int Amount, string Text) Throw(RuleDamage d)
    {
        int[] rolls = [.. Enumerable.Range(0, d.Count).Select(_ => Roll(d.Die))];
        return (Math.Max(0, rolls.Sum() + d.Bonus), rolls.Length == 0 ? Dice(d) : $"{Dice(d)} [{string.Join(",", rolls)}]");
    }
    // The legend of a player's map, where this place's ground is not the rules' own.
    internal static Dictionary<string, string>? GroundTold(Campaign c) => ContentRuntime.Scene(c)?.Hazards?.ToDictionary(h => h.Terrain, Told);
    public static string Told(ContentHazard h) => h.Terrain switch
    {
        "fire" => "火：踏进或被推进去，受 " + Harm(h.Damage) + (h.Prone is { } lying ? "；倒在火里再受 " + Harm(lying) : ""),
        "gap" => "边缘：被推下去受 " + Harm(h.Damage) + "并倒地",
        _ => "杂物堆：可以推倒砸人，" + Harm(h.Damage) + "并倒地"
    };
    private static string Ground(CombatState b, int x, int y) => b.Cells.FirstOrDefault(cell => cell.X == x && cell.Y == y)?.Terrain ?? "";
    private static bool Airborne(Campaign c, CombatUnit u) => Modded(u, m => m.Fly > 0 || m.Aloft).Any() ||
        Npc(u) && !Incapacitated(u) && !Body(u).Conditions.Contains("Prone") && BoardCombat.EnemyProfile(c, u).Stats?.Speed.GetValueOrDefault("fly") > 0;

    private void Scorched(Campaign c, CombatUnit u, string how)
    {
        if (Ground(Board(c), u.X, u.Y) != "fire" || u.Withdrawn || Body(u).Dead || Airborne(c, u)) return;
        if (Written(c, "fire") is { } fire)
        {
            // The adventure's own fire: each of its two harms once a round.
            var burnt = Body(u).Scorch is { } last && last.Round == Board(c).Round ? last : new(Board(c).Round, false, false);
            if (!burnt.Stood) { burnt = burnt with { Stood = true }; Burn(fire.Damage, how + "火里", "被烧伤"); }
            if (fire.Prone is { } lying && !burnt.Lay && !Body(u).Dead && Body(u).Conditions.Contains("Prone")) { burnt = burnt with { Lay = true }; Burn(lying, "倒在火里", "烧得更重"); }
            Body(u).Scorch = burnt;
        }
        else Burn(Improvised["fire"], how + "火里", "被烧伤");
        void Burn(RuleDamage harm, string where, string shown)
        {
            var (amount, text) = Throw(harm);
            Add(c, "ground_fire", u.Id, $"{u.Name}{where}：{text} {harm.Type}伤害。", displayText: $"{u.Name}{where}，{shown}。");
            Damage(c, u, u.Id, amount, harm.Type);
        }
    }
    // Over the edge: the fall hurts, and whoever survives it has crawled back to the brink, Prone.
    private void Falls(Campaign c, CombatUnit u, string by)
    {
        var harm = Hazard(c, "gap"); var (amount, text) = Throw(harm);
        Add(c, "ground_fall", u.Id, $"{u.Name}跌下边缘：{text} {harm.Type}伤害，倒在边沿。", target: by, displayText: $"{u.Name}摔了下去，挣扎着攀回边沿。");
        Prone(c, u); Damage(c, u, by, amount, harm.Type);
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
                    $"砸向{names}：DEX豁免（DC{dc}），失败受{Harm(Hazard(c, "topple"))}并倒地，成功减半。杂物散落一地，成为困难地形。") with { Aim = seen.First(u => Opposed(u, p)).Id };
            })];
    }
    private void Topple(Campaign c, CombatUnit p, string target)
    {
        var b = Board(c); int[] at = [.. target.Split(',').Select(int.Parse)]; var stack = b.Cells.Single(s => s.X == at[0] && s.Y == at[1]);
        int dc = ShoveDc(PartyEngine.CharacterFor(c, p.Id)); var harm = Hazard(c, "topple"); var (amount, text) = Throw(harm); var hit = Beneath(c, p, stack);
        p.ActionAvailable = false;
        b.Cells = [.. b.Cells.Select(s => s == stack ? s with { Terrain = "difficult" } : s)];
        Add(c, "combat.topple", p.Id, $"{p.Name}推倒({stack.X},{stack.Y})的杂物堆：{text}。", displayText: p.Name + "推倒了一旁的杂物堆。");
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
            Damage(c, u, p.Id, check.Success ? amount / 2 : amount, harm.Type);
        }
    }
}
