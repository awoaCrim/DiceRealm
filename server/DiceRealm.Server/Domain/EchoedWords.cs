namespace DiceRealm.Server.Domain;

// What a player said stands on the page in their own line. A passage that has their character say it once more loses that paragraph.
public static class EchoedWords
{
    // spoken: the words this passage answers, then what was said around them. party: the characters those words belong to.
    public static string Drop(string narrative, IEnumerable<string> party, IEnumerable<string> spoken)
    {
        string[] names = [.. party], said = [.. spoken.Select(Letters)];
        var echoes = StoryBlocks.Speech(narrative).Where(s => names.Contains(s.Speaker) && Letters(s.Words) is { Length: > 0 } words && said.Any(x => x.Contains(words, StringComparison.Ordinal)))
            .Select(s => s.Line).ToHashSet(StringComparer.Ordinal);
        if (echoes.Count == 0) return narrative;
        string left = string.Join("\n\n", narrative.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(line => !echoes.Contains(line)));
        return left.Length == 0 ? narrative : left;
    }
    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit));
}
