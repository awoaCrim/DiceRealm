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

    internal static HarnessCombatHistory Capture(CombatAgentSession session, CombatAgentInput current)
    {
        // Counted, not opened: an input whose run was never made (the server stopped in between) must not end the fight for everybody.
        int own = session.Inputs.TakeWhile(i => i.RunId != current.RunId || i.ActorId != current.ActorId).Count(i => i.ActorId == current.ActorId);
        // Closed battle history arrives as source-addressed data; only the current input's native chain is carried,
        // and that chain alone is bound to its model, so the model may be changed in the middle of a fight.
        return new([], [], [], [], own);
    }

    internal static void Validate(HarnessCombatHistory history)
    {
        if (history.SourceRunIds is not { Length: 0 } || history.Messages is not { Length: 0 } || history.Exchanges is not { Length: 0 } ||
            history.OmittedInputs < 0 || history.ProviderIdentities is null ||
            history.ProviderIdentities.Any(i => i is null || i.Length != 64 || !i.All(char.IsAsciiHexDigit)))
            throw HarnessJson.Conflict("harness_corrupt_run");
    }
}
