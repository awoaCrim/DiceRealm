using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// What captivity takes and where it leaves things: arms, the dead, the foes who march along, and the way they went.
internal static class CaptivityTests
{
    private static Campaign Bound(out string host)
    {
        var c = TestContent.Campaign("causeway"); host = PartyEngine.HostId;
        c.Character = PlayResources.Ensure(CharacterEngine.Create("Arden", CharacterEngine.Fighter));
        c.Character = PlayCatalog.SetEquipment(c.Character, c.Character.Inventory.First(i => PlayCatalog.Equipment(i.Id) is { Kind: "M", WeaponCategory.Length: > 0 }).Id, true);
        c.PartyMembers.Add(new() { Id = "guest", TokenHash = "fixture", Character = PlayResources.Ensure(CharacterEngine.Create("Lyra", CharacterEngine.Wizard)) });
        return c;
    }

    public static Task ArmsAreTakenAndGivenBack()
    {
        var c = Bound(out string host); var before = c.Character!.Inventory;
        Check.True(PartyGear.Armed(c.Character) && PlayCatalog.ActiveWeapon(c.Character) is not null);
        var taken = PartyGear.Set(c, new([host], true, "克拉格的地精"));
        Check.True(taken.Kind == "party.gear" && taken.Summary.Contains("被缴走了，在克拉格的地精手里"));
        Check.True(!PartyGear.Armed(c.Character!) && PlayCatalog.ActiveWeapon(c.Character!) is null && EquipmentLoadout.Validate(c.Character!, EquipmentLoadout.Read(c.Character!)) == "");
        // Armor, coin and the rest of the pack stay.
        Check.Equal(before.Where(i => PlayCatalog.Equipment(i.Id)?.Kind is "LA" or "MA" or "HA").Count(), c.Character!.Inventory.Count(i => PlayCatalog.Equipment(i.Id)?.Kind is "LA" or "MA" or "HA"));
        Check.True(PartyGear.Told(c).Contains(c.Character.Name));
        Check.Throws<GameException>(() => PartyGear.Set(c, new([host], true, "地精")));
        // Only what the story won back comes back; the rest stays where it is.
        var some = c.SeizedGear!.Single().Items; string first = some[0].Name;
        Check.Throws<GameException>(() => PartyGear.Set(c, new([host], false, "地精", ["钉头锤"])));
        if (some.Length > 1)
        {
            PartyGear.Set(c, new([host], false, "地精", ["那件"]), name => name == first ? "那件" : name);
            Check.True(c.Character!.Inventory.Any(i => i.Name == first) && c.SeizedGear!.Single().Items.Length == some.Length - 1);
        }
        PartyGear.Set(c, new([host], false, "打开了箱子"));
        Check.True(c.SeizedGear is null && PartyGear.Told(c) == "");
        // What comes back goes into the empty hands.
        Check.True(PlayCatalog.ActiveWeapon(c.Character!) is not null && EquipmentLoadout.Validate(c.Character!, EquipmentLoadout.Read(c.Character!)) == "");
        Check.Equal(string.Join(",", before.Select(i => i.Id + i.Quantity).Order()), string.Join(",", c.Character!.Inventory.Select(i => i.Id + i.Quantity).Order()));
        foreach (var bad in new PartyGearRequest[] { new([host], false, "地精"), new([], true, "地精"), new([host], true, " "), new(["nobody"], true, "地精") }) Check.Throws<GameException>(() => PartyGear.Set(c, bad));
        return Task.CompletedTask;
    }

