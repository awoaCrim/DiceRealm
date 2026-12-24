namespace DiceRealm.Server.Domain;

// What a check or save outside a fight does to its character when it goes wrong (a trap, a fall, a hazard), frozen before
// the roll. Damage: the dice the server rolls; HalfOnSuccess: a save that succeeds takes half; Conditions last Minutes (Prone
// until the character stands); Exhaustion: levels gained.
public sealed record SceneHarm(RuleDamage? Damage, bool HalfOnSuccess, string[] Conditions, int Minutes, int Exhaustion);

public static class ExplorationHarm
{
    // Conditions a hazard can leave: the standard ones but Grappled (it needs a grappler), Invisible and Petrified.
    public static readonly string[] Conditions = ["Blinded", "Charmed", "Deafened", "Frightened", "Incapacitated", "Paralyzed", "Poisoned", "Prone",
        "Restrained", "Stunned", "Unconscious"];
    public const string TimedCondition = "condition/";

    public static bool Valid(SceneHarm h) => (h.Damage is null || Rules.Dice(h.Damage) && h.Damage.Count > 0 && Rules.DamageTypes.Contains(h.Damage.Type)) &&
        h.Conditions is { Length: <= 3 } && h.Conditions.All(Conditions.Contains) && h.Conditions.Distinct().Count() == h.Conditions.Length &&
        (h.Conditions.All(x => x == "Prone") ? h.Minutes == 0 : h.Minutes is >= 1 and <= 1440) && h.Exhaustion is >= 0 and <= 2 &&
        (!h.HalfOnSuccess || h.Damage is not null) && (h.Damage is not null || h.Conditions.Length > 0 || h.Exhaustion > 0);

    public static string Text(SceneHarm h) => "失败：" + string.Join("，", new[]
    {
        h.Damage is { } d ? $"{d.Count}d{d.Die}{(d.Bonus != 0 ? d.Bonus.ToString("+0;-0") : "")} {d.Type}伤害" + (h.HalfOnSuccess ? "（成功减半）" : "") : "",
        h.Conditions.Length > 0 ? string.Join("、", h.Conditions) + (h.Minutes > 0 ? $" {Duration(h.Minutes)}" : "") : "",
        h.Exhaustion > 0 ? $"力竭 {h.Exhaustion} 级" : ""
    }.Where(x => x != "")) + "。";
    private static string Duration(int minutes) => minutes % 60 == 0 ? $"{minutes / 60} 小时" : $"{minutes} 分钟";

