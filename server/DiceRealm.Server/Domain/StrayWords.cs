using System.Text.RegularExpressions;

namespace DiceRealm.Server.Domain;

// A model that thinks in English lets a word of it slip into the Chinese it writes (岩缝 colder，风从那里往外出).
// Names are written with a capital, paths and codes with their signs, and stand; so does a word somebody at the table has used.
public static partial class StrayWords
{
    [GeneratedRegex(@"(?<![A-Za-z0-9\\/_\-.:@#])[a-z]{4,}(?![A-Za-z0-9\\/_\-@:]|\.[A-Za-z])")] private static partial Regex Lowercase();

    public static string? Find(Campaign c, string text)
    {
        if (text.Count(ch => ch is >= '\u4e00' and <= '\u9fff') <= text.Count(char.IsAsciiLetter)) return null;
        string[] said = [.. PartyEngine.Characters(c).SelectMany(p => p.Character.Inventory.Select(i => i.Name).Prepend(p.Character.Name)), .. c.PendingIntents.Select(i => i.Text)];
        return Lowercase().Matches(text).Select(m => m.Value).FirstOrDefault(word => !said.Any(s => s?.Contains(word, StringComparison.OrdinalIgnoreCase) == true));
    }
}
