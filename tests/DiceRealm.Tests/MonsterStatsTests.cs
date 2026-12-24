using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.Configuration;

namespace DiceRealm.Tests;

// The stat block a rules package carries for a monster, and the catalog lookup by rules id.
internal static class MonsterStatsTests
{
    // Synthetic numbers in the package's shape, not a book stat block.
    internal static MonsterStats Raider(Dictionary<string, int>[]? multiattack = null) => new(["M"], "humanoid", "1/2", 2, 13, 16, "3d8 + 3",
        new() { ["walk"] = 30 }, 2, new() { ["strength"] = 14, ["dexterity"] = 14, ["constitution"] = 12, ["intelligence"] = 10, ["wisdom"] = 10, ["charisma"] = 10 },
        new() { ["strength"] = 2, ["dexterity"] = 2, ["constitution"] = 1, ["intelligence"] = 0, ["wisdom"] = 0, ["charisma"] = 0 },
        new() { ["athletics"] = 4 }, 10, [], [], [], [],
        [new("Blade", "刀刃", true, false, 4, 5, 0, 0, [new(1, 6, 2, "Slashing")], [], null),
         new("Sling", "投石", false, true, 4, 0, 30, 120, [new(1, 4, 2, "Bludgeoning")], [], null)],
        [], multiattack ?? [new() { ["Blade"] = 2 }], true, TestMonsters.Plain);
    internal static string Publish(string root, params (string Id, string Name, MonsterStats? Stats)[] monsters)
    {
        LocalRuleEntry[] entries = monsters.Select(m => new LocalRuleEntry(m.Id, "monster", m.Name, m.Name, [], "测试正文。", "XMM", 1,
            LocalRulesCatalog.SourceRevision, new string('a', 64), "translated", m.Stats)).ToArray();
        var counts = new[] { "spell", "class", "subclass", "feature", "species", "background", "feat", "equipment", "magic_item", "monster", "condition", "rule", "language" }
            .ToDictionary(c => c, c => new LocalRulesCount(entries.Count(e => e.Category == c), entries.Count(e => e.Category == c)));
        var package = new LocalRulesPackage(1, "dnd2024", "zh-CN", LocalRulesCatalog.SourceRevision, ["XMM"], new(false, false, ["测试库"], counts), entries);
        byte[] bytes = Encoding.UTF8.GetBytes(HarnessJson.Serialize(package)); string version = JsonFiles.Hash(bytes);
        Directory.CreateDirectory(root); JsonFiles.WriteBytes(Path.Combine(root, version + ".json"), bytes);
        JsonFiles.Write(Path.Combine(root, "active.json"), new LocalRulesPointer(version)); return version;
    }
    public static Task CatalogReadsStatBlocks()
    {
        string root = Path.Combine(Path.GetTempPath(), "dicerealm-monsters-" + Guid.NewGuid().ToString("N"));
        Publish(root, ("monster:xmm:raider", "掠袭者", Raider()), ("monster:xmm:spirit", "召唤灵", null));
        var catalog = new LocalRulesCatalog(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["LocalRules:Directory"] = root }).Build());
        var raider = catalog.Monster("monster:xmm:raider");
        Check.True(raider is { Name: "掠袭者" } found && found.Stats.Saves["dexterity"] == 2 && found.Stats.Attacks.Length == 2);
        Check.True(catalog.Monster("monster:xmm:spirit") is null && catalog.Monster("monster:xmm:nobody") is null && catalog.Monster("spell:xphb:bless") is null);
        // A stat block that breaks its own shape makes the whole package invalid.
        Check.True(!Raider([new() { ["Claw"] = 2 }]).Valid() && !(Raider() with { Saves = new() { ["strength"] = 1 } }).Valid() && Raider().Valid());
        Publish(root, ("monster:xmm:raider", "掠袭者", Raider([new() { ["Claw"] = 2 }])));
        Check.Throws<GameException>(() => catalog.Monster("monster:xmm:raider"));
        Directory.Delete(root, true);
        return Task.CompletedTask;
    }
    // An adventure enemy written as a monster id, without numbers, gets the stat block when the library loads it.
    public static Task AdventureNamesAMonster()
    {
        string library = Path.Combine(Path.GetTempPath(), "dicerealm-monster-library-" + Guid.NewGuid().ToString("N"));
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["LocalRules:Directory"] = TestMonsters.Rules.Value, ["AdventureLibrary:Directory"] = library }).Build();
        ContentEnemy Load(string rulesId)
        {
            string folder = Path.Combine(library, "ambush"); Directory.CreateDirectory(folder);
            var adventure = StandardCombatTests.Document() with { Id = "ambush", Name = "伏击", Version = "1.0.0" };
            var json = JsonNode.Parse(JsonSerializer.Serialize(adventure, JsonFiles.Options))!;
            json["scenes"]!.AsArray().Single(s => (string?)s!["id"] == "causeway")!["encounter"]!["enemies"] = new JsonArray(new JsonObject
                { ["id"] = "ambusher", ["name"] = "灌木伏兵", ["x"] = 2, ["y"] = 2, ["rulesId"] = rulesId, ["tactic"] = "ranged" });
            File.WriteAllText(Path.Combine(folder, "adventure.json"), json.ToJsonString());
            File.WriteAllText(Path.Combine(folder, "prompt.md"), "隔离测试提示词。");
            JsonFiles.Write(Path.Combine(folder, "package.json"), new AdventureLibraryManifest(1, "ambush", adventure.Name, adventure.Version, "回归", "1级", "回归", "测试原创资料", "隔离测试专用", []));
            return new AdventureLibrary(config, new LocalRulesCatalog(config)).Load("ambush").Adventure.Scenes.Single(s => s.Id == "causeway").Encounter!.Enemies.Single();
        }
        Check.True(Load("monster:xmm:goblin-warrior") is { Name: "灌木伏兵", HitPoints: 10, ArmorClass: 15, Tactic: "ranged", Stats.Attacks.Length: 2 });
        string Refused(string rulesId) { try { Load(rulesId); return ""; } catch (GameException error) { return error.Code; } }
        Check.Equal("library_rules_missing", Refused("monster:xmm:nobody"));
        config["LocalRules:Directory"] = "";
        Check.Equal("library_rules_missing", Refused("monster:xmm:goblin-warrior"));
        Directory.Delete(library, true);
        return Task.CompletedTask;
    }
    private sealed class Steady : IDice { public int Roll(int sides) => sides == 20 ? 12 : 1; }
    // In combat the enemy plays its stat block: the multiattack routine in one action, its resistances, its saves.
    public static Task CombatPlaysTheStatBlock()
    {
        var raider = Raider() with { Resistances = ["Slashing"] };
        var c = StandardCombatTests.Campaign(); c.Character = c.Character.Required() with { HitPoints = c.Character.Required().MaxHitPoints };
        c.Adventure = StandardAreaTests.WithEnemies(StandardMonsters.FromStats("guardian", "掠袭者", 2, 2, "monster:xmm:raider", raider, "engage"));
        ContentValidator.Validate(c.Adventure);
        var engine = new CombatEngine(new Steady());
        engine.Resolve(c, "combat.start", ""); engine.Resolve(c, "combat.end_turn", "");
        var blows = c.Combat!.Log.Where(e => e.Kind == "attack" && e.ActorId == "guardian").ToArray();
        Check.True(blows.Length is 2 or 4 && blows.All(e => e.Text.Contains("以刀刃攻击")));
        Check.Equal(2, StandardMonsters.Save(c.Adventure.Scenes.Single(s => s.Id == "causeway").Encounter!.Enemies[0], "dexterity"));
        // Its token shows the weapon the stat block leads with: the first melee attack, as an equipment id.
        Check.Equal("blade", CombatVisibility.Project(c)!.Units.Single(u => u.Id == "guardian").Weapon);
        engine.Resolve(c, "combat.attack", "guardian");
        var strike = c.Combat.Log.Last(e => e.Kind == "attack" && e.ActorId == "player").Attack!;
        Check.True(strike.Hit); Check.Equal(Math.Max(0, 16 - strike.Damage / 2), StandardCombatTests.E(c).HitPoints);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
}
