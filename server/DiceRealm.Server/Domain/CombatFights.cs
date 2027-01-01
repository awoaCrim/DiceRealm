namespace DiceRealm.Server.Domain;

// The fights this seat took part in (the host: every fight), as ranges of the story's events: the story
// pages tell them apart from the story and read each one on its own. Talk: where the words began that ended
// it, when words did; what was agreed there is the story's, not the fight's.
public sealed record CombatFight(string Id, string Title, int From, int? Through, string Status,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Talk = null);

public static class CombatFights
{
    public static CombatFight[] View(Campaign c) => (c.CombatAgentSessions ?? [])
        .Where(s => s.BattleId is not null && (PartyEngine.IsHost(c) || s.Members.Contains(c.ActingActorId)))
        .Select(s => new CombatFight(s.BattleId!, ContentRuntime.FindEncounter(c, s.EncounterId) is { } fight
            ? Revealed.Fight(c, fight, units: [.. s.Return?.Units?.Select(u => u.Id) ?? (c.Combat?.Id == s.BattleId ? c.Combat!.Units.Select(u => u.Id) : [])])
            : Revealed.Place(c, s.SceneId), s.StartedVersion, s.Return?.Version, s.Return?.Status ?? (c.Combat?.Id == s.BattleId ? c.Combat!.Status : "active"),
            s.Return is { } over ? Talk(c.Events, s.StartedVersion, over.Version) : null))
        .ToArray();

    // Both sides stopping, or somebody giving up, after the last thing done in the fight: from the first words said since.
    public static int? Talk(IEnumerable<GameEvent> events, int from, int through)
    {
        var span = events.Where(e => e.Sequence > from && e.Sequence <= through).OrderBy(e => e.Sequence).ToArray();
        bool Settles(GameEvent e) => e.Resolution?.CombatLog?.Any(l => l.Kind is "truce" or "yield") == true;
        int last = span.LastOrDefault(e => e.Resolution?.CombatLog is { Length: > 0 } && !Settles(e))?.Sequence ?? from;
        var since = span.Where(e => e.Sequence > last).ToArray();
        return since.Any(Settles) ? since.FirstOrDefault(e => e.Kind == "intent.request" && e.Origin is { Input.Length: > 0 })?.Sequence : null;
    }
}
