namespace DiceRealm.Server.Domain;

// Player weapon attacks: every simple and martial weapon of the build catalogue. Dice, properties and
// Mastery names come from the catalogue; damage type and range are the XPHB weapon table
// (checked against the local rules pack, "射程") and live here as data.
public sealed partial class StandardCombatEngine
{
    private sealed record WeaponProfile(string Id, string Name, int Dice, int Die, int Flat, string DamageType, string[] Properties, bool Ranged,
        bool TwoHands, int Normal, int Long)
    {
        public bool Finesse => Properties.Contains("F");
        public bool Thrown => Properties.Contains("T");
        public bool Ammunition => Properties.Contains("A");
        public bool Loading => Properties.Contains("LD");
        public bool Heavy => Properties.Contains("H");
        public int Reach => Properties.Contains("R") ? 10 : 5;
    }
    // Normal and long range in feet; 0 for a weapon that is only ever swung.
    private static readonly Dictionary<string, (string Type, int Normal, int Long)> WeaponData = new()
    {
        ["battleaxe"] = ("Slashing", 0, 0), ["blowgun"] = ("Piercing", 25, 100), ["club"] = ("Bludgeoning", 0, 0), ["dagger"] = ("Piercing", 20, 60),
        ["dart"] = ("Piercing", 20, 60), ["flail"] = ("Bludgeoning", 0, 0), ["glaive"] = ("Slashing", 0, 0), ["greataxe"] = ("Slashing", 0, 0),
        ["greatclub"] = ("Bludgeoning", 0, 0), ["greatsword"] = ("Slashing", 0, 0), ["halberd"] = ("Slashing", 0, 0), ["hand-crossbow"] = ("Piercing", 30, 120),
        ["handaxe"] = ("Slashing", 20, 60), ["heavy-crossbow"] = ("Piercing", 100, 400), ["javelin"] = ("Piercing", 30, 120), ["lance"] = ("Piercing", 0, 0),
        ["light-crossbow"] = ("Piercing", 80, 320), ["light-hammer"] = ("Bludgeoning", 20, 60), ["longbow"] = ("Piercing", 150, 600), ["longsword"] = ("Slashing", 0, 0),
        ["mace"] = ("Bludgeoning", 0, 0), ["maul"] = ("Bludgeoning", 0, 0), ["morningstar"] = ("Piercing", 0, 0), ["musket"] = ("Piercing", 40, 120),
        ["pike"] = ("Piercing", 0, 0), ["pistol"] = ("Piercing", 30, 90), ["psychic-blade"] = ("Psychic", 0, 0), ["quarterstaff"] = ("Bludgeoning", 0, 0),
        ["rapier"] = ("Piercing", 0, 0), ["scimitar"] = ("Slashing", 0, 0), ["shortbow"] = ("Piercing", 80, 320), ["shortsword"] = ("Piercing", 0, 0),
        ["sickle"] = ("Slashing", 0, 0), ["sling"] = ("Bludgeoning", 30, 120), ["spear"] = ("Piercing", 20, 60), ["staff"] = ("Bludgeoning", 0, 0),
        ["trident"] = ("Piercing", 20, 60), ["war-pick"] = ("Piercing", 0, 0), ["warhammer"] = ("Bludgeoning", 0, 0), ["whip"] = ("Slashing", 0, 0),
        ["wooden-staff"] = ("Bludgeoning", 0, 0)
    };
    // Ammunition is spent from the inventory: loose pieces first, then one bundle is opened.
    private static readonly Dictionary<string, (string One, string Bundle, int Size)> AmmunitionItems = new()
    {
        ["shortbow"] = ("arrow", "arrows-20", 20), ["longbow"] = ("arrow", "arrows-20", 20),
        ["light-crossbow"] = ("bolt", "bolts-20", 20), ["hand-crossbow"] = ("bolt", "bolts-20", 20), ["heavy-crossbow"] = ("bolt", "bolts-20", 20),
        ["blowgun"] = ("needle", "needles-50", 50), ["sling"] = ("sling-bullet", "sling-bullets-20", 20),
        ["musket"] = ("firearm-bullet", "firearm-bullets-10", 10), ["pistol"] = ("firearm-bullet", "firearm-bullets-10", 10)
    };
    // How far the unit's ready weapon strikes, in feet: melee reach, and for a ranged or thrown weapon its
    // normal and long range (0 when it has none). Null without a weapon in hand.
    public static WeaponReach? Strike(Campaign c, CombatUnit u) => c.Combat is null || Npc(u) ? null :
        Weapon(c, u) is { } w ? new(w.Ranged ? 0 : w.Reach, w.Normal, w.Long) : null;
    private static WeaponProfile? Weapon(Campaign c, CombatUnit u)
    {
        if (Npc(u)) return null;
        var ch = PartyEngine.CharacterFor(c, u.Id); var loadout = EquipmentLoadout.Read(ch);
        return PlayCatalog.ActiveWeapon(ch) is { } selected ? Profile(ch, selected.Id, EquipmentLoadout.TwoHands(loadout, loadout.ActiveSet)) : null;
    }
    private static WeaponProfile? Profile(Character ch, string id, bool twoHands)
    {
        if (!WeaponData.TryGetValue(MagicItems.BaseId(id), out var data)) return null;
        var equipment = PlayCatalog.Equipment(id)!;
        if (equipment.Properties.Contains("2H") && EquipmentLoadout.Shield(ch)) return null;
        var damage = (twoHands ? EquipmentLoadout.Damage(ch, equipment) : equipment.Damage).Split('d');
        // A flat "1" (Blowgun) has no dice. A monk may roll the Martial Arts die with a monk weapon.
        int die = damage.Length == 2 ? int.Parse(damage[1]) : 0;
        if (damage[0] == "1" && die > 0 && MonkWeapon(equipment) && MartialArts(ch)) die = Math.Max(die, MartialArtsDie(ch));
        return new(id, MagicItems.Find(ch, id)?.Name ?? equipment.Name, damage.Length == 2 ? int.Parse(damage[0]) : 0, die, damage.Length == 2 ? 0 : int.Parse(damage[0]), data.Type, equipment.Properties, equipment.Kind == "R",
            twoHands, data.Normal, data.Long);
    }
    private static int ReachFeet(Campaign c, CombatUnit u) => Npc(u) ? StandardMonsters.Reach(BoardCombat.EnemyProfile(c, u)) : Weapon(c, u) is { Ranged: false } w ? w.Reach : 5;
    private static bool CanMelee(Campaign c, CombatUnit a, CombatUnit z) => Able(a) && !z.Withdrawn && !Body(z).Dead && ReachFeet(c, a) > 0 &&
        (Npc(a) || Weapon(c, a) is { Ranged: false }) && CombatGeometry.Reach(Board(c), a, z, ReachFeet(c, a));
    // "melee", "ranged" (a ranged weapon), "thrown" (a melee weapon thrown out of its reach) or "" when the target is out of reach and range.
    private static string AttackMode(Campaign c, CombatUnit p, CombatUnit z, WeaponProfile w)
    {
        var b = Board(c);
        if (!w.Ranged && CombatGeometry.Reach(b, p, z, w.Reach)) return "melee";
        bool aimed = w.Long > 0 && CombatGeometry.Distance(p, z) <= w.Long && Sees(c, p, z) && CombatGeometry.Cover(b, p, z) != 99;
        return !aimed ? "" : w.Ranged ? "ranged" : w.Thrown ? "thrown" : "";
    }
    // What a bundle of ammunition holds, for the bag to count in pieces.
    public static (string One, int Size)? AmmunitionIn(string bundle) => AmmunitionItems.Values.Where(x => x.Bundle == bundle).Select(x => ((string, int)?)(x.One, x.Size)).FirstOrDefault();
    // The bundle a loose piece of ammunition comes out of: opening one is not a gain.
    public static string? AmmunitionBundle(string one) => AmmunitionItems.Values.Where(x => x.One == one).Select(x => x.Bundle).FirstOrDefault();
    private static int Quantity(Character ch, string id) => ch.Inventory.Where(i => i.Id == id).Sum(i => i.Quantity);
    private static int Ammunition(Character ch, WeaponProfile w) => AmmunitionItems[MagicItems.BaseId(w.Id)] is var (one, bundle, size) ? Quantity(ch, one) + Quantity(ch, bundle) * size : 0;
    private static Character SpendAmmunition(Character ch, WeaponProfile w)
    {
        var (one, bundle, size) = AmmunitionItems[MagicItems.BaseId(w.Id)];
        var items = ch.Inventory.ToList();
        int loose = items.FindIndex(i => i.Id == one && i.Quantity > 0);
        if (loose >= 0) items[loose] = items[loose] with { Quantity = items[loose].Quantity - 1 };
        else
        {
            int pack = items.FindIndex(i => i.Id == bundle && i.Quantity > 0);
            items[pack] = items[pack] with { Quantity = items[pack].Quantity - 1 };
            int opened = items.FindIndex(i => i.Id == one);
            if (opened >= 0) items[opened] = items[opened] with { Quantity = items[opened].Quantity + size - 1 };
            else items.Add(new(one, PlayCatalog.Equipment(one)!.Name, size - 1, false));
        }
        return ch with { Inventory = items.Where(i => i.Quantity > 0).ToArray() };
    }
    private static string AmmunitionBlock(Character ch, WeaponProfile w)
    {
        if (!w.Ammunition) return "";
        if (Ammunition(ch, w) == 0) return "没有" + PlayCatalog.Equipment(AmmunitionItems[MagicItems.BaseId(w.Id)].One)!.Name + "可用。";
        return !w.Properties.Contains("2H") && EquipmentLoadout.Held(ch).Length > 1 ? "装填单手武器需要一只空手。" : "";
    }
    // A thrown weapon leaves the hand and lands in the target's space, exactly like a dropped weapon.
    private static Character ThrowWeapon(Campaign c, CombatUnit p, CombatUnit target, Character ch, bool offhand = false)
    {
        var (slot, item) = EquipmentLoadout.Held(ch).First(h => h.Slot.EndsWith(offhand ? "-off" : "-main", StringComparison.Ordinal));
        Body(p).DroppedItems = [.. Body(p).DroppedItems, new(item.Id, target.X, target.Y, ch.PlayState?.Loadout is null ? null : slot)];
        return EquipmentLoadout.Commit(ch, EquipmentLoadout.Set(EquipmentLoadout.Read(ch), slot, ""));
    }
    // The chance to hit the page shows on pointing at a target, from the same setup and AC the roll will use:
    // d20 + modifier against AC, a natural 20 always hits and a natural 1 always misses.
    public static ActionChoice[] WithOdds(Campaign c, ActionChoice[] choices) => !IsStandard(c) || c.Combat is not { Status: "active" } b || b.Units.All(u => u.Id != c.ActingActorId) ? choices
        : choices.Select(a => HitChance(c, Unit(c, c.ActingActorId), a) is { } odds ? a with { HitChance = c.HidesOdds && !PartyEngine.IsHost(c) ? null : odds.Percent, HitWhy = odds.Why, Damage = odds.Damage ?? a.Damage, Edge = odds.Mode == "normal" ? null : odds.Mode, EdgeWhy = odds.EdgeWhy } : a).ToArray();
    private static (int Percent, string Why, string? Damage, string Mode, string? EdgeWhy)? HitChance(Campaign c, CombatUnit p, ActionChoice a)
    {
        if (a.Details?.UnavailableReason is { Length: > 0 }) return null;
        CombatUnit? Foe(string id) => Board(c).Units.FirstOrDefault(u => u.Id == id && u.Id != p.Id);
        (int, string, string?, string, string?)? Weapon(string id, string how, SheetSpellOption? spell = null)
        {
            if (Foe(id) is not { } z) return null;
            var s = SetUpAttack(c, p, z, null, how, spell); var w = s.Profile!;
            var (percent, why, _, mode, edge) = Chance(z, s.Modifier, s.Favoring, s.Hampering);
            int from = how is "cleave" or "offhand" ? Math.Min(s.Ability, s.DamageModifier) : s.Ability, rest = s.DamageModifier - from;
            return (percent, why, $"{(w.Dice > 0 ? $"{w.Dice}d{w.Die}" : "")}{(s.DamageModifier != 0 || w.Dice == 0 ? s.DamageModifier.ToString(w.Dice > 0 ? "+0;-0" : "0") : "")} {w.DamageType}伤害" +
                (rest != 0 ? $"（属性{from:+0;-0;0}，其他{rest:+0;-0}）" : ""), mode, edge);
        }
        (int Percent, string Why, string? Damage, string Mode, string? EdgeWhy) Chance(CombatUnit z, int modifier, string[] favoring, string[] hampering)
        {
            var (mode, edge) = RulesEngine.Edge(favoring, hampering);
            double one = Math.Clamp(21 - (Armor(c, p, z) - modifier), 1, 19) / 20.0;
            string cover = CombatGeometry.Cover(Board(c), p, z) switch { 2 => " · 目标半掩护", 5 => " · 目标四分之三掩护", _ => "" };
            return ((int)Math.Round(100 * (mode == "normal" ? one : mode == "advantage" ? 1 - (1 - one) * (1 - one) : one * one)), $"d20{modifier:+0;-0;+0}{cover}", null, mode, edge);
        }
        switch (a.Kind)
        {
            case "combat.attack": return Weapon(a.Target.StartsWith("mastery/", StringComparison.Ordinal) ? a.Target[8..] : a.Target, "");
            case "combat.react" when a.Target is "attack" or "attack/mastery": return Board(c).Standard!.Wait is { } wait ? Weapon(wait.TargetId, "") : null;
            case "combat.unarmed" or "combat.martial_arts" or "combat.flurry": return Weapon(a.Target, "unarmed");
            case "combat.offhand": return Weapon(a.Target, "offhand");
            case "combat.cleave": return Weapon(a.Target, "cleave");
            case "combat.cast":
                if (CastOptions(c, p).FirstOrDefault(o => o.Key == a.Target) is not { Sustain: false } cast || Card(cast.Source.SpellId) is not { } card) return null;
                if (card.Weapon is { Strike: true }) return Weapon(cast.TargetId, "", cast.Source);
                return card.Attack != "" && card.Darts == 0 && Foe(cast.TargetId) is { } foe && SpellAttackOdds(c, p, foe, PartyEngine.CharacterFor(c, p.Id), cast.Source, card) is var odds
                    ? Chance(foe, odds.Modifier, odds.Favoring, odds.Hampering) : null;
            default: return null;
        }
    }
    private static (ActionChoice Choice, string Reason)[] AttackOptions(Campaign c, CombatUnit p)
    {
        var w = Weapon(c, p); var b = Board(c); var result = new List<(ActionChoice, string)>();
        bool volley = w is not null && Volleying(c, p, w);
        if (w is null || !Able(p) || !(p.ActionAvailable || Body(p).AttacksRemaining > 0 || volley)) return [];
        var ch = PartyEngine.CharacterFor(c, p.Id);
        string cost = volley ? $"法术给的攻击 ×1（还剩{Turn(p).Volley}）" : Body(p).AttacksRemaining > 0 ? "本次 Attack 动作剩余攻击 ×1" : "1 个 Attack 动作（逐次选择攻击目标）";
        foreach (var z in b.Units.Where(u => Enemy(u) && !u.Withdrawn && !Body(u).Dead && PresentedTarget(c, p, u)))
        {
            string mode = AttackMode(c, p, z, w); if (mode == "") continue;
            if (mode == "melee")
            {
                result.Add((Choice("combat.attack", z.Id, w.Name + " / " + z.Name, z.Name, cost,
                    "基本武器攻击；由当前装备、熟练及特性计算，可选精通另选。" + CoverText(b, p, z)), ""));
                if (OptionalMastery(c, p, z)) result.Add((Choice("combat.attack", "mastery/" + z.Id, w.Name + " + 精通 / " + z.Name, z.Name, cost, MasteryNote(c, p) + CoverText(b, p, z)), ""));
                continue;
            }
            int distance = CombatGeometry.Distance(p, z);
            string note = (mode == "ranged" ? "远程攻击" : "投掷攻击，武器掷出后落在目标所在格，可走到该格拾回") + $"：距离{distance}尺，射程{w.Normal}/{w.Long}尺" +
                (distance > w.Normal ? "，超出正常射程，劣势" : "") + (RangedThreatened(c, p) ? "；5尺内有能看见你的敌人，劣势" : "") +
                (w.Loading ? "；Loading：每个动作只能射一次" : "") + "。" + CoverText(b, p, z);
            string reason = volley ? "" : AmmunitionBlock(ch, w);
            string label = w.Name + " / " + z.Name;
            var choice = Choice("combat.attack", z.Id, label, z.Name, cost + (volley ? "；法术变出弹药" : w.Ammunition ? $"；消耗1份弹药（现有{Ammunition(ch, w)}）" : ""), note);
            result.Add((reason == "" ? choice : choice with { Details = choice.Details! with { UnavailableReason = reason } }, reason));
            if (reason == "" && OptionalMastery(c, p, z)) result.Add((Choice("combat.attack", "mastery/" + z.Id, w.Name + " + 精通 / " + z.Name, z.Name, choice.Details!.Cost, MasteryNote(c, p) + note), ""));
        }
        // Nobody to strike: the weapon is still offered, closed, so the player sees why it cannot be used.
        if (result.Count == 0)
        {
            string none = w.Normal > 0 ? "射程内没有能攻击的敌人" : "触及范围内没有敌人，先移动到敌人身边";
            var idle = Choice("combat.attack", "", w.Name, "", cost, "");
            result.Add((idle with { Details = idle.Details! with { UnavailableReason = none } }, none));
        }
        const string grounded = "倒在地上起不来，先挣脱或等下个回合";
        return result.Select(r => Down(p) ? (r.Item1 with { Subject = w.Id, Name = w.Name, Details = r.Item1.Details! with { UnavailableReason = grounded } }, grounded) : (r.Item1 with { Subject = w.Id, Name = w.Name }, r.Item2)).ToArray();
    }
    // Swift Quiver: attacks of its casting left this turn, with one of its weapons in hand.
    private static bool Volleying(Campaign c, CombatUnit p, WeaponProfile w) => Turn(p).Volley > 0 &&
        ConcentrationEffects.Current(c, PartyEngine.CharacterFor(c, p.Id)) is { } held && Card(held.SpellId)?.Volley is { } v && v.Weapons.Contains(MagicItems.BaseId(w.Id));
    // Choices shown closed with their reason (no ammunition, no free hand); never executable.
    public static ActionChoice[] ClosedChoices(Campaign c) => Choices(c).Any(a => a.Kind == "combat.end_turn") ?
        AttackOptions(c, Unit(c, c.ActingActorId)).Where(o => o.Reason != "").Select(o => o.Choice).ToArray() : [];

