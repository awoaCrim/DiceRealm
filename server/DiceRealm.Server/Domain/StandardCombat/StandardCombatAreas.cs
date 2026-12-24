namespace DiceRealm.Server.Domain;

public sealed partial class StandardCombatEngine
{
    private void ResolveAreaSave(Campaign c, StandardCombatStep step)
    {
        var z = Unit(c, step.TargetId); var area = step.Area!; DiceCheck check;
        var card = area.Monster is null ? Card(area.SpellId) : null;
        if (card?.AutoSucceed == "sleepless" && Sleepless(c, z))
        {
            Add(c, "area_save", z.Id, $"{z.Name}不会入睡，自动通过{card.Label}豁免。", target: step.ActorId, displayText: $"{z.Name}不受睡意影响。");
            return;
        }
        // Flesh to Stone: Constructs pass.
        if (card?.AutoSucceed is { Length: > 0 } kind && kind != "sleepless" && Npc(z) && StandardMonsters.Is(BoardCombat.EnemyProfile(c, z), [kind]))
        {
            Add(c, "area_save", z.Id, $"{z.Name}自动通过{card.Label}豁免。", target: step.ActorId, displayText: $"{z.Name}不受{card.Label}影响。");
            return;
        }
        string mode = SaveMode(c, z, area, card);
        if (!Npc(z))
        {
            var ch = PartyEngine.CharacterFor(c, z.Id);
            check = new RulesEngine(dice).SheetTest(ch, new("area-save", area.SpellId, area.Ability, "", 0, true), mode, Lucky(c, z));
            check = check with { Dc = area.Dc, HasDc = true, Success = check.Mode != "automatic-failure" && check.Total >= area.Dc };
        }
        else
        {
            int modifier = StandardMonsters.Save(BoardCombat.EnemyProfile(c, z), area.Ability)!.Value;
            bool automatic = area.Ability is "strength" or "dexterity" && Body(z).Conditions.Any(s => s is "Unconscious" or "Stunned" or "Paralyzed" or "Petrified") ||
                card is { AutoFail.Length: > 0 } && StandardMonsters.Is(BoardCombat.EnemyProfile(c, z), card.AutoFail);
            int[] rolls = automatic ? [] : mode != "normal" ? [Roll(20), Roll(20)] : [Roll(20)]; int die = rolls.Length == 0 ? 0 : mode == "disadvantage" ? rolls.Min() : rolls.Max();
            check = new(area.Ability, area.Monster?.Label ?? area.SpellId, rolls, die, modifier, die + modifier, area.Dc, !automatic && die + modifier >= area.Dc,
                automatic ? "automatic-failure" : mode, Source: BoardCombat.EnemyProfile(c, z).RulesId is null ? "authored" : "XMM", TestKind: "save");
        }
        check = SaveDice(c, z, check);
        if (Npc(z)) check = Legendary(c, z, check);
        if (area.Monster is not null) { MonsterSave(c, step, z, Aided(c, z, check)); return; }
        if (area.CoverBonus > 0)
            check = check with { Modifier = check.Modifier + area.CoverBonus, Total = check.Total + area.CoverBonus,
                Success = check.Mode != "automatic-failure" && check.Total + area.CoverBonus >= area.Dc };
        CardSave(c, step, z, Aided(c, z, check), card!);
    }
    private void AreaSave(Campaign c)
    {
        var step = c.StandardCombatFlow!.Steps[0]; c.StandardCombatFlow.Steps.RemoveAt(0); Board(c).Standard!.Wait = null;
        ResolveAreaSave(c, step);
    }
}
