using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

internal static class MagicItemTests
{
    internal static readonly ContentItem[] Items =
    [
        new("talon", "塔隆", Magic: new("+1 长剑。", Base: "longsword", WeaponBonus: 1)),
        new("lightbringer", "光明使者", Magic: new("+1 硬头锤，对不死生物额外 1d6 光耀伤害。", Base: "mace", WeaponBonus: 1,
            Damage: [new(1, 6, "Radiant", ["undead"])])),
        new("hew", "劈砍", Magic: new("+1 战斧，对植物造成最大伤害。", Base: "battleaxe", WeaponBonus: 1, MaximumAgainst: ["plant"])),
        new("dragonguard", "龙卫", Magic: new("+1 胸甲。", Base: "breastplate", ArmorBonus: 1)),
        new("staff-of-defense", "防护法杖", Magic: new("需同调；持握时 AC +1。", Base: "quarterstaff", Attunement: true, ArmorBonus: 1,
            Charges: new(10, "dawn", 1, 6, 4), Spells: [new("mage-armor", 1), new("shield", 2)])),
        new("wand-of-magic-missiles", "魔法飞弹魔杖", Magic: new("7 发充能。", Charges: new(7, "dawn", 1, 6, 1, true),
            Spells: [new("magic-missile", 1, 3)])),
        new("spider-staff", "蜘蛛法杖", Magic: new("需同调。", Base: "quarterstaff", Attunement: true, Charges: new(10, "dusk", 1, 6, 4),
            Spells: [new("spider-climb", 1), new("web", 2, SaveDc: 15)], Damage: [new(1, 6, "Poison", [])])),
        new("potion-of-invisibility", "隐形药水", Magic: new("隐形一小时。", Potion: new(Condition: "Invisible", Minutes: 60, EndsOnAttack: true))),
        new("potion-of-vitality", "活力药水", Magic: new("解除力竭与中毒。", Potion: new(Cures: ["Poisoned"], Exhaustion: true))),
        new("potion-of-healing", "治疗药水", Magic: new("恢复 2d4+2。", Potion: new(2, 4, 2))),
        new("scroll-of-fireball", "火球术卷轴", Magic: new("3 环法术卷轴。", Scroll: "fireball")),
        new("scroll-of-major-image", "幻象卷轴", Magic: new("3 环法术卷轴。", Scroll: "major-image")),
        new("boots-of-striding-and-springing", "跑跳之靴", Magic: new("需同调；速度至少 30 尺。", Slot: "feet", Attunement: true, WalkSpeed: 30)),
    ];

