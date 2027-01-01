namespace DiceRealm.Server.Domain;

// Spells settled from their cards (SpellCards): whom they reach, the attack or the save, damage, healing,
// Temporary Hit Points and what a hit, a failed save or the casting itself does. What a spell leaves on a creature
// (a condition, a buff, a mark) lives in a hold whose source is the caster; the holds of a concentration spell end
// with the concentration.
public sealed partial class StandardCombatEngine
{
    // A spell the card settles whole; Settled: one cast with an action or a Bonus Action on the own turn.
    private static SpellCard? Card(string? spellId) => spellId is not null && SpellCards.All.TryGetValue(spellId, out var card) && card.Complete ? card : null;
    private static SpellCard? Settled(string? spellId) => Card(spellId) is { Time: "action" or "bonus" } card ? card : null;
    // Produce Flame: the flame lit in hand, for the card's duration.
    private static bool Readied(Campaign c, Character ch, SpellCard card) => (ch.Effects ?? []).Any(e => e.Id == card.Id && e.ExpiresAtSeconds > c.ElapsedSeconds) &&
        (!card.Concentration || ConcentrationEffects.Current(c, ch)?.SpellId == card.Id);
    private static int Above(SpellCard card, int slot) => Math.Max(0, slot - card.Level);
    private static int Tier(SpellCard card, Character ch) => card.Cantrip ? CantripScale(ch) : 1;
    private static int SpellRange(SpellCard card, Character ch) => card.Stabilize ? card.Range << (Tier(card, ch) - 1) : card.Range;
    private static int TargetCount(SpellCard card, int slot) => card.Count + card.PerSlot * Above(card, slot);
    // Healing: dice, all Hit Points, or a shared pool; a restoration ends conditions.
    // A lasting area that heals the caster's side (Conjure Celestial) heals as the area acts, not as a healing spell.
    internal static bool Heals(SpellCard card) => !card.ZoneSave && (card.Heal is not null || card.HealFull || card.HealPool > 0);
    private static bool Restores(SpellCard card) => card.Revive == 0 && (Heals(card) || card.Cures.Length > 0);
    // Revivify, Raise Dead: a dead companion within the card's time.
    internal static bool Revivable(Character t, long now, SpellCard card) => card.Revive > 0 && GameLifecycle.Dead(t) && now - t.DiedAtSeconds <= card.Revive;
    internal static Character Revived(Character t, SpellCard card) => t with
    {
        HitPoints = card.ReviveFull ? t.MaxHitPoints : 1, Conditions = t.Conditions.Where(x => x is not ("Dead" or "Unconscious") && !card.Cures.Contains(x)).ToArray(),
        Dying = null, DiedAtSeconds = 0, Ordeal = card.Ordeal ? 4 : t.Ordeal
    };
    // Arcane Vigor: the caster's unexpended Hit Point Dice, the largest first.
    private static int[] HitDiePool(Character ch) => (ch.Advancement is null ? [BuildRuntime.HitDie(ch)] : AdvancementRest.Dice(ch).Select(d => d.Sides).ToArray())
        .SelectMany(sides => Enumerable.Repeat(sides, Math.Max(0, CharacterEngine.Value(ch, $"Hit Dice (d{sides})")))).OrderDescending().ToArray();
    // A healing spell goes to the hurt, a restoration to one with something it ends.
    private static bool Needs(Campaign c, CombatUnit z, SpellCard card) => card.Dispels ? Body(z).Holds.Any(h => SpellCards.All.ContainsKey(h.Action)) : !Restores(card) || card.Effect is not null ||
        Heals(card) && z.HitPoints < z.MaxHitPoints || Curable(c, z, card.Cures).Length > 0;
    // Magic Weapon touches a nonmagical weapon the creature holds; Warding Bond another creature.
    internal static bool Takes(Character? ch, string casterId, string targetId, SpellCard card) => card.Effect?.Mods is not { } m ||
        (m.WeaponBonus == 0 || ch is not null && PlayCatalog.ActiveWeapon(ch) is { } held && MagicItems.Find(ch, held.Id) is null && MagicItems.Enhancement(ch, held.Id) == 0) &&
        (!m.Bond || casterId != targetId);
    // What of these the creature has: conditions, a curse spell's hold, exhaustion, a lowered Hit Point maximum.
    private static string[] Curable(Campaign c, CombatUnit z, string[] cures) => cures.Where(x => x switch
    {
        "exhaustion" => Exhaustion(c, z) > 0,
        "drain" => !Npc(z) && PartyEngine.CharacterFor(c, z.Id).DrainedHitPoints > 0,
        "curse" => Body(z).Holds.Any(h => Card(h.Action)?.Curse == true),
        "Unconscious" => Body(z).Conditions.Contains(x) && z.HitPoints > 0,
        _ => Body(z).Conditions.Contains(x)
    }).ToArray();
    // Ends them: the holds that bring them, then the conditions themselves; one level of exhaustion; the lowered maximum.
    internal static string CureName(string x) => x switch { "exhaustion" => "一级力竭", "drain" => "HP上限降低", "curse" => "诅咒", _ => Named([x]) };
    private static string[] Cure(Campaign c, CombatUnit z, string[] cures)
    {
        var ended = new List<string>();
        foreach (var x in Curable(c, z, cures))
        {
            foreach (var hold in Body(z).Holds.Where(h => x == "curse" ? Card(h.Action)?.Curse == true : h.Conditions.Contains(x)).ToArray())
                EndHold(c, z, hold, $"{hold.Label}从{z.Name}身上解除。", "");
            if (Rules.Conditions.Contains(x)) RemoveCondition(c, z, x);
            if (!Npc(z) && x == "exhaustion") PartyEngine.SetCharacter(c, z.Id, PartyEngine.CharacterFor(c, z.Id) is var t ? t with { Exhaustion = t.Exhaustion - 1 } : t);
            if (!Npc(z) && x == "drain")
            {
                var t = PartyEngine.CharacterFor(c, z.Id); z.MaxHitPoints += t.DrainedHitPoints;
                PartyEngine.SetCharacter(c, z.Id, t with { MaxHitPoints = z.MaxHitPoints, DrainedHitPoints = 0 });
            }
            ended.Add(CureName(x));
        }
        return ended.ToArray();
    }
    // Separate attacks of one casting: a cantrip's beams by tier, or a spell's rays and one more per slot level above.
    private static int Rays(SpellCard card, Character ch, int slot) => card.Beams ? CantripScale(ch) : card.Rays + card.PerSlot * Above(card, slot);
    // Later rays come from the same casting: the same spell and slot.
    private static bool NextRay(CombatUnit u, SheetSpellOption source) => Body(u).BeamsRemaining > 0 && Body(u).BeamSource == source.Id;
    // Each damage part with its per-slot and cantrip growth, the die against a wounded target and the chosen type.
    private static (int Count, int Die, int Bonus, string Type)[] CardParts(SpellCard card, Character ch, int slot, string type, CombatUnit? target = null) =>
        card.Damage.Select((d, i) =>
        {
            var up = card.Upcast.FirstOrDefault(u => u.Type == d.Type);
            bool chosen = type != "" && card.DamageChoices.Length > 0 && card.DamageChoices[0] == d.Type;
            return (d.Count * (card.Beams ? 1 : Tier(card, ch)) + (up?.Count ?? 0) * Above(card, slot),
                card.HurtDie > 0 && target is not null && target.HitPoints < target.MaxHitPoints ? card.HurtDie : d.Die,
                d.Bonus + (up?.Bonus ?? 0) * Above(card, slot) + (card.DamageAbility && i == 0 ? CharacterEngine.Ability(ch, SpellAbility(ch, card.Id)) : 0),
                chosen ? type : d.Type);
        }).ToArray();
    private static (int Count, int Die, int Bonus, string Type) CardDamage(SpellCard card, Character ch, int slot, string type, CombatUnit? target = null) =>
        CardParts(card, ch, slot, type, target)[0];
    private static string PartsText((int Count, int Die, int Bonus, string Type)[] parts) =>
        string.Join("和", parts.Select(p => $"{p.Count}d{p.Die}{(p.Bonus != 0 ? p.Bonus.ToString("+0;-0") : "")} {p.Type}"));
    // One roll of each part (an Agonizing Blast's bonus on the first).
    private (StandardDamagePart[] Parts, string Text) RollParts((int Count, int Die, int Bonus, string Type)[] parts, int extra = 0)
    {
        var rolled = parts.Select((p, i) => (p, RollSpellDice(p.Count, p.Die, p.Bonus + (i == 0 ? extra : 0), 0))).ToArray();
        return (rolled.Select(x => new StandardDamagePart(x.Item2.Total, x.p.Type)).Where(x => x.Amount > 0).ToArray(),
            string.Join("，", rolled.Select(x => $"{x.p.Count}d{x.p.Die} [{string.Join(",", x.Item2.Rolls)}]" +
                (x.Item2.Total - x.Item2.Rolls.Sum() is var f and not 0 ? f.ToString("+0;-0") : "") + $" = {x.Item2.Total} {x.p.Type}")));
    }
    private static string Ability3(string ability) => ability[..3].ToUpperInvariant();
    private static string TypeNames(string[] types) => string.Join("和", types.Select(t => t switch
    {
        "aberration" => "异怪", "beast" => "野兽", "celestial" => "天界生物", "construct" => "构装体", "dragon" => "龙", "elemental" => "元素", "fey" => "精类",
        "fiend" => "邪魔", "giant" => "巨人", "humanoid" => "类人生物", "monstrosity" => "怪兽", "ooze" => "泥怪", "plant" => "植物", "undead" => "不死生物", _ => t
    }));
    private static bool Spoken(string spellId) => AdvancementCatalog.Spell(spellId).Needs("V");
    private static bool Gestured(string spellId) => AdvancementCatalog.Spell(spellId).Needs("S");

