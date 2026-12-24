namespace DiceRealm.Server.Domain;

// Areas a spell leaves on the board while it lasts (SpellCard.Lasting): ground (Grease, Entangle, Spike Growth), a damaging area
// (Moonbeam, Cloud of Daggers, Spirit Guardians), fog and darkness, silence, an aura. A creature saves against one at the moments its
// card names, a damaging one strikes a creature once a turn, and the area moves with its caster, at the caster's command or on its
// own. It ends with the concentration or the duration.
public sealed partial class StandardCombatEngine
{
    private static bool Inside(StandardZone zone, int x, int y) => zone.Cells.Any(xy => xy[0] == x && xy[1] == y);
    private static (StandardZone Zone, SpellCard Card)[] ZonesAt(Campaign c, int x, int y) =>
        Board(c).Standard!.Zones.Where(z => Inside(z, x, y)).Select(z => (z, SpellCards.Get(z.SpellId))).ToArray();
    private static StandardZone Current(Campaign c, StandardZone zone) =>
        Board(c).Standard!.Zones.FirstOrDefault(z => z.SpellId == zone.SpellId && z.CasterId == zone.CasterId && z.Since == zone.Since) ?? zone;
    private static void Replace(Campaign c, StandardZone zone, StandardZone with) =>
        Board(c).Standard!.Zones = Board(c).Standard!.Zones.Select(z => z.SpellId == zone.SpellId && z.CasterId == zone.CasterId && z.Since == zone.Since ? with : z).ToArray();
    // Whom it works on: an area around its caster or "other than you" spares the caster; one whose creatures are "of your choice"
    // (Spirit Guardians) spares the caster's side.
    private static bool Affected(Campaign c, StandardZone zone, SpellCard card, CombatUnit u) =>
        !((card.Area!.Origin == "self" || card.Area.Others) && u.Id == zone.CasterId) &&
        !(card.Area.Choice && Board(c).Units.FirstOrDefault(x => x.Id == zone.CasterId) is { } caster && !Opposed(caster, u));
    // Fog and Darkness: no one sees into, out of or within them.
    // Wall of Fire: no one sees through it.
    private static bool Obscured(Campaign c, CombatUnit a, CombatUnit z) => Board(c).Standard?.Zones.Any(zone => SpellCards.Get(zone.SpellId) is var card &&
        (card.ZoneObscures && (Inside(zone, a.X, a.Y) || Inside(zone, z.X, z.Y)) ||
         card.ZoneOpaque && zone.Cells.Any(xy => CombatGeometry.Crosses(a.X, a.Y, z.X, z.Y, xy[0], xy[1])))) == true;
    // Silence: no spell with a Verbal component, and no Thunder damage, in it.
    private static bool Silenced(Campaign c, CombatUnit u) => Board(c).Standard?.Zones.Any(zone => SpellCards.Get(zone.SpellId) is { } card && (card.ZoneSilent || card.ZoneNoVerbal) &&
        Inside(zone, u.X, u.Y)) == true;

