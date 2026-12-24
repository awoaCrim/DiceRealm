namespace DiceRealm.Server.Application;

// Whether a text says what a quote from it claims. The quote shows where a ruling comes from, so punctuation and a stray word do
// not matter; a number or a "not" does, and those have to stand as written.
public static class Quotations
{
    // One slip in every so many characters.
    private const int Slip = 15;

    public static bool Said(string source, string quote)
    {
        if (source.Contains(quote, StringComparison.Ordinal)) return true;
        string text = Words(source), words = Words(quote);
        if (words.Length == 0 || text.Length == 0) return false;
        if (text.Contains(words, StringComparison.Ordinal)) return true;
        int slips = words.Length / Slip;
        if (slips == 0) return false;
        // The fewest edits that turn the quote into some stretch of the text (Sellers): a stretch may begin and end anywhere.
        int Drop(char c) => Telling(c) ? slips + 1 : 1;
        var row = new int[text.Length + 1];
        for (int i = 0; i < words.Length; i++)
        {
            int diagonal = row[0]; row[0] += Drop(words[i]);
            for (int j = 0; j < text.Length; j++)
            {
                int swap = words[i] == text[j] ? 0 : Math.Max(Drop(words[i]), Drop(text[j]));
                int best = Math.Min(diagonal + swap, Math.Min(row[j + 1] + Drop(words[i]), row[j] + Drop(text[j])));
                diagonal = row[j + 1]; row[j + 1] = best;
            }
        }
        return row.Min() <= slips;
    }
    private static bool Telling(char c) => char.IsDigit(c) || "不没无未非否别勿一二三四五六七八九十百两".Contains(c);
    private static string Words(string text) => string.Concat(text.Where(char.IsLetterOrDigit));
}
