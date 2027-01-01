using System.Text;
using System.Text.RegularExpressions;

namespace DiceRealm.Server.Domain;

// The host writes the story in blocks: a stretch of narration, a stretch in which somebody speaks (what they do and what they
// say run together, the words in “”), or a word of the host's own to the players across the table. On record each block is one
// paragraph, and one with a speaker says whose it is in a mark prose never uses: 〔名字〕巴克头也没抬，“不打？”, 〔主持〕那过个察觉。
// The page (story-dialogue.js) and the history read the mark; nobody works out from the wording who spoke.
public static partial class StoryBlocks
{
    // The host speaking as themselves, outside the story.
    public const string Host = "主持";

    [GeneratedRegex(@"\s*\n\s*")] private static partial Regex Break();
    [GeneratedRegex("^〔([^〔〕\n]{1,40})〕([^\n]+)$", RegexOptions.Multiline)] private static partial Regex Marked();
    [GeneratedRegex("“([^“”\n]*)”")] private static partial Regex Quoted();

    // Everybody who speaks in the story, and the words they say in that paragraph.
    public static IEnumerable<(string Speaker, string Words, string Line)> Speech(string story) =>
        Marked().Matches(story).Where(m => m.Groups[1].Value != Host)
            .Select(m => (m.Groups[1].Value, string.Concat(Quoted().Matches(m.Groups[2].Value).Select(q => q.Groups[1].Value)), m.Value));

    public static IEnumerable<(string? Speaker, string Text)> Of(string story) => Break().Split(story.Trim()).Where(line => line.Length > 0)
        .Select(line => Marked().Match(line) is { Success: true } said ? (said.Groups[1].Value, said.Groups[2].Value) : ((string?)null, line));

    // The same story with everybody who speaks under the name the function gives for them.
    public static string Renamed(string story, Func<string, string> name) =>
        Marked().Replace(story, m => m.Groups[1].Value == Host ? m.Value : $"〔{name(m.Groups[1].Value)}〕{m.Groups[2].Value}");

    public static IEnumerable<string> Lines(string? speaker, string text)
    {
        string name = (speaker ?? "").Replace("〔", "").Replace("〕", "").Trim();
        string[] lines = [.. Break().Split(WorldMemories.Breaks(text).Trim()).Select(part => part.Trim()).Where(part => part.Length > 0)];
        if (name.Length == 0) return lines;
        lines = [.. lines.Select(Marks)];
        if (name == Host) return lines.Select(line => $"〔{Host}〕{(Quoted().Match(line) is { Success: true } whole && whole.Length == line.Length ? line[1..^1] : line)}");
        // Words sent bare are all words. Beside a line that has its marks, one without is what they do; so is one that tells of the
        // speaker by name (「米特低头扫了一眼那点钱」), which is how others speak of them and not what they say.
        bool marked = lines.Any(line => line.Contains('“')); string[] called = name.Split(['·', ' '], StringSplitOptions.RemoveEmptyEntries);
        return lines.Select(line => line.Contains('“') ? $"〔{name}〕{line}" : marked ? line : called.Any(line.Contains) ? $"〔{name}〕{line}" : $"〔{name}〕“{line}”");
    }

    // Words stand in “”, a quotation inside them in ‘’, whichever marks the line came with.
    private static string Marks(string line)
    {
        var text = new StringBuilder(line.Length + 1); int depth = 0;
        foreach (char ch in line)
        {
            if (ch is '“' or '「' or '『' || ch == '"' && depth == 0) text.Append(depth++ == 0 ? '“' : '‘');
            else if (ch is '”' or '」' or '』' or '"') { depth = Math.Max(0, depth - 1); text.Append(depth == 0 ? '”' : '’'); }
            else text.Append(ch);
        }
        return depth > 0 ? text.Append('”').ToString() : text.ToString();
    }
}