    // ── the moments it acts ──
    private void Entered(Campaign c, CombatUnit u, int fromX, int fromY)
    {
        if (Ground(Board(c), fromX, fromY) != "fire") Scorched(c, u, "踏进");
        foreach (var (zone, card) in ZonesAt(c, u.X, u.Y))
        {
            if (card.ZoneWhen.Contains("enter") && !Inside(zone, fromX, fromY)) ZoneSave(c, u, zone, "进入");
            // Spike Growth: every 5 feet moved into or within it.
            if (card.ZoneMoveDamage && Affected(c, zone, card, u) && !Body(u).Dead) Thorns(c, u, zone, card);
        }
    }
    private void ZonesTurnStart(Campaign c, CombatUnit u)
    {
        foreach (var zone in Board(c).Standard!.Zones.Where(z => z.CasterId == u.Id && SpellCards.Get(z.SpellId).ZoneDrift > 0).ToArray()) Drift(c, u, zone);
        // Faithful Hound: at its caster's turn start it bites one foe beside it, the most hurt.
        foreach (var zone in Board(c).Standard!.Zones.Where(z => z.CasterId == u.Id && SpellCards.Get(z.SpellId).ZoneWhen.Contains("caster")).ToArray())
            if (Board(c).Units.Where(z => Opposed(z, u) && !z.Withdrawn && !Body(z).Dead && Inside(zone, z.X, z.Y)).OrderBy(z => z.HitPoints).FirstOrDefault() is { } foe)
                ZoneSave(c, foe, zone, "被");
        foreach (var (zone, card) in ZonesAt(c, u.X, u.Y).Where(x => x.Card.ZoneWhen.Contains("start"))) ZoneSave(c, u, zone, "回合开始时位于");
        // Hunger of Hadar's cold, no save.
        foreach (var (zone, card) in ZonesAt(c, u.X, u.Y).Where(x => x.Card.ZoneStartDamage.Length > 0 && Affected(c, x.Zone, x.Card, u)))
        {
            var d = card.ZoneStartDamage[0]; int[] rolls = Enumerable.Range(0, d.Count).Select(_ => Roll(d.Die)).ToArray(); int amount = rolls.Sum() + d.Bonus;
            Add(c, "spell_effect", u.Id, $"{u.Name}回合开始时位于{card.Label}：{d.Count}d{d.Die} [{string.Join(",", rolls)}] = {amount} {d.Type}伤害。", target: zone.CasterId,
                displayText: $"{card.Label}的寒意侵蚀着{u.Name}。");
            Damage(c, u, zone.CasterId, amount, d.Type);
        }
        RefreshAuras(c);
        // Regenerate: Hit Points at the start of each of its turns.
        if (!Body(u).Dead && Modded(u, m => m.TurnHeal > 0).FirstOrDefault() is { } regrow && u.HitPoints < u.MaxHitPoints && Heal(c, u, regrow.Mods!.TurnHeal) is > 0 and var back)
            Add(c, "healing", u.Id, $"{regrow.Label}：{u.Name}恢复{back}HP。", target: regrow.SourceId, displayText: $"{u.Name}的伤口在愈合。");
        // Aura of Life: an ally starting its turn at 0 HP in it regains 1.
        if (u.HitPoints == 0 && !Body(u).Dead && Modded(u, m => m.Rallies).FirstOrDefault() is { } rally && Heal(c, u, 1) > 0)
            Add(c, "healing", u.Id, $"{rally.Label}：{u.Name}在回合开始时恢复1HP。", target: rally.SourceId, displayText: $"{u.Name}在{rally.Label}中苏醒过来。");
    }
    private void ZonesTurnEnd(Campaign c, CombatUnit u)
    {
        foreach (var (zone, card) in ZonesAt(c, u.X, u.Y).Where(x => x.Card.ZoneWhen.Contains("end"))) ZoneSave(c, u, zone, "回合结束时位于");
    }
    // A save against the area (or just its damage), once a turn for a damaging one.
    private void ZoneSave(Campaign c, CombatUnit u, StandardZone zone, string how)
    {
        zone = Current(c, zone);
        var card = SpellCards.Get(zone.SpellId); var caster = Unit(c, zone.CasterId);
        if (!card.ZoneSave || u.Withdrawn || Body(u).Dead || !Affected(c, zone, card, u) ||
            card.Damage.Length == 0 && card.Effect is { } held && held.Conditions.Length > 0 && held.Conditions.All(Body(u).Conditions.Contains) ||
            card.HoldsOne && Holds(Board(c)).Any(x => x.Hold.SourceId == zone.CasterId && x.Hold.Action == card.Id)) return;
        // A damaging area strikes a creature once a turn, whether it entered or ended its turn there; Grease trips on both.
        int turn = Board(c).Standard!.TurnSerial;
        var struck = zone.StruckTurn == turn ? zone.Struck ?? [] : [];
        if (card.Damage.Length > 0)
        {
            if (struck.Contains(u.Id)) return;
            var marked = zone with { Struck = [.. struck, u.Id], StruckTurn = turn };
            Replace(c, zone, marked); zone = marked;
        }
        // Conjure Celestial: its healing light on the caster's side.
        if (card.Heal is { } heal && !Opposed(u, caster))
        {
            var ch = PartyEngine.CharacterFor(c, caster.Id); int above = Above(card, zone.Slot);
            int[] rolls = Enumerable.Range(0, heal.Count + (card.HealUpcast?.Count ?? 0) * above).Select(_ => Roll(heal.Die)).ToArray();
            int bonus = heal.Bonus + (card.HealAbility ? CharacterEngine.Ability(ch, SpellAbility(ch, card.Id)) : 0);
            int got = Heal(c, u, rolls.Sum() + bonus);
            Add(c, "healing", u.Id, $"{u.Name}{how}{card.Label}：{rolls.Length}d{heal.Die} [{string.Join(",", rolls)}] {bonus:+0;-0;+0}，实际恢复{got}HP。", target: caster.Id,
                displayText: $"{card.Label}的光芒治愈了{u.Name}。");
            return;
        }
        var check = card.Save == "" ? null : OwnSave(c, u, card.Save, zone.Dc);
        bool failed = check is not { Success: true };
        (int, string)[] hurt = [];
        if (card.Damage.Length > 0)
        {
            var (rolled, _) = RollParts(CardParts(card, PartyEngine.CharacterFor(c, zone.CasterId), zone.Slot, zone.Type));
            hurt = rolled.Select(p => (failed ? p.Amount : card.Half ? p.Amount / 2 : 0, p.Type)).Where(p => p.Item1 > 0).ToArray();
        }
        Add(c, "area_save", u.Id, $"{u.Name}{how}{card.Label}：" + (check is null ? "" : $"{card.Save} {RollText(check)} vs DC{zone.Dc}，{(failed ? "失败" : "成功")}；") +
            (hurt.Length > 0 ? "受到" + string.Join("+", hurt.Select(p => $"{p.Item1} {p.Item2}")) + "伤害" : "") +
            (failed && card.Effect is { } shown ? (hurt.Length > 0 ? "，" : "") + EffectText(card, shown) : "") + "。", check: check, target: zone.CasterId,
            displayText: hurt.Length > 0 ? $"{card.Label}伤到了{u.Name}。" : failed ? $"{u.Name}被{card.Label}困住了。" : $"{u.Name}顶住了{card.Label}。");
        int dealt = hurt.Length > 0 ? Damage(c, u, zone.CasterId, hurt) : 0;
        // Cordon of Arrows: each strike spends a piece of ammunition.
        if (card.ZoneShots > 0)
        {
            var now = Current(c, zone) with { Dealt = Current(c, zone).Dealt + 1 };
            if (now.Dealt >= card.ZoneShots + 2 * Above(card, zone.Slot))
            {
                Board(c).Standard!.Zones = Board(c).Standard!.Zones.Where(z => !(z.SpellId == zone.SpellId && z.CasterId == zone.CasterId && z.Since == zone.Since)).ToArray();
                Add(c, "spell_effect", zone.CasterId, $"{card.Label}的弹药已全部射出，法术结束。", displayText: $"{card.Label}的最后一支箭飞出。");
            }
            else Replace(c, zone, now);
        }
        // Guardian of Faith vanishes once it has dealt its total.
        if (card.ZoneCap > 0 && dealt > 0)
        {
            var now = Current(c, zone) with { Dealt = Current(c, zone).Dealt + dealt };
            if (now.Dealt >= card.ZoneCap)
            {
                Board(c).Standard!.Zones = Board(c).Standard!.Zones.Where(z => !(z.SpellId == zone.SpellId && z.CasterId == zone.CasterId && z.Since == zone.Since)).ToArray();
                Add(c, "spell_effect", zone.CasterId, $"{card.Label}已造成{now.Dealt}点伤害，随之消失。", displayText: $"{card.Label}消散了。");
            }
            else Replace(c, zone, now);
        }
        // The picked damage type is its lasting damage's too (Conjure Elemental's element).
        if (failed && card.Effect is { } e && !Body(u).Dead)
            LandSpell(c, caster, u, card, zone.Dc, zone.Type != "" && card.DamageChoices.Length > 0 ? e with { TurnDamage = e.TurnDamage.Select(d => d with { Type = zone.Type }).ToArray() } : e, zone.Slot);
    }
    private void Thorns(Campaign c, CombatUnit u, StandardZone zone, SpellCard card)
    {
        var (rolled, text) = RollParts(CardParts(card, PartyEngine.CharacterFor(c, zone.CasterId), zone.Slot, zone.Type));
        Add(c, "spell_effect", u.Id, $"{u.Name}在{card.Label}中移动5尺：{text}。", target: zone.CasterId, displayText: $"{card.Label}刺伤了{u.Name}。");
        if (rolled.Length > 0) Damage(c, u, zone.CasterId, rolled.Select(p => (p.Amount, p.Type)).ToArray());
    }

