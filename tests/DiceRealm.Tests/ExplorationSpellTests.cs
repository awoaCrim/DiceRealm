using DiceRealm.Server.Domain;

namespace DiceRealm.Tests;

// Spells cast outside a fight settle from their cards, and what they lend lasts across a fight's start and end.
internal static class ExplorationSpellTests
{
    private static Campaign Party(Character me, Character friend)
    {
        var c = StandardCombatTests.Campaign(); c.Character = me;
        c.PartyMembers.Add(new() { Id = "friend0", TokenHash = "test-only", Character = friend });
        CharacterEngine.Sync(c); return c;
    }
    private static NaturalActions.Choice[] Spells(Campaign c) => NaturalActions.Choices(c).Where(a => a.Effect == "spell").ToArray();
    private static NaturalActions.Choice Cast(Campaign c, string prefix) => Spells(c).First(a => a.Label.StartsWith(prefix, StringComparison.Ordinal));
    private static void Do(Campaign c, NaturalActions.Choice spell, params int[] rolls) =>
        new CharacterPlayEngine(new RulesEngine(new StandardMarkTests.Script(rolls))).Resolve(c, new(Guid.NewGuid().ToString(), c.Version, "execute", spell.Key));

    public static Task BlessCarriesIntoTheFightAndBack()
    {
        var me = SpellCardTests.Caster("cleric", ["bless", "cure-wounds"], []);
        var c = Party(me, SpellCardTests.Caster("fighter", [], []));
        int slots = CharacterEngine.Value(c.Character!, "Spell Slots (1st)");
        var bless = Cast(c, "Bless / Test adventurer、"); Check.True(bless.Note.Contains("1d4"), bless.Note);
        Do(c, bless);
        Check.Equal(slots - 1, CharacterEngine.Value(c.Character!, "Spell Slots (1st)"));
        Check.Equal("bless", c.Character!.Concentration!.SpellId);
        foreach (var ch in new[] { c.Character!, c.PartyMembers[0].Character! })
            Check.True(ch.Effects!.Single(e => e.Id == "bless").Hold is { SourceId: "player", Mods.AttackDie: 4 }, ch.Name);
        // The fight takes Bless onto both units; when it ends, Bless goes back with the concentration's time left.
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 2, 1)); engine.Resolve(c, "combat.start", "");
        Check.True(c.Combat!.Units.Where(u => u.Team == "party").All(u => u.Standard!.Holds.Any(h => h.Action == "bless")));
        StandardCombatEngine.ValidateState(c);
        var foe = c.Combat.Units.Single(u => u.Team == "enemy"); foe.HitPoints = 0; foe.Standard!.Dead = true;
        engine.Resolve(c, "combat.end_turn", "");
        Check.Equal("victory", c.Combat.Status);
        var kept = c.Character!.Effects!.Single(e => e.Id == "bless");
        Check.Equal(c.Character.Concentration!.ExpiresAtSeconds, kept.ExpiresAtSeconds);
        Check.True(c.PartyMembers[0].Character!.Effects!.Any(e => e.Id == "bless"));
        // A minute on, the concentration and the blessing are both gone.
        CharacterEngine.Advance(c, 60);
        Check.True(c.Character.Concentration is null && !c.Character.Effects!.Any(e => e.Id == "bless") && !c.PartyMembers[0].Character!.Effects!.Any(e => e.Id == "bless"));
        return Task.CompletedTask;
    }
    public static Task CureWoundsHealsACompanion()
    {
        var me = SpellCardTests.Caster("cleric", ["cure-wounds"], []);
        var friend = SpellCardTests.Caster("fighter", [], []); friend = friend with { Name = "Bram", HitPoints = 1 };
        var c = Party(me, friend);
        // Only the wounded are offered healing.
        Check.True(!Spells(c).Any(a => a.Label.StartsWith("Cure Wounds / " + c.Character!.Name, StringComparison.Ordinal)));
        var cure = Cast(c, "Cure Wounds / " + friend.Name);
        Do(c, cure, 5, 6);
        int mod = CharacterEngine.Ability(c.Character!, "wisdom");
        Check.Equal(Math.Min(friend.MaxHitPoints, 1 + 5 + 6 + mod), c.PartyMembers[0].Character!.HitPoints);
        return Task.CompletedTask;
    }
    // Prayer of Healing: 2d8 and a Short Rest's benefits; not again for that creature before a Long Rest.
    public static Task PrayerOfHealingRests()
    {
        var me = HigherSpellTests.Leveled("cleric", 3, "prayer-of-healing");
        var friend = SpellCardTests.Caster("fighter", [], []); friend = friend with { Name = "Bram", HitPoints = 1,
            Resources = friend.Resources.Select(r => r.Name == "Second Wind" ? r with { Current = 0 } : r).ToArray() };
        var c = Party(me, friend);
        var prayer = Spells(c).First(a => a.Label.StartsWith("Prayer of Healing / ", StringComparison.Ordinal) && a.Label.Contains("Bram"));
        Do(c, prayer, 3, 4);
        var bram = c.PartyMembers[0].Character!;
        // 3 + 4 rolled, and Disciple of Life on top for a Life cleric.
        Check.True(bram.HitPoints >= 8 && bram.ShortRestDiceAvailable && CharacterEngine.Value(bram, "Second Wind") > 0 && bram.Effects!.Any(e => e.Id == "prayer-of-healing"),
            bram.HitPoints + " " + bram.ShortRestDiceAvailable + " " + string.Join(",", bram.Effects!.Select(e => e.Id)));
        c.PartyMembers[0].Character = bram with { HitPoints = 1 };
        Check.True(!Spells(c).Any(a => a.Label.StartsWith("Prayer of Healing / ", StringComparison.Ordinal) && a.Label.Contains("Bram")), "not again before a Long Rest");
        Check.True(!PlayResources.LongRest(bram).Effects!.Any(e => e.Id == "prayer-of-healing"), "a Long Rest clears it");
        return Task.CompletedTask;
    }
    // Heroes' Feast: the bowl is eaten with the feast, and each guest's Hit Point maximum rises by 11 for a day.
    public static Task HeroesFeastRaisesHitPoints()
    {
        var me = HigherSpellTests.Leveled("cleric", 11, "heroes-feast"); me = me with { Inventory = [.. me.Inventory, new("gem-encrusted-bowl", "Gem-Encrusted Bowl", 1, false)] };
        var friend = SpellCardTests.Caster("fighter", [], []) with { Name = "Bram" };
        var c = Party(me, friend);
        var feast = Spells(c).First(a => a.Label.StartsWith("Heroes' Feast / ", StringComparison.Ordinal) && a.Label.Contains("Bram"));
        Do(c, feast);
        var bram = c.PartyMembers[0].Character!;
        Check.True(bram.Effects!.Single(e => e.Id == "heroes-feast").Hold!.Mods is { MaxHp: 11 } && !c.Character!.Inventory.Any(i => i.Id == "gem-encrusted-bowl"),
            string.Join(",", bram.Effects!.Select(e => e.Id)));
        return Task.CompletedTask;
    }
    public static Task GuidanceAndBlessLendTheirDice()
    {
        var me = SpellCardTests.Caster("cleric", ["bless"], ["guidance"]);
        var c = Party(me, SpellCardTests.Caster("fighter", [], []) with { Name = "Bram" });
        var guide = Cast(c, "Guidance / Bram · Perception"); Do(c, guide);
        Check.True(c.PartyMembers[0].Character!.Effects!.Single(e => e.Id == "guidance").Hold!.Mods is { Guide: 4, GuideSkill: "Perception" });
        // Bram's own Perception check: d20 10, Guidance's d4 3; another skill gets nothing.
        c.ActingActorId = "friend0";
        var play = new CharacterPlayEngine(new RulesEngine(new StandardMarkTests.Script(10, 3, 10)));
        var looked = play.Resolve(c, new(Guid.NewGuid().ToString(), c.Version, "check", "skill:perception")).Check!;
        Check.True(looked.BonusRolls is [3] && looked.BonusSource.Contains("神导术") && looked.Total == 10 + looked.Modifier + 3, System.Text.Json.JsonSerializer.Serialize(looked));
        var climbed = play.Resolve(c, new(Guid.NewGuid().ToString(), c.Version, "check", "skill:athletics")).Check!;
        Check.True(climbed.BonusRolls is null or []);
        // Bless (replacing Guidance as the cleric's concentration) adds its die to saves.
        c.ActingActorId = "player";
        var bless = Cast(c, "Bless / "); Do(c, bless);
        Check.True(!c.PartyMembers[0].Character!.Effects!.Any(e => e.Id == "guidance"));
        var saved = new CharacterPlayEngine(new RulesEngine(new StandardMarkTests.Script(10, 2))).Resolve(c, new(Guid.NewGuid().ToString(), c.Version, "check", "save:wisdom")).Check!;
        Check.True(saved.BonusRolls is [2] && saved.BonusSource.Contains("祝福术"), System.Text.Json.JsonSerializer.Serialize(saved));
        return Task.CompletedTask;
    }
    // Saying it does not make it so: what nobody has or can still cast is told to the host beside the words.
    public static Task WhatNobodyHasIsTold()
    {
        var me = SpellCardTests.Caster("cleric", ["cure-wounds"], ["guidance"]);
        var c = Party(me, SpellCardTests.Caster("fighter", [], []) with { Name = "Bram" });
        string Told(string words) => DiceRealm.Server.Application.ClaimedMeans.Told(c, words);
        Check.True(Told("我把治疗药水灌进他嘴里").Contains("治疗药水，队伍身上没有"), Told("我把治疗药水灌进他嘴里"));
        Check.True(Told("我展开卷轴念出来").Contains("卷轴，队伍身上没有"));
        Check.True(Told("我朝他们丢一个火球术").Contains("火球术，队伍里没人会"), Told("我朝他们丢一个火球术"));
        Check.Equal("", Told("我按住伤口，对他施放疗伤术")); Check.Equal("", Told("我推门走进去"));
        // A companion's potion is a potion; a spent caster cannot cast.
        c.PartyMembers[0].Character = c.PartyMembers[0].Character! with { Inventory = [new Item("healing-draught", "治疗药水", 1, false, Magic: new("恢复 2d4+2 HP。", Potion: new(2, 4, 2)))] };
        Check.Equal("", Told("我把治疗药水灌进他嘴里"));
        var spent = PlayResources.Ensure(c.Character!);
        c.Character = spent with { Resources = spent.Resources!.Select(r => r.Name.StartsWith("Spell Slots", StringComparison.Ordinal) ? r with { Current = 0 } : r).ToArray() };
        Check.True(Told("对他施放疗伤术").Contains("疗伤术，现在没有法术位"), Told("对他施放疗伤术"));
        Check.Equal("", DiceRealm.Server.Application.ClaimedMeans.Told(c, "对他施放疗伤术", "岚音施放疗伤术（牧师），消耗1 环法术位 ×1：阿瓜恢复9HP。"));
        return Task.CompletedTask;
    }
    public static Task MageArmorEndsWithArmor()
    {
        var me = SpellCardTests.Caster("sorcerer", ["mage-armor"], []);
        var c = Party(me, SpellCardTests.Caster("fighter", [], []) with { Name = "Bram" });
        int dex = CharacterEngine.Ability(c.Character!, "dexterity");
        // Bram wears armor, so only the unarmored wizard can take it.
        Check.True(!Spells(c).Any(a => a.Label.StartsWith("Mage Armor / Bram", StringComparison.Ordinal)) ||
            !CharacterEngine.Armored(c.PartyMembers[0].Character!));
        var armor = Cast(c, "Mage Armor / " + c.Character!.Name); Do(c, armor);
        Check.Equal(13 + dex, c.Character!.ArmorClass);
        Check.True(c.Character.Concentration is null && c.Character.Effects!.Single(e => e.Id == "mage-armor").ExpiresAtSeconds == c.ElapsedSeconds - 6 + 8 * 3600);
        // Into a fight and out again, still on; donning armor ends it.
        var engine = new CombatEngine(new StandardMarkTests.Script(20, 2, 1)); engine.Resolve(c, "combat.start", "");
        Check.Equal(13 + dex, c.Combat!.Units.Single(u => u.Id == "player").ArmorClass);
        var foe = c.Combat.Units.Single(u => u.Team == "enemy"); foe.HitPoints = 0; foe.Standard!.Dead = true;
        engine.Resolve(c, "combat.end_turn", "");
        Check.True(c.Character!.Effects!.Any(e => e.Id == "mage-armor"));
        c.Character = c.Character with { Inventory = [.. c.Character.Inventory, new("chain-mail", "Chain Mail", 1, true)] }; CharacterEngine.Sync(c);
        Check.True(!c.Character!.Effects!.Any(e => e.Id == "mage-armor"));
        return Task.CompletedTask;
    }
    // A material with a cost must be the item (a pouch won't do) and a consumed one is used up; the same check holds in a fight.
    public static Task MaterialsGateTheCast()
    {
        var me = SpellCardTests.Caster("cleric", ["bless", "protection-from-evil-and-good"], []);
        var c = Party(me with { Inventory = [.. me.Inventory.Where(i => i.Id != "holy-symbol"), new("component-pouch", "Component Pouch", 1, false)] },
            SpellCardTests.Caster("fighter", [], []) with { Name = "Bram" });
        bool Offered(string name) => Spells(c).Any(a => a.Label.StartsWith(name + " / ", StringComparison.Ordinal));
        Check.True(!Offered("Bless") && !Offered("Protection from Evil and Good"));
        c.Character = c.Character! with { Inventory = [.. c.Character.Inventory, new("holy-symbol", "Holy Symbol", 1, false), new("holy-water", "Holy Water", 1, false)] };
        Check.True(Offered("Bless") && Offered("Protection from Evil and Good"));
        Do(c, Cast(c, "Protection from Evil and Good / Bram"));
        Check.True(!c.Character!.Inventory.Any(i => i.Id == "holy-water") && c.Character.Inventory.Any(i => i.Id == "holy-symbol") && !Offered("Protection from Evil and Good"));
        return Task.CompletedTask;
    }
}
