using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// Stat blocks in the rules package's shape for the monsters the combat tests place, and a package that holds them.
internal static class TestMonsters
{
    internal static readonly MonsterFeatures Plain = new(false, 0, [], false, 0, [], false, false, [], 0, false);
    private static Dictionary<string, int> Six(int str, int dex, int con, int @int, int wis, int cha) => new()
    { ["strength"] = str, ["dexterity"] = dex, ["constitution"] = con, ["intelligence"] = @int, ["wisdom"] = wis, ["charisma"] = cha };
    internal static readonly MonsterStats GoblinWarrior = new(["S"], "fey", "1/4", 2, 15, 10, "3d6", new() { ["walk"] = 30 }, 2,
        Six(8, 15, 10, 10, 8, 8), Six(-1, 2, 0, 0, -1, -1), new() { ["stealth"] = 6 }, 9, [], [], [], [],
        [new("Scimitar", "弯刀", true, false, 4, 5, 0, 0, [new(1, 6, 2, "Slashing")], [new(1, 4, 0, "Slashing")], null),
         new("Shortbow", "短弓", false, true, 4, 0, 80, 320, [new(1, 6, 2, "Piercing")], [new(1, 4, 0, "Piercing")], null)],
        [], null, true, Plain with { BonusActions = ["Disengage", "Hide"] });
    internal static readonly MonsterStats Skeleton = new(["M"], "undead", "1/4", 2, 14, 13, "2d8 + 4", new() { ["walk"] = 30 }, 3,
        Six(10, 16, 15, 6, 8, 5), Six(0, 3, 2, -2, -1, -3), new(), 9, [], ["Poison"], ["Bludgeoning"], ["Exhaustion", "Poisoned"],
        [new("Shortsword", "短剑", true, false, 5, 5, 0, 0, [new(1, 6, 3, "Piercing")], [], null),
         new("Shortbow", "短弓", false, true, 5, 0, 80, 320, [new(1, 6, 3, "Piercing")], [], null)],
        [], null, true, Plain);
    internal static readonly MonsterStats Zombie = new(["M"], "undead", "1/4", 2, 8, 15, "2d8 + 6", new() { ["walk"] = 20 }, -2,
        Six(13, 6, 16, 3, 6, 5), Six(1, -2, 3, -4, 0, -3), new(), 8, [], ["Poison"], [], ["Exhaustion", "Poisoned"],
        [new("Slam", "猛击", true, false, 3, 5, 0, 0, [new(1, 8, 1, "Bludgeoning")], [], null)],
        [], null, true, Plain with { UndeadFortitude = true });
    internal static MonsterStats For(string id) => id switch
    {
        "monster:xmm:goblin-warrior" => GoblinWarrior, "monster:xmm:skeleton" => Skeleton, "monster:xmm:zombie" => Zombie,
        _ => throw new ArgumentException(id)
    };
    internal static EncounterPlacement Place(string id, string name, string tactic, BoardPoint position, string? cover = null, string? reason = null) =>
        new(id, name, tactic, position, cover, reason, For(id));
    internal static ContentEnemy Enemy(string id, string name, int x, int y, string tactic = "engage") =>
        StandardMonsters.FromStats("guardian", name, x, y, id, For(id), tactic);
    // A rules directory with these three, for tests that place monsters through the DM's tools.
    internal static readonly Lazy<string> Rules = new(Directory);
    private static string Directory()
    {
        string root = Path.Combine(Path.GetTempPath(), "dicerealm-test-monsters-" + Guid.NewGuid().ToString("N"));
        MonsterStatsTests.Publish(root, ("monster:xmm:goblin-warrior", "地精战士", GoblinWarrior), ("monster:xmm:skeleton", "骷髅", Skeleton), ("monster:xmm:zombie", "丧尸", Zombie));
        return root;
    }
}
