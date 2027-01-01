using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.Configuration;
using static DiceRealm.Tests.StandardCombatTests;

namespace DiceRealm.Tests;

// Foes who have had enough and run: when, which way, what it costs them, and what is left of them for the story.
internal static class FlightTests
{
    private static ContentEnemy Foe(string id, int x, int y, ContentFlight? flee = null, string? tactic = "engage", int speed = 20) =>
        new(id, "夹具" + id, x, y, 50, 12, speed, AttackBonus: 3, DamageBonus: 1, Tactic: tactic, Flee: flee, Kind: "夹具");
    private static Campaign Fight(out CombatEngine engine, out SequenceDice dice, params ContentEnemy[] foes)
    {
        var c = Campaign(); c.Adventure = StandardAreaTests.WithEnemies(foes); ContentValidator.Validate(c.Adventure);
        dice = new([20, .. foes.Select(_ => 1), .. Enumerable.Repeat(foes.Length == 1 ? 4 : 10, 40)]); engine = new(dice); engine.Resolve(c, "combat.start", ""); return c;
    }
    private static CombatUnit U(Campaign c, string id) => c.Combat!.Units.Single(u => u.Id == id);
    private static string Log(Campaign c) => string.Join("\n", c.Combat!.Log.Select(e => e.Kind + " " + e.Text));
    private static void EndTurn(Campaign c, CombatEngine engine)
    {
        engine.Resolve(c, "combat.end_turn", "");
        for (int i = 0; i < 6 && c.Combat!.Standard!.Wait is not null; i++) engine.Resolve(c, "combat.react", "pass");
        StandardCombatEngine.ValidateState(c);
    }

    // Written: with the wolf down its master makes for the door that leads where the adventure says, not for the nearest edge; it
    // takes him two turns, he is a foe until he is out, and then he is alive elsewhere, with what that settles.
    public static Task RunsForItsDoor()
    {
        var probe = Campaign(); string to = WorldRoutes.Exits(probe, probe.SceneId)[0].Target;
        var c = Fight(out var engine, out _, Foe("master", 2, 0, new(to, ["wolf"], Effects: [new("fact", "master-fled")]), speed: 10), Foe("wolf", 5, 4), Foe("last", 5, 0));
        c.Combat!.Standard!.Ways = [new("elsewhere", 2, 0), new(to, 6, 4)];
        EndTurn(c, engine); Check.True(U(c, "master").Standard!.Fleeing is null, Log(c));
        var wolf = U(c, "wolf"); wolf.HitPoints = 0; wolf.Standard!.Dead = true; wolf.Standard.Conditions = ["Unconscious", "Dead"];
        U(c, "master").X = 2; U(c, "master").Y = 0; U(c, "last").X = 5; U(c, "last").Y = 0;
        int before = c.Combat.LogSequence; EndTurn(c, engine);
        Check.Equal(to, U(c, "master").Standard!.Fleeing); Check.True(!U(c, "master").Withdrawn && (U(c, "master").X, U(c, "master").Y) != (2, 0), Log(c));
        Check.True(c.Combat.Log.Any(e => e.Kind == "flee") && c.Combat.Log.Any(e => e.Sequence > before && e.Kind == "combat.dash") &&
            !c.Combat.Log.Any(e => e.Sequence > before && e.ActorId == "master" && e.Attack is not null), Log(c));
        // Everybody sees them run; where to is the host's.
        c.ActingActorId = "player";
        var seen = CombatVisibility.Project(c, publicOnly: true)!; Check.True(seen.Units.Single(u => u.Id == "master").Marks!.Any(m => m.Id == "fleeing"));
        Check.True(seen.Standard!.Ways is null && !JsonSerializer.Serialize(seen, JsonFiles.Options).Contains("\"fleeing\":\"" + to)); Check.Equal(to, StandardCombatEngine.RunsTo(c, "master"));
        c = JsonSerializer.Deserialize<Campaign>(JsonSerializer.Serialize(c, JsonFiles.Options), JsonFiles.Options)!; StandardCombatEngine.ValidateState(c);
        for (int i = 0; i < 4 && !U(c, "master").Withdrawn; i++) { EndTurn(c, engine); }
        Check.True(U(c, "master").Withdrawn && c.Combat!.Status == "active", Log(c)); Check.Equal(to, StandardCombatEngine.FledTo(c, "master"));
        Check.True(c.Facts.Contains("master-fled"));
        var away = c.Escaped!.Single(); Check.True(away is { EnemyId: "master", HitPoints: 50 } && away.To == to && away.From == c.SceneId);
        Check.True(EscapedFoes.Near(c).Length == 1 && EscapedFoes.Away(c, c.Combat!.DefinitionId, "master"));
        Check.True(NpcNames.Foes(c).All(f => f.Id != "master") && NpcNames.Foes(c).Any(f => f.Id == "last"));
        // The one who stays gives up: the fight is won, and the words that end it do not take the runaway for beaten.
        engine.Yield(c, "last", "只剩他一个。"); Check.Equal("victory", c.Combat!.Status);
        var won = c.Combat.Log.Last(e => e.Kind == "victory");
        Check.True(won.Text.Contains("活着逃走了") && won.Presentation!.Text.Contains("夹具master逃走了"), Log(c));
        EscapedFoes.Return(c, [c.Combat.DefinitionId]); Check.True(c.Escaped is null);
        return Task.CompletedTask;
    }