    // ── whom a spell can reach ──
    private static CombatUnit[] CardCandidates(Campaign c, CombatUnit p, Character ch, SpellCard card)
    {
        var b = Board(c); int range = SpellRange(card, ch);
        return b.Units.Where(z => !z.Withdrawn && (card.Revive > 0 ? !Npc(z) && Body(z).Dead && Revivable(PartyEngine.CharacterFor(c, z.Id), c.ElapsedSeconds, card) : !Body(z).Dead) &&
            (card.Who switch { "foe" => Enemy(z) && PresentedTarget(c, p, z), "ally" => !Enemy(z), _ => !Enemy(z) || PresentedTarget(c, p, z) }) &&
            // A melee spell attack with no range (Vampiric Touch) reaches as a touch does.
            (card.Touch || card.Attack == "melee" && range == 0 ? z.Id == p.Id || CombatGeometry.Reach(b, p, z) : z.Id == p.Id || CombatGeometry.Distance(p, z) <= range && Sees(c, p, z)) &&
            Needs(c, z, card) && (!card.Stabilize || Dying(z)) && Takes(Npc(z) ? null : PartyEngine.CharacterFor(c, z.Id), p.Id, z.Id, card) &&
            (card.Effect?.Mods?.ArmorBase is not > 0 || !Npc(z) && !CharacterEngine.Armored(PartyEngine.CharacterFor(c, z.Id))) &&
            (card.CreatureTypes.Length == 0 || (Npc(z) ? StandardMonsters.Is(BoardCombat.EnemyProfile(c, z), card.CreatureTypes) : card.CreatureTypes.Contains("humanoid"))) &&
            (card.Save == "" || !Npc(z) || StandardMonsters.Save(BoardCombat.EnemyProfile(c, z), card.Save) is not null)).ToArray();
    }
    // The cells of an area: from the caster (emanation, cone, cube) or on a point within range (sphere).
    private static IEnumerable<(int[][] Cells, int X, int Y)> Placements(Campaign c, CombatUnit p, SpellArea area, int range)
    {
        var b = Board(c); int n = area.Size / 5;
        switch (area.Origin, area.Shape)
        {
            case ("self", "emanation"):
                yield return (Block(p.X - n, p.Y - n, 2 * n + 1).Where(xy => xy[0] != p.X || xy[1] != p.Y).ToArray(), p.X, p.Y);
                break;
            case ("self", "cone"):
                foreach (var cone in Cones(p, n)) yield return (cone, -1, -1);
                break;
            case ("self", "cube"):
                foreach (var cube in CubePlacements(p, n)) yield return (cube, -1, -1);
                break;
            // A spell's line is 5 feet wide (Lightning Bolt).
            case ("self", "line"):
                foreach (var line in Lines(p, n, Math.Max(1, area.Width / 5))) yield return (line, -1, -1);
                break;
            case ("point", "cube" or "square"):
                for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                {
                    var corner = new CombatUnit { X = x, Y = y };
                    if (CombatGeometry.Distance(p, corner) > range || CombatGeometry.Cover(b, p, corner) == 99) continue;
                    yield return (Block(x, y, n), x, y);
                }
                break;
            // A straight wall from a point, along a row or a column; its burning side faces away from the caster.
            case ("point", "wall"):
                for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                {
                    var start = new CombatUnit { X = x, Y = y };
                    if (CombatGeometry.Obstacle(b, x, y) || CombatGeometry.Distance(p, start) > range || CombatGeometry.Cover(b, p, start) == 99) continue;
                    foreach (var (dx, dy) in new[] { (1, 0), (0, 1) })
                    {
                        // Up to the board's edge or the first solid obstacle.
                        var line = Enumerable.Range(0, n).Select(i => new[] { x + dx * i, y + dy * i })
                            .TakeWhile(xy => CombatGeometry.Inside(b, xy[0], xy[1]) && !CombatGeometry.Obstacle(b, xy[0], xy[1])).ToArray();
                        int nx = dy == 0 ? 0 : x >= p.X ? 1 : -1, ny = dx == 0 ? 0 : y >= p.Y ? 1 : -1;
                        var side = Enumerable.Range(1, area.Side / 5).SelectMany(k => line.Select(xy => new[] { xy[0] + nx * k, xy[1] + ny * k }));
                        yield return ([.. line, .. side], x, y);
                    }
                }
                break;
            // A cylinder stands on the grid as a sphere of its radius.
            case ("point", "sphere" or "cylinder"):
                for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                {
                    var point = new CombatUnit { X = x, Y = y };
                    if (CombatGeometry.Obstacle(b, x, y) || CombatGeometry.Distance(p, point) > range || CombatGeometry.Cover(b, p, point) == 99) continue;
                    yield return (Block(x - n, y - n, 2 * n + 1), x, y);
                }
                break;
        }
    }
    // The free spaces a teleport reaches: in range, not blocked or taken, and seen when the card asks for it.
    private static IEnumerable<(int X, int Y)> Landings(Campaign c, CombatUnit p, int feet, bool seen)
    {
        var b = Board(c);
        for (int y = 0; y < b.Height; y++)
        for (int x = 0; x < b.Width; x++)
        {
            var spot = new CombatUnit { X = x, Y = y };
            if ((x == p.X && y == p.Y) || CombatGeometry.Obstacle(b, x, y) || CombatGeometry.Occupants(b, new() { Team = p.Team, X = x, Y = y }, x, y).Any() ||
                CombatGeometry.Distance(p, spot) > feet || seen && (CombatGeometry.Cover(b, p, spot) == 99 || Obscured(c, p, spot))) continue;
            yield return (x, y);
        }
    }
    // Who an area catches: a self-made shape, or one for others, spares the caster; total cover from its origin shelters;
    // "of your choice" takes only foes. A cube or a square is placed by its corner.
    // allies: the creatures "of your choice" are the caster's side (a healing area).
    private static CombatUnit[] Caught(Campaign c, CombatUnit p, SpellArea area, int[][] cells, CombatUnit origin, bool allies = false)
    {
        var b = Board(c);
        return b.Units.Where(u => !u.Withdrawn && !Body(u).Dead && cells.Any(xy => xy[0] == u.X && xy[1] == u.Y) && (area.Origin != "self" && !area.Others || u.Id != p.Id) &&
            (!area.Choice || (allies ? !Enemy(u) : Enemy(u) && PresentedTarget(c, p, u))) && CombatGeometry.Cover(b, origin, u) != 99).ToArray();
    }
    private static void AddCardOptions(Campaign c, CombatUnit p, Character ch, SheetSpellOption s, SpellCard card, int slot, bool bonus, List<CastChoice> result)
    {
        var b = Board(c);
        if (card.Ready && !Readied(c, ch, card)) { result.Add(new(SpellKey(s.Id, "ready"), s, p.Id, slot, true)); return; }
        if (card.Darts > 0) { if (MissileTargets(c, p, card).Length > 0) result.Add(new(SpellKey(s.Id, p.Id), s, p.Id, slot, bonus)); return; }
        if (card.Weapon is { } weapon)
        {
            if (!Wields(c, p, weapon)) return;
            if (weapon.Strike)
                foreach (var z in WeaponTargets(c, p, weapon)) result.Add(new(SpellKey(s.Id, z.Id), s, z.Id, slot, bonus));
            else result.Add(new(SpellKey(s.Id, p.Id), s, p.Id, slot, bonus));
            return;
        }
        switch (card.Target)
        {
            // Summon Beast: each free space in range the caster sees, in each form.
            case "self" when card.Summon is { } summon:
                foreach (var (x, y) in Landings(c, p, card.Range, true))
                    foreach (var form in summon.Forms.Where(f => SpellSummon.Count(f, CharacterEngine.Ability(ch, s.Ability)) > 0))
                        result.Add(new(SpellKey(s.Id, $"sm/{x},{y}/{form.Id}"), s, p.Id, slot, bonus, x, y, Type: form.Id, Cells: [[x, y]]));
                break;
            // Misty Step, Dimension Door: each free space it can reach, with or without a willing creature beside the caster.
            case "self" when card.Teleport > 0:
                var along = b.Units.Where(z => z.Id != p.Id && !Enemy(z) && !z.Withdrawn && !Body(z).Dead && card.Companion && CombatGeometry.Distance(p, z) <= 5).ToArray();
                foreach (var (x, y) in Landings(c, p, card.Teleport, card.Seen))
                    foreach (var friend in along.Select(z => z.Id).Prepend(p.Id))
                        result.Add(new(SpellKey(s.Id, $"tp/{x},{y}/{friend}"), s, friend, slot, bonus, x, y, Cells: [[x, y]]));
                break;
            // Arcane Vigor: only with a Hit Point Die left and Hit Points to regain.
            case "self" when card.HitDice > 0:
                if (HitDiePool(ch).Length > 0 && p.HitPoints < p.MaxHitPoints) result.Add(new(SpellKey(s.Id, p.Id), s, p.Id, slot, bonus));
                break;
            case "self":
                // Fire Shield: warm or chill.
                foreach (string type in card.DamageChoices.Length > 0 ? card.DamageChoices : [""])
                    result.Add(new(SpellKey(s.Id, p.Id + (type == "" ? "" : "|" + type)), s, p.Id, slot, bonus, Type: type));
                break;
            case "creature":
                // Guidance offers the skills a check in this fight can use.
                foreach (var z in CardCandidates(c, p, ch, card).Where(z => !(card.Distinct && NextRay(p, s) && Body(p).BeamStruck?.Contains(z.Id) == true)))
                    foreach (string type in card.Skills.Length > 0 ? card.Skills.Where(CombatSkills.Contains) : card.DamageChoices.Length > 0 ? card.DamageChoices :
                                 card.CureOne ? Curable(c, z, card.Cures) : card.Abilities.Length > 0 ? card.Abilities : card.ConditionChoices.Length > 0 ? card.ConditionChoices : card.Variants.Length > 0 && !card.VariantRoll ? card.Variants.Select(v => v.Id) : [""])
                        result.Add(new(SpellKey(s.Id, z.Id + "|" + type), s, z.Id, slot, bonus, Type: type));
                break;
            // Chain Lightning: a first target, then up to Count more within Chain feet of it.
            case "creatures" when card.Chain > 0:
                var reach = CardCandidates(c, p, ch, card);
                foreach (var first in reach)
                {
                    var near = reach.Where(z => z.Id != first.Id && CombatGeometry.Distance(first, z) <= card.Chain).ToArray();
                    foreach (var group in near.Length == 0 ? [[]] : Groups(near, TargetCount(card, slot)))
                        result.Add(new(SpellKey(s.Id, first.Id + "," + string.Join(",", group.Select(u => u.Id)) + "|"), s, first.Id, slot, bonus,
                            Targets: [first.Id, .. group.Select(u => u.Id)]));
                }
                break;
            case "creatures":
                foreach (var group in Groups(CardCandidates(c, p, ch, card), TargetCount(card, slot)))
                    foreach (string order in card.Commands.Length > 0 ? card.Commands : card.Abilities.Length > 0 ? card.Abilities : card.ConditionChoices.Length > 0 ? card.ConditionChoices : [""])
                        result.Add(new(SpellKey(s.Id, string.Join(",", group.Select(u => u.Id)) + "|" + order), s, group[0].Id, slot, bonus, Type: order, Targets: group.Select(u => u.Id).ToArray()));
                break;
            case "area":
                var seen = new HashSet<string>();
                foreach (var (shape, px, py) in Placements(c, p, card.Area! with { Size = card.Area.Size + card.AreaPerSlot * Above(card, slot) }, SpellRange(card, ch)))
                {
                    var cells = shape.Where(xy => CombatGeometry.Inside(b, xy[0], xy[1])).ToArray();
                    if (cells.Length == 0) continue;
                    var origin = px < 0 ? p : new CombatUnit { X = px, Y = py };
                    // Hypnotic Pattern: only who can see the area is caught.
                    var caught = Caught(c, p, card.Area!, cells, origin, Heals(card)).Where(u => !card.Seen || !Body(u).Conditions.Contains("Blinded")).ToArray();
                    // Slow: up to Count creatures of the caster's choice in it, its foes first.
                    if (card.Count > 1 && !Heals(card)) caught = caught.OrderBy(u => Enemy(u) ? 0 : 1).Take(TargetCount(card, slot)).ToArray();
                    // Mass Cure Wounds: the hurt of the caster's choice in it, the most hurt first, up to Count.
                    if (Heals(card))
                    {
                        caught = caught.Where(u => u.HitPoints < u.MaxHitPoints).OrderBy(u => u.HitPoints - u.MaxHitPoints).Take(TargetCount(card, slot)).ToArray();
                        if (caught.Length == 0 || !seen.Add(string.Join(",", caught.Select(u => u.Id).Order()))) continue;
                        result.Add(new(SpellKey(s.Id, "cells/" + string.Join(";", cells.Select(xy => xy[0] + "," + xy[1]))), s, p.Id, slot, bonus, px, py,
                            Targets: caught.Select(u => u.Id).ToArray(), Cells: cells));
                        continue;
                    }
                    // Placements that differ only in creatures the caster can't perceive, or not at all, are one choice. Ground (Grease,
                    // Entangle) is laid anywhere in range, even where no one stands yet; its cells tell those placements apart.
                    var seenCaught = caught.Where(u => !Enemy(u) || PresentedTarget(c, p, u)).ToArray();
                    // Wall of Force and Wall of Stone go up only where no one stands.
                    if (card.ZoneBlocks && card.Damage.Length == 0 && caught.Length > 0 || !card.Lasting && !seenCaught.Any(Enemy) || card.Save != "" && caught.Any(u => Npc(u) && StandardMonsters.Save(BoardCombat.EnemyProfile(c, u), card.Save) is null) ||
                        !seen.Add((card.Lasting ? string.Join(";", cells.Select(xy => xy[0] + "," + xy[1])) + "|" : "") +
                            string.Join(",", seenCaught.Select(u => u.Id + ":" + (card.Save == "dexterity" && !card.NoCover ? CombatGeometry.Cover(b, origin, u) : 0)).Order()))) continue;
                    double mx = cells.Average(xy => xy[0]), my = cells.Average(xy => xy[1]);
                    var middle = px >= 0 ? [px, py] : cells.MinBy(xy => (xy[0] - mx) * (xy[0] - mx) + (xy[1] - my) * (xy[1] - my))!;
                    // Spirit Guardians, Destructive Wave: one choice for each damage type the caster may pick.
                    foreach (string type in card.DamageChoices.Length > 0 && card.Damage.Length > 0 ? card.DamageChoices : [""])
                        // The same cells from another point (a board-wide area) differ in cover, so the point is part of the choice.
                        result.Add(new(SpellKey(s.Id, "cells/" + string.Join(";", cells.Select(xy => xy[0] + "," + xy[1])) + $"@{middle[0]},{middle[1]}" + (type == "" ? "" : "|" + type)), s, p.Id, slot, bonus, middle[0], middle[1],
                            Type: type, Targets: caught.Select(u => u.Id).ToArray(), Cells: cells));
                }
                break;
        }
    }

    // A reaction to its trigger: on the caster itself (Shield, unless it already holds), or at the creature that set it off (Hellish Rebuke).
    private static void AddReactionOptions(Campaign c, CombatUnit p, Character ch, SheetSpellOption s, SpellCard card, int slot, string sourceId, List<CastChoice> result)
    {
        if (card.Target == "self")
        {
            if (!Body(p).Holds.Any(h => h.SourceId == p.Id && h.Action == card.Id)) result.Add(new(SpellKey(s.Id, p.Id), s, p.Id, slot, false));
        }
        else if (CardCandidates(c, p, ch, card).FirstOrDefault(z => z.Id == sourceId) is { } z) result.Add(new(SpellKey(s.Id, z.Id), s, z.Id, slot, false));
    }

    // A ready leap: on to a creature the caster sees within the card's Leap feet of the last one hit, at no further cost.
    private static void AddLeapOptions(Campaign c, CombatUnit p, Character ch, List<CastChoice> result)
    {
        if (Body(p).Leap is not { Ready: true } leap || CharacterPlayEngine.SpellSources(ch).FirstOrDefault(s => s.SpellId == leap.SpellId && s.Ability != "") is not { } source) return;
        var card = SpellCards.Get(leap.SpellId); var from = Unit(c, leap.FromId);
        foreach (var z in Board(c).Units.Where(z => z.Id != p.Id && !z.Withdrawn && !Body(z).Dead && !leap.Struck.Contains(z.Id) && Sees(c, p, z) &&
                     (Enemy(z) ? PresentedTarget(c, p, z) : card.Who != "foe") && CombatGeometry.Distance(from, z) <= card.Leap))
            result.Add(new(SpellKey(source.Id, "leap/" + z.Id), source, z.Id, leap.Slot, false, Type: leap.Type, Leap: true));
    }

