namespace DiceRealm.Server.Domain;

// Class, species and weapon features of the player side: what a turn offers beyond the basic actions.
public sealed partial class StandardCombatEngine
{
    public static readonly string[] FeatureKinds = ["combat.rage", "combat.reckless", "combat.unarmed", "combat.shove", "combat.offhand", "combat.cleave",
        "combat.martial_arts", "combat.flurry", "combat.patient_defense", "combat.step_of_the_wind", "combat.cunning", "combat.steady_aim", "combat.lay_on_hands",
        "combat.healing_hands", "combat.potion", "combat.help", "combat.innate_sorcery", "combat.adrenaline_rush", "combat.escape", "combat.inspire", "combat.channel", "combat.hide", "combat.ready", "combat.maneuver", "combat.topple"];

    private static StandardTurn Turn(CombatUnit u) => Body(u).Turn ?? new();
    private static void SetTurn(CombatUnit u, Func<StandardTurn, StandardTurn> change)
    {
        var next = change(Turn(u)); Body(u).Turn = next == new StandardTurn() ? null : next;
    }
    private static int Level(Character ch, string id) => NaturalActions.ClassLevel(ch, id);
    private static bool Subclass(Character ch, string id, int level) => ch.Advancement?.Classes.Any(s => s.SubclassId == id && s.Level >= level) == true;
    private static bool Raging(CombatUnit u) => Body(u).RageTurnEnds > 0;
    private static int RageDamage(Character ch) => Level(ch, "barbarian") >= 16 ? 4 : Level(ch, "barbarian") >= 9 ? 3 : 2;
    private static int CriticalFrom(Character ch) => Subclass(ch, "fighter:champion", 15) ? 18 : Subclass(ch, "fighter:champion", 3) ? 19 : 20;
    private static bool Halfling(Character ch) => ch.Build?.SpeciesId == "halfling";
    private static bool InnateSorcery(Campaign c, Character ch) => (ch.Effects ?? []).Any(e => e.Id == "innate-sorcery" && e.ExpiresAtSeconds > c.ElapsedSeconds);
    private static Item[] HeldWeapons(Character ch) => EquipmentLoadout.Held(ch).Select(h => h.Item).Where(i => PlayCatalog.Equipment(i.Id)?.WeaponCategory is { Length: > 0 }).ToArray();

    // What the acting seat chose to spend on the roll it confirmed (Campaign.RollUse, RollAids): a Luck Point's Advantage
    // before the d20, the rest after a failure. Only the seat's own first d20 of that request takes it.
    private static bool Own(Campaign c, CombatUnit u) => !Npc(u) && u.Id == c.ActingActorId && c.RollUse.Length > 0;
    private static bool Lucky(Campaign c, CombatUnit u) => Own(c, u) && c.RollUse.Contains(RollAids.Luck);
    private DiceCheck Aided(Campaign c, CombatUnit u, DiceCheck check, bool naturals = false)
    {
        if (!Own(c, u)) return check;
        var use = RollAids.Take(c);
        var aided = RollAids.Finish(c, u.Id, check, use, new RulesEngine(dice), naturals);
        if (aided.Rerolled is { } before)
            Add(c, "heroic_inspiration", u.Id, $"英雄激励：重掷 d20 {string.Join("/", before)} → {string.Join("/", aided.Rolls)}，采用新结果。", displayText: u.Name + "凭英雄激励重掷了一次。");
        return aided;
    }

    // Halfling Luck rerolls a natural 1 once and keeps the new roll.
    private int D20(Campaign c, CombatUnit u)
    {
        int roll = Roll(20);
        if (roll != 1 || Npc(u) || !Halfling(PartyEngine.CharacterFor(c, u.Id))) return roll;
        roll = Roll(20);
        Add(c, "halfling_luck", u.Id, $"半身人幸运：自然1重掷为{roll}，必须采用新结果。", displayText: u.Name + "凭半身人幸运重掷了自然1。");
        return roll;
    }
    private void RelentlessEndurance(Campaign c, CombatUnit u)
    {
        if (Npc(u) || CharacterEngine.Value(PartyEngine.CharacterFor(c, u.Id), "Relentless Endurance") == 0) return;
        Spend(c, u, "Relentless Endurance", 1); u.HitPoints = 1;
        Add(c, "relentless_endurance", u.Id, "Relentless Endurance：降至1HP而非0，长休后恢复。", displayText: u.Name + "咬牙撑住，没有倒下。");
    }
    private static void Spend(Campaign c, CombatUnit u, string resource, int amount)
    {
        var ch = PartyEngine.CharacterFor(c, u.Id);
        PartyEngine.SetCharacter(c, u.Id, MagicItems.Spend(ch, resource, amount));
    }
    private static bool SaveAdvantage(Campaign c, CombatUnit u, string ability) =>
        ability == "dexterity" && u.Dodging && Able(u) && Speed(c, u) > 0 || ability == "strength" && Raging(u) || Frenzied(c, u);

