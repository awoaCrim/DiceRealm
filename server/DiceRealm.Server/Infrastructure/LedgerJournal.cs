using System.Text.Json;
using DiceRealm.Server.Application;

namespace DiceRealm.Server.Infrastructure;

// What the clerk read, booked and was refused, a JSON line each beside the room's runs, so that a wrong booking can be traced to the
// words it came from. The file before the present one is kept; it goes with the room.
public sealed class LedgerJournal(DataDirectory directory, ILogger<LedgerJournal> logger)
{
    private const int MaximumBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Line = new(JsonFiles.Options) { WriteIndented = false };
    private readonly object gate = new();
    public string PathFor(string campaign) => Path.Combine(directory.Root, "harness", JsonFiles.CampaignId(campaign), "ledger.jsonl");
    public void Add(string campaign, LedgerNote note)
    {
        string path = PathFor(campaign);
        // The packs are right without it: a full disk does not stop the table.
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (new FileInfo(path) is { Exists: true, Length: > MaximumBytes }) File.Move(path, path + ".old", true);
                File.AppendAllText(path, JsonSerializer.Serialize(note, Line) + "\n");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.LogWarning("Ledger journal of {Campaign} not written ({ErrorType})", campaign, ex.GetType().Name); }
    }
}