    // The host's call: from the foe's own turn on, by the way it names; whoever it leaves may strike; with every way shut it fights.
    public static Task RunsAtTheHostsCall()
    {
        var c = Fight(out var engine, out _, Foe("guardian", 2, 2, speed: 30));
        Check.Throws<GameException>(() => engine.Flee(c, "guardian", "nowhere-known", "怕了")); Check.Throws<GameException>(() => engine.Flee(c, "guardian", null, " "));
        var called = engine.Flee(c, "guardian", null, "同伴全倒下了。"); Check.Equal("combat.flee", called.Kind);
        Check.True(E(c).Standard!.Fleeing == "" && !E(c).Withdrawn && c.Combat!.Status == "active"); StandardCombatEngine.ValidateState(c);
        Check.Throws<GameException>(() => engine.Flee(c, "guardian", null, "再逃一次"));
        engine.Resolve(c, "combat.end_turn", ""); Check.Equal("opportunity", c.Combat!.Standard!.Wait!.Kind);
        E(c).ArmorClass = 5; engine.Resolve(c, "combat.react", "attack"); Check.True(E(c).HitPoints < 50 && E(c).Withdrawn, Log(c)); Check.Equal("victory", c.Combat.Status);
        Check.Equal(E(c).HitPoints, c.Escaped!.Single().HitPoints);

        // The host names no place, the adventure has: there it is.
        string written = WorldRoutes.Exits(c, c.SceneId)[0].Target;
        c = Fight(out engine, out _, Foe("guardian", 5, 2, new(written))); EndTurn(c, engine); Check.True(E(c).Standard!.Fleeing is null);
        engine.Flee(c, "guardian", null, "怕了。"); Check.Equal(written, E(c).Standard!.Fleeing);

        // In a corner with the hero in the only gap: no way out, so it turns and strikes.
        c = Fight(out engine, out _, Foe("guardian", 2, 2)); engine.Flee(c, "guardian", null, "怕了。");
        c.Combat!.Cells = [.. new (int X, int Y)[] { (1, 1), (2, 1), (3, 1), (3, 2), (3, 3), (2, 3), (1, 3) }.Select(s => new BattleCell(s.X, s.Y, "blocked"))];
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(!E(c).Withdrawn && c.Combat.Log.Any(e => e.ActorId == "guardian" && e.Attack is not null), Log(c)); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }

