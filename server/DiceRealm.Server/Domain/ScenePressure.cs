namespace DiceRealm.Server.Domain;

// Somebody presses the party, waits for an answer or draws near, and nothing has moved for so many rounds. The engine keeps the
// one number; what comes of it is the adventure's and the host's: a robber draws, an innkeeper shows the door, a patrol arrives.
// Where nobody presses the party there is no count at all.
// Whether it moved is not the host's to claim: a host caught in repeating itself believes it moves on all the time. The round counts
// as one that did only when something came of it on record: a check, a thing given up, a way taken, an encounter settled.
// Unsaid: last round the host called it over, and nothing on record bore that out.
public sealed record ScenePressure(string SceneId, int Rounds, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Unsaid = false)
{
    public const string Held = "held", Moved = "moved", Over = "over";
    private const int Patience = 3;

    // What the host says of the round it has just told: held where it stood, moved on, or over. settled: something came of the round.
    // A field left out is forgotten, not an answer: the count stays as it is. Called over with nothing to show for it, it takes the
    // host's word the second time running.
    public static void Note(Campaign c, string? said, bool settled)
    {
        var open = c.Pressure is { } p && p.SceneId == c.SceneId ? p : null;
        c.Pressure = said switch
        {
            Held => new(c.SceneId, (open?.Rounds ?? 0) + 1),
            Moved when !settled => new(c.SceneId, (open?.Rounds ?? 0) + 1),
            Over when open is { Unsaid: false } && !settled => open with { Unsaid = true },
            null when !settled => open,
            _ => null
        };
    }
    // Looking a thing over or calling something to mind leaves whoever presses the party where they stand, however well it goes.
    private static readonly string[] Looking = ["Perception", "Investigation", "Insight", "Arcana", "History", "Nature", "Religion", "Medicine"];
    // What came of it: only what changes how the two sides stand. Everything else on record (goods taken up, stowed or counted, a paper
    // handed out, a thing noticed in passing, a map picked) leaves them as they were, and a kind of record added later does too until it is named here.
    public static bool Settled(PendingIntent intent) => (intent.HarnessSteps ?? []).Any(s => s.Result.Status == "resolved" && (s.Result.Kind is
        "travel" or "world.route" or "story.advance" or "encounter.settled" or "party.gear" or "party.condition" or "character.execute" or "spell.record" ||
        s.Result.Kind == "check.resolve" && !Looking.Contains(s.Result.Check?.Skill) ||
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