    // ── how a choice reads ──
    private static string Ends(string ends, int rounds) => ends switch
    {
        "spell" => rounds >= 10 ? $"，至法术结束（最多{rounds / 10}分钟）" : "，至法术结束",
        "source-turn-end" => "，至你下回合结束",
        "source-turn-start" => "，至你下回合开始",
        "target-turn-end" => "，至其下回合结束",
        "target-turn-start" => "，至其下回合开始",
        "repeat" => "，其每回合结束时重复豁免",
        "repeat-unseen" => "，其回合结束时若看不见你则重复豁免",
        "repeat-three" => "，其每回合结束时重复豁免，累计三次成功则结束",
        "repeat-start" => "，其每回合开始受伤后重复豁免，成功则结束",
        "repeat-source-start" => "，你的下回合开始时再豁免，成功则结束",
        "target-turn-end-save" => "，至其下回合结束，届时再豁免",
        _ => ""
    };
    private static string ModsText(RuleMods m)
    {
        string next = m.Once ? "下一次" : "每次";
        static string Die(int d) => (d > 0 ? "加" : "减") + "1d" + Math.Abs(d);
        var parts = new List<string>();
        if (m.AttackDie != 0 && m.AttackDie == m.SaveDie) parts.Add($"{next}攻击检定和豁免{Die(m.AttackDie)}");
        else
        {
            if (m.AttackDie != 0) parts.Add($"{next}攻击检定{Die(m.AttackDie)}");
            if (m.SaveDie != 0) parts.Add($"{next}豁免{Die(m.SaveDie)}");
        }
        if (m.Duel) parts.Add("对施法者以外的生物攻击检定具有劣势，不能主动移到离施法者30尺以外；施法者攻击或对其他敌人施法、施法者的同伴伤害它、施法者回合结束时离它超过30尺，法术即结束");
        if (m.ArmorBase > 0) parts.Add($"未穿护甲时基础AC为{m.ArmorBase}+DEX，穿上护甲即结束");
        if (m.Ac != 0) parts.Add($"AC{m.Ac:+0;-0}");
        if (m.Speed != 0) parts.Add($"速度{m.Speed:+0;-0}尺");
        if (m.Exposed) parts.Add($"对它的{(m.Once ? "下一次" : "")}攻击检定具有优势");
        if (m.Warded != 0) parts.Add($"对它的攻击掷骰减1d{m.Warded}");
        if (m.Hampered) parts.Add($"{(m.Once ? "下一次" : "")}攻击检定具有劣势");
        if (m.NoReactions) parts.Add("不能反应");
        if (m.NoOpportunity) parts.Add("不能借机攻击");
        if (m.NoHealing) parts.Add("不能恢复生命");
        if (m.Dash) parts.Add("施放时疾走，之后可用附赠动作疾走");
        parts.AddRange(m.Marked.Select(d => $"被施法者的攻击检定命中时额外受{d.Count}d{d.Die} {d.Type}伤害"));
        parts.AddRange(m.Strikes.Select(d => $"{(m.Nearby > 0 ? $"攻击命中{m.Nearby}尺内的生物" : m.Melee ? "近战攻击命中" : "武器攻击命中")}时额外{d.Count}d{d.Die}{(d.Type == "" ? "" : " " + d.Type)}伤害"));
        parts.AddRange(m.Immune.Select(id => $"不受{SpellCards.Get(id).Label}伤害"));
        if (m.Prevents.Length > 0) parts.Add((m.Guards.Length > 0 ? "不会被异怪、天界生物、元素、精类、邪魔或不死生物" : "免疫") + Named(m.Prevents) +
            (m.Guards.Length > 0 ? "，这些生物对它的攻击检定具有劣势" : ""));
        if (m.TurnTempHp) parts.Add("每回合开始获得等同施法属性调整值的临时生命");
        parts.AddRange(m.Retort.Select(d => $"近战命中它的生物受{(d.Count > 0 ? $"{d.Count}d{d.Die}" + (d.Bonus != 0 ? $"{d.Bonus:+0;-0}" : "") : d.Bonus.ToString())} {d.Type}伤害"));
        if (m.NeedsTempHp) parts.Add("临时生命耗尽即结束");
        if (m.Reduce > 0) parts.Add($"受到{(m.ReduceType == "" ? "所选类型" : m.ReduceType)}伤害时减少1d{m.Reduce}，每回合一次");
        if (m.Guide > 0) parts.Add($"{(m.GuideSkill == "" ? "所选技能" : m.GuideSkill)}检定加1d{m.Guide}");
        if (m.Deters != "") parts.Add($"攻击它的生物须先通过{m.Deters[..3].ToUpperInvariant()}豁免，否则另择目标或失去这次攻击；它攻击或施法即结束");
        if ((m.Resist ?? []).Length > 0 || m.ResistChoice) parts.Add("对" + (m.ResistChoice && (m.Resist ?? []).Length == 0 ? "所选类型" :
            (m.Resist!.Length == Rules.DamageTypes.Length ? "所有" : string.Join("、", m.Resist))) + "伤害具有抗性");
        if (m.Invisible) parts.Add("隐形：看不见它的生物攻击它具有劣势，它的攻击具有优势，不能被需要「看见」的法术指定" + (m.Breaks ? "；它发动攻击、造成伤害或施法即结束" : ""));
        if (m.Blurred) parts.Add("对它的攻击检定具有劣势");
        if (m.Images > 0) parts.Add($"{m.Images}个幻影：每次被攻击命中时每个幻影掷d6，有3以上则改为击碎一个幻影");
        if (m.AcFloor > 0) parts.Add($"AC至少为{m.AcFloor}");
        if (m.WeaponBonus > 0) parts.Add($"所触武器的攻击和伤害+{m.WeaponBonus}");
        if (m.MaxHp > 0) parts.Add($"HP上限与当前HP+{m.MaxHp}");
        if (m.DeathWard) parts.Add("首次降到0HP时改为1HP，随后结束");
        if ((m.Favored ?? []).Length > 0) parts.Add(string.Join("、", m.Favored!.Select(f => f == "death" ? "死亡豁免" : Rules.AbilityNames.Contains(f) ? Ability3(f) + "豁免" : "对抗" + Named([f]) + "的豁免")) + "具有优势");
        if (m.CheckFavored != "") parts.Add($"{Ability3(m.CheckFavored)}属性检定具有优势");
        if (m.MaxHealing) parts.Add("受到法术治疗时取骰子最大值");
        if (m.SaveBonus != 0) parts.Add((m.SaveBonusAbility == "" ? "豁免" : Ability3(m.SaveBonusAbility) + "豁免") + m.SaveBonus.ToString("+0;-0"));
        if (m.NoActions) parts.Add("不能执行动作或附赠动作");
        if (m.Undrained) parts.Add("HP上限不会被降低");
        if (m.Rallies) parts.Add("以0HP开始回合时恢复1HP");
        if (m.Halted) parts.Add("速度为0");
        if (m.Shielded is { Length: > 0 } shielded) parts.Add("免疫" + string.Join("、", shielded) + "伤害");
        if (m.Mist) parts.Add($"化作雾气：只能以{m.Fly}尺飞行速度移动，不能攻击");
        if (m.Aloft) parts.Add("浮在20尺高的空中：与地面上的生物互相够不到近战");
        if (m.Sealed) parts.Add("被封在力场球中：外部的伤害与效果都无法触及，速度减半");
        if (m.Mire > 0) parts.Add($"你周围{m.Mire}尺内对敌人是困难地形");
        if (m.Fly > 0) parts.Add($"获得{m.Fly}尺飞行速度：移动速度至少{m.Fly}尺，不受困难地形影响");
        if (m.Spellguard) parts.Add("对法术的豁免具有优势，成功时本应减半的伤害改为不受伤害");
        if (m.Averse) parts.Add("攻击你时具有劣势");
        if (m.Dodges) parts.Add("每回合开始时须再豁免，失败则该回合只能闪避");
        if (m.Breath is [var breath]) parts.Add($"可用Magic动作吐息，{breath.Count}d{breath.Die}{(breath.Type == "" ? "" : " " + breath.Type)}伤害");
        if (m.Unfavored is { Length: > 0 } unfavored) parts.Add(string.Join("、", unfavored.Select(Ability3)) + "检定与豁免具有劣势");
        if (m.Hindered is { Length: > 0 } hindered) parts.Add(string.Join("、", hindered.Select(Ability3)) + "的D20检定具有劣势");
        if (m.Weakens > 0) parts.Add($"造成的伤害减少1d{m.Weakens}");
        if (m.Muddled > 0) parts.Add($"攻击检定、属性检定和专注豁免减1d{m.Muddled}");
        if (m.ResistOther) parts.Add("抗性为另一种伤害类型");
        if (m.SeesInvisible) parts.Add("看得见隐形生物");
        if (m.Unhindered) parts.Add("不受困难地形影响，速度不被魔法降低，不会被魔法麻痹或束缚，花5尺移动即可挣脱擒抱");
        if (m.NoSpells) parts.Add("不能施放法术");
        if (m.Advantaged) parts.Add("攻击检定与属性检定具有优势");
        if (m.TurnHeal > 0) parts.Add($"每回合开始恢复{m.TurnHeal}HP");
        if (m.Banished) parts.Add("被放逐出战场，法术结束时回到原处");
        if (m.Blinks) parts.Add("每回合结束掷d6，4–6进入以太位面，至你下回合开始回到原处附近");
        if (m.Confused) parts.Add("不能用附赠动作或反应，每回合开始掷d10：1随机移动，2–6呆立，7–8攻击触及内随机一名生物，9–10正常行动");
        if (m.Turned) parts.Add("转而为你作战，攻击它原来的同伴；每次受伤以优势重骰豁免");
        if (m.Hasted) parts.Add("速度加倍，每回合多一个动作（一次攻击、疾走或撤离），法术结束时失能且速度为0至其下回合结束");
        if (m.Slowed) parts.Add("速度减半，回合内只能执行动作或附赠动作之一，攻击动作只攻击一次，有姿势成分的法术有1/4几率失败");
        if (m.Bond) parts.Add("它受到伤害时施法者受到同等伤害；相距超过60尺或施法者降到0HP即结束");
        return string.Join("，", parts);
    }
    // above: slot levels above the spell's, for its per-turn damage.
    // The healing a spell rolls: its dice with the slot's growth, the spellcasting modifier when the card adds it, and a Life
    // cleric's Disciple of Life (Supreme Healing maximizes the dice).
    internal static (int Count, int Bonus, bool Maximize, bool Life) HealPlan(Character ch, SpellCard card, SheetSpellOption s, int slot)
    {
        var heal = card.Heal!; var up = card.HealUpcast; int above = Above(card, slot);
        bool life = ch.Advancement?.Classes.Any(x => x.ClassId == "cleric" && x.SubclassId == "cleric:life" && x.Level >= 3) == true && slot > 0;
        bool maximize = life && ch.Advancement!.Classes.Any(x => x.ClassId == "cleric" && x.Level >= 17);
        return (heal.Count + (up?.Count ?? 0) * above, heal.Bonus + (card.HealAbility ? CharacterEngine.Ability(ch, s.Ability) : 0) + (life ? 2 + slot : 0), maximize, life);
    }
    internal static string HealText(Character ch, SpellCard card, SheetSpellOption s, int slot)
    {
        var (count, bonus, maximize, _) = HealPlan(ch, card, s, slot); int die = card.Heal!.Die;
        return maximize || count == 0 ? (count * die + bonus).ToString() : $"{count}d{die}{(bonus != 0 ? $"{bonus:+0;-0}" : "")}";
    }
    internal static string Describe(SpellCard card, RuleEffect e, int above) => EffectText(card, e, above);
    // What lands, with the caster's pick filled in (Resistance's type, Guidance's skill, Protection from Energy's type, Enhance Ability's
    // ability), the weapon the target holds (Magic Weapon) and the growth from a higher slot (Tiers).
    internal static RuleEffect Fill(SpellCard card, RuleEffect e, string choice, Character? holder, int slot)
    {
        if (e.Mods is not { } m) return e;
        int steps = 1 + card.Tiers.Count(t => slot >= t);
        m = m with
        {
            ReduceType = m.Reduce > 0 ? choice : m.ReduceType, GuideSkill = m.Guide > 0 ? choice : m.GuideSkill,
            Resist = m.ResistChoice ? [choice] : m.ResistOther ? card.DamageChoices.Where(t => t != choice).ToArray() : m.Resist,
            Retort = card.DamageChoices.Length > 0 && choice != "" ? m.Retort.Select(d => d with { Type = choice }).ToArray() : m.Retort, CheckFavored = card.Abilities.Length > 0 && m.Hindered is null ? choice : m.CheckFavored,
            // Contagion: Disadvantage on the picked ability's saves.
            Hindered = card.Abilities.Length > 0 && m.Hindered is [] ? [choice] : m.Hindered,
            Weapon = m.WeaponBonus > 0 && holder is not null && PlayCatalog.ActiveWeapon(holder) is { } held ? held.Id : m.Weapon,
            WeaponBonus = m.WeaponBonus * steps, MaxHp = m.MaxHp * steps,
            // Elemental Weapon: the damage type picked.
            // Conjure Minor Elementals: a card with no damage of its own raises its Strike with the slot.
            Strikes = m.Strikes.Select(d => d with { Count = d.Count * steps + (card.Damage.Length == 0 ? card.Upcast.FirstOrDefault()?.Count ?? 0 : 0) * Above(card, slot), Type = card.DamageChoices.Length > 0 && choice != "" ? choice : d.Type }).ToArray(),
            // Dragon's Breath: its damage at the slot and type the caster picked.
            Breath = card.Breath is { } breath ? breath.Damage.Select(d => d with { Count = d.Count + (breath.Upcast.FirstOrDefault()?.Count ?? 0) * Above(card, slot),
                Type = card.DamageChoices.Length > 0 && choice != "" ? choice : d.Type }).ToArray() : m.Breath
        };
        return e with { Mods = m };
    }
    // A push alone (Gust of Wind) reads without a leading separator.
    private static string EffectText(SpellCard card, RuleEffect e, int above = 0) => (
        (string.Join("，", new[] { e.Conditions.Length > 0 ? "陷入" + Named(e.Conditions) : "", e.Mods is { } m ? ModsText(m) : "",
            string.Join("，", TurnDamage(card, e, above).Select(d => (e.TurnDamageAt switch { "failed" => "重复豁免失败时", "source" => "你的每回合开始时", "start" => "每回合开始", _ => "每回合结束" }) + $"受{d.Count}d{d.Die} {d.Type}伤害")),
            e.Flee ? "立即用反应尽可能远离施法者" : "", e.Command is { } order ? $"{(e.Ends == "target-turn-end" ? "下个回合" : "每个回合")}服从命令「{OrderName(order)}」：{OrderText(order)}" : "" }
            .Where(x => x != "")) is { Length: > 0 } what ? what + Ends(e.Ends, card.Duration) : "") +
        (e.Then is { } then ? "；仍失败则" + Named(then.Conditions) + Ends(then.Ends, card.Duration) : "") +
        (e.Wake ? "；受到伤害即结束" : "") +
        (e.Push > 0 ? $"；被推离你{e.Push}尺" : e.Push < 0 ? $"；{(e.MaxSize is "L" ? "大型或更小者" : "")}被拉近你{-e.Push}尺" : "")).TrimStart('；');
    private static RuleDamage[] TurnDamage(SpellCard card, RuleEffect e, int above) => Lasting(card, e.TurnDamage, above);
    // The damage an effect deals while it lasts (per turn, or Armor of Agathys's cold), grown by TurnUpcast.
    internal static RuleDamage[] Lasting(SpellCard card, RuleDamage[] damage, int above) => card.TurnUpcast.FirstOrDefault() is { } up && above > 0 ?
        damage.Select(d => d with { Count = d.Count + up.Count * above, Bonus = d.Bonus + up.Bonus * above }).ToArray() : damage;
    // What it does, and after it what any casting of it takes and whom it reaches.
    private static (string Effect, string Terms) CardText(Campaign c, CastChoice o, SpellCard card)
    {
        var s = o.Source; var ch = PartyEngine.CharacterFor(c, c.ActingActorId); var caster = Unit(c, c.ActingActorId); int above = Above(card, o.SlotLevel);
        if (card.Weapon is { } weapon)
            return (WeaponText(ch, s, card, weapon), Gestured(s.SpellId) ? "需要手势（可免费收起一件武器腾出手）。" : "");
        if (card.Ready && o.TargetId == caster.Id)
            return ($"点燃手中的火焰，持续{card.Duration / 10}分钟；之后每次用Magic动作投掷：{(card.Attack == "melee" ? "近战" : "远程")}法术攻击（{card.Range}尺），" +
                $"攻击加值{s.AttackBonus:+0;-0}，命中受{CardDamage(card, ch, 0, "").Count}d{card.Damage[0].Die} {card.Damage[0].Type}伤害。",
                (Spoken(s.SpellId) ? "须能发声" : "无需发声") + (Gestured(s.SpellId) ? "，且需要手势（可免费收起一件武器腾出手）。" : "。"));
        string Dice(SpellDice d, SpellDice? up, bool ability) => $"{d.Count + (up?.Count ?? 0) * above}d{d.Die}" +
            (d.Bonus + (up?.Bonus ?? 0) * above + (ability ? CharacterEngine.Ability(ch, s.Ability) : 0) is var flat and not 0 ? $"{flat:+0;-0}" : "");
        string Damage(CombatUnit? z = null)
        {
            return PartsText(CardParts(card, ch, o.SlotLevel, o.Type, z)) + (card.HurtDie > 0 && z is null ? $"（目标未满血则d{card.HurtDie}）" : "") +
                (card.Explode ? "；骰出最大值可追加一骰" : "");
        }
        var named = (o.Targets ?? [o.TargetId]).Select(id => Unit(c, id)).Where(u => PresentedTarget(c, caster, u) && !(card.Aura && Opposed(caster, u))).Select(u => u.Name + (Enemy(u) || u.Id == caster.Id ? "" : "（同伴）"));
        string text = card switch
        {
            // Enlarge on the caster's side: no save.
            { AllyEffect: { } friendly, Target: "creature" } when !Opposed(caster, Unit(c, o.TargetId)) => "目标" + EffectText(card, friendly, above).TrimStart('，') + "。",
            { VariantRoll: true } => $"{Ability3(card.Save)}豁免（DC{s.SaveDc}{(card.Save == "dexterity" ? "，计掩护" : "")}）；每个目标掷d{card.Variants.Length + 1}决定光线：" +
                string.Join("；", card.Variants.Select((v, i) => $"{i + 1} {v.Label}：失败" + (v.Effect.Damage.Length > 0 ? $"受{PartsText(v.Effect.Damage.Select(d => (d.Count, d.Die, d.Bonus, d.Type)).ToArray())}伤害" + (v.Effect.Half ? "，成功减半" : "") : "") +
                    EffectText(card, v.Effect))) + $"；{card.Variants.Length + 1} 两道（重掷{card.Variants.Length + 1}）。",
            { HitDice: > 0 } => $"掷并消耗至多{card.HitDice + above}枚生命骰，恢复其总和加施法属性调整值的HP。",
            { Dispels: true } => $"结束目标身上不高于{o.SlotLevel}环的法术效果；更高环的逐个进行施法属性检定（DC 10+该法术环阶），成功则结束。",
            { Counters: true } => $"{Ability3(card.Save)}豁免（DC{s.SaveDc}），失败则它正在施放的法术无效，施法用的动作作废（不消耗其法术次数）。",
            { Volley: { } volley } => $"本回合可用{string.Join("、", volley.Weapons.Select(id => PlayCatalog.Equipment(id)!.Name))}攻击{volley.Attacks}次，不需攻击动作，弹药由法术变出。",
            { Summon: { } summon } => SummonText(summon, summon.Forms.Single(f => f.Id == o.Type), o, ch, card),
            { Teleport: > 0 } => $"传送至多{card.Teleport}尺，到({o.CenterX},{o.CenterY})" + (o.TargetId != caster.Id ? $"，{Unit(c, o.TargetId).Name}随你传送到你身旁" : "") +
                "；传送不引发借机攻击。",
            { HpTiers.Length: > 0, Time: "after-hit" } => $"命中追加{Damage()}伤害；之后目标HP不超过{card.HpTiers[0].HpAtMost}时{Ability3(card.Save)}豁免（DC{s.SaveDc}），失败" +
                EffectText(card, card.HpTiers[0].Effect!, above).TrimStart('，') + "。",
            { HpTiers.Length: > 0 } => $"{Ability3(card.Save)}豁免（DC{s.SaveDc}），失败者按当前HP：" +
                string.Join("；", card.HpTiers.OrderBy(t => t.HpAtMost).Select(t => $"不超过{t.HpAtMost}" + (t.Kills ? "当场死亡" : EffectText(card, t.Effect!, above).TrimStart('，')))) +
                (card.Exiles.Length > 0 ? $"；{TypeNames(card.Exiles)}失败即被逐回原位面" : "") + "。",
            { HpAtMost: > 0 } => $"目标HP不超过{card.HpAtMost}时：" + (card.Kills ? "当场死亡" : EffectText(card, card.Effect!, above).TrimStart('，')) + "；否则：" +
                (card.Damage.Length > 0 ? PartsText(CardParts(card, PartyEngine.CharacterFor(c, caster.Id), o.SlotLevel, o.Type)) + "伤害" : card.SavedEffect is { } other ? EffectText(card, other, above).TrimStart('，') : "无效果") + "。",
            { TempHpPool: > 0 } => $"{card.TempHpPool}点临时HP平分给目标。",
            { Revive: > 0 } => "复活死去不超过" + ReviveWindow(card.Revive) + "的同伴，" + (card.ReviveFull ? "恢复全部HP" : "恢复1HP") +
                (card.Cures.Length > 0 ? "，解除中毒" : "") + (card.Ordeal ? "；其D20检定-4，每次长休减1" : "") + "。",
            _ when Restores(card) => (card.Heal is not null ? $"恢复{HealText(ch, card, s, o.SlotLevel)}HP" : card.HealFull ? "恢复全部HP" :
                card.HealPool > 0 ? $"共{card.HealPool}HP分给目标，伤势最重者优先" : "") +
                (card.Cures.Length > 0 ? (Heals(card) ? "，并" : "") + (card.CureOne ? "解除所选的" + (o.Type == "" ? "一项" : CureName(o.Type)) : "解除" + string.Join("、", card.Cures.Select(CureName))) : "") +
                (Heals(card) ? "；不复活、不自动起身。" : "。"),
            { TempHp: { } temp } => $"获得{Dice(temp, card.TempHpUpcast, false)}临时生命，与已有临时生命取较高者。",
            { Stabilize: true } => $"使{SpellRange(card, ch)}尺内一名0HP的生物稳定，不恢复HP。",
            { Attack: not "" } => $"{(card.Attack == "melee" ? "近战" : "远程")}法术攻击（{(card.Touch ? "触及" : SpellRange(card, ch) + "尺")}），攻击加值{s.AttackBonus:+0;-0}，" +
                $"命中受{Damage()}伤害" + (card.Effect is { } hit ? "，" + EffectText(card, hit, above) : "") + (card.MissHalf ? "；未命中受一半初始伤害" : "") +
                (Rays(card, ch, o.SlotLevel) > 1 ? $"；共{Rays(card, ch, o.SlotLevel)}道射线，每道另行确认，可指向不同目标" : "") +
                (card.Burst is { } burst ? $"；无论命中与否，目标及其5尺内的生物{Ability3(burst.Save)}豁免（DC{s.SaveDc}），失败受" +
                    $"{burst.Damage[0].Count + (burst.Upcast.FirstOrDefault()?.Count ?? 0) * above}d{burst.Damage[0].Die} {burst.Damage[0].Type}伤害" : "") + "。",
            { Save: "", Effect: { } direct } => (card.Target == "self" ? "你" : "目标") + (card.Damage.Length > 0 ? $"受{Damage(Unit(c, o.TargetId))}伤害" : "") + EffectText(card, direct, above) +
                (card.Moves ? "；它降到0HP后，之后的回合可用附赠动作移到另一个生物身上" : "") + "。",
            // Fog Cloud, Wall of Force, Cloud of Daggers: no save; what it does is its lasting text.
            { Save: "", Lasting: true } => card.Damage.Length > 0 ? $"区域内生物受{Damage(null)}伤害。" : "",
            _ => (card.Chain > 0 ? $"闪电从第一个目标跳向其{card.Chain}尺内的其他目标，每个目标" : "") +
                $"{Ability3(card.Save)}豁免（DC{s.SaveDc}{(card.NoCover ? "，不计掩护" : card.Save == "dexterity" ? "，计掩护" : "")}{(card.SaveAdvantage == "fighting" ? "，战斗中目标具有优势" : "")}" +
                (card.SaveWorse.Length > 0 ? $"，{TypeNames(card.SaveWorse)}具有劣势" : "") + (card.AutoFail.Length > 0 ? $"，{TypeNames(card.AutoFail)}自动失败" : "") + "），" +
                (card.Damage.Length > 0 ? $"失败受{Damage(card.Target == "area" ? null : Unit(c, o.TargetId))}伤害" + (card.Half ? "，成功减半" : "") : "失败则") +
                (card.Drain ? "；失败者的HP上限降低所受伤害（不低于1），长休后恢复" : "") + (card.Dust ? "；因此降至0HP者化为灰烬，当即死亡" : "") +
                (Chosen(card, o.Type == "" ? null : o.Type, o.SlotLevel) is { } fail ? (card.Damage.Length > 0 ? "；失败者" : "") + EffectText(card, fail, above) : "") +
                (card.Terrain ? "；区域为困难地形" +
                    (card.Concentration ? "" : $"，持续{Math.Max(1, card.Duration / 10)}分钟") : "") +
                (card.AutoSucceed == "sleepless" ? "。不睡觉的生物（如精灵）和免疫力竭者自动成功" : "") +
                (card.Escape != "" ? $"。可用动作进行STR（运动）检定（DC{s.SaveDc}）挣脱" + (card.Escape == "reach" ? "，触及内的生物也可代为" : "") : "") +
                (card.Target == "area" && card.Damage.Length > 0 ? "。伤害同次一掷，各自豁免" : "") + "。"
        };
        if (card.Save != "" && card.SavedEffect is { } onSave) text += "豁免成功者" + EffectText(card, onSave, above).TrimStart('，') + "。";
        return (text, LastingText(card) + (card.Concentration ? $"专注最多{Math.Max(1, card.Duration / 10)}分钟，替换原专注。" : "") +
            (card.Target is "area" or "creatures" ? "目标：" + string.Join("、", named) + "。" : "") +
            (Spoken(s.SpellId) ? "须能发声" : "无需发声") + (Gestured(s.SpellId) ? "，且需要手势（可免费收起一件武器腾出手）。" : "。"));
    }
    private static string ReviveWindow(long seconds) => seconds <= 60 ? "1分钟" : seconds < 86400 * 365 ? seconds / 86400 + "天" : seconds / (86400 * 365) + "年";
    // What an area that stays does, and what the spell does again on later turns.
    private static string LastingText(SpellCard card)
    {
        var parts = new List<string>();
        string When(string w) => w switch { "cast" => "出现时位于其中", "enter" => "进入或被区域移入", "start" => "回合开始时位于其中", _ => "回合结束时位于其中" };
        if (card.ZoneSave && card.ZoneWhen.Any(w => w != "cast"))
            parts.Add("区域持续期间，生物" + string.Join("、", card.ZoneWhen.Where(w => w != "cast").Select(When)) + (card.Save != "" ? "时豁免" : "时受伤") +
                (card.Damage.Length > 0 ? "，每回合至多一次" : ""));
        if (card.ZoneGlobe > 0) parts.Add($"屏障留在原地：屏障外施放的{card.ZoneGlobe}环及以下法术（每升一环高一环）影响不到屏障内的一切，包括你所在的格");
        if (card.ZoneShots > 0) parts.Add($"共{card.ZoneShots}支箭（每升一环多2支），每次攻击射出一支，射完法术结束");
        if (card.ZoneWards.Length > 0) parts.Add($"除你和{TypeNames(card.ZoneWards)}外，任何生物都无法穿过区域边缘（区域内的出不去，区域外的进不来，可用远程或触及武器隔着攻击）；你的移动迫使其他生物穿过边缘时法术结束");
        if (card.ZoneDeflects) parts.Add("穿过墙体的远程武器攻击自动未命中");
        if (card.ZoneBlocks) parts.Add("墙体阻挡一切通行，提供全掩护");
        if (card.ZoneNoVerbal) parts.Add("区域内不能施放有言语成分的法术");
        if (card.ZoneOpaque) parts.Add("墙体不透明，挡住视线");
        if (card.ZoneCover > 0) parts.Add(card.ZoneCover == 5 ? "隔墙提供四分之三掩护" : "隔墙提供半身掩护");
        if (card.Area?.Side > 0) parts.Add($"伤害延伸到远离你一侧{card.Area.Side}尺内");
        if (card.ZoneStartDamage is [var cold]) parts.Add($"回合开始时位于其中的生物受{cold.Count}d{cold.Die} {cold.Type}伤害，无豁免");
        if (card.ZoneCap > 0) parts.Add($"累计造成{card.ZoneCap}点伤害后消失");
        if (card.ZoneSlow) parts.Add("敌方在区域内速度减半（按困难地形计）");
        if (card.ZoneObscures) parts.Add("区域重度遮蔽：区域内外互相看不见");
        if (card.ZoneSilent) parts.Add("区域内无声：不能施放有言语成分的法术，免疫雷鸣伤害");
        if (card.ZoneMoveDamage) parts.Add("在区域内每移动5尺受一次伤害");
        if (card.ZoneFollows) parts.Add("区域随你移动");
        if (card.ZoneMove > 0) parts.Add(card.ZoneMoveTime == "free" ? $"你移动时可把区域移动至多{card.ZoneMove}尺，每回合一次" :
            $"之后的回合可用{(card.ZoneMoveTime == "bonus" ? "附赠动作" : "Magic动作")}" + (card.Area!.Origin == "self" ? "从你所在处改变区域方向" : $"把区域移动至多{card.ZoneMove}尺"));
        if (card.ZoneSave && card.Heal is { } zoneHeal) parts.Add($"你一方的生物改为恢复{zoneHeal.Count}d{zoneHeal.Die}" + (card.HealAbility ? "+施法属性调整值" : "") + "HP");
        if (card.ZoneDrift > 0) parts.Add($"每个你的回合开始时区域远离你飘移{card.ZoneDrift}尺");
        if (card.Aura) parts.Add("你和同伴在区域内时获得效果");
        if (card.ZoneWhen.Contains("caster")) parts.Add("你的每回合开始时，区域内一个敌人须豁免");
        if (card.HoldsOne) parts.Add("同一时间只困住一个生物，期间其他生物不必豁免");
        if (card.Answer is { } answer) parts.Add($"受到{answer.Range}尺内可见生物的伤害后，可用反应令其{Ability3(answer.Save)}豁免，失败则{Named(answer.Effect.Conditions)}{Ends(answer.Effect.Ends, 0)}");
        if (card.Maintain != "") parts.Add("之后的回合须用Magic动作维持，否则法术结束");
        if (card.Again != "") parts.Add("之后的回合" + (card.Again == "turn" ? "每回合一次可免费" : card.Again == "bonus" ? "可用附赠动作" : "可用Magic动作") + "再次施展，不耗法术位");
        if (card.Lifesteal) parts.Add("你恢复造成伤害的一半");
        return parts.Count == 0 ? "" : string.Join("；", parts) + "。";
    }
    // A spell attack's modifier and Advantage/Disadvantage: the cast rolls with them and its roll card previews them.
    private static (int Modifier, string[] Favoring, string[] Hampering) SpellAttackOdds(Campaign c, CombatUnit p, CombatUnit z, Character ch, SheetSpellOption s, SpellCard card)
    {
        int distance = CombatGeometry.Distance(p, z);
        return (s.AttackBonus - ch.D20Penalty, s.Source == "class:sorcerer" && InnateSorcery(c, ch) ? [.. Favoring(c, p, z, distance), "天生术法"] : Favoring(c, p, z, distance),
            Hampering(c, p, z, distance, card.Attack == "ranged"));
    }
    private static ActionChoice CardChoice(Campaign c, CastChoice o, SpellCard card)
    {
        var s = o.Source; var caster = Unit(c, c.ActingActorId);
        if (card.Darts > 0) return MissileChoice(c, o, card);
        bool reaction = card.Time == "reaction";
        string target = card.Ready && o.TargetId == caster.Id ? "点燃" : card.Target switch
        {
            "self" => caster.Name,
            "area" or "creatures" => string.Join("、", (o.Targets ?? []).Select(id => Unit(c, id)).Where(u => PresentedTarget(c, caster, u) && !(card.Aura && Opposed(caster, u))).Select(u => u.Name)) is { Length: > 0 } names ? names : card.Aura ? caster.Name : "空地",
            _ => Unit(c, o.TargetId).Name
        } + (o.Type == "" ? "" : " · " + (card.Commands.Length > 0 ? OrderName(o.Type) : card.Abilities.Length > 0 ? Ability3(o.Type) : card.CureOne ? CureName(o.Type) : card.ConditionChoices.Length > 0 ? Named([o.Type]) : card.Variants.FirstOrDefault(v => v.Id == o.Type)?.Label ?? o.Type));
        bool beam = NextRay(caster, o.Source);
        if (o.Shift)
            return Choice("combat.cast", o.Key, s.Name + " / 移动区域", target, (card.ZoneMoveTime == "free" ? "随你移动，每回合一次" : o.Bonus ? "1附赠动作" : "1 Magic动作") + "；不消耗法术位",
                $"把「{card.Label}」移到新位置（最多{card.ZoneMove}尺），仍是原来的专注" + (card.ZoneSave ? "；新覆盖到的生物如同进入区域，结算豁免与伤害" : "") + "。",
                card.ZoneMoveTime == "free" ? "extra" : o.Bonus ? "bonus" : "action") with
                { Name = s.Name, Use = "移动区域", Pay = "", Area = new(o.CenterX, o.CenterY, 0, (o.Targets ?? []).Where(id => PresentedTarget(c, caster, Unit(c, id))).ToArray(), o.Cells!), Subject = s.SpellId };
        if (o.Breath && card.Breath is { } breath && Body(caster).Holds.FirstOrDefault(h => h.Action == card.Id && h.Mods?.Breath is [_])?.Mods!.Breath![0] is { } breathed)
            return Choice("combat.cast", o.Key, s.Name + " / 吐息", target, "1 Magic动作；不消耗法术位",
                $"{breath.Area.Size}尺{(breath.Area.Shape == "cone" ? "锥形" : "线形")}内的生物{Ability3(breath.Save)}豁免（DC{s.SaveDc}），失败受{breathed.Count}d{breathed.Die} {breathed.Type}伤害" +
                (breath.Half ? "，成功减半" : "") + "。") with
                { Name = s.Name, Use = "吐息", Pay = "", Area = new(o.CenterX, o.CenterY, 0, (o.Targets ?? []).Where(id => PresentedTarget(c, caster, Unit(c, id))).ToArray(), o.Cells!), Subject = s.SpellId };
        if (o.Dismiss && card.Dismissal is { } dismissal)
            return Opposed(caster, Unit(c, o.TargetId))
                ? Choice("combat.cast", o.Key, s.Name + " / 驱逐 " + target, target, "1 Magic动作；不消耗法术位；结束此法术",
                    $"{target}进行{Ability3(dismissal.Save)}豁免（DC{s.SaveDc}），失败则被逐回其原本的位面；无论成败「{card.Label}」随之结束。") with { Name = s.Name, Use = "驱逐", Pay = "", Aim = o.TargetId, Subject = s.SpellId }
                : Choice("combat.cast", o.Key, s.Name + " / 破除附魔 " + target, target, "1 Magic动作；不消耗法术位；结束此法术",
                    $"触碰{target}，解除其身上来自{TypeNames(dismissal.Types)}的魅惑与恐慌；「{card.Label}」随之结束。") with { Name = s.Name, Use = "破除附魔", Pay = "", Aim = o.TargetId, Subject = s.SpellId };
        if (o.Answer)
            return Choice("combat.react", o.Key, s.Name + " / " + Unit(c, o.TargetId).Name, Unit(c, o.TargetId).Name, "1反应；不消耗法术位",
                $"「{card.Label}」回敬{Unit(c, o.TargetId).Name}：{Ability3(card.Answer!.Save)}豁免（DC{s.SaveDc}），失败则{Named(card.Answer.Effect.Conditions)}{Ends(card.Answer.Effect.Ends, 0)}。") with { Name = s.Name, Pay = "", Subject = s.SpellId };
        if (o.Maintain)
            return Choice("combat.cast", o.Key, s.Name + "（维持）", "", "1 Magic动作；不消耗法术位",
                $"维持「{card.Label}」；本回合不维持，回合结束时法术终止。") with { Name = s.Name, Use = "维持", Pay = "", Aim = caster.Id, Subject = s.SpellId };
        if (o.Sustain)
            return Choice("combat.cast", o.Key, s.Name + "（延续） / " + target, target, "1附赠动作；不消耗法术位",
                $"「{card.Label}」的电弧自动对{target}造成{card.Sustain[0].Count}d{card.Sustain[0].Die} {card.Sustain[0].Type}伤害，不需攻击检定。", "bonus") with { Name = s.Name, Use = "延续", Pay = "", Aim = o.TargetId, Subject = s.SpellId };
        if (o.Move)
            return Choice("combat.cast", o.Key, s.Name + " / 移至" + target + "（" + s.Source + "）", target, "1附赠动作；不消耗法术位",
                $"把「{card.Label}」移到{target}身上，仍是原来的专注：" + EffectText(card, card.Effect!) + "。", "bonus") with { Name = s.Name, Use = "移到别人身上", Pay = "", Aim = o.TargetId, Subject = s.SpellId };
        if (o.Leap)
            return Choice("combat.cast", o.Key, s.Name + " / 跳跃至" + target + "（" + s.Source + "）", target, "不消耗动作或法术位",
                $"宝珠从{Unit(c, Body(caster).Leap!.FromId).Name}跳向{target}：新的法术攻击（加值{s.AttackBonus:+0;-0}）和新的伤害掷骰；伤害骰再出现相同点数可继续跳跃，" +
                $"本次施法还可跳{Body(caster).Leap!.Remaining}次，每个生物只受一次。", "extra") with { Name = s.Name, Use = "跳跃", Pay = "", Aim = o.TargetId, Subject = s.SpellId };
        // A spell on yourself needs no target in its name; the source only tells apart the same spell known twice.
        string aimed = card.Target == "self" && !card.Ready ? (o.Type == "" ? "" : " / " + target[(caster.Name.Length + 3)..]) : " / " + target;
        bool sources = CharacterPlayEngine.SpellSources(PartyEngine.CharacterFor(c, caster.Id)).Count(x => x.SpellId == s.SpellId) > 1;
        string pay = o.Again || card.Level > 0 && s.Resource == "" ? "" : card.Level == 0 ? "戏法" : MagicItems.Spent(s, MagicItems.ReadDc(PartyEngine.CharacterFor(c, caster.Id), s.Resource));
        var (effect, terms) = CardText(c, o, card);
        return Choice(reaction ? "combat.react" : "combat.cast", o.Key, s.Name + (o.Again ? "（再次）" : "") + aimed + (sources ? "（" + s.Source + "）" : ""), aimed == "" ? "" : target,
            (reaction ? "1反应" : beam ? "下一道射线，不再消耗动作" : o.Again && card.Again == "turn" ? "每回合一次，不消耗动作" : o.Bonus ? "1附赠动作" : "1 Magic动作") + "；" +
                (o.Again ? "延续专注，不消耗法术位" : pay == "" ? "此来源无资源消耗" : pay),
            effect + terms + (MagicItems.ChargeLevel(s.Resource) == 0 && SlotLevel(s.Resource) > 0 ? "每个回合最多消耗一个法术位。" : ""),
            reaction ? "reaction" : beam || o.Again && card.Again == "turn" ? "extra" : o.Bonus ? "bonus" : "action") with
            { Name = s.Name, Source = sources ? s.Source : null, Pay = pay, Effect = effect, FocusMinutes = card.Concentration && !o.Again ? Math.Max(1, card.Duration / 10) : null,
              Damage = card.Damage.Length == 0 ? null : PartsText(CardParts(card, PartyEngine.CharacterFor(c, caster.Id), o.SlotLevel, o.Type, card.Target == "creature" ? Unit(c, o.TargetId) : null)) + "伤害", Area = o.Cells is { } cells ? new(o.CenterX, o.CenterY, 0, (o.Targets ?? []).Where(id => PresentedTarget(c, caster, Unit(c, id))).ToArray(), cells) : null,
              Aim = reaction && card.Target == "self" || card.Target is not ("creature" or "self") ? null : card.Target == "self" ? caster.Id : o.TargetId,
              Aims = card.Target == "creatures" ? (o.Targets ?? []).Where(id => PresentedTarget(c, caster, Unit(c, id))).ToArray() : null, Subject = s.SpellId };
    }

