using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Tests;

internal static class PartyAwardTests
{
    public static Task SplitsExperienceAndGivesItemsToNamedMembers()
    {
        var c = TestContent.Campaign("harbor");
        c.Character = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("fighter", "dwarf", "farmer")));
        c.PartyMembers.Add(new() { Id = "guest", TokenHash = "fixture", Character = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("wizard", "dwarf", "farmer"))) });
        var intent = new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = c.ActingActorId, Text = "分战利品" };
        string self = c.ActingActorId;
        int gold(string actor) => PartyEngine.CharacterFor(c, actor).Inventory.Where(i => i.Id == "gold-piece").Sum(i => i.Quantity);
        int selfGold = gold(self), guestGold = gold("guest");

        var result = PartyAwards.Grant(c, intent, new("击败克拉格", 275, [
            new(self, "gold-piece", "金币", 10), new("guest", "gold-piece", "", 10), new("guest", "", "翡翠青蛙雕像", 1)]));
        Check.Equal("party.award", result.Kind);
        Check.Equal(137, AdvancementOpportunities.Experience(c, self)); Check.Equal(137, AdvancementOpportunities.Experience(c, "guest"));
        Check.Equal(selfGold + 10, gold(self)); Check.Equal(guestGold + 10, gold("guest"));
        Check.True(PartyEngine.CharacterFor(c, "guest").Inventory.Any(i => i.Name == "翡翠青蛙雕像"));

        // A rejected award changes nothing.
        string before = JsonSerializer.Serialize(c, JsonFiles.Options);
        Check.Throws<GameException>(() => PartyAwards.Grant(c, intent, new("", 50, null)));
        Check.Throws<GameException>(() => PartyAwards.Grant(c, intent, new("报酬", 0, [new("stranger", "gold-piece", "", 5)])));
        Check.Throws<GameException>(() => PartyAwards.Grant(c, intent, new("报酬", 1, null)));
        Check.Equal(before, JsonSerializer.Serialize(c, JsonFiles.Options));
        return Task.CompletedTask;
    }
    // Paying four coppers from a purse of gold breaks a coin; a purchase lands in the payer's pack.
    public static Task PaysWithChangeAndRefusesWhatTheyCannotAfford()
    {
        var c = TestContent.Campaign("harbor");
        c.Character = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("fighter", "dwarf", "farmer")));
        var intent = new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = c.ActingActorId, Text = "买东西" };
        string self = c.ActingActorId;
        int count(string id) => PartyEngine.CharacterFor(c, self).Inventory.Where(i => i.Id == id).Sum(i => i.Quantity);
        PartyEngine.SetCharacter(c, self, PartyEngine.CharacterFor(c, self) with { Inventory = [.. PartyEngine.CharacterFor(c, self).Inventory
            .Where(i => i.Id is not ("gold-piece" or "silver-piece" or "copper-piece")), new("gold-piece", "Gold Piece", 34, false)] });

        var ale = PartyAwards.Pay(c, intent, new(self, "三杯麦酒", 0, 0, 12, null));
        Check.Equal("party.pay", ale.Kind); Check.True(ale.Summary.Contains("付出 1 银币 2 铜币"), ale.Summary);
        Check.Equal(33, count("gold-piece")); Check.Equal(8, count("silver-piece")); Check.Equal(8, count("copper-piece"));
        Check.Equal("electrum-piece", DiceRealm.Server.Application.HarnessContextReads.IdOf("", "银金币", null, null));
        // The other two coins of the 2024 rules are carried as found and spent at their worth; change never comes in them.
        PartyAwards.Grant(c, new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = self, Text = "搜钱袋" }, new("第三个腰包", 0, [new(self, "electrum-piece", "", 15), new(self, "platinum-piece", "", 1)]));
        Check.Equal(3388 + 750 + 1000, Purse.Held(PartyEngine.CharacterFor(c, self))); Check.Equal(15, count("electrum-piece"));
        PartyAwards.Pay(c, intent, new(self, "住店", 17, 0, 30, null));
        Check.Equal(3408, Purse.Held(PartyEngine.CharacterFor(c, self))); Check.Equal("34 金币 8 铜币", Purse.Money(3408));
        PartyEngine.SetCharacter(c, self, Purse.Receive(PartyEngine.CharacterFor(c, self) with { Inventory = [.. PartyEngine.CharacterFor(c, self).Inventory.Where(i => !Purse.IsCoin(i.Id))] }, 3388));
        Check.Equal(33, count("gold-piece")); Check.Equal(0, count("electrum-piece"));
        int ropes = count("rope");
        PartyAwards.Pay(c, intent, new(self, "巴森补给买绳子", 1, 0, 0, [new("rope", "", 1)]));
        Check.Equal(32, count("gold-piece")); Check.Equal(ropes + 1, count("rope"));

        // What is used up leaves the pack, a closed kit is opened for what it holds, and what is handed over reaches the teammate.
        c.PartyMembers.Add(new() { Id = "guest", TokenHash = "fixture", Character = PlayResources.Ensure(CharacterEngine.Create("Lyra", CharacterEngine.Wizard)) });
        PartyEngine.SetCharacter(c, self, PartyEngine.CharacterFor(c, self) with { Inventory = [.. PartyEngine.CharacterFor(c, self).Inventory
            .Where(i => i.Id != "rations" && !i.Id.EndsWith("-pack", StringComparison.Ordinal)), new("priest-s-pack", "Priest's Pack", 1, false)] });
        var fed = PartyAwards.Pay(c, intent, new(self, "喂枭熊", Spent: [new("口粮", 5)]), name => name == "Rations" ? "口粮" : name);
        Check.True(fed.Summary.Contains("用掉") && !fed.Summary.Contains("付出"), fed.Summary);
        Check.Equal(2, count("rations")); Check.Equal(0, count("priest-s-pack")); Check.True(count("blanket") > 0);
        var given = PartyAwards.Pay(c, intent, new(self, "分口粮", Spent: [new("rations", 2, "guest")]));
        Check.True(given.Summary.Contains("交给Lyra"), given.Summary);
        Check.Equal(0, count("rations")); Check.Equal(2, PartyEngine.CharacterFor(c, "guest").Inventory.Single(i => i.Id == "rations").Quantity);
        // A weapon handed over leaves the hand empty.
        PartyEngine.SetCharacter(c, self, EquipmentLoadout.TakeUp(PartyEngine.CharacterFor(c, self) with { Inventory = [.. PartyEngine.CharacterFor(c, self).Inventory.Where(i => i.Id != "mace"), new("mace", "Mace", 1, false)] }, ["mace"]));
        string arm = EquipmentLoadout.Held(PartyEngine.CharacterFor(c, self)).First().Item.Id; int arms = count(arm);
        PartyAwards.Pay(c, intent, new(self, "借出兵器", Spent: [new(arm, arms, "guest")]));
        Check.Equal(0, count(arm)); Check.Equal("", EquipmentLoadout.Validate(PartyEngine.CharacterFor(c, self), EquipmentLoadout.Read(PartyEngine.CharacterFor(c, self))));

        // Too dear, a bad item or coins as goods change nothing.
        string before = JsonSerializer.Serialize(c, JsonFiles.Options);
        Check.Throws<GameException>(() => PartyAwards.Pay(c, intent, new(self, "买马", 75, 0, 0, null)));
        Check.Throws<GameException>(() => PartyAwards.Pay(c, intent, new(self, "怪东西", 1, 0, 0, [new("no-such-thing", "", 1)])));
        Check.Throws<GameException>(() => PartyAwards.Pay(c, intent, new(self, "换钱", 1, 0, 0, [new("silver-piece", "", 10)])));
        Check.Throws<GameException>(() => PartyAwards.Pay(c, intent, new("stranger", "请客", 1, 0, 0, null)));
        Check.Throws<GameException>(() => PartyAwards.Pay(c, intent, new(self, "没有的东西", Spent: [new("rations", 1)])));
        Check.Throws<GameException>(() => PartyAwards.Pay(c, intent, new(self, "什么都没有")));
        Check.Throws<GameException>(() => PartyAwards.Pay(c, intent, new(self, "丢钱", Spent: [new("gold-piece", 1)])));
        Check.Equal(before, JsonSerializer.Serialize(c, JsonFiles.Options));

        // Coins change hands like anything else.
        int gold = count("gold-piece"); PartyAwards.Pay(c, intent, new(self, "借钱", Spent: [new("gold-piece", 3, "guest")]));
        Check.Equal(gold - 3, count("gold-piece"));
        // A fallen companion's things are theirs: they are taken from them, worn ones too, and never found a second time.
        var fallen = PartyEngine.CharacterFor(c, "guest"); string worn = "chain-mail";
        PartyEngine.SetCharacter(c, "guest", fallen with { HitPoints = 0, Conditions = ["Dead"], Inventory = [.. fallen.Inventory, new(worn, "Chain Mail", 1, true)] });
        Check.True(GameLifecycle.Dead(c, "guest"));
        var twice = Refused(() => PartyAwards.Grant(c, intent, new("收起Lyra身上的链甲", 0, [new(self, worn, "", 1, From: "guest")])));
        Check.True(twice.Contains("party_pay") && twice.Contains("guest"), twice);
        Check.True(Refused(() => PartyAwards.Pay(c, intent, new("guest", "买酒", 1))).Contains("已经死了"));
        int purse = PartyEngine.CharacterFor(c, "guest").Inventory.Single(i => i.Id == "gold-piece").Quantity; gold = count("gold-piece"); int mails = count(worn);
        PartyAwards.Pay(c, intent, new("guest", "收起Lyra的遗物", Spent: [new(worn, 1, self), new("gold-piece", purse, self)]));
        Check.Equal(mails + 1, count(worn)); Check.Equal(gold + purse, count("gold-piece"));
        Check.True(PartyEngine.CharacterFor(c, "guest").Inventory.All(i => i.Id != worn && i.Id != "gold-piece"));
        return Task.CompletedTask;
    }
    private static string Refused(Action act) { try { act(); } catch (GameException error) { return error.Message; } throw new Exception("not refused"); }
}
