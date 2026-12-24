using System.Text.Json;
using DiceRealm.Server.Application;

namespace DiceRealm.Tests;

// The v63 history as the model reads it: no notice, protection list or ids; sources by ref.
internal static class HarnessRecallTests
{
    internal sealed record SentRow(string Ref, string ActorName, string Kind, string Text, string? SceneId = null, int? Round = null);
    internal sealed record SentSummary(string Tier, string[] Sources, string Text);
    internal sealed record SentAudience(string Scope, string Audience, SentSummary[] Summaries, SentRow[] Raw, SentRow[] RelatedOriginalSupplements);
    internal sealed record SentHistory(int Version, string Scope, SentAudience[] Audiences);
    internal static SentHistory History(JsonElement sent)
    {
        foreach (string key in new[] { "notice", "protectedOriginals", "actorId" })
            Check.True(!sent.TryGetProperty(key, out _), key + " is server bookkeeping or in the rule book");
        Check.True(!System.Text.RegularExpressions.Regex.IsMatch(sent.GetRawText(), "[0-9a-f]{8}-[0-9a-f]{4}-"), "no long ids in the sent history");
        return HarnessJson.Read<SentHistory>(sent);
    }
}
