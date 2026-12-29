using System.Text;
using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public sealed record HarnessMemoryExcerpt(string IntentId, int OriginSequence, int ResultVersion, string Input,
    string Narrative, bool Corrected, HarnessMemoryStep[] Steps);
public sealed record HarnessArchiveMemory(string Method, int TotalOlderActions, HarnessMemoryExcerpt[] Selected);

// Looking up what was said and done before by the words themselves (Chinese letter pairs, Latin words): a search, which decides
// nothing about what the words mean. It is deliberately stateless: authorization, public corrections and revocation precede every
// derivation, and no seat's index or summaries are placed in a process-wide cache.
public static class HarnessLongMemory
{
    public const string Algorithm = "lexical-v2";
    private static Dictionary<string, double> Features(string text)
    {
        string normalized = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var features = new Dictionary<string, double>(StringComparer.Ordinal);
        var latin = new StringBuilder(); char previous = '\0';
        void Word()
        {
            if (latin.Length > 1) features.TryAdd("word:" + latin, 1);
            latin.Clear();
        }
        foreach (char c in normalized)
        {
            if (char.IsAsciiLetterOrDigit(c)) { latin.Append(c); previous = '\0'; continue; }
            Word();
            if (c is >= '\u3400' and <= '\u9fff')
            {
                if (previous != '\0') features.TryAdd("pair:" + previous + c, 1);
                previous = c;
            }
            else previous = '\0';
        }
        Word(); return features;
    }
    private static string Source(Campaign c, PendingIntent intent) => string.Join("\n", new[]
    {
        intent.Text,
        c.AdventureCorrections.FirstOrDefault(x => x.OriginSequence == intent.RootSequence)?.Text ?? HarnessMemories.Narrative(c, intent),
        string.Join("\n", (intent.HarnessSteps ?? []).Where(s => HarnessMemories.Settled(s.Result)).Select(s => HarnessMemories.PublicResult(c, s.Result).Summary))
    });
    private sealed record Match(PendingIntent Intent, double Score);
    private static IEnumerable<Match> Rank(Campaign c, string query, IEnumerable<PendingIntent> eligible)
    {
        var vector = Features(query);
        double norm = Math.Sqrt(vector.Values.Sum(v => v * v));
        foreach (var intent in eligible)
        {
            string text = Source(c, intent);
            var match = Similarity(query, text, vector, norm);
            if (!match.Matches) continue;
            yield return new(intent, match.Score);
        }
    }
    private static (bool Matches, double Score) Similarity(string query, string text, Dictionary<string, double> vector, double norm, bool allowExact = true)
    {
        var source = Features(text);
        double dot = vector.Sum(feature => source.GetValueOrDefault(feature.Key) * feature.Value);
        bool exact = allowExact && query.Length > 0 && text.Contains(query, StringComparison.OrdinalIgnoreCase);
        double score = norm > 0 && source.Count > 0 ? dot / (norm * Math.Sqrt(source.Values.Sum(v => v * v))) : 0;
        if (exact) score += 1;
        return (!(query.Length > 0 && dot == 0 && !exact), score);
    }
    // History supplements need distinguishing terms, not any shared Chinese pair.
    // Corpus-common words otherwise reinsert virtually all summarized originals.
    // The legacy search/ranking path above remains unchanged.
    internal static Func<string, double> Relevance(string query, IEnumerable<string>? groups = null)
    {
        var vector = Features(query);
        if (groups is not null)
        {
            var documents = groups.Select(Features).ToArray();
            foreach (string key in vector.Keys.ToArray())
                // A few related exchanges do not establish a generic corpus term.
                if (documents.Count(document => document.ContainsKey(key)) > Math.Max(4, documents.Length / 2))
                    vector.Remove(key);
        }
        double norm = Math.Sqrt(vector.Values.Sum(v => v * v));
        return text => Similarity(query, text, vector, norm, allowExact: groups is null || norm > 0).Score;
    }
    private static HarnessMemoryExcerpt Excerpt(Campaign c, PendingIntent intent)
    {
        var projection = HarnessMemories.Project(c, intent);
        // Extracts retain negation and attribution verbatim. No generated assertion replaces
        // the original result, and consumers can read the full action using IntentId.
        return new(intent.Id, intent.RootSequence, projection.ResultVersion, HarnessMemories.Clip(projection.Input, 160),
            HarnessMemories.Clip(projection.Narrative, 480), projection.Corrected,
            projection.Steps.TakeLast(2).Select(s => s with { Summary = HarnessMemories.Clip(s.Summary, 160) }).ToArray());
    }
    public static HarnessMemory ForRun(Campaign c, string input)
    {
        var memory = HarnessMemories.Build(c);
        var recent = memory.Entries.Select(e => e.IntentId).ToHashSet(StringComparer.Ordinal);
        var older = HarnessMemories.Eligible(c).Where(i => !recent.Contains(i.Id)).OrderBy(i => i.RootSequence).ToArray();
        if (older.Length == 0) return memory;
        var selected = Rank(c, input, older).OrderByDescending(m => m.Score).ThenByDescending(m => m.Intent.RootSequence)
            .Take(4).Select(m => m.Intent).ToList();
        // Include source anchors across the campaign, not just another most-recent window.
        foreach (int index in new[] { 0, older.Length / 3, 2 * older.Length / 3, older.Length - 1 })
            if (selected.Count < 6 && selected.All(i => i.Id != older[index].Id)) selected.Add(older[index]);
        memory = memory with { Archive = new("source-extracts-v1/" + Algorithm, older.Length,
            selected.OrderBy(i => i.RootSequence).Select(i => Excerpt(c, i)).ToArray()) };
        while (memory.Entries.Length > 0 && Encoding.UTF8.GetByteCount(HarnessJson.Serialize(memory)) > HarnessMemories.MaximumBytes)
            memory = memory with { Entries = memory.Entries.Skip(1).ToArray() };
        while (memory.Archive!.Selected.Length > 1 && Encoding.UTF8.GetByteCount(HarnessJson.Serialize(memory)) > HarnessMemories.MaximumBytes)
            memory = memory with { Archive = memory.Archive with { Selected = memory.Archive.Selected.SkipLast(1).ToArray() } };
        memory = memory with { Archive = memory.Archive with { TotalOlderActions = older.Length + recent.Count - memory.Entries.Length } };
        HarnessMemories.Validate(memory); return memory;
    }
    public static void ValidateArchive(HarnessArchiveMemory archive, int version)
    {
        if (archive.Method?.StartsWith("source-extracts-v1/", StringComparison.Ordinal) != true || archive.TotalOlderActions < 1 || archive.Selected is null ||
            archive.Selected.Length is < 1 or > 6 || archive.Selected.Length > archive.TotalOlderActions ||
            archive.Selected.Any(e => e is null || !Guid.TryParseExact(e.IntentId, "D", out _) || e.OriginSequence < 1 ||
                e.ResultVersion < e.OriginSequence || e.ResultVersion > version || e.Input is not { Length: > 0 and <= 160 } ||
                e.Narrative is null || e.Narrative.Length > 480 || e.Steps is null || e.Steps.Length > 2 ||
                e.Steps.Any(s => s is null || s.Version < e.OriginSequence || s.Version > e.ResultVersion || s.Status is not { Length: > 0 and <= 80 } ||
                    s.Kind is not { Length: > 0 and <= 80 } || s.Summary is null || s.Summary.Length > 160 || s.RollId is null ||
                    s.RollId.Length > 0 && !Guid.TryParseExact(s.RollId, "D", out _))) ||
            archive.Selected.Select(e => e.IntentId).Distinct().Count() != archive.Selected.Length) throw new InvalidDataException();
    }
}
