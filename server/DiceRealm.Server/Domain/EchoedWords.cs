using System.Text.RegularExpressions;

namespace DiceRealm.Server.Domain;

// What a player said stands on the page in their own bubble. A passage that quotes it once more loses the quotation, with the
// clause that only led into it (低声道：) or named who said it (岚音说。); one woven into a sentence (那声“快跑”还在洞里回荡) stays.
public static partial class EchoedWords
{
    private const int Echo = 5; // letters: a shorter one (“好。”) may be anybody's own, unless it is all of what the player just called out
    [GeneratedRegex("“[^”\n]*”|「[^」\n]*」")] private static partial Regex Quotation();
    [GeneratedRegex("^[^，。！？：“\n]{0,12}(?:说|道|喊|问|叮嘱|嘱咐)(?:了一[句声])?。")] private static partial Regex Tag();
    [GeneratedRegex("\n{3,}")] private static partial Regex Gap();

    // spoken: the words this passage answers first, then what was said around them.
    public static string Drop(string narrative, IEnumerable<string> spoken)
    {
        string[] lines = [.. spoken], said = [.. lines.Select(Letters).Where(s => s.Length >= Echo)];
        var calls = Quotation().Matches(lines.FirstOrDefault() ?? "").Select(m => Letters(m.Value)).Where(s => s.Length > 0).ToHashSet(StringComparer.Ordinal);
        string text = narrative;
        foreach (var quote in Quotation().Matches(narrative).Reverse())
        {
            string words = Letters(quote.Value);
            if (!calls.Contains(words) && (words.Length < Echo || !said.Any(s => s.Contains(words, StringComparison.Ordinal)))) continue;
            string before = text[..quote.Index], after = text[(quote.Index + quote.Length)..];
            if (before.TrimEnd() is [.., '：' or ':'])
            {
                int clause = before.LastIndexOfAny(['，', '。', '！', '？', '；', '…', '”', '」', '\n']);
                before = before[..(clause + 1)];
                if (before is [.., '，' or '；']) before = before[..^1] + "。";
                after = after.TrimStart('，', '。');
            }
            else if (before.TrimEnd(' ') is "" or [.., '。' or '！' or '？' or '…' or '”' or '」' or '\n']) after = Tag().Replace(after.TrimStart('，', '。'), "", 1);
            else continue;
            text = before + after;
        }
        text = Gap().Replace(text, "\n\n").Trim();
        return text.Length == 0 ? narrative : text;
    }
    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit));
}
