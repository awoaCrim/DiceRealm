namespace DiceRealm.Server.Domain;

public sealed record PartyConditionRequest(string[] ActorIds, string Condition, bool Present, string Cause);

// What the story does to a member's body outside a fight, and undoes again: bound, blindfolded, drugged. The host judges
// that it happened; from here on it is a condition like any other, on the sheet, on the board and in the next fight.
public static class PartyConditions
{
    // Unconscious comes with 0 Hit Points and Grappled needs a grappler: neither is the story's to hand out.
    public static readonly string[] Told = ["Restrained", "Blinded", "Deafened", "Poisoned", "Frightened", "Charmed", "Incapacitated", "Prone"];

    public static bool Bound(Character ch) => ch.Conditions.Any(x => x is "Restrained" or "Grappled");
    // Nobody can lift a hand: whoever holds them decides where they go.
    public static bool Captive(Campaign c)
    {
        var living = PartyEngine.Characters(c).Where(p => !GameLifecycle.Dead(c, p.Id)).Select(p => p.Character).ToArray();
        return living.Any(Bound) && living.All(ch => Bound(ch) || ch.HitPoints <= 0);
    }

    public static Resolution Set(Campaign c, PartyConditionRequest request)
    {
        string cause = request.Cause?.Trim() ?? "";
        if (CombatEngine.InCombat(c)) throw Invalid("战斗里的状态由战斗结算。");
        if (cause.Length is < 1 or > 60 || cause.Any(char.IsControl)) throw Invalid("cause 用一句话写玩家看得见的原因（60 字内）。");
        if (!Told.Contains(request.Condition)) throw Invalid("只能记列出的状态。");
        if (request.ActorIds is not { Length: >= 1 and <= 6 } ids || ids.Distinct().Count() != ids.Length ||
            ids.Any(id => !PartyEngine.Characters(c).Any(p => p.Id == id) || GameLifecycle.Dead(c, id)))
            throw Invalid("actorIds 填队伍里活着的角色，不重复。");
        var changing = ids.Where(id => PartyEngine.CharacterFor(c, id).Conditions.Contains(request.Condition) != request.Present).ToArray();
        string name = ConditionNames.Name(request.Condition);
        if (changing.Length == 0) throw Invalid(request.Present ? $"他们已经是{name}状态。" : $"他们没有{name}状态。");
        // A spell or feature that still holds it ends by its own rules.
        if (!request.Present && changing.Any(id => (PartyEngine.CharacterFor(c, id).Effects ?? []).Any(e => e.Hold?.Conditions.Contains(request.Condition) == true)))
            throw Invalid($"这个{name}由还在持续的效果维持，等它结束或用候选行动解除。");
        foreach (var id in changing)
        {
            var ch = PartyEngine.CharacterFor(c, id);
            PartyEngine.SetCharacter(c, id, request.Present ? ch with { Conditions = [.. ch.Conditions, request.Condition] }
                : ch with { Conditions = [.. ch.Conditions.Where(x => x != request.Condition)],
                    Effects = ch.Effects?.Where(e => e.Id != ExplorationHarm.TimedCondition + request.Condition).ToArray() });
        }
        CharacterEngine.Sync(c);
        string who = string.Join("、", changing.Select(id => PartyEngine.CharacterFor(c, id).Name));
        return new("resolved", "party.condition", $"{who}{(request.Present ? "陷入" : "解除")}{name}：{cause.TrimEnd('。')}。", null,
            changing.Select(id => "character:" + PartyEngine.CharacterFor(c, id).Id).ToArray());
    }
    private static GameException Invalid(string message) => new("invalid_party_condition", message + "没有改动任何状态。");
}
