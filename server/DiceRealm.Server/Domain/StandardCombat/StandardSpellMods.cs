namespace DiceRealm.Server.Domain;

// What the holds on a creature change while they last (RuleMods): the dice on its attack rolls and saves, its AC and
// Speed, Advantage against it, its reactions and healing, and the extra damage of a mark or a blessed weapon. A Once
// hold ends when it first changes a roll.
public sealed partial class StandardCombatEngine
{
    private static IEnumerable<StandardHold> Modded(CombatUnit u, Func<RuleMods, bool> which) => (u.Standard?.Holds ?? []).Where(h => h.Mods is { } m && which(m));
    private static bool NoReactions(CombatUnit u) => Modded(u, m => m.NoReactions || m.Confused).Any();
    private static bool NoOpportunity(CombatUnit u) => NoReactions(u) || Down(u) || Modded(u, m => m.NoOpportunity).Any();
    // Mage Armor cast in the fight sets the base its holder's AC is figured from.
    private static int Armor(Campaign c, CombatUnit a, CombatUnit z)
    {
        int spellBase = Npc(z) ? 0 : Modded(z, m => m.ArmorBase > 0).Select(h => h.Mods!.ArmorBase).DefaultIfEmpty(0).Max();
        int own = spellBase > 0 ? BuildRuntime.ArmorClass(PartyEngine.CharacterFor(c, z.Id), spellBase) : z.ArmorClass;
        // Barkskin: at least this AC.
        own = Math.Max(own, Modded(z, m => m.AcFloor > 0).Select(h => h.Mods!.AcFloor).DefaultIfEmpty(0).Max());
        return own + CombatGeometry.Cover(Board(c), a, z) + Modded(z, m => m.Ac != 0).Sum(h => h.Mods!.Ac);
    }
    // What lifts the AC an attack meets above the defender's own, said in the attack line.
    private static string ArmorNote(Campaign c, CombatUnit a, CombatUnit z)
    {
        int cover = CombatGeometry.Cover(Board(c), a, z), spells = Modded(z, m => m.Ac != 0).Sum(h => h.Mods!.Ac);
        var parts = new List<string>();
        if (cover > 0) parts.Add((cover >= 5 ? "四分之三掩护 +" : "半掩护 +") + cover);
        if (spells != 0) parts.Add("法术 " + spells.ToString("+0;-0"));
        return parts.Count == 0 ? "" : "（含" + string.Join("、", parts) + "）";
    }
    // Freedom of Movement: no magic lowers it.
    private static int SpeedMods(CombatUnit u) => Modded(u, m => m.Speed != 0).Sum(h => h.Mods!.Speed) is var sum && sum < 0 && Unhindered(u) ? 0 : Modded(u, m => m.Speed != 0).Sum(h => h.Mods!.Speed);
    internal static bool Unhindered(CombatUnit u) => Modded(u, m => m.Unhindered).Any();
    // Saves with Advantage: by ability, death saves ("death"), or against an effect bringing a condition (Protection from Poison).
    private static bool Favored(CombatUnit u, string ability, IEnumerable<string>? conditions = null) =>
        Modded(u, m => (m.Favored ?? []).Contains(ability) || conditions?.Any((m.Favored ?? []).Contains) == true).Any();
    private static void Spend(Campaign c, CombatUnit u, IEnumerable<StandardHold> holds)
    {
        foreach (var hold in holds.Where(h => h.Mods!.Once).ToArray())
            EndHold(c, u, hold, $"{hold.Label}的效果已生效，随之结束。", "");
    }
    // Bless adds and Bane takes a die on each attack roll or saving throw.
    private (int[] Dice, string Source) RollDice(Campaign c, CombatUnit u, bool save)
    {
        // Synaptic Static's muddle comes off attack rolls (and Concentration saves, ConcentrationSave).
        var holds = Modded(u, m => (save ? m.SaveDie : m.AttackDie) != 0 || !save && m.Muddled > 0).ToArray();
        var dice = holds.SelectMany(h => new[] { save ? h.Mods!.SaveDie : h.Mods!.AttackDie, save ? 0 : -h.Mods!.Muddled }).Where(d => d != 0)
            .Select(d => Math.Sign(d) * Roll(Math.Abs(d))).ToArray();
        Spend(c, u, holds);
        return (dice, string.Join("、", holds.Select(h => h.Label)));
    }
    private DiceCheck SaveDice(Campaign c, CombatUnit u, DiceCheck check)
    {
        if (check.Mode == "automatic-failure") return check;
        var (dice, source) = RollDice(c, u, true);
        // Warding Bond: a flat bonus.
        var bonded = Modded(u, m => m.SaveBonus != 0 && (m.SaveBonusAbility == "" || m.SaveBonusAbility == check.Ability)).ToArray();
        if (dice.Length == 0 && bonded.Length == 0) return check;
        int flat = bonded.Sum(h => h.Mods!.SaveBonus);
        int total = check.Total + dice.Sum() + flat;
        return check with { Total = total, Modifier = check.Modifier + flat, Success = total >= check.Dc, BonusRolls = [.. check.BonusRolls ?? [], .. dice],
            BonusSource = string.Join("、", new[] { check.BonusSource, source }.Concat(bonded.Select(h => h.Label)).Where(x => x != "")) };
    }
    // The skills a check in a fight uses (escaping, searching, first aid): what Guidance can help with here.
    private static readonly string[] CombatSkills = ["Acrobatics", "Athletics", "Medicine", "Perception"];
    // Guidance: a die added to an ability check with its skill.
    private DiceCheck CheckDice(Campaign c, CombatUnit u, DiceCheck check)
    {
        // Foresight: ability checks with Advantage, the better of two d20s.
        if (check.Mode == "normal" && check.Rolls.Length == 1 && Modded(u, m => m.Advantaged).FirstOrDefault() is { } sight)
        {
            int second = Roll(20), best = Math.Max(check.Selected, second), better = check.Total - check.Selected + best;
            check = check with { Rolls = [check.Selected, second], Selected = best, Total = better, Mode = "advantage", Success = check.HasDc ? better >= check.Dc : check.Success };
        }
        if (check.Mode != "automatic-failure" && Modded(u, m => m.Muddled > 0).FirstOrDefault() is { } muddle)
        {
            int cut = Roll(muddle.Mods!.Muddled), less = check.Total - cut;
            check = check with { Total = less, Success = check.HasDc ? less >= check.Dc : check.Success, BonusRolls = [.. check.BonusRolls ?? [], -cut],
                BonusSource = string.Join("、", new[] { check.BonusSource, muddle.Label }.Where(x => x != "")) };
        }
        if (check.Mode == "automatic-failure" || Modded(u, m => m.Guide > 0 && m.GuideSkill == check.Skill).FirstOrDefault() is not { } hold) return check;
        int die = Roll(hold.Mods!.Guide), total = check.Total + die;
        return check with { Total = total, Success = check.HasDc ? total >= check.Dc : check.Success, BonusRolls = [.. check.BonusRolls ?? [], die],
            BonusSource = string.Join("、", new[] { check.BonusSource, hold.Label }.Where(x => x != "")) };
    }
    // Hex and Hunter's Mark on every attack roll of their source that hits; Divine Favor on its holder's weapon hits.
    // weapon: the weapon of a weapon attack (null for any other); Elemental Weapon's damage comes only with its weapon.
    // melee: a melee weapon attack or an Unarmed Strike (weapon "unarmed").
    private static StandardExtra[] HoldExtras(CombatUnit a, CombatUnit z, string? weapon, bool melee = false, string weaponType = "") =>
        Modded(z, m => m.Marked.Length > 0).Where(h => h.SourceId == a.Id).SelectMany(h => h.Mods!.Marked.Select(d => new StandardExtra(h.Label, d.Count, d.Die, d.Bonus, d.Type)))
            .Concat(weapon is not null ? Modded(a, m => m.Strikes.Length > 0 && m.Nearby == 0 && (m.Melee ? melee : weapon != "unarmed" && (m.Weapon == "" || m.Weapon == weapon)))
                .SelectMany(h => h.Mods!.Strikes.Select(d => new StandardExtra(h.Label, d.Count, d.Die, d.Bonus, d.Type == "" ? weaponType : d.Type))) : [])
            // Conjure Minor Elementals: any of its attacks on a creature near it.
            .Concat(Modded(a, m => m.Nearby > 0 && m.Strikes.Length > 0).Where(h => CombatGeometry.Distance(a, z) <= h.Mods!.Nearby)
                .SelectMany(h => h.Mods!.Strikes.Select(d => new StandardExtra(h.Label, d.Count, d.Die, d.Bonus, d.Type))))
            .ToArray();

