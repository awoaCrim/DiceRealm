namespace DiceRealm.Server.Domain;

// What a creature stands under that is not a condition: a stance it took, a spell on it. Boon: its own side's doing.
public sealed record CombatMark(string Id, string Label, bool Boon);

public sealed partial class StandardCombatEngine
{
    // hidden: a source the readers may not know of; what it laid is left out rather than half told.
    public static CombatMark[] Marks(Campaign c, CombatUnit u, Func<string, bool> hidden)
    {
        if (u.Standard is not { Dead: false } body) return [];
        var marks = new List<CombatMark>();
        if (body.Fleeing is not null && !u.Withdrawn) marks.Add(new("fleeing", "正在逃跑", false));
        if (body.Tether is not null) marks.Add(new("tethered", "拴着", false));
        if (u.Dodging) marks.Add(new("dodge", "闪避中", true));
        if (u.Disengaging) marks.Add(new("disengage", "撤离中", true));
        if (body.RageTurnEnds > 0) marks.Add(new("rage", "狂暴", true));
        if (body.Turn?.Reckless == true) marks.Add(new("reckless", "鲁莽攻击", true));
        if (body.Turn?.SteadyAim == true) marks.Add(new("steady-aim", "稳定瞄准", true));
        if (body.Readied) marks.Add(new("ready", "准备攻击", true));
        // A hold with conditions shows as those conditions.
        foreach (var hold in body.Holds.Where(h => h.Conditions.Length == 0 && h.Label != "" && !hidden(h.SourceId)))
            marks.Add(new(hold.Action, hold.Label, Board(c).Units.FirstOrDefault(x => x.Id == hold.SourceId) is { } from && (from.Id == u.Id || !Opposed(from, u))));
        // What lasts on the sheet rather than the board: a bard's die, innate sorcery. A timed condition shows as the condition.
        if (!Npc(u))
            foreach (var effect in PartyEngine.CharacterFor(c, u.Id).Effects ?? [])
                if (effect.Hold is null && !effect.Id.Contains('/')) marks.Add(new(effect.Id, effect.Name, true));
        return marks.DistinctBy(m => m.Id).ToArray();
    }
    // A casting, its spell's name kept for whoever draws it.
    private static void AddCast(Campaign c, CombatUnit p, SpellCard card, string text, DiceCheck? check = null, string? target = null, string[]? targets = null, string displayText = "") =>
        Add(c, "combat.cast", p.Id, text, check: check, target: target, targets: targets, displayText: displayText, cue: new(card.Id, card.Label, true));
}
