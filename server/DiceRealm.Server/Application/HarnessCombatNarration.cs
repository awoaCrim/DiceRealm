using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public sealed partial class GameService
{
    // What this telling covers: a turn's telling stops where the turn still being played begins; the words a fight began with
    // are told with everything settled so far.
    private static HarnessCombatNarration? CombatNarration(Campaign c, bool command)
    {
        if (c.StandardCombatFlow?.NarratedThrough is not { } through) return null;
        int last = command ? Math.Max(through, StandardCombatEngine.NarratableThrough(c)) : c.Combat!.LogSequence;
        return new(last > through,
            CombatVisibility.ProjectLog(c, c.Combat!.Log.Where(e => e.Sequence > through && e.Sequence <= last), publicOnly: true)
                .Select(e => new HarnessCombatBeat(e.Sequence, e.ActorId, e.Kind, e.Text,
                    c.Combat.Log.Single(original => original.Sequence == e.Sequence).Audience is null ? "public" : "actor", e.Feet)).ToArray(), last,
            command ? SpokenInFight(c, through, last) : null);
    }
    // What the players said to have these things done: the words had no telling of their own.
    private static HarnessSpoken[]? SpokenInFight(Campaign c, int told, int last)
    {
        var typed = CombatAgentSessions.Current(c)?.Inputs.Where(i => i.Command is null).Select(i => i.IntentId).ToHashSet(StringComparer.Ordinal) ?? [];
        var words = c.PendingIntents.Where(i => typed.Contains(i.Id) && i.Narrative.Length == 0 && !i.PrivateRoot &&
                i.HarnessSteps?.Any(s => s.Result.CombatLog?.Any(l => l.Sequence > told && l.Sequence <= last) == true) == true)
            .Select(i => new HarnessSpoken(PartyEngine.CharacterFor(c, i.ActorId).Name, i.Text)).ToArray();
        return words.Length == 0 ? null : words;
    }

    // Deeds clicked on the board in the turn still going on, before its player opened their mouth: whoever answers the words writes
    // them too, and the turn's own telling begins after them. Null while an earlier turn still waits for its telling.
    private static HarnessCombatNarration? DoneThisTurn(Campaign c)
    {
        if (c.StandardCombatFlow?.NarratedThrough is not { } through || c.Combat is not { Status: "active" } b || b.ActiveActorId != c.ActingActorId ||
            StandardCombatEngine.NarratableThrough(c) is var began && b.Log.Any(e => e.Sequence > through && e.Sequence < began && e.Kind is not ("turn" or "combat.end_turn"))) return null;
        return CombatNarration(c, command: false) is { Pending: true } done && done.Records.Any(r => r.Audience == "public" && r.Kind != "turn") ? done : null;
    }

    // A blow struck with words that want an answer is told in that answer, once: its last record. Null: this input struck none, or
    // something that happened before it still waits for its own telling, and the turn is told whole.
    private static int? ToldAlong(Campaign c, PendingIntent intent)
    {
        if (c.StandardCombatFlow?.NarratedThrough is not { } through) return null;
        var own = (intent.HarnessSteps ?? []).SelectMany(s => s.Result.CombatLog ?? []).Select(l => l.Sequence).Where(s => s > through).ToHashSet();
        return own.Count == 0 || c.Combat!.Log.Any(l => l.Sequence > through && l.Sequence < own.Max() && !own.Contains(l.Sequence) &&
            l.Kind is not ("turn" or "combat.end_turn")) ? null : own.Max();
    }
    // A fight's words are carried out and told with their turn. Only the input the fight began with tells what it led to itself:
    // initiative, and the foes that were quicker.
    private static bool Tells(Campaign c, CombatAgentSession session, CombatAgentInput input) => input.Command is not null ||
        !CombatEngine.InCombat(c) && session.BattleId is null || input.AcceptedVersion < Began(c);
    private static int Began(Campaign c) =>
        c.Events.LastOrDefault(e => e.Resolution?.CombatLog?.Any(l => l.Sequence == 1) == true)?.Sequence ?? 0;

    private static bool HasCombatNarrationWork(Campaign c) =>
        CombatAgentSessions.Current(c) is { Phase: "active" } session && session.Members.Contains(c.ActingActorId) && StandardCombatEngine.NarrationPending(c);

    // Something the host owes a telling of by itself, with no player's words asking for it.
    private static bool CombatNarrationDue(Campaign c) => HasCombatNarrationWork(c) && StandardCombatEngine.NarrationDue(c);

    // The host's ruling on a will to fight: a foe gives up (combat.yield), or both sides stop (combat.truce).
    private Resolution RuleInCombat(Campaign c, string runId, string input, Func<Resolution> ruling)
    {
        ContextualRolls.RequireNoPending(c);
        var (intent, root) = HarnessRoot(c, runId, input);
        var before = ActivityRecords.Capture(c);
        long elapsed = c.ElapsedSeconds;
        var result = ruling() with { IntentId = intent.Id };
        var origin = IntentOrigin(c, intent) with { Changes = ActivityRecords.Changes(before, c), ElapsedSecondsBefore = elapsed };
        RecordIntent(c, intent, result, root ? "intent.request" : result.Kind, origin: origin);
        ActionUnderstanding.Complete(c, result, origin);
        return result;
    }
}