    // ── the strike ──
    private static bool MonkWeapon(BuildEquipment e) => e.Kind != "R" && (e.WeaponCategory == "simple" || e.WeaponCategory == "martial" && e.Properties.Contains("L"));
    // Martial Arts: no armor, no shield and nothing but monk weapons in hand.
    private static bool MartialArts(Character ch) => Level(ch, "monk") > 0 && !BuildRuntime.Armored(ch) && !EquipmentLoadout.Shield(ch) &&
        HeldWeapons(ch).All(i => MonkWeapon(PlayCatalog.Equipment(i.Id)!));
    private static int MartialArtsDie(Character ch) => Level(ch, "monk") switch { >= 17 => 12, >= 11 => 10, >= 5 => 8, _ => 6 };
    private static WeaponProfile Unarmed(Campaign c, CombatUnit u)
    {
        var ch = PartyEngine.CharacterFor(c, u.Id);
        int die = Math.Max(MartialArts(ch) ? MartialArtsDie(ch) : 0, Math.Max(Feat(ch, "unarmed-fighting") ? EquipmentLoadout.Held(ch).Length == 0 ? 8 : 6 : 0, Feat(ch, "tavern-brawler") ? 4 : 0));
        return new("unarmed", "徒手打击", die > 0 ? 1 : 0, die, die > 0 ? 0 : 1, "Bludgeoning", [], false, false, 0, 0);
    }
    // The Light weapon held in the other hand.
    private static WeaponProfile? OffhandWeapon(Campaign c, CombatUnit u)
    {
        var ch = PartyEngine.CharacterFor(c, u.Id);
        return EquipmentLoadout.Held(ch).FirstOrDefault(h => h.Slot.EndsWith("-off", StringComparison.Ordinal)).Item is { } item &&
            PlayCatalog.Equipment(item.Id) is { WeaponCategory.Length: > 0 } e && e.Properties.Contains("L") ? Profile(ch, item.Id, false) : null;
    }
    private static string AttackAbility(Character ch, CombatUnit u, WeaponProfile w)
    {
        bool choice = w.Finesse || MartialArts(ch) && (w.Id == "unarmed" || MonkWeapon(PlayCatalog.Equipment(w.Id)!));
        if (!choice) return w.Ranged ? "dexterity" : "strength";
        // Rage and Reckless Attack only help Strength attacks.
        int strength = CharacterEngine.Ability(ch, "strength") + (Raging(u) ? RageDamage(ch) : 0) + (Turn(u).Reckless ? 4 : 0);
        return strength >= CharacterEngine.Ability(ch, "dexterity") ? "strength" : "dexterity";
    }
    private static string CreatureType(Campaign c, CombatUnit z) => Npc(z) ? BoardCombat.EnemyProfile(c, z).Stats?.Type ?? "" : "humanoid";
    private static StandardExtra[]? FeatureDamage(Campaign c, CombatUnit a, CombatUnit z, Character ch, WeaponProfile w, AttackRoll roll, bool strength)
    {
        var extra = new List<StandardExtra>(); int rogue = Level(ch, "rogue"), barbarian = Level(ch, "barbarian"); bool own = Board(c).ActiveActorId == a.Id;
        // A magic weapon's own extra damage, against the creature types its data names.
        foreach (var d in MagicItems.Damage(ch, w.Id, CreatureType(c, z))) extra.Add(new(w.Name, d.Dice, d.Die, 0, d.Type));
        if (rogue > 0 && !Turn(a).Sneak && w.Id != "unarmed" && (w.Finesse || w.Ranged) && (roll.Mode == "advantage" || roll.Mode == "normal" &&
            Board(c).Units.Any(u => u.Id != a.Id && !Opposed(u, a) && Able(u) && CombatGeometry.Distance(u, z) <= 5)))
        {
            extra.Add(new("偷袭", (rogue + 1) / 2, 6, 0, w.DamageType)); SetTurn(a, t => t with { Sneak = true });
        }
        if (own && Raging(a) && Turn(a).Reckless && strength && !Turn(a).Frenzy && Subclass(ch, "barbarian:berserker", 3))
        {
            extra.Add(new("狂乱", RageDamage(ch), 6, 0, w.DamageType)); SetTurn(a, t => t with { Frenzy = true });
        }
        if (own && Raging(a) && !Turn(a).Fury && Subclass(ch, "barbarian:zealot", 3))
        {
            extra.Add(new("神圣狂怒", 1, 6, barbarian / 2, "Radiant")); SetTurn(a, t => t with { Fury = true });
        }
        extra.AddRange(HoldExtras(a, z, w.Id, !w.Ranged, w.DamageType));
        return extra.Count == 0 ? null : extra.ToArray();
    }
    // Forced movement straight away: no Opportunity Attacks, stopped by obstacles and other creatures.
    // A pull moves the target toward the source, stopping beside it.
    private void Push(Campaign c, CombatUnit a, CombatUnit z, int cells, string kind, string source, bool pull = false)
    {
        var b = Board(c); int dx = Math.Sign(z.X - a.X) * (pull ? -1 : 1), dy = Math.Sign(z.Y - a.Y) * (pull ? -1 : 1), moved = 0; bool over = false;
        for (; moved < cells && !(over = CombatGeometry.Inside(b, z.X + dx, z.Y + dy) && Ground(b, z.X + dx, z.Y + dy) == "gap" && !Airborne(c, z)) && CombatGeometry.Steps(b, z).Contains((z.X + dx, z.Y + dy)) && !(pull && Math.Max(Math.Abs(z.X - a.X), Math.Abs(z.Y - a.Y)) <= 1); moved++)
        { z.X += dx; z.Y += dy; }
        if (moved > 0)
        {
            // A route planned from the old place no longer connects.
            c.StandardCombatFlow!.Steps.RemoveAll(s => s.ActorId == z.Id && s.Kind is "move" or "retreat");
            EncounterConcealment.RefreshSight(c, b);
        }
        Add(c, kind, a.Id, $"{source}：{z.Name}被{(pull ? "拉近" : "推离")}{moved * 5}尺" + (moved > 0 ? $"至({z.X},{z.Y})。" : "，没有移动。"), target: z.Id,
            displayText: moved > 0 ? a.Name + "将" + z.Name + (pull ? "拉近" : "推开") + moved * 5 + "尺。" : over ? a.Name + "把" + z.Name + "推出了边缘。" : z.Name + "没有被推动。");
        if (over) Falls(c, z, a.Id);
        else if (moved > 0) Scorched(c, z, "跌进");
    }

