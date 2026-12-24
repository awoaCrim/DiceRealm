using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

// Provider-side restoration of the independent child session. SDK callback fingerprints
// still cover the untouched current-input transcript; old tools are DATA, never replayed
// through another actor's callbacks. Native parts/signatures travel with their exchange.
public sealed record HarnessCombatHistory(string[] SourceRunIds, HarnessChatMessage[] Messages,
    HarnessModelExchange[] Exchanges, string[] ProviderIdentities, int OmittedInputs);

internal static class HarnessCombatHistories
{

    internal static HarnessCombatHistory Capture(HarnessRunStore store, string campaign, CombatAgentSession session, CombatAgentInput current)
    {
        var previous = session.Inputs.TakeWhile(i => i.RunId != current.RunId || i.ActorId != current.ActorId).ToArray();
        var own = previous.Where(i => i.ActorId == current.ActorId).ToArray();
        foreach (var reference in previous)
        {
            var run = store.Read(campaign, reference.ActorId, reference.RunId) ?? throw HarnessJson.Conflict("harness_corrupt_run");
            if (run.CombatSessionId != session.Id || run.Profile.Hash != session.Profile.Hash || run.IntentId != reference.IntentId || run.ActorId != reference.ActorId)
                throw HarnessJson.Conflict("harness_corrupt_run");
        }
        // Closed battle history arrives as source-addressed data; only the current input's native chain is carried,
        // and that chain alone is bound to its model, so the model may be changed in the middle of a fight.
        return new([], [], [], [], own.Length);
    }

    internal static void Validate(HarnessCombatHistory history)
    {
        if (history.SourceRunIds is not { Length: 0 } || history.Messages is not { Length: 0 } || history.Exchanges is not { Length: 0 } ||
            history.OmittedInputs < 0 || history.ProviderIdentities is null ||
            history.ProviderIdentities.Any(i => i is null || i.Length != 64 || !i.All(char.IsAsciiHexDigit)))
            throw HarnessJson.Conflict("harness_corrupt_run");
    }
}
