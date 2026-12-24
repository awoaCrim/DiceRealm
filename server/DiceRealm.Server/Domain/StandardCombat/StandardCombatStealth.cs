namespace DiceRealm.Server.Domain;

// The Hide action (XPHB): out of every foe's sight or behind Three-Quarters or Total Cover, a DC 15 Dexterity (Stealth) check
// makes the creature Invisible to its foes. An attack roll or a spell ends it, and so does being found: a foe finds it as its turn
// starts when it then has a clear view or its passive Perception reaches the check, or with a Search action when it sees no one else.
// The Ready action, kept to the attack: the first foe who comes within reach until the next turn may be struck with a Reaction.
public sealed partial class StandardCombatEngine
{
    public const string HideAction = "hide", GrappleAction = "grapple";
    private static StandardHold? HiddenBy(CombatUnit u) => Body(u).Holds.FirstOrDefault(h => h.Action == HideAction);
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