    // ── casting ──
    private (int[] Rolls, int Total) RollSpellDice(int count, int die, int bonus, int explode)
    {
        var rolls = Enumerable.Range(0, count).Select(_ => Roll(die)).ToList();
        for (int i = 0; i < rolls.Count && explode > 0; i++)
            if (rolls[i] == die) { rolls.Add(Roll(die)); explode--; }
        return (rolls.ToArray(), rolls.Sum() + bonus);
    }
    private void CastCard(Campaign c, CombatUnit p, CastChoice o, SpellCard card, bool beam)
    {
        var s = o.Source; var ch = PartyEngine.CharacterFor(c, p.Id); int above = Above(card, o.SlotLevel);
        string cost = o.Again ? $"延续{card.Label}，不消耗法术位" : $"来源{s.Source}，" + (card.Level == 0 ? "不消耗法术位" : s.Resource == "" ? "无资源消耗" : "消耗" + MagicItems.Spent(s));
        if (o.Shift)
        {
            var zone = Board(c).Standard!.Zones.First(z => z.CasterId == p.Id && z.SpellId == card.Id);
            AddCast(c, p, card, $"{s.Name}：移动区域，不消耗法术位。", displayText: $"{p.Name}移动了「{card.Label}」。");
            Move(c, zone, o.Cells!, o.CenterX, o.CenterY, "被移入");
            return;
        }
        if (card.Ready && o.TargetId == p.Id)
        {
            Concentrate(c, p, s, card, true, o.SlotLevel);
            PartyEngine.SetCharacter(c, p.Id, ch with { Effects = [.. (ch.Effects ?? []).Where(e => e.Id != card.Id), new(card.Id, card.Label, c.ElapsedSeconds + 6 * card.Duration)] });
            AddCast(c, p, card, $"{s.Name}：手中燃起火焰，持续{card.Duration / 10}分钟；{cost}。", displayText: $"{p.Name}手中燃起一团火焰。");
            return;
        }
        if (o.Sustain) { Sustain(c, p, Unit(c, o.TargetId), card); return; }
        // Slow: a spell with a Somatic component fails one time in four, its slot spent.
        if (!o.Again && Gestured(card.Id) && Modded(p, m => m.Slowed).FirstOrDefault() is { } slow && Roll(4) == 1)
        {
            AddCast(c, p, card, $"{s.Name}：{slow.Label}拖慢了手势，d4掷出1，法术失败；{cost}。", displayText: $"{p.Name}的手势太慢，「{card.Label}」没能成形。");
            return;
        }
        if (card.Teleport > 0) { Teleport(c, p, o, card, cost); return; }
        Unward(c, p); Challenged(c, p, (o.Targets ?? [o.TargetId]).Where(id => id != "").Select(id => Unit(c, id)));
        if (!o.Again) Concentrate(c, p, s, card, !o.Move, o.SlotLevel);
        if (card.Summon is not null) { Summon(c, p, o, card, cost); return; }
        // Dispel Magic: each spell on the target, by its level against the slot.
        if (card.Dispels)
        {
            var z = Unit(c, o.TargetId); int mod = CharacterEngine.Ability(ch, s.Ability);
            AddCast(c, p, card, $"{s.Name} / {z.Name}：{cost}。", target: z.Id, displayText: $"{p.Name}对{z.Name}施放「{card.Label}」。");
            foreach (var hold in Body(z).Holds.Where(h => SpellCards.All.ContainsKey(h.Action)).ToArray())
            {
                int level = SpellCards.Get(hold.Action).Level, roll = level <= o.SlotLevel ? 0 : Roll(20);
                bool ends = level <= o.SlotLevel || roll + mod >= 10 + level;
                string how = level <= o.SlotLevel ? $"{level}环，直接结束" : $"{level}环，检定 d20 [{roll}] {mod:+0;-0;+0} = {roll + mod} vs DC{10 + level}，{(ends ? "结束" : "未能结束")}";
                if (ends) EndHold(c, z, hold, $"{card.Label}：{z.Name}身上的{hold.Label}（{how}）。", $"{z.Name}身上的{hold.Label}消散了。");
                else Add(c, "spell_effect", p.Id, $"{card.Label}：{z.Name}身上的{hold.Label}（{how}）。", target: z.Id, displayText: $"{hold.Label}顶住了驱散。");
            }
            return;
        }
        if (card.HitDice > 0)
        {
            ch = PartyEngine.CharacterFor(c, p.Id);
            var dice = HitDiePool(ch).Take(card.HitDice + above).ToArray(); var rolls = dice.Select(Roll).ToArray(); int mod = CharacterEngine.Ability(ch, s.Ability);
            foreach (int sides in dice) ch = MagicItems.Spend(ch, $"Hit Dice (d{sides})");
            PartyEngine.SetCharacter(c, p.Id, ch);
            int healed = Heal(c, p, Math.Max(0, rolls.Sum() + mod));
            AddCast(c, p, card, $"{s.Name}：消耗生命骰{string.Join("、", dice.Select(d => "d" + d))} [{string.Join(",", rolls)}] {mod:+0;-0} = {rolls.Sum() + mod}，恢复{healed}HP；{cost}。",
                displayText: $"{p.Name}汲取自身的生命力，伤口愈合了一些。");
            return;
        }
        // What is made again on later turns is not made again on this one.
        if (card.Again != "") SetTurn(p, t => t with { Again = true });
        if (card.Volley is { } volley)
        {
            SetTurn(p, t => t with { Volley = volley.Attacks });
            AddCast(c, p, card, $"{s.Name}：本回合可用弓或弩攻击{volley.Attacks}次，不需攻击动作与弹药；{cost}。", displayText: $"{p.Name}的箭袋中凭空生出箭矢。");
            return;
        }
        if (card.Weapon is { Strike: true })
        {
            var foe = Unit(c, o.TargetId);
            AddCast(c, p, card, $"{s.Name} / {foe.Name}：以{Weapon(c, p)!.Name}攻击一次；{cost}。", target: foe.Id,
                displayText: $"{p.Name}施放「{card.Label}」，{Weapon(c, p)!.Name}泛起光芒。");
            Attack(c, p, foe, false, spell: s);
            return;
        }
        var targets = (o.Targets ?? [o.TargetId]).Select(id => Unit(c, id)).ToArray();
        string named = string.Join("、", targets.Where(u => PresentedTarget(c, p, u)).Select(u => u.Name));
        // Power Word Stun and Kill: the target's Hit Points decide.
        if (card.HpAtMost > 0)
        {
            var z = targets[0]; bool low = z.HitPoints <= card.HpAtMost;
            AddCast(c, p, card, $"{s.Name} / {z.Name}：HP{(low ? "不超过" : "超过")}{card.HpAtMost}；{cost}。", target: z.Id, displayText: $"{p.Name}对{z.Name}说出「{card.Label}」。");
            if (low && card.Kills)
            {
                Die(c, z);
                Add(c, "spell_effect", p.Id, $"{card.Label}：{z.Name}当场死亡。", target: z.Id, displayText: $"{z.Name}应声倒下，再无声息。");
            }
            else if (low) LandSpell(c, p, z, card, s.SaveDc, card.Effect!, o.SlotLevel);
            else if (card.Damage.Length > 0)
            {
                var (hurt, text) = RollParts(CardParts(card, ch, o.SlotLevel, o.Type, z));
                int dealt = Damage(c, z, p.Id, hurt.Select(x => (x.Amount, x.Type)).ToArray());
                Add(c, "spell_effect", p.Id, $"{card.Label}：{z.Name}受到{text}，实际{dealt}点。", target: z.Id, displayText: $"{z.Name}痛苦地抱住头。");
            }
            else if (card.SavedEffect is { } other) LandSpell(c, p, z, card, s.SaveDc, other, o.SlotLevel);
            return;
        }
        // Power Word Fortify: the pool shared evenly.
        if (card.TempHpPool > 0)
        {
            int each = card.TempHpPool / targets.Length;
            foreach (var z in targets) { Body(z).TemporaryHitPoints = Math.Max(Body(z).TemporaryHitPoints, each); SyncCharacter(c, z); }
            AddCast(c, p, card, $"{s.Name} / {named}：各获得{each}临时HP；{cost}。", targets: targets.Select(u => u.Id).ToArray(),
                displayText: $"{p.Name}的话语让{named}坚如磐石。");
            return;
        }
        if (card.TempHp is { } temp)
        {
            var up = card.TempHpUpcast;
            var (rolls, amount) = RollSpellDice(temp.Count + (up?.Count ?? 0) * above, temp.Die, temp.Bonus + (up?.Bonus ?? 0) * above, 0);
            int before = Body(p).TemporaryHitPoints; Body(p).TemporaryHitPoints = Math.Max(before, amount); SyncCharacter(c, p);
            AddCast(c, p, card, $"{s.Name}：{(rolls.Length > 0 ? $"{rolls.Length}d{temp.Die} [{string.Join(",", rolls)}] +{amount - rolls.Sum()} = " : "")}{amount}临时HP；" +
                $"原有{before}，现为{Body(p).TemporaryHitPoints}。{cost}。", displayText: $"{p.Name}施放「{card.Label}」，获得{Body(p).TemporaryHitPoints}点临时生命。");
            // Armor of Agathys: the frost that comes with them.
            if (card.Effect is { } frost) LandSpell(c, p, p, card, s.SaveDc, frost, o.SlotLevel);
            return;
        }
        // An aura is laid as its area, and its effect follows its caster's side in it.
        if (card.Attack == "" && card.Save == "" && !card.Aura && card.Effect is { } direct)
        {
            string told = string.Join("和", targets.Select(u => u.Id == p.Id ? "自己" : u.Name));
            // Protection from Poison ends the poison it guards against.
            var cured = card.Cures.Length == 0 ? [] : targets.SelectMany(z => Cure(c, z, card.Cures).Select(x => z.Name + "的" + x)).ToArray();
            AddCast(c, p, card, $"{s.Name} / {named}：" + (o.Move ? "移动，不消耗法术位" : cost) + (cured.Length > 0 ? "；解除" + string.Join("、", cured) : "") + "。", targets: targets.Select(u => u.Id).ToArray(),
                displayText: p.Name + (o.Move ? $"把「{card.Label}」转到{told}身上。" : card.Who == "foe" ? $"对{told}施放「{card.Label}」。" : $"为{told}施放「{card.Label}」。"));
            foreach (var z in targets)
            {
                // Heat Metal: damage that needs no roll to hit or save, then the effect.
                if (card.Damage.Length > 0)
                {
                    var (hurt, text) = RollParts(CardParts(card, ch, o.SlotLevel, o.Type, z));
                    int dealt = Damage(c, z, p.Id, hurt.Select(x => (x.Amount, x.Type)).ToArray());
                    Add(c, "spell_effect", p.Id, $"{card.Label}：{z.Name}受到{text}，实际{dealt}点。", target: z.Id, displayText: $"{z.Name}被「{card.Label}」灼伤。");
                }
                LandSpell(c, p, z, card, s.SaveDc, Fill(card, direct, o.Type, Npc(z) ? null : PartyEngine.CharacterFor(c, z.Id), o.SlotLevel), o.SlotLevel);
            }
            if (direct.Mods?.Dash == true) Dash(c, p);
            return;
        }
        if (card.Revive > 0)
        {
            var dead = Unit(c, o.TargetId); var back = Revived(PartyEngine.CharacterFor(c, dead.Id), card);
            PartyEngine.SetCharacter(c, dead.Id, back);
            dead.HitPoints = back.HitPoints; Body(dead).Dead = Body(dead).Stable = false; Body(dead).DeathSuccesses = Body(dead).DeathFailures = 0;
            Body(dead).Conditions = Body(dead).Conditions.Where(x => x is not ("Dead" or "Unconscious") && !card.Cures.Contains(x)).ToArray();
            SyncCharacter(c, dead); CharacterEngine.Sync(c);
            Add(c, "healing", p.Id, $"{s.Name} / {dead.Name}：复活，HP {dead.HitPoints}/{dead.MaxHitPoints}；{cost}。", target: dead.Id,
                displayText: $"{p.Name}触碰{dead.Name}，{dead.Name}重新睁开了眼睛。");
            return;
        }
        if (Restores(card))
        {
            // One roll heals every target (Mass Healing Word), as one roll hurts everything in an area; a pool goes to the most hurt first.
            var (count, bonus, maximize, life) = card.Heal is null ? (0, 0, false, false) : HealPlan(ch, card, s, o.SlotLevel);
            int die = card.Heal?.Die ?? 0;
            int[] rolls = maximize ? [] : Enumerable.Range(0, count).Select(_ => Roll(die)).ToArray();
            string how = card.Heal is null ? "" : (count > 0 ? $"{count}d{die} " + (maximize ? "Supreme Healing最大值" : "[" + string.Join(",", rolls) + "]") + $" {bonus:+0;-0;+0}" : bonus.ToString()) + "，";
            int pool = card.HealPool; bool others = false;
            foreach (var z in card.HealPool > 0 ? targets.OrderBy(u => u.HitPoints - u.MaxHitPoints).ToArray() : targets)
            {
                // Beacon of Hope: the most the dice can give.
                int amount = card.HealFull ? z.MaxHitPoints : card.HealPool > 0 ? Math.Min(pool, z.MaxHitPoints - z.HitPoints) :
                    (maximize || Modded(z, m => m.MaxHealing).Any() ? count * die : rolls.Sum()) + bonus;
                int actual = Heals(card) ? Heal(c, z, amount) : 0; pool -= actual;
                others |= actual > 0 && z.Id != p.Id;
                var cured = Cure(c, z, card.CureOne ? [o.Type] : card.Cures);
                AddCast(c, p, card, $"{s.Name} / {z.Name}：" + (Heals(card) ? $"{how}实际恢复{actual}HP" : "") +
                    (cured.Length > 0 ? (Heals(card) ? "，" : "") + "解除" + string.Join("、", cured) : "") + (z == targets[0] ? $"；{cost}" : "") + "。", target: z.Id,
                    displayText: $"{p.Name}对{z.Name}施放「{card.Label}」" + (actual > 0 ? $"，恢复{actual}点生命" : "") + (cured.Length > 0 ? "，解除了" + string.Join("、", cured) : "") + "。" +
                        (Heals(card) && Body(z).Conditions.Contains("Prone") ? "仍然倒地。" : ""));
            }
            if (others && life && ch.Advancement!.Classes.Any(x => x.ClassId == "cleric" && x.Level >= 6))
            {
                int self = Heal(c, p, 2 + o.SlotLevel);
                Add(c, "healing", p.Id, $"Blessed Healer：实际恢复{self}HP。", displayText: $"{p.Name}同时恢复{self}点生命。");
            }
            return;
        }
        if (card.Stabilize)
        {
            MakeStable(c, targets[0]);
            AddCast(c, p, card, $"{s.Name} / {targets[0].Name}：目标已稳定，仍0HP昏迷；{cost}。", target: targets[0].Id,
                displayText: $"{p.Name}对{targets[0].Name}施放「{card.Label}」，稳住了伤势。");
            return;
        }
        if (card.Attack != "")
        {
            var z = targets[0];
            if (!beam && Rays(card, ch, o.SlotLevel) > 1) { Body(p).BeamsRemaining = Rays(card, ch, o.SlotLevel) - 1; Body(p).BeamSource = s.Id; Body(p).BeamStruck = null; }
            if (card.Distinct) Body(p).BeamStruck = [.. Body(p).BeamStruck ?? [], z.Id];
            if (o.Leap) Body(p).Leap = Body(p).Leap! with { Ready = false, Remaining = Body(p).Leap!.Remaining - 1 };
            else if (card.Leap > 0) Body(p).Leap = null;
            AddCast(c, p, card, o.Leap ? $"{s.Name}跳向{z.Name}。" : $"{s.Name} / {z.Name}：{(beam ? "继续下一道射线；" : "")}{cost}。", target: z.Id,
                displayText: o.Leap ? $"「{card.Label}」从{Unit(c, Body(p).Leap!.FromId).Name}跳向{z.Name}。" : beam ? $"{p.Name}再放出一道「{card.Label}」。" : $"{p.Name}对{z.Name}施放「{card.Label}」。");
            int distance = CombatGeometry.Distance(p, z);
            bool agonizing = Invocation(ch, "agonizing-blast", card.Id);
            var (count, die, bonus, type) = CardDamage(card, ch, o.SlotLevel, o.Type, z);
            var odds = SpellAttackOdds(c, p, z, ch, s, card);
            var (roll, ward) = RollAttack(c, p, z, distance, odds.Modifier, odds.Favoring, odds.Hampering, bonus + (agonizing ? CharacterEngine.Ability(ch, "charisma") : 0));
            QueueHit(c, p, z, new(roll, count * (roll.Critical ? 2 : 1), die, type, false, false, false, 0, Name: s.Name, SpellId: card.Id,
                Extra: roll.Hit && HoldExtras(p, z, null) is { Length: > 0 } extra ? extra : null,
                Explode: card.Explode ? Math.Max(0, CharacterEngine.Ability(ch, s.Ability)) : 0, Slot: o.SlotLevel), ward);
            // Steel Wind Strike: the caster reappears beside the creature it struck.
            if (card.Beside && Math.Max(Math.Abs(p.X - z.X), Math.Abs(p.Y - z.Y)) > 1)
            {
                var b = Board(c);
                var spot = Block(z.X - 1, z.Y - 1, 3).Where(xy => CombatGeometry.Inside(b, xy[0], xy[1]) && !CombatGeometry.Obstacle(b, xy[0], xy[1]) &&
                    !b.Units.Any(u => !u.Withdrawn && !Body(u).Dead && u.X == xy[0] && u.Y == xy[1])).OrderBy(xy => Math.Max(Math.Abs(xy[0] - p.X), Math.Abs(xy[1] - p.Y))).FirstOrDefault();
                if (spot is not null)
                {
                    int fromX = p.X, fromY = p.Y; (p.X, p.Y) = (spot[0], spot[1]);
                    Add(c, "spell_effect", p.Id, $"{card.Label}：{p.Name}传送到{z.Name}身旁({p.X},{p.Y})。", target: z.Id, displayText: $"{p.Name}化作一阵风，出现在{z.Name}身旁。");
                    EncounterConcealment.RefreshSight(c, b); Entered(c, p, fromX, fromY); Follow(c, p); RefreshAuras(c);
                }
            }
            return;
        }
        // A save: one damage roll for everyone, then each target saves (players confirm their own).
        var parts = card.Damage.Length == 0 ? [] : CardParts(card, ch, o.SlotLevel, o.Type, card.Target == "area" ? null : targets[0]);
        var (rolled, rollText) = parts.Length == 0 ? ([], "") : RollParts(parts, Invocation(ch, "agonizing-blast", card.Id) ? CharacterEngine.Ability(ch, "charisma") : 0);
        // A lasting area's first saves come only when its card says so (Stinking Cloud and Web wait for a turn start or an entrance);
        // one with no save just deals its damage (Cloud of Daggers).
        bool saves = card.ZoneSave ? card.ZoneWhen.Contains("cast") : card.Save != "";
        AddCast(c, p, card, $"{s.Name}：" + (parts.Length > 0 && saves && card.Save != "" ? $"伤害{rollText}；" : "") +
            $"{cost}。{(card.Lasting && !saves ? "区域内" : "目标")}：{(named == "" ? "无" : named)}。", targets: targets.Select(u => u.Id).ToArray(),
            displayText: card.Touch ? $"{p.Name}触碰{targets[0].Name}，施放「{card.Label}」。" : $"{p.Name}施放「{card.Label}」。");
        var origin = card.Area?.Origin == "point" ? new CombatUnit { X = o.CenterX, Y = o.CenterY } : p;
        // A concentration area replaces the caster's earlier one; Grease patches add up, each for its duration.
        StandardZone? laid = null;
        if (card.Lasting && !o.Again)
        {
            int serial = Board(c).Standard!.TurnSerial;
            laid = new(card.Id, p.Id, o.Cells!, s.SaveDc, card.Concentration ? 0 : Math.Max(1, card.Duration), o.SlotLevel,
                Struck: saves && card.Save != "" && card.Heal is null && card.Damage.Length > 0 ? targets.Select(u => u.Id).ToArray() : null, StruckTurn: serial, Since: serial, Type: o.Type,
                X: card.Area!.Origin == "self" ? -1 : o.CenterX, Y: card.Area.Origin == "self" ? -1 : o.CenterY,
                Admits: card.ZoneWards.Length == 0 ? null : Board(c).Units.Where(u => u.Id == p.Id || Npc(u) && StandardMonsters.Is(BoardCombat.EnemyProfile(c, u), card.ZoneWards)).Select(u => u.Id).ToArray());
            Board(c).Standard!.Zones = [.. Board(c).Standard!.Zones.Where(z => !card.Concentration || z.CasterId != p.Id || z.RoundsLeft > 0), laid];
            RefreshAuras(c);
            // Wall of Ice: those it rises under are moved out of it.
            if (card.ZoneBlocks)
                foreach (var u in Board(c).Units.Where(u => !u.Withdrawn && !Body(u).Dead && laid.Cells.Any(xy => xy[0] == u.X && xy[1] == u.Y)).ToArray())
                {
                    Reappear(c, u);
                    Add(c, "spell_effect", p.Id, $"{card.Label}：{u.Name}被挤出墙体，移到({u.X},{u.Y})。", target: u.Id, displayText: $"{u.Name}被升起的{card.Label}挤到一旁。");
                }
        }
        if (!saves) return;
        // Cloud of Daggers deals its damage; Conjure Celestial heals its caster's side and sears the rest, each as the area acts.
        if ((card.Save == "" || card.Heal is not null) && laid is not null)
        {
            foreach (var z in targets) ZoneSave(c, z, laid, "施放时位于");
            return;
        }
        // Ahead of anything already waiting: a reaction's save resolves before the turn it interrupted goes on.
        // Enlarge/Reduce: the caster's side takes the ally effect, unsaved.
        if (card.AllyEffect is { } friendly)
        {
            foreach (var z in targets.Where(z => !Opposed(p, z))) LandSpell(c, p, z, card, s.SaveDc, Fill(card, friendly, o.Type, Npc(z) ? null : PartyEngine.CharacterFor(c, z.Id), o.SlotLevel), o.SlotLevel);
            targets = targets.Where(z => Opposed(p, z)).ToArray();
        }
        // Prismatic Spray: each target's ray is rolled, and its damage rolled for it.
        if (card.VariantRoll)
        {
            int at = 0;
            foreach (var z in targets)
            {
                int faces = card.Variants.Length + 1, first = Roll(faces);
                var rays = first < faces ? [first] : new[] { 0, 0 }.Select(_ => { int r; do r = Roll(faces); while (r == faces); return r; }).ToArray();
                Add(c, "spell_effect", p.Id, $"{card.Label} / {z.Name}：d{faces} [{first}]" + (rays.Length > 1 ? $"，两道 [{string.Join(",", rays)}]" : "") + "：" +
                    string.Join("、", rays.Select(r => card.Variants[r - 1].Label)) + "。", target: z.Id, displayText: $"{string.Join("和", rays.Select(r => card.Variants[r - 1].Label))}射向{z.Name}。");
                foreach (var ray in rays.Select(r => card.Variants[r - 1]))
                {
                    StandardDamagePart[] hurt = ray.Effect.Damage.Length == 0 ? [] : RollParts(ray.Effect.Damage.Select(d => (d.Count, d.Die, d.Bonus, d.Type)).ToArray()).Parts;
                    c.StandardCombatFlow!.Steps.Insert(at++, new() { Kind = "area-save", ActorId = p.Id, TargetId = z.Id,
                        Area = new(card.Id, card.Save, s.SaveDc, hurt, ray.Effect.Half, Slot: o.SlotLevel, Choice: ray.Id) });
                }
            }
            return;
        }
        for (int i = 0; i < targets.Length; i++)
            c.StandardCombatFlow!.Steps.Insert(i, new() { Kind = "area-save", ActorId = p.Id, TargetId = targets[i].Id,
                Area = new(card.Id, card.Save, s.SaveDc, rolled, card.Half,
                    card.Save == "dexterity" && !card.NoCover && CombatGeometry.Cover(Board(c), origin, targets[i]) is var cover && cover is 2 or 5 ? cover : 0, o.SlotLevel,
                    Choice: card.Commands.Length > 0 || card.ConditionChoices.Length > 0 || card.Abilities.Length > 0 || card.Variants.Length > 0 ? o.Type : null) });
    }
    private static MonsterStats Summoned(SpellSummon summon, SummonForm form, CastChoice o, Character ch) =>
        summon.At(form, o.SlotLevel, o.Source.AttackBonus, o.Source.SaveDc, ch.ProficiencyBonus, CharacterEngine.Ability(ch, o.Source.Ability));
    private static string SummonText(SpellSummon summon, SummonForm form, CastChoice o, Character ch, SpellCard card)
    {
        var st = Summoned(summon, form, o, ch); var multi = st.Multiattack?.FirstOrDefault();
        string attacks = string.Join("或", st.Attacks.Select(a => a.Label + PartsText(a.Damage.Select(d => (d.Count, d.Die, d.Bonus, d.Type)).ToArray())));
        int count = SpellSummon.Count(form, CharacterEngine.Ability(ch, o.Source.Ability));
        return $"在({o.CenterX},{o.CenterY}){(count > 1 ? "及其周围" : "")}召唤{(count > 1 ? count + "个" : "")}{summon.Name}（{form.Label}）：AC{st.ArmorClass}，HP{st.HitPoints}，" +
            $"每回合{(multi is null ? 1 : multi.Values.Sum() is var n and > 0 ? n : multi.GetValueOrDefault("any"))}次攻击（{attacks}，加值{o.Source.AttackBonus:+0;-0}）；" +
            "紧接你之后行动，攻击最近的敌人；降到0HP" + (card.Concentration ? "或专注结束" : "") + "时消失。";
    }
    // The creature appears on the chosen space and takes its turns right after its caster's (and the caster's other summons').
    // Casting it again replaces the one this spell summoned before.
    private static void Summon(Campaign c, CombatUnit p, CastChoice o, SpellCard card, string cost)
    {
        var b = Board(c); var summon = card.Summon!; var form = summon.Forms.Single(f => f.Id == o.Type);
        foreach (var old in b.Units.Where(u => Body(u).Summon is { } x && x.CasterId == p.Id && x.SpellId == card.Id && !u.Withdrawn).ToArray()) Vanish(c, old);
        var gone = b.Units.Where(u => Body(u).Summon is not null && u.Withdrawn && u.Id != b.ActiveActorId).Select(u => u.Id).ToHashSet();
        b.Units = b.Units.Where(u => !gone.Contains(u.Id)).ToArray(); b.TurnOrder = b.TurnOrder.Where(id => !gone.Contains(id)).ToArray();
        var ch = PartyEngine.CharacterFor(c, p.Id); var stats = Summoned(summon, form, o, ch);
        int count = SpellSummon.Count(form, CharacterEngine.Ability(ch, o.Source.Ability)); string name = $"{summon.Name}（{form.Label}）";
        // The first stands on the chosen space, the rest on the nearest free spaces around it.
        bool Free(int x, int y) => CombatGeometry.Inside(b, x, y) && !CombatGeometry.Obstacle(b, x, y) && !b.Units.Any(u => !u.Withdrawn && !Body(u).Dead && u.X == x && u.Y == y);
        var spots = Enumerable.Range(0, Math.Max(b.Width, b.Height)).SelectMany(r => r == 0 ? [[o.CenterX, o.CenterY]] : Block(o.CenterX - r, o.CenterY - r, 2 * r + 1))
            .Where(xy => Free(xy[0], xy[1])).Distinct(EqualityComparer<int[]>.Create((l, r) => l![0] == r![0] && l[1] == r[1], xy => xy[0] * 1000 + xy[1])).Take(count).ToArray();
        int at = Array.IndexOf(b.TurnOrder, p.Id) + 1;
        while (at < b.TurnOrder.Length && Unit(c, b.TurnOrder[at]).Standard?.Summon?.CasterId == p.Id) at++;
        var made = new List<CombatUnit>();
        foreach (var (spot, i) in spots.Select((xy, i) => (xy, i)))
        {
            string id = $"summon-{b.LogSequence + 1}" + (count > 1 ? "-" + (i + 1) : "");
            var profile = StandardMonsters.FromStats(id, name, spot[0], spot[1], "", stats, stats.Attacks.Any(a => a.Melee) ? null : "ranged");
            var unit = new CombatUnit
            {
                Id = id, Team = "ally", Name = count > 1 ? name + (i + 1) : name, X = spot[0], Y = spot[1], HitPoints = stats.HitPoints, MaxHitPoints = stats.HitPoints,
                ArmorClass = stats.ArmorClass, Speed = stats.Speed.GetValueOrDefault("walk"), InitiativeRoll = p.InitiativeRoll,
                InitiativeModifier = p.InitiativeModifier, Initiative = p.Initiative,
                Standard = new() { Summon = new(p.Id, card.Id, form.Id, o.SlotLevel, profile) }
            };
            made.Add(unit); b.Units = [.. b.Units, unit];
        }
        b.TurnOrder = [.. b.TurnOrder[..at], .. made.Select(u => u.Id), .. b.TurnOrder[at..]];
        Measure(c);
        AddCast(c, p, card, $"{o.Source.Name}：{string.Join("、", made.Select(u => $"{u.Name}出现在({u.X},{u.Y})"))}，AC{stats.ArmorClass}，HP{stats.HitPoints}；{cost}。",
            target: made[0].Id, displayText: $"{p.Name}召唤出{name}" + (made.Count > 1 ? $"×{made.Count}" : "") + "。");
        RefreshAuras(c);
    }
    // A summoned creature leaves the board; it takes no more turns.
    private static void Vanish(Campaign c, CombatUnit u)
    {
        u.Withdrawn = true;
        Add(c, "summon_end", u.Id, $"{u.Name}消失了。", displayText: $"{u.Name}消散了。");
    }
    // A summoned creature disappears at 0 HP, when its caster dies or leaves, or when the caster stops concentrating on its spell.
    private static void Dismiss(Campaign c)
    {
        var b = Board(c);
        foreach (var u in b.Units.Where(u => Body(u).Summon is not null && !u.Withdrawn).ToArray())
        {
            var s = Body(u).Summon!; var caster = b.Units.FirstOrDefault(x => x.Id == s.CasterId);
            if (u.HitPoints == 0 || caster is null || Body(caster).Dead || caster.Withdrawn && !Body(caster).Ethereal ||
                SpellCards.Get(s.SpellId).Concentration && ConcentrationEffects.Current(c, PartyEngine.CharacterFor(c, caster.Id))?.SpellId != s.SpellId)
                Vanish(c, u);
        }
    }
    // The caster appears at the chosen space, a willing companion at the nearest free space beside it; teleporting provokes nothing.
    private void Teleport(Campaign c, CombatUnit p, CastChoice o, SpellCard card, string cost)
    {
        var b = Board(c); var s = o.Source;
        int fromX = p.X, fromY = p.Y; int[] land = [o.CenterX, o.CenterY];
        // Somebody lay in wait on that very space: they are found, and the caster appears on the nearest free one.
        if (Blunder(c, p, land[0], land[1]))
            land = Enumerable.Range(1, Math.Max(b.Width, b.Height)).SelectMany(r => Block(o.CenterX - r, o.CenterY - r, 2 * r + 1)).FirstOrDefault(xy => CombatGeometry.Inside(b, xy[0], xy[1]) &&
                !CombatGeometry.Obstacle(b, xy[0], xy[1]) && !b.Units.Any(u => u.Id != p.Id && !u.Withdrawn && !Body(u).Dead && u.X == xy[0] && u.Y == xy[1])) ?? [fromX, fromY];
        (p.X, p.Y) = (land[0], land[1]);
        string with = "";
        if (o.TargetId != p.Id && Unit(c, o.TargetId) is var friend)
        {
            var spot = Block(p.X - 1, p.Y - 1, 3).Where(xy => CombatGeometry.Inside(b, xy[0], xy[1]) && !CombatGeometry.Obstacle(b, xy[0], xy[1]) &&
                !b.Units.Any(u => !u.Withdrawn && !Body(u).Dead && u.X == xy[0] && u.Y == xy[1])).FirstOrDefault();
            if (spot is not null)
            {
                int fx = friend.X, fy = friend.Y; friend.X = spot[0]; friend.Y = spot[1]; with = $"，{friend.Name}随之到({friend.X},{friend.Y})";
                Entered(c, friend, fx, fy);
            }
        }
        EncounterConcealment.RefreshSight(c, b);
        AddCast(c, p, card, $"{s.Name}：传送至({p.X},{p.Y}){with}；{cost}。", displayText: $"{p.Name}一闪身，出现在别处。");
        Entered(c, p, fromX, fromY); Follow(c, p); RefreshAuras(c);
    }
    // A concentration spell replaces the caster's concentration (unless a mark only moves) and leaves the creatures it held before.
    private static void Concentrate(Campaign c, CombatUnit p, SheetSpellOption s, SpellCard card, bool start, int slot = 0)
    {
        if (!card.Concentration) return;
        if (start)
        {
            if (PartyEngine.CharacterFor(c, p.Id).Concentration is not null) EndConcentration(c, p);
            PartyEngine.SetCharacter(c, p.Id, PartyEngine.CharacterFor(c, p.Id) with { Concentration = new(s.SpellId, s.Source, c.ElapsedSeconds + 6 * card.Duration, slot) });
        }
        foreach (var (u, hold) in Holds(Board(c)).Where(x => x.Hold.SourceId == p.Id && x.Hold.Action == card.Id))
            EndHold(c, u, hold, $"{hold.Label}离开{u.Name}。", "");
    }