    private static IEnumerable<CombatUnit[]> Groups(CombatUnit[] units, int size)
    {
        if (units.Length == 0) return [];
        if (units.Length <= size) return [units];
        IEnumerable<CombatUnit[]> Pick(int start, int left) => left == 0 ? [[]] :
            Enumerable.Range(start, units.Length - start - left + 1).SelectMany(i => Pick(i + 1, left - 1).Select(rest => (CombatUnit[])[units[i], .. rest]));
        return Pick(0, size);
    }
    // Moonbeam, Flaming Sphere, Faithful Hound: the caster's area moved on a later turn, held by Concentration or not.
    private static void AddShiftOptions(Campaign c, CombatUnit p, Character ch, List<CastChoice> result)
    {
        var b = Board(c);
        if (b.ActiveActorId != p.Id || Turn(p).Shifted) return;
        foreach (var zone in b.Standard!.Zones.Where(z => z.CasterId == p.Id && z.Since != b.Standard.TurnSerial).DistinctBy(z => z.SpellId))
        {
            var card = SpellCards.Get(zone.SpellId);
            if (card.ZoneMove == 0 || !(card.ZoneMoveTime == "action" ? p.ActionAvailable && !p.SurgeAction : card.ZoneMoveTime != "bonus" || p.BonusActionAvailable) ||
                CharacterPlayEngine.SpellSources(ch).FirstOrDefault(x => x.SpellId == card.Id) is not { } s) continue;
            foreach (var (cells, x, y) in Shifts(c, zone, card))
                result.Add(new(SpellKey(s.Id, "shift/" + string.Join(";", cells.Select(xy => xy[0] + "," + xy[1]))), s, p.Id, zone.Slot, card.ZoneMoveTime == "bonus", x, y,
                    Targets: b.Units.Where(u => !u.Withdrawn && !Body(u).Dead && cells.Any(xy => xy[0] == u.X && xy[1] == u.Y) && Affected(c, zone, card, u)).Select(u => u.Id).ToArray(),
                    Cells: cells, Shift: true));
        }
    }
    // What a held concentration spell offers on its caster's turn for a Bonus Action and no slot: a mark (a card that Moves)
    // whose creatures all dropped to 0 HP moves to a new one; a sustained spell (Witch Bolt) strikes its creature again on a later turn.
    private static void AddMoveOptions(Campaign c, CombatUnit p, Character ch, List<CastChoice> result)
    {
        var b = Board(c);
        if (ConcentrationEffects.Current(c, ch) is not { } held || Card(held.SpellId) is not { } card || b.ActiveActorId != p.Id) return;
        var s = CharacterPlayEngine.SpellSources(ch).FirstOrDefault(x => x.SpellId == held.SpellId && x.Source == held.Source) ??
            CharacterPlayEngine.SpellSources(ch).FirstOrDefault(x => x.SpellId == held.SpellId);
        if (s is null) return;
        bool Free(string time) => time == "action" ? p.ActionAvailable && !p.SurgeAction : time != "bonus" || p.BonusActionAvailable;
        // Crown of Madness: kept with an action on each later turn.
        if (card.Maintain != "" && !Turn(p).Maintained && Free(card.Maintain) &&
            Holds(b).Any(x => x.Hold.SourceId == p.Id && x.Hold.Action == card.Id && x.Hold.Since != b.Standard!.TurnSerial))
            result.Add(new(SpellKey(s.Id, "maintain"), s, p.Id, held.Slot, false, Maintain: true));
        // Call Lightning, Spiritual Weapon, Aura of Vitality: the casting made again on a later turn, at the slot it was cast with.
        if (card.Again != "" && !Turn(p).Again && Free(card.Again))
        {
            var again = new List<CastChoice>();
            AddCardOptions(c, p, ch, s, card, Math.Max(card.Level, held.Slot), card.Again == "bonus", again);
            result.AddRange(again.Select(o => o with { Key = SpellKey(s.Id, "again/" + o.Key), Again = true }));
        }
        if (!card.Moves && card.Sustain.Length == 0 || !p.BonusActionAvailable) return;
        var marked = Holds(b).Where(x => x.Hold.SourceId == p.Id && x.Hold.Action == card.Id).ToArray();
        if (card.Sustain.Length > 0)
        {
            foreach (var (z, _) in marked.Where(x => x.Hold.Since != b.Standard!.TurnSerial && !Body(x.Unit).Dead))
                result.Add(new(SpellKey(s.Id, "sustain/" + z.Id), s, z.Id, 0, true, Sustain: true));
            return;
        }
        if (marked.Length == 0 || marked.Any(x => x.Unit.HitPoints > 0 && !Body(x.Unit).Dead)) return;
        foreach (var z in CardCandidates(c, p, ch, card).Where(z => z.HitPoints > 0))
            result.Add(new(SpellKey(s.Id, "move/" + z.Id), s, z.Id, 0, true, Move: true));
    }
    // Witch Bolt: the arc deals its damage again, no attack roll.
    private void Sustain(Campaign c, CombatUnit p, CombatUnit z, SpellCard card)
    {
        var parts = RollDamage(c, z, card.Sustain);
        Add(c, "combat.cast", p.Id, $"{card.Label} / {z.Name}：电弧持续，" + string.Join("+", parts.Select(x => $"{x.Amount} {x.Type}")) + "伤害；不消耗法术位。", target: z.Id,
            displayText: $"{p.Name}的电弧再次击中{z.Name}。");
        Damage(c, z, p.Id, parts);
    }

