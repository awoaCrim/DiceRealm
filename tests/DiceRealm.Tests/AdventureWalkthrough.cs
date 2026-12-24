using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;
using Microsoft.Extensions.Configuration;

namespace DiceRealm.Tests;

// Plays a whole adventure without a model, on the same engine a room uses, to find what no reading shows: places nobody can
// reach, actions never offered, quests that cannot be finished, fights that do not end, and levels that lag behind the foes.
//   dotnet run --project tests/DiceRealm.Tests -c Release -- --walkthrough <adventure.json> <rules directory> [fights each]
internal static class AdventureWalkthrough
{
    private const int Wanderings = 100;
    private sealed class Fixed(Func<int, int> roll) : IDice { public int Roll(int sides) => roll(sides); }
    private sealed class Seeded(int seed) : IDice { private readonly Random random = new(seed); public int Roll(int sides) => random.Next(1, sides + 1); }
    private sealed record Arrival(string SceneId, ContentEncounter Encounter, string[] Facts, int Level, int Experience);
    private sealed record Journey(string Name, HashSet<string> Scenes, HashSet<string> Actions, HashSet<string> Encounters, HashSet<string> Quests, List<Arrival> Arrivals, int Experience, long Seconds);

    public static int Run(string path, string rulesDirectory, int fights)
    {
        var rules = new LocalRulesCatalog(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["LocalRules:Directory"] = rulesDirectory }).Build());
        var document = rules.WithMonsters(JsonSerializer.Deserialize<AdventureDocument>(File.ReadAllText(path), JsonFiles.Options)!);
        ContentValidator.Validate(document);
        int size = document.PartySize ?? 4;
        // Words before arms and arms before words close different doors behind them; luck decides which one-time checks are lost.
        var journeys = new[]
        {
            Explore(document, "先动手 · 检定全过", size, fightFirst: true, lucky: true), Explore(document, "先动手 · 一次性检定全败", size, fightFirst: true, lucky: false),
            Explore(document, "先交涉 · 检定全过", size, fightFirst: false, lucky: true), Explore(document, "先交涉 · 一次性检定全败", size, fightFirst: false, lucky: false)
        };
        var actions = document.Scenes.SelectMany(s => s.Actions.Select(a => (Key: s.Id + "/" + a.Id, Text: s.Title + "：" + a.Label))).ToArray();
        foreach (var j in journeys)
        {
            Console.WriteLine($"== {j.Name}\n地点 {j.Scenes.Count}/{document.Scenes.Length} 行动 {j.Actions.Count}/{actions.Length} 遭遇 {j.Encounters.Count}/{document.Scenes.Count(s => s.Encounter is not null)} 任务 {j.Quests.Count}/{document.Quests.Length} 每人经验 {j.Experience}（{LevelAt(j.Experience)} 级） 路上 {j.Seconds / 3600.0:0} 小时");
            Missing("到不了", document.Scenes.Where(s => !j.Scenes.Contains(s.Id)).Select(s => s.Title));
            Missing("完不成", document.Quests.Where(q => !j.Quests.Contains(q.Id)).Select(q => q.Title));
        }
        var wandering = Enumerable.Range(1, Wanderings).Select(seed => Explore(document, "", size, fightFirst: false, lucky: false, new Random(seed))).ToArray();
        var all = journeys.Concat(wandering).ToArray();
        Console.WriteLine($"== 另外 {Wanderings} 条随机路线，每人经验 {wandering.Min(j => j.Experience)}–{wandering.Max(j => j.Experience)}");
        Missing("有时到不了", document.Scenes.Select(s => (s.Title, Lost: wandering.Count(j => !j.Scenes.Contains(s.Id)))).Where(x => x.Lost > 0).Select(x => x.Title + " " + x.Lost));
        Missing("有时完不成", document.Quests.Select(q => (q.Title, Lost: wandering.Count(j => !j.Quests.Contains(q.Id)))).Where(x => x.Lost > 0).Select(x => x.Title + " " + x.Lost));
        Missing("从未出现的行动", actions.Where(a => !all.Any(j => j.Actions.Contains(a.Key))).Select(a => a.Text));
        Missing("从未遇到的战斗", document.Scenes.Where(s => s.Encounter is { } e && !all.Any(j => j.Encounters.Contains(e.Id))).Select(s => s.Title));
        bool sound = all.All(j => j.Scenes.Count == document.Scenes.Length);
        if (fights > 0) foreach (int players in new[] { size, Math.Max(1, size - 1) }.Distinct())
        {
            Console.WriteLine($"== 战斗：{players} 人，标准难度，满状态进场，各 {fights} 场");
            foreach (var arrival in Explore(document, "", players, fightFirst: true, lucky: true).Arrivals) sound &= Fight(document, arrival, players, fights);
        }
        return sound ? 0 : 1;
    }
    private static void Missing(string label, IEnumerable<string> names) { if (names.ToArray() is { Length: > 0 } found) Console.WriteLine(label + "：" + string.Join("、", found)); }
    private static int LevelAt(int experience) => AdvancementCatalog.Get().Experience.Count(needed => needed <= experience);

    private static Campaign Room(AdventureDocument document, int players, int level)
    {
        var party = Enumerable.Range(0, players).Select(i => Member(i, level)).ToArray();
        var c = new Campaign { Id = Guid.NewGuid().ToString(), Name = "walkthrough", TokenHash = "x", Character = party[0], Adventure = document, Prompts = TestContent.Prompts, ContentActivated = true, SceneId = document.StartSceneId };
        for (int i = 1; i < players; i++) c.PartyMembers.Add(new() { Id = "p" + i, TokenHash = "x", Character = party[i] });
        return c;
    }
    // Three players' own finished builds, armour and weapons in hand, and a wizard to make four.
    private static readonly Lazy<CharacterBuild[]> Builds = new(() =>
    {
        var wizard = FullCreationTests.Complete("wizard", "elf", "sage");
        static string[] Lead(string[] wanted, string[] all) => wanted.Concat(all.Except(wanted)).Take(all.Length).ToArray();
        string[] book = Lead(["magic-missile"], wizard.Spellbook);
        return [.. JsonSerializer.Deserialize<CharacterBuild[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "walkthrough-party.json")), JsonFiles.Options)!,
            wizard with { BaseScores = [8, 14, 13, 15, 12, 10], Cantrips = Lead(["fire-bolt"], wizard.Cantrips), Spellbook = book, PreparedSpells = ["magic-missile", .. book.Where(id => id != "magic-missile").Take(wizard.PreparedSpells.Length - 1)], Identity = new() { Name = "法师" } }];
    });
    private static readonly Dictionary<(int, int), Character> Members = [];
    private static Character Member(int seat, int level)
    {
        seat %= Builds.Value.Length;
        if (!Members.TryGetValue((seat, level), out var ch))
        {
            ch = BuildEvaluator.Create(Builds.Value[seat]);
            for (int l = 2; l <= level; l++) ch = AdvancementTests.Level(ch, pick: g => g.Options.Any(o => o.Id == "scorching-ray")
                ? g.Selected.Append("scorching-ray").Concat(g.Options.Select(o => o.Id)).Distinct().Take(g.Count).ToArray() : null);
            Members[(seat, level)] = ch = PlayResources.Ensure(ch) with { HitPoints = ch.MaxHitPoints };
        }
        return ch with { Id = Guid.NewGuid().ToString() };
    }

    // Does everything there is to do, the earliest place in the document first, until nothing new is left.
    // With `chance` everything is left to it: where to go, what to try, whether it works and how a fight is settled.
    private static Journey Explore(AdventureDocument document, string name, int players, bool fightFirst, bool lucky, Random? chance = null)
    {
        var c = Room(document, players, 1); c.VisitedScenes.Add(c.SceneId);
        // Whether someone had to be brought back on credit is chance too.
        if (chance?.Next(2) == 0 && document.Revival is not null) c.Facts.Add(Revivals.Owed);
        var order = document.Scenes.Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var done = new HashSet<string>(); var met = new HashSet<string>(); var arrivals = new List<Arrival>();
        bool pass = true; var rules = new RulesEngine(new Fixed(sides => pass ? sides : 1));
        ContentAction[] Open() => ContentRuntime.Scene(c)!.Actions.Where(a => !done.Contains(c.SceneId + "/" + a.Id) &&
            ContentRuntime.Choices(c).Any(x => x.Kind == a.Kind && x.Target == a.Target)).ToArray();
        ContentEncounter? Waiting() => ContentRuntime.AvailableEncounter(c);
        bool Busy(string scene) { string at = c.SceneId; c.SceneId = scene; try { return Waiting() is not null || Open().Length > 0; } finally { c.SceneId = at; } }
        void Meet()
        {
            if (Waiting() is not { } e) return;
            int xp = AdvancementOpportunities.Experience(c, PartyEngine.HostId);
            arrivals.Add(new(c.SceneId, document.Scenes.Single(s => s.Id == c.SceneId).Encounter!, [.. c.Facts], LevelAt(xp), xp)); met.Add(e.Id);
            ContentRuntime.Apply(c, e.OnStart);
            EncounterSettlement.Settle(c, e.Id, "walkthrough");
            foreach (var foe in e.Enemies) if (foe.Yield is { } yield && (chance is null || chance.Next(2) == 0)) ContentRuntime.Apply(c, yield.Effects);
            ExperienceAwards.Settle(c);
        }
        for (int step = 0; step < 5000; step++)
        {
            ExperienceAwards.Settle(c);
            if (chance is null ? fightFirst : chance.Next(3) == 0) Meet();
            var open = Open();
            // A wanderer may leave with things undone and come back to them.
            if (open.Length > 0 && (chance is null || chance.Next(4) > 0))
            {
                var action = open[chance?.Next(open.Length) ?? 0];
                done.Add(c.SceneId + "/" + action.Id); pass = action.Repeatable || (chance is null ? lucky : chance.Next(2) == 0);
                ContentRuntime.Resolve(c, action.Kind, action.Target, rules);
                // Falls and traps are not what is walked here.
                foreach (var (id, ch) in PartyEngine.Characters(c).ToArray()) PartyEngine.SetCharacter(c, id, ch with { HitPoints = ch.MaxHitPoints, Conditions = [] });
                continue;
            }
            if (Waiting() is not null && (chance is null || chance.Next(2) == 0)) { Meet(); continue; }
            var next = Journeys.Routes(c).Where(r => !c.VisitedScenes.Contains(r.Target) || Busy(r.Target)).OrderBy(r => chance?.Next() ?? order[r.Target]).FirstOrDefault();
            if (next.Target is null) { if (Waiting() is null && open.Length == 0) break; continue; }
            Journeys.Walk(c, next.Target);
        }
        return new(name, [.. c.VisitedScenes], done, met, [.. document.Quests.Where(q => ContentRuntime.Matches(c, q.Complete)).Select(q => q.Id)], arrivals,
            AdvancementOpportunities.Experience(c, PartyEngine.HostId), c.ElapsedSeconds);
    }

    // One encounter many times over, by a party of the level it is met at, playing plainly: the figures are a floor, not a forecast.
    private static bool Fight(AdventureDocument document, Arrival arrival, int players, int fights)
    {
        int won = 0, stuck = 0, down = 0, dead = 0; double rounds = 0;
        for (int n = 0; n < fights; n++)
        {
            var c = Room(document, players, arrival.Level); c.SceneId = arrival.SceneId; c.VisitedScenes.Add(arrival.SceneId); c.Facts.AddRange(arrival.Facts);
            var engine = new CombatEngine(new Seeded(n * 7919 + 13)); engine.Resolve(c, "combat.start", "");
            var fell = new HashSet<string>(); int steps = 0;
            for (; c.Combat!.Status == "active" && steps < 2000; steps++)
            {
                foreach (var u in c.Combat.Units.Where(u => u.Team == "party" && u.HitPoints == 0)) fell.Add(u.Id);
                c.ActingActorId = c.Combat.Standard!.Wait?.ActorId ?? c.Combat.ActiveActorId;
                Act(c, engine);
            }
            if (c.Combat.Status == "victory") won++; else if (c.Combat.Status == "active") stuck++;
            down += fell.Count; dead += PartyEngine.Characters(c).Count(p => GameLifecycle.Dead(c, p.Id)); rounds += c.Combat.Round;
        }
        double N = fights;
        Console.WriteLine($"{arrival.Level} 级 {arrival.Experience,5} 经验\t胜 {100 * won / N,3:0}%\t倒地 {down / N:0.0}\t阵亡 {dead / N:0.0}\t{rounds / N:0.0} 轮\t{arrival.Encounter.Enemies.Length} 敌\t{document.Scenes.Single(s => s.Id == arrival.SceneId).Title}" + (stuck > 0 ? $"\t打不完 {stuck}" : ""));
        return stuck == 0;
    }
    private static void Act(Campaign c, CombatEngine engine)
    {
        var all = Adventure.PlayerChoices(c).Where(a => a.Kind.StartsWith("combat.", StringComparison.Ordinal)).ToArray();
        var units = c.Combat!.Units; var self = units.Single(u => u.Id == c.ActingActorId);
        var foes = units.Where(u => u.Team == "enemy" && !u.Withdrawn && !u.Standard!.Dead && !u.Standard.Yielded).OrderBy(u => u.HitPoints).ToArray();
        bool Go(ActionChoice? a) { if (a is null) return false; try { engine.Resolve(c, a.Kind, a.Target); return true; } catch (GameException) { return false; } }
        ActionChoice? At(string kind, string id, string spell = "") => all.FirstOrDefault(a => a.Kind == kind && a.Target.Contains(id, StringComparison.Ordinal) && a.Target.Contains(spell, StringComparison.Ordinal));
        if (Go(all.FirstOrDefault(a => a.Kind == "combat.death_save"))) return;
        if (c.Combat.Standard!.Wait is { } wait)
        {
            foreach (var a in all.Where(a => a.Kind != "combat.move" && a.Target != "pass").Concat(all)) if (Go(a)) return;
            throw new Exception("Nothing answers " + wait.Kind);
        }
        foreach (var friend in units.Where(u => u.Team == "party" && u.HitPoints == 0 && !u.Standard!.Dead)) if (Go(At("combat.cast", friend.Id, "healing-word"))) return;
        if (self.HitPoints <= self.MaxHitPoints / 2 && Go(all.FirstOrDefault(a => a.Kind == "combat.second_wind"))) return;
        if (self.ActionAvailable || self.Standard!.AttacksRemaining > 0)
        {
            foreach (string spell in self.ActionAvailable ? new[] { "scorching-ray", "guiding-bolt", "magic-missile" } : [])
                foreach (var foe in foes) if (Go(At("combat.cast", foe.Id, spell))) return;
            foreach (var foe in foes) if (Go(At("combat.attack", foe.Id))) return;
            foreach (string spell in self.ActionAvailable ? new[] { "fire-bolt", "sacred-flame" } : [])
                foreach (var foe in foes) if (Go(At("combat.cast", foe.Id, spell))) return;
            if (self.MovementRemaining >= 5 && foes.Length > 0)
            {
                int Distance(int x, int y) => foes.Min(f => Math.Max(Math.Abs(f.X - x), Math.Abs(f.Y - y)));
                var best = all.Where(a => a.Kind == "combat.move" && a.Target.Count(ch => ch == ',') == 1).Select(a => (Move: a, At: a.Target.Split(',').Select(int.Parse).ToArray()))
                    .OrderBy(m => Distance(m.At[0], m.At[1])).FirstOrDefault();
                if (best.Move is not null && Distance(best.At[0], best.At[1]) < Distance(self.X, self.Y) && Go(best.Move)) return;
            }
        }
        else if (Go(all.FirstOrDefault(a => a.Kind == "combat.action_surge"))) return;
        foreach (var foe in foes) if (Go(At("combat.offhand", foe.Id))) return;
        if (Go(all.FirstOrDefault(a => a.Kind == "combat.end_turn"))) return;
        throw new Exception($"No action for {self.Name} in {c.SceneId}, round {c.Combat.Round}");
    }
}