    // Whoever goes with the party is where it is, and stays where the adventure has them once the party gets there.
    public static Task CompanionsGoWhereThePartyGoes()
    {
        var c = Bound(out _); string cell = c.SceneId; var scenes = c.Adventure!.Scenes.Where(s => s.Id != cell).Select(s => s.Id).ToArray(); string road = scenes[0], town = scenes[1];
        c.Adventure = c.Adventure with { Npcs = [.. c.Adventure.Npcs, new("gundren", "刚铎·寻岩者", cell, "", "被关着的矮人。", new(), new(), [new(new() { All = ["gundren-rescued"] }, town)])] };
        string At() => ContentRuntime.World(c).Npcs.Single(n => n.Id == "gundren").SceneId;
        HarnessScenePerson? Seen() => HarnessSceneContexts.Build(c, DmContextTests.Context(c)).People.SingleOrDefault(p => p.Id == "npc:gundren");
        Check.Equal(cell, At()); Check.True(Seen() is { WithParty: null, NowAt: null });
        // Freed, the adventure has him in town at once; the host still sees that he was here and where he belongs now.
        c.Facts.Add("gundren-rescued"); Check.Equal(town, At()); Check.Equal(Adventure.PlaceName(c, town), Seen()!.NowAt);
        Companions.Set(c, ["刚铎", c.Character!.Name]); Check.Equal(1, c.Companions!.Count); Check.Equal(cell, At()); Check.True(Seen() is { WithParty: true, NowAt: null });
        c.SceneId = road; Companions.Arrived(c); Check.Equal(road, At()); Check.True(Seen() is { WithParty: true });
        c.SceneId = town; Companions.Arrived(c); Check.True(c.Companions is null); Check.Equal(town, At());
        c.SceneId = road; Check.Equal(town, At());
        // Someone the table knows only from its own records goes along the same way, until left behind.
        WorldMemories.Apply(c, [new("m1", "npc", "疤脸", "带路的地精俘虏。", "known", road, 1, 1, 1, c.ActingActorId, "harness")]);
        Companions.Set(c, ["m1"]); c.SceneId = cell; Companions.Arrived(c); Check.Equal(cell, WorldMemories.Find(c, "m1")!.SceneId);
        Companions.Set(c, []); c.SceneId = road; Companions.Arrived(c); Check.Equal(cell, WorldMemories.Find(c, "m1")!.SceneId);
        // One nobody wrote down yet gets a record of his own, once; one written down in the same step is that record; ids nobody has
        // and people of the adventure still unmet are refused.
        var led = Companions.Set(c, ["暗哨地精"], [], 7); Check.Equal(1, led.Length); Check.Equal(("npc", "暗哨地精", road, 7), (led[0].Kind, led[0].Name, led[0].SceneId, led[0].OriginSequence)); Check.Equal(led[0].Id, c.Companions!.Single().Id);
        WorldMemories.Apply(c, led); Check.Equal(0, Companions.Set(c, ["暗哨地精"]).Length); Check.Equal(led[0].Id, c.Companions!.Single().Id);
        var noted = Companions.Set(c, ["咕噜"], [new("m2", "npc", "咕噜", "投降的哨兵。", "known", cell, 1, 1, 1, c.ActingActorId, "harness")]); Check.Equal(("m2", road), (noted.Single().Id, noted.Single().SceneId)); Check.Equal("m2", c.Companions!.Single().Id);
        Companions.Set(c, []);
        Check.Throws<GameException>(() => Companions.Set(c, ["npc-7"]));
        c.Adventure = c.Adventure with { Npcs = [.. c.Adventure.Npcs, new("iarno", "伊阿诺·阿尔布雷克", "nowhere", "", "法师。", new(), new(), [])] };
        Check.Throws<GameException>(() => Companions.Set(c, ["伊阿诺"]));
        // Mother and son share a surname: the whole name is one person, the surname alone is neither.
        c.Adventure = c.Adventure with { Npcs = [.. c.Adventure.Npcs, new("qelline", "奎琳·阿德里夫", cell, "", "农妇。", new(), new(), []), new("carp", "卡普·阿德里夫", cell, "", "她儿子。", new(), new(), [])] };
        Companions.Set(c, ["卡普·阿德里夫"]); Check.Equal("carp", c.Companions!.Single().Id); Companions.Set(c, ["奎琳"]); Check.Equal("qelline", c.Companions!.Single().Id);
        // Sent home from down the road, she is off the map there; one whose home is here just stays.
        c.SceneId = road; c.Board = new() { Entities = [new("piece", "creature", new("npc", "qelline"), new("奎琳·阿德里夫"), Placement: new("map", .5, .5, true, []))] };
        Companions.Set(c, []); Check.True(!c.Board.Entities.Single().Placement!.OnMap); Companions.Set(c, ["奎琳"]);
        Check.Throws<GameException>(() => Companions.Set(c, ["阿德里夫"])); Check.Equal("qelline", c.Companions!.Single().Id);
        return Task.CompletedTask;
    }

