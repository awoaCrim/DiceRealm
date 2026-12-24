using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

// "I pour the healing potion into his mouth" does not make a potion. What the player's words name and nobody in the party
// has (a potion, a scroll, a spell) or can cast any more is told to the host beside the words, as a fact of this moment.
public static class ClaimedMeans
{
    // Two-character spell names (祝福, 命令) are everyday words and are left alone.
    private static readonly Lazy<(string Id, string Name)[]> Spells = new(() => AdvancementCatalog.Get().Spells
        .Select(s => (s.Id, Name: RuleNames.Label(s.Name))).Where(s => s.Name.Length >= 3).ToArray());

    // done: what this input has settled already. What it has just used up is no longer there, and was used all the same.
    public static string Told(Campaign c, string words, string done = "")
    {
        var party = PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).Select(p => PlayResources.Ensure(p.Character)).ToArray();
        bool Holds(string kind) => party.Any(ch => ch.Inventory.Any(i => i.Quantity > 0 && RuleNames.Name(i.Name).Contains(kind, StringComparison.Ordinal)));
        var facts = new List<string>();
        if (words.Contains("治疗药水", StringComparison.Ordinal) ? !party.Any(ch => MagicItems.HealingPotions(ch).Any())
            : words.Contains("药水", StringComparison.Ordinal) && !Holds("药水"))
            facts.Add((words.Contains("治疗药水", StringComparison.Ordinal) ? "治疗药水" : "药水") + "，队伍身上没有");
        if (words.Contains("卷轴", StringComparison.Ordinal) && !Holds("卷轴")) facts.Add("卷轴，队伍身上没有");
        var sources = party.SelectMany(CharacterPlayEngine.SpellSources).ToLookup(s => s.SpellId, StringComparer.Ordinal);
        if (done.Contains("药水", StringComparison.Ordinal)) facts.RemoveAll(f => f.Contains("药水", StringComparison.Ordinal));
        if (done.Contains("卷轴", StringComparison.Ordinal)) facts.RemoveAll(f => f.Contains("卷轴", StringComparison.Ordinal));
        string left = words;
        foreach (var (id, name) in Spells.Value.OrderByDescending(s => s.Name.Length))
        {
            if (!left.Contains(name, StringComparison.Ordinal)) continue;
            left = left.Replace(name, " "); // "群体疗伤术" is not also "疗伤术".
            if (done.Contains(name, StringComparison.Ordinal)) continue;
            if (!sources[id].Any()) facts.Add(name + "，队伍里没人会");
            else if (!sources[id].Any(s => s.Available && (s.Resource == "" || s.Remaining > 0))) facts.Add(name + "，现在没有法术位或次数可以施放");
        }
        return facts.Count == 0 ? "" : "玩家的话里说到：" + string.Join("；", facts.Take(6)) +
            "。他若是当场要用，这一下就没有发生：写他摸了个空或施不出来，伤势和局面照旧，不写成用上了；只是打听、想买或回忆，照常回应。";
    }
}
