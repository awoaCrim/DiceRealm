using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

// Bounded PUBLIC board with source-linked mastery effects. Never send Campaign.StandardCombatFlow or authored
// encounter definitions/conditions/victory effects to the model.
public static class HarnessCombatContext
{
    // Null until this session's own battle has begun: the board of a fight lost or fled before stays on the campaign
    // until then, and told as the present it kills those who have long been brought back.
    // through: the last record a telling covers; what the players did since is not put before its writer.
    public static object? Current(Campaign c, CombatAgentSession session, int? through = null) =>
        StandardCombatEngine.IsStandard(c) && c.Combat!.Id != session.PriorBattleId ? Read(c, through ?? int.MaxValue) : null;
    private static object Read(Campaign c, int through)
    {
        var b = CombatVisibility.Project(c, publicOnly: true)!;
        return new
        {
            mode = StandardCombatEngine.Mode, b.Status, b.Round, b.ActiveActorId, b.Width, b.Height, b.CellFeet,
            geometry = "Flat grid, centre rays, explicit obstacle cells; no inferred height, darkness or hidden units.",
            wait = b.Standard!.Wait,
            units = b.Units.Select(u => new
            {
                u.Id, u.Name, u.Kind, u.Team, u.X, u.Y, u.HitPoints, u.MaxHitPoints, u.ArmorClass,
                u.MovementRemaining, u.ActionAvailable, u.BonusActionAvailable, u.ReactionAvailable, u.Withdrawn,
                u.Standard!.Conditions, u.Standard.TemporaryHitPoints, u.Standard.Dead, u.Standard.Stable, u.Standard.Yielded,
                tether = u.Standard.Tether is { } t ? $"被{t.By}拴着，离开({t.X},{t.Y})最多 {t.Feet} 尺" : null,
                fleeing = StandardCombatEngine.RunsTo(c, u.Id), fledTo = StandardCombatEngine.FledTo(c, u.Id),
                u.Standard.DeathSuccesses, u.Standard.DeathFailures,
                effects = u.Standard.Holds.Select(h => h.Label).ToArray(),
                concentration = u.Team == "party" ? ConcentrationEffects.Current(c, PartyEngine.CharacterFor(c, u.Id)) : null
            }).ToArray(),
            ground = MapTerrain.Drawn(b.Cells, b.Width, b.Height),
            recent = b.Log.Where(e => e.Sequence <= through).TakeLast(8).Select(e => new { e.Sequence, e.Kind, e.ActorId, text = IntentContexts.Bounded(e.Text, 500) }).ToArray(),
            masteries = b.Units.SelectMany(u => u.Standard!.MasteryEffects.Select(e => new
            { targetId = u.Id, e.Kind, e.SourceId, e.TurnEndsRemaining,
                expiry = e.Kind == "vex" ? "source next attack against this target or end of source next turn" : "start of source next turn; Sap consumed on target next attack" })).ToArray()
        };
    }
}
