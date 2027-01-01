namespace DiceRealm.Server.Domain;

// Surrender. 2024 leaves it to the DM's reading of the creature; here it is either written in the adventure
// (an enemy's Yield: its hit point threshold and what giving up settles) or the host's call when a parley,
// a threat or a hopeless fight breaks an enemy's will. Either way the engine makes it so: the creature stays
// where it is, takes no more turns and is nobody's opponent; the fight is won once no hostile one stands.
public sealed partial class StandardCombatEngine
{
    private static ContentYield? YieldProfile(Campaign c, CombatUnit unit)
    {
        if (unit.Standard?.Summon is not null || unit.Standard?.Half?.From is not null) return null;
        try { return BoardCombat.EnemyProfile(c, unit).Yield; }
        catch (GameException) { return null; }
    }

    private static void Surrender(Campaign c, CombatUnit unit, ContentEffect[] effects, string text)
    {
        Body(unit).Yielded = true; Body(unit).Fleeing = null;
        if (c.Combat!.ActiveActorId == unit.Id) unit.ActionAvailable = unit.BonusActionAvailable = unit.ReactionAvailable = false;
        ContentRuntime.Apply(c, effects);
        Add(c, "yield", unit.Id, text, displayText: text);
    }

    // The host's call, between decisions: never inside a pending reaction, save or queued turn.
    public Resolution Yield(Campaign c, string unitId, string reason)
    {
        var unit = Breakable(c, unitId, reason); int before = Board(c).LogSequence;
        Surrender(c, unit, YieldProfile(c, unit)?.Effects ?? [], $"{unit.Name}放下武器，投降了。");
        Finish(c);
        BoardCombat.Commit(c);
        return Result(c, "combat.yield", before);
    }
    // A foe whose will the host may rule on now: still standing, and nothing half settled on the board.
    private static CombatUnit Breakable(Campaign c, string unitId, string reason)
    {
        var b = Board(c);
        if (b.Status != "active" || b.Standard?.Wait is not null || c.StandardCombatFlow?.Steps.Count > 0)
            throw new GameException("invalid_yield", "现在不能处理投降和逃跑：还有人的反应或豁免没结算完。", 409);
        var unit = b.Units.FirstOrDefault(u => u.Id == unitId);
        if (unit is null || !Enemy(unit) || unit.Withdrawn || Body(unit).Dead || unit.HitPoints <= 0 || Body(unit).Yielded)
            throw new GameException("invalid_yield", "只有还站着、没有离场、也没投降过的敌人可以投降或逃跑。", 409);
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 200)
            throw new GameException("invalid_yield", "写明他为什么不打了（200 字内）。", 409);
        return unit;
    }

    // Both sides stop: the foes take the party's surrender, or a bargain is struck with blades still out. Nobody has won,
    // the foes are where they were and the encounter stays open; what they do with the party is the story's. It may come
    // while the fallen wait to roll: they go on dying outside the fight, where a teammate can now reach them. With no teammate left standing it is the foes who want them alive, and see to it that they are.
    public Resolution Truce(Campaign c, string reason)
    {
        var b = Board(c);
        if (b.Status != "active" || b.Standard?.Wait is { Kind: not "death" } || c.StandardCombatFlow?.Steps.Count > 0)
            throw new GameException("invalid_truce", "现在不能停手：还有人的反应或豁免没结算完。", 409);
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > 200)
            throw new GameException("invalid_truce", "写明双方为什么停手（200 字内）。", 409);
        int before = b.LogSequence;
        foreach (var roll in c.PendingRolls.Where(r => r.Status == "pending" && r.Intent?.Kind.StartsWith("combat.", StringComparison.Ordinal) == true))
        {
            roll.Status = "cancelled";
            roll.Result = new("cancelled", "roll.cancel", "双方停手，这次投掷作罢。", null, [], RollId: roll.Id, IntentId: roll.IntentId);
        }
        var members = b.Units.Where(u => !Enemy(u) && !Npc(u) && !Body(u).Dead).ToArray();
        var spared = members.Any(u => u.HitPoints > 0) ? [] : members.Where(u => !Body(u).Stable).ToArray();
        foreach (var u in spared) MakeStable(c, u);
        Close(c, "truce");
        // Why they stopped may be the foe's own reckoning: it stays with the host, the terms are told in the story.
        Add(c, "truce", "system", "双方停手，战斗结束。", displayText: "双方停手，战斗结束。");
        foreach (var u in spared) Add(c, "stable", u.Id, u.Name + "被止住血，伤势稳定，仍未苏醒。", displayText: u.Name + "被止住血，伤势稳定，仍未苏醒。");
        BoardCombat.Commit(c);
        return Result(c, "combat.truce", before);
    }
}
