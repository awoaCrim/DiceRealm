using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// What the party keeps outside its packs, the board it writes on, and the count of rounds a standoff has stood still.
internal static class TableStoresTests
{
    private const string Wagon = "supply-wagon";
    private static Campaign Party(params ContentStock[] stocks)
    {
        var c = TestContent.Campaign("harbor");
        c.Adventure = c.Adventure! with { Stocks = stocks }; c.VisitedScenes.Add("causeway");
        c.Character = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("fighter", "dwarf", "farmer")));
        c.PartyMembers.Add(new() { Id = "guest", TokenHash = "fixture", Character = PlayResources.Ensure(CharacterEngine.Create("Lyra", CharacterEngine.Wizard)) });
        return c;
    }
    private static ContentStock Cart(bool follows = true) => new(Wagon, "刚铎的货车", ["harbor"], new(), [new("shovel", 3, "把", "", ""), new("", 11, "袋", "面粉", "sack")], "wagon", follows);
    private static int Left(Campaign c, string name) => StorySupplies.Current(c).Where(s => s.Name == name || s.ItemId == name).Sum(s => s.Remaining);
    private static void Refused(string code, Action act)
    {
        try { act(); } catch (GameException error) { Check.Equal(code, error.Code); return; }
        Check.True(false, "expected " + code);
    }
    private static PartyHandRequest Hand(string operation, string? item = null, int quantity = 1, string? to = null, string? from = null, bool on = true) => new(Guid.NewGuid().ToString(), operation, item, quantity, 0, to, from, on);

    public static Task GoesAlongOrStays()
    {
        var c = Party(Cart());
        Check.Equal(3, Left(c, "shovel")); c.SceneId = "causeway"; Check.Equal(3, Left(c, "shovel"));
        // Left on the road it stays there with all that lies in it.
        var left = PartyHand.Settle(c, Hand("carry", to: Wagon, on: false)); Check.True(left.Summary.Contains("留在了这里"), left.Summary);
        c.SceneId = "harbor"; Check.Equal(0, Left(c, "shovel")); Check.True(StoryStores.View(c)!.Single() is { Here: false, WithParty: false });
        Refused("party_hand_refused", () => PartyHand.Settle(c, Hand("fetch", "stock:" + Wagon + ":shovel", from: Wagon)));
        c.SceneId = "causeway"; StoryStores.Set(c, new("赶上车继续走", Wagon, With: true)); c.SceneId = "harbor"; Check.Equal(3, Left(c, "shovel"));
        // Captors leave the party nothing it had with it.
        StoryStores.LeaveBehind(c); c.SceneId = "causeway"; Check.Equal(0, Left(c, "shovel"));
        // One the adventure only puts somewhere is where it says, and nowhere else.
        c = Party(Cart(follows: false)); Check.Equal(3, Left(c, "shovel")); c.SceneId = "causeway"; Check.Equal(0, Left(c, "shovel"));
        // A camp is where it is.
        StoryStores.Set(c, new("扎营", Name: "林间营地", Kind: "camp", With: false)); string camp = c.Stores!.Single().Id;
        Refused("party_hand_refused", () => PartyHand.Settle(c, Hand("carry", to: camp))); Refused("invalid_party_store", () => StoryStores.Set(c, new("搬走", camp, With: true)));
        return Task.CompletedTask;
    }
    public static Task TakesAndPutsOnce()
    {
        var c = Party(Cart()); string shovel = "stock:" + Wagon + ":shovel", me = c.ActingActorId;
        int Mine(string id) => PartyEngine.CharacterFor(c, me).Inventory.Where(i => i.Id == id).Sum(i => i.Quantity);
        int had = Mine("shovel");
        PartyHand.Settle(c, Hand("fetch", shovel, 2, from: Wagon)); Check.Equal(had + 2, Mine("shovel")); Check.Equal(1, Left(c, "shovel"));
        Refused("party_hand_refused", () => PartyHand.Settle(c, Hand("fetch", shovel, 2, from: Wagon)));
        PartyHand.Settle(c, Hand("fetch", shovel, 1, from: Wagon)); Check.Equal(0, Left(c, "shovel")); Check.True(StoryStores.View(c)!.Single().Items.All(i => i.ItemId != "shovel"));
        // What came out goes back first; more than ever lay there is simply more.
        PartyHand.Settle(c, Hand("stow", "shovel", 3, to: Wagon)); Check.Equal(had, Mine("shovel")); Check.Equal(3, Left(c, "shovel"));
        PartyAwards.Grant(c, new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = me, Text = "" }, new("买来的", 0, [new(me, "rope", "", 3)]));
        int ropes = Mine("rope"); PartyHand.Settle(c, Hand("stow", "rope", 2, to: Wagon)); Check.Equal(2, Left(c, "rope")); Check.Equal(ropes - 2, Mine("rope"));
        // Set down with no store named, a thing lies at their feet and stays there, whatever the wagon that goes along has lent.
        PartyHand.Settle(c, Hand("fetch", shovel, 2, from: Wagon)); PartyAwards.Pay(c, new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = me, Text = "" }, new(me, "搁在路边", Spent: [new("shovel", 1, StorySupplies.Here)]));
        Check.Equal((had + 1, 2), (Mine("shovel"), Left(c, "shovel"))); string scene = c.SceneId; c.SceneId = "causeway"; Check.Equal(1, Left(c, "shovel")); c.SceneId = scene;
        // Taken up again without a word of where from, it is the one lying there.
        PartyAwards.Grant(c, new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = me, Text = "" }, new("捡起来", 0, [new(me, "shovel", "", 1)])); Check.Equal(1, Left(c, "shovel")); Check.Equal(1, StoryStores.View(c)!.Single().Items.Single(i => i.ItemId == "shovel").Quantity);
        PartyHand.Settle(c, Hand("stow", "shovel", 2, to: Wagon));
        // The host's pay tool lays things in it by its id.
        PartyAwards.Pay(c, new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = me, Text = "" }, new(me, "放进货车", Spent: [new("rope", 1, Wagon)])); Check.Equal(3, Left(c, "rope"));
        Refused("party_hand_refused", () => PartyHand.Settle(c, Hand("stow", "gold-piece", 1, to: Wagon)));
        // The host reads it under the name everybody uses, with what is left of it; a thing nobody ever counted has no measure word made up for it.
        var told = StorySupplies.Current(c).Select(HarnessProviderContext.Good).Where(g => g.ContainsKey("store")).ToDictionary(g => (string?)g["itemId"] ?? (string)g["name"]!);
        Check.Equal(("铁锹", "把", Wagon), ((string)told["shovel"]["name"]!, (string)told["shovel"]["unit"]!, (string)told["shovel"]["store"]!)); Check.Equal(3, (int)told["rope"]["remaining"]!);
        Check.True(!told["rope"].ContainsKey("unit") && !told["rope"].ContainsKey("claimed") && StorySupplies.Current(c).Single(s => s.ItemId == "rope").Left == "3");
        return Task.CompletedTask;
    }
    // Goods that only a text tells of are put down whole, once; from there they run out like any other.
    public static Task CountsOutWhatATextDescribes()
    {
        var c = Party(); Check.True(StoryStores.View(c) is null);
        Refused("invalid_party_store", () => StoryStores.Set(c, new("委托书", Name: "货车", Kind: "boat")));
        StoryStores.Set(c, new("委托书写着一车补给", Name: "货车", Kind: "wagon", With: true, Items: [new("", "腌肉", 6, "桶"), new("shovel", "铲子", 2, "把")]));
        string id = c.Stores!.Single().Id; Check.Equal(6, Left(c, "腌肉")); Check.Equal(2, Left(c, "shovel"));
        Refused("invalid_story_items", () => StoryStores.Set(c, new("再点一遍", id, Items: [new("", "腌肉", 6, "桶")]))); Check.Equal(6, Left(c, "腌肉"));
        Refused("invalid_party_store", () => StoryStores.Set(c, new("又一辆", Name: "货车", Kind: "wagon")));
        // It does not go with goods in it that nobody mentioned: they go too, or are unloaded here.
        Refused("invalid_party_store", () => StoryStores.Set(c, new("交了货", id, Gone: true))); Check.Equal(6, Left(c, "腌肉")); var all = c.StorySupplies!.ToList(); var where = c.Stores;
        var handed = StoryStores.Set(c, new("连货一起交了", id, Gone: true, Goods: "gone")); Check.True(handed.Summary.Contains("腌肉 6 桶") && handed.Summary.Contains("没了"), handed.Summary);
        Check.Equal(0, Left(c, "腌肉")); Check.True(StoryStores.View(c) is null && c.StorySupplies!.Count == 0);
        (c.StorySupplies, c.Stores) = (all, where); StoryStores.Set(c, new("车轴断了，货卸在路边", id, Gone: true, Goods: "here")); Check.True(StoryStores.View(c) is null);
        Check.Equal((6, 2, "桶"), (Left(c, "腌肉"), Left(c, "shovel"), StorySupplies.Current(c).Single(s => s.Name == "腌肉").Unit));
        // What is put back or set down is counted as it was, and one that is gone is not said to stand elsewhere.
        c = Party(); StoryStores.Set(c, new("委托书写着一车补给", Name: "货车", Kind: "wagon", With: true, Items: [new("", "腌肉", 6, "桶")])); id = c.Stores!.Single().Id; string me = c.ActingActorId;
        PartyHand.Settle(c, Hand("fetch", StorySupplies.Current(c).Single(s => s.Name == "腌肉").Id, 3, from: id)); string meat = c.ActingCharacter.Inventory.Single(i => i.Name == "腌肉").Id;
        StoryStores.Set(c, new("路边的箱子", Name: "箱子", Kind: "chest")); string chest = c.Stores!.Single(s => s.Name == "箱子").Id; PartyHand.Settle(c, Hand("stow", meat, 1, to: chest));
        PartyAwards.Pay(c, new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = me, Text = "" }, new(me, "放在脚边", Spent: [new(meat, 1, StorySupplies.Here)]));
        Check.Equal("桶,桶,桶", string.Join(",", StorySupplies.Current(c).Where(s => s.Name == "腌肉").Select(s => s.Unit)));
        c.SceneId = "causeway"; string Why(string store) { try { PartyHand.Settle(c, Hand("stow", meat, 1, to: store)); return ""; } catch (GameException error) { return error.Message; } }
        Check.True(Why(chest).Contains("箱子留在了"), Why(chest)); StoryStores.Set(c, new("卖了", id, Gone: true, Goods: "gone")); Check.Equal("货车已经不在了。", Why(id));
        // The adventure's own that nobody has touched is not the page's to give away.
        c = Party(Cart(follows: false)); Check.True(StoryStores.View(c) is null); PartyHand.Settle(c, Hand("fetch", "stock:" + Wagon + ":shovel", from: Wagon)); Check.True(StoryStores.View(c) is not null);
        return Task.CompletedTask;
    }

    private static TableNoteRequest Note(string operation, string? id = null, int revision = 0, string? title = null, string? text = null, bool on = true, string? memory = null, string[]? to = null) =>
        new(Guid.NewGuid().ToString(), operation, id, revision, title, text, on, memory, null, to);
    public static Task BoardIsEverybodys()
    {
        var c = Party(); string host = c.ActingActorId;
        TableNotes.Settle(c, Note("write", title: "攻门", text: "先熄灯")); c.ActingActorId = "guest";
        var note = TableNotes.View(c)!.Single(); Check.True(note is { Kind: "note", Mine: false, Text: "先熄灯" });
        TableNotes.Settle(c, Note("write", note.Id, note.Revision, "攻门", "先熄灯，再撞门"));
        Refused("table_note_refused", () => TableNotes.Settle(c, Note("write", note.Id, note.Revision, "攻门", "旧的一份")));
        Check.Equal("先熄灯，再撞门", TableNotes.View(c)!.Single().Text);
        Refused("forbidden", () => TableNotes.Settle(c, Note("give", title: "信", text: "x")));
        // A letter with nobody ticked goes to nobody, least of all to everybody.
        c.ActingActorId = host; Refused("table_note_refused", () => TableNotes.Settle(c, Note("give", title: "密信", text: "只给你看", to: []))); Check.Equal(1, c.Notes!.Count); c.ActingActorId = "guest";
        // Taken off by a slip, it goes back as it was, whoever does it; once.
        TableNotes.Settle(c, Note("remove", note.Id)); Check.True(TableNotes.View(c) is null); c.ActingActorId = host;
        Check.True(TableNotes.Taken(c)!.Single() is { By: "Lyra", Title: "攻门", Text: "先熄灯，再撞门" }); TableNotes.Settle(c, Note("restore", note.Id));
        Check.True(TableNotes.Taken(c) is null && TableNotes.View(c)!.Single() is { Id: var same, Revision: 2, Text: "先熄灯，再撞门" } && same == note.Id); Refused("table_note_refused", () => TableNotes.Settle(c, Note("restore", note.Id)));
        for (int i = 0; i < 31; i++) { TableNotes.Settle(c, Note("write", title: "n" + i)); TableNotes.Settle(c, Note("remove", c.Notes!.Single(n => n.Title == "n" + i).Id)); }
        Check.True(TableNotes.Taken(c) is { Length: 30 } last && last[0].Title == "n30" && last[^1].Title == "n1"); c.NotesTaken = null; c.ActingActorId = "guest";
        // A letter for one is only that one's until they show it; nobody takes a letter off the board but the host.
        c.ActingActorId = host; TableNotes.Settle(c, Note("give", title: "刚铎的信", text: "别走大路。", to: [host])); TableNotes.Settle(c, Note("give", title: "告示", text: "悬赏。"));
        c.ActingActorId = "guest"; Check.Equal(2, TableNotes.View(c)!.Length); Check.True(TableNotes.View(c)!.All(n => n.Title != "刚铎的信"));
        string secret = c.Notes!.Single(n => n.Title == "刚铎的信").Id, notice = c.Notes!.Single(n => n.Title == "告示").Id;
        Refused("table_note_refused", () => TableNotes.Settle(c, Note("show", secret))); Refused("table_note_refused", () => TableNotes.Settle(c, Note("remove", notice)));
        c.ActingActorId = host; TableNotes.Settle(c, Note("show", secret)); c.ActingActorId = "guest"; Check.True(TableNotes.View(c)!.Any(n => n.Id == secret && n.Private is null));
        // The same letter handed over again is the letter they have.
        c.ActingActorId = host; TableNotes.Give(c, "告示", "悬赏。", null, null); Check.Equal(3, c.Notes!.Count);
        // A pinned record reads as it stands now, and is gone once the record is no longer theirs to read.
        WorldMemories.Apply(c, [new("m1", "clue", "箭羽", "黑色箭羽。", "known", "harbor", 1, 1, 1, host, "harness")]);
        TableNotes.Settle(c, Note("clue", memory: "m1")); TableNotes.Settle(c, Note("clue", memory: "m1")); Check.Equal(4, c.Notes!.Count);
        WorldMemories.Apply(c, [new("m1", "clue", "箭羽", "克拉摩部族的箭羽。", "known", "harbor", 1, 2, 1, host, "harness")]);
        Check.Equal("克拉摩部族的箭羽。", TableNotes.View(c)!.First().Text);
        // Taken down by its pin it can be put back like anything else, and pinned up again it is the same one.
        string first = c.Notes!.Single(n => n.MemoryId == "m1").Id; TableNotes.Settle(c, Note("clue", memory: "m1", on: false)); Check.Equal(3, c.Notes!.Count); Check.Equal(first, TableNotes.Taken(c)![0].Id);
        TableNotes.Settle(c, Note("restore", first)); Check.Equal(4, c.Notes!.Count); TableNotes.Settle(c, Note("clue", memory: "m1", on: false));
        TableNotes.Settle(c, Note("clue", memory: "m1")); Check.Equal(first, c.Notes!.Single(n => n.MemoryId == "m1").Id); Check.True(TableNotes.Taken(c) is null);
        TableNotes.Settle(c, Note("clue", memory: "m1", on: false)); c.NotesTaken = null;
        // What the host took back is the host's to give again; a record pinned up anew is not there twice.
        TableNotes.Settle(c, Note("remove", notice)); c.ActingActorId = "guest"; Check.True(TableNotes.Taken(c) is null); Refused("table_note_refused", () => TableNotes.Settle(c, Note("restore", notice)));
        c.ActingActorId = host; TableNotes.Settle(c, Note("restore", notice)); Check.Equal(3, c.Notes!.Count);
        TableNotes.Settle(c, Note("clue", memory: "m1")); string pinned = c.Notes!.Single(n => n.MemoryId == "m1").Id; TableNotes.Settle(c, Note("remove", pinned)); TableNotes.Settle(c, Note("clue", memory: "m1"));
        Refused("table_note_refused", () => TableNotes.Settle(c, Note("restore", pinned))); Check.Equal(1, c.Notes!.Count(n => n.MemoryId == "m1"));
        return Task.CompletedTask;
    }
    public static Task StandoffIsMovedOn()
    {
        var c = Party(); c.Adventure = c.Adventure! with { Scenes = [.. c.Adventure.Scenes.Select(s => s with { SafeRest = false, Patience = null })] };
        void Say(string? said, bool settled = false) => ScenePressure.Note(c, said, settled);
        for (int round = 1; round < 3; round++) { Say("held"); Check.True(ScenePressure.Due(c) is null); }
        Say("held"); Check.Equal(3, ScenePressure.Due(c)); Say("moved", true); Check.True(ScenePressure.Due(c) is null && c.Pressure is null);
        // A host that repeats itself and says every time that it moves on is counted all the same: nothing came of any of it.
        Say("moved"); Say("moved"); Check.True(ScenePressure.Due(c) is null); Say("moved"); Check.Equal(3, ScenePressure.Due(c)); Say("moved"); Check.Equal(4, ScenePressure.Due(c));
        // Left out, however often, it is forgotten and no answer. Called over with nothing to show for it, it is over the second time.
        for (int i = 0; i < 4; i++) Say(null); Check.Equal(4, ScenePressure.Due(c)); Say("held"); Check.Equal(5, ScenePressure.Due(c));
        Say("over"); Check.Equal(5, ScenePressure.Due(c)); Say("held"); Say("over"); Check.Equal(6, ScenePressure.Due(c)); Say("over"); Check.True(c.Pressure is null);
        Say("held"); Say(null, true); Check.True(c.Pressure is null); Say("held"); Say("over", true); Check.True(c.Pressure is null); Say("over"); Check.True(c.Pressure is null);
        PendingIntent Did(params (string Kind, string Status)[] steps) => new() { Id = "i", ActorId = "a", Text = "", HarnessSteps = [.. steps.Select((s, i) => new HarnessActionStep(i, new(s.Status, s.Kind, "", null, []), null))] };
        Check.True(ScenePressure.Settled(Did(("check.resolve", "resolved"))) && !ScenePressure.Settled(Did()) && !ScenePressure.Settled(Did(("party.handout", "resolved"), ("check.passive", "resolved"), ("check.request", "awaiting_roll"))));
        // A look around, however well it goes, leaves a robber where he stands; a word that turns him does not.
        PendingIntent Rolled(string skill) => new() { Id = "i", ActorId = "a", Text = "", HarnessSteps = [new(1, new("resolved", "check.resolve", "", new("", skill, [15], 15, 0, 15, 10, true, "normal"), []), null)] };
        Check.True(!ScenePressure.Settled(Rolled("Investigation")) && !ScenePressure.Settled(Rolled("Perception")) && ScenePressure.Settled(Rolled("Persuasion")) && ScenePressure.Settled(Rolled("")));
        // Nor does moving goods about, whatever tool books it; what was paid or given away for good does.
        Check.True(!ScenePressure.Settled(Did(("party.award", "resolved"), ("party.store", "resolved"), ("party.pay", "resolved"), ("map.select", "resolved"), ("combat.return", "resolved"))) && ScenePressure.Settled(Did(("travel", "resolved"))));
        PendingIntent Paid(PartyPaymentRequest request) { var paid = new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = "player", Text = "" }; paid.HarnessSteps = [new(1, PartyAwards.Pay(c, paid, request), null)]; return paid; }
        PartyAwards.Grant(c, new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = c.ActingActorId, Text = "" }, new("买来的", 0, [new(c.ActingActorId, "rope", "", 2), new(c.ActingActorId, "gold-piece", "", 5)]));
        Check.True(!ScenePressure.Settled(Paid(new(c.ActingActorId, "放下绳子", Spent: [new("rope", 1, StorySupplies.Here)]))) && !ScenePressure.Settled(Paid(new(c.ActingActorId, "递给她", Spent: [new("rope", 1, "guest")]))));
        Check.True(ScenePressure.Settled(Paid(new(c.ActingActorId, "交过路费", Gp: 1))));
        // A fight ends the standoff for good: nothing is counted on from it when the fight is over.
        var fight = StandardCombatTests.Campaign(); for (int i = 0; i < 3; i++) ScenePressure.Note(fight, "held", false);
        Check.Equal(3, ScenePressure.Due(fight)); new CombatEngine(new SequenceDice(20, 1)).Resolve(fight, "combat.start", ""); Check.True(fight.Pressure is null);
        // Another place: a new count.
        for (int i = 0; i < 3; i++) Say("held"); Journeys.Led(c, "causeway", 60); Check.True(c.Pressure is null); Journeys.Led(c, "harbor", 60); Check.True(ScenePressure.Due(c) is null);
        Journeys.Led(c, "causeway", 60); Say("held"); Check.Equal(1, c.Pressure!.Rounds);
        // The adventure's own patience, and none at all where the party is safe.
        void Here(int? patience, bool safe) => c.Adventure = c.Adventure! with { Scenes = [.. c.Adventure.Scenes.Select(s => s.Id == c.SceneId ? s with { SafeRest = safe, Patience = patience } : s)] };
        Here(1, false); Check.Equal(1, ScenePressure.Due(c)); for (int i = 0; i < 9; i++) Say("held");
        Here(0, false); Check.True(ScenePressure.Due(c) is null); Here(null, true); Check.True(ScenePressure.Due(c) is null); Here(null, false); Check.Equal(10, ScenePressure.Due(c));
        return Task.CompletedTask;
    }
    public static Task UnseenPlacesKeepTheirTitles()
    {
        var c = Party(); c.PlaceNames = new() { ["harbor"] = "陌生的岔路" }; string title = c.Adventure!.Scenes.Single(s => s.Id == "harbor").Title;
        Check.Equal("陌生的岔路", Revealed.Place(c, "harbor"));
        // The host reads one name for a place, the players' own, also when it stands somewhere else by now.
        Check.Equal("陌生的岔路", AdventureDirecting.Build(c, null!).KnownScenes.Single(s => s.Id == "harbor").Title); Revealed.Name(c, title, "harbor"); Check.Equal(title, Revealed.Place(c, "harbor"));
        string far = c.Adventure.Scenes.Single(s => s.Id == "causeway").Title;
        c.VisitedScenes.Remove("causeway"); c.PlaceNames.Remove("causeway"); Check.True(Revealed.Veil(c, [])(far) != far, far);
        Check.Equal(far, Revealed.Veil(c, [far])(far));
        // Not been there is not known of: the page has no title for it. In running text a title goes, however short, when the
        // adventure says that it gives the place away.
        Check.Equal(Revealed.Unfamiliar, Revealed.PublicPlace(c, "causeway"));
        void Call(string name, bool telling) => c.Adventure = c.Adventure! with { Scenes = [.. c.Adventure.Scenes.Select(s => s.Id == "causeway" ? s with { Title = name, TellingTitle = telling } : s)] };
        Call("龙塔", true); Check.Equal("他们说起陌生的地方。", Revealed.Veil(c, [])("他们说起龙塔。"));
        Call("后门", false); Check.Equal("他从后门溜了。", Revealed.Veil(c, [])("他从后门溜了。")); Check.Equal(Revealed.Unfamiliar, Revealed.Veil(c, [])("后门")); Call(far, false);
        // Heard by its title, it goes by it from then on.
        Revealed.Learn(c, ["causeway"]); Check.Equal(far, Revealed.Veil(c, [])(far)); Check.Equal(far, Revealed.Place(c, "causeway"));
        return Task.CompletedTask;
    }
}