    // A cave is drawn with rock all round and its ways out inside that ring: there the squares at a way out lead away, for the foes
    // by every way, for the party by those it has found.
    public static Task LeavesThroughADoorInTheRock()
    {
        var c = Fight(out var engine, out _, Foe("guardian", 5, 2)); var b = c.Combat!;
        b.Cells = [.. from y in Enumerable.Range(0, b.Height) from x in Enumerable.Range(0, b.Width) where x == 0 || y == 0 || x == b.Width - 1 || y == b.Height - 1 select new BattleCell(x, y, "blocked")];
        b.Standard!.Ways = [new("hidden", 5, 2, Unfound: true), new("known", 1, 3)];
        Check.Equal("1,3", string.Join("|", StandardCombatEngine.Doorsteps(b).Select(s => s.X + "," + s.Y)));
        Check.Equal("1,3", string.Join("|", CombatVisibility.Project(c, publicOnly: true)!.Standard!.Leave!.Select(s => s[0] + "," + s[1])));
        var hero = b.Units.Single(u => u.Team == "party"); bool May() => Adventure.Choices(c).Any(a => a.Kind == "combat.retreat");
        (hero.X, hero.Y) = (1, 3); Check.True(May()); (hero.X, hero.Y) = (4, 2); Check.True(!May()); (E(c).X, E(c).Y) = (3, 2); (hero.X, hero.Y) = (5, 2); Check.True(!May());
        (hero.X, hero.Y) = (1, 1);
        engine.Flee(c, "guardian", null, "怕了。"); engine.Resolve(c, "combat.end_turn", "");
        for (int i = 0; i < 4 && b.Standard.Wait is not null; i++) engine.Resolve(c, "combat.react", "pass");
        Check.True(E(c).Withdrawn && b.Status == "victory", Log(c)); return Task.CompletedTask;
    }

    // Two of three down and the last one runs; so does one hurt to half. The book tells the host that the server sees to it.
    public static Task RunsWhenFewAreLeftOrHurt()
    {
        var c = Fight(out var engine, out _, Foe("a", 5, 4, new(Left: 1)), Foe("b", 5, 0, new(Left: 1)));
        EndTurn(c, engine); Check.True(U(c, "a").Standard!.Fleeing is null && U(c, "b").Standard!.Fleeing is null, Log(c));
        engine.Yield(c, "a", "够了。"); EndTurn(c, engine); Check.True(U(c, "b").Standard!.Fleeing is not null, Log(c));
        c = Fight(out engine, out _, Foe("guardian", 5, 2, new(Bloodied: true)));
        U(c, "guardian").HitPoints = 26; EndTurn(c, engine); Check.True(E(c).Standard!.Fleeing is null);
        E(c).HitPoints = 25; EndTurn(c, engine); Check.True(E(c).Standard!.Fleeing is not null, Log(c));
        void Reject(ContentFlight flee) => Check.Throws<GameException>(() => ContentValidator.Validate(StandardAreaTests.WithEnemies(Foe("a", 5, 4, flee), Foe("b", 5, 0))));
        Reject(new("no-such-place")); Reject(new(Fallen: ["a"])); Reject(new(Fallen: ["who"])); Reject(new(Left: 17));
        return Task.CompletedTask;
    }

    // An adventure's enemy keeps everything its author wrote when the rules package lends it a stat block.
    public static Task StatBlocksKeepWhatIsWritten()
    {
        var rules = new LocalRulesCatalog(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["LocalRules:Directory"] = TestMonsters.Rules.Value }).Build());
        var written = StandardAreaTests.WithEnemies(new ContentEnemy("wolf", "撕裂者", 5, 2, 0, 0, 0, RulesId: "monster:xmm:zombie", Kind: "狼", Appearance: "灰毛", Flee: new(Bloodied: true), Tether: new("rod", "铁链", 10, [15])));
        var enemy = rules.WithMonsters(written).Scenes.Single(s => s.Id == "causeway").Encounter!.Enemies.Single();
        Check.True(enemy is { Name: "撕裂者", Kind: "狼", Appearance: "灰毛", Flee.Bloodied: true, Tether.Feet: 10, Stats: not null });
        return Task.CompletedTask;
    }
}