    // Heroism prevents a fear from anyone; Protection from Evil and Good a charm or fear from its guarded creature types.
    private static bool Prevented(Campaign c, CombatUnit z, CombatUnit source, string condition) => Modded(z, m => m.Prevents.Contains(condition)).Any(h =>
        h.Mods!.Guards.Length == 0 || Npc(source) && StandardMonsters.Is(BoardCombat.EnemyProfile(c, source), h.Mods.Guards));
    // Protection from Evil and Good: attack rolls of the guarded types against it have Disadvantage.
    private static bool Guarded(Campaign c, CombatUnit z, CombatUnit a) => Npc(a) && Opposed(a, z) &&
        Modded(z, m => m.Guards.Length > 0).Any(h => StandardMonsters.Is(BoardCombat.EnemyProfile(c, a), h.Mods!.Guards));
    // Armor of Agathys: a creature that hits it with a melee attack takes the cold.
    private void Retort(Campaign c, CombatUnit z, CombatUnit a)
    {
        foreach (var hold in Modded(z, m => m.Retort.Length > 0).ToArray())
        {
            if (Body(a).Dead || a.Withdrawn) return;
            var parts = RollDamage(c, a, hold.Mods!.Retort);
            Add(c, "spell_effect", z.Id, $"{hold.Label}：{a.Name}近战命中{z.Name}，受到" + string.Join("+", parts.Select(p => $"{p.Amount} {p.Type}")) + "伤害。", target: a.Id,
                displayText: $"{z.Name}身上的寒霜反噬了{a.Name}。");
            Damage(c, a, z.Id, parts);
        }
    }
    // ── Compelled Duel ──
    // Its source attacks, or casts a spell on, an enemy other than the duelist: the duel ends.
    private static void Challenged(Campaign c, CombatUnit source, IEnumerable<CombatUnit> struck)
    {
        var others = struck.Where(z => Opposed(z, source)).Select(z => z.Id).ToArray();
        foreach (var (u, hold) in Holds(Board(c)).Where(x => x.Hold.SourceId == source.Id && x.Hold.Mods?.Duel == true && others.Any(id => id != x.Unit.Id)).ToArray())
            EndHold(c, u, hold, $"{source.Name}转向其他敌人，{hold.Label}结束。", $"{u.Name}摆脱了{source.Name}的决斗。");
    }
    // An ally of the source damages the duelist.
    private static void Interfered(Campaign c, CombatUnit u, string from)
    {
        if (Board(c).Units.FirstOrDefault(x => x.Id == from) is not { } dealer) return;
        foreach (var hold in Modded(u, m => m.Duel).Where(h => h.SourceId != from && Board(c).Units.FirstOrDefault(x => x.Id == h.SourceId)is { } ally && !Opposed(ally, dealer)).ToArray())
            EndHold(c, u, hold, $"{dealer.Name}插手伤害{u.Name}，{hold.Label}结束。", $"{u.Name}摆脱了决斗。");
    }
    // The source ends its turn more than 30 feet from the duelist.
    private static void DuelTurnEnd(Campaign c, CombatUnit source)
    {
        foreach (var (u, hold) in Holds(Board(c)).Where(x => x.Hold.SourceId == source.Id && x.Hold.Mods?.Duel == true &&
                     CombatGeometry.Distance(source, x.Unit) > 30).ToArray())
            EndHold(c, u, hold, $"{source.Name}回合结束时离{u.Name}超过30尺，{hold.Label}结束。", $"{u.Name}摆脱了决斗。");
    }
    // A duelist won't willingly step to a space more than 30 feet from its source (no farther than it already is).
    private static bool Leashed(Campaign c, CombatUnit u, int x, int y) => Modded(u, m => m.Duel).Any(h =>
        Board(c).Units.FirstOrDefault(s => s.Id == h.SourceId) is { } source && CombatGeometry.Distance(new() { X = x, Y = y }, source) is var far &&
        far > 30 && far > CombatGeometry.Distance(u, source));
    // A duelist turns on its source: anyone else it attacks with Disadvantage.
    private static int DuelOrder(CombatUnit u, CombatUnit z) => Modded(u, m => m.Duel || m.Goaded).Any(h => h.SourceId != z.Id) || Grip(u) is { } grip && grip.SourceId != z.Id ? 1 : 0;

