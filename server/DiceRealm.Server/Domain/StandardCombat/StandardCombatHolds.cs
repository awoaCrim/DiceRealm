namespace DiceRealm.Server.Domain;

// What spells leave on the board between their steps: the ground a concentration spell changes, the saves a held
// creature makes on its own, and breaking free. The effects themselves live in holds (StandardSpellCards).
public sealed partial class StandardCombatEngine
{
    private static bool Concentrates(Campaign c, string casterId, string spellId) => Board(c).Units.Any(u => u.Id == casterId && !Npc(u)) &&
        ConcentrationEffects.Has(c, PartyEngine.CharacterFor(c, casterId), spellId);
    private static bool Restrained(CombatUnit u) => Body(u).Conditions.Contains("Restrained");
    // Its checks and saves with the ability (Reduce's too, which leaves its attack rolls alone).
    private static bool Hindered(CombatUnit u, string ability) => Modded(u, m => (m.Hindered ?? []).Contains(ability) || (m.Unfavored ?? []).Contains(ability)).Any();
    private static void Sweep(Campaign c)
    {
        var b = Board(c);
        b.Standard!.Zones = b.Standard.Zones.Where(z => z.RoundsLeft > 0 || Concentrates(c, z.CasterId, z.SpellId)).ToArray();
        SweepHolds(c);
        Dismiss(c);
    }

    // Creatures that don't sleep (elves) or are immune to Exhaustion succeed automatically against Sleep.
    private static bool Sleepless(Campaign c, CombatUnit u) => Npc(u) && StandardMonsters.ConditionImmune(BoardCombat.EnemyProfile(c, u), "Exhaustion") ||
        !Npc(u) && PartyEngine.CharacterFor(c, u.Id).Species is { } species && species.Contains("elf", StringComparison.OrdinalIgnoreCase);

    // Restrained: Disadvantage on DEX saves. Advantage for a Large or larger creature (Ensnaring Strike), or against a
    // spell that gives it when the target is fighting the caster's side (Charm Person) — always, in combat.
    private static string SaveMode(Campaign c, CombatUnit z, StandardAreaHit area, SpellCard? card)
    {
        // Magic Resistance: Advantage on saves against spells.
        bool advantage = SaveAdvantage(c, z, area.Ability) || Favored(z, area.Ability, card?.Effect?.Conditions ?? area.Monster?.Effect.Conditions) ||
            card?.SaveAdvantage == "fighting" || card?.SaveAdvantage == "large" && Npc(z) && StandardMonsters.Larger(BoardCombat.EnemyProfile(c, z)) ||
            area.Monster is null && (Features(c, z)?.MagicResistance == true || Modded(z, m => m.Spellguard).Any());
        bool disadvantage = area.Ability == "dexterity" && Restrained(z) || Hindered(z, area.Ability) ||
            card is { SaveWorse.Length: > 0 } && Npc(z) && StandardMonsters.Is(BoardCombat.EnemyProfile(c, z), card.SaveWorse);
        return advantage == disadvantage ? "normal" : advantage ? "advantage" : "disadvantage";
    }

    // A save the creature makes on its own, outside an area step: monsters by their save, players by the sheet.
    // magic: a spell's save, which Magic Resistance meets with Advantage; advantage: the effect itself gives it.
    private DiceCheck OwnSave(Campaign c, CombatUnit u, string ability, int dc, bool magic = true, bool advantage = false)
    {
        DiceCheck check;
        advantage |= Favored(u, ability) || Frenzied(c, u) || magic && Modded(u, m => m.Spellguard).Any(); bool disadvantage = Hindered(u, ability);
        if (!Npc(u))
        {
            string mode = advantage == disadvantage ? "normal" : advantage ? "advantage" : "disadvantage";
            check = new RulesEngine(dice).SheetTest(PartyEngine.CharacterFor(c, u.Id), new("spell-save", ability, ability, "", 0, true), mode);
            check = check with { Dc = dc, HasDc = true, Success = check.Total >= dc };
        }
        else
        {
            int modifier = StandardMonsters.Save(BoardCombat.EnemyProfile(c, u), ability) ?? 0;
            advantage |= magic && Features(c, u)?.MagicResistance == true;
            string mode = advantage == disadvantage ? "normal" : advantage ? "advantage" : "disadvantage";
            int[] rolls = mode == "normal" ? [Roll(20)] : [Roll(20), Roll(20)]; int roll = mode == "disadvantage" ? rolls.Min() : rolls.Max();
            check = new(ability, ability, rolls, roll, modifier, roll + modifier, dc, roll + modifier >= dc, mode, TestKind: "save");
        }
        check = SaveDice(c, u, check);
        return Npc(u) ? Legendary(c, u, check) : check;
    }

