namespace DiceRealm.Server.Domain;

// What a thing without rules of its own (a letter, a comb, a goblin's necklace) is drawn as: always one of the catalogue's own
// pictures, chosen by whoever books it. A thing the catalogue knows is booked under its id and has its own.
public static class ItemLooks
{
    public const string Default = "trinket";
    public static readonly string[] All =
    [
        "parchment", "paper", "book", "map", "map-or-scroll-case", "pouch", "sack", "chest", "barrel", "basket", "vial", "flask", "glass-bottle", "jug",
        "crystal", "orb", "trinket", "amulet", "emblem", "reliquary", "holy-symbol", "mirror", "bell", "dice-set", "needle", "string", "rope", "chain", "manacles", "lock",
        "shovel", "war-pick", "crowbar", "iron-spike", "iron-pot", "bucket", "ladder", "pole", "hunting-trap", "grappling-hook", "smith-s-tools", "carpenter-s-tools", "torch", "lamp",
        "hooded-lantern", "candle", "oil", "rations", "bread-loaf", "cheese-wedge", "ale-mug", "common-wine-bottle", "waterskin", "herbalism-kit", "traveler-s-clothes", "fine-clothes",
        "robe", "costume", "blanket", "bedroll", "tent", "dagger", "club", "arrow", "horn", "flute", "wand", "ink-pen", "playing-cards", "magnifying-glass", "spyglass"
    ];
    public static string? Of(string? look) => look is { Length: > 0 } && All.Contains(look, StringComparer.Ordinal) ? look : null;
}