    // 2024: you can equip or unequip one weapon as part of each attack of the Attack action. The switch
    // between the two prepared sets (or drawing another carried weapon) counts as one such change and is
    // free once between attacks; putting a shield on or off is a Utilize action.
    private const string FreeWeapon = "Attack 动作中的一次免费装备或收起；下一次攻击后可再换";
    private static bool FreeChange(CombatUnit p) => !Body(p).WeaponSwitched && (p.ActionAvailable || Body(p).AttacksRemaining > 0);
    private static ActionChoice[] SwitchChoices(Campaign c, CombatUnit p)
    {
        var ch = PartyEngine.CharacterFor(c, p.Id); var loadout = EquipmentLoadout.Read(ch); var result = new List<ActionChoice>();
        bool free = FreeChange(p);
        bool utilize = p.ActionAvailable && Body(p).AttacksRemaining == 0;
        string main = loadout.ActiveSet + "-main";
        foreach (var option in EquipmentLoadout.View(ch, "", Body(p).DroppedItems).Options.Where(o => o.Available &&
            (o.Key.StartsWith("set:", StringComparison.Ordinal) && EquipmentLoadout.Id(loadout, o.Key[4..] + "-main") != "" || o.Key.StartsWith("assign:" + main + ":", StringComparison.Ordinal) &&
             PlayCatalog.Equipment(o.ItemId)?.WeaponCategory is { Length: > 0 } || o.Key.StartsWith("assign:" + loadout.ActiveSet + "-off:", StringComparison.Ordinal) &&
             PlayCatalog.Equipment(o.ItemId) is { WeaponCategory.Length: > 0 } light && light.Properties.Contains("L"))))
        {
            if (option.Seconds > 0 ? !utilize : !free) continue;
            result.Add(Choice("combat.switch", option.Key, "换装 / " + option.Label, p.Name,
                option.Seconds > 0 ? "1 个 Utilize 动作（穿脱盾牌）" : FreeWeapon,
                "只改变手持的武器组合，不攻击。", option.Seconds > 0 ? "action" : "free"));
        }
        return result.ToArray();
    }
    private void Switch(Campaign c, CombatUnit p, string key)
    {
        var ch = PartyEngine.CharacterFor(c, p.Id);
        var option = EquipmentLoadout.View(ch, "", Body(p).DroppedItems).Options.Single(o => o.Key == key);
        PartyEngine.SetCharacter(c, p.Id, EquipmentLoadout.Apply(ch, key, "", Body(p).DroppedItems).Character);
        CharacterEngine.Sync(c);
        if (option.Seconds > 0) p.ActionAvailable = false; else Body(p).WeaponSwitched = true;
        Add(c, "combat.switch", p.Id, p.Name + "换装：" + option.Label + (option.Seconds > 0 ? "，消耗 Utilize 动作。" : "，作为 Attack 动作的一部分。"),
            displayText: p.Name + "调整手中的武器。");
    }
}
