namespace DiceRealm.Server.Domain;

// A character at 0 Hit Points outside a fight. There are no turns, so each death save is the dying player's own roll, six
// seconds of shared time apart; a companion can heal or stabilize them between rolls. A stable character wakes with 1 Hit
// Point after 1d4 hours.
public static class ExplorationDying
{
    public static bool Dying(Character ch) => ch.HitPoints == 0 && ch.Dying is { Stable: false } && !GameLifecycle.Dead(ch);
    public static bool Stable(Character ch) => ch.HitPoints == 0 && ch.Dying is { Stable: true } && !GameLifecycle.Dead(ch);
    public static ActionChoice[] Choices(Campaign c)
    {
        var ch = c.ActingCharacter;
        return Dying(ch) ? [new("character.death_save", "", "死亡豁免")] : Stable(ch) ? [new("character.recover_stable", "", "恢复意识 · " +
            (ch.Dying!.WakesAt is { } wakes ? $"约 {Math.Max(1, (wakes - c.ElapsedSeconds + 3599) / 3600)}" : "1–4") + " 小时")] : [];
    }
    public static int Modifier(Character ch) => RulesEngine.DeathSaveParts(ch).Sum(p => p.Value);

    // d20: 10 or higher succeeds, a 1 counts as two failures, a 20 brings the character back with 1 Hit Point. Bless adds to it.
    public static (string Summary, DiceCheck Check) Save(Campaign c, RulesEngine rules)
    {
        var ch = c.ActingCharacter; var saves = ch.Dying!; string[] use = RollAids.Take(c); bool lucky = use.Contains(RollAids.Luck);
        // Beacon of Hope: Advantage on death saves.
        lucky |= (ch.Effects ?? []).Any(e => e.Hold?.Mods?.Favored?.Contains("death") == true);
        int[] rolls = rules.RollDice(lucky ? 2 : 1, 20); int roll = rolls.Max(), modifier = Modifier(ch);
        var check = ExplorationSpells.Lend(c, c.ActingActorId, new DiceCheck("", "Death Saving Throw", rolls, roll, modifier, roll + modifier, 10,
            roll == 20 || roll != 1 && roll + modifier >= 10, lucky ? "advantage" : "normal", TestKind: "save"), rules);
        // Heroic Inspiration or a Bardic die may answer a failure; a natural 1 is still two failures unless rerolled.
        check = RollAids.Finish(c, c.ActingActorId, check, use, rules, naturals: true); roll = check.Selected;
        ch = c.ActingCharacter;
        // The dice are in the check; the summary says where the saves now stand.
        string told;
        if (roll == 20) { ch = Wake(ch); told = $"{ch.Name}自然20，恢复1HP苏醒。"; }
        else
        {
            saves = roll == 1 ? saves with { Failures = saves.Failures + 2 } : check.Total >= 10 ? saves with { Successes = saves.Successes + 1 } : saves with { Failures = saves.Failures + 1 };
            string natural = roll == 1 ? "自然1记两次失败，" : "";
            if (saves.Failures >= 3) { ch = GameLifecycle.Kill(ch, c.ElapsedSeconds); told = $"{natural}{ch.Name}死亡豁免失败累计3次，已经死亡。"; }
            else if (saves.Successes >= 3) { ch = Stabilize(ch, c.ElapsedSeconds, rules); told = $"{ch.Name}死亡豁免成功累计3次，伤势稳定，仍昏迷。"; }
            else { ch = ch with { Dying = saves }; told = $"{natural}{ch.Name}死亡豁免累计成功{saves.Successes}次、失败{saves.Failures}次。"; }
        }
        c.ActingCharacter = ch;
        CharacterEngine.Advance(c, NaturalActions.ExplorationSeconds);
        return (told, check);
    }
    public static string Recover(Campaign c, RulesEngine rules)
    {
        long left = Left(c, c.ActingActorId, rules);
        CharacterEngine.Advance(c, left);
        return $"过了约 {Hours(left)} 小时，{c.ActingCharacter.Name}恢复1HP苏醒；未恢复其他资源。";
    }
    // How long a stable character still lies there. One who became stable in a fight has their 1d4 hours rolled here.
    public static long Left(Campaign c, string actorId, RulesEngine rules)
    {
        var ch = PartyEngine.CharacterFor(c, actorId);
        if (ch.Dying!.WakesAt is null)
            PartyEngine.SetCharacter(c, actorId, ch = ch with { Dying = ch.Dying with { WakesAt = c.ElapsedSeconds + rules.RollDice(1, 4)[0] * 3600L } });
        return Math.Max(0, ch.Dying!.WakesAt!.Value - c.ElapsedSeconds);
    }
    public static long Hours(long seconds) => Math.Max(1, (seconds + 3599) / 3600);
    // Time has passed, whatever the party spent it on: whoever has lain stable long enough is awake.
    public static void ComeRound(Campaign c, long from)
    {
        if (CombatEngine.InCombat(c)) return;
        foreach (var (id, ch) in PartyEngine.Characters(c).Where(p => Stable(p.Character)).ToArray())
        {
            long wakes = ch.Dying!.WakesAt ?? from + new ServerDice().Roll(4) * 3600L;
            PartyEngine.SetCharacter(c, id, wakes <= c.ElapsedSeconds ? Wake(ch) : ch with { Dying = ch.Dying with { WakesAt = wakes } });
        }
    }
    // Whoever comes to outside a fight is up again as well: there, getting up costs nothing.
    public static string[] Awake(string[] conditions) => [.. conditions.Where(x => x is not ("Unconscious" or "Prone"))];
    // Back to 1 Hit Point.
    public static Character Wake(Character ch) => ch with { HitPoints = Math.Max(1, ch.HitPoints), Dying = null,
        Conditions = Awake(ch.Conditions) };
    // A companion stabilizes the dying character (a DC 10 Wisdom (Medicine) check, Spare the Dying).
    public static Character Stabilize(Character ch, long now, RulesEngine rules) =>
        Dying(ch) ? ch with { Dying = new(0, 0, true, now + rules.RollDice(1, 4)[0] * 3600L) } : ch;
}
