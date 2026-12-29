using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed record PortraitSpecification(string Id, string Prompt);
public sealed record ImageGenerationRequest(string CampaignId, string ProviderIdentity, string Prompt, int Width, int Height);

// Derive identity from the immutable acquisition record, never current HP, loot or equipment.
// Private creation prose participates only in the LOCAL digest; it is not stored in this catalog
// or included in the provider prompt. No text-model pass or campaign context is needed.
public static class CharacterPortraits
{
    public const int ImageSize = 1024;
    // The provider reads names in their own script, not as \u escapes.
    private static readonly JsonSerializerOptions Readable = new(JsonFiles.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static string Text(string value) => value.Trim().Replace("\r\n", "\n").Replace('\r', '\n').Normalize(NormalizationForm.FormC);
    private static string[] Set(string[] values) => values.Select(Text).Order(StringComparer.Ordinal).ToArray();

    public static PortraitSpecification Describe(Character character)
    {
        object identity;
        object visual;
        if (character.Build is { } build)
        {
            var normalized = build with
            {
                Ruleset = Text(build.Ruleset), Revision = Text(build.Revision), ClassId = Text(build.ClassId),
                SpeciesId = Text(build.SpeciesId), BackgroundId = Text(build.BackgroundId), AbilityMethod = Text(build.AbilityMethod),
                ClassSkills = Set(build.ClassSkills), Expertise = Set(build.Expertise), Cantrips = Set(build.Cantrips),
                PreparedSpells = Set(build.PreparedSpells), Spellbook = Set(build.Spellbook),
                Selections = build.Selections.Select(s => new BuildSelection(Text(s.Key), Set(s.Values))).OrderBy(s => s.Key, StringComparer.Ordinal).ToArray(),
                ClassEquipment = Text(build.ClassEquipment), BackgroundEquipment = Text(build.BackgroundEquipment),
                Purchases = build.Purchases.Select(p => p with { Id = Text(p.Id) }).OrderBy(p => p.Id, StringComparer.Ordinal).ToArray(),
                // Equipped order selects the initial active weapon; it is not a set.
                Equipped = build.Equipped.Select(Text).ToArray(),
                Identity = build.Identity with
                {
                    Name = Text(build.Identity.Name), Pronouns = Text(build.Identity.Pronouns), Appearance = Text(build.Identity.Appearance),
                    Personality = Text(build.Identity.Personality), Backstory = Text(build.Identity.Backstory), Alignment = Text(build.Identity.Alignment)
                }
            };
            identity = new { style = PortraitStyle.Version, build = normalized };
            var catalog = BuildCatalog.Get();
            visual = new
            {
                species = catalog.Species.FirstOrDefault(s => s.Id == normalized.SpeciesId)?.Name ?? normalized.SpeciesId,
                profession = catalog.Classes.FirstOrDefault(c => c.Id == normalized.ClassId)?.Name ?? normalized.ClassId,
                appearance = normalized.Identity.Appearance,
                pronouns = normalized.Identity.Pronouns,
                ancestry = normalized.Selections.Where(s => s.Key == "species:" + normalized.SpeciesId + "/ancestry" ||
                    s.Key == "species:" + normalized.SpeciesId + "/lineage" || s.Key == "species:" + normalized.SpeciesId + "/size").ToArray(),
                initialEquipment = normalized.Equipped.Select(id => catalog.Equipment.FirstOrDefault(e => e.Id == id)?.Name ?? id).ToArray()
            };
        }
        else
        {
            // Legacy saves have no full acquisition record. Do not invent one or use mutable loot.
            var legacy = new { species = Text(character.Species), profession = Text(character.ClassName) };
            identity = new { style = PortraitStyle.Version, legacy };
            visual = legacy;
        }
        string id = JsonFiles.Hash(JsonSerializer.Serialize(identity, JsonFiles.Options));
        return new(id, PortraitStyle.Prompt(id, "player character", JsonSerializer.Serialize(visual, Readable)));
    }
}