    // Sanctuary ends when the warded creature attacks or casts a spell.
    // Invisibility too (Breaks).
    private static void Unward(Campaign c, CombatUnit u)
    {
        foreach (var hold in Modded(u, m => m.Deters != "" || m.Breaks).ToArray())
            EndHold(c, u, hold, $"{u.Name}发动攻击或施法，{hold.Label}结束。", hold.Mods!.Invisible ? $"{u.Name}现出身形。" : $"{u.Name}身上的{hold.Label}消散了。");
    }
    // A creature about to target a warded one with an attack roll: a failed save turns it away (the caller picks another target or loses the attack).
    private bool Deterred(Campaign c, CombatUnit a, CombatUnit z)
    {
        if (Modded(z, m => m.Deters != "").FirstOrDefault() is not { } hold) return false;
        var check = OwnSave(c, a, hold.Ability, hold.Dc);
        Add(c, "area_save", a.Id, $"{a.Name} / {hold.Label}：{hold.Ability} {RollText(check)} vs DC{hold.Dc}；" +
            (check.Success ? "成功，可以攻击。" : $"失败，不能攻击{z.Name}。"), check: check, target: z.Id,
            displayText: check.Success ? $"{a.Name}无视了{z.Name}身上的庇护。" : $"{a.Name}犹豫了，没有对{z.Name}出手。");
        return !check.Success;
    }
    // The source's spellcasting ability modifier for that spell (Heroism's Temporary Hit Points).
    private static int SpellModifier(Campaign c, string casterId, string spellId)
    {
        if (Board(c).Units.FirstOrDefault(u => u.Id == casterId) is not { } caster || Npc(caster)) return 0;
        var ch = PartyEngine.CharacterFor(c, casterId);
        return SpellAbility(ch, spellId) is { Length: > 0 } ability ? CharacterEngine.Ability(ch, ability) : 0;
    }
    // Dissonant Whispers: it spends its Reaction to move as far from the source as it can; leaving a reach provokes as any move does.
    private void Flee(Campaign c, CombatUnit a, CombatUnit z, string label)
    {
        if (!Reacts(z) || Speed(c, z) == 0) return;
        z.ReactionAvailable = false; z.MovementRemaining = Speed(c, z);
        var path = Away(Board(c), a, z, z.MovementRemaining);
        Add(c, "spell_effect", z.Id, $"{label}：{z.Name}用反应尽可能远离{a.Name}" + (path.Count == 0 ? "，但无路可退。" : $"，移动{path.Count}格。"), target: a.Id,
            displayText: $"{z.Name}惊慌失措，拼命远离{a.Name}。");
        for (int i = 0; i < path.Count; i++)
            c.StandardCombatFlow!.Steps.Insert(i, new() { Kind = "move", ActorId = z.Id, X = path[i].X, Y = path[i].Y });
    }
    // The way as far from a creature as the budget goes: always farther, by the cells least watched by z's foes.
    private static List<(int X, int Y)> Away(CombatState b, CombatUnit from, CombatUnit z, int budget)
    {
        var at = new CombatUnit { Id = z.Id, X = z.X, Y = z.Y, Standard = z.Standard }; var path = new List<(int X, int Y)>();
        int Far(int x, int y) => Math.Max(Math.Abs(x - from.X), Math.Abs(y - from.Y));
        int Watched(int x, int y) => b.Units.Count(u => Opposed(u, z) && Able(u) && Math.Max(Math.Abs(u.X - x), Math.Abs(u.Y - y)) <= 1);
        while (CombatGeometry.Steps(b, at).Where(s => CombatGeometry.StepCost(b, at, s.X, s.Y) <= budget && Far(s.X, s.Y) > Far(at.X, at.Y))
                   .OrderByDescending(s => Far(s.X, s.Y)).ThenBy(s => Watched(s.X, s.Y)).Cast<(int X, int Y)?>().FirstOrDefault() is { } cell)
        {
            budget -= CombatGeometry.StepCost(b, at, cell.X, cell.Y); at.X = cell.X; at.Y = cell.Y; path.Add(cell);
        }
        return path;
    }

