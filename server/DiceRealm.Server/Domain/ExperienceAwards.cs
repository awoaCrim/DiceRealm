namespace DiceRealm.Server.Domain;

// Experience the server hands out by itself, so that it never hangs on the host remembering to: what the adventure
// writes down (its Experience table, each entry once, when its condition holds) and, for a fight no table covers —
// one prepared during play, or an adventure without a table — what the defeated stat blocks are worth.
// Coin, items and experience for deeds nobody wrote down stay the host's (party_award).
public static class ExperienceAwards
{
    // D&D 2024: experience by challenge rating.
    private static readonly Dictionary<string, int> ByChallenge = new(StringComparer.Ordinal)
    {
        ["0"] = 10, ["1/8"] = 25, ["1/4"] = 50, ["1/2"] = 100, ["1"] = 200, ["2"] = 450, ["3"] = 700, ["4"] = 1100, ["5"] = 1800,
        ["6"] = 2300, ["7"] = 2900, ["8"] = 3900, ["9"] = 5000, ["10"] = 5900, ["11"] = 7200, ["12"] = 8400, ["13"] = 10000,
        ["14"] = 11500, ["15"] = 13000, ["16"] = 15000, ["17"] = 18000, ["18"] = 20000, ["19"] = 22000, ["20"] = 25000,
        ["21"] = 33000, ["22"] = 41000, ["23"] = 50000, ["24"] = 62000, ["25"] = 75000, ["26"] = 90000, ["27"] = 105000,
        ["28"] = 120000, ["29"] = 135000, ["30"] = 155000
    };

    public static int Worth(ContentEnemy e) => ByChallenge.GetValueOrDefault(e.Stats?.Cr ?? "");

    // Every written award now due. Called as each result is recorded, whatever brought its condition about.
    public static string[] Settle(Campaign c)
    {
        if (!ContentRuntime.Ready(c) || c.Adventure!.Experience is not { } table) return [];
        return table.Where(e => !Granted(c, e.Id) && ContentRuntime.Matches(c, e.When))
            .Select(e => Grant(c, e.Id, e.Reason, e.Amount, e.Each, e.About is { } about && Revealed.AllKnow(c, about) ? e.Reason : "")).OfType<string>().ToArray();
    }
    public static Resolution Settle(Campaign c, Resolution result) => With(c, result, Settle(c));

    // An encounter overcome, by arms or by words.
    public static string[] Won(Campaign c, ContentEncounter encounter)
    {
        var lines = Settle(c).ToList();
        bool written = c.Adventure?.Scenes.Any(s => s.Encounter?.Id == encounter.Id) == true;
        int worth = encounter.Enemies.Sum(Worth);
        if (!(written && c.Adventure!.Experience is not null) && worth > 0 && !Granted(c, "encounter:" + encounter.Id) &&
            Grant(c, "encounter:" + encounter.Id, encounter.Title.Length > 0 ? encounter.Title : encounter.StartLabel, worth, false, Revealed.Fight(c, encounter)) is { } line)
            lines.Add(line);
        return lines.ToArray();
    }
    public static Resolution With(Campaign c, Resolution result, string[] lines) => lines.Length == 0 ? result : result with
    {
        Awards = [..result.Awards ?? [], ..lines],
        Changes = [..result.Changes, ..Living(c).Select(m => "growth-opportunity:" + m.Id)]
    };

    // The living share it; the fallen earn nothing. With nobody to receive it the award stays due.
    internal static (string Id, Character Character)[] Living(Campaign c) => PartyEngine.Characters(c)
        .Where(p => !GameLifecycle.Dead(c, p.Id) && p.Character.Build is not null).Select(p => (p.Id, p.Character)).ToArray();
    private static bool Granted(Campaign c, string source) => c.AdvancementAwards?.Any(a => a.Source == source) == true;
    // told: what the players read it was for; empty when that would name what they have not heard of.
    private static string? Grant(Campaign c, string source, string reason, int amount, bool each, string told)
    {
        var living = Living(c);
        int share = living.Length == 0 ? 0 : each ? amount : amount / living.Length;
        if (share < 1) return null;
        int given = 0;
        foreach (var member in living)
        {
            int room = Math.Min(share, AdvancementOpportunities.MaximumExperience - AdvancementOpportunities.Experience(c, member.Id));
            if (room < 1) continue;
            AdvancementOpportunities.Award(c, new("", c.Version, member.Id, "experience", room, reason), source);
            given++;
        }
        return given == 0 ? null : $"{(told.Length == 0 ? "" : told + "：")}{(living.Length == 1 ? living[0].Character.Name : "每人")}获得 {share} 经验值。";
    }
}
