namespace DiceRealm.Server.Domain;

// The fights this seat took part in (the host: every fight), as ranges of the story's events: the story
// pages tell them apart from the story and read each one on its own.
public sealed record CombatFight(string Id, string Title, int From, int? Through, string Status);

public static class CombatFights
{
    public static CombatFight[] View(Campaign c) => (c.CombatAgentSessions ?? [])
        .Where(s => s.BattleId is not null && (PartyEngine.IsHost(c) || s.Members.Contains(c.ActingActorId)))
        .Select(s => new CombatFight(s.BattleId!, ContentRuntime.FindEncounter(c, s.EncounterId) is { } fight ? Revealed.Fight(c, fight)
            : Revealed.Place(c, s.SceneId), s.StartedVersion, s.Return?.Version, s.Return?.Status ?? (c.Combat?.Id == s.BattleId ? c.Combat!.Status : "active")))
        .ToArray();
}
