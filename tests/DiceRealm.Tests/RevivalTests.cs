using DiceRealm.Server.Application;
using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

internal static class RevivalTests
{
    private static Character Level1(string role, int gold) => PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete(role, "dwarf", "farmer"))) is var ch
        ? ch with { Inventory = [.. ch.Inventory.Where(i => !Purse.IsCoin(i.Id)), new("gold-piece", "Gold Piece", gold, false)] } : null!;
    private static PartyMember Member(string id, int gold) => new() { Id = id, TokenHash = "fixture", Character = Level1("wizard", gold) };
    private static void Kill(Campaign c, string id) => PartyEngine.SetCharacter(c, id, GameLifecycle.Kill(PartyEngine.CharacterFor(c, id) with { HitPoints = 0 }, c.ElapsedSeconds));
    private static Campaign Party(int mine, int theirs)
    {
        var c = TestContent.Campaign("harbor"); c.Character = Level1("fighter", mine);
        c.PartyMembers.Add(Member("guest", theirs)); c.PartyMembers.Add(Member("third", 0));
        c.Adventure = c.Adventure! with { Revival = new("harbor", c.Adventure.Npcs[0].Id, [50, 100], "祭台亮了起来。") };
        ContentValidator.Validate(c.Adventure); c.ElapsedSeconds = 5000; return c;
    }
    private static ActionChoice[] Offers(Campaign c) => Adventure.Choices(c).Where(a => Revivals.Kinds.Contains(a.Kind)).ToArray();
    private static long Gold(Campaign c, string id) => Purse.Held(PartyEngine.CharacterFor(c, id)) / 100;

    // The dead pay first, then the one who asks; the rite takes an hour and leaves the ordeal behind.
    public static Task TheDeadPayFirst()
    {
        var c = Party(40, 20); string self = c.ActingActorId;
        Check.Equal(0, Offers(c).Length); Check.True(HarnessFallen.Capture(c) is null);
        Kill(c, "guest");
        var offer = Offers(c).Single(); string name = PartyEngine.CharacterFor(c, "guest").Name;
        Check.Equal($"复活{name}（50 金币）", offer.Label);
        Check.True(ActionInformation.Build(c, [offer]).Single().Details!.Cost.Contains("50 金币", StringComparison.Ordinal));
        Check.True(!InputContinuation.CanExecuteDirectly(c, new("x", offer.Label, "action", new("", "", ""), new(offer.Kind, offer.Target))));
        // Getting up costs nothing and is simply done.
        Check.True(InputContinuation.CanExecuteDirectly(c, new("x", "站起来", "action", new("", "", ""), new("rest.recover", ""))));
        Check.Equal("10 天内到" + c.Adventure!.Scenes.First(s => s.Id == "harbor").Title + "，50 金币", HarnessFallen.Capture(c)!.Single().Revival);
        c.ActingActorId = "guest"; Check.True(GameLifecycle.View(c).Message.Contains("还能复活你：10 天内到", StringComparison.Ordinal)); c.ActingActorId = self;

        var done = Revivals.Resolve(c, offer.Kind, offer.Target);
        var back = PartyEngine.CharacterFor(c, "guest");
        Check.True(!GameLifecycle.Dead(back) && back.HitPoints == 1 && back.Ordeal == 4, done.Summary);
        Check.Equal(0L, Gold(c, "guest")); Check.Equal(10L, Gold(c, self)); Check.Equal(0L, Revivals.Debt(c));
        Check.Equal(5000 + 3600L, c.ElapsedSeconds); Check.Equal(0, Offers(c).Length);
        return Task.CompletedTask;
    }
    // What is missing is owed; the next one waits until it is paid in coin, by anyone, or forgiven by the adventure.
    public static Task WhatIsMissingIsOwed()
    {
        var c = Party(30, 0); string self = c.ActingActorId; Kill(c, "guest");
        var offer = Offers(c).Single(); Check.True(offer.Label.EndsWith("（付 30 金币，欠 20 金币）", StringComparison.Ordinal), offer.Label);
        Revivals.Resolve(c, offer.Kind, offer.Target);
        Check.Equal(0L, Gold(c, self)); Check.Equal(2000L, Revivals.Debt(c)); Check.True(c.Facts.Contains(Revivals.Owed));

        Kill(c, "third"); Check.Equal(0, Offers(c).Length);
        // One who carries the whole price comes back all the same, and the debt stands.
        var poor = PartyEngine.CharacterFor(c, "third"); PartyEngine.SetCharacter(c, "third", poor with { Inventory = [.. poor.Inventory, new("gold-piece", "Gold Piece", 60, false)] });
        var own = Offers(c).Single(); Check.True(own.Label.EndsWith("（50 金币）", StringComparison.Ordinal), own.Label);
        Revivals.Resolve(c, own.Kind, own.Target); Check.Equal(2000L, Revivals.Debt(c)); Check.Equal(10L, Gold(c, "third"));
        Check.True(!Offers(c).Any()); PartyEngine.SetCharacter(c, "third", poor with { Conditions = [] }); Kill(c, "third");
        Check.Throws<GameException>(() => Revivals.Resolve(c, Revivals.Raise, "third"));
        c.Character = Level1("fighter", 5);
        var part = Offers(c).Single(); Check.Equal(Revivals.Repay, part.Kind); Revivals.Resolve(c, part.Kind, part.Target);
        Check.Equal(1500L, Revivals.Debt(c)); Check.Equal(0L, Gold(c, self));
        c.ActingActorId = "guest"; c.ActingCharacter = Level1("wizard", 16) with { Name = "还债的人" };
        var rest = Offers(c).Single(); Revivals.Resolve(c, rest.Kind, rest.Target);
        Check.Equal(0L, Revivals.Debt(c)); Check.Equal(1L, Gold(c, "guest")); Check.True(!c.Facts.Contains(Revivals.Owed));
        c.ActingActorId = self;

        offer = Offers(c).Single(); Check.Equal(Revivals.Raise, offer.Kind); Revivals.Resolve(c, offer.Kind, offer.Target);
        Check.Equal(5000L, Revivals.Debt(c));
        ContentRuntime.Apply(c, [new("removeFact", Revivals.Owed)]); Check.Equal(0L, Revivals.Debt(c));
        return Task.CompletedTask;
    }
    // Only there, only within ten days, and by level: the last price serves every higher one.
    public static Task PlaceTimeAndLevelDecide()
    {
        var c = Party(500, 0); Kill(c, "guest");
        PartyEngine.SetCharacter(c, "guest", PartyEngine.CharacterFor(c, "guest") with { Level = 5 });
        Check.True(Offers(c).Single().Label.EndsWith("（100 金币）", StringComparison.Ordinal));
        string scene = c.SceneId; c.SceneId = c.Adventure!.Scenes.First(s => s.Id != scene).Id; Check.Equal(0, Offers(c).Length); c.SceneId = scene;
        c.ElapsedSeconds += 864000; Check.Equal(1, Offers(c).Length);
        c.ElapsedSeconds++; Check.Equal(0, Offers(c).Length); Check.Equal("", HarnessFallen.Capture(c)!.Single().Revival);
        c.ActingActorId = "guest"; Check.Equal("你的角色已经死亡，还可以看队友的冒险。", GameLifecycle.View(c).Message);

        void Reject(ContentRevival r) => Check.Throws<GameException>(() => ContentValidator.Validate(c.Adventure! with { Revival = r }));
        var good = c.Adventure!.Revival!;
        Reject(good with { SceneId = "nowhere" }); Reject(good with { NpcId = "nobody" }); Reject(good with { Prices = [] }); Reject(good with { Prices = [0] }); Reject(good with { Text = "" });
        return Task.CompletedTask;
    }
}
