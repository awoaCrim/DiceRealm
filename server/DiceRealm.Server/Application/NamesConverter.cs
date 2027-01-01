using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiceRealm.Server.Application;

// Several names, or one written by itself: models leave the brackets off a list of one, and a record that holds it so stays readable.
public sealed class NamesConverter : JsonConverter<string[]>
{
    public override string[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String ? [reader.GetString()!] : JsonSerializer.Deserialize<string[]>(ref reader, options) ?? [];
    public override void Write(Utf8JsonWriter writer, string[] value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, options);
}