    // ── breaking free: an action's STR (Athletics) check against the spell save DC ──
    // A spell hold whose card allows it: by the creature itself, or one within its reach.
    private static StandardHold? Bond(CombatUnit u) => Body(u).Holds.FirstOrDefault(h => SpellCards.All.TryGetValue(h.Action, out var card) && card.Escape != "");
    private static IEnumerable<ActionChoice> EscapeChoices(Campaign c, CombatUnit p)
    {
        if (Grip(p) is { } held && Unhindered(p) && p.MovementRemaining >= 5)
            yield return Choice("combat.escape", "grapple", "挣脱 / " + held.Label, p.Name, "5尺移动", "自由行动：自动挣脱擒抱。");
        if (!p.ActionAvailable) yield break;
        if (Grip(p) is { } grip && !Unhindered(p))
            yield return Choice("combat.escape", "grapple", "挣脱 / " + grip.Label, p.Name, "1动作",
                $"STR（运动）或DEX（杂技）检定对DC{grip.EscapeDc}，取较高者；成功则不再受擒。");
        var b = Board(c);
        foreach (var u in b.Units.Where(u => !Enemy(u) && !Body(u).Dead && (u.Id == p.Id || CombatGeometry.Reach(b, p, u))))
        {
            if (Bond(u) is not { } hold) continue;
            string escape = SpellCards.Get(hold.Action).Escape;
            if (escape == "shake" ? u.Id == p.Id : u.Id != p.Id && escape != "reach") continue;
            if (escape == "save" && u.Id != p.Id) continue;
            yield return escape == "save" ? Choice("combat.escape", u.Id, "定神 / " + hold.Label, u.Name, "1动作", $"重复{Ability3(hold.Ability)}豁免（DC{hold.Dc}），成功则结束。")
                : escape == "shake"
                ? Choice("combat.escape", u.Id, "摇醒" + u.Name + " / " + hold.Label, u.Name, "1动作", $"{u.Name}从{hold.Label}中回过神来，无需检定。")
                : Choice("combat.escape", u.Id, (u.Id == p.Id ? "挣脱" : "帮" + u.Name + "挣脱") + " / " + hold.Label, u.Name, "1动作",
                    $"STR（运动）检定对DC{hold.Dc}，成功则{(u.Id == p.Id ? "你" : u.Name)}不再被束缚。");
        }
    }
    private void Escape(Campaign c, CombatUnit p, CombatUnit u)
    {
        var hold = Bond(u)!; p.ActionAvailable = false; int dc = hold.Dc; string label = hold.Label;
        if (SpellCards.Get(hold.Action).Escape == "save") { RepeatSave(c, u, hold); return; }
        if (SpellCards.Get(hold.Action).Escape == "shake")
        {
            EndHold(c, u, hold, $"{p.Name}摇醒{u.Name}，{label}对其结束。", $"{p.Name}把{u.Name}摇醒了。");
            return;
        }
        DiceCheck check;
        if (Npc(p))
        {
            int modifier = StandardMonsters.Skill(BoardCombat.EnemyProfile(c, p), "athletics", "strength"); int roll = Roll(20);
            if (Hindered(p, "strength")) { int other = Roll(20); roll = Math.Min(roll, other); }
            check = new("strength", "Athletics", Hindered(p, "strength") ? [roll, roll] : [roll], roll, modifier, roll + modifier, dc, roll + modifier >= dc, Hindered(p, "strength") ? "disadvantage" : "normal");
        }
        else
        {
            check = new RulesEngine(dice).SheetTest(PartyEngine.CharacterFor(c, p.Id), new("escape", "Athletics", "strength", "Athletics", 0, true), Hindered(p, "strength") ? "disadvantage" : "normal");
            check = CheckDice(c, p, check with { Dc = dc, HasDc = true, Success = check.Total >= dc });
        }
        Add(c, "combat.escape", p.Id, $"{p.Name}为{u.Name}挣脱{label}：STR（运动）{RollText(check)} vs DC{dc}；" +
            (check.Success ? "成功，不再被束缚。" : "失败，仍被束缚。"), check: check, target: u.Id,
            displayText: check.Success ? $"{u.Name}挣脱了束缚。" : $"{u.Name}没能挣脱。");
        if (check.Success) EndHold(c, u, hold, $"{u.Name}挣脱{label}。", "");
    }
}