    private static (Campaign C, PendingIntent Intent) Setup()
    {
        var c = TestContent.Campaign("harbor");
        c.Adventure = c.Adventure! with { Items = [.. c.Adventure.Items, .. Items], Clock = 780 };
        c.Character = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("fighter", "dwarf", "farmer")));
        return (c, new PendingIntent { Id = Guid.NewGuid().ToString(), ActorId = c.ActingActorId, Text = "拿走宝物" });
    }

    public static Task AdventureItemsCarryTheirMechanics()
    {
        var (c, intent) = Setup();
        string self = c.ActingActorId;
        PartyAwards.Grant(c, intent, new("找到宝物", 0, [new(self, "talon", "塔隆", 1), new(self, "dragonguard", "", 1),
            new(self, "staff-of-defense", "", 1), new(self, "wand-of-magic-missiles", "", 1)]));
        var ch = c.ActingCharacter;
        var talon = ch.Inventory.Single(i => i.Name == "塔隆");
        Check.True(talon.Id.StartsWith("longsword@talon-", StringComparison.Ordinal));
        Check.Equal("longsword", PlayCatalog.Equipment(talon.Id)!.Id);
        Check.Equal(10, ch.Inventory.Single(i => i.Name == "防护法杖").Charges!.Value);
        Check.Equal(7, ch.Inventory.Single(i => i.Name == "魔法飞弹魔杖").Charges!.Value);

        // A replayed award in the same action makes no second copy.
        PartyAwards.Grant(c, intent, new("找到宝物", 0, [new(self, "talon", "", 1)]));
        Check.Equal(1, c.ActingCharacter.Inventory.Count(i => i.Name == "塔隆"));

        // Worn as armor, Dragonguard is a breastplate +1.
        int before = BuildRuntime.ArmorClass(PlayCatalog.SetEquipment(c.ActingCharacter, "chain-mail", false), 0);
        var guard = c.ActingCharacter.Inventory.Single(i => i.Name == "龙卫");
        ch = c.ActingCharacter with { Inventory = c.ActingCharacter.Inventory.Select(i => i.Id == guard.Id ? i with { Equipped = true } :
            PlayCatalog.Equipment(i.Id)?.Kind is "LA" or "MA" or "HA" ? i with { Equipped = false } : i).ToArray() };
        int dex = Math.Min(2, CharacterEngine.Ability(ch, "dexterity"));
        Check.Equal(14 + dex + 1 + (ch.BuildMechanics!.Feats.Contains("defense") ? 1 : 0) + (EquipmentLoadout.Shield(ch) ? 2 : 0), BuildRuntime.ArmorClass(ch, 0));
        Check.True(BuildRuntime.ArmorClass(ch, 0) > before || before >= 18);

        // The staff's AC bonus needs it in hand and attuned.
        var staff = ch.Inventory.Single(i => i.Name == "防护法杖");
        ch = PlayCatalog.SetEquipment(ch, staff.Id, true);
        Check.True(EquipmentLoadout.Held(ch).Any(h => h.Item.Id == staff.Id));
        Check.True(!MagicItems.ArmorBonuses(ch).Any(b => b.Name == "防护法杖"));
        ch = ch with { PlayState = ch.PlayState! with { Attunements = [new(staff.Id, staff.RulesId!)] } };
        Check.Equal(1, MagicItems.ArmorBonuses(ch).Single(b => b.Name == "防护法杖").Bonus);
        return Task.CompletedTask;
    }

    public static Task WeaponBonusesAndExtraDamage()
    {
        var (c, intent) = Setup();
        string self = c.ActingActorId;
        PartyAwards.Grant(c, intent, new("找到宝物", 0, [new(self, "lightbringer", "", 1), new(self, "hew", "", 1)]));
        var ch = c.ActingCharacter;
        var mace = ch.Inventory.Single(i => i.Name == "光明使者");
        var axe = ch.Inventory.Single(i => i.Name == "劈砍");
        // Not in hand: no bonus.
        Check.Equal(0, MagicItems.WeaponBonus(ch, mace.Id));
        ch = PlayCatalog.SetEquipment(ch, mace.Id, true);
        Check.Equal(1, MagicItems.WeaponBonus(ch, mace.Id));
        Check.Equal(1, MagicItems.Damage(ch, mace.Id, "undead").Length);
        Check.Equal(0, MagicItems.Damage(ch, mace.Id, "humanoid").Length);
        ch = PlayCatalog.SetEquipment(ch, axe.Id, true);
        Check.True(MagicItems.Maximum(ch, axe.Id, "plant"));
        Check.True(!MagicItems.Maximum(ch, axe.Id, "beast"));
        return Task.CompletedTask;
    }

    private sealed class FixedDice(int value) : IDice { public int Roll(int sides) => Math.Min(value, sides); }

    public static Task ChargedItemsCastAndRecharge()
    {
        var (c, intent) = Setup();
        string self = c.ActingActorId;
        PartyAwards.Grant(c, intent, new("找到宝物", 0, [new(self, "wand-of-magic-missiles", "", 1), new(self, "staff-of-defense", "", 1)]));
        var ch = c.ActingCharacter;
        var wand = ch.Inventory.Single(i => i.Name == "魔法飞弹魔杖");
        var options = CharacterPlayEngine.SpellSources(ch).Where(s => s.Resource.StartsWith(MagicItems.ChargePrefix, StringComparison.Ordinal)).ToArray();
        // The wand casts at levels 1-3 for 1-3 charges; the staff needs attunement and a hand.
        var missiles = options.Where(o => o.SpellId == "magic-missile").ToArray();
        Check.Equal(3, missiles.Length);
        Check.True(missiles.All(o => o.Available));
        Check.Equal(3, MagicItems.ChargeLevel(missiles.Single(o => o.Id.EndsWith("/3", StringComparison.Ordinal)).Resource));
        Check.True(options.Where(o => o.SpellId is "mage-armor" or "shield").All(o => !o.Available));

        ch = MagicItems.Spend(ch, missiles[2].Resource, dice: new FixedDice(20));
        Check.Equal(4, ch.Inventory.Single(i => i.Id == wand.Id).Charges!.Value);
        ch = MagicItems.Spend(ch, missiles[2].Resource, dice: new FixedDice(20));
        Check.Throws<GameException>(() => MagicItems.Spend(ch, missiles[2].Resource));
        ch = MagicItems.Spend(ch, missiles[0].Resource, dice: new FixedDice(20));
        Check.Equal(0, ch.Inventory.Single(i => i.Id == wand.Id).Charges!.Value);
        // Its last charge spent, a 1 on the d20 turns the wand to ash.
        var ash = ch with { Inventory = ch.Inventory.Select(i => i.Id == wand.Id ? i with { Charges = 1 } : i).ToArray() };
        Check.True(!MagicItems.Spend(ash, missiles[0].Resource, dice: new FixedDice(1)).Inventory.Any(i => i.Id == wand.Id));

        // Dawn brings back 1d6+1; the fixture clock starts before dawn of the next day.
        c.Character = ch;
        int start = c.Adventure!.Clock ?? 0;
        long toDawn = ((360 - start) % 1440 + 1440) % 1440 * 60 + 60;
        MagicItems.Recharge(c, 0, toDawn - 120, new FixedDice(6));
        Check.Equal(0, c.ActingCharacter.Inventory.Single(i => i.Id == wand.Id).Charges!.Value);
        MagicItems.Recharge(c, 0, toDawn, new FixedDice(6));
        Check.Equal(7, c.ActingCharacter.Inventory.Single(i => i.Id == wand.Id).Charges!.Value);
        return Task.CompletedTask;
    }

    public static Task PotionsAndScrolls()
    {
        var (c, intent) = Setup();
        string self = c.ActingActorId;
        PartyAwards.Grant(c, intent, new("战利品", 0, [new(self, "potion-of-invisibility", "", 1), new(self, "potion-of-vitality", "", 1),
            new(self, "potion-of-healing", "", 2), new(self, "scroll-of-fireball", "", 1)]));
        var ch = c.ActingCharacter;
        // Consumables stack under one id.
        Check.Equal(2, ch.Inventory.Single(i => i.Name == "治疗药水").Quantity);
        var invisibility = ch.Inventory.Single(i => i.Name == "隐形药水");
        var (hidden, told) = MagicItems.Drink(ch, invisibility, c.ElapsedSeconds, new FixedDice(3));
        Check.True(hidden.Conditions.Contains("Invisible") && told.Contains("60"));
        var shown = MagicItems.Reveal(hidden);
        Check.True(!shown.Conditions.Contains("Invisible") && !(shown.Effects ?? []).Any(e => e.Id.Contains("Invisible")));
        var sick = ch with { Conditions = [.. ch.Conditions, "Poisoned"], Exhaustion = 2 };
        var (well, _) = MagicItems.Drink(sick, ch.Inventory.Single(i => i.Name == "活力药水"), 0, new FixedDice(3));
        Check.True(!well.Conditions.Contains("Poisoned") && well.Exhaustion == 0);
        var hurt = ch with { HitPoints = 1 };
        Check.Equal(1 + 8, MagicItems.Drink(hurt, ch.Inventory.Single(i => i.Name == "治疗药水"), 0, new FixedDice(3)).Drinker.HitPoints);

        // A fighter cannot read a wizard's scroll.
        var scroll = CharacterPlayEngine.SpellSources(ch).Single(o => o.Resource.StartsWith(MagicItems.ScrollPrefix, StringComparison.Ordinal));
        Check.True(!scroll.Available && scroll.Reason.Contains("职业法术表"));
        Check.Throws<GameException>(() => SpellRecords.Cast(c, intent, scroll.Id, "向地精群掷出火球", new FixedDice(20)));
        return Task.CompletedTask;
    }

    public static Task SpellRecordsSpendTheirSource()
    {
        var (c, intent) = Setup();
        c.Character = PlayResources.Ensure(BuildEvaluator.Create(FullCreationTests.Complete("wizard", "dwarf", "farmer")));
        string self = c.ActingActorId;
        PartyAwards.Grant(c, intent, new("战利品", 0, [new(self, "scroll-of-major-image", "", 2), new(self, "scroll-of-fireball", "", 1),
            new(self, "spider-staff", "", 1), new(self, "wand-of-magic-missiles", "", 1)]));
        // A 3rd-level scroll for a 1st-level wizard: a DC 13 check, the scroll used up either way.
        var scroll = CharacterPlayEngine.SpellSources(c.ActingCharacter).Single(o => o.SpellId == "major-image");
        Check.True(scroll.Available && scroll.Details.Contains("DC 13"));
        var failed = SpellRecords.Cast(c, intent, scroll.Id, "在门口变出一头熊的幻象", new FixedDice(1));
        Check.True(failed.Summary.Contains("失败"));
        Check.Equal(1, c.ActingCharacter.Inventory.Single(i => i.Name == "幻象卷轴").Quantity);
        var cast = SpellRecords.Cast(c, intent, scroll.Id, "在门口变出一头熊的幻象", new FixedDice(20));
        Check.True(cast.Summary.Contains("成功") && cast.Summary.Contains("DC 15") && cast.Summary.Contains("开始专注"), cast.Summary);
        Check.True(!c.ActingCharacter.Inventory.Any(i => i.Name == "幻象卷轴"));
        // Fireball has a complete card: the player's own cast settles it, the check included.
        var fireball = CharacterPlayEngine.SpellSources(c.ActingCharacter).Single(o => o.SpellId == "fireball");
        Check.Throws<GameException>(() => SpellRecords.Cast(c, intent, fireball.Id, "向地精群掷出火球", new FixedDice(20)));

        // On someone outside the party no option of the player's covers it, so the cast is put on record; a name of the party's is not that.
        Check.Throws<GameException>(() => SpellRecords.Cast(c, intent, fireball.Id, "掷出火球", new FixedDice(20), c.ActingCharacter.Name));
        var outside = SpellRecords.Cast(c, intent, fireball.Id, "烧掉吊桥", new FixedDice(20), "吊桥");
        Check.True(outside.Summary.Contains("对吊桥施放") && !c.ActingCharacter.Inventory.Any(i => i.RulesId == fireball.Resource || i.Name == "火球术卷轴"), outside.Summary);

        // The staff's Spider Climb: one charge and Concentration. Its Web (DC 15) has a complete card: the player's own cast.
        var staff = c.ActingCharacter.Inventory.Single(i => i.Name == "蜘蛛法杖");
        var ch = PlayCatalog.SetEquipment(c.ActingCharacter, staff.Id, true);
        c.Character = ch with { PlayState = ch.PlayState! with { Attunements = [new(staff.Id, staff.RulesId!)] } };
        var web = CharacterPlayEngine.SpellSources(c.ActingCharacter).Single(o => o.SpellId == "web");
        Check.True(web.Available && web.SaveDc == 15);
        Check.Throws<GameException>(() => SpellRecords.Cast(c, intent, web.Id, "在走廊里张网", new FixedDice(10)));
        // A minute of casting is a minute on the clock, an action a few seconds.
        long clock = c.ElapsedSeconds;
        SpellRecords.Cast(c, intent, CharacterPlayEngine.SpellSources(c.ActingCharacter).First(o => o.SpellId == "alarm").Id, "守住门口", new FixedDice(20), "门口"); Check.Equal(clock + 60, c.ElapsedSeconds);
        var climb = CharacterPlayEngine.SpellSources(c.ActingCharacter).Single(o => o.SpellId == "spider-climb");
        SpellRecords.Cast(c, intent, climb.Id, "爬上墙壁", new FixedDice(10)); Check.Equal(clock + 66, c.ElapsedSeconds);
        Check.Equal(9, c.ActingCharacter.Inventory.Single(i => i.Id == staff.Id).Charges!.Value);
        Check.Equal("spider-climb", c.ActingCharacter.Concentration!.SpellId);
        // Magic Missile has a complete card: the player's own cast settles it.
        var missile = CharacterPlayEngine.SpellSources(c.ActingCharacter).First(o => o.SpellId == "magic-missile" && o.Resource.StartsWith(MagicItems.ChargePrefix, StringComparison.Ordinal));
        Check.Throws<GameException>(() => SpellRecords.Cast(c, intent, missile.Id, "射向地精", new FixedDice(10)));
        return Task.CompletedTask;
    }

    public static Task BootsAndTheForge()
    {
        var (c, intent) = Setup();
        string self = c.ActingActorId;
        PartyAwards.Grant(c, intent, new("塔登的靴子", 0, [new(self, "boots-of-striding-and-springing", "", 1)]));
        var boots = c.ActingCharacter.Inventory.Single(i => i.Name == "跑跳之靴");
        var slow = c.ActingCharacter with { Inventory = [.. c.ActingCharacter.Inventory.Select(i => i.Id == boots.Id ? i with { Equipped = true } : i)] };
        int bare = BuildRuntime.Speed(c.ActingCharacter);
        Check.Equal(bare, BuildRuntime.Speed(slow)); // worn but not attuned
        slow = slow with { PlayState = slow.PlayState! with { Attunements = [new(boots.Id, boots.RulesId!)] } };
        Check.Equal(Math.Max(30, bare), BuildRuntime.Speed(slow));

        // The Forge of Spells: a plain weapon in hand becomes +1 for 1d12 hours, then plain again.
        var weapon = c.ActingCharacter.Inventory.First(i => PlayCatalog.Equipment(i.Id)?.WeaponCategory is { Length: > 0 });
        c.Character = PlayCatalog.SetEquipment(c.ActingCharacter, weapon.Id, true);
        var ch = c.ActingCharacter;
        Check.Equal(0, MagicItems.WeaponBonus(ch, weapon.Id));
        var told = MagicItems.Enhance(c, self, weapon.Id, 1, 1, 12, "在法术锻造炉的绿焰中沐浴一分钟", new FixedDice(5));
        Check.True(told.Summary.Contains("5 小时"));
        Check.Equal(1, MagicItems.WeaponBonus(c.ActingCharacter, weapon.Id));
        CharacterEngine.Advance(c, 5 * 3600);
        Check.Equal(0, MagicItems.WeaponBonus(c.ActingCharacter, weapon.Id));
        Check.Throws<GameException>(() => MagicItems.Enhance(c, self, boots.Id, 1, 1, 12, "靴子", new FixedDice(5)));
        return Task.CompletedTask;
    }

    public static Task AdventureMagicItemsAreValidated()
    {
        var doc = TestContent.Document with { Items = [.. TestContent.Document.Items, .. Items] };
        ContentValidator.Validate(doc);
        Check.Throws<GameException>(() => ContentValidator.Validate(doc with { Items = [new("bad", "坏", Magic: new("x", Base: "longsword", ArmorBonus: 9))] }));
        Check.Throws<GameException>(() => ContentValidator.Validate(doc with { Items = [new("bad", "坏", Magic: new("x", Spells: [new("magic-missile", 1)]))] }));
        Check.Throws<GameException>(() => ContentValidator.Validate(doc with { Items = [new("bad", "坏", Magic: new("x", Base: "no-such-thing"))] }));
        return Task.CompletedTask;
    }
}
