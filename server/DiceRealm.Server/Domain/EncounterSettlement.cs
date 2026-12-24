namespace DiceRealm.Server.Domain;

// A written encounter settled outside a fight: the foes give up, are talked down or leave, before anyone rolls initiative or after a truce.
// It counts as won (the adventure's victory effects apply) and is no longer offered as a fight, and earns the
// same experience; treasure stays party_award's. A party that merely slips past settles nothing: the threat is still there.
public static class EncounterSettlement
{
    public static Resolution Settle(Campaign c, string encounterId, string reason, string foes = "agreed")
    {
        if (CombatEngine.InCombat(c))
            throw new GameException("encounter_settle_unavailable", "战斗已经开始，战斗里的投降用 combat_yield。", 409);
        var encounter = ContentRuntime.AvailableEncounter(c);
        if (encounter is null || encounter.Id != encounterId)
            throw new GameException("encounter_settle_unavailable", "这里没有等着开打的这场遭遇。", 409);
        // Foes who beat the party and walk away have won: the fight stays open, as after any lost one, and pays nothing.
        if (foes == "left" && c.Combat is { Status: "defeated" or "truce" } lost && lost.DefinitionId == encounterId &&
            lost.Units.Where(u => u.Team == "party").All(u => u.HitPoints <= 0))
            throw new GameException("encounter_settle_unavailable", "队伍刚败给他们，他们得胜走开不算化解，没有经验，什么都没有记：正文里写他们走了就好，活着的以后还会碰上。以后真的说服、逼退了他们，foes 写 agreed。", 409);
        reason = reason.Trim();
        if (reason.Length is < 1 or > 300 || reason.Any(char.IsControl))
            throw new GameException("encounter_settle_unavailable", "写明遭遇怎么化解的（300 字内）。", 409);
        c.SettledEncounters.Add(encounter.Id); c.ReopenedEncounters?.Remove(encounter.Id);
        ContentRuntime.Apply(c, encounter.Victory.Effects);
        // The players read this line: how it came about is the story's to tell, and the reason may quote the script.
        string title = encounter.Title.Length > 0 ? encounter.Title : encounter.StartLabel;
        return ExperienceAwards.With(c, new("resolved", "encounter.settled", title + "化解了。", null, []), ExperienceAwards.Won(c, encounter));
    }
}