    // ── a Bonus Action spell right after a weapon hit, before its damage ──
    private static bool Fits(SpellCard card, StandardStrike strike) => strike.SpellId is null && strike.Arm is not null && card.Trigger switch
    {
        "melee-hit" => strike.Mode is null,
        "ranged-hit" or "ranged-attack" => strike.Mode == "ranged",
        _ => strike.Arm != "unarmed"
    };
    // The damage it adds to the hit (doubled by a critical), with Divine Smite's die against a Fiend or an Undead.
    private static StandardExtra? HitExtra(Campaign c, SpellCard card, int slot, CombatUnit z)
    {
        if (card.Target == "area" || card.Damage.Length == 0 || card.Replaces) return null;
        var d = card.Damage[0]; int count = d.Count + (card.Upcast.FirstOrDefault()?.Count ?? 0) * Above(card, slot) +
            (card.Versus.Length > 0 && Npc(z) && StandardMonsters.Is(BoardCombat.EnemyProfile(c, z), card.Versus) ? card.VersusDamage[0].Count : 0);
        return new(card.Label, count, d.Die, d.Bonus, d.Type);
    }
    private static string AfterHitText(SpellCard card, SheetSpellOption s, int slot, StandardExtra? extra)
    {
        int above = Above(card, slot);
        string ability = card.Save != "" ? card.Save : card.RepeatSave;
        if (card.Replaces && card.Burst is { } burst)
        {
            var d = card.Damage[0]; var bd = burst.Damage[0];
            return $"本次攻击不造成武器伤害与效果，目标改受{d.Count + (card.Upcast.FirstOrDefault()?.Count ?? 0) * above}d{d.Die} {d.Type}伤害，未命中减半；" +
                $"之后目标{burst.Area.Size}尺内的其他生物{Ability3(burst.Save)}豁免（DC{s.SaveDc}），失败受{bd.Count + (burst.Upcast.FirstOrDefault()?.Count ?? 0) * above}d{bd.Die} {bd.Type}伤害" +
                (burst.Half ? "，成功减半" : "") + "。";
        }
        return (extra is { } x ? $"本次命中附加{x.Dice}d{x.Die} {x.DamageType}伤害，重击时骰数加倍" : "") +
            (card.Versus.Length > 0 ? "（对邪魔与不死生物已多一骰）" : "") +
            (card.Target == "area" ? $"目标及其{card.Area!.Size}尺内的生物{Ability3(card.Save)}豁免（DC{s.SaveDc}），失败受" +
                $"{card.Damage[0].Count + (card.Upcast.FirstOrDefault()?.Count ?? 0) * above}d{card.Damage[0].Die} {card.Damage[0].Type}伤害" + (card.Half ? "，成功减半" : "") :
             card.HpTiers is [{ Effect: { } tiered } tier] ? $"；之后目标HP不超过{tier.HpAtMost}时{Ability3(card.Save)}豁免（DC{s.SaveDc}），失败" + EffectText(card, tiered, above) :
             card.Save != "" ? $"；目标{Ability3(card.Save)}豁免（DC{s.SaveDc}{(card.SaveAdvantage == "large" ? "，大型或更大者优势" : "")}），失败" + EffectText(card, card.Effect!, above) :
             card.Effect is { } e ? "；目标" + EffectText(card, e, above) + (card.RepeatSave != "" ? $"（{Ability3(ability)} DC{s.SaveDc}）" : "") : "") +
            (card.Escape != "" ? $"；可用动作进行STR（运动）检定（DC{s.SaveDc}）挣脱" + (card.Escape == "reach" ? "，触及内的生物也可代为" : "") : "") +
            (card.Concentration ? $"。专注最多{Math.Max(1, card.Duration / 10)}分钟，替换原专注" : "") + "。";
    }
    // After the rider is paid: a save around the target (Hail of Thorns), the target's save, or what simply lands (Searing Smite).
    // The hit itself is the first step; these come right after its damage.
    private void CastAfterHit(Campaign c, CombatUnit p, CastChoice o, SpellCard card, CombatUnit z)
    {
        var s = o.Source; var steps = c.StandardCombatFlow!.Steps;
        Concentrate(c, p, s, card, true);
        // Lightning Arrow: the weapon turns to lightning; the attack's own damage and effects are gone.
        if (card.Replaces && steps.FirstOrDefault() is { Kind: "hit" } attack && attack.TargetId == z.Id)
        {
            bool hit = attack.Strike!.Roll.Hit; steps.RemoveAt(0);
            var (rolled, text) = RollParts(CardParts(card, PartyEngine.CharacterFor(c, p.Id), o.SlotLevel, "", z));
            var taken = rolled.Select(x => (Amount: hit ? x.Amount : x.Amount / 2, x.Type)).Where(x => x.Amount > 0).ToArray();
            Add(c, "spell_effect", p.Id, $"{card.Label}：攻击{(hit ? "命中" : "未命中")}{z.Name}，化作闪电：{text}" + (hit ? "" : "，减半") + "。", target: z.Id,
                displayText: $"{p.Name}的箭矢化作一道闪电击中{z.Name}。");
            if (taken.Length > 0) Damage(c, z, p.Id, taken);
            Burst(c, p, card, z, o.SlotLevel, card.Label);
            return;
        }
        if (card.Target == "area")
        {
            var (count, die, bonus, type) = CardDamage(card, PartyEngine.CharacterFor(c, p.Id), o.SlotLevel, "");
            var (rolls, total) = RollSpellDice(count, die, bonus, 0); int n = card.Area!.Size / 5;
            var caught = Board(c).Units.Where(u => !u.Withdrawn && !Body(u).Dead && Math.Max(Math.Abs(u.X - z.X), Math.Abs(u.Y - z.Y)) <= n &&
                CombatGeometry.Cover(Board(c), z, u) != 99 && (!Npc(u) || StandardMonsters.Save(BoardCombat.EnemyProfile(c, u), card.Save) is not null)).ToArray();
            Add(c, "spell_effect", p.Id, $"{card.Label}：{count}d{die} [{string.Join(",", rolls)}] = {total} {type}。目标：" +
                string.Join("、", caught.Where(u => PresentedTarget(c, p, u)).Select(u => u.Name)) + "。", targets: caught.Select(u => u.Id).ToArray(),
                displayText: $"「{card.Label}」在{z.Name}周围炸开。");
            for (int i = 0; i < caught.Length; i++)
                steps.Insert(1 + i, new() { Kind = "area-save", ActorId = p.Id, TargetId = caught[i].Id, Area = new(card.Id, card.Save, s.SaveDc, [new(total, type)], card.Half) });
        }
        else if (card.Save != "")
            steps.Insert(1, new() { Kind = "area-save", ActorId = p.Id, TargetId = z.Id, Area = new(card.Id, card.Save, s.SaveDc, [], card.Half, Slot: o.SlotLevel) });
        else if (card.Effect is { } e) LandSpell(c, p, z, card, s.SaveDc, e, o.SlotLevel);
    }