    // The roll's consequence on its character: damage (Resistance halves it, Temporary Hit Points take it first), conditions,
    // Exhaustion, the Constitution save that keeps concentration, and the fall to 0 Hit Points.
    public static string Apply(Campaign c, string actorId, SceneHarm h, DiceCheck check, RulesEngine rules)
    {
        var ch = PartyEngine.CharacterFor(c, actorId); var told = new List<string>();
        int taken = 0; bool down = ch.HitPoints == 0;
        // Evasion: a DEX save for half takes nothing on a success and half on a failure.
        bool evades = h.HalfOnSuccess && check.TestKind == "save" && check.Ability == "dexterity" && RulesEngine.Evasion(ch);
        if (evades && check.Success) told.Add("Evasion，未受伤害");
        else if (h.Damage is { } d && (!check.Success || h.HalfOnSuccess))
        {
            int[] rolls = rules.RollDice(d.Count, d.Die); int rolled = Math.Max(0, rolls.Sum() + d.Bonus);
            int amount = check.Success || evades ? rolled / 2 : rolled;
            // A lasting spell's Resistance (Protection from Energy) counts as the character's own.
            bool resisted = ch.BuildMechanics?.Resistances.Contains(d.Type, StringComparer.OrdinalIgnoreCase) == true ||
                (ch.Effects ?? []).Any(e => e.Hold?.Mods?.Resist?.Contains(d.Type) == true);
            if (resisted) amount /= 2;
            int absorbed = Math.Min(amount, ch.TemporaryHitPoints); taken = amount - absorbed;
            int left = Math.Max(0, ch.HitPoints - taken), overflow = taken - ch.HitPoints;
            ch = ch with { TemporaryHitPoints = ch.TemporaryHitPoints - absorbed, HitPoints = left };
            // Death Ward: the first drop to 0 leaves 1 Hit Point, and the spell ends.
            if (left == 0 && ch.HitPoints == 0 && !down && (ch.Effects ?? []).FirstOrDefault(e => e.Hold?.Mods?.DeathWard == true) is { } ward)
            {
                ch = ch with { HitPoints = 1, Effects = ch.Effects!.Where(e => e != ward).ToArray() }; left = 1; overflow = 0;
                told.Add($"{ward.Name}：降到1HP而非0，法术结束");
            }
            told.Add($"{d.Count}d{d.Die} [{string.Join(",", rolls)}]{(d.Bonus != 0 ? d.Bonus.ToString("+0;-0") : "")}" + (check.Success ? " 减半" : evades ? " Evasion减半" : "") +
                (resisted ? " 抗性减半" : "") + $" = {amount} {d.Type}伤害" + (absorbed > 0 ? $"（临时生命吸收{absorbed}）" : "") + $"，HP {left}/{ch.MaxHitPoints}");
            // Massive damage: what is left after dropping to 0 equals the Hit Point maximum.
            if (left == 0 && overflow >= ch.MaxHitPoints)
            {
                PartyEngine.SetCharacter(c, actorId, GameLifecycle.Kill(ch, c.ElapsedSeconds) with { Concentration = null });
                CharacterEngine.Sync(c);
                return string.Join("；", told) + $"；剩余伤害{overflow}不低于生命上限，{ch.Name}当场死亡。";
            }
        }
        if (!check.Success)
        {
            var added = h.Conditions.Where(x => !ch.Conditions.Contains(x)).ToArray();
            var timed = h.Minutes == 0 ? [] : h.Conditions.Where(x => x != "Prone")
                .Select(x => new TimedEffect(TimedCondition + x, x, c.ElapsedSeconds + 60L * h.Minutes)).ToArray();
            ch = ch with { Conditions = [.. ch.Conditions, .. added], Exhaustion = Math.Min(6, ch.Exhaustion + h.Exhaustion),
                Effects = [.. (ch.Effects ?? []).Where(e => !timed.Any(t => t.Id == e.Id)), .. timed] };
            if (h.Conditions.Length > 0) told.Add("陷入" + string.Join("、", h.Conditions) + (h.Minutes > 0 ? $"，持续{Duration(h.Minutes)}" : ""));
            if (h.Exhaustion > 0) told.Add($"力竭 +{h.Exhaustion}（现为{ch.Exhaustion}级）");
        }
        // Damage at 0 Hit Points is a failed death save; three of them kill.
        if (down && taken > 0)
        {
            var saves = ch.Dying ?? new(0, 0, false);
            saves = new(saves.Stable ? 0 : saves.Successes, (saves.Stable ? 0 : saves.Failures) + 1, false);
            ch = saves.Failures >= 3 ? GameLifecycle.Kill(ch, c.ElapsedSeconds) : ch with { Dying = saves };
            told.Add(saves.Failures >= 3 ? $"{ch.Name}在0HP时再受伤害，死亡豁免失败累计3次，已经死亡" : $"{ch.Name}在0HP时受伤，记一次死亡豁免失败（累计{saves.Failures}）");
        }
        else if (ch.HitPoints == 0 && taken > 0)
        {
            ch = ch with { Conditions = [.. ch.Conditions.Where(x => x is not ("Unconscious" or "Prone")), "Unconscious", "Prone"], Concentration = null, Dying = new(0, 0, false) };
            told.Add($"{ch.Name}降至0HP，昏迷倒地，开始死亡豁免");
        }
        // Damage asks the concentrating character for a Constitution save: DC 10 or half the damage, up to 30.
        else if (taken > 0 && ch.Concentration is { } held)
        {
            int dc = Math.Min(30, Math.Max(10, taken / 2));
            PartyEngine.SetCharacter(c, actorId, ch);
            // Bless and the like add to it (and a "next roll" effect is spent).
            var keep = ExplorationSpells.Lend(c, actorId, rules.SheetTest(ch, new("concentration", "constitution", "constitution", "", 0, true),
                ch.BuildMechanics?.Feats.Contains("war-caster") == true ? "advantage" : "normal"), rules);
            ch = PartyEngine.CharacterFor(c, actorId);
            bool kept = keep.Mode != "automatic-failure" && keep.Total >= dc;
            told.Add($"专注豁免 CON d20 [{string.Join(",", keep.Rolls)}] {keep.Modifier:+0;-0;+0}" +
                (keep.BonusRolls is { Length: > 0 } extra ? " " + string.Join(" ", extra.Select(x => x.ToString("+0;-0"))) : "") +
                $" = {keep.Total} vs DC{dc}，" + (kept ? "维持专注" : $"{SpellCards.All.GetValueOrDefault(held.SpellId)?.Label ?? held.SpellId}的专注中断"));
            if (!kept) ch = ch with { Concentration = null };
        }
        PartyEngine.SetCharacter(c, actorId, ch);
        CharacterEngine.Sync(c);
        return string.Join("；", told) + "。";
    }

    // A condition put on by a hazard ends when its time does (CharacterEngine.Sync), unless another still holds it.
    public static string[] Expired(Character ch, TimedEffect[] kept) => (ch.Effects ?? [])
        .Where(e => e.Id.StartsWith(TimedCondition, StringComparison.Ordinal) && !kept.Contains(e))
        .Select(e => e.Name).Where(x => !kept.Any(k => k.Id == TimedCondition + x)).ToArray();
}