    // ── moving areas ──
    // New cells: creatures they now cover are struck as if they had entered (Moonbeam, Cloud of Daggers, Flaming Sphere).
    private void Move(Campaign c, StandardZone zone, int[][] cells, int x, int y, string how)
    {
        var b = Board(c); var card = SpellCards.Get(zone.SpellId);
        var before = b.Units.Where(u => Inside(zone, u.X, u.Y)).Select(u => u.Id).ToHashSet();
        var moved = zone with { Cells = cells.Where(xy => CombatGeometry.Inside(b, xy[0], xy[1])).ToArray(), X = x, Y = y };
        if (moved.Cells.Length == 0) moved = moved with { Cells = [[Math.Clamp(x, 0, b.Width - 1), Math.Clamp(y, 0, b.Height - 1)]] };
        Replace(c, zone, moved);
        foreach (var u in b.Units.Where(u => !u.Withdrawn && !Body(u).Dead && Inside(moved, u.X, u.Y) && !before.Contains(u.Id)).ToArray())
            if (card.ZoneSave) ZoneSave(c, u, moved, how);
        RefreshAuras(c);
    }
    // An emanation around its caster follows each step.
    private void Follow(Campaign c, CombatUnit caster)
    {
        foreach (var zone in Board(c).Standard!.Zones.Where(z => z.CasterId == caster.Id && SpellCards.Get(z.SpellId).ZoneFollows).ToArray())
        {
            int n = SpellCards.Get(zone.SpellId).Area!.Size / 5;
            var cells = Block(caster.X - n, caster.Y - n, 2 * n + 1).Where(xy => xy[0] != caster.X || xy[1] != caster.Y).ToArray();
            // Antilife Shell: pushing its edge over a creature it shuts out ends it.
            if (zone.Admits is { } admits && Board(c).Units.FirstOrDefault(u => !u.Withdrawn && !Body(u).Dead && !admits.Contains(u.Id) &&
                    Inside(zone, u.X, u.Y) != cells.Any(xy => xy[0] == u.X && xy[1] == u.Y)) is { } pressed)
            {
                Add(c, "spell_effect", caster.Id, $"{SpellCards.Get(zone.SpellId).Label}的边缘被推到{pressed.Name}身上，法术结束。", target: pressed.Id, displayText: $"{SpellCards.Get(zone.SpellId).Label}破碎了。");
                EndConcentration(c, caster); Sweep(c);
                continue;
            }
            Move(c, zone, cells, -1, -1, "被卷入");
        }
    }
    // Cloudkill rolls away from its caster at the start of the caster's turns.
    private void Drift(Campaign c, CombatUnit caster, StandardZone zone)
    {
        var card = SpellCards.Get(zone.SpellId); int step = card.ZoneDrift / 5;
        int dx = Math.Sign(zone.X - caster.X), dy = Math.Sign(zone.Y - caster.Y);
        if (dx == 0 && dy == 0) dx = 1;
        Add(c, "spell_effect", caster.Id, $"{card.Label}飘离{caster.Name}{card.ZoneDrift}尺。", displayText: $"{card.Label}缓缓飘移。");
        Move(c, zone, zone.Cells.Select(xy => new[] { xy[0] + dx * step, xy[1] + dy * step }).ToArray(), zone.X + dx * step, zone.Y + dy * step, "飘移覆盖");
    }
    // Where a movable area can go now: placements within its move of where it is, other than there.
    private static IEnumerable<(int[][] Cells, int X, int Y)> Shifts(Campaign c, StandardZone zone, SpellCard card)
    {
        // Gust of Wind: a line from its caster is turned to a new direction from where the caster now stands.
        var b = Board(c); var from = card.Area!.Origin == "self" ? Unit(c, zone.CasterId) : new CombatUnit { X = zone.X, Y = zone.Y };
        var here = string.Join(";", zone.Cells.Select(xy => xy[0] + "," + xy[1]));
        return Placements(c, from, card.Area!, card.ZoneMove).Select(x => (x.Cells.Where(xy => CombatGeometry.Inside(b, xy[0], xy[1])).ToArray(), x.X, x.Y))
            .Where(x => x.Item1.Length > 0 && string.Join(";", x.Item1.Select(xy => xy[0] + "," + xy[1])) != here);
    }

