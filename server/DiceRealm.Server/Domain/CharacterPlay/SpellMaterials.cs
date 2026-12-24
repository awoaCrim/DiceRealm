namespace DiceRealm.Server.Domain;

// A spell's material component (XPHB "Spellcasting"): one without a cost comes from a Component Pouch or the casting
// class's Spellcasting Focus (a spell from a feat or species has only the pouch, unless the feat drew it from the list of a class
// the caster has: Magic Initiate's cleric spells are a cleric's too); one with a cost must be the item itself
// (the card's Material), and a consumed one is used up.
public static class SpellMaterials
{
    // The starting kits' "Arcane Focus (Quarterstaff)" and "Druidic Focus (Quarterstaff)" are a quarterstaff in the inventory.
    private static readonly string[] Arcane = ["arcane-focus", "crystal", "orb", "rod", "staff", "wand", "quarterstaff"];
    private static readonly string[] Druidic = ["druidic-focus", "sprig-of-mistletoe", "wooden-staff", "yew-wand", "quarterstaff"];
    private static readonly string[] Holy = ["holy-symbol", "amulet", "emblem", "reliquary"];
    // The focus a class casts its spells through; a Wizard's spellbook serves too, a Bard's is a musical instrument.
    private static bool Focus(string classId, string itemId) => classId switch
    {
        "bard" => PlayCatalog.Equipment(itemId)?.Kind == "INS",
        "cleric" or "paladin" => Holy.Contains(itemId),
        "druid" or "ranger" => Druidic.Contains(itemId),
        "sorcerer" or "warlock" => Arcane.Contains(itemId),
        "wizard" => Arcane.Contains(itemId) || itemId == "spellbook",
        _ => false
    };
    // A subclass's always-prepared spells ("subclass:cleric:life") are its class's spells.
    private static string ClassOf(Character ch, SheetSpellOption s) => s.Source.StartsWith("class:", StringComparison.Ordinal) ? s.Source[6..].Split('/')[0] :
        s.Source.StartsWith("subclass:", StringComparison.Ordinal) ? s.Source[9..].Split(':')[0] :
        s.Source.Contains("feat:magic-initiate/", StringComparison.Ordinal) && s.Source.Split('/')[^1] is var list && NaturalActions.ClassLevel(ch, list) > 0 ? list : "";
    // "weapon": any Melee or Ranged weapon (Conjure Barrage).
    private static bool Is(Item item, string id) => item.Id == id || item.RulesId is { } rules && rules.EndsWith(":" + id, StringComparison.Ordinal) ||
        id == "weapon" && PlayCatalog.Equipment(MagicItems.BaseId(item.Id))?.Kind is "M" or "R";
    // A spell read from a scroll needs no Material components.
    public static bool Ready(Campaign c, Character ch, SheetSpellOption s, SpellCard card)
    {
        if (MagicItems.Scroll(s.Resource) is not null) return true;
        var held = ch.Inventory.Where(i => i.Quantity > 0).ToArray();
        if (card.Material is { } material) return held.Any(i => material.Items.Any(id => Is(i, id)));
        // A weapon cantrip's material is its weapon, which the card already requires.
        if (card.Weapon is not null) return true;
        return !AdvancementCatalog.Spell(s.SpellId).Needs("M") ||
            held.Any(i => i.Id == "component-pouch" || Focus(ClassOf(ch, s), i.Id));
    }
    // Casting uses up a consumed material (Protection from Evil and Good's Holy Water).
    public static Character Spend(Campaign c, Character ch, SheetSpellOption s, SpellCard card)
    {
        if (MagicItems.Scroll(s.Resource) is not null) return ch;
        if (card.Material is not { Consumed: true } material) return ch;
        var item = ch.Inventory.First(i => i.Quantity > 0 && material.Items.Any(id => Is(i, id)));
        return ch with { Inventory = ch.Inventory.Select(i => i == item ? i with { Quantity = i.Quantity - 1 } : i).Where(i => i.Quantity > 0).ToArray() };
    }
}