    // ── after a hit, before its damage ──
    // A Bonus Action spell cast right after the hit (a card with Time "after-hit") rides it as Spell.
    private sealed record Rider(ActionChoice Choice, string Resource, StandardExtra? Extra, CastChoice? Spell = null, Maneuver? Maneuver = null);
    private static Rider[] RiderOptions(Campaign c, CombatUnit p, StandardCombatStep step)
    {
        var ch = PartyEngine.CharacterFor(c, p.Id); var strike = step.Strike!; var z = Unit(c, step.TargetId); var result = new List<Rider>();
        bool Saves(string ability) => ability == "" || !Npc(z) || StandardMonsters.Save(BoardCombat.EnemyProfile(c, z), ability) is not null;
        if (Board(c).ActiveActorId == p.Id && p.BonusActionAvailable && !Raging(p))
            foreach (var s in CharacterPlayEngine.SpellSources(ch).Where(s => Card(s.SpellId) is { Time: "after-hit" } card && Fits(card, strike) && (strike.Roll.Hit || card.Trigger == "ranged-attack") && s.Available && s.Ability != "" &&
                (s.Resource == "" || s.Remaining > 0) && !s.Id.EndsWith("/feature", StringComparison.Ordinal) && SpellComponents(c, ch, s)))
            {
                var card = Card(s.SpellId)!; int slot = SlotLevel(s.Resource);
                if (SlotTaken(c, p, s.Resource) || !Saves(card.Save) || !Saves(card.RepeatSave)) continue;
                var extra = HitExtra(c, card, slot, z); string key = "rider/" + SpellKey(s.Id, z.Id)[6..];
                result.Add(new(Choice("combat.react", key, card.Label + (extra is { } x ? $" · {x.Dice}d{x.Die} {x.DamageType}" : card.Replaces ? $" · {card.Damage[0].Count + (card.Upcast.FirstOrDefault()?.Count ?? 0) * Above(card, slot)}d{card.Damage[0].Die} {card.Damage[0].Type}" : "") + (slot > 0 ? "（" + slot + "环）" : "（免费次数）"), z.Name,
                    "1附赠动作；" + (s.Resource == "" ? "此来源无资源消耗" : MagicItems.Spent(s)), AfterHitText(card, s, slot, extra)), s.Resource, extra, new(key, s, z.Id, slot, true)));
            }
        if (strike.Roll.Hit && CharacterEngine.Value(ch, "Giant Ancestry") > 0 && !(strike.Extra ?? []).Any(e => e.Source == "Giant Ancestry"))
            switch (ch.Build?.Selections.SingleOrDefault(s => s.Key == "species:goliath/ancestry")?.Values.FirstOrDefault())
            {
                case "fire": result.Add(new(Choice("combat.react", "rider/fire", "烈火灼烧 · 1d10 火焰", z.Name, "Giant Ancestry ×1", "本次命中附加火焰伤害。"), "Giant Ancestry", new("烈火灼烧", 1, 10, 0, "Fire", Source: "Giant Ancestry"))); break;
                case "frost": result.Add(new(Choice("combat.react", "rider/frost", "寒霜刺骨 · 1d6 寒冷", z.Name, "Giant Ancestry ×1", "本次命中附加寒冷伤害，目标速度减10尺至你的下回合开始。"), "Giant Ancestry", new("寒霜刺骨", 1, 6, 0, "Cold", Source: "Giant Ancestry"))); break;
                case "hill" when !Body(z).Conditions.Contains("Prone"): result.Add(new(Choice("combat.react", "rider/hill", "山丘撼击 · 倒地", z.Name, "Giant Ancestry ×1", "目标倒地。"), "Giant Ancestry", null)); break;
            }
        result.AddRange(ManeuverRiders(c, p, ch, strike, z));
        return result.ToArray();
    }
    private void UseRider(Campaign c, CombatUnit p, StandardCombatStep step, string key)
    {
        var rider = RiderOptions(c, p, step).Single(o => o.Choice.Target == key); var z = Unit(c, step.TargetId);
        if (rider.Maneuver is { } maneuver) { UseManeuver(c, p, step, maneuver, key["rider/".Length..]); return; }
        if (rider.Extra is { } extra) step.Strike = step.Strike! with { Extra = [.. step.Strike.Extra ?? [], extra] };
        string name = rider.Spell is { } cast ? Card(cast.Source.SpellId)!.Label : rider.Extra?.Name ?? "山丘撼击";
        if (key == "rider/frost") AddMasteryEffect(c, p, z, "slow");
        if (key == "rider/hill") Prone(c, z);
        Add(c, "combat.react", p.Id, name + "：消耗" + (rider.Resource == "" ? "无资源" : rider.Resource + " ×1") + (rider.Spell is null ? "" : "和1附赠动作") + "。", target: z.Id, displayText: p.Name + "对" + z.Name + "使出「" + name + "」。");
        if (rider.Spell is { } spell) { PaySpell(c, p, spell); p.BonusActionAvailable = false; CastAfterHit(c, p, spell, Card(spell.Source.SpellId)!, z); }
        else Spend(c, p, rider.Resource, 1);
    }
    private static void Prone(Campaign c, CombatUnit u)
    {
        if (Npc(u) && StandardMonsters.ConditionImmune(BoardCombat.EnemyProfile(c, u), "Prone")) return;
        Body(u).Conditions = Body(u).Conditions.Concat(["Prone"]).Distinct().ToArray(); SyncCharacter(c, u);
    }

