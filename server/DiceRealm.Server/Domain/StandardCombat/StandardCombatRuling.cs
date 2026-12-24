namespace DiceRealm.Server.Domain;

// Action: the active member spends their action on it. SaveAbility and SaveDc: the creature may shake it off at once.
// Until: "turn" (the end of its next turn) or "stays" (until the host lifts it, or it is lifted as such a condition is).
public sealed record CombatConditionRequest(string UnitId, string Condition, bool Present, string Cause,
    string? Until = null, bool? Action = null, string? SaveAbility = null, int? SaveDc = null);

// A stunt no rules text covers: sand in the eyes, a curtain pulled over a head, a rope round the legs, and getting free of it.
// Whether it works and what it does is the host's call; the die, the action and the condition are the engine's.
public sealed partial class StandardCombatEngine
{
    public const string RulingAction = "ruling:";
    public Resolution Condition(Campaign c, CombatConditionRequest request)
    {
        static GameException Invalid(string message) => new("invalid_combat_condition", message + "没有改动任何状态。", 409);
        var b = Board(c); string cause = request.Cause?.Trim().TrimEnd('。') ?? "", name = ConditionNames.Name(request.Condition);
        if (b.Status != "active" || b.Standard?.Wait is not null || c.StandardCombatFlow?.Steps.Count > 0)
            throw Invalid("现在不能裁定状态：还有人的反应或豁免没结算完。");
        if (b.Units.FirstOrDefault(u => u.Id == request.UnitId) is not { } unit || unit.Withdrawn || Body(unit).Dead) throw Invalid("unitId 填还在场上、活着的单位。");
        if (!PartyConditions.Told.Contains(request.Condition)) throw Invalid("只能记列出的状态。");
        if (cause.Length is < 1 or > 60 || cause.Any(char.IsControl)) throw Invalid("cause 用一句话写玩家看得见的原因（60 字内）。");
        if (Body(unit).Conditions.Contains(request.Condition) == request.Present) throw Invalid(unit.Name + (request.Present ? "已经是" : "没有") + name + "状态。");
        var actor = Unit(c, b.ActiveActorId); bool spends = request.Action == true;
        if (spends && (Npc(actor) || !actor.ActionAvailable)) throw Invalid(actor.Name + "这个回合没有动作可用了。");
        if (request.SaveAbility is null != request.SaveDc is null || request.SaveAbility is { } a && (!request.Present || !Rules.AbilityNames.Contains(a) || request.SaveDc is < 5 or > 30))
            throw Invalid("豁免要同时写 saveAbility 和 saveDc（5–30），只用在施加状态时。");
        var kept = Body(unit).Holds.Where(h => h.Conditions.Contains(request.Condition)).ToArray();
        if (!request.Present && kept.Any(h => !h.Action.StartsWith(RulingAction, StringComparison.Ordinal))) throw Invalid($"这个{name}由还在持续的效果维持，等它结束或用候选行动解除。");
        if (request.Present && (Npc(unit) && StandardMonsters.ConditionImmune(BoardCombat.EnemyProfile(c, unit), request.Condition) || Prevented(c, unit, actor, request.Condition)))
            throw Invalid($"{unit.Name}不会陷入{name}。");
        int before = b.LogSequence;
        if (spends) actor.ActionAvailable = false;
        var check = request.SaveAbility is { } ability ? OwnSave(c, unit, ability, request.SaveDc!.Value, magic: false) : null;
        string by = spends ? actor.Id : unit.Id, cost = spends ? $"（{actor.Name}用去动作）" : "";
        if (!request.Present)
        {
            Body(unit).Holds = [.. Body(unit).Holds.Except(kept)];
            RemoveCondition(c, unit, request.Condition);
            Add(c, "ruling", by, $"{unit.Name}解除{name}：{cause}{cost}。", target: unit.Id, displayText: $"{unit.Name}解除{name}：{cause}。");
        }
        else if (check?.Success == true)
            Add(c, "area_save", unit.Id, $"{unit.Name}：{request.SaveAbility} {RollText(check)} vs DC{request.SaveDc}；成功，没有陷入{name}：{cause}{cost}。", check: check, target: actor.Id,
                displayText: $"{unit.Name}躲过了：{cause}。");
        else
        {
            if (check is not null) Add(c, "area_save", unit.Id, $"{unit.Name}：{request.SaveAbility} {RollText(check)} vs DC{request.SaveDc}；失败。", check: check, target: actor.Id, displayText: $"{unit.Name}没能躲过。");
            if (request.Condition == "Prone") Prone(c, unit);
            else if (request.Until == "turn")
                AddHold(c, unit, new(unit.Id, RulingAction + request.Condition, cause, [request.Condition], "target-turn-end", b.Standard!.TurnSerial));
            else { Body(unit).Conditions = [.. Body(unit).Conditions, request.Condition]; SyncCharacter(c, unit); }
            if (Incapacitated(unit) && !Npc(unit) && PartyEngine.CharacterFor(c, unit.Id).Concentration is not null) EndConcentration(c, unit);
            Add(c, "ruling", by, $"{unit.Name}陷入{name}：{cause}{(request.Until == "turn" ? "，至其下回合结束" : "")}{cost}。", target: unit.Id, displayText: $"{unit.Name}陷入{name}：{cause}。");
        }
        SweepHolds(c);
        BoardCombat.Commit(c);
        return Result(c, "combat.condition", before);
    }
}
