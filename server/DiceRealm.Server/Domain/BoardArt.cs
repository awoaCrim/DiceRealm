namespace DiceRealm.Server.Domain;

// Display-only artwork for already-visible entities: the one its author or the host chose (iconKey), else by its stat block.
public static class BoardArt
{
    public static readonly string[] Keys = ["goblin", "wolf", "skeleton", "zombie", "spider", "bear", "boar", "npc", "chest"];
    public static string Icon(BoardEntity entity) => entity.Appearance.IconKey.Length > 0 ? entity.Appearance.IconKey
        : Default(entity.Source.Kind, entity.Source.RulesId);
    public static string Default(string sourceKind, string rulesId = "")
    {
        // Call only after the viewer has passed CanView; explicit authored art always wins.
        return sourceKind == "npc" ? "npc" : sourceKind != "enemy" ? "" : rulesId switch
        {
            "monster:xmm:goblin-warrior" or "monster:xmm:goblin-minion" or "monster:xmm:goblin-boss" => "goblin",
            "monster:xmm:skeleton" => "skeleton",
            "monster:xmm:zombie" => "zombie",
            "monster:xmm:wolf" or "monster:xmm:dire-wolf" => "wolf",
            "monster:xmm:spider" or "monster:xmm:giant-spider" => "spider",
            "monster:xmm:black-bear" or "monster:xmm:brown-bear" => "bear",
            "monster:xmm:boar" => "boar",
            _ => ""
        };
    }
}
