using System.Text.Json;
using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Tests;

internal static class StandardCombatTests
{
    internal static AdventureDocument Document(string tactic = "engage", int damageBonus = 1) => TestContent.Document with
    {
        StartSceneId = "causeway",
        Scenes = TestContent.Document.Scenes.Select(s => s.Id != "causeway" ? s : s with
        {
            Encounter = s.Encounter! with
            {
                Mode = StandardCombatEngine.Mode, Nonlethal = false, When = new(), Cells = [],
                Enemies = [new("guardian", "标准遭遇夹具", 2, 2, 50, 12, 20, AttackBonus: 3, DamageBonus: damageBonus, Tactic: tactic, Kind: "夹具")]
            }
        }).ToArray()
    };
    // Ground of its own keeps an encounter on the small grid it is written in, foes within an arm's reach.
    internal static AdventureDocument Close(AdventureDocument? doc = null) => (doc ??= Document()) with
    { Scenes = [.. doc.Scenes.Select(s => s.Encounter is { } e ? s with { Encounter = e with { Cells = [new(6, 0, "difficult")] } } : s)] };
    // With something to spend on a d20, a seat is asked before its own save falls; without, the save is settled at once.
    internal static Character Inspired(Character ch) => ch with
    { Resources = [.. ch.Resources.Where(r => r.Name != "Heroic Inspiration"), new("Heroic Inspiration", 1, 1)] };
    internal static Campaign Campaign(string tactic = "engage", int hp = 12, int temp = 0, int damageBonus = 1)
    {
        var c = TestContent.Campaign("causeway"); c.Adventure = Document(tactic, damageBonus);
        c.Character = c.Character.Required() with { HitPoints = hp, TemporaryHitPoints = temp };
        ContentValidator.Validate(c.Adventure); return c;
    }
    internal static CombatUnit P(Campaign c) => c.Combat!.Units.Single(u => u.Id == "player");
    internal static CombatUnit E(Campaign c) => c.Combat!.Units.Single(u => u.Id == "guardian");
    private static bool Has(Campaign c, string kind, string target = "") => Adventure.Choices(c).Any(a => a.Kind == kind && a.Target == target);
    public static Task ExplicitModeAndGeometry()
    {
        var standard = Document(); ContentValidator.Validate(standard);
        var encounter = standard.Scenes.Single(s => s.Id == "causeway").Encounter!;
        void Reject(ContentEncounter e) => Check.Throws<GameException>(() => ContentValidator.Validate(standard with
        { Scenes = standard.Scenes.Select(s => s.Id == "causeway" ? s with { Encounter = e } : s).ToArray() }));
        Reject(encounter with { Mode = null }); Reject(encounter with { Nonlethal = true }); Reject(encounter with { Mode = "guess-2024" });
        Reject(encounter with { Mode = null, Nonlethal = true });
        var b = new CombatState { Units = [], Cells = [new(2, 2, "half-cover"), new(3, 2, "three-quarters-cover")] };
        var a = new CombatUnit { Id = "a", X = 1, Y = 2 }; var z = new CombatUnit { Id = "z", X = 5, Y = 2 };
        Check.Equal(5, CombatGeometry.Cover(b, a, z)); Check.Equal(5, CombatGeometry.Cover(b, z, a));
        b.Cells = [new(2, 2, "half-cover")]; Check.Equal(2, CombatGeometry.Cover(b, a, z));
        b.Cells = [new(2, 2, "blocked")]; Check.Equal(99, CombatGeometry.Cover(b, a, z));
        Check.True(!CombatGeometry.Adjacent(b, 1, 2, 2, 3));
        b.Cells = []; b.Units = [new() { Id = "middle", X = 3, Y = 2 }]; Check.Equal(2, CombatGeometry.Cover(b, a, z));
        b.Units[0].Withdrawn = true; Check.Equal(0, CombatGeometry.Cover(b, a, z));
        var c = Campaign(); var dice = new SequenceDice(20, 1); var engine = new CombatEngine(dice); engine.Resolve(c, "combat.start", "");
        string before = JsonSerializer.Serialize(c); int count = dice.Count;
        Check.Throws<GameException>(() => engine.Resolve(c, "combat.react", "attack"));
        Check.Equal(before, JsonSerializer.Serialize(c)); Check.Equal(count, dice.Count);
        Check.Equal(0, ActionUnderstanding.Candidates(c, includeStandard: false).Length);
        StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // The words the fight began with may be told while the player has already asked for a roll: it still stands.
    public static Task ATellingNeverVoidsARoll()
    {
        var c = Campaign(); new CombatEngine(new SequenceDice(20, 1)).Resolve(c, "combat.start", "");
        int asked = c.Version;
        void Event(Resolution result) { c.Version++; c.Events.Add(new(Guid.NewGuid().ToString(), c.Version, "intent.narrate", result.Summary, "哨兵扑了上来。", "harness", DateTimeOffset.UtcNow, result)); }
        Event(new("narrated", "adventure.narrate", "已回应。", null, [], IntentId: Guid.NewGuid().ToString())); Check.True(!ContextualRolls.ChangedFor(c, "player", asked));
        Event(new("resolved", "combat.move", "移动。", null, [])); Check.True(ContextualRolls.ChangedFor(c, "player", asked));
        return Task.CompletedTask;
    }
    // The players' pages do not know who waits in a place before anything they could read says so.
    public static Task PlayersLearnOfFoesFromTheStory()
    {
        var c = Campaign(); var doc = c.Adventure!; string place = c.SceneId; var met = new ContentCondition { All = ["visited:" + place] };
        c.Adventure = doc with { Npcs = [.. doc.Npcs, new("lurker", "诺斯怪", place, "", "躲在石柱后。", met, met, []), new("ferryman", "老艄公", place, "", "撑船的。", met, met, [])],
            Scenes = doc.Scenes.Select(s => s.Id != place ? s : s with { Encounter = s.Encounter! with { Enemies = s.Encounter.Enemies.Select((e, i) => i == 0 ? e with { NpcId = "lurker" } : e).ToArray() } }).ToArray() };
        if (!c.VisitedScenes.Contains(place)) c.VisitedScenes.Add(place);
        string[] Known() => Revealed.People(c, ContentRuntime.World(c).Npcs).Select(n => n.Id).Where(id => id is "lurker" or "ferryman").ToArray();
        Check.Equal("ferryman", string.Join(",", Known())); Check.True(Has(c, "combat.start") && Revealed.Actions(c).All(a => a.Kind != "combat.start" && !ContentRuntime.IsContentKind(a.Kind)));
        // A written search is rolled as a check, under no name that says what there is to find; anything else keeps its own.
        var search = c.Adventure!.Scenes.SelectMany(s => s.Actions.Where(a => a.Check is not null).Select(a => (Scene: s.Id, Action: a))).First();
        string here = c.SceneId; c.SceneId = search.Scene;
        Check.Equal("行动检定", Revealed.RollLabel(c, new(search.Action.Kind, search.Action.Target, "搜索通往军械库的暗门")));
        Check.Equal("迎战守卫", Revealed.RollLabel(c, new("combat.start", "", "迎战守卫"))); c.SceneId = here;
        // The host says who has been shown; what only one of them was told is theirs alone.
        c.PartyMembers.Add(new() { Id = "guest", TokenHash = "fixture", Character = PlayResources.Ensure(CharacterEngine.Create("Lyra", CharacterEngine.Wizard)) });
        c.ActingActorId = "guest"; Check.Equal(1, Known().Length);
        Revealed.Learn(c, ["lurker"], ["player"]); Check.Equal(1, Known().Length); c.ActingActorId = "player"; Check.Equal(2, Known().Length);
        c.ActingActorId = "guest"; Revealed.Learn(c, ["lurker"]); Check.Equal(2, Known().Length); Check.True(Revealed.AllKnow(c, ["lurker"]) && !Revealed.AllKnow(c, ["lurker", "nobody"]));
        return Task.CompletedTask;
    }
    // A room a few steps off is one nameless entry beside the place that leads to it until someone has told of it, and so is what
    // lies far down a road; a place in sight, or one the party had to learn the way to, keeps its name. How a written action came out is the story's to tell where a host tells it.
    public static Task PlayersLearnOfRoomsFromTheStory()
    {
        var c = Campaign(); var doc = c.Adventure!; string place = c.SceneId;
        if (!c.VisitedScenes.Contains(place)) c.VisitedScenes.Add(place);
        var pick = new ContentAction { Id = "pick", Target = "pick", Label = "撬锁", Success = new("锁开了。", []), Failure = new("锁纹丝不动。（也可用DC20力量检定撞开。）", []) };
        c.Adventure = doc with { Scenes = [.. doc.Scenes.Select(s => s.Id != place ? s : s with { Title = "窝点·大洞", Actions = [.. s.Actions, pick],
                Exits = [new("lab", new(), 30), new("cells", new(), 60), new("town", new(), 300)] }),
            new() { Id = "lab", Title = "窝点·法师的工作坊" }, new() { Id = "cells", Title = "窝点·牢房" }, new() { Id = "town", Title = "凡达林" }] };
        c.PartyMembers.Add(new() { Id = "guest", TokenHash = "fixture", Character = PlayResources.Ensure(CharacterEngine.Create("Lyra", CharacterEngine.Wizard)) });
        c.ActingActorId = "guest"; Check.True(!PartyEngine.IsHost(c));
        ActionChoice[] all = [new("travel", "lab", "前往窝点·法师的工作坊", new("窝点·法师的工作坊", "约 30 秒", "")), new("travel", "cells", "前往窝点·牢房"), new("travel", "town", "前往凡达林")];
        string Ways() => string.Join("|", Revealed.Ways(c, all).Select(a => a.Target + "=" + a.Label));
        string Rooms() => string.Join("|", Revealed.Map(c, Adventure.Map(c, all)).Nodes.Where(n => n.State == "discovered").Select(n => n.Title).Order(StringComparer.Ordinal));
        Check.Equal($"beyond:{place}=前往大洞旁没去过的地方|town=前往凡达林", Ways());
        Check.Equal("大洞旁没去过的地方", Revealed.Ways(c, all)[0].Details!.TargetLabel); Check.True(Rooms().Contains("凡达林") && Rooms().Contains("大洞旁没去过的地方") && !Rooms().Contains("牢房"));
        // A door a teammate found and was told of alone is on their list only.
        c.Adventure = c.Adventure! with { Scenes = [.. c.Adventure.Scenes.Select(s => s.Id != place ? s : s with { Exits = [.. s.Exits, new("vault", new() { All = ["vault-door-found"] }, 30)] }),
            new() { Id = "vault", Title = "窝点·宝库" }] }; c.Facts.Add("vault-door-found");
        ActionChoice[] door = [new("travel", "vault", "前往窝点·宝库")]; string search = Guid.NewGuid().ToString();
        GameEvent Found(string? alone) => new(Guid.NewGuid().ToString(), ++c.Version, "intent.request", "", "", "harness", DateTimeOffset.UtcNow,
            new("resolved", "story.advance", "", null, ["vault-door-found"], IntentId: search), "player", PrivateMessages: alone is null ? null : [new(Guid.NewGuid().ToString(), ["player"], alone)]);
        Check.Equal(1, Revealed.Ways(c, door).Length); c.Events.Add(Found("石缝后面有一道门。")); Check.Equal(0, Revealed.Ways(c, door).Length);
        Check.True(!Revealed.Map(c, Adventure.Map(c, door)).Nodes.Any(n => n.Id == "vault")); c.ActingActorId = "player"; Check.Equal(1, Revealed.Ways(c, door).Length);
        c.ActingActorId = "guest"; c.Events.Clear(); Check.Equal(1, Revealed.Ways(c, door).Length); c.Facts.Remove("vault-door-found");
        // The server's own marks are not for the players.
        Check.Equal(0, ActionUnderstanding.ForViewer(c, new Resolution("resolved", "encounter.settled", "化解了。", null, ["guardian-gone"])).Changes.Length);
        // A word of the model's own thinking is no Chinese; names, and what the table itself says, are.
        // What the player said stands above the passage already: it is not said a second time.
        const string healed = "我蹲到阿瓜身边，给他一记疗伤术：“别动，喘匀了再说。”";
        // The host's blocks are on record as text, each with whose it is: what they do and say together, marks inside the words single, breaks a line of their own.
        string blocks = HarnessJson.Read<NarrativeHarnessArgs>(JsonSerializer.SerializeToElement(new { narrative = new object[] {
            new { text = "血止住了。" }, new { speaker = "岚音", text = "“别动，喘匀了再说。”" }, new { speaker = " 巴森 ", text = "巴森头也没抬，「他说「等着」。」\n\n门响了一声。" }, new { speaker = "巴森", text = "我就等着。" }, new { speaker = "巴森", text = " " }, new { speaker = "主持", text = "“行，那过个察觉。”" } } })).PublicText();
        const string rest = "〔巴森〕巴森头也没抬，“他说‘等着’。”\n\n门响了一声。\n\n〔巴森〕“我就等着。”\n\n〔主持〕行，那过个察觉。";
        Check.Equal("血止住了。\n\n〔岚音〕“别动，喘匀了再说。”\n\n" + rest, blocks);
        // The host's own voice is nobody in the story: it needs no name, and it is not where the story stopped.
        Check.Equal("岚音,巴森,巴森", string.Join(",", StoryBlocks.Speech(blocks).Select(s => s.Speaker))); Check.Equal("他说‘等着’。", StoryBlocks.Speech(blocks).ElementAt(1).Words);
        // What somebody does, sent without a word of theirs, is not put in their mouth; bare words are.
        Check.Equal("〔艾尔玛·巴森〕巴森低头扫了一眼那点钱。", StoryBlocks.Lines("艾尔玛·巴森", "巴森低头扫了一眼那点钱。").Single()); Check.Equal("〔巴森〕“就这点？”", StoryBlocks.Lines("巴森", "就这点？").Single());
        Check.Equal(blocks, StoryBlocks.Renamed(blocks, name => name)); Check.True(HarnessRuleBook.Rolled(blocks).Contains("停在：「“我就等着。”」"));
        Check.Equal("血止住了。\n\n" + rest, EchoedWords.Drop(blocks, ["岚音"], [healed])); Check.Equal(blocks, EchoedWords.Drop(blocks, ["阿瓜"], [healed]));
        Check.Equal("", HarnessJson.Read<NarrativeHarnessArgs>(JsonSerializer.SerializeToElement(new { narrative = Array.Empty<object>() })).PublicText());
        Check.Throws<GameException>(() => HarnessJson.Read<NarrativeHarnessArgs>(JsonSerializer.SerializeToElement(new { narrative = new[] { new { speaker = "岚音" } } })));
        foreach (string own in new[] { "那句“别动，喘匀了再说”还压在水声底下。", "〔岚音〕“我没事。”" }) Check.Equal(own, EchoedWords.Drop(own, ["岚音"], [healed]));
        Check.Equal("colder", StrayWords.Find(c, "洞室尽头的岩缝 colder，风从那里往外出。")); Check.True(StrayWords.Find(c, "Arden 掷出 d20，HP 剩 3。") is null && StrayWords.Find(c, "The gap grows colder.") is null);
        Revealed.Learn(c, ["cells"]); Check.True(Ways().Contains("cells=前往窝点·牢房") && !Ways().Contains("工作坊"));
        c.VisitedScenes.Add("lab"); Check.True(!Ways().Contains("beyond:") && Rooms().Contains("牢房"));
        // A long way down the road nobody knows what waits, until it is told of, named by the host or had to be learned of first.
        ActionChoice[] road = [new("travel", "lair", "前往克拉摩窝点洞口")]; string Road() => Revealed.Ways(c, road).Single().Label;
        void Lair(ContentCondition when) => c.Adventure = c.Adventure! with { Scenes = [.. c.Adventure.Scenes.Where(s => s.Id != "lair").Select(s => s.Id != place ? s : s with { Exits = [.. s.Exits.Where(e => e.Target != "lair"), new("lair", when, 3600)] }),
            new() { Id = "lair", Title = "克拉摩窝点洞口" }] };
        c.PlaceNames = new() { [place] = "大洞" }; Lair(new()); Check.Equal("前往大洞往前的路", Road()); Check.True(Revealed.Nameless(c, "lair") && !Revealed.Nameless(c, "town"));
        Lair(new() { All = ["lair-known"] }); c.Facts.Add("lair-known"); Check.Equal("前往克拉摩窝点洞口", Road()); Check.True(!Revealed.Nameless(c, "lair")); Lair(new());
        Revealed.Name(c, "溪边的洞口", "lair"); Check.True(!Revealed.Nameless(c, "lair")); Check.Equal("溪边的洞口", Revealed.PublicPlace(c, "lair")); Check.Equal("前往克拉摩窝点洞口", Road());
        c.PlaceNames = null;

        var failed = new Resolution("resolved", "script.action", pick.Failure.Text + " 坠落20尺：受 7 点伤害。", new("dexterity", "Sleight of Hand", [3], 3, 2, 5, 15, false, "normal"), [], ContentActionId: "pick");
        Check.Equal(failed.Summary, ActionUnderstanding.ForViewer(c, failed).Summary);
        c.Harness = new(new("fixture", 1, "fixture"), "fixture", []);
        Check.Equal("检定没有成功。 坠落20尺：受 7 点伤害。", ActionUnderstanding.ForViewer(c, failed).Summary);
        c.ActingActorId = PartyEngine.HostId; Check.Equal(failed.Summary, ActionUnderstanding.ForViewer(c, failed).Summary); Check.Equal(3, Revealed.Ways(c, all).Length);
        return Task.CompletedTask;
    }
    // An authored ambush: its start is not offered to the player; when it springs, the hidden enemy's
    // Stealth meets the member's passive Perception, and one who noticed nothing rolls Initiative twice, low.
    public static Task AmbushSurpriseFromPassivePerception()
    {
        Campaign Ambush()
        {
            var c = Campaign(); var doc = c.Adventure!;
            c.Adventure = doc with { Scenes = doc.Scenes.Select(s => s.Id != "causeway" ? s : s with { Encounter = s.Encounter! with { Hidden = true } }).ToArray() };
            ContentValidator.Validate(c.Adventure); return c;
        }
        var c = Ambush();
        Check.True(Has(c, "combat.start"), "the host may spring it");
        Check.True(!Adventure.PlayerChoices(c).Any(a => a.Kind == "combat.start"), "the player is not told it is there");
        // The host's own option keeps it startable however crowded the list, but in words that name nobody.
        var start = IntentContexts.SelectCandidates(ActionUnderstanding.Candidates(c), "我继续往前走").Single(o => o.Action?.Kind == "combat.start");
        Check.True(start.Label == "开战" && start.Details.TargetLabel == Revealed.Unseen, start.ToString());
        var foe = c.Adventure!.Scenes.Single(s => s.Id == c.SceneId).Encounter!;
        Check.True(ActionUnderstanding.Candidates(Campaign()).Single(o => o.Action?.Kind == "combat.start").Label == foe.StartLabel, "an open fight keeps its own words");
        int passive = RulesEngine.PassivePerception(c.Character.Required());
        // Initiative 10 and 10 as the units are made, Stealth 20 (beats any passive at level 1), then the surprised reroll 15 and 3.
        new CombatEngine(new SequenceDice(10, 10, 20, 15, 3)).Resolve(c, "combat.start", "");
        Check.Equal(3, P(c).InitiativeRoll);
        var log = string.Join("\n", c.Combat!.Log.Select(l => l.Text));
        Check.True(log.Contains("隐匿 d20 [20]") && log.Contains($"被动察觉 {passive}：没有察觉埋伏") && log.Contains("惊讶：先攻劣势"), log);
        // A player learns what their own character noticed, never how well the foe hid; the host reads both.
        Check.Equal(1, CombatVisibility.Project(c)!.Log.Count(e => e.Kind == "stealth"));
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = CharacterEngine.Create("Bram", CharacterEngine.Fighter) });
        c.ActingActorId = "friend0"; var seen = CombatVisibility.Project(c)!.Log; c.ActingActorId = PartyEngine.HostId;
        Check.True(seen.All(e => e.Kind != "stealth") && seen.Any(e => e.Kind == "perception"));
        // Whom nobody noticed is on no player's board, order, target list or record until it strikes, and it strikes unseen: with Advantage.
        c = Ambush(); var wait = new CombatEngine(new SequenceDice(10, 10, 20, 19, 19, 2, 3)); wait.Resolve(c, "combat.start", "");
        Check.Equal("player", c.Combat!.ActiveActorId); Check.True(StandardCombatEngine.Lurks(E(c)) && Adventure.Choices(c).All(a => a.Target != "guardian"));
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = CharacterEngine.Create("Bram", CharacterEngine.Fighter) }); c.ActingActorId = "friend0";
        var hides = CombatVisibility.Project(c)!; string foeName = E(c).Name; c.ActingActorId = PartyEngine.HostId;
        Check.True(hides.Units.All(u => u.Team == "party") && !hides.TurnOrder.Contains("guardian") && hides.Title == Revealed.Unseen, hides.Title);
        Check.True(hides.Log.All(e => !e.Text.Contains(foeName) && e.ActorId != "guardian"), string.Join("\n", hides.Log.Select(e => e.Text)));
        StandardCombatEngine.ValidateState(c); wait.Resolve(c, "combat.end_turn", "");
        c.ActingActorId = "friend0"; hides = CombatVisibility.Project(c)!; c.ActingActorId = PartyEngine.HostId;
        Check.True(!StandardCombatEngine.Lurks(E(c)) && hides.Units.Any(u => u.Id == "guardian") && hides.Log.Any(e => e.Attack?.Mode == "advantage"), string.Join("\n", hides.Log.Select(e => e.Text)));
        // Its place in the order shows; the die it rolled does not.
        Check.True(hides.Log.Where(e => e.Kind == "initiative" && e.ActorId == "guardian").All(e => e.Check is null && e.Text == ""));
        // The space it lies in is offered like any other and costs what free ground costs; it is no cover either. A walk that comes
        // beside it or onto it ends there: the foe is found, and the movement left stays the player's.
        foreach (var (foeX, foeY, to, x, left) in new[] { (4, 2, "4,2", 3, 20), (2, 2, "2,2", 1, 30), (3, 3, "5,2", 2, 25) })
        {
            c = Ambush(); var walk = new CombatEngine(new SequenceDice(10, 10, 20, 19, 19)); walk.Resolve(c, "combat.start", "");
            c.Combat!.Cells = []; (P(c).X, P(c).Y) = (1, 2); (E(c).X, E(c).Y) = (foeX, foeY);
            var way = Adventure.Choices(c).Concat(StandardCombatEngine.FarMoves(c)).Single(a => a.Kind == "combat.move" && a.Target == to);
            Check.Equal((Math.Abs(int.Parse(to[..1]) - 1) * 5, true), (way.Feet, way.Risks is null));
            Check.Equal(0, CombatGeometry.Cover(c.Combat, P(c), new() { Id = "far", Team = "enemy", X = 6, Y = foeY }));
            walk.Resolve(c, "combat.move", to);
            Check.Equal((x, 2, left, false), (P(c).X, P(c).Y, P(c).MovementRemaining, StandardCombatEngine.Lurks(E(c))));
            Check.True(!Adventure.Choices(c).Any(a => a.Kind == "combat.move" && a.Target == $"{foeX},{foeY}"), "seen, its space is taken");
        }
        c = Ambush();
        new CombatEngine(new SequenceDice(10, 10, 1)).Resolve(c, "combat.start", "");
        Check.Equal(10, P(c).InitiativeRoll);
        // Foes who lie in wait are never the ones taken unawares, whatever a player claims and the host passes on.
        c = Ambush(); (c.CombatAgentSessions ??= []).Add(new() { Id = "s", SceneId = c.SceneId, EncounterId = foe.Id, ParentActorId = c.ActingActorId, ParentRunId = "", ParentIntentId = "",
            ParentCredentialHash = "", Profile = null!, ToolContractVersion = 0, StartedVersion = c.Version, Members = [c.ActingActorId], Handoff = new("", "", [], Unseen: true, Surprised: [foe.Enemies[0].Id]) });
        new CombatEngine(new SequenceDice(10, 10, 1)).Resolve(c, "combat.start", "");
        Check.Equal(10, E(c).InitiativeRoll); Check.True(c.Combat!.Log.All(l => !l.Text.Contains("毫无防备")));
        log = string.Join("\n", c.Combat!.Log.Select(l => l.Text));
        Check.True(log.Contains("发觉了藏着的" + c.Combat!.Units.First(u => u.Team == "enemy").Name) && !log.Contains("惊讶"), log);
        // A search here counts by its total against how well they hid; one that only passed what the host asked of it guards nobody.
        GameEvent Seen(int at, string actor, bool spotted, int total = 25) => new(Guid.NewGuid().ToString(), at, "check", "", "", "engine", DateTimeOffset.UtcNow,
            spotted ? new("resolved", "check", "", new("wisdom", "Perception", [18], 18, total - 18, total, 15, true, "normal"), []) : null, actor);
        c = Ambush(); c.Events.Add(Seen(1, "player", true)); new CombatEngine(new SequenceDice(10, 10, 20)).Resolve(c, "combat.start", "");
        Check.True(P(c).InitiativeRoll == 10 && !StandardCombatEngine.Lurks(E(c)));
        c = Ambush(); c.Events.Add(Seen(1, "player", true, 18)); new CombatEngine(new SequenceDice(10, 10, 20, 15, 3)).Resolve(c, "combat.start", "");
        Check.Equal(3, P(c).InitiativeRoll);
        // A check that looked for those in hiding finds them all, however well the dice then say they hide; once told to the table everybody knows.
        foreach (bool told in new[] { false, true })
        {
            c = Ambush(); c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = PlayResources.Ensure(CharacterEngine.Create("Bram", CharacterEngine.Fighter)) });
            var found = Seen(1, "player", true, 16).Resolution! with { IntentId = "look" };
            c.PendingRolls.Add(new() { Id = "r", ActorId = "player", IntentId = "look", Label = "", Description = "", Status = "resolved", Result = found,
                SceneCheck = new(c.SceneId, "wisdom", "Perception", 16, "normal", c.SceneId, "", Finds: foe.Id) });
            c.Events.Add(Seen(1, "player", false) with { Resolution = found });
            if (told) c.SharedStories = [new(1, 1, "player", "Arden", "左边两只。", DateTimeOffset.UtcNow, new("event", "e", 1, ""))];
            new CombatEngine(new SequenceDice(2, 10, 1, 20, 15, 14)).Resolve(c, "combat.start", "");
            Check.Equal((false, !told), (StandardCombatEngine.LurksFrom(E(c), "player"), StandardCombatEngine.LurksFrom(E(c), "friend0")));
        }
        // What one of them noticed is that one's: a teammate who did not has no such foe on the page, among the targets or in the records,
        // is caught unawares and struck unseen, until whoever noticed it has a turn and points it out.
        c = Ambush(); c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = PlayResources.Ensure(CharacterEngine.Create("Bram", CharacterEngine.Fighter)) });
        c.Events.Add(Seen(1, "player", true)); var pair = new CombatEngine(new SequenceDice(2, 10, 1, 20, 15, 14)); pair.Resolve(c, "combat.start", "");
        (CombatState Page, bool Aimed) As(string seat) { c.ActingActorId = seat; var page = CombatVisibility.Project(c)!; bool aimed = Adventure.Choices(c).Any(a => a.Target == "guardian"); c.ActingActorId = "player"; return (page, aimed); }
        // The host's seat is the one that noticed here, and a host reads everything: who sees what is asked of the engine as well.
        Check.True(StandardCombatEngine.LurksFrom(E(c), "friend0") && !StandardCombatEngine.LurksFrom(E(c), "player") && c.Combat!.ActiveActorId == "friend0", c.Combat!.ActiveActorId);
        StandardCombatEngine.ValidateState(c); var back = JsonSerializer.Deserialize<Campaign>(JsonSerializer.Serialize(c, JsonFiles.Options), JsonFiles.Options)!; Check.Equal("player", StandardCombatEngine.FoundBy(E(back)).Single());
        var unaware = As("friend0"); Check.True(unaware.Page.Units.All(u => u.Team == "party") && !unaware.Aimed && unaware.Page.Log.All(l => l.ActorId != "guardian" && !l.Text.Contains(E(c).Name)), string.Join("\n", unaware.Page.Log.Select(l => l.Text)));
        Check.True(CombatVisibility.Project(c, publicOnly: true)!.Units.All(u => u.Team == "party")); Check.True(c.Combat.Log.Single(l => l.Kind == "stealth").Audience!.SequenceEqual(["player"]));
        c.ActingActorId = "friend0"; pair.Resolve(c, "combat.end_turn", ""); c.ActingActorId = "player";
        Check.True(c.Combat.ActiveActorId == "player" && !StandardCombatEngine.Lurks(E(c)) && As("friend0").Page.Units.Any(u => u.Id == "guardian"), c.Combat.ActiveActorId);
        // None of a foe's numbers on a player's page: not its death saves, nor the full text of a record that has no words for the table.
        E(c).Standard!.DeathFailures = 2; c.Combat.Log.Add(new(++c.Combat.LogSequence, 1, "attack", "player", "攻击 vs AC 17，剩 3 HP", new([12], 12, 5, 17, 17, "normal", true, false, [4], [], [4], 3, 7, false)));
        var bare = As("friend0").Page; Check.True(bare.Log[^1] is { Text: "", Attack: null } && bare.Units.Single(u => u.Id == "guardian").Standard!.DeathFailures == 0);
        // A teammate who spotted it and spoke again before it sprang warned the rest; one who kept still did not, nor one whose search it beat.
        c = Ambush(); c.Events.Add(Seen(1, "ally", true)); c.Events.Add(Seen(2, "ally", false));
        new CombatEngine(new SequenceDice(10, 10, 20)).Resolve(c, "combat.start", "");
        Check.Equal(10, P(c).InitiativeRoll);
        Check.True(string.Join("\n", c.Combat!.Log.Select(l => l.Text)).Contains("已得到队友示警"));
        c = Ambush(); c.Events.Add(Seen(1, "ally", true));
        new CombatEngine(new SequenceDice(10, 10, 20, 15, 3)).Resolve(c, "combat.start", "");
        Check.Equal(3, P(c).InitiativeRoll);
        c = Ambush(); c.Events.Add(Seen(1, "ally", true, 18)); c.Events.Add(Seen(2, "ally", false));
        new CombatEngine(new SequenceDice(10, 10, 20, 15, 3)).Resolve(c, "combat.start", "");
        Check.Equal(3, P(c).InitiativeRoll);
        // Those the party has stood and talked with lie in no ambush: no Stealth is rolled, nobody is caught unawares.
        c = Ambush();
        c.CombatAgentSessions = [new() { Id = Guid.NewGuid().ToString(), SceneId = c.SceneId, EncounterId = foe.Id, ParentActorId = "player", ParentRunId = Guid.NewGuid().ToString(), ParentIntentId = Guid.NewGuid().ToString(),
            ParentCredentialHash = new('0', 64), Profile = new(HarnessTests.Preset, "", []), ToolContractVersion = 1, StartedVersion = 1, Members = ["player"], Handoff = new("我拔刀", "开战", [], Met: true) }];
        new CombatEngine(new SequenceDice(10, 10)).Resolve(c, "combat.start", "");
        Check.Equal(10, P(c).InitiativeRoll); Check.True(!string.Join("\n", c.Combat!.Log.Select(l => l.Text)).Contains("隐匿"));
        return Task.CompletedTask;
    }
    // A low thing at the corner between two foes is cover, not a wall: a blade goes past it. Rock is a wall.
    public static Task BladesReachPastLowCover()
    {
        CombatState With(string terrain) => new() { Units = [new() { Id = "a", Team = "party", X = 0, Y = 0 }, new() { Id = "z", Team = "enemy", X = 1, Y = 1 }], Cells = [new(1, 0, terrain)] };
        foreach (var (terrain, reached, cover) in new[] { ("half-cover", true, 2), ("blocked", false, 99) })
        {
            var b = With(terrain); Check.Equal(cover, CombatGeometry.Cover(b, b.Units[0], b.Units[1]));
            Check.Equal(reached, CombatGeometry.Reach(b, b.Units[0], b.Units[1]));
        }
        return Task.CompletedTask;
    }
    // No battle map yet: the fight has open ground as large as the maps that are drawn, and the sides stand as far apart as there.
    public static Task OpenGroundWithoutAMap()
    {
        var c = Campaign(); c.OpenField = true; var laid = ContentRuntime.AvailableEncounter(c)!.Enemies[0];
        new CombatEngine(new SequenceDice(10, 10)).Resolve(c, "combat.start", "");
        Check.Equal((18, 12), (c.Combat!.Width, c.Combat.Height)); Check.True(c.Combat.Units.All(u => CombatGeometry.Inside(c.Combat, u.X, u.Y)));
        Check.Equal((BoardCombat.OpenX(laid.X), BoardCombat.OpenY(laid.Y)), (E(c).X, E(c).Y));
        Check.True(BoardCombat.OpenX(6) < BoardCombat.OpenWidth && BoardCombat.OpenY(4) < BoardCombat.OpenHeight); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // Drawing a weapon puts it in the hand, not in the other set's slot; what was held stays ready beside it.
    public static Task DrawnWeaponIsInHand()
    {
        var ch = Campaign().Character.Required();
        ch = EquipmentLoadout.Commit(ch with { Inventory = [.. ch.Inventory.Where(i => i.Id is not ("shortbow" or "shortsword")), new("shortsword", "Shortsword", 1, true), new("shortbow", "Shortbow", 1, false)] }, new("shortsword", "", "", "", "melee", "one"));
        var drawn = EquipmentLoadout.Draw(ch, "shortbow");
        Check.True(EquipmentLoadout.Held(drawn) is [{ Slot: "ranged-main", Item.Id: "shortbow" }]); Check.Equal("shortsword", EquipmentLoadout.Read(drawn).MeleeMainHandId);
        Check.Equal("shortbow", drawn.PlayState!.ActiveWeaponId); Check.True(EquipmentLoadout.Held(EquipmentLoadout.Draw(drawn, "shortsword")) is [{ Item.Id: "shortsword" }]);
        return Task.CompletedTask;
    }
    // The party springs it: having crept up unseen, its Stealth meets each enemy's passive Perception, and an
    // enemy who noticed nothing rolls Initiative twice, low. Words with someone since give the party away.
    public static Task CreptUpPartySurprisesEnemies()
    {
        GameEvent Rolled(int at, string skill, int total, bool success) => new(Guid.NewGuid().ToString(), at, "check", "", "", "engine", DateTimeOffset.UtcNow,
            new("resolved", "check", "", new(skill == "Stealth" ? "dexterity" : "charisma", skill, [total], total, 0, total, 10, success, "normal"), []), "player");
        var c = Campaign(); c.Events.Add(Rolled(1, "Stealth", 27, true));
        // Initiative 10 and 10 as the units are made, then the surprised enemy's reroll 15 and 3.
        new CombatEngine(new SequenceDice(10, 10, 15, 3)).Resolve(c, "combat.start", "");
        Check.Equal(3, E(c).InitiativeRoll); Check.Equal(10, P(c).InitiativeRoll);
        var log = string.Join("\n", c.Combat!.Log.Select(l => l.Text));
        Check.True(log.Contains("（先前潜行）") && log.Contains("没有察觉来袭") && log.Contains("惊讶：先攻劣势"), log);

        c = Campaign(); c.Events.Add(Rolled(1, "Stealth", 27, true)); c.Events.Add(Rolled(2, "Persuasion", 15, true));
        new CombatEngine(new SequenceDice(10, 10)).Resolve(c, "combat.start", "");
        Check.Equal(10, E(c).InitiativeRoll);
        c = Campaign(); c.Events.Add(Rolled(1, "Stealth", 4, false));
        new CombatEngine(new SequenceDice(10, 10)).Resolve(c, "combat.start", "");
        Check.Equal(10, E(c).InitiativeRoll);
        // Nobody rolled, but the host says they were not noticed: Stealth is rolled now, 20 against the guardian's senses.
        c = Campaign(); (c.CombatAgentSessions ??= []).Add(new() { Id = "s", SceneId = c.SceneId, EncounterId = ContentRuntime.AvailableEncounter(c)!.Id, ParentActorId = c.ActingActorId, ParentRunId = "", ParentIntentId = "",
            ParentCredentialHash = "", Profile = null!, ToolContractVersion = 0, StartedVersion = c.Version, Members = [c.ActingActorId], Handoff = new("", "", [], Unseen: true) });
        new CombatEngine(new SequenceDice(10, 10, 20, 18, 15, 3)).Resolve(c, "combat.start", "");
        log = string.Join("\n", c.Combat!.Log.Select(l => l.Text)); Check.True(log.Contains("隐匿 d20 [20,18]") && log.Contains("没有察觉来袭"), log); Check.Equal(3, E(c).InitiativeRoll);
        // A sleeper hears worse, sleeps on into the fight until hurt or its own turn comes; a foe faced before can be crept up on too.
        string sleeper = E(c).Name, foe = ContentRuntime.AvailableEncounter(Campaign())!.Enemies[0].Id; c = Campaign(); c.AttemptedEncounters.Add(ContentRuntime.AvailableEncounter(c)!.Id);
        (c.CombatAgentSessions ??= []).Add(new() { Id = "s", SceneId = c.SceneId, EncounterId = ContentRuntime.AvailableEncounter(c)!.Id, ParentActorId = c.ActingActorId, ParentRunId = "", ParentIntentId = "",
            ParentCredentialHash = "", Profile = null!, ToolContractVersion = 0, StartedVersion = c.Version, Members = [c.ActingActorId], Handoff = new("", "", [], Unseen: true, Asleep: [foe]) });
        new CombatEngine(new SequenceDice(10, 10, 20, 18, 15, 3)).Resolve(c, "combat.start", "");
        log = string.Join("\n", c.Combat!.Log.Select(l => l.Text)); Check.True(log.Contains("睡梦中") && log.Contains("没有醒，遭到突袭"), log);
        Check.True(E(c).Standard!.Conditions!.Contains("Unconscious") && E(c).Standard!.Conditions!.Contains("Prone"));
        E(c).X = 5; // out of reach: the host may walk up to a sleeper as to any foe
        var ways = ActionUnderstanding.Candidates(c, true, "", true, true, true, includeRecording: false, includeWeaponSelection: true, includeLoadout: true, includeWearables: true).Select(o => o.Label).ToArray();
        Check.True(ways.Any(w => w == "移动到" + sleeper + "身旁") && ways.Any(w => w.StartsWith("移动至")), string.Join(" | ", ways));
        new CombatEngine(new SequenceDice(10, 10, 10, 10, 10, 10)).Resolve(c, "combat.end_turn", "");
        log = string.Join("\n", c.Combat!.Log.Select(l => l.Text)); Check.True(log.Contains("被打斗声惊醒") && !E(c).Standard!.Conditions!.Contains("Unconscious"), log);
        Check.True(!E(c).Standard!.Conditions!.Contains("Prone") && !log.Contains("疾走"), log); // awake, it is up and has its whole Speed
        // Taken unawares outright, as the adventure says: Surprised without anybody's Stealth, and drunk for the whole fight.
        c = Campaign(); (c.CombatAgentSessions ??= []).Add(new() { Id = "s", SceneId = c.SceneId, EncounterId = ContentRuntime.AvailableEncounter(c)!.Id, ParentActorId = c.ActingActorId, ParentRunId = "", ParentIntentId = "",
            ParentCredentialHash = "", Profile = null!, ToolContractVersion = 0, StartedVersion = c.Version, Members = [c.ActingActorId],
            Handoff = new("", "", [], Unseen: true, Surprised: [foe], Afflicted: [new(foe, "Poisoned", "喝得烂醉")]) });
        new CombatEngine(new SequenceDice(10, 10, 15, 3)).Resolve(c, "combat.start", "");
        log = string.Join("\n", c.Combat!.Log.Select(l => l.Text)); Check.True(log.Contains("毫无防备，遭到突袭") && log.Contains("喝得烂醉") && !log.Contains("隐匿"), log);
        Check.Equal(3, E(c).InitiativeRoll); Check.True(E(c).Standard!.Conditions!.SequenceEqual(["Poisoned"]));
        new CombatEngine(new SequenceDice(10, 10, 10, 10, 10, 10)).Resolve(c, "combat.end_turn", "");
        Check.True(E(c).Standard!.Conditions!.Contains("Poisoned"));
        // One of the party was heard: a teammate who rolled the same check after them does not hide it.
        c = Campaign(); c.Events.Add(Rolled(1, "Stealth", 4, false)); c.Events.Add(Rolled(2, "Stealth", 27, true) with { ActorId = "friend0" });
        new CombatEngine(new SequenceDice(10, 10)).Resolve(c, "combat.start", "");
        Check.Equal(10, E(c).InitiativeRoll);
        return Task.CompletedTask;
    }
    // A member away from the table on their turn does not hold the fight: a teammate here has the engine act for
    // them: a plain attack with the weapon in hand, or Dodge when hurt past half. Back at the table, the choice is gone.
    public static Task AbsentMemberIsCoveredByATeammate()
    {
        var c = Campaign();
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = CharacterEngine.Create("Bram", CharacterEngine.Fighter) });
        // Initiative: the player 1, Bram 20, the guardian 2; then the guardian's misses.
        var engine = new CombatEngine(new SequenceDice(1, 20, 2, 1, 1, 1, 1, 1, 1, 1, 1));
        engine.Resolve(c, "combat.start", "");
        Check.Equal("friend0", c.Combat!.ActiveActorId);
        SeatPresence.Saw(c.Id, "friend0");
        Check.True(!Has(c, "combat.cover", "friend0"), "a member at the table plays their own turn");
        // Unless the host moves the table on past them.
        c.SkippedBy = "主持"; Check.True(Has(c, "combat.cover", "friend0")); c.SkippedBy = null;
        SeatPresence.Clock = new ShiftedClock(SeatPresence.Window + TimeSpan.FromSeconds(1));
        try
        {
            Check.True(Has(c, "combat.cover", "friend0"));
            // What they had asked to roll before leaving goes with the cover, so nothing stale waits for them.
            c.PendingRolls.Add(new() { Id = "left", ActorId = "friend0", Label = "x", Description = "x", Action = new("r", c.Version, "combat.dodge", "") });
            engine.Resolve(c, "combat.cover", "friend0");
            Check.Equal("cancelled", c.PendingRolls.Single(r => r.Id == "left").Status);
            var bram = c.Combat!.Units.Single(u => u.Id == "friend0");
            Check.True(!bram.Dodging && c.Combat.ActiveActorId != "friend0");
            Check.True(c.Combat.Log.Any(l => l.Text.Contains("不在桌前")) && c.Combat.Log.Any(l => l.ActorId == "friend0" && l.Attack is not null));
            while (c.Combat.ActiveActorId == "player") engine.Resolve(c, "combat.end_turn", "");
            Check.Equal("friend0", c.Combat.ActiveActorId); bram.HitPoints = bram.MaxHitPoints / 2; int struck = c.Combat.Log.Count(l => l.ActorId == "friend0" && l.Attack is not null);
            engine.Resolve(c, "combat.cover", "friend0");
            Check.True(bram.Dodging && c.Combat.Log.Count(l => l.ActorId == "friend0" && l.Attack is not null) == struck);
            // Unhurt with empty hands: the best weapon carried is drawn and used.
            while (c.Combat.ActiveActorId == "player") engine.Resolve(c, "combat.end_turn", "");
            bram.HitPoints = bram.MaxHitPoints; var ch = PartyEngine.CharacterFor(c, "friend0"); string best = EquipmentLoadout.Read(ch).MeleeMainHandId;
            PartyEngine.SetCharacter(c, "friend0", EquipmentLoadout.Commit(ch with { HitPoints = ch.MaxHitPoints }, new CharacterLoadout()));
            engine.Resolve(c, "combat.cover", "friend0");
            Check.Equal(best, EquipmentLoadout.Read(PartyEngine.CharacterFor(c, "friend0")).MeleeMainHandId);
            Check.Equal(struck + 1, c.Combat.Log.Count(l => l.ActorId == "friend0" && l.Attack is not null));
            // One of the party bleeding out is seen to before any foe.
            c = Campaign();
            c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = CharacterEngine.Create("Bram", CharacterEngine.Fighter) });
            engine = new CombatEngine(new SequenceDice(1, 20, 2, 20, 1, 1, 1, 1, 1, 1, 1, 1));
            engine.Resolve(c, "combat.start", ""); Check.Equal("friend0", c.Combat!.ActiveActorId);
            c.Character = c.Character.Required() with { HitPoints = 0, Conditions = ["Unconscious", "Prone"] };
            var fallen = c.Combat.Units.Single(u => u.Id == "player"); fallen.HitPoints = 0; fallen.Standard!.Conditions = ["Unconscious", "Prone"]; fallen.Standard.ZeroHitPointUnconscious = true;
            engine.Resolve(c, "combat.cover", "friend0");
            Check.True(c.Combat.Log.Any(l => l.ActorId == "friend0" && l.Kind == "stabilize" && l.Check!.Success) && !c.Combat.Log.Any(l => l.ActorId == "friend0" && l.Attack is not null));
        }
        finally { SeatPresence.Clock = TimeProvider.System; }
        return Task.CompletedTask;
    }
    private sealed class ShiftedClock(TimeSpan ahead) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + ahead;
    }
    public static Task ReactionPausesBeforeMovement()
    {
        var c = Campaign("withdraw"); var dice = new SequenceDice(20, 1, 1); var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", ""); engine.Resolve(c, "combat.end_turn", "");
        Check.Equal("opportunity", c.Combat!.Standard!.Wait!.Kind); Check.Equal("player", c.Combat.Standard.Wait.ActorId);
        Check.Equal(2, E(c).X); Check.Equal(1, E(c).Y); Check.Equal(2, dice.Count);
        Check.True(P(c).ReactionAvailable && Has(c, "combat.react", "attack"));
        StandardCombatEngine.ValidateState(c);
        string json = JsonSerializer.Serialize(c, JsonFiles.Options);
        var reopened = JsonSerializer.Deserialize<Campaign>(json, JsonFiles.Options)!;
        StandardCombatEngine.ValidateState(reopened);
        engine.Resolve(reopened, "combat.react", "attack");
        Check.Equal(3, dice.Count); Check.Equal(47, E(reopened).HitPoints); Check.True(!P(reopened).ReactionAvailable);
        Check.Equal("victory", reopened.Combat!.Status); Check.True(E(reopened).Withdrawn);
        Check.Equal(1, reopened.Combat.Log.Count(e => e.Kind == "opportunity_attack"));
        Check.Throws<GameException>(() => engine.Resolve(reopened, "combat.react", "attack"));
        Check.Equal(3, dice.Count); StandardCombatEngine.ValidateState(reopened);
        var pass = JsonSerializer.Deserialize<Campaign>(json, JsonFiles.Options)!;
        engine.Resolve(pass, "combat.react", "pass");
        Check.Equal(3, dice.Count); Check.True(P(pass).ReactionAvailable); Check.Equal(50, E(pass).HitPoints);
        var blinded = Campaign("withdraw"); blinded.Character = blinded.Character.Required() with { Conditions = ["Blinded"] };
        new CombatEngine(new SequenceDice(20, 1)).Resolve(blinded, "combat.start", "");
        new CombatEngine(new SequenceDice()).Resolve(blinded, "combat.end_turn", "");
        Check.True(blinded.Combat!.Standard!.Wait is null && !blinded.Combat.Log.Any(e => e.Kind == "reaction_wait"));
        // Corrupt private continuation cannot execute a second attack or move on read.
        var corrupt = JsonSerializer.Deserialize<Campaign>(json, JsonFiles.Options)!;
        corrupt.StandardCombatFlow!.Steps[0].ActorId = "missing";
        Check.Throws<GameException>(() => StandardCombatEngine.ValidateState(corrupt));
        return Task.CompletedTask;
    }
    public static Task PickUpHonorsHandsAndTraining()
    {
        var c = Campaign(); var engine = new CombatEngine(new SequenceDice(20, 1)); engine.Resolve(c, "combat.start", "");
        c.Character = c.Character.Required() with { Inventory = c.Character.Required().Inventory.Concat([new Item("shield", "Shield", 1, false), new Item("dagger", "Dagger", 1, false)]).ToArray() };
        P(c).Standard!.DroppedItems = [new("shield", 1, 2), new("dagger", 1, 2)];
        Check.True(!Has(c, "combat.pick_up", "shield") && !Has(c, "combat.pick_up", "dagger"));
        string before = JsonSerializer.Serialize(c);
        Check.Throws<GameException>(() => engine.Resolve(c, "combat.pick_up", "shield")); Check.Equal(before, JsonSerializer.Serialize(c));
        c.Character = c.Character with { Inventory = c.Character.Inventory.Select(i => i with { Equipped = false }).ToArray() };
        Check.True(Has(c, "combat.pick_up", "shield") && Has(c, "combat.pick_up", "dagger"));
        engine.Resolve(c, "combat.pick_up", "shield"); P(c).ActionAvailable = true;
        P(c).Standard!.DroppedItems = [new("greatsword", 1, 2), new("dagger", 1, 2)];
        Check.True(!Has(c, "combat.pick_up", "greatsword") && Has(c, "combat.pick_up", "dagger"));
        var wizard = Campaign(); wizard.Character = CharacterEngine.Create("Wizard", CharacterEngine.Wizard);
        wizard.Character = wizard.Character with { Inventory = [new("shield", "Shield", 1, false)] };
        new CombatEngine(new SequenceDice(20, 1)).Resolve(wizard, "combat.start", ""); P(wizard).Standard!.DroppedItems = [new("shield", 1, 2)];
        Check.True(!Has(wizard, "combat.pick_up", "shield"));
        return Task.CompletedTask;
    }
    // An enemy gives up as its adventure says: at or below its threshold as its turn begins it lays down arms, takes
    // no turn and settles what giving up settles; with no hostile one left the fight is won. The host may also call a
    // surrender between decisions, with a reason, once.
    public static Task SurrenderAtThresholdAndOnTheHostsCall()
    {
        var c = Campaign();
        c.Adventure = c.Adventure! with { Scenes = c.Adventure.Scenes.Select(s => s.Id != "causeway" ? s : s with { Encounter = s.Encounter! with
            { Enemies = [s.Encounter.Enemies[0] with { Yield = new(10, [new("fact", "guardian-captive")]) }] } }).ToArray() };
        ContentValidator.Validate(c.Adventure);
        var engine = new CombatEngine(new SequenceDice(20, 1));
        engine.Resolve(c, "combat.start", "");
        E(c).HitPoints = 10;
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(E(c).Standard!.Yielded); Check.Equal("victory", c.Combat!.Status);
        Check.True(c.Facts.Contains("guardian-captive")); Check.True(c.Combat.Log.Any(e => e.Kind == "yield"));
        Check.True(!c.Combat.Log.Any(e => e.Attack is not null && e.ActorId == "guardian"));
        StandardCombatEngine.ValidateState(c);

        var d = Campaign(); var host = new CombatEngine(new SequenceDice(20, 1));
        host.Resolve(d, "combat.start", "");
        Check.Throws<GameException>(() => host.Yield(d, "guardian", " "));
        Check.Throws<GameException>(() => host.Yield(d, "player", "不是敌人"));
        var yielded = host.Yield(d, "guardian", "被吼声吓住，扔下了武器。");
        Check.Equal("combat.yield", yielded.Kind); Check.Equal("victory", d.Combat!.Status); Check.True(E(d).Standard!.Yielded);
        Check.Throws<GameException>(() => host.Yield(d, "guardian", "再投降一次"));
        StandardCombatEngine.ValidateState(d);
        return Task.CompletedTask;
    }
    // Sand in the eyes: the host says what it does, the engine rolls the save, takes the action and keeps the condition.
    public static Task AStuntTheHostRulesOn()
    {
        var c = Campaign(); var engine = new CombatEngine(new SequenceDice(20, 1, 1, 20)); engine.Resolve(c, "combat.start", "");
        CombatConditionRequest Sand(string unit = "guardian", string condition = "Blinded", bool present = true, string cause = "一把沙子扬进眼里", string? until = "turn", bool? action = true, int? dc = 12) =>
            new(unit, condition, present, cause, until, action, dc is null ? null : "dexterity", dc);
        Check.Throws<GameException>(() => engine.Condition(c, Sand(unit: "nobody"))); Check.Throws<GameException>(() => engine.Condition(c, Sand(condition: "Dead")));
        Check.Throws<GameException>(() => engine.Condition(c, Sand(dc: 40))); Check.True(P(c).ActionAvailable);
        var done = engine.Condition(c, Sand()); StandardCombatEngine.ValidateState(c);
        Check.True(E(c).Standard!.Conditions.Contains("Blinded") && !P(c).ActionAvailable && done.CombatLog!.Any(e => e.Check is { Success: false }) && done.Summary.Contains("沙子"));
        // The action is gone; what holds until the turn's end goes with it.
        Check.Throws<GameException>(() => engine.Condition(c, Sand(condition: "Deafened")));
        // One that stays is there until the host lifts it.
        engine.Condition(c, Sand(condition: "Restrained", until: "stays", action: null, dc: null, cause: "渔网罩住了全身"));
        engine.Condition(c, Sand(condition: "Restrained", present: false, action: null, dc: null, cause: "扯开了渔网")); Check.True(!E(c).Standard!.Conditions.Contains("Restrained"));
        // A save made: nothing sticks.
        var missed = engine.Condition(c, Sand(condition: "Deafened", action: null)); Check.True(!E(c).Standard!.Conditions.Contains("Deafened") && missed.CombatLog!.Any(e => e.Check is { Success: true }));
        engine.Resolve(c, "combat.end_turn", ""); while (c.Combat!.Standard!.Wait is not null) engine.Resolve(c, "combat.react", "pass");
        Check.True(!E(c).Standard!.Conditions.Contains("Blinded")); StandardCombatEngine.ValidateState(c);
        return Task.CompletedTask;
    }
    // The foes accept the party's surrender: the fight stops where it stands, nobody has won, the encounter stays open,
    // and a fallen member goes on dying outside it, where a teammate can reach them.
    public static Task ATruceEndsTheFightForBothSides()
    {
        var c = Campaign(hp: 1); var engine = new CombatEngine(new SequenceDice(20, 1, 15, 4, 15));
        engine.Resolve(c, "combat.start", "");
        Check.Throws<GameException>(() => engine.Truce(c, " "));
        engine.Resolve(c, "combat.end_turn", ""); Check.Equal("death", c.Combat!.Standard!.Wait!.Kind);
        c.PendingRolls.Add(new() { Id = Guid.NewGuid().ToString(), ActorId = "player", Label = "死亡豁免", Description = "", Version = c.Version, Intent = new("combat.death_save", "") });
        var truce = engine.Truce(c, "守卫收了赎金，放他们走。");
        Check.Equal("combat.truce", truce.Kind); Check.Equal("truce", c.Combat.Status); Check.True(!CombatEngine.InCombat(c)); Check.True(truce.Summary.Contains("双方停手") && !truce.Summary.Contains("收了赎金"));
        Check.True(c.PendingRolls.All(r => r.Status == "cancelled")); StandardCombatEngine.ValidateState(c);
        Check.Equal(0, c.Character.Required().HitPoints); Check.True(!E(c).Standard!.Dead);
        // What fell from their hands is theirs again once nobody fights over it.
        Check.True(c.Character.Required().Inventory.Single(i => i.Id == "greatsword").Equipped && EquipmentLoadout.Held(c.Character.Required()).Single().Item.Id == "greatsword");
        // Nobody of the party is left standing: whoever stopped wants them alive, and they are.
        Check.True(c.Character.Required().Dying is { Stable: true }); Check.True(truce.Summary.Contains("止住血"));
        Check.True(!c.SettledEncounters.Contains(ContentRuntime.AvailableEncounter(c)!.Id)); Check.True(!Has(c, "character.death_save"));
        Check.Throws<GameException>(() => engine.Truce(c, "再停一次"));
        // What was said to end it is the story's: from the first words after the last thing done in the fight.
        GameEvent At(int sequence, string kind, string input, params string[] log) => new("e" + sequence, sequence, kind, "", "", "system", DateTimeOffset.UtcNow,
            new("resolved", kind, "", null, [], CombatLog: log.Length == 0 ? null : [.. log.Select((k, i) => new CombatEntry(i, 1, k, "", ""))]), Origin: new(input, "", kind, "", "", "", "", []));
        GameEvent[] told = [At(4, "intent.request", "我砍过去。", "attack"), At(5, "intent.narrate", "我砍过去。"), At(6, "intent.request", "开个价。"), At(7, "intent.request", "成交。", "truce"), At(8, "intent.narrate", "成交。")];
        Check.Equal(6, CombatFights.Talk(told, 3, 8)); Check.True(CombatFights.Talk(told[..3], 3, 6) is null, "Words alone end nothing"); Check.True(CombatFights.Talk([told[0], At(5, "combat.end_turn", "", "truce")], 3, 5) is null, "Nobody spoke");
        return Task.CompletedTask;
    }
    // A written encounter settled before initiative (the foes give up or are talked down) counts as won: its victory
    // effects apply and the fight is no longer offered. Once a fight is on, surrender is combat_yield's.
    public static Task SettledBeforeInitiative()
    {
        var c = Campaign();
        var encounter = ContentRuntime.AvailableEncounter(c)!;
        Check.Throws<GameException>(() => EncounterSettlement.Settle(c, "elsewhere", "投降"));
        Check.Throws<GameException>(() => EncounterSettlement.Settle(c, encounter.Id, " "));
        var settled = EncounterSettlement.Settle(c, encounter.Id, "守卫被吓住，扔下了武器。");
        Check.Equal("encounter.settled", settled.Kind); Check.True(settled.Summary.Contains("化解了") && !settled.Summary.Contains("守卫被吓住"));
        Check.True(c.SettledEncounters.Contains(encounter.Id)); Check.True(ContentRuntime.AvailableEncounter(c) is null);
        Check.True(encounter.Victory.Effects.Where(e => e.Op == "fact").All(e => c.Facts.Contains(e.Key)));
        Check.True(!Has(c, "combat.start"));

        var fighting = Campaign(); new CombatEngine(new SequenceDice(20, 1)).Resolve(fighting, "combat.start", "");
        Check.Throws<GameException>(() => EncounterSettlement.Settle(fighting, encounter.Id, "投降"));
        return Task.CompletedTask;
    }
    public static Task LethalDamageDeathAndRecovery()
    {
        // With no one else standing the foe swings at the fallen player between saves (advantage: two d20s); natural 1s miss.
        var c = Campaign(hp: 1); var dice = new SequenceDice(20, 1, 15, 4, 1, 1, 1, 1); var engine = new CombatEngine(dice);
        engine.Resolve(c, "combat.start", ""); engine.Resolve(c, "combat.end_turn", "");
        Check.Equal(0, c.Character.Required().HitPoints); Check.Equal("death", c.Combat!.Standard!.Wait!.Kind); Check.Equal(4, dice.Count);
        Check.True(c.Character.Conditions.Contains("Unconscious") && c.Character.Conditions.Contains("Prone"));
        Check.True(!c.Character.Inventory.Single(i => i.Id == "greatsword").Equipped);
        Check.Equal("active", c.Combat.Status); StandardCombatEngine.ValidateState(c);
        engine.Resolve(c, "combat.death_save", ""); Check.Equal(2, P(c).Standard!.DeathFailures); Check.Equal(2, c.Character.Dying!.Failures);
        Check.Equal("death", c.Combat.Standard!.Wait!.Kind); Check.Equal(3, c.Combat.Round); Check.Equal(7, dice.Count);
        Check.Equal(2, c.Combat.Log.Count(e => e.Attack is not null)); // the blow that felled them and the finishing swing
        engine.Resolve(c, "combat.death_save", ""); Check.Equal("defeated", c.Combat.Status);
        Check.True(P(c).Standard!.Dead && c.Character.Conditions.Contains("Dead"));
        Check.True(!Has(c, "rest.long") && !Has(c, "character.recover_stable")); StandardCombatEngine.ValidateState(c);
        var massive = Campaign(hp: 1, damageBonus: 20); var killer = new CombatEngine(new SequenceDice(20, 1, 15, 4));
        killer.Resolve(massive, "combat.start", ""); killer.Resolve(massive, "combat.end_turn", "");
        Check.True(P(massive).Standard!.Dead); Check.True(massive.Combat!.Standard!.Wait is null);
        var temp = Campaign(hp: 1, temp: 10); var tempEngine = new CombatEngine(new SequenceDice(20, 1, 15, 4));
        tempEngine.Resolve(temp, "combat.start", ""); tempEngine.Resolve(temp, "combat.end_turn", "");
        Check.Equal(1, temp.Character.Required().HitPoints); Check.Equal(5, temp.Character.Required().TemporaryHitPoints);
        Check.True(temp.Combat!.Standard!.Wait is null); StandardCombatEngine.ValidateState(temp);
        var stable = Campaign(hp: 1); var stableDice = new SequenceDice(20, 1, 15, 4, 10, 1, 1, 10, 1, 1, 10, 2); var stableEngine = new CombatEngine(stableDice);
        stableEngine.Resolve(stable, "combat.start", ""); stableEngine.Resolve(stable, "combat.end_turn", "");
        for (int i = 0; i < 3; i++)
        {
            stableEngine.Resolve(stable, "combat.death_save", "");
            if (i != 2) Check.Equal("death", stable.Combat!.Standard!.Wait!.Kind);
        }
        Check.True(P(stable).Standard!.Stable); Check.Equal(0, P(stable).Standard!.DeathSuccesses); Check.Equal("defeated", stable.Combat!.Status);
        long time = stable.ElapsedSeconds;
        Check.True(stable.Character.Required().Dying == new DeathSaves(0, 0, true) && !Has(stable, "character.death_save"));
        new CharacterEngine(stableDice).Resolve(stable, "character.recover_stable", "");
        Check.Equal(time + 7200, stable.ElapsedSeconds); Check.Equal(1, stable.Character.Required().HitPoints);
        Check.True(!stable.Character.Conditions.Contains("Unconscious") && !Has(stable, "rest.recover"));
        Check.True(!stable.Character.Conditions.Contains("Prone") && stable.Character.Inventory.Single(i => i.Id == "greatsword").Equipped);
        Check.True(!Has(stable, "character.recover_stable") && stable.Character.Required().Dying is null); StandardCombatEngine.ValidateState(stable);
        // Foes who beat the party and walk off have not been overcome: nothing is won, and no experience is paid.
        var walked = ContentRuntime.AvailableEncounter(stable)!.Id;
        Check.Throws<GameException>(() => EncounterSettlement.Settle(stable, walked, "他们撇下队伍走了", "left"));
        Check.True(!stable.SettledEncounters.Contains(walked));
        // The fight was lost, not settled: back on their feet, the party can have it again.
        Check.True(Has(stable, "combat.start"));
        // Whoever hosts it is not shown the lost fight's board as this one's, and always has its start to offer.
        CombatAgentSession Host(string? prior) => new()
        {
            Id = Guid.NewGuid().ToString(), SceneId = stable.SceneId, EncounterId = stable.Combat!.DefinitionId, ParentActorId = stable.ActingActorId,
            ParentRunId = "", ParentIntentId = "", ParentCredentialHash = "", Profile = null!, ToolContractVersion = 0, StartedVersion = 1,
            Handoff = new("", "", []), Members = [stable.ActingActorId], PriorBattleId = prior
        };
        Check.True(HarnessCombatContext.Current(stable, Host(stable.Combat!.Id)) is null && HarnessCombatContext.Current(stable, Host(null)) is not null);
        var start = ActionUnderstanding.Candidates(stable).Single(x => x.Action?.Kind == "combat.start");
        var spells = Enumerable.Range(0, 60).Select(i => new ActionCandidate("spell-" + i, "神圣之光击中他 " + i, "effect", start.Details));
        Check.True(IntentContexts.SelectCandidates([.. spells, start], "祈求神圣之光击中他").Contains(start));
        // One spell in dozens of forms, and gear, wait for words that touch them; a healing spell is always in reach.
        var guidance = new[] { "铁锋", "岚音" }.SelectMany(who => new[] { "体操", "隐匿", "察觉", "游说", "洞悉" }.Select(skill => new ActionCandidate(who + skill, "神导术 / " + who + " · " + skill + "（牧师）", "effect", start.Details) { Form = new("神导术 / " + who + "（牧师）", skill, "所选技能检定加1d4") })).ToArray();
        var heal = new ActionCandidate("heal", "疗伤术 / 铁锋", "effect", start.Details); var wear = new ActionCandidate("wear", "近战主手 → 连枷", "equipment", start.Details);
        ActionCandidate[] Offered(string words, bool every = false) => IntentContexts.SelectCandidates([.. guidance, wear, heal], words, every);
        Check.True(Offered("我问铁锋怎么看").SequenceEqual([heal])); Check.Equal(12, Offered("我问铁锋怎么看", every: true).Length);
        // The skill is the caster's to pick: every one of them stays open, on one line for each who could be blessed.
        Check.True(Offered("给铁锋来个神导术").Length == 11 && Offered("帮他留神，隐匿过去").Count(o => o.Category == "effect") == 11);
        var lines = IntentContexts.Build(stable, "给铁锋来个神导术", [], Offered("给铁锋来个神导术")).Candidates.Where(o => o.Choices is not null).ToArray();
        Check.True(lines.Length == 2 && lines.All(o => o.Id == "" && o.Choices!.Count == 5 && o.Details.Note.StartsWith("所选技能")) && lines[1].Choices!["察觉"] == "岚音察觉");
        Check.True(Offered("我拔出武器冲过去").SequenceEqual([heal])); Check.True(Offered("换上连枷").Contains(wear));
        var wake = Campaign(hp: 1); var wakeEngine = new CombatEngine(new SequenceDice(20, 1, 15, 4, 20));
        wakeEngine.Resolve(wake, "combat.start", ""); wakeEngine.Resolve(wake, "combat.end_turn", ""); wakeEngine.Resolve(wake, "combat.death_save", "");
        Check.Equal(1, wake.Character.Required().HitPoints); Check.Equal(15, P(wake).MovementRemaining);
        // Awake, it is up at once for half its movement.
        Check.True(!P(wake).Standard!.Conditions.Contains("Prone") && Has(wake, "combat.pick_up", "greatsword"));
        wakeEngine.Resolve(wake, "combat.pick_up", "greatsword");
        Check.Equal(15, P(wake).MovementRemaining); Check.True(wake.Character.Inventory.Single(i => i.Id == "greatsword").Equipped);
        // 2024: picking a weapon up is the one free change of an attack; a shield takes the action.
        Check.True(P(wake).ActionAvailable && P(wake).Standard!.WeaponSwitched); StandardCombatEngine.ValidateState(wake);
        return Task.CompletedTask;
    }
}
