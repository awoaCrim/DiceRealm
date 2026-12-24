using System.Text.Json;

namespace DiceRealm.Server.Application;

public static class HarnessTools
{
    public const int CurrentVersion = HarnessRuleBook.Version;

    private static readonly JsonElement Catalog = JsonDocument.Parse(HarnessToolCatalog.Json).RootElement.Clone();

    public static readonly HarnessToolDescriptor[] All = Read("tools");

    // Most tools ask for a reason, so a model may give one where none is asked. It is a note about the call, not part of it:
    // left out here, instead of sending a finished passage back to be written again. Any other unknown field is still refused.
    public static JsonElement WithoutUnaskedReason(string tool, JsonElement arguments) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("reason", out _) &&
        All.FirstOrDefault(t => t.Name == tool) is { } known && known.InputSchema.TryGetProperty("properties", out var fields) && !fields.TryGetProperty("reason", out _)
            ? HarnessJson.Element(arguments.EnumerateObject().Where(p => p.Name != "reason").ToDictionary(p => p.Name, p => p.Value)) : arguments.Clone();

    // The tools whose name, text or schema differ for the combat host.
    internal static readonly IReadOnlyDictionary<string, HarnessToolDescriptor> Combat = Read("combat").ToDictionary(tool => tool.Name);

    private static HarnessToolDescriptor[] Read(string section) => Catalog.GetProperty(section).EnumerateArray()
        .Select(tool => new HarnessToolDescriptor(tool.GetProperty("name").GetString()!, tool.GetProperty("description").GetString()!, tool.GetProperty("inputSchema")))
        .ToArray();
}
