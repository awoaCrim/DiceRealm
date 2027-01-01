using System.Security.Cryptography;
using System.Text;

namespace DiceRealm.Server.Domain;

public sealed partial class StandardCombatEngine
{
    // Targets lists every creature a spell takes; Move retargets a held mark (Hex, Hunter's Mark); Leap: Chromatic Orb's leap;
    // Sustain: Witch Bolt's later arc; Again: a held spell's casting made again (Call Lightning); Shift: a held area moved (Moonbeam).
    private sealed record CastChoice(string Key, SheetSpellOption Source, string TargetId, int SlotLevel, bool Bonus, int CenterX = -1, int CenterY = -1, string Type = "",
        string[]? Targets = null, bool Move = false, int[][]? Cells = null, bool Leap = false, bool Sustain = false, bool Again = false, bool Shift = false, bool Maintain = false, bool Answer = false, bool Breath = false, bool Dismiss = false);
    private static int SlotLevel(string resource)
    {
        if (MagicItems.ChargeLevel(resource) is > 0 and var charged) return charged;
        for (int n = 1; n <= 9; n++)
            if (resource == AdvancementProjection.SlotName(n) || resource == AdvancementProjection.SlotName(n, true)) return n;
        return 0;
    }
    // One spell slot a turn; a scroll or an item's charges are not slots.
    private static bool SlotTaken(Campaign c, CombatUnit p, string resource) =>
        MagicItems.ChargeLevel(resource) == 0 && SlotLevel(resource) > 0 && Body(p).SlotSpentTurn == Board(c).Standard!.TurnSerial;
    // On the own turn the free object interaction stows and redraws one weapon, so S (and the hand that reaches a material
    // or holds a focus) only needs a truly empty hand for a reaction. The material itself: SpellMaterials.
    private static bool SpellComponents(Campaign c, Character ch, SheetSpellOption s, bool reaction = false) =>
        BuildRuntime.Equipped(ch)
            .Where(e => e?.Kind is "LA" or "MA" or "HA" or "S").All(e => PlayCatalog.EquipmentBlock(ch, e!, true) == "") &&
        (Card(s.SpellId) is not { } card || SpellMaterials.Ready(c, ch, s, card)) &&
        (!reaction || !AdvancementCatalog.Spell(s.SpellId).Needs("S") || ch.BuildMechanics?.Feats.Contains("war-caster") == true || EquipmentLoadout.GestureHand(ch));
    // The spells this unit can cast now: on its own turn (trigger ""), or as a reaction to a trigger ("hit", "damaged")
    // set off by the source creature.
    private static CastChoice[] CastOptions(Campaign c, CombatUnit p, string trigger = "", string sourceId = "")
    {
        if (Npc(p) || !Able(p) || Raging(p)) return [];
        var ch = PartyEngine.CharacterFor(c, p.Id); var b = Board(c); var result = new List<CastChoice>();
        bool innate = InnateSorcery(c, ch), reacting = trigger != "";
        if (reacting && (!p.ReactionAvailable || NoReactions(p))) return [];
        if (!reacting && b.ActiveActorId == p.Id) AddLeapOptions(c, p, ch, result);
        foreach (var s in CharacterPlayEngine.SpellSources(ch).Select(s => innate && s.Source == "class:sorcerer" ? s with { SaveDc = s.SaveDc + 1 } : s).Where(s => (s.Available || NextRay(p, s)) && s.Ability != "" &&
            // The later rays of a casting need no slot, even when it took the last one.
            (s.Resource == "" || s.Remaining > 0 || NextRay(p, s)) && !s.Id.EndsWith("/feature", StringComparison.Ordinal) && !s.Ritual))
        {
            var card = reacting ? Card(s.SpellId) is { Time: "reaction" } r && r.Trigger == trigger ? r : null : Settled(s.SpellId);
            // A casting of a minute or more (Raise Dead, Regenerate) is cast outside a fight.
            if (card is null || card.Time == "long") continue;
            // Flame Blade in hand: its attacks come as the held spell's (no slot).
            if (card.Ready && card.Again != "" && Readied(c, ch, card)) continue;
            int slot = SlotLevel(s.Resource); bool bonus = card.Time == "bonus" && !(card.Ready && Readied(c, ch, card));
            // Later rays of a casting need no further action or slot.
            bool beam = NextRay(p, s);
            if (!SpellComponents(c, ch, s, reacting) || SlotTaken(c, p, s.Resource) && !beam) continue;
            // Silence: no Verbal component.
            if (Spoken(s.SpellId) && Silenced(c, p) || Modded(p, m => m.NoSpells).Any()) continue;
            if (reacting) { AddReactionOptions(c, p, ch, s, card, slot, sourceId, result); continue; }
            if (b.ActiveActorId != p.Id || !beam && (bonus ? !p.BonusActionAvailable : !p.ActionAvailable || p.SurgeAction)) continue;
            AddCardOptions(c, p, ch, s, card, slot, bonus, result);
        }
        if (!reacting) { AddMoveOptions(c, p, ch, result); AddShiftOptions(c, p, ch, result); }
        if (!reacting && b.ActiveActorId == p.Id && p.ActionAvailable && !p.SurgeAction) { AddBreathOptions(c, p, result); AddDismissOptions(c, p, ch, result); }
        // Fount of Moonlight: the glare its holder may answer damage with.
        if (trigger == "damaged" && Unit(c, sourceId) is var source && !source.Withdrawn && Sees(c, p, source))
            foreach (var hold in Body(p).Holds.Where(h => h.SourceId == p.Id && Card(h.Action)?.Answer is { } a && CombatGeometry.Distance(p, source) <= a.Range).DistinctBy(h => h.Action))
                if (CharacterPlayEngine.SpellSources(ch).FirstOrDefault(s => s.SpellId == hold.Action) is { } s)
                    result.Add(new(SpellKey(s.Id, "answer/" + sourceId), s, sourceId, 0, false, Answer: true));
        return result.ToArray();
    }
    private static string SpellKey(string source, string target) => "spell/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source + "|" + target)));
    private static ActionChoice SpellChoice(Campaign c, CastChoice option) => CardChoice(c, option, Card(option.Source.SpellId)!);
    private static void PaySpell(Campaign c, CombatUnit p, CastChoice option)
    {
        var ch = PartyEngine.CharacterFor(c, p.Id); string resource = option.Source.Resource;
        ch = SpellMaterials.Spend(c, ch, option.Source, Card(option.Source.SpellId)!);
        PartyEngine.SetCharacter(c, p.Id, resource == "" ? ch : MagicItems.Spend(ch, resource));
        if (MagicItems.ChargeLevel(option.Source.Resource) == 0 && option.SlotLevel > 0) Body(p).SlotSpentTurn = Board(c).Standard!.TurnSerial;
        Reveal(c, p);
    }
    private void Cast(Campaign c, CombatUnit p, string key)
    {
        var option = CastOptions(c, p).Single(o => o.Key == key); var card = Settled(option.Source.SpellId)!;
        bool beam = NextRay(p, option.Source);
        // Crown of Madness: the action that keeps it.
        if (option.Breath) { Exhale(c, p, option); return; }
        if (option.Dismiss) { Dismiss(c, p, option); return; }
        if (option.Maintain)
        {
            p.ActionAvailable = false; SetTurn(p, t => t with { Maintained = true });
            AddCast(c, p, card, $"{option.Source.Name}：用Magic动作维持控制。", displayText: $"{p.Name}凝神维持「{card.Label}」。");
            return;
        }
        // A held spell made again or moved: no slot, and the action its card names.
        if (option.Again || option.Shift)
        {
            string time = option.Again ? card.Again : card.ZoneMoveTime;
            if (time == "action") p.ActionAvailable = false; else if (time == "bonus") p.BonusActionAvailable = false;
            if (option.Again) SetTurn(p, t => t with { Again = true }); else SetTurn(p, t => t with { Shifted = true });
            CastCard(c, p, option, card, false);
            return;
        }
        if (!option.Leap && !option.Move && !option.Sustain && !beam && !ReadScroll(c, p, option))
        {
            if (option.Bonus) p.BonusActionAvailable = false; else p.ActionAvailable = false;
            return;
        }
        if (card.Darts > 0) { BeginMissiles(c, p, option, card); return; }
        if (option.Leap) { CastCard(c, p, option, card, true); return; }
        if (!option.Move && !option.Sustain && !beam) PaySpell(c, p, option);
        if (beam) Body(p).BeamsRemaining--; else if (option.Bonus) p.BonusActionAvailable = false; else p.ActionAvailable = false;
        CastCard(c, p, option, card, beam);
    }
    // A reaction spell, in the wait its trigger opened.
    // A scroll above the reader's levels: the spellcasting check first; a failure uses the scroll up for nothing.
    private bool ReadScroll(Campaign c, CombatUnit p, CastChoice option)
    {
        var ch = PartyEngine.CharacterFor(c, p.Id);
        var (read, text, check) = MagicItems.ReadCheck(ch, option.Source, Roll);
        if (check is null) return true;
        AddCast(c, p, Card(option.Source.SpellId)!, $"{p.Name}{text}。", check: check, displayText: read ? $"{p.Name}念出{option.Source.Source}上的咒文。" : $"{option.Source.Source}上的字迹化为灰烬，法术没有成形。");
        if (!read) { PartyEngine.SetCharacter(c, p.Id, MagicItems.Spend(ch, option.Source.Resource)); Reveal(c, p); }
        return read;
    }
    private void React(Campaign c, CombatUnit p, CastChoice option)
    {
        if (option.Answer) { Answer(c, p, option); return; }
        if (!ReadScroll(c, p, option)) { p.ReactionAvailable = false; return; }
        PaySpell(c, p, option); p.ReactionAvailable = false;
        CastCard(c, p, option, Card(option.Source.SpellId)!, false);
    }
    // Dragon's Breath: its holder exhales the card's area from itself, at its caster's DC.
    private static void AddBreathOptions(Campaign c, CombatUnit p, List<CastChoice> result)
    {
        foreach (var hold in Body(p).Holds.Where(h => h.Mods?.Breath is [_] && Card(h.Action)?.Breath is not null).DistinctBy(h => h.Action))
        {
            var card = Card(hold.Action)!;
            if (Board(c).Units.FirstOrDefault(u => u.Id == hold.SourceId) is not { } caster || Npc(caster) ||
                CharacterPlayEngine.SpellSources(PartyEngine.CharacterFor(c, caster.Id)).FirstOrDefault(s => s.SpellId == card.Id) is not { } source) continue;
            foreach (var (cells, x, y) in Placements(c, p, card.Breath!.Area, 0))
                result.Add(new(SpellKey(source.Id, "breath/" + p.Id + "/" + string.Join(";", cells.Select(xy => xy[0] + "," + xy[1]))), source, p.Id, 0, false, x, y,
                    Targets: Board(c).Units.Where(u => u.Id != p.Id && !u.Withdrawn && !Body(u).Dead && cells.Any(xy => xy[0] == u.X && xy[1] == u.Y) &&
                        (!Npc(u) || StandardMonsters.Save(BoardCombat.EnemyProfile(c, u), card.Breath.Save) is not null)).Select(u => u.Id).ToArray(),
                    Cells: cells, Breath: true));
        }
    }
    // Dispel Evil and Good: a creature of its types near enough to send home, or a companion to free from their charm or fear.
    private static void AddDismissOptions(Campaign c, CombatUnit p, Character ch, List<CastChoice> result)
    {
        if (ch.Concentration is not { } held || Card(held.SpellId)?.Dismissal is not { } dismissal ||
            CharacterPlayEngine.SpellSources(ch).FirstOrDefault(s => s.SpellId == held.SpellId) is not { } source) return;
        foreach (var z in Board(c).Units.Where(z => !z.Withdrawn && !Body(z).Dead && z.Id != p.Id && CombatGeometry.Distance(p, z) <= dismissal.Range))
            if (Opposed(p, z) && Npc(z) && StandardMonsters.Is(BoardCombat.EnemyProfile(c, z), dismissal.Types) && PresentedTarget(c, p, z) ||
                !Opposed(p, z) && Spellbound(c, z, dismissal.Types).Length > 0)
                result.Add(new(SpellKey(source.Id, "dismiss/" + z.Id), source, z.Id, 0, false, Dismiss: true));
    }
    // The charms and fears on it from creatures of these types.
    private static StandardHold[] Spellbound(Campaign c, CombatUnit z, string[] types) => Body(z).Holds.Where(h => h.Conditions.Any(x => x is "Charmed" or "Frightened") &&
        Board(c).Units.FirstOrDefault(u => u.Id == h.SourceId) is { } from && Npc(from) && StandardMonsters.Is(BoardCombat.EnemyProfile(c, from), types)).ToArray();
    private void Dismiss(Campaign c, CombatUnit p, CastChoice option)
    {
        var card = Card(option.Source.SpellId)!; var dismissal = card.Dismissal!; var z = Unit(c, option.TargetId);
        p.ActionAvailable = false;
        if (!Opposed(p, z))
        {
            foreach (var hold in Spellbound(c, z, dismissal.Types)) EndHold(c, z, hold, $"{card.Label}：{p.Name}解除了{z.Name}身上的{hold.Label}。", $"{z.Name}从{hold.Label}中解脱。");
        }
        else
        {
            var check = OwnSave(c, z, dismissal.Save, option.Source.SaveDc);
            Add(c, "area_save", z.Id, $"{z.Name} / {card.Label}：{dismissal.Save} {RollText(check)} vs DC{option.Source.SaveDc}；" +
                (check.Success ? "成功。" : "失败，被逐回其原本的位面。"), check: check, target: p.Id,
                displayText: check.Success ? $"{z.Name}抵抗了驱逐。" : $"{z.Name}被一股力量扯离了这个世界。");
            if (!check.Success) z.Withdrawn = true;
        }
        Add(c, "spell_effect", p.Id, $"{card.Label}随之结束。", displayText: $"{p.Name}周身的护佑散去。");
        EndConcentration(c, p); Sweep(c);
    }
    private void Exhale(Campaign c, CombatUnit p, CastChoice option)
    {
        var card = Card(option.Source.SpellId)!; var breath = card.Breath!;
        var d = Body(p).Holds.First(h => h.Action == card.Id && h.Mods?.Breath is [_]).Mods!.Breath![0];
        p.ActionAvailable = false;
        var (rolls, total) = RollSpellDice(d.Count, d.Die, d.Bonus, 0);
        var targets = (option.Targets ?? []).Select(id => Unit(c, id)).ToArray();
        Add(c, "spell_effect", p.Id, $"{card.Label}：{p.Name}吐息，{d.Count}d{d.Die} [{string.Join(",", rolls)}] = {total} {d.Type}。目标：" +
            string.Join("、", targets.Where(u => PresentedTarget(c, p, u)).Select(u => u.Name)) + "。", targets: targets.Select(u => u.Id).ToArray(),
            displayText: $"{p.Name}张口喷出吐息。");
        for (int i = 0; i < targets.Length; i++)
            c.StandardCombatFlow!.Steps.Insert(i, new() { Kind = "area-save", ActorId = p.Id, TargetId = targets[i].Id,
                Area = new(card.Id, breath.Save, option.Source.SaveDc, [new(total, d.Type)], breath.Half) });
    }
    // Fount of Moonlight's glare: the creature that hurt the caster saves or takes the card's answer.
    private static void Answer(Campaign c, CombatUnit p, CastChoice option)
    {
        var card = Card(option.Source.SpellId)!; var answer = card.Answer!; var z = Unit(c, option.TargetId);
        p.ReactionAvailable = false;
        Add(c, "combat.react", p.Id, $"{card.Label}：以反应令{z.Name}进行{Ability3(answer.Save)}豁免（DC{option.Source.SaveDc}）。", target: z.Id,
            displayText: $"{p.Name}以「{card.Label}」回敬{z.Name}。");
        c.StandardCombatFlow!.Steps.Insert(0, new() { Kind = "area-save", ActorId = p.Id, TargetId = z.Id,
            Area = new(card.Id, answer.Save, option.Source.SaveDc, [], false, Monster: new(card.Id, card.Label, answer.Effect, [])) });
    }
    private static void EndConcentration(Campaign c, CombatUnit p)
    {
        var ch = PartyEngine.CharacterFor(c, p.Id);
        if (ch.Concentration is null) return;
        PartyEngine.SetCharacter(c, p.Id, ch with { Concentration = null });
        Add(c, "concentration_end", p.Id, p.Name + "不再专注于" + (Card(ch.Concentration.SpellId)?.Label ?? AdvancementCatalog.Spell(ch.Concentration.SpellId).Name) + "。", displayText: p.Name + "结束专注。");
    }
    private void ConcentrationSave(Campaign c, CombatUnit p)
    {
        var step = c.StandardCombatFlow!.Steps[0]; int dc = step.SaveDc;
        var ch = PartyEngine.CharacterFor(c, p.Id);
        var check = new RulesEngine(dice).SheetTest(ch, new("concentration", "Concentration", "constitution", "", 0, true),
            ch.BuildMechanics?.Feats.Contains("war-caster") == true ? "advantage" : "normal", Lucky(c, p));
        check = SaveDice(c, p, check with { Dc = dc, HasDc = true, Success = check.Total >= dc });
        if (Modded(p, m => m.Muddled > 0).FirstOrDefault() is { } muddle)
        {
            int cut = Roll(muddle.Mods!.Muddled);
            check = check with { Total = check.Total - cut, Success = check.Total - cut >= dc, BonusRolls = [.. check.BonusRolls ?? [], -cut] };
        }
        check = Aided(c, p, check);
        Add(c, "concentration_save", p.Id, $"{p.Name}专注CON豁免：{RollText(check)} vs DC{dc}，" + (check.Success ? "保持专注。" : "专注结束。"), check: check,
            displayText: p.Name + "进行专注豁免，" + (check.Success ? "保持了专注。" : "失去专注。"));
        if (!check.Success) EndConcentration(c, p); // the die is read before what it cost
        c.StandardCombatFlow.Steps.RemoveAt(0); Board(c).Standard!.Wait = null;
    }
}