    // A quote with a stray word still shows where it comes from; another number, or a "not" more or less, does not.
    public static Task QuotesMayHaveAStrayWord()
    {
        const string text = "街上朗读：四个穿肮脏红斗篷的人类手放武器上等着，一个朝地上吐口水。若角色不先动手，一两轮内红标帮攻击；双方都不会突袭。撬锁 DC 15，撞开 DC 25。";
        Check.True(Quotations.Said(text, "四个穿肮脏红斗篷的人类手放在武器上等着，一个朝地上吐口水"));
        Check.True(Quotations.Said(text, "若角色不先动手,一两轮内红标帮攻击"));
        Check.True(!Quotations.Said(text, "若角色先动手，一两轮内红标帮攻击；双方都不会突袭"));
        Check.True(!Quotations.Said(text, "双方都不会突袭。撬锁 DC 10，撞开 DC 25"));
        Check.True(!Quotations.Said(text, "四个强盗") && !Quotations.Said(text, "门后有三个强盗举着弓等人进来，地上撒满铁蒺藜"));
        return Task.CompletedTask;
    }

    // What a step closed is closed by its id, its wording kept.
    public static Task ClosedMattersAreSettledById()
    {
        var c = Bound(out _);
        WorldMemories.Apply(c, [new("q1", "quest", "五十枚金币赎人", "日落前带钱来换人。", "active", c.SceneId, 1, 1, 1, c.ActingActorId, "harness"),
            new("q2", "clue", "离间未成", "他照旧扣着人。", "active", c.SceneId, 1, 1, 1, c.ActingActorId, "harness")]);
        var plan = WorldMemories.Plan(c, [new("q1", "quest", "五十枚金币赎人", "钱付了，人放了。", "resolved", c.SceneId)], new HashSet<string> { "q1" }, new HashSet<string> { c.SceneId }, 1, "harness");
        var settled = WorldMemories.Settle(c, ["q1", "q2", "q2"], plan, "harness");
        Check.True(settled.Single() is { Id: "q2", Status: "resolved", Summary: "他照旧扣着人。", Revision: 2 });
        WorldMemories.Apply(c, settled); Check.Equal(0, WorldMemories.Settle(c, ["q2"], [], "harness").Length);
        Check.Throws<GameException>(() => WorldMemories.Settle(c, ["nothing"], [], "harness"));
        return Task.CompletedTask;
    }

