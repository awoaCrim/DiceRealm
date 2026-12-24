namespace DiceRealm.Server.Domain;

// The Chinese names of the 2024 conditions, for text the server writes.
public static class ConditionNames
{
    private static readonly Dictionary<string, string> Names = new()
    {
        ["Blinded"] = "目盲", ["Charmed"] = "魅惑", ["Deafened"] = "耳聋", ["Frightened"] = "恐慌", ["Grappled"] = "受擒", ["Incapacitated"] = "失能",
        ["Invisible"] = "隐形", ["Paralyzed"] = "麻痹", ["Petrified"] = "石化", ["Poisoned"] = "中毒", ["Prone"] = "倒地", ["Restrained"] = "束缚",
        ["Stunned"] = "震慑", ["Unconscious"] = "昏迷"
    };
    public static string Name(string condition) => Names.GetValueOrDefault(condition, condition);
}
