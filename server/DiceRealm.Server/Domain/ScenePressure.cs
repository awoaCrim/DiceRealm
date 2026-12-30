namespace DiceRealm.Server.Domain;

// Somebody presses the party, waits for an answer or draws near, and nothing has moved for so many rounds. The engine keeps the
// one number; what comes of it is the adventure's and the host's: a robber draws, an innkeeper shows the door, a patrol arrives.
// Where nobody presses the party there is no count at all.
// Whether it moved is not the host's to claim: a host caught in repeating itself believes it moves on all the time. The round counts
// as one that did only when something came of it on record: a check, a thing given up, a way taken, an encounter settled.
public sealed record ScenePressure(string SceneId, int Rounds, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Unsaid = false)
{
    public const string Held = "held", Moved = "moved";
    private const int Patience = 3;

    // What the host says of the round it has just told: held where it stood, moved on, or (null) no such pressure here.
    // settled: something came of the round. One round in which the host says nothing leaves the count as it is, a second ends it.
    public static void Note(Campaign c, string? said, bool settled)
    {
        var open = c.Pressure is { } p && p.SceneId == c.SceneId ? p : null;
        c.Pressure = said is not (Held or Moved) ? open is { Unsaid: false } && !settled ? open with { Unsaid = true } : null
            : said == Moved && settled ? null : new(c.SceneId, (open?.Rounds ?? 0) + 1);
    }
    // What came of it: only what changes how the two sides stand. Everything else on record (goods taken up, stowed or counted, a paper
    // handed out, a thing noticed in passing, a map picked) leaves them as they were, and a kind of record added later does too until it is named here.
    public static bool Settled(PendingIntent intent) => (intent.HarnessSteps ?? []).Any(s => s.Result.Status == "resolved" && (s.Result.Kind is
        "check.resolve" or "travel" or "world.route" or "story.advance" or "encounter.settled" or "party.gear" or "party.condition" or "character.execute" or "spell.record" ||
        s.Result.Kind == "party.pay" && s.Result.Changes.Contains(PartyAwards.Parted) ||
        s.Result.Kind.StartsWith("party.rest.", StringComparison.Ordinal) || ContentRuntime.IsContentKind(s.Result.Kind)));
    // How long it has stood still, once that is long enough to say so; null before that, and where the adventure lets it stand.
    public static int? Due(Campaign c)
    {
        if (c.Pressure is not { } p || p.SceneId != c.SceneId || CombatEngine.InCombat(c)) return null;
        var scene = ContentRuntime.Scene(c); int limit = scene?.Patience ?? (scene?.SafeRest == true ? 0 : Patience);
        return limit > 0 && p.Rounds >= limit ? p.Rounds : null;
    }
}