    // ── the turn's choices ──
    private static void SpendAttack(Campaign c, CombatUnit p)
    {
        // Swift Quiver's attacks come first and need neither the action nor ammunition.
        if (Weapon(c, p) is { } w && Volleying(c, p, w)) { SetTurn(p, t => t with { Volley = t.Volley - 1, FreeShot = true }); return; }
        // Slow: one attack in the Attack action.
        if (Body(p).AttacksRemaining == 0) { p.ActionAvailable = false; Body(p).AttacksRemaining = Modded(p, m => m.Slowed).Any() ? 1 : AttackCount(PartyEngine.CharacterFor(c, p.Id)); }
        Body(p).AttacksRemaining--;
        if (Weapon(c, p)?.Properties.Contains("L") == true) SetTurn(p, t => t with { Light = true });
    }
    private static List<ActionChoice> FeatureChoices(Campaign c, CombatUnit p)
    {
        var b = Board(c); var ch = c.ActingCharacter; var result = new List<ActionChoice>(); var turn = Turn(p);
        bool bonus = p.BonusActionAvailable, attack = p.ActionAvailable || Body(p).AttacksRemaining > 0;
        var foes = b.Units.Where(u => Enemy(u) && !u.Withdrawn && !Body(u).Dead && PresentedTarget(c, p, u)).ToArray();
        var near = foes.Where(u => CombatGeometry.Reach(b, p, u)).ToArray();
        var touch = b.Units.Where(u => !Npc(u) && !u.Withdrawn && !Body(u).Dead && (u.Id == p.Id || CombatGeometry.Reach(b, p, u))).ToArray();
        // aim: the creature a choice is used on, so the page picks it on the map like an attack.
        void Offer(string kind, string target, string label, string name, string cost, string note, string? aim = null, string? economy = null) => result.Add(Choice("combat." + kind, target, label, name, cost, note, economy) with { Aim = aim });
        string attackCost = Body(p).AttacksRemaining > 0 ? "本次 Attack 动作剩余攻击 ×1" : "1 个 Attack 动作中的一次攻击";

        int barbarian = Level(ch, "barbarian"), monk = Level(ch, "monk"), rogue = Level(ch, "rogue");
        bool heavy = BuildRuntime.Equipped(ch).Any(e => e.Kind == "HA");
        if (barbarian > 0 && bonus && !Raging(p) && !heavy && CharacterEngine.Value(ch, "Rage") > 0)
            Offer("rage", "", "狂暴", p.Name, "1附赠动作 + Rage ×1", $"钝击、穿刺、挥砍伤害减半；力量攻击伤害+{RageDamage(ch)}；力量检定与豁免优势。期间不能施法或专注；每回合攻击敌人或花附赠动作维持。");
        if (Raging(p) && bonus && Body(p).RageTurnEnds == 1)
            Offer("rage", "extend", "维持狂暴", p.Name, "1附赠动作", "狂暴延续至你的下个回合结束。");
        if (barbarian >= 2 && !turn.Attacked && !turn.Reckless && attack)
            Offer("reckless", "", "鲁莽攻击", p.Name, "不消耗动作；须在本回合首次攻击前", "至你的下回合开始，你的力量攻击优势，针对你的攻击也优势。");
        bool brawler = MartialArts(ch) || Feat(ch, "unarmed-fighting") || Feat(ch, "tavern-brawler") || Weapon(c, p) is null or { Ranged: true };
        if (attack)
            foreach (var z in near)
            {
                if (brawler) Offer("unarmed", z.Id, "徒手打击 / " + z.Name, z.Name, attackCost, "近战攻击；" + UnarmedText(c, p) + "。" + CoverText(b, p, z), aim: z.Id);
                if (StandardMonsters.Save(BoardCombat.EnemyProfile(c, z), "strength") is null) continue;
                string dc = $"目标STR或DEX豁免（DC{ShoveDc(ch)}），失败";
                if (Array.IndexOf(SizeOrder, Size(c, z)) > Array.IndexOf(SizeOrder, Size(c, p)) + 1) continue;
                bool Immune(string condition) => StandardMonsters.ConditionImmune(BoardCombat.EnemyProfile(c, z), condition);
                if (!Body(z).Conditions.Contains("Prone") && !Immune("Prone")) Offer("shove", "prone/" + z.Id, "推倒 / " + z.Name, z.Name, attackCost, dc + "则倒地；不造成伤害。", aim: z.Id);
                var (push, end) = PushedInto(c, p, z) switch { "fire" => ("推进火里", "则跌进火里，受" + Harm(Hazard(c, "fire")) + "。"), "gap" => ("推下边缘", "则摔下去，受" + Harm(Hazard(c, "gap")) + "并倒地。"), _ => ("推开", "则被推离5尺；不造成伤害。") };
                Offer("shove", "push/" + z.Id, push + " / " + z.Name, z.Name, attackCost, dc + end, aim: z.Id);
                if (EquipmentLoadout.Held(ch).Length < 2 && !Immune("Grappled") && Grappling(b, p) is null)
                    Offer("shove", "grapple/" + z.Id, "擒抱 / " + z.Name, z.Name, attackCost, dc + $"则受擒：速度0，攻击你以外的目标劣势，可用动作挣脱（DC{ShoveDc(ch)}）。你可以拖着它走，移动花费加倍。", aim: z.Id);
            }
        result.AddRange(ToppleChoices(c, p));
        if (Grappling(b, p) is { } caught) Offer("shove", "release/" + caught.Id, "放开 / " + caught.Name, caught.Name, "不消耗动作", "结束擒抱。", aim: caught.Id, economy: "free");
        if (turn.Light && !turn.ExtraLight && OffhandWeapon(c, p) is { } off)
        {
            bool nick = WeaponMastery(ch, off.Id) == "nick";
            if (nick || bonus)
                foreach (var z in foes.Where(z => AttackMode(c, p, z, off) is { Length: > 0 } && AmmunitionBlock(ch, off) == ""))
                    Offer("offhand", z.Id, "副手" + off.Name + " / " + z.Name, z.Name, nick ? "迅击：属于本次攻击动作，不消耗附赠动作" : "1附赠动作",
                        "轻型武器的额外攻击" + (Feat(ch, "two-weapon-fighting") ? "，伤害计入属性修正。" : "，伤害不加属性修正。") + CoverText(b, p, z), aim: z.Id, economy: nick ? "extra" : null);
        }
        if (turn.CleaveFrom != "" && !turn.Cleaved && Weapon(c, p) is { Ranged: false } axe)
            foreach (var z in foes.Where(z => z.Id != turn.CleaveFrom && CombatGeometry.Distance(Unit(c, turn.CleaveFrom), z) <= 5 && CombatGeometry.Reach(b, p, z, axe.Reach)))
                Offer("cleave", z.Id, "横扫 / " + z.Name, z.Name, "Cleave：不消耗动作，每回合一次", "以同一武器攻击第二个目标，伤害不加属性修正。" + CoverText(b, p, z), aim: z.Id);
        if (MartialArts(ch))
        {
            int focus = CharacterEngine.Value(ch, "Focus Points");
            foreach (var z in near)
            {
                if (bonus) Offer("martial_arts", z.Id, "武艺徒手 / " + z.Name, z.Name, "1附赠动作", "一次徒手打击；" + UnarmedText(c, p) + "。", aim: z.Id);
                if (monk >= 2 && (turn.Flurry > 0 || bonus && focus > 0))
                    Offer("flurry", z.Id, "疾风连击 / " + z.Name, z.Name, turn.Flurry > 0 ? $"剩余 {turn.Flurry} 次打击" : "1附赠动作 + Focus Points ×1", (monk >= 10 ? "三" : "两") + "次徒手打击，逐次选择目标；" + UnarmedText(c, p) + "。", aim: z.Id, economy: turn.Flurry > 0 ? "extra" : null);
            }
        }
        if (monk >= 2 && bonus)
        {
            bool focus = CharacterEngine.Value(ch, "Focus Points") > 0;
            Offer("patient_defense", "", "坚韧防御 · 撤离", p.Name, "1附赠动作", "本回合移动不触发借机攻击。");
            if (focus) Offer("patient_defense", "focus", "坚韧防御 · 撤离并闪避", p.Name, "1附赠动作 + Focus Points ×1", "移动不触发借机攻击；攻击你具有劣势，DEX豁免优势。");
            Offer("step_of_the_wind", "", "疾风步 · 疾走", p.Name, "1附赠动作", "本回合增加 " + Speed(c, p) + " 尺移动。");
            if (focus) Offer("step_of_the_wind", "focus", "疾风步 · 疾走并撤离", p.Name, "1附赠动作 + Focus Points ×1", "增加 " + Speed(c, p) + " 尺移动，且不触发借机攻击。");
        }
        if (rogue >= 2 && bonus)
        {
            Offer("cunning", "dash", "灵巧动作 · 疾走", p.Name, "1附赠动作", "本回合增加 " + Speed(c, p) + " 尺移动。");
            Offer("cunning", "disengage", "灵巧动作 · 撤离", p.Name, "1附赠动作", "本回合移动不触发借机攻击。");
            if (HideBlock(c, p) == "") Offer("cunning", "hide", "灵巧动作 · 躲藏", p.Name, "1附赠动作；DC15 敏捷（隐匿）", HideNote);
            if (rogue >= 3 && !turn.SteadyAim && Body(p).DashesThisTurn == 0 && p.MovementRemaining == Speed(c, p) && p.MovementRemaining > 0)
                Offer("steady_aim", "", "稳定瞄准", p.Name, "1附赠动作；本回合未移动", "本回合下一次攻击优势，速度变为0至回合结束。");
        }
        if (p.ActionAvailable && HideBlock(c, p) == "") Offer("hide", "", "躲藏", p.Name, "1个动作；DC15 敏捷（隐匿）", HideNote);
        if (p.ActionAvailable && !Body(p).Readied && Weapon(c, p) is { } ready && foes.Any(z => Able(z) && !Strikes(c, p, z)))
            Offer("ready", "", "准备攻击", p.Name, "1个动作；触发时用反应", $"直到你的下回合开始，第一个进入{(ready.Ranged ? "射程" : "触及范围")}的敌人会受到你的一次攻击。");
        result.AddRange(RallyChoices(c, p, ch));
        int pool = CharacterEngine.Value(ch, "Lay on Hands");
        if (Level(ch, "paladin") > 0 && bonus && pool > 0)
            foreach (var z in touch)
            {
                int most = Math.Min(pool, z.MaxHitPoints - z.HitPoints);
                foreach (int points in new[] { most, 5, 1 }.Where(n => n > 0 && n <= most).Distinct())
                    Offer("lay_on_hands", z.Id + "/" + points, $"圣疗 {points} 点 / {z.Name}", z.Name, $"1附赠动作 + 治疗池 {points} 点（现有{pool}）", $"恢复 {points} HP；不自动起身。", aim: z.Id);
                if (pool >= 5 && Body(z).Conditions.Contains("Poisoned")) Offer("lay_on_hands", z.Id + "/poison", "圣疗解毒 / " + z.Name, z.Name, "1附赠动作 + 治疗池 5 点", "解除中毒，不恢复HP。", aim: z.Id);
            }
        if (p.ActionAvailable && !p.SurgeAction && CharacterEngine.Value(ch, "Healing Hands") > 0)
            foreach (var z in touch.Where(z => z.HitPoints < z.MaxHitPoints))
                Offer("healing_hands", z.Id, "治愈之手 / " + z.Name, z.Name, "1 Magic动作 + Healing Hands ×1", $"恢复 {ch.ProficiencyBonus}d4 HP。", aim: z.Id);
        if (bonus)
            foreach (var item in ch.Inventory.Where(i => i.Quantity > 0 && i.Magic?.Potion is not null))
                foreach (var z in touch.Where(z => z.HitPoints < z.MaxHitPoints || item.Magic!.Potion!.Dice == 0 || item.Magic.Potion.Minutes > 0))
                    Offer("potion", item.Id + "/" + z.Id, item.Name + " / " + z.Name, z.Name, "1附赠动作；消耗1瓶（现有" + item.Quantity + "）", (z.Id == p.Id ? "" : "喂给身旁同伴：") + item.Magic!.Text, aim: z.Id);
        // A fallen companion's own potion, out of their pack.
        if (bonus)
            foreach (var z in touch.Where(z => z.Id != p.Id && z.HitPoints == 0))
                foreach (var item in MagicItems.HealingPotions(PartyEngine.CharacterFor(c, z.Id)))
                    Offer("potion", item.Id + "/" + z.Id + "/theirs", item.Name + " / " + z.Name, z.Name, "1附赠动作；消耗" + z.Name + "的1瓶（现有" + item.Quantity + "）", "取出同伴身上的药喂下：" + item.Magic!.Text, aim: z.Id);
        if (p.ActionAvailable && b.Units.Any(u => u.Id != p.Id && !Npc(u) && Able(u)))
            foreach (var z in near)
                Offer("help", z.Id, "协助攻击 / " + z.Name, z.Name, "1 个 Help 动作", "同伴对该目标的下一次攻击优势，至你的下回合开始。", aim: z.Id);
        if (Level(ch, "sorcerer") > 0 && bonus && !InnateSorcery(c, ch) && CharacterEngine.Value(ch, "Innate Sorcery") > 0)
            Offer("innate_sorcery", "", "先天术法", p.Name, "1附赠动作 + Innate Sorcery ×1", "1分钟内术士法术DC+1，术士法术攻击优势。");
        if (bonus && CharacterEngine.Value(ch, "Adrenaline Rush") > 0)
            Offer("adrenaline_rush", "", "肾上腺激涌", p.Name, "1附赠动作 + Adrenaline Rush ×1", $"疾走，并获得 {ch.ProficiencyBonus} 点临时HP。");
        // Bardic Inspiration: an ally within 60 feet who can hear the bard, holding no die yet.
        if (bonus && Level(ch, "bard") > 0 && CharacterEngine.Value(ch, "Bardic Inspiration") > 0)
            foreach (var z in b.Units.Where(u => u.Id != p.Id && !Npc(u) && Able(u) && CombatGeometry.Distance(p, u) <= 60 &&
                RollAids.HeldDie(c, PartyEngine.CharacterFor(c, u.Id)) is null))
                Offer("inspire", z.Id, "吟游激励 / " + z.Name, z.Name, "1附赠动作 + Bardic Inspiration ×1",
                    $"给{z.Name}一颗 d{RollAids.BardicDie(ch)}，一小时内一次 D20 检定失败时可加上它。", aim: z.Id);
        result.AddRange(ChannelChoices(c, p, ch));
        result.AddRange(EscapeChoices(c, p));
        return result;
    }
    private const string HideNote = "成功后敌人看不见你：你的攻击具有优势，对你的攻击具有劣势；攻击、施法或被发现即结束。";
    // The creature this character has grappled.
    private static CombatUnit? Grappling(CombatState b, CombatUnit p) => b.Units.FirstOrDefault(z => Body(z).Holds.Any(h => h.SourceId == p.Id && h.Action == GrappleAction));
    private static int ShoveDc(Character ch) => 8 + ch.ProficiencyBonus + (MartialArts(ch) ? Math.Max(CharacterEngine.Ability(ch, "strength"), CharacterEngine.Ability(ch, "dexterity")) : CharacterEngine.Ability(ch, "strength"));
    private static string UnarmedText(Campaign c, CombatUnit p)
    {
        var w = Unarmed(c, p); int modifier = CharacterEngine.Ability(PartyEngine.CharacterFor(c, p.Id), AttackAbility(PartyEngine.CharacterFor(c, p.Id), p, w));
        return "伤害 " + (w.Dice > 0 ? "1d" + w.Die : "1") + $" {modifier:+0;-0;+0} 钝击";
    }
    private void ResolveFeature(Campaign c, CombatUnit p, string kind, string target)
    {
        var ch = c.ActingCharacter;
        void Log(string text, string display, string? z = null) => Add(c, kind, p.Id, text, target: z, displayText: display);
        void Recover(CombatUnit z, int amount, string source, string display)
        {
            int actual = Heal(c, z, amount);
            Log($"{source}，{z.Name}实际恢复{actual}HP。", $"{display}，{z.Name}恢复{actual}点生命。" + (Body(z).Conditions.Contains("Prone") ? "仍然倒地。" : ""), z.Id);
        }
        switch (kind)
        {
            case "combat.rage":
                p.BonusActionAvailable = false; Body(p).RageTurnEnds = 2;
                if (target == "extend") { Log("花附赠动作维持狂暴。", p.Name + "压住怒火，继续狂暴。"); break; }
                Spend(c, p, "Rage", 1); EndConcentration(c, p);
                Log($"进入狂暴：钝击、穿刺、挥砍减半，力量攻击伤害+{RageDamage(ch)}；消耗 Rage ×1。", p.Name + "怒吼着进入狂暴。"); break;
            case "combat.reckless": SetTurn(p, t => t with { Reckless = true }); Log("鲁莽攻击：力量攻击优势，针对自己的攻击也优势，至自己下回合开始。", p.Name + "不顾防守，全力出击。"); break;
            case "combat.unarmed": SpendAttack(c, p); Attack(c, p, Unit(c, target), false, how: "unarmed"); break;
            case "combat.shove":
                string how = target[..target.IndexOf('/')]; var struck = Unit(c, target[(how.Length + 1)..]);
                if (how == "release") EndHold(c, struck, Body(struck).Holds.First(h => h.SourceId == p.Id && h.Action == GrappleAction), $"{p.Name}放开了{struck.Name}，擒抱结束。", $"{p.Name}放开了{struck.Name}。");
                else { SpendAttack(c, p); Shove(c, p, struck, how); }
                break;
            case "combat.topple": Topple(c, p, target); break;
            case "combat.hide": p.ActionAvailable = false; Hide(c, p); break;
            case "combat.ready":
                p.ActionAvailable = false; Body(p).Readied = true;
                Log("准备攻击：下回合开始前，第一个进入攻击范围的敌人触发一次反应攻击。", p.Name + "蓄势以待。"); break;
            case "combat.maneuver": Rally(c, p, Unit(c, target[(target.IndexOf('/') + 1)..])); break;
            case "combat.offhand":
                if (WeaponMastery(ch, OffhandWeapon(c, p)!.Id) != "nick") p.BonusActionAvailable = false;
                SetTurn(p, t => t with { ExtraLight = true }); Attack(c, p, Unit(c, target), false, how: "offhand"); break;
            case "combat.cleave": SetTurn(p, t => t with { CleaveFrom = "", Cleaved = true }); Attack(c, p, Unit(c, target), false, how: "cleave"); break;
            case "combat.martial_arts": p.BonusActionAvailable = false; Attack(c, p, Unit(c, target), false, how: "unarmed"); break;
            case "combat.flurry":
                if (Turn(p).Flurry == 0)
                {
                    p.BonusActionAvailable = false; Spend(c, p, "Focus Points", 1); SetTurn(p, t => t with { Flurry = Level(ch, "monk") >= 10 ? 3 : 2 });
                    Log("疾风连击：消耗 Focus Points ×1。", p.Name + "拳脚如疾风。");
                }
                SetTurn(p, t => t with { Flurry = t.Flurry - 1 }); Attack(c, p, Unit(c, target), false, how: "unarmed"); break;
            case "combat.patient_defense":
                p.BonusActionAvailable = false; p.Disengaging = true;
                if (target == "focus") { Spend(c, p, "Focus Points", 1); p.Dodging = true; }
                Log("坚韧防御：撤离" + (target == "focus" ? "并闪避，消耗 Focus Points ×1。" : "。"), p.Name + "收敛身形，守住周身。"); break;
            case "combat.step_of_the_wind":
                p.BonusActionAvailable = false; Dash(c, p);
                if (target == "focus") { Spend(c, p, "Focus Points", 1); p.Disengaging = true; }
                Log("疾风步：疾走" + (target == "focus" ? "并撤离，消耗 Focus Points ×1。" : "。"), p.Name + "踏风疾行。"); break;
            case "combat.cunning":
                p.BonusActionAvailable = false; if (target == "hide") { Hide(c, p); break; }
                if (target == "dash") Dash(c, p); else p.Disengaging = true;
                Log("灵巧动作：" + (target == "dash" ? "疾走。" : "撤离。"), p.Name + (target == "dash" ? "灵巧地疾走。" : "灵巧地脱身。")); break;
            case "combat.steady_aim":
                p.BonusActionAvailable = false; p.MovementRemaining = 0; SetTurn(p, t => t with { SteadyAim = true, Rooted = true });
                Log("稳定瞄准：本回合下一次攻击优势，速度变为0。", p.Name + "屏息瞄准。"); break;
            case "combat.lay_on_hands":
                var (who, amount) = (Unit(c, target[..target.LastIndexOf('/')]), target[(target.LastIndexOf('/') + 1)..]);
                p.BonusActionAvailable = false; int points = amount == "poison" ? 5 : int.Parse(amount); Spend(c, p, "Lay on Hands", points);
                if (amount == "poison") { RemoveCondition(c, who, "Poisoned"); Log("圣疗：消耗5点，解除中毒。", p.Name + "为" + who.Name + "驱除毒素。", who.Id); }
                else Recover(who, points, "圣疗：消耗治疗池" + points + "点", p.Name + "以圣疗触碰" + who.Name);
                break;
            case "combat.healing_hands":
                p.ActionAvailable = false; Spend(c, p, "Healing Hands", 1);
                int[] hands = Enumerable.Range(0, ch.ProficiencyBonus).Select(_ => Roll(4)).ToArray();
                Recover(Unit(c, target), hands.Sum(), $"治愈之手：{hands.Length}d4 [{string.Join(",", hands)}]", p.Name + "伸出治愈之手"); break;
            case "combat.potion":
                bool theirs = target.EndsWith("/theirs", StringComparison.Ordinal); string dose = theirs ? target[..^"/theirs".Length] : target;
                int cut = dose.LastIndexOf('/'); var drinker = Unit(c, dose[(cut + 1)..]);
                p.BonusActionAvailable = false;
                var potion = MagicItems.TakePotion(c, theirs ? drinker.Id : p.Id, dose[..cut]);
                {
                    var brew = potion.Magic!.Potion!;
                    string drank = drinker.Id == p.Id ? p.Name + "饮下" + potion.Name : p.Name + "给" + drinker.Name + "喂下" + potion.Name;
                    if (brew.Dice > 0)
                    {
                        int[] rolls = Enumerable.Range(0, brew.Dice).Select(_ => Roll(brew.Die)).ToArray();
                        Recover(drinker, rolls.Sum() + brew.Bonus, $"{potion.Name}：{brew.Dice}d{brew.Die} [{string.Join(",", rolls)}] {brew.Bonus:+0;-0;+0}", drank);
                    }
                    // The rest of the potion (its condition, cures, exhaustion and time) goes on the drinker's sheet and the board.
                    var rest = potion with { Magic = potion.Magic with { Potion = brew with { Dice = 0, Die = 0, Bonus = 0 } } };
                    var before = PartyEngine.CharacterFor(c, drinker.Id);
                    var (after, told) = MagicItems.Drink(before, rest, c.ElapsedSeconds, new ServerDice());
                    PartyEngine.SetCharacter(c, drinker.Id, after);
                    Body(drinker).Conditions = [.. Body(drinker).Conditions.Where(x => after.Conditions.Contains(x) || !before.Conditions.Contains(x)),
                        .. after.Conditions.Where(x => !before.Conditions.Contains(x) && !Body(drinker).Conditions.Contains(x))];
                    if (told != "") Log($"{potion.Name}：{told}。", drank + "。", drinker.Id);
                }
                break;
            case "combat.escape": if (target == "grapple") EscapeGrapple(c, p); else Escape(c, p, Unit(c, target)); break;
            case "combat.help":
                p.ActionAvailable = false; AddMasteryEffect(c, p, Unit(c, target), "help");
                Log("协助攻击：同伴对该目标的下一次攻击优势，至自己下回合开始。", p.Name + "牵制" + Unit(c, target).Name + "，为同伴制造机会。", target); break;
            case "combat.channel": ResolveChannel(c, p, target); break;
            case "combat.inspire":
                p.BonusActionAvailable = false; Spend(c, p, "Bardic Inspiration", 1);
                var friend = PartyEngine.CharacterFor(c, target); int die = RollAids.BardicDie(c.ActingCharacter);
                PartyEngine.SetCharacter(c, target, friend with
                    { Effects = [.. friend.Effects ?? [], new(RollAids.BardicEffect + die, "Bardic Inspiration", c.ElapsedSeconds + 3600)] });
                Log($"吟游激励：{friend.Name}获得一颗 d{die}，一小时内一次 D20 检定失败时可加上它。", $"{p.Name}激励{friend.Name}。", target); break;
            case "combat.innate_sorcery":
                p.BonusActionAvailable = false; Spend(c, p, "Innate Sorcery", 1); ch = c.ActingCharacter;
                PartyEngine.SetCharacter(c, p.Id, ch with { Effects = [.. (ch.Effects ?? []).Where(e => e.Id != "innate-sorcery"), new("innate-sorcery", "Innate Sorcery", c.ElapsedSeconds + 60)] });
                Log("先天术法：1分钟内术士法术DC+1，术士法术攻击优势。", p.Name + "释放体内的魔力。"); break;
            case "combat.adrenaline_rush":
                p.BonusActionAvailable = false; Spend(c, p, "Adrenaline Rush", 1); Dash(c, p);
                Body(p).TemporaryHitPoints = Math.Max(Body(p).TemporaryHitPoints, ch.ProficiencyBonus); SyncCharacter(c, p);
                Log($"肾上腺激涌：疾走，临时HP {Body(p).TemporaryHitPoints}。", p.Name + "热血上涌，猛冲出去。"); break;
        }
    }
    // The Unarmed Strike's other uses, one save against each: "prone", "push" 5 feet, or "grapple".
    private void Shove(Campaign c, CombatUnit p, CombatUnit z, string how)
    {
        string name = how switch { "prone" => "推倒", "push" => "推开", _ => "擒抱" };
        var enemy = BoardCombat.EnemyProfile(c, z); int dc = ShoveDc(PartyEngine.CharacterFor(c, p.Id));
        int strength = StandardMonsters.Save(enemy, "strength")!.Value, dexterity = StandardMonsters.Save(enemy, "dexterity") ?? strength;
        string ability = dexterity > strength ? "dexterity" : "strength"; int modifier = Math.Max(strength, dexterity);
        bool automatic = Incapacitated(z) && Body(z).Conditions.Any(s => s is "Unconscious" or "Stunned" or "Paralyzed" or "Petrified");
        int die = automatic ? 0 : Roll(20); bool success = !automatic && die + modifier >= dc;
        Add(c, "combat.shove", p.Id, $"{name} / {z.Name}：{ability} d20 [{die}] {modifier:+0;-0;+0} = {die + modifier} vs DC{dc}；" + (success ? "成功。" : "失败。"),
            check: new(ability, "Shove", automatic ? [] : [die], die, modifier, die + modifier, dc, success, automatic ? "automatic-failure" : "normal", TestKind: "save"), target: z.Id,
            displayText: success ? z.Name + (how == "grapple" ? "挣开了" + p.Name + "的手。" : "顶住了" + p.Name + "的推搡。") : p.Name + how switch { "prone" => "把" + z.Name + "推倒在地。", "push" => "推开" + z.Name + "。", _ => "擒住了" + z.Name + "。" });
        if (success) return;
        if (how == "grapple") AddHold(c, z, new(p.Id, GrappleAction, "擒抱", ["Grappled"], "", Board(c).Standard!.TurnSerial, EscapeDc: dc));
        else if (how == "prone") Prone(c, z);
        else Push(c, p, z, 1, "shove_push", "推开");
    }
    private static void FeatureTurnEnd(Campaign c, CombatUnit u)
    {
        SetTurn(u, t => t with { SteadyAim = false, Rooted = false, CleaveFrom = "", Flurry = 0 });
        if (Body(u).RageTurnEnds == 0 || --Body(u).RageTurnEnds > 0) return;
        Add(c, "rage_end", u.Id, "狂暴结束：没有攻击敌人或花附赠动作维持。", displayText: u.Name + "的狂暴平息了。");
    }
}
