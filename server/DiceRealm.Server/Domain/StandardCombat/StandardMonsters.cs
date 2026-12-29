namespace DiceRealm.Server.Domain;

// An enemy's rules: from its stat block (a monster placed from the rules package) or, for an authored
// enemy, from the few numbers its adventure gives (one attack, saves only when written).
public static class StandardMonsters
{
    public static ContentEnemy FromStats(string id, string name, int x, int y, string rulesId, MonsterStats s, string? tactic)
    {
        var first = s.Attacks.FirstOrDefault(); var part = first?.Damage[0];
        return new(id, name, x, y, s.HitPoints, s.ArmorClass, s.Speed.GetValueOrDefault("walk"), s.Initiative,
            first?.Bonus ?? 0, part?.Count ?? 0, part?.Die ?? 0, part?.Bonus ?? 0, tactic, rulesId, null, s);
    }
    // A placed monster: a package id, a valid stat block and the numbers copied from it.
    public static bool Matches(ContentEnemy e) => e.Stats is { } s && s.Valid() && s.Attacks.Length > 0 &&
        e.RulesId is { } id && id.StartsWith("monster:", StringComparison.Ordinal) && e.SavingThrows is null &&
        e.HitPoints == s.HitPoints && e.ArmorClass == s.ArmorClass && e.Speed == s.Speed.GetValueOrDefault("walk") && e.InitiativeModifier == s.Initiative;
    public static int? Save(ContentEnemy e, string ability) => e.Stats is { } s ? s.Saves[ability] : e.SavingThrows?.GetValueOrDefault(ability);
    // "Medium or Small" is the stat block's leave to choose, not a small creature: it is Medium unless somebody says otherwise.
    public static string? Size(ContentEnemy e) => e.Stats?.Size is not { } sizes ? null : sizes.Contains("M") ? "M" : sizes[0];
    public static bool Larger(ContentEnemy e) => Size(e) is "L" or "H" or "G";
    public static bool Is(ContentEnemy e, params string[] types) => e.Stats is { } s && types.Contains(s.Type);
    public static MonsterFeatures? Features(ContentEnemy e) => e.Stats?.Features;
    public static bool ConditionImmune(ContentEnemy e, string condition) => e.Stats?.ConditionImmunities.Contains(condition, StringComparer.OrdinalIgnoreCase) == true;
    // A skill check: the listed bonus, else the ability modifier (an authored enemy uses its save, else 0).
    public static int Skill(ContentEnemy e, string skill, string ability) => e.Stats is { } s
        ? s.Skills.TryGetValue(skill, out int bonus) ? bonus : s.Abilities[ability] / 2 - 5
        : Save(e, ability) ?? 0;
    public static MonsterAttack[] Attacks(ContentEnemy e) => e.Stats?.Attacks ??
        [new("Attack", "攻击", true, false, e.AttackBonus, 5, 0, 0, [new(e.DamageDice, e.DamageDie, e.DamageBonus, "Bludgeoning")], [], null)];
    public static MonsterAttack? Attack(ContentEnemy e, string? name) => Attacks(e).FirstOrDefault(a => a.Name == (name ?? Attacks(e)[0].Name));
    public static bool CanShoot(ContentEnemy e) => Attacks(e).Any(a => a.Ranged);
    public static MonsterAttack? Best(ContentEnemy e, bool ranged) => Attacks(e).Where(a => ranged ? a.Ranged : a.Melee).OrderByDescending(Average).FirstOrDefault();
    public static int Reach(ContentEnemy e) => Attacks(e).Where(a => a.Melee).Select(a => a.Reach).DefaultIfEmpty(0).Max();
    private static double Average(MonsterAttack a) => a.Damage.Sum(d => d.Count * (d.Die + 1) / 2.0 + d.Bonus);
    // The attacks of one turn: the best multiattack option made of attacks that fit (melee or ranged),
    // else the single best attack that fits.
    // locked: attacks the monster can't make now (it holds someone with them).
    public static string[] Routine(ContentEnemy e, bool ranged, IReadOnlyCollection<string>? locked = null)
    {
        bool Fits(string name) => Attacks(e).Any(a => a.Name == name && (ranged ? a.Ranged : a.Melee)) && locked?.Contains(name) != true;
        if (Attacks(e).Where(a => (ranged ? a.Ranged : a.Melee) && locked?.Contains(a.Name) != true).OrderByDescending(Average).FirstOrDefault() is not { } best) return [];
        var options = (e.Stats?.Multiattack ?? []).Select(o => o.TryGetValue("any", out int count)
            ? o.Keys.Where(k => k != "any" && Fits(k)).OrderByDescending(k => Average(Attack(e, k)!)).Take(1).SelectMany(k => Enumerable.Repeat(k, count)).ToArray()
            : o.All(p => Fits(p.Key)) ? o.SelectMany(p => Enumerable.Repeat(p.Key, p.Value)).ToArray() : []).Where(x => x.Length > 0);
        return options.OrderByDescending(x => x.Sum(n => Average(Attack(e, n)!))).FirstOrDefault() ?? [best.Name];
    }
}
