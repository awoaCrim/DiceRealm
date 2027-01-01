namespace DiceRealm.Server.Domain;

// Frozen playback facts only: the name as well, since the next fight's board no longer knows who fought this one. They never drive combat rules or continuation steps.
// Cue: the spell a casting was, for the page to name over its caster.
public sealed record CombatEntryPresentation(string CombatId, string Text, string ActiveActorId, CombatUnitMoment[] Units,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] CombatMark? Cue = null);
public sealed record CombatUnitMoment(string Id, int X, int Y, int HitPoints, int TemporaryHitPoints,
    string[] Conditions, bool Dead, bool Stable, bool Withdrawn,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] CombatMark[]? Marks = null,
    // How a foe looks, in a player's own projection only.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Wound = null,
    // What this record took from a foe's Hit Points or gave back: said aloud at the table, and kept with the record, so that a fight
    // long over still tells who dealt what.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Change = null);

// What anyone at the table sees of a creature's Hit Points: Bloodied is the rules' own mark (half or less), the rest is its looks.
public static class Wounds
{
    public const string Unhurt = "unhurt", Hurt = "hurt", Bloodied = "bloodied", Down = "down";
    public static string Of(int hitPoints, int maxHitPoints) => hitPoints <= 0 ? Down : hitPoints >= maxHitPoints ? Unhurt : hitPoints * 2 <= maxHitPoints ? Bloodied : Hurt;
}

internal static class CombatPresentation
{
    internal static string[] Involved(string actor, string? target, string[]? targets) =>
        new[] { actor, target }.Concat(targets ?? []).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();

    internal static string[]? Audience(Campaign c, IEnumerable<string> involved)
    {
        string[]? audience = null;
        foreach (string id in involved)
        {
            if (c.Combat!.Units.FirstOrDefault(u => u.Id == id) is { } hiding && StandardCombatEngine.Lurks(hiding))
            {
                var found = StandardCombatEngine.FoundBy(hiding);
                audience = audience is null ? found : audience.Intersect(found).ToArray();
            }
            var entity = Entity(c, id);
            if (entity?.Appearance.Visibility != "gm") continue;
            var known = EncounterConcealment.Find(c, entity.Id)?.KnownActors ?? [];
            audience = audience is null ? known.ToArray() : audience.Intersect(known).ToArray();
        }
        return audience;
    }

    internal static CombatEntryPresentation Capture(Campaign c, string text, string[] involved, string[]? audience, CombatMark? cue = null)
    {
        var b = c.Combat!;
        var active = b.Units.FirstOrDefault(u => u.Id == b.ActiveActorId);
        var entity = active is null ? null : Entity(c, active.Id);
        // An unrelated hidden turn must not leak through an otherwise public damage/save.
        // Decide once here, never from the viewer's later knowledge of that combatant.
        bool showActive = active is not null && (!StandardCombatEngine.Lurks(active) || involved.Contains(active.Id) || audience is not null && audience.All(id => !StandardCombatEngine.LurksFrom(active, id))) && (entity is null || entity.Appearance.Visibility != "gm" || involved.Contains(active.Id) ||
            audience is not null && audience.All(id => (EncounterConcealment.Find(c, entity.Id)?.KnownActors ?? []).Contains(id)));
        var units = involved.Select(id => b.Units.FirstOrDefault(u => u.Id == id)).OfType<CombatUnit>().Select(u =>
        {
            var character = u.Standard is null && u.Team != "enemy" ? PartyEngine.CharacterFor(c, u.Id) : null;
            var conditions = (u.Standard?.Conditions ?? character?.Conditions ?? []).ToArray();
            return new CombatUnitMoment(u.Id, u.X, u.Y, u.HitPoints,
                u.Standard?.TemporaryHitPoints ?? character?.TemporaryHitPoints ?? 0,
                conditions, u.Standard?.Dead ?? conditions.Contains("Dead"), u.Standard?.Stable ?? false, u.Withdrawn, u.Name,
                StandardCombatEngine.Marks(c, u, id => !involved.Contains(id) && (Lurks(c, id) || Entity(c, id)?.Appearance.Visibility == "gm")),
                Change: u.Team == "enemy" && b.Log.SelectMany(e => e.Presentation?.Units ?? []).LastOrDefault(m => m.Id == u.Id) is { } before && before.HitPoints != u.HitPoints ? u.HitPoints - before.HitPoints : null);
        }).ToArray();
        return new(b.Id, text, showActive ? active!.Id : "", units, cue);
    }

    private static bool Lurks(Campaign c, string unitId) => c.Combat!.Units.FirstOrDefault(u => u.Id == unitId) is { } unit && StandardCombatEngine.Lurks(unit);
    private static BoardEntity? Entity(Campaign c, string unitId) =>
        c.Board?.Entities.FirstOrDefault(e => e.Id == c.Combat!.Units.FirstOrDefault(u => u.Id == unitId)?.BoardEntityId);
}
