using System.Text.Json;

namespace DiceRealm.Server.Infrastructure;

// Words said at the table that are not on record yet (HarnessTable.cs), as they stand. The key a seat speaks with is not
// written down: words can lead a round again when their speaker's page is back, and are answered along with a teammate's before.
public sealed record SavedWord(string Id, string ActorId, string Fingerprint, string Text, DateTimeOffset SaidAt, string RequestId, string ActionId,
    string? RunId = null, string? Answers = null, bool OwnTurn = false, bool Apart = false, bool Main = false);

// One small file a room (table/<room>.json), there only while something waits. It stands apart from the runs because no save keeps
// it: whoever loads a save goes back to before those words.
public sealed class TableWords(DataDirectory directory, ILogger<TableWords> logger)
{
    private readonly Dictionary<string, string> written = new(StringComparer.Ordinal);
    private string PathFor(string campaign) => Path.Combine(directory.Root, "table", campaign + ".json");

    public IEnumerable<(string Campaign, SavedWord[] Words)> All()
    {
        string root = Path.Combine(directory.Root, "table");
        if (!Directory.Exists(root)) yield break;
        foreach (string path in Directory.GetFiles(root, "*.json"))
        {
            SavedWord[]? words = null;
            try { words = JsonFiles.Read<SavedWord[]>(path); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
            { logger.LogWarning("Words waiting at a table could not be read ({ErrorType})", ex.GetType().Name); }
            if (words is { Length: > 0 }) yield return (Path.GetFileNameWithoutExtension(path), words);
        }
    }
    // The table goes on without it: a full disk costs the words only if the server also goes down.
    public void Keep(string campaign, SavedWord[] words)
    {
        string text = words.Length == 0 ? "" : JsonSerializer.Serialize(words, JsonFiles.Options);
        if (written.GetValueOrDefault(campaign, "") == text) return;
        try
        {
            if (text == "") File.Delete(PathFor(campaign));
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PathFor(campaign))!);
                JsonFiles.WriteBytes(PathFor(campaign), System.Text.Encoding.UTF8.GetBytes(text));
            }
            written[campaign] = text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning("Words waiting at the table of {Campaign} not written ({ErrorType})", campaign, ex.GetType().Name); }
    }
    public void Loaded(string campaign, SavedWord[] words) => written[campaign] = JsonSerializer.Serialize(words, JsonFiles.Options);
}