    // Led off, the party learns no road, passes no place, and leaves its dead where they lay until it comes back by itself.
    public static Task TheMarchOpensNoRoad()
    {
        var c = Bound(out _); string from = c.SceneId, target = c.Adventure!.Scenes.First(s => s.Id != from && !c.VisitedScenes.Contains(s.Id) && Journeys.Route(c, s.Id) is null).Id;
        PartyEngine.SetCharacter(c, "guest", GameLifecycle.Kill(PartyEngine.CharacterFor(c, "guest"), c.ElapsedSeconds));
        long clock = c.ElapsedSeconds;
        var led = Journeys.Led(c, target, 36000);
        Check.True(led.Summary.StartsWith("被押着走了10 小时。") && led.Changes.SequenceEqual(["scene:" + target]));
        Check.True(c.SceneId == target && c.ElapsedSeconds == clock + 36000 && c.VisitedScenes.Contains(target) && c.WorldAtlas is null);
        Check.True(!Remains.Here(c, "guest") && Remains.Place(c, "guest") == Adventure.ForScene(c, from).Title && HarnessFallen.Capture(c)!.Single().Remains is not null);
        c.SceneId = from; Check.True(Remains.Here(c, "guest")); Remains.PickUp(c); Check.True(c.RemainsAt is null);
        c.SceneId = target; Check.True(Remains.Here(c, "guest") && Remains.Place(c, "guest") is null);
        return Task.CompletedTask;
    }

    // Foes who go along are gone from their own place and can be fought where they went, after those who live there.
    public static Task FoesMarchAlong()
    {
        var c = StandardCombatTests.Campaign(); string home = c.SceneId; var own = ContentRuntime.AvailableEncounter(c)!;
        string away = c.Adventure!.Scenes.First(s => s.Encounter is null && s.Id != home).Id;
        EncounterMove.Set(c, own.Id, away);
        Check.True(ContentRuntime.AvailableEncounter(c) is null && ContentRuntime.WrittenHere(c).Length == 0);
        c.SceneId = away; Check.Equal(own.Id, ContentRuntime.AvailableEncounter(c)!.Id); Check.Equal(own.Id, ContentRuntime.SceneEncounter(c)!.Id);
        var resident = own with { Id = "resident" };
        c.Adventure = c.Adventure with { Scenes = c.Adventure.Scenes.Select(s => s.Id == away ? s with { Encounter = resident } : s).ToArray() };
        Check.Equal("resident", ContentRuntime.AvailableEncounter(c)!.Id); c.SettledEncounters.Add("resident"); Check.Equal(own.Id, ContentRuntime.AvailableEncounter(c)!.Id);
        EncounterMove.Set(c, own.Id, home); Check.True(c.EncounterMoves!.Count == 0); c.SceneId = home; Check.Equal(own.Id, ContentRuntime.AvailableEncounter(c)!.Id);
        return Task.CompletedTask;
    }

    // The scene told three times over, as a live game wrote it, is one record; another matter of the same place is another.
    public static Task TheSameMatterIsOneRecord()
    {
        var c = TestContent.Campaign("harbor"); var scenes = new HashSet<string> { "harbor" };
        WorldMemoryEntry Tell(string name, string summary) { var plan = WorldMemories.Plan(c, [new("", "npc", name, summary, "active", "harbor")], new HashSet<string>(), scenes, 1, "harness"); WorldMemories.Apply(c, plan); c.Version++; return plan.Single(); }
        var first = Tell("克拉格不接受谈判", "铁锋丢掉巨剑、举手投降后，克拉格大笑，称克拉格要拿弱者的骨头打造王座，说要把两人活着送去给格罗国王，并命地精上前缴械、拿绳子来。");
        var second = Tell("克拉格要活捉两人送走", "克拉格大笑，说要把铁锋和岚音活着送给格罗国王，命地精上前收走巨剑、拿绳子绑人。岚音自己放下钉头锤和盾牌，伸出双手让人捆，只求别伤铁锋。");
        var third = Tell("克拉格的洞穴：两人被捆", "铁锋丢下巨剑投降，岚音放下钉头锤和盾牌，两人都伸出双手让地精用麻绳反绑。克拉格大笑，说要把他们活着送到格罗国王跟前。铁锋被捆时绷着手腕，绳圈留了一点余地。");
        Check.True(first.Id == second.Id && second.Id == third.Id); Check.Equal(3, third.Revision); Check.Equal(1, c.WorldMemory.Count);
        Tell("桥上哨兵溜走去报信", "铁锋攀绳桥时手滑落石，惊动了桥影里的地精哨兵。它没放箭，猫腰沿桥面往东挪进洞壁的窄道。岚音与铁锋追上去，追到双子池洞窟，三名守坝地精已经搭好箭等着。");
        Check.Equal(2, c.WorldMemory.Count);
        return Task.CompletedTask;
    }

