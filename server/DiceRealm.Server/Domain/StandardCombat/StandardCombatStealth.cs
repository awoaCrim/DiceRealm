namespace DiceRealm.Server.Domain;

// The Hide action (XPHB): out of every foe's sight or behind Three-Quarters or Total Cover, a DC 15 Dexterity (Stealth) check
// makes the creature Invisible to its foes. An attack roll or a spell ends it, and so does being found: a foe finds it as its turn
// starts when it then has a clear view or its passive Perception reaches the check, or with a Search action when it sees no one else.
// The Ready action, kept to the attack: the first foe who comes within reach until the next turn may be struck with a Reaction.
public sealed partial class StandardCombatEngine
{
    public const string HideAction = "hide", GrappleAction = "grapple";
    private static StandardHold? HiddenBy(CombatUnit u) => Body(u).Holds.FirstOrDefault(h => h.Action == HideAction);
    // An enemy somebody of the party has not found yet. For them it is not on the board, in the turn order, among their targets or in
    // their records (LurksFrom); whoever did notice it points it out as their own turn comes, and then it hides from nobody.
    public static bool Lurks(CombatUnit u) => Npc(u) && Enemy(u) && u.Standard?.Holds.Any(h => h.Action == HideAction) == true;
    public static bool LurksFrom(CombatUnit u, string actorId) => Lurks(u) && !FoundBy(u).Contains(actorId, StringComparer.Ordinal);
    public static string[] FoundBy(CombatUnit u) => u.Standard?.Holds.FirstOrDefault(h => h.Action == HideAction)?.Found ?? [];
    private static void PointOut(Campaign c, CombatUnit u)
    {
        if (Npc(u) || !Able(u)) return;
        foreach (var foe in Board(c).Units.Where(z => Lurks(z) && !LurksFrom(z, u.Id)).ToArray())
            EndHold(c, foe, HiddenBy(foe)!, $"{u.Name}指出了{foe.Name}藏身的地方，隐匿结束。", $"{u.Name}指出了{foe.Name}藏身的地方。");
    }
    // It shows itself by striking or casting (what it gains by striking unseen is reckoned first), by being hurt, by stepping into
    // a clear view, or when one of the party comes beside it.
    private static void Emerge(Campaign c, CombatUnit u, string how)
    {
        if (Lurks(u)) EndHold(c, u, HiddenBy(u)!, $"{u.Name}{how}，隐匿结束。", $"{u.Name}现出身形。");
    }
    // True when one of the party has found somebody by coming near.
    private static bool StumbleOn(Campaign c, CombatUnit mover)
    {
        var b = Board(c);
        if (Lurks(mover)) { if (b.Units.Any(p => !Enemy(p) && Able(p) && !Concealed(c, p, mover))) Emerge(c, mover, "离开了藏身处"); }
        else if (!Enemy(mover) && Able(mover) && b.Units.Where(z => Lurks(z) && Standing(z) && CombatGeometry.Distance(mover, z) <= 5).ToArray() is { Length: > 0 } near)
        {
            foreach (var foe in near) Find(c, mover, foe);
            return true;
        }
        return false;
    }
    // A step onto the very space of somebody lying in wait: they are found, and the step is not taken.
    private static bool Blunder(Campaign c, CombatUnit mover, int x, int y)
    {
        if (Enemy(mover) || Board(c).Units.FirstOrDefault(z => LurksFrom(z, mover.Id) && Standing(z) && z.X == x && z.Y == y) is not { } foe) return false;
        Find(c, mover, foe);
        return true;
    }
    // The walk was chosen without knowing of them: it ends here, or on the first space of its own when this one is an ally's, and the
    // movement left is the player's to spend anew.
    private static void Halt(Campaign c, CombatUnit mover)
    {
        var steps = c.StandardCombatFlow!.Steps; bool free = !Shared(Board(c), mover, mover.X, mover.Y);
        foreach (var step in steps.Where(s => s.ActorId == mover.Id && (s.Kind is "move" or "retreat")).ToArray())
            if (free) steps.Remove(step);
            else free = step.Kind == "move" && !Shared(Board(c), mover, step.X, step.Y);
    }
    private static bool Concealed(Campaign c, CombatUnit foe, CombatUnit u)
    {
        var b = Board(c); int cover = CombatGeometry.Cover(b, foe, u);
        // A halfling hides behind a creature at least one size larger.
        return cover >= 5 || Obscured(c, foe, u) || Body(foe).Conditions.Contains("Blinded") || !Npc(u) && Halfling(PartyEngine.CharacterFor(c, u.Id)) &&
            b.Units.Any(o => o.Id != foe.Id && o.Id != u.Id && !o.Withdrawn && !Body(o).Dead && CombatGeometry.Crosses(foe.X, foe.Y, u.X, u.Y, o.X, o.Y, corner: false) &&
                Array.IndexOf(SizeOrder, Size(c, o)) > Array.IndexOf(SizeOrder, Size(c, u)));
    }
    private static string HideBlock(Campaign c, CombatUnit p) => HiddenBy(p) is not null ? "已经躲藏着。" :
        Board(c).Units.Any(z => Opposed(z, p) && Able(z) && !Concealed(c, z, p)) ? "还有敌人看得清你：需要四分之三或全身掩护，或重度遮蔽。" : "";
    private void Hide(Campaign c, CombatUnit p)
    {
        var check = CheckDice(c, p, new RulesEngine(dice).SheetTest(PartyEngine.CharacterFor(c, p.Id), new("hide", "Stealth", "dexterity", "Stealth", 15, true), "normal", Lucky(c, p)));
        check = Aided(c, p, check with { Dc = 15, HasDc = true, Success = check.Total >= 15 });
        Add(c, "combat.hide", p.Id, $"躲藏：DEX（隐匿）{RollText(check)} vs DC15；" + (check.Success ? "成功，敌人看不见你，直到你攻击、施法或被发现。" : "失败。"), check: check,
            displayText: check.Success ? p.Name + "隐去了身形。" : p.Name + "没能藏住。");
        if (check.Success) AddHold(c, p, new(p.Id, HideAction, "躲藏", [], "", Board(c).Standard!.TurnSerial, Dc: Math.Clamp(check.Total, 5, 30), Mods: Rules.NoMods with { Invisible = true, Breaks = true }));
    }
    private static void Find(Campaign c, CombatUnit foe, CombatUnit u) =>
        EndHold(c, u, HiddenBy(u)!, $"{foe.Name}发现了{u.Name}，躲藏结束。", $"{foe.Name}发现了{u.Name}。");
    private static void Notice(Campaign c, CombatUnit foe)
    {
        int passive = BoardCombat.EnemyProfile(c, foe).Stats?.PassivePerception ?? 10;
        foreach (var u in Board(c).Units.Where(u => Opposed(foe, u) && HiddenBy(u) is { } hold && (!Concealed(c, foe, u) || passive >= hold.Dc)).ToArray()) Find(c, foe, u);
    }
    // No one in sight but someone hidden: the monster's action is a Search.
    private bool Searches(Campaign c, CombatUnit foe)
    {
        var b = Board(c); var hidden = b.Units.Where(z => Opposed(foe, z) && Standing(z) && HiddenBy(z) is not null).ToArray();
        if (hidden.Length == 0 || b.Units.Any(z => Opposed(foe, z) && Standing(z) && HiddenBy(z) is null)) return false;
        foe.ActionAvailable = false; int modifier = StandardMonsters.Skill(BoardCombat.EnemyProfile(c, foe), "perception", "wisdom"), die = Roll(20), total = die + modifier;
        Add(c, "combat.search", foe.Id, $"{foe.Name}搜寻：WIS（察觉）d20 [{die}] {modifier:+0;-0;+0} = {total}。",
            check: new("wisdom", "Perception", [die], die, modifier, total, 0, false, "normal", HasDc: false), displayText: $"{foe.Name}四下搜寻。");
        foreach (var z in hidden.Where(z => total >= HiddenBy(z)!.Dc)) Find(c, foe, z);
        return true;
    }

    // ── Ready ──
    // Whom a readied attack is held against: a foe not in reach or range now.
    private static bool Strikes(Campaign c, CombatUnit p, CombatUnit foe) => Weapon(c, p) is { } w && AmmunitionBlock(PartyEngine.CharacterFor(c, p.Id), w) == "" && AttackMode(c, p, foe, w) != "";
    private static CombatUnit[] Waiting(Campaign c, CombatUnit foe) => Board(c).Units.Where(p => Body(p).Readied && !Down(p) && Opposed(p, foe) && Reacts(p) && !Strikes(c, p, foe)).ToArray();
}
