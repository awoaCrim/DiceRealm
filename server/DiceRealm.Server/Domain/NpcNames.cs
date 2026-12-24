using System.Text.RegularExpressions;

namespace DiceRealm.Server.Domain;

// XDMG 84 permits adapted/invented names and nicknames. These short Chinese combinations
// are original fallback nicknames, not an official translation or a reproduced book table.
public static class NpcNames
{
    public const int Version = 41;
    private static readonly Regex Generic = new(
        @"^(?:地精战士|地精伏兵|地精|骷髅战士|骷髅兵|骷髅|僵尸|伏兵|敌人|敌方|敌方单位|守卫|卫兵|强盗|土匪|村民|路人|人物|无名氏|未命名|狼|野狼|熊|野猪|蜘蛛|NPC|enemy|ambusher|guard|bandit|goblin warrior|goblin|skeleton|zombie|wolf|bear|boar|spider)(?:[\s#＃·._-]*[0-9０-９]+)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] First = ["苔", "雾", "岚", "砂", "墨", "霜", "暮", "松", "榆", "溪", "榛", "栎", "芦", "杉", "砚", "岫"];
    private static readonly string[] Last = ["铃", "枝", "石", "穗", "翎", "叶", "砾", "弦", "扣", "笛", "芽", "纹", "棱", "帆", "豆", "缕"];

    public static bool IsGeneric(string name) => Generic.IsMatch(name.Trim());

    public static HashSet<string> Reserved(Campaign c, IEnumerable<string> proposed) =>
        (c.Board?.Entities.Select(e => e.Appearance.Name) ?? []).Concat(PartyEngine.Characters(c).Select(p => p.Character.Name))
            .Concat(proposed).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Only fallbacks must be distinct. Deliberately equal supplied proper names remain valid;
    // mechanical identity always comes from an entity/source ID, never from this set.
    public static string ForCreation(string name, ISet<string> reserved)
    {
        if (!IsGeneric(name)) { reserved.Add(name); return name; }
        return Combinations().First(reserved.Add);
    }

    // Whether a passage speaks of someone. A person is also called by a part of the name (巴森 for 艾尔玛·巴森) or by the
    // name without its two-character title (格罗 for 格罗国王).
    public static bool Mentioned(string text, string name, bool person) => text.Contains(name, StringComparison.Ordinal) || person &&
        (name.Contains('·') ? name.Split('·').Any(part => part.Length > 1 && text.Contains(part, StringComparison.Ordinal))
            : name.Length >= 4 && text.Contains(name[..^2], StringComparison.Ordinal));

    public static string EnemyName(Campaign c, ContentEnemy e) => e.NpcId is { } id && c.Adventure?.Npcs.FirstOrDefault(n => n.Id == id) is { } npc
        ? ContentRuntime.PublicName(c, npc) : e.Name;
    // Several of a kind in one fight are told apart (持弓地精甲、持弓地精乙): on the map, in the turn order, in the records and
    // so in the telling. Creature names that get a nickname of their own when they appear keep to that.
    public static string InstanceName(Campaign c, ContentEncounter encounter, ContentEnemy e)
    {
        string name = EnemyName(c, e);
        if (e.NpcId is not null || IsGeneric(name)) return name;
        var alike = encounter.Enemies.Where(o => o.NpcId is null && o.Name == e.Name).ToArray();
        int at = Array.FindIndex(alike, o => o.Id == e.Id);
        return alike.Length < 2 || at < 0 ? name : alike.Length <= Stems.Length ? name + Stems[at] : name + (at + 1);
    }
    private const string Stems = "甲乙丙丁戊己庚辛壬癸";
    // What several told apart only by their mark have in common (红标帮恶霸甲、红标帮恶霸乙).
    public static string Kind(string name) => name.Length > 2 && Stems.Contains(name[^1]) ? name[..^1] : name.TrimEnd("0123456789 ".ToCharArray()) is { Length: > 1 } kind ? kind : name;
    public static ContentEnemy[] EncounterInstances(Campaign c, ContentEnemy[] templates, int namingVersion)
    {
        // An adventure's person in the fight goes by the name the party knows them by when it begins.
        templates = templates.Select(e => e with { Name = EnemyName(c, e) }).ToArray();
        if (namingVersion < Version) return templates;
        var reserved = Reserved(c, templates.Select(e => e.Name));
        return templates.Select(e => e with { Name = ForCreation(e.Name, reserved) }).ToArray();
    }

    private static IEnumerable<string> Combinations()
    {
        for (int offset = 0; offset < Last.Length; offset++)
            for (int i = 0; i < First.Length; i++) yield return First[i] + Last[(i + offset) % Last.Length];
        // The board holds at most 2048 entities; these original combinations also cover a
        // full board without changing a nickname into a creature-type serial number.
        foreach (string first in First)
            foreach (string middle in First)
                foreach (string last in Last) yield return first + middle + last;
    }
}
