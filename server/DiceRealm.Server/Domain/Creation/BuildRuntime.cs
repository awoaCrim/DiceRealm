namespace DiceRealm.Server.Domain;

// Prevent expanded acquisition options from silently inheriting preset-only automation.
// The build remains the acquisition record; inventory/effects are the current runtime state.
public sealed record ArmorClassCalculation(int Value, string[] Sources);
public static class BuildRuntime
{
    internal static BuildEquipment[] Equipped(Character c) => BuildCatalog.Get().Equipment.Where(e =>
        c.Inventory.Any(i => MagicItems.BaseId(i.Id) == BuildCatalog.ItemId(e.Id) && i.Equipped && i.Quantity > 0) && (e.Kind != "S" || EquipmentLoadout.Shield(c))).ToArray();
    public static bool Armored(Character c) => Equipped(c).Any(e => e.Kind is "LA" or "MA" or "HA");
    public static bool StealthDisadvantage(Character c) => Equipped(c).Any(e => e.StealthDisadvantage);
    public static int HitDie(Character c) => c.BuildMechanics?.HitDie ?? (c.ClassName == "Wizard" ? 6 : 10);
    public static int ArmorClass(Character c, int spellBase) => ArmorClassCalculation(c, spellBase).Value;
    // The unarmored base the character's lasting spells set (Mage Armor).
    public static int SpellArmor(Character c) => (c.Effects ?? []).Select(e => e.Hold?.Mods?.ArmorBase ?? 0).DefaultIfEmpty(0).Max();
    public static ArmorClassCalculation ArmorClassCalculation(Character c, int spellBase)
    {
        if (c.Advancement is not null) return AdvancementProjection.ArmorClassCalculation(c, spellBase);
        int dex = CharacterEngine.Ability(c,"dexterity");
        var basis = BuildEvaluator.ArmorClassCalculation(c.Build?.ClassId??c.ClassName.ToLowerInvariant(),dex,CharacterEngine.Ability(c,"constitution"),CharacterEngine.Ability(c,"wisdom"),
            c.BuildMechanics?.Feats.Contains("defense") == true,Equipped(c),spellBase);
        return WearableEquipment.ArmorClass(c, basis);
    }
    public static int Speed(Character c)
    {
        int speed = c.Advancement is null ? BaseSpeed(c) : AdvancementProjection.Speed(c);
        // Boots of Striding and Springing: at least their speed, and heavy armor no longer slows the wearer.
        return MagicItems.WalkSpeed(c) is > 0 and var floor ? Math.Max(floor, speed + (HeavyArmorSlows(c) ? 10 : 0)) : speed;
    }
    private static bool HeavyArmorSlows(Character c) => Equipped(c).Any(e => e.Kind == "HA" && e.Strength > c.Abilities.Single(a => a.Name == "strength").Score);
    internal static int BaseSpeed(Character c)
    {
        var data = BuildCatalog.Get(); var species = data.Species.Single(s => c.Build is null?s.Name==c.Species:s.Id == c.Build.SpeciesId);
        int speed = species.Speed;
        if (species.Id == "elf" && c.Build?.Selections.Any(s => s.Key == "species:elf/lineage" && s.Values.Contains("wood-elf"))==true) speed = 35;
        if (HeavyArmorSlows(c)) speed -= 10;
        return speed;
    }
    public static bool CanPrepareWeapon(Character c, string id)
    {
        if (c.Build is null) return true;
        var item = BuildCatalog.Get().Equipment.SingleOrDefault(e => BuildCatalog.ItemId(e.Id) == id);
        return item is not null && (item.WeaponCategory == "simple" || c.BuildMechanics is { } m && BuildCatalog.Trained(m.WeaponTraining, item))
            && PlayCatalog.EquipmentBlock(c, item, true) == "";
    }
    public static int ExtraSkillBonus(Character c, string skill, string ability = "")
    {
        if (c.Build is null) return 0;
        if (c.Advancement is not null) return AdvancementProjection.CheckBonus(c, skill, ability);
        bool cleric = c.Build.ClassId == "cleric" && skill is "Arcana" or "Religion";
        bool druid = c.Build.ClassId == "druid" && skill is "Arcana" or "Nature";
        return (cleric || druid) && c.Build.Selections.Any(s => s.Key == "class:" + c.Build.ClassId + "/order" && s.Values.Any(v => v is "thaumaturge" or "magician"))
            ? Math.Max(1,CharacterEngine.Ability(c,"wisdom")) : 0;
    }
}
