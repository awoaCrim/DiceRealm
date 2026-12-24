using System.Text.Json;

namespace DiceRealm.Server.Domain;

public static class BuildCatalog
{
    public const string Revision = "e5f3e77b303a92df10487207857200245e71957c";
    private static readonly Lazy<BuildCatalogData> Data = new(Load);
    public static BuildCatalogData Get() => Data.Value;
    private static BuildCatalogData Load()
    {
        using var stream = typeof(BuildCatalog).Assembly.GetManifestResourceStream("DiceRealm.Creation.catalog.json")
            ?? throw new InvalidOperationException("Creation catalogue resource missing.");
        var data = JsonSerializer.Deserialize<BuildCatalogData>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Creation catalogue invalid.");
        if (data.Ruleset != "dnd2024" || data.Source != "XPHB" || data.Revision != Revision || data.Level != 1 || data.Classes.Length != 12 || data.Species.Length != 10 || data.Backgrounds.Length != 16)
            throw new InvalidOperationException("Creation catalogue version mismatch.");
        // Casting facts come from the play catalogue, so the builder and the sheet show the same spell.
        var facts = PlayCatalog.Spells.ToDictionary(s => s.Id);
        return data with { Spells = data.Spells.Select(s => facts.TryGetValue(s.Id, out var f)
            ? s with { Casting = f.Casting, Range = f.Range, Duration = f.Duration, Components = f.Components, Concentration = f.Concentration, Ritual = f.Ritual, Summary = f.Summary } : s).ToArray() };
    }
    public static readonly string[] Steps = ["class", "origin", "abilities", "choices", "spells", "equipment", "details", "review"];
    public static readonly string[] Alignments = ["lawful-good", "neutral-good", "chaotic-good", "lawful-neutral", "neutral", "chaotic-neutral", "lawful-evil", "neutral-evil", "chaotic-evil"];
    public static string AbilityName(string id) => id switch { "str" => "strength", "dex" => "dexterity", "con" => "constitution", "int" => "intelligence", "wis" => "wisdom", "cha" => "charisma", _ => throw new ArgumentOutOfRangeException(nameof(id)) };
    // Weapon training names whole categories ("simple", "martial") or, where a class is limited to some
    // martial weapons (rogue: Finesse or Light; monk: Light), the ids of those weapons.
    public static bool Trained(IEnumerable<string> training, BuildEquipment weapon) =>
        training.Contains(weapon.WeaponCategory) || training.Contains(weapon.Id);
    // Weapon Mastery is chosen per kind of weapon. A spellcasting focus that is also a weapon (a Staff)
    // is that plain weapon (a Quarterstaff): same damage, properties and mastery.
    public static string MasteryWeapon(string id) =>
        Get().Equipment.FirstOrDefault(e => e.Id == id) is { Kind: "SCF" } focus
            ? Get().Equipment.First(e => e.Kind != "SCF" && e.WeaponCategory == focus.WeaponCategory && e.Damage == focus.Damage
                && e.Properties.SequenceEqual(focus.Properties) && e.Mastery.SequenceEqual(focus.Mastery)).Id
            : id;
    public static string ItemId(string id) => id switch { "dungeoneer-s-pack" => "dungeoneers-pack", "scholar-s-pack" => "scholars-pack", _ => id };
}
