using System.Text.Json;
using System.Text.RegularExpressions;

namespace DiceRealm.Server.Application;

// The Chinese names players read for canonical English rule names ("Leather Armor", "Shield"), from the
// one generated table the client also reads (client-workbench/src/rule-names-generated.js). Text sent to
// the model goes through here so the DM sees what the players see. Mirrors rule-labels.js ruleText and
// actionLabel; ids in payloads are never translated.
public static class RuleNames
{
    private sealed record Table(Dictionary<string, string> Names, Dictionary<string, string> Build, Regex Pattern);
    private static readonly Lazy<Table> Data = new(Load);
    private static readonly Regex Bilingual = new(@"^(?:Dodge|Dash|Disengage|Search|Second Wind|Action Surge) / ", RegexOptions.CultureInvariant);
    private static readonly Regex Abbreviations = new(@"(?<![A-Za-z])(?:STR|DEX|CON|INT|WIS|CHA)(?![A-Za-z])", RegexOptions.CultureInvariant);
    private static readonly Dictionary<string, string> Abilities = new()
        { ["STR"] = "力量", ["DEX"] = "敏捷", ["CON"] = "体质", ["INT"] = "智力", ["WIS"] = "感知", ["CHA"] = "魅力" };

    // "Spell Slots (2nd)" and source ids ("class:cleric", "subclass:cleric:life") inside the engine's prose, as the page reads them.
    private static readonly Regex Slots = new(@"(?:Spell|Pact) Slots \((\d)(?:st|nd|rd|th)\)", RegexOptions.CultureInvariant);
    private static readonly Regex Sources = new(@"(?<![a-z])(?:subclass:[a-z0-9-]+:|class:|species:|background:)[a-z0-9-]+(?:/[a-z0-9:-]+)*", RegexOptions.CultureInvariant);
    private static readonly Regex FreeCast = new(@"Free: ([a-z0-9-]+) \[[^\]]+\]", RegexOptions.CultureInvariant);
    private static string Source(string part)
    {
        int colon = part.IndexOf(':'); string id = colon < 0 ? part : part[(colon + 1)..];
        return Data.Value.Build.GetValueOrDefault(colon < 0 ? "class:" + part : part) ?? Name(id);
    }

    private static Table Load()
    {
        using var stream = typeof(RuleNames).Assembly.GetManifestResourceStream("DiceRealm.Workbench.src.rule-names-generated.js")!;
        string module = new StreamReader(stream).ReadToEnd();
        var data = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(module[module.IndexOf('{')..(module.LastIndexOf('}') + 1)])!;
        var names = new Dictionary<string, string>(data["names"], StringComparer.OrdinalIgnoreCase);
        var keys = data["names"].Where(p => p.Key != p.Value).Select(p => p.Key).OrderByDescending(k => k.Length).Select(Regex.Escape);
        return new(names, data["build"], new Regex("(?<![A-Za-z0-9_-])(?:" + string.Join("|", keys) + ")(?![A-Za-z0-9_-])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    // One whole name ("Darkvision", "Leather Armor"); anything else (composite notes) stays as written.
    public static string Name(string name) => Data.Value.Names.GetValueOrDefault(name.Trim(), name);
    // A feature by its own name first: "Versatile" is also a weapon property.
    public static string Feature(string name) => Data.Value.Build.GetValueOrDefault("feature:" + name.Trim()) ?? Name(name);

    // A skill by its own name, its id on the sheet (sleight-of-hand) or the name the table uses (巧手); anything else as written.
    public static string Skill(string? name)
    {
        string key = (name ?? "").Trim().Replace('-', ' ').Replace('_', ' ');
        return Domain.Rules.Skills.FirstOrDefault(s => s.Equals(key, StringComparison.OrdinalIgnoreCase) || s.Replace(" ", "").Equals(key, StringComparison.OrdinalIgnoreCase) || Name(s) == key) ?? name ?? "";
    }

    // A damage type in any spelling, or by the name the table uses (钝击); anything else as written.
    public static string DamageType(string? name)
    {
        string key = (name ?? "").Trim();
        return Domain.Rules.DamageTypes.FirstOrDefault(t => t.Equals(key, StringComparison.OrdinalIgnoreCase) || Name(t) == key || Name(t) + "伤害" == key) ?? key;
    }
    // Everything a field accepts, spelled as it must be written, for whoever wrote something else.
    public static string Listed(IEnumerable<string> values) => string.Join("、", values.Select(v => Name(v) is var name && name != v ? v + "（" + name + "）" : v));

    // Prose with English names in it: whole names only, longest first, never inside a longer word.
    public static string Text(string text)
    {
        // "Magic动作" is the 2024 Magic action as a whole; a Shield reaction is the spell, not the armour.
        string value = Regex.Replace(Regex.Replace(text, "Magic ?动作", "魔法动作"), "Shield ?反应", "护盾术反应");
        value = Slots.Replace(value, "$1 环法术位");
        value = FreeCast.Replace(value, m => "免费施放：" + Data.Value.Build.GetValueOrDefault("spell:" + m.Groups[1].Value, m.Groups[1].Value));
        value = Sources.Replace(value, m => string.Join(" · ", m.Value.Split('/').Select(Source)));
        value = Data.Value.Pattern.Replace(value, m => Data.Value.Names.GetValueOrDefault(m.Value, m.Value));
        return Abbreviations.Replace(value, m => Abilities[m.Value]);
    }

    // A resource's engine name, as the sheet reads it: "Free: cure-wounds [background:acolyte/…]" is that spell once without a slot.
    private static readonly Regex Named = new(@"^(?:(?<die>Hit Dice) \((?<of>d\d+)\)|(?<pool>[A-Z][A-Za-z ]+) \[(?<of>[a-z]+)\]|Free: (?<spell>[a-z0-9-]+) \[.+\])$", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture);
    public static string Resource(string name)
    {
        if (Named.Match(name) is not { Success: true } match) return Text(name);
        if (match.Groups["spell"] is { Success: true, Value: var spell }) return "免费施放：" + Data.Value.Build.GetValueOrDefault("spell:" + spell, spell);
        return match.Groups["die"].Success ? "生命骰（" + match.Groups["of"].Value + "）" : Text(match.Groups["pool"].Value) + "（" + Source("class:" + match.Groups["of"].Value) + "）";
    }

    // An action label ("Shield / 自身（class:wizard）"): its leading name is read as a spell first.
    public static string Label(string text)
    {
        string value = Bilingual.Replace(text, "");
        var end = Regex.Match(value, " / |（");
        string head = value[..(end.Success ? end.Index : value.Length)];
        string slug = Regex.Replace(head.Trim().ToLowerInvariant(), "[^a-z0-9]+", "-");
        return Data.Value.Build.TryGetValue("spell:" + slug, out var spell) ? Text(spell + value[head.Length..]) : Text(value);
    }
}