    // ── auras (Crusader's Mantle): the effect holds on the caster's side while in the area ──
    private static void RefreshAuras(Campaign c)
    {
        var b = Board(c);
        foreach (var zone in b.Standard!.Zones)
        {
            var card = SpellCards.Get(zone.SpellId);
            if (!card.Aura || b.Units.FirstOrDefault(u => u.Id == zone.CasterId) is not { } caster) continue;
            foreach (var u in b.Units.Where(u => !u.Withdrawn && !Body(u).Dead))
            {
                bool inside = !Opposed(u, caster) && (u.Id == caster.Id || Inside(zone, u.X, u.Y));
                var has = Body(u).Holds.FirstOrDefault(h => h.SourceId == caster.Id && h.Action == card.Id);
                if (inside && has is null) AddHold(c, u, new(caster.Id, card.Id, card.Label, [], "spell", b.Standard.TurnSerial, Mods: card.Effect!.Mods));
                else if (!inside && has is not null) EndHold(c, u, has, $"{u.Name}离开{card.Label}。", "");
            }
        }
    }

    // A ground with a duration wears off at the end of its caster's turns, counted from the turn after its casting (Ice Storm's hail:
    // until the end of the caster's next turn).
    private static void ZonesExpire(Campaign c, CombatUnit u)
    {
        var b = Board(c);
        foreach (var zone in b.Standard!.Zones.Where(z => z.CasterId == u.Id && z.RoundsLeft > 0 && z.Since != b.Standard.TurnSerial).ToArray())
        {
            b.Standard.Zones = zone.RoundsLeft == 1 ? b.Standard.Zones.Where(z => z != zone).ToArray() :
                b.Standard.Zones.Select(z => z == zone ? z with { RoundsLeft = z.RoundsLeft - 1 } : z).ToArray();
            if (zone.RoundsLeft == 1) Add(c, "spell_effect", u.Id, $"{SpellCards.Get(zone.SpellId).Label}的持续时间结束，地面恢复原状。", displayText: $"{SpellCards.Get(zone.SpellId).Label}消失了。");
        }
    }
}
