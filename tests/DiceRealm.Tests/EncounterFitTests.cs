using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.Configuration;

namespace DiceRealm.Tests;

internal static class EncounterFitTests
{
    private const string Goblin = "monster:xmm:goblin-warrior";
    private static ContentEnemy Foe(int i, string? npc = null) =>
        TestMonsters.Enemy(Goblin, "地精", 2 + i % 5, i / 5) with { Id = "foe-" + i, NpcId = npc };
    private static Campaign Table(int players, int foes, string? difficulty = null, int named = 0)
    {
        var c = TestContent.Campaign("causeway");
        Character Member(string cls) => PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete(cls, "dwarf", "farmer")));
        c.Character = Member("fighter");
        for (int i = 1; i < players; i++) c.PartyMembers.Add(new() { Id = "guest-" + i, TokenHash = "fixture", Character = Member(i % 2 == 1 ? "wizard" : "fighter") });
        c.Difficulty = difficulty;
        var scene = StandardCombatTests.Campaign().Adventure!.Scenes.Single(s => s.Id == "causeway");
        c.Adventure = c.Adventure! with { PartySize = 4, Scenes = c.Adventure.Scenes.Select(s => s.Id != "causeway" ? s : s with { Encounter = scene.Encounter! with
            { Cells = [], Enemies = Enumerable.Range(0, foes).Select(i => Foe(i, i < named ? c.Adventure.Npcs[0].Id : null)).ToArray() } }).ToArray() };
        ContentValidator.Validate(c.Adventure);
        return c;
    }
    private static ContentEnemy[] Met(Campaign c) => ContentRuntime.AvailableEncounter(c)!.Enemies;

    // Always as many foes as written; difficulty and a short-handed table change what each one is.
    public static Task StrengthNotNumbersFollowsDifficultyAndPartySize()
    {
        foreach (int players in new[] { 1, 2, 3, 4 }) foreach (var level in new[] { null, Difficulty.Easy, Difficulty.Hard })
        {
            var met = Met(Table(players, 8, level)); Check.Equal(8, met.Length); Check.True(met.All(StandardMonsters.Matches));
        }
        (int Hp, int Attack, int Damage) Goblin(int players, string? level)
        {
            var e = Met(Table(players, 4, level))[0]; var blow = StandardMonsters.Attacks(e)[0]; return (e.HitPoints, blow.Bonus, blow.Damage[0].Bonus);
        }
        var full = Goblin(4, null); Check.Equal((10, 4, 2), full);
        var easy = Goblin(4, Difficulty.Easy); var hard = Goblin(4, Difficulty.Hard); var short3 = Goblin(3, null); var pair = Goblin(2, null);
        Check.True(easy.Hp < 10 && hard.Hp > 10); Check.Equal((3, 1), (easy.Attack, easy.Damage)); Check.Equal((15, 6, 4), hard);
        Check.True(short3.Hp < 10 && short3.Hp > easy.Hp - 2); Check.Equal(4, short3.Attack); Check.True(pair.Hp < short3.Hp); Check.Equal(3, pair.Attack);
        // Never below what its Hit Dice can roll (3d6), and an adventure that names no party size asks for no allowance.
        Check.True(Goblin(1, Difficulty.Easy).Hp >= 3);
        var plain = Table(1, 4); plain.Adventure = plain.Adventure! with { PartySize = null }; Check.Equal(10, Met(plain)[0].HitPoints);
        return Task.CompletedTask;
    }
    // Once a fight is laid out its foes are settled: a new difficulty or a new face at the table changes the next one.
    public static Task SettledFightsKeepTheirFoes()
    {
        var c = Table(3, 6); var engine = new CombatEngine(new SequenceDice([.. Enumerable.Repeat(10, 40)]));
        engine.Resolve(c, "combat.start", "");
        Check.Equal(6, c.Combat!.Units.Count(u => u.Team == "enemy"));
        Difficulty.Set(c, Difficulty.Hard); c.PartyMembers.Clear();
        Check.Equal(6, ContentRuntime.FindEncounter(c, c.Combat.DefinitionId)!.Enemies.Length);
        Check.True(ContentRuntime.FindEncounter(c, c.Combat.DefinitionId)!.Enemies.All(e => e.HitPoints == c.Combat.Units.First(u => u.Team == "enemy").MaxHitPoints));
        var saved = JsonSerializer.Deserialize<Campaign>(JsonSerializer.Serialize(c, JsonFiles.Options), JsonFiles.Options)!;
        Check.Equal(6, ContentRuntime.FindEncounter(saved, c.Combat.DefinitionId)!.Enemies.Length);
        Check.Throws<GameException>(() => Difficulty.Set(c, "nightmare"));
        return Task.CompletedTask;
    }
    // A written enemy that takes its numbers from the rules package keeps who it is and when it gives up.
    public static Task PackageMonstersKeepPersonAndSurrender()
    {
        var rules = new LocalRulesCatalog(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["LocalRules:Directory"] = TestMonsters.Rules.Value }).Build());
        var c = Table(4, 1);
        var written = c.Adventure! with { Scenes = c.Adventure.Scenes.Select(s => s.Encounter is null ? s : s with { Encounter = s.Encounter with
            { Enemies = [new("chief", "头目", 3, 1, RulesId: Goblin, NpcId: c.Adventure.Npcs[0].Id, Yield: new(3, []))] } }).ToArray() };
        var enemy = rules.WithMonsters(written).Scenes.Single(s => s.Encounter is not null).Encounter!.Enemies.Single();
        Check.Equal(10, enemy.HitPoints); Check.Equal(c.Adventure.Npcs[0].Id, enemy.NpcId); Check.Equal(3, enemy.Yield!.HitPoints);
        // Hit points the adventure writes for someone stand over the stat block's; the rest stays the monster's.
        var tough = rules.WithMonsters(written with { Scenes = written.Scenes.Select(s => s.Encounter is null ? s : s with { Encounter = s.Encounter with
            { Enemies = [s.Encounter.Enemies[0] with { HitPoints = 45 }] } }).ToArray() }).Scenes.Single(s => s.Encounter is not null).Encounter!.Enemies.Single();
        Check.True(tough.HitPoints == 45 && tough.ArmorClass == enemy.ArmorClass);
        return Task.CompletedTask;
    }
    // The biggest written fight runs its rounds: sixteen foes against four characters.
    public static Task ACrowdedFightRunsItsRounds()
    {
        var c = Table(4, 16); var engine = new CombatEngine(new RandomDice(7));
        engine.Resolve(c, "combat.start", "");
        Check.Equal(20, c.Combat!.Units.Length);
        for (int i = 0; i < 400 && c.Combat.Status == "active" && c.Combat.Round < 5; i++)
        {
            StandardCombatEngine.ValidateState(c);
            c.ActingActorId = c.Combat.Standard!.Wait?.ActorId ?? c.Combat.ActiveActorId;
            var choices = Adventure.Choices(c);
            var next = choices.FirstOrDefault(a => a.Kind == "combat.death_save") ?? choices.FirstOrDefault(a => a.Kind == "combat.react" && a.Target == "pass") ?? choices.First(a => a.Kind == "combat.end_turn");
            engine.Resolve(c, next.Kind, next.Target);
        }
        Check.True(c.Combat.Round >= 5 || c.Combat.Status != "active");
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Killed outright by an opportunity attack on their own turn: the turn passes on, and the rest fight on.
    public static Task DeathOnOnesOwnTurnPassesIt()
    {
        var c = Table(2, 4); c.Character = c.Character! with { HitPoints = 1 };
        // Initiative: the fighter first; then every swing hits hard enough to kill outright.
        var engine = new CombatEngine(new HighDice());
        c.Adventure = c.Adventure! with { Scenes = c.Adventure.Scenes.Select(s => s.Id != "causeway" ? s : s with { Encounter = s.Encounter! with { Enemies = s.Encounter.Enemies.Select((e, i) => e with { X = 2, Y = i }).ToArray() } }).ToArray() };
        engine.Resolve(c, "combat.start", "");
        Check.Equal(PartyEngine.HostId, c.Combat!.ActiveActorId);
        var me = c.Combat.Units.Single(u => u.Id == PartyEngine.HostId); me.MaxHitPoints = 1; c.Character = c.Character! with { MaxHitPoints = 1 };
        engine.Resolve(c, "combat.move", Adventure.Choices(c).First(a => a.Kind == "combat.move" && a.Target.StartsWith("0,")).Target);
        Check.True(me.Standard!.Dead, string.Join(" / ", c.Combat.Log.Select(l => l.Text)));
        if (Adventure.Choices(c).Any(a => a.Kind == "combat.continue")) engine.Resolve(c, "combat.continue", "");
        Check.True(c.Combat.ActiveActorId != PartyEngine.HostId || c.Combat.Status != "active", "the dead still hold the turn");
        return Task.CompletedTask;
    }
    // Initiative favours the first to roll; after it every d20 is a 19 and the other dice show their most.
    private sealed class HighDice : IDice { private int d20s; public int Roll(int sides) => sides != 20 ? sides : d20s++ switch { 0 => 20, < 4 => 1, _ => 19 }; }
    private sealed class RandomDice(int seed) : IDice { private readonly Random random = new(seed); public int Roll(int sides) => random.Next(1, sides + 1); }
}
