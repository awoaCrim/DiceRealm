using System.Text.Json;
using System.Text.Json.Serialization;
using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

// A public passage arrives as blocks [{speaker?, text}] and is on record as text (StoryBlocks). The host's closing plain
// line, and a run already saved, bring that text itself.
public sealed class StoryTextConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var json = JsonDocument.ParseValue(ref reader);
        return Of(json.RootElement) ?? throw new JsonException("A passage is a list of blocks, each with a text.");
    }
    // Written the way it is asked of the model: a list of blocks.
    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, StoryBlocks.Of(value).Select(b => b.Speaker is null ? (object)new { text = b.Text } : new { speaker = b.Speaker, text = b.Text }), options);

    public static string? Of(JsonElement passage)
    {
        if (passage.ValueKind == JsonValueKind.String) return passage.GetString();
        if (passage.ValueKind != JsonValueKind.Array) return null;
        var lines = new List<string>();
        foreach (var block in passage.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object || !block.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String) return null;
            string? speaker = block.TryGetProperty("speaker", out var who) && who.ValueKind == JsonValueKind.String ? who.GetString() : null;
            lines.AddRange(StoryBlocks.Lines(speaker, text.GetString()!));
        }
        return string.Join("\n\n", lines);
    }
}