    // ── Command: the commanded creature's turn ──
    private static string OrderName(string order) => order switch { "approach" => "过来", "drop" => "放下", "flee" => "逃跑", "grovel" => "趴下", _ => "站住" };
    private static string OrderText(string order) => order switch
    {
        "approach" => "沿最短路线走向你，进入你5尺内即结束回合",
        "drop" => "丢下手中之物并结束回合",
        "flee" => "用整个回合以最快方式远离你",
        "grovel" => "倒地并结束回合",
        _ => "不移动，不执行动作或附赠动作"
    };
    // Where it may still act from (an approach that stops short of the caster), or null when the order spends its turn.
    private (int X, int Y)? Obey(Campaign c, CombatUnit u, StandardHold order)
    {
        var b = Board(c); var source = Unit(c, order.SourceId); string name = OrderName(order.Command!);
        void Say(string text, string shown) => Add(c, "spell_effect", u.Id, $"{order.Label}「{name}」：{u.Name}{text}", target: source.Id, displayText: shown);
        switch (order.Command)
        {
            case "grovel":
                Prone(c, u); Say("倒地，结束回合。", $"{u.Name}扑倒在地。"); return null;
            case "drop":
                Say("丢下手中之物，结束回合（丢下什么由主持叙述）。", $"{u.Name}松手丢下了手里的东西。"); return null;
            case "halt":
                Say("原地不动，不执行动作或附赠动作。", $"{u.Name}僵在原地。"); return null;
            case "flee":
            {
                u.ActionAvailable = false; Dash(c, u);
                var away = Away(b, source, u, u.MovementRemaining);
                Say($"以疾走远离{source.Name}，移动{away.Count}格。", $"{u.Name}掉头就跑。");
                foreach (var cell in away) Queue(c, new() { Kind = "move", ActorId = u.Id, X = cell.X, Y = cell.Y });
                return null;
            }
            default:
            {
                bool Close(int x, int y) => Math.Max(Math.Abs(x - source.X), Math.Abs(y - source.Y)) <= 1;
                var path = Close(u.X, u.Y) ? [] : CombatGeometry.Path(b, u, Close, Through(c, u)); var end = (X: u.X, Y: u.Y);
                foreach (var cell in Afforded(b, u, path, u.MovementRemaining))
                {
                    end = cell; Queue(c, new() { Kind = "move", ActorId = u.Id, X = cell.X, Y = cell.Y });
                }
                bool close = Close(end.X, end.Y);
                Say(close ? $"走到{source.Name}身旁，结束回合。" : $"沿最短路线走向{source.Name}。", $"{u.Name}不由自主地走向{source.Name}。");
                return close ? null : end;
            }
        }
    }

