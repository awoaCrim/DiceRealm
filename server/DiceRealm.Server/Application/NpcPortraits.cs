using System.Text.Encodings.Web;
using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

// A head-and-shoulders portrait for a module's NPC or enemy, in the same painted style as the players'
// portraits. Its identity is the character as the module describes them (an NPC's name, role summary and
// appearance; an enemy's name and creature), so every room running the module shares one picture and a
// changed description gets a new one.
public static class NpcPortraits
{
    public const int Size = 1024;
    private static readonly JsonSerializerOptions Readable = new(JsonFiles.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static ArtSpecification Describe(ContentNpc npc) =>
        Paint(new { name = npc.Name, role = npc.Summary, appearance = npc.Appearance ?? "" }, "non-player character");

    // An enemy reads as its stat block's creature ("bandit", a Humanoid), named as the encounter names it.
    // face: which of its kind's faces, for those a fight fields several of under one description (Faces of them at most).
    public static ArtSpecification DescribeEnemy(ContentEnemy enemy, int face = 0)
    {
        var visual = new Dictionary<string, string> { ["name"] = enemy.Name, ["creature"] = (enemy.RulesId ?? "").Split(':')[^1], ["type"] = enemy.Stats?.Type ?? "" };
        if (enemy.Appearance is { } looks) visual["appearance"] = looks;
        if (face > 0) visual["setsApart"] = Apart(enemy.Name, face);
        return Paint(visual, "hostile combatant", foe: true);
    }
    public const int Faces = 3;
    // What tells them apart as small as a coin, in words any creature can take after its own kind. The colour and where it is
    // worn come from the name, so that one kind's second face is not every kind's.
    private static readonly string[] Builds =
    [
        "older and heavier than the others of its kind, broad and heavy in the jaw, its head left bare",
        "leaner than the others of its kind, long in the face, its head half hidden by whatever its kind has there (a hood, a helmet, a mane, a growth)"
    ];
    private static readonly string[] Colours = ["ochre yellow", "bone white", "rust orange", "verdigris green", "chalky blue", "soot black"];
    private static readonly string[] Worn = ["a cloth knotted at the neck", "a wide band round the brow", "a patch over one eye", "a painted mark on the face", "a big ring or bone in the ear"];
    private static string Apart(string name, int face)
    {
        int seed = Convert.ToInt32(JsonFiles.Hash(name)[..6], 16) + face;
        return $"{Builds[face - 1]}; coloured as its kind is; its one bold colour is {Colours[seed % Colours.Length]}, in {Worn[seed % Worn.Length]}, or in what a creature of its kind would have instead";
    }

    // Somebody the host brought in, as the room's own records tell of them. The record is the identity: what is written of
    // them grows with the story and their face stays.
    public static ArtSpecification DescribeRecorded(string campaignId, WorldMemoryEntry person) =>
        Paint(new { name = person.Name, role = person.Summary }, "non-player character", new { campaign = campaignId, record = person.Id });

    private static ArtSpecification Paint(object visual, string who, object? identity = null, bool foe = false)
    {
        string id = JsonFiles.Hash(JsonSerializer.Serialize(new { style = PortraitStyle.Version, visual = identity ?? visual }, JsonFiles.Options));
        return new(id, PortraitStyle.Prompt(id, who, JsonSerializer.Serialize(visual, Readable), foe));
    }
}
