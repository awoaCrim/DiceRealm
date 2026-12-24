using System.Text.Json;

namespace DiceRealm.Server.Domain;

// What a character can do with its turn, for the sheet: the XPHB actions everyone has, and the class,
// species and resource options this character has, each with its action cost and remaining uses.
// It lists; the fight's own choices (StandardCombatEngine) still decide what is possible at a moment. Chat: the system leaves it to
// the DM; the player describes it in chat (Wild Shape).
public sealed record SheetActionEntry(string Id, string Economy, string Name, string Note,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Resource = null,
    int Current = 0, int Maximum = 0, bool Chat = false);

public static class ActionRepertoire
{
    private sealed record Entry(string Id, string Economy, string Name, string Note, string? Resource = null, string? ClassId = null, int Level = 0, bool Chat = false);
    private static readonly Lazy<Entry[]> catalog = new(() =>
    {
        using var stream = typeof(ActionRepertoire).Assembly.GetManifestResourceStream("DiceRealm.ActionRepertoire.json")
            ?? throw new InvalidOperationException("Action repertoire resource missing.");
        return JsonSerializer.Deserialize<Entry[]>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Action repertoire resource invalid.");
    });

    public static SheetActionEntry[] For(Character ch) => catalog.Value.Select(e =>
    {
        if (e.ClassId is { } id && NaturalActions.ClassLevel(ch, id) < e.Level) return null;
        var pool = e.Resource is null ? null : ch.Resources.FirstOrDefault(r => r.Name == e.Resource && r.Maximum > 0);
        if (e.Resource is not null && pool is null) return null;
        string note = e.Id == "attack" && StandardCombatEngine.AttackCount(ch) is > 1 and var n ? e.Note + "每次攻击动作攻击 " + n + " 次。" : e.Note;
        return new SheetActionEntry(e.Id, e.Economy, e.Name, note, pool?.Name, pool?.Current ?? 0, pool?.Maximum ?? 0, e.Chat);
    }).OfType<SheetActionEntry>().ToArray();
}