    // ── weapon cantrips (Shillelagh, True Strike) ──
    // True Strike's weapon must be one the caster is proficient with.
    private static bool Wields(Campaign c, CombatUnit u, SpellWeapon weapon) => Weapon(c, u) is { } w && (weapon.Ids.Length == 0 || weapon.Ids.Contains(w.Id)) &&
        (!weapon.Strike || WeaponProficient(PartyEngine.CharacterFor(c, u.Id), w.Id));
    // The creatures one attack with the held weapon can reach now.
    private static CombatUnit[] WeaponTargets(Campaign c, CombatUnit p, SpellWeapon weapon)
    {
        var w = Weapon(c, p)!; var ch = PartyEngine.CharacterFor(c, p.Id);
        if (AmmunitionBlock(ch, w) != "") return [];
        return Board(c).Units.Where(z => Enemy(z) && !z.Withdrawn && !Body(z).Dead && PresentedTarget(c, p, z) && AttackMode(c, p, z, w) is var mode &&
            mode != "" && (!weapon.Melee || mode == "melee")).ToArray();
    }
    // How a weapon cantrip shapes this attack: True Strike's (cast) or a held one the weapon fits (Shillelagh). The spellcasting
    // ability replaces the weapon's (Shillelagh: when it is higher); the hit deals the damage type the target takes worse.
    private static (WeaponProfile Profile, string Ability, StandardExtra? Extra)? WeaponMagic(Campaign c, CombatUnit u, Character ch, WeaponProfile w,
        CombatUnit z, string mode, string stat, SheetSpellOption? cast)
    {
        SpellCard? card = cast is not null ? SpellCards.Get(cast.SpellId) : Body(u).Holds.Where(h => h.SourceId == u.Id).Select(h => Card(h.Action))
            .FirstOrDefault(k => k?.Weapon is { Strike: false } held && (!held.Melee || mode == "melee") && Wields(c, u, held));
        if (card?.Weapon is not { } weapon) return null;
        string ability = cast?.Ability ?? SpellAbility(ch, card.Id);
        if (cast is null && CharacterEngine.Ability(ch, stat) > CharacterEngine.Ability(ch, ability)) ability = stat;
        int tier = CantripScale(ch) - 1;
        static int Rank(string defense) => defense switch { "immune" => 0, "resistant" => 1, "vulnerable" => 3, _ => 2 };
        string type = Rank(Defense(c, z, weapon.Type)) > Rank(Defense(c, z, w.DamageType)) ? weapon.Type : w.DamageType;
        var profile = (weapon.Dice.Length > 0 ? w with { Dice = weapon.Dice[tier].Count, Die = weapon.Dice[tier].Die, Flat = 0 } : w) with { DamageType = type };
        var extra = weapon.Extra.Length > 0 && weapon.Extra[tier].Count > 0 ? new StandardExtra(card.Label, weapon.Extra[tier].Count, weapon.Extra[tier].Die, 0, weapon.Extra[tier].Type) : null;
        return (profile, ability, extra);
    }
    private static string WeaponText(Character ch, SheetSpellOption s, SpellCard card, SpellWeapon weapon)
    {
        int tier = CantripScale(ch) - 1;
        string named = weapon.Ids.Length == 0 ? "手中武器" : string.Join("或", weapon.Ids.Select(id => PlayCatalog.Equipment(id)!.Name));
        string dice = weapon.Dice.Length > 0 ? $"伤害骰变为{weapon.Dice[tier].Count}d{weapon.Dice[tier].Die}，" : "";
        string extra = weapon.Extra.Length > 0 && weapon.Extra[tier].Count > 0 ? $"额外{weapon.Extra[tier].Count}d{weapon.Extra[tier].Die} {weapon.Extra[tier].Type}伤害，" : "";
        return weapon.Strike
            ? $"以{named}立即攻击一次，攻击和伤害用{s.Ability[..3].ToUpperInvariant()}；{dice}{extra}伤害类型取{weapon.Type}或武器原类型中对目标更有利者。"
            : $"{card.Duration / 10}分钟内，{named}的{(weapon.Melee ? "近战" : "")}攻击可用{s.Ability[..3].ToUpperInvariant()}（取较高者），{dice}{extra}" +
              $"伤害类型取{weapon.Type}或武器原类型中对目标更有利者；放开武器或再次施放即结束。";
    }
    // The spellcasting ability a character casts this spell with (the best of its sources).
    private static string SpellAbility(Character ch, string spellId) => CharacterPlayEngine.SpellSources(ch).Where(s => s.SpellId == spellId && s.Ability != "")
        .OrderByDescending(s => CharacterEngine.Ability(ch, s.Ability)).Select(s => s.Ability).FirstOrDefault() ?? "";
}