    // ── what lands ──
    // A spell's effect on a creature that failed its save or was hit: its conditions held by the caster, a push or a pull.
    // A timed spell's effect lasts its duration; a repeated save is the spell's own (Searing Smite's is its RepeatSave).
    private void LandSpell(Campaign c, CombatUnit caster, CombatUnit z, SpellCard card, int dc, RuleEffect e, int slot)
    {
        if (Body(z).Dead || z.Withdrawn || !Affects(c, z, e)) return;
        // Sanctuary's DC is the attackers' save; the hold keeps it.
        // An effect may name its own later save (Prismatic Spray's indigo ray: Constitution); the DC is the caster's.
        string ability = e.Save?.Ability ?? (card.Save != "" ? card.Save : card.RepeatSave != "" ? card.RepeatSave : e.Mods?.Deters ?? "");
        Land(c, caster, z, card.Id, card.Label, e with { Save = ability == "" ? null : new(ability, dc), TurnDamage = TurnDamage(card, e, Above(card, slot)),
            Mods = e.Mods is { Retort.Length: > 0 } m ? m with { Retort = Lasting(card, m.Retort, Above(card, slot)) } : e.Mods,
            // An instant spell's lingering effect keeps its own cap (Synaptic Static's minute).
            Minutes = !card.Concentration && e.Ends is "spell" or "repeat" or "repeat-start" && card.Duration > 0 ? card.Duration / 10 : e.Minutes }, []);
        if (e.Mods is { MaxHp: > 0 } && !Npc(z)) { SyncCharacter(c, z); CharacterEngine.Sync(c); }
        // Banishment: off the board while it lasts.
        if (e.Mods is { Banished: true } && !z.Withdrawn && Body(z).Holds.Any(h => h.Action == card.Id))
        {
            z.Withdrawn = true;
            Add(c, "spell_effect", caster.Id, $"{card.Label}：{z.Name}被放逐到半位面。", target: z.Id, displayText: $"{z.Name}凭空消失了。");
        }
        // Stinking Cloud at the start of its turn: neither an action nor a Bonus Action this turn.
        if (e.Mods is { NoActions: true } && Board(c).ActiveActorId == z.Id) { z.ActionAvailable = false; z.BonusActionAvailable = false; }
        // Heroism and Protection from Evil and Good lift a fear or charm they now prevent.
        foreach (var hold in Body(z).Holds.Where(h => h.Conditions.Length > 0 && Board(c).Units.FirstOrDefault(u => u.Id == h.SourceId) is { } from &&
                     h.Conditions.All(x => Prevented(c, z, from, x))).ToArray())
            EndHold(c, z, hold, $"{card.Label}使{z.Name}摆脱{hold.Label}。", $"{z.Name}摆脱了{hold.Label}。");
        if (e.Conditions.Length == 0 && (e.Mods is not null || e.TurnDamage.Length > 0) && !Body(z).Dead && EffectText(card, e, Above(card, slot)) != "")
            Add(c, "spell_effect", caster.Id, $"{card.Label}：{z.Name}{EffectText(card, e, Above(card, slot))}。", target: z.Id,
                displayText: $"「{card.Label}」落在{z.Name}身上。");
    }
    // After a spell attack: its effect on a hit, and a burst around the target, hit or miss.
    private void CardHit(Campaign c, CombatUnit caster, CombatUnit z, SpellCard card, StandardStrike strike, bool hit, int dealt)
    {
        var ch = PartyEngine.CharacterFor(c, caster.Id);
        // Vampiric Touch: the caster regains half the damage dealt.
        if (card.Lifesteal && dealt / 2 > 0)
        {
            int regained = Heal(c, caster, dealt / 2);
            Add(c, "healing", caster.Id, $"{card.Label}：{caster.Name}恢复伤害的一半，实际恢复{regained}HP。", target: z.Id, displayText: $"{caster.Name}从{z.Name}身上汲取了生命。");
        }
        if (hit) Repel(c, caster, z, card.Id);
        // Melf's Acid Arrow: a miss splashes half the initial damage.
        if (!hit && card.MissHalf && !Body(z).Dead)
        {
            var (rolled, text) = RollParts(CardParts(card, ch, strike.Slot, ""));
            var half = rolled.Select(x => (x.Amount / 2, x.Type)).Where(x => x.Item1 > 0).ToArray();
            Add(c, "spell_effect", caster.Id, $"{card.Label}未命中，溅到{z.Name}：{text}，减半为" + (half.Length == 0 ? "0" : string.Join("+", half.Select(x => $"{x.Item1} {x.Type}"))) + "。",
                target: z.Id, displayText: $"「{card.Label}」溅到了{z.Name}。");
            if (half.Length > 0) Damage(c, z, caster.Id, half);
        }
        // Banishing Smite: left at 50 Hit Points or fewer, the target saves against the tier's effect.
        if (hit && !Body(z).Dead && card.HpTiers.Where(t => z.HitPoints <= t.HpAtMost).MinBy(t => t.HpAtMost) is { Effect: { } tiered })
            LandSpell(c, caster, z, card, CastDc(c, caster, card), tiered, strike.Slot);
        // Witch Bolt's arc holds its creature even when the first attack misses.
        if ((hit || card.Sustain.Length > 0) && card.Effect is { } e) LandSpell(c, caster, z, card, CastDc(c, caster, card), e, strike.Slot);
        // Chromatic Orb: two damage dice alike let it leap, up to the slot level in leaps.
        if (card.Leap > 0)
        {
            var dice = c.Combat!.Log.Last(x => x.Attack is not null).Attack!.DamageRolls ?? [];
            var leap = Body(caster).Leap ?? new(card.Id, z.Id, strike.Slot, strike.Slot, strike.DamageType, [], false);
            leap = leap with { FromId = z.Id, Struck = [.. leap.Struck, z.Id] };
            Body(caster).Leap = hit && dice.Length != dice.Distinct().Count() && leap.Remaining > 0 ? leap with { Ready = true } : null;
            if (Body(caster).Leap is not null)
                Add(c, "spell_effect", caster.Id, $"{card.Label}伤害骰出现相同点数，可跳向{card.Leap}尺内另一目标（还可跳{leap.Remaining}次）。", target: z.Id,
                    displayText: $"「{card.Label}」光芒一闪，准备跳向下一个目标。");
        }
        Burst(c, caster, card, z, strike.Slot, strike.Name ?? card.Label);
    }
    // Ice Knife, Lightning Arrow: the burst around the target, each creature in it saving (Others: not the target itself).
    private void Burst(Campaign c, CombatUnit caster, SpellCard card, CombatUnit z, int slot, string name)
    {
        if (card.Burst is not { } burst) return;
        int above = Above(card, slot), n = burst.Area.Size / 5;
        int count = burst.Damage[0].Count + (burst.Upcast.FirstOrDefault()?.Count ?? 0) * above;
        var (rolls, total) = RollSpellDice(count, burst.Damage[0].Die, burst.Damage[0].Bonus, 0);
        var caught = Board(c).Units.Where(u => !u.Withdrawn && !Body(u).Dead && Math.Max(Math.Abs(u.X - z.X), Math.Abs(u.Y - z.Y)) <= n && !(burst.Area.Others && u.Id == z.Id) &&
            CombatGeometry.Cover(Board(c), z, u) != 99 && (!Npc(u) || StandardMonsters.Save(BoardCombat.EnemyProfile(c, u), burst.Save) is not null)).ToArray();
        Add(c, "spell_effect", caster.Id, $"{name}炸裂：{count}d{burst.Damage[0].Die} [{string.Join(",", rolls)}] = {total} {burst.Damage[0].Type}。目标：" +
            string.Join("、", caught.Where(u => PresentedTarget(c, caster, u)).Select(u => u.Name)) + "。", targets: caught.Select(u => u.Id).ToArray(),
            displayText: $"{card.Label}在{z.Name}身上炸开。");
        for (int i = 0; i < caught.Length; i++)
            c.StandardCombatFlow!.Steps.Insert(i, new() { Kind = "area-save", ActorId = caster.Id, TargetId = caught[i].Id,
                Area = new(card.Id, burst.Save, CastDc(c, caster, card), [new(total, burst.Damage[0].Type)], burst.Half) });
    }
    private static int CastDc(Campaign c, CombatUnit caster, SpellCard card) =>
        CharacterPlayEngine.SpellSources(PartyEngine.CharacterFor(c, caster.Id)).Where(s => s.SpellId == card.Id).Select(s => s.SaveDc).DefaultIfEmpty(10).Max();
    // What failing does, with the caster's choice (an order, a ray, a condition, an ability) filled in.
    private static RuleEffect? Chosen(SpellCard card, string? pick, int slot) => pick is null || card.Effect is null && card.Variants.Length == 0 ? card.Effect :
        card.Commands.Length > 0 ? card.Effect! with { Command = pick } :
        card.Variants.Length > 0 ? card.Variants.Single(v => v.Id == pick).Effect :
        // Eyebite: only the sleeper wakes when hurt.
        card.ConditionChoices.Length > 0 ? card.Effect! with { Conditions = [pick], Wake = card.Effect.Wake && pick == "Unconscious" } : Fill(card, card.Effect!, pick, null, slot);
    private void CardSave(Campaign c, StandardCombatStep step, CombatUnit z, DiceCheck check, SpellCard card)
    {
        var area = step.Area!; var caster = Unit(c, step.ActorId);
        // Ice Knife's burst and an exhaled breath land no effect of the card's.
        bool burst = card.Attack != "" || card.Breath is not null;
        var parts = area.Parts.Select(p => (p.Amount, p.Type)).ToArray();
        var half = parts.Select(p => (p.Amount / 2, p.Type)).Where(p => p.Item1 > 0).ToArray();
        // Circle of Power: a success against half damage takes none.
        (int, string)[] taken = Evades(c, z, area.Ability, area.HalfOnSave) ? check.Success ? [] : half : check.Success ? area.HalfOnSave && !Modded(z, m => m.Spellguard).Any() ? half : [] : parts;
        var effect = burst ? null : Chosen(card, area.Choice, area.Slot);
        Add(c, "area_save", z.Id, $"{z.Name} / {card.Label}：{area.Ability} d20 [{string.Join(",", check.Rolls)}] {check.Modifier:+0;-0;+0}" +
            (check.BonusRolls is { Length: > 0 } extra ? " " + string.Join(" ", extra.Select(d => d.ToString("+0;-0"))) : "") + $" = {check.Total} vs DC{area.Dc}；" +
            (check.Mode == "automatic-failure" && check.Rolls.Length == 0 ? "自动失败" : check.Success ? "成功" : "失败") + (area.CoverBonus > 0 ? $"（已计掩护+{area.CoverBonus}）" : "") +
            (parts.Length > 0 ? "，" + (taken.Length == 0 ? "0" : string.Join("+", taken.Select(p => $"{p.Item1} {p.Item2}"))) + "伤害" : "") +
            (!check.Success && effect is { } e ? "，" + EffectText(card, e, Above(card, area.Slot)).TrimStart('，') : "") + "。",
            check: check, target: caster.Id, displayText: z.Name + (check.Success ? $"抵抗了「{card.Label}」。" : $"没能抵抗「{card.Label}」。"));
        int dealt = taken.Length == 0 ? 0 : Damage(c, z, caster.Id, taken);
        // Harm: the maximum drops by the damage, never below 1.
        if (card.Drain && !check.Success && Math.Min(dealt, z.MaxHitPoints - 1) is > 0 and var lost) Drain(c, z, lost, card.Label);
        // Disintegrate: dropped to 0 Hit Points, it is dust.
        if (card.Dust && dealt > 0 && z.HitPoints == 0 && !Body(z).Dead)
        {
            Die(c, z);
            Add(c, "spell_effect", caster.Id, $"{card.Label}：{z.Name}化为灰烬。", target: z.Id, displayText: $"{z.Name}化为一撮灰烬。");
        }
        if (!check.Success && effect is not null) LandSpell(c, caster, z, card, area.Dc, effect, area.Slot);
        // Counterspell: the spell it was casting comes to nothing, and the action with it.
        if (!check.Success && card.Counters && c.StandardCombatFlow!.Steps.FindIndex(st => st.Kind == "monster-action" && st.ActorId == z.Id) is var at and >= 0)
        {
            var spell = BoardCombat.EnemyProfile(c, z).Stats?.SaveActions.FirstOrDefault(a => a.Name == c.StandardCombatFlow.Steps[at].MonsterAttack);
            c.StandardCombatFlow.Steps.RemoveAt(at);
            if (spell?.When == "bonus") z.BonusActionAvailable = false; else z.ActionAvailable = false;
            Add(c, "spell_effect", caster.Id, $"{card.Label}：{z.Name}的{spell?.Label ?? "法术"}被反制，动作作废。", target: z.Id, displayText: $"{z.Name}的法术在成形前消散了。");
        }
        // Divine Word: a creature of the listed types goes home whatever its Hit Points; the rest by how many they have left.
        if (!check.Success && !Body(z).Dead && !z.Withdrawn && card.Exiles.Length > 0 && Npc(z) && StandardMonsters.Is(BoardCombat.EnemyProfile(c, z), card.Exiles))
        {
            z.Withdrawn = true;
            Add(c, "spell_effect", caster.Id, $"{card.Label}：{z.Name}被逐回其原本的位面。", target: z.Id, displayText: $"{z.Name}被一股力量扯离了这个世界。");
        }
        else if (!check.Success && !Body(z).Dead && card.HpTiers.Where(t => z.HitPoints <= t.HpAtMost).MinBy(t => t.HpAtMost) is { } tier)
        {
            if (tier.Kills)
            {
                Die(c, z);
                Add(c, "spell_effect", caster.Id, $"{card.Label}：{z.Name}HP不超过{tier.HpAtMost}，当场死亡。", target: z.Id, displayText: $"{z.Name}应声倒下。");
            }
            else LandSpell(c, caster, z, card, area.Dc, tier.Effect!, area.Slot);
        }
        // Ray of Enfeeblement: a success still brings a lesser effect.
        if (check.Success && card.SavedEffect is { } saved && !Body(z).Dead) LandSpell(c, caster, z, card, area.Dc, saved, area.Slot);
    }
}
