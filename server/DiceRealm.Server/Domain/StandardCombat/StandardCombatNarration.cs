namespace DiceRealm.Server.Domain;

// What the fight has settled and what the host has told of it run apart: play never waits for the telling, and each telling
// covers the records it was shown, the later ones being told next.
public sealed partial class StandardCombatEngine
{
    public static bool NarrationPending(Campaign c) => c.StandardCombatFlow?.NarratedThrough is { } through &&
        c.Combat is { } battle && battle.LogSequence > through;

    // How far the log may be told: a turn is told once it has passed, whole, with the foes' turns that follow it. What a turn
    // stops for (a reaction, a save, a hit's rider, missiles to share out) is told with how that turn goes on.
    public static int NarratableThrough(Campaign c)
    {
        var b = c.Combat!;
        if (b.Status != "active") return b.LogSequence;
        if (b.Units.Any(u => u.Id == b.ActiveActorId && !Npc(u) && u.HitPoints > 0))
            return b.Log.LastOrDefault(e => e.Kind == "turn" && e.ActorId == b.ActiveActorId)?.Sequence ?? 0;
        // One down at 0 HP has no turn going on: what its death save brought is told at once.
        return b.Standard?.Wait is { Kind: not "death" } ? 0 : b.LogSequence;
    }
    // Turns passed without a deed are no beat of their own; they go with the next one.
    public static bool NarrationDue(Campaign c) => c.StandardCombatFlow?.NarratedThrough is { } through && c.Combat is { } b && NarratableThrough(c) is var last &&
        (b.Status != "active" ? last > through : b.Log.Any(e => e.Sequence > through && e.Sequence <= last && e.Kind is not ("turn" or "combat.end_turn")));

    // Adopt pacing only for a newly accepted input; never replay or renarrate old logs.
    public static void EnableNarration(Campaign c)
    {
        if (c.StandardCombatFlow is { } flow && c.Combat is { Status: "active" } battle)
            flow.NarratedThrough ??= battle.LogSequence;
    }

    // through: the last record the teller was shown; what came after it is still to be told.
    public static void AcknowledgeNarration(Campaign c, int? through = null)
    {
        if (c.StandardCombatFlow?.NarratedThrough is { } told)
            c.StandardCombatFlow.NarratedThrough = Math.Max(told, Math.Min(through ?? Board(c).LogSequence, Board(c).LogSequence));
    }
    // Records after this one are no story beat of their own; anything earlier still to be told keeps them with it.
    private static void PassOver(Campaign c, int before)
    {
        if (c.StandardCombatFlow?.NarratedThrough == before) AcknowledgeNarration(c);
    }
}
