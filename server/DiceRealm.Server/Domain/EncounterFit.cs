using System.Text.RegularExpressions;

namespace DiceRealm.Server.Domain;

// The room's difficulty, the admin's choice: how strong each foe is, never how many there are (EncounterFit).
public static class Difficulty
{
    public const string Easy = "easy", Standard = "standard", Hard = "hard";
    public static bool Valid(string? value) => value is Easy or Standard or Hard;
    public static string Of(Campaign c) => c.Difficulty ?? Standard;

    // Encounters already laid out keep the foes they were laid out with.
    public static Resolution Set(Campaign c, string difficulty)
    {
        if (!Valid(difficulty)) throw new GameException("invalid_difficulty", "难度只能是轻松、标准或困难。");
        foreach (string id in (c.Board?.Entities ?? []).Where(e => e.Source.Kind == "enemy").Select(e => e.Source.EncounterId)
            .Append(c.Combat?.DefinitionId ?? "").Where(id => id.Length > 0).Distinct().ToArray()) EncounterFit.Freeze(c, id);
        c.Difficulty = difficulty;
        return new("resolved", "party.difficulty", "难度已改为" + difficulty switch { Easy => "轻松", Hard => "困难", _ => "标准" } + "。", null, []);
    }
}

// A written encounter as this table meets it. Its foes are always as many as written: being outnumbered is an ordinary
// fight, and numbers are no part of difficulty (user 2026-12-22). What changes is how strong each is — its Hit Points and
// its level: easy lowers both, hard raises both, and a party smaller than the adventure was written for (PartySize) meets
// foes with fewer Hit Points, a level lower once it is half that size. Kept from the moment it is laid out.
public static class EncounterFit
{
    public static ContentEncounter Fit(Campaign c, ContentEncounter written)
    {
        if (c.FittedEncounters?.FirstOrDefault(e => e.Id == written.Id) is { } kept) return kept;
        int living = PartyEngine.Characters(c).Count(p => !GameLifecycle.Dead(c, p.Id));
        double share = c.Adventure?.PartySize is { } size && living > 0 ? Math.Min(1, living / (double)size) : 1;
        var (hitPoints, level) = Strength(c, share);
        return hitPoints == 1 && level == 0 ? written : written with { Enemies = written.Enemies.Select(e => Adjust(e, hitPoints, level)).ToArray() };
    }
    // A foe the host prepares in play was budgeted for the actual party: only the difficulty changes it.
    public static ContentEnemy Prepared(Campaign c, ContentEnemy enemy)
    {
        var (hitPoints, level) = Strength(c, 1);
        return hitPoints == 1 && level == 0 ? enemy : Adjust(enemy, hitPoints, level);
    }
    public static void Freeze(Campaign c, string encounterId)
    {
        if (c.FittedEncounters?.Any(e => e.Id == encounterId) == true ||
            c.Adventure?.Scenes.Select(s => s.Encounter).FirstOrDefault(e => e?.Id == encounterId) is not { } written) return;
        // Kept even when nothing was changed: a death mid-fight must not weigh the foes again.
        (c.FittedEncounters ??= []).Add(Fit(c, written));
    }

    private static (double HitPoints, int Level) Strength(Campaign c, double share)
    {
        double hitPoints = (1 + share) / 2; int level = share <= .5 ? -1 : 0;
        return Difficulty.Of(c) switch
        {
            Difficulty.Easy => (hitPoints * .8, level - 1), Difficulty.Hard => (hitPoints * 1.5, level + 2), _ => (hitPoints, level)
        };
    }
    // Hit Points stay within what the stat block's Hit Dice can roll. A level is one step of what it does: attack rolls,
    // damage and save DCs.
    private static ContentEnemy Adjust(ContentEnemy e, double factor, int level)
    {
        int hitPoints = (int)Math.Round(e.HitPoints * factor);
        if (e.Stats is { } block && Regex.Match(block.HitDice, @"^(\d+)d(\d+)(?: ?([+-]) ?(\d+))?$") is { Success: true } dice)
        {
            int count = int.Parse(dice.Groups[1].Value), bonus = dice.Groups[4].Success ? int.Parse(dice.Groups[4].Value) * (dice.Groups[3].Value == "-" ? -1 : 1) : 0;
            hitPoints = Math.Clamp(hitPoints, Math.Max(1, count + bonus), Math.Max(1, count * int.Parse(dice.Groups[2].Value) + bonus));
        }
        hitPoints = Math.Clamp(hitPoints, 1, 500);
        RuleDamage[] Harder(RuleDamage[] damage) => damage.Select((d, i) => i == 0 && d.Count > 0 ? d with { Bonus = Math.Max(Math.Min(d.Bonus, 0), d.Bonus + level) } : d).ToArray();
        RuleEffect? Effect(RuleEffect? r) => r is null ? null : r with { Save = r.Save is { } save ? save with { Dc = Math.Clamp(save.Dc + level, 5, 30) } : null,
            EscapeDc = r.EscapeDc > 0 ? Math.Clamp(r.EscapeDc + level, 5, 30) : 0 };
        return e with
        {
            HitPoints = hitPoints, AttackBonus = e.AttackBonus + level, DamageBonus = Math.Max(Math.Min(e.DamageBonus, 0), e.DamageBonus + level),
            Stats = e.Stats is not { } s ? null : s with
            {
                HitPoints = hitPoints, Attacks = s.Attacks.Select(a => a with { Bonus = a.Bonus + level, Damage = Harder(a.Damage), Effect = Effect(a.Effect) }).ToArray(),
                SaveActions = s.SaveActions.Select(a => a with { Effect = Effect(a.Effect)! with { Damage = Harder(a.Effect.Damage) } }).ToArray()
            }
        };
    }
}