    // A person is spoken of by part of the name or without the title; a kind of foe only by its whole name.
    public static Task PeopleAreCalledByShortNames()
    {
        Check.True(NpcNames.Mentioned("格罗斜眼望过来。", "格罗国王", true) && NpcNames.Mentioned("巴森点点头。", "艾尔玛·巴森", true) && NpcNames.Mentioned("克拉格大笑。", "克拉格", true));
        Check.True(!NpcNames.Mentioned("他们是克拉摩部落的。", "克拉格", true) && !NpcNames.Mentioned("路旁有棵树。", "路旁地精", false) && !NpcNames.Mentioned("门开了。", "格罗国王", true));
        return Task.CompletedTask;
    }

    // Whoever joined in a check is told of with their own roll: done or still to come, and late ones until somebody tells them.
    public static Task TeammatesRollsReachTheHost()
    {
        var c = Bound(out string host); c.ActingActorId = host;
        PendingRoll Roll(string id, string actor, string? joins) => new() { Id = id, ActorId = actor, Label = "力量检定", Description = "", JoinsRollId = joins };
        PendingRoll own = Roll("a", host, null), hers = Roll("b", "guest", "a"); c.PendingRolls.AddRange([own, hers]);
        Check.Equal("pending", HarnessTeammateRoll.Capture(c, [own])!.Single().Status);
        Check.True(HarnessTeammateRoll.Capture(c, []) is null);
        hers.Status = "resolved"; hers.Result = new("resolved", "check.resolve", "", new("strength", "Athletics", [12], 12, 5, 17, 14, true, "normal"), [], RollId: "b");
        c.Events.Add(new("e1", 5, "check.resolve", "", "", "", DateTimeOffset.UtcNow, hers.Result, "guest"));
        foreach (var asked in new PendingRoll[][] { [own], [] }) Check.True(HarnessTeammateRoll.Capture(c, asked)!.Single() is { Total: 17, Success: true, Harm: null });
        c.Events.Add(new("e2", 6, "adventure.narrate", "她抢到了锤子。", "她抢到了锤子。", "harness", DateTimeOffset.UtcNow, null, host));
        Check.True(HarnessTeammateRoll.Capture(c, []) is null);
        return Task.CompletedTask;
    }

    // A reason nobody asked for does not send a finished passage back; anything else unknown still does.
    public static Task AnUnaskedReasonIsLeftOut()
    {
        static string Kept(string tool, object args) => string.Join(",", HarnessTools.WithoutUnaskedReason(tool, HarnessJson.Element(args)).EnumerateObject().Select(p => p.Name));
        Check.Equal("narrative,hitPoints", Kept("world_record", new { narrative = "门开了。", reason = "成功", hitPoints = 9 }));
        Check.True(Kept("party_taken", new { sceneId = "a", reason = "押走" }).Contains("reason"));
        return Task.CompletedTask;
    }

    // New pieces stand before the party, inside the map, on nobody.
    public static Task PiecesStandBeforeTheParty()
    {
        foreach (var from in new BoardPoint[] { new(.5, .5), new(.06, .5), new(.94, .8), new(.5, .06) })
        {
            var taken = new List<BoardPoint> { from };
            for (int i = 0; i < 16; i++)
            {
                var at = MapExits.Facing(from, taken);
                Check.True(at.X is >= .03 and <= .97 && at.Y is >= .03 and <= .97 && taken.All(t => Math.Abs(t.X - at.X) > .04 || Math.Abs(t.Y - at.Y) > .04)); taken.Add(at);
            }
        }
        return Task.CompletedTask;
    }
}
