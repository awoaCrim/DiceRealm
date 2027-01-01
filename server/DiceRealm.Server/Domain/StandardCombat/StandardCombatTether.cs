namespace DiceRealm.Server.Domain;

// Creatures the adventure keeps on a chain (ContentTether). CombatGeometry bounds every step they take, a push included; here is
// how they come to be held and how they tear loose.
public sealed partial class StandardCombatEngine
{
    private static string TetherKey(string encounterId, string anchor) => encounterId + "/" + anchor;
    private static void Tether(Campaign c, ContentEncounter definition, CombatUnit u)
    {
        if (BoardCombat.EnemyProfile(c, definition, u).Tether is not { } tether || c.BrokenTethers?.Contains(TetherKey(definition.Id, tether.Anchor)) == true) return;
        Body(u).Tether = new(tether.Anchor, tether.By, u.X, u.Y, tether.Feet, tether.Dcs);
    }
    // Somebody in sight whom it cannot get at drives it to pull. Those on one anchor share the round's single check, and it takes the
    // action of the one that makes it: the others go on straining to no more effect. True: its turn went to that.
    private bool Strain(Campaign c, CombatUnit u, ContentEnemy definition)
    {
        var b = Board(c);
        if (Body(u).Tether is not { Dcs.Length: > 0 } tether || tether.Tried == b.Round || !u.ActionAvailable || StandardMonsters.CanShoot(definition)) return false;
        var prey = b.Units.Where(Prey(b, u)).Where(z => Sees(c, u, z)).ToArray();
        if (prey.Length == 0 || prey.Any(z => CanMelee(c, u, z) || CombatGeometry.Path(b, u, (x, y) =>
                CombatGeometry.Reach(b, new() { X = x, Y = y, Id = u.Id }, z, StandardMonsters.Reach(definition)), Through(c, u)).Count > 0)) return false;
        u.ActionAvailable = false;
        int roll = Roll(20), modifier = StandardMonsters.Skill(definition, "", "strength"), dc = tether.Dcs[0]; bool passed = roll + modifier >= dc;
        var held = b.Units.Where(z => Body(z).Tether?.Anchor == tether.Anchor).ToArray(); var left = passed ? tether.Dcs[1..] : tether.Dcs;
        foreach (var z in held) Body(z).Tether = left.Length == 0 ? null : Body(z).Tether! with { Dcs = left, Tried = b.Round };
        if (left.Length == 0) (c.BrokenTethers ??= []).Add(TetherKey(b.DefinitionId, tether.Anchor));
        string came = !passed ? $"{u.Name}拼命拽着{tether.By}，没有挣开。" : left.Length > 0 ? $"{u.Name}猛拽{tether.By}，拴着的地方松动了。"
            : $"{u.Name}一阵猛拽，{tether.By}脱开了：{string.Join("、", held.Where(z => !Body(z).Dead).Select(z => z.Name))}挣脱了束缚。";
        Add(c, "tether", u.Id, $"{came}力量检定 d20 [{roll}] {modifier:+0;-0;+0} = {roll + modifier} vs DC {dc}。",
            check: new("strength", "", [roll], roll, modifier, roll + modifier, dc, passed, "normal"), displayText: came);
        return true;
    }
}
