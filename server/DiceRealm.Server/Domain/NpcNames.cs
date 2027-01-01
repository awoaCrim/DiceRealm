using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DiceRealm.Server.Domain;

// The name a foe of an encounter goes by in this room, kept from the first time it is met.
public sealed record GivenName(string EncounterId, string EnemyId, string Name);

// Everybody who appears has a name of their own (user, 2026-12-27): never "the third thug" by a letter or a number. A person of the
// adventure goes by the name the party knows. A foe the adventure only says the kind of gets one from npc-names.json, in the manner
// that suits its stat block, and keeps it: map, turn order, records and speech all read the same one.
public static class NpcNames
{
    public const int Version = 41;

    private sealed record Style(string Label, string[] Given, string[] Family);
    private sealed record Tables(Dictionary<string, Style> Styles, Dictionary<string, string> Types, Dictionary<string, string> Monsters);
    private static readonly Tables All = Load();
    private static readonly HashSet<string> Ready = [.. All.Styles.Values.SelectMany(s => s.Given.Concat(Full(s)))];
    private static Tables Load()
    {
        using var stream = typeof(NpcNames).Assembly.GetManifestResourceStream("DiceRealm.NpcNames.json")!;
        return JsonSerializer.Deserialize<Tables>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }
    private static IEnumerable<string> Full(Style style) => style.Family.SelectMany(family => style.Given.Select(given => given + "·" + family));
    public static bool StyleExists(string style) => All.Styles.ContainsKey(style);
    // A name out of the tables, which anybody without one may be given.
    public static bool FromTables(string name) => Ready.Contains(name);

    // What the adventure and its fights call several alike.
    public static bool IsKind(Campaign c, string name) => (c.Adventure?.Scenes ?? []).SelectMany(s => s.Encounter?.Enemies ?? []).Concat((c.RuntimeEncounters ?? []).SelectMany(e => e.Definition.Enemies))
        .Any(e => e.Kind == name || e.Kind is null && e.NpcId is null && e.Name == name);

    private static ContentNpc? Person(Campaign c, ContentEnemy e) => e.NpcId is { } id ? c.Adventure?.Npcs.FirstOrDefault(n => n.Id == id) : null;
    // What it is (红标帮恶霸): what the adventure calls several alike. A person is known by name.
    public static string Kind(Campaign c, ContentEnemy e) => Person(c, e) is { } npc ? ContentRuntime.PublicName(c, npc) : e.Kind ?? e.Name;
    public static string InstanceName(Campaign c, ContentEncounter encounter, ContentEnemy e) =>
        Person(c, e) is { } npc ? ContentRuntime.PublicName(c, npc) : e.Kind is not null ? e.Name : Names(c, encounter)[e.Id];
    // The foes of a fight under their own names, with what they are beside them.
    public static ContentEnemy[] EncounterInstances(Campaign c, ContentEncounter encounter) =>
        [.. encounter.Enemies.Select(e => e with { Name = InstanceName(c, encounter, e), Kind = Person(c, e) is null ? e.Kind ?? e.Name : e.Kind })];

    // Kept once given; the same ones come out until then, whoever asks first.
    private static Dictionary<string, string> Names(Campaign c, ContentEncounter encounter)
    {
        var names = (c.GivenNames ?? []).Where(g => g.EncounterId == encounter.Id).ToDictionary(g => g.EnemyId, g => g.Name, StringComparer.Ordinal);
        var nameless = encounter.Enemies.Where(e => e.NpcId is null && e.Kind is null && !names.ContainsKey(e.Id)).ToArray();
        if (nameless.Length == 0) return names;
        var taken = Taken(c); taken.UnionWith(names.Values);
        foreach (var e in nameless)
        {
            var style = Manner(e);
            var free = Shuffled(style.Given, c.Id + "/" + encounter.Id).Concat(Shuffled([.. Full(style)], c.Id + "/" + encounter.Id)).Where(n => Free(c, taken, n));
            // Two on one map do not start with the same letter while there are others to choose from: the piece shows the first.
            string name = free.FirstOrDefault(n => names.Values.All(o => o[0] != n[0])) ?? free.First();
            names[e.Id] = name; taken.Add(name);
        }
        return names;
    }
    // One more of the same in the middle of a fight: the half a jelly splits into.
    public static string Another(Campaign c, ContentEnemy e)
    {
        var taken = Taken(c); taken.UnionWith(c.Combat!.Units.Select(u => u.Name)); var style = Manner(e);
        return Shuffled(style.Given, c.Id).Concat(Full(style)).First(n => Free(c, taken, n));
    }
    private static Style Manner(ContentEnemy e) =>
        All.Styles[e.NameStyle ?? All.Monsters.GetValueOrDefault(e.RulesId ?? "") ?? All.Types.GetValueOrDefault(e.Stats?.Type ?? "") ?? "common"];
    private static bool Free(Campaign c, HashSet<string> taken, string name) => !taken.Contains(name) && !WorldMemoryIndex.For(c).NameExists("npc", name, "");
    // Every name the adventure, its fights and the party already have.
    public static HashSet<string> Taken(Campaign c) =>
    [
        .. (c.Adventure?.Npcs ?? []).SelectMany(n => n.Name.Split('·').Append(n.Name).Append(n.Alias ?? "").Concat(n.ShortNames ?? [])),
        .. c.Adventure?.People ?? [],
        .. (c.Adventure?.Scenes ?? []).SelectMany(s => s.Encounter?.Enemies ?? []).Where(e => e.Kind is not null).Select(e => e.Name),
        .. (c.RuntimeEncounters ?? []).SelectMany(e => e.Definition.Enemies).Select(e => e.Name),
        .. (c.GivenNames ?? []).Select(g => g.Name),
        .. PartyEngine.Characters(c).Select(p => p.Character.Name)
    ];
    // The same order for the same room and fight, so that a name read before it is kept is the one that is kept.
    private static IEnumerable<string> Shuffled(string[] names, string seed) =>
        names.OrderBy(n => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed + "/" + n))), StringComparer.Ordinal);

    // Keeps the names of the foes here. Pieces and fighters already standing under what they are take theirs with it.
    public static void Settle(Campaign c)
    {
        if (!ContentRuntime.Ready(c)) return;
        var here = ContentRuntime.WrittenHere(c).AsEnumerable();
        if (CombatEngine.InCombat(c) && ContentRuntime.Written(c, c.Combat!.DefinitionId) is { } fought) here = here.Append(fought).DistinctBy(e => e.Id);
        foreach (var encounter in here.ToArray())
        {
            var names = Names(c, encounter); var kept = (c.GivenNames ?? []).Where(g => g.EncounterId == encounter.Id).Select(g => g.EnemyId).ToHashSet(StringComparer.Ordinal);
            var given = names.Where(n => !kept.Contains(n.Key)).Select(n => new GivenName(encounter.Id, n.Key, n.Value)).ToArray();
            if (given.Length == 0) continue;
            (c.GivenNames ??= []).AddRange(given);
            foreach (var g in given)
            {
                var foe = encounter.Enemies.Single(e => e.Id == g.EnemyId); var piece = Piece(c, encounter, foe);
                if (piece is not null) c.Board!.Entities[c.Board.Entities.IndexOf(piece)] = piece with { Appearance = piece.Appearance with { Name = g.Name } };
                if (CombatEngine.InCombat(c) && c.Combat!.DefinitionId == encounter.Id && c.Combat.Units.FirstOrDefault(u => u.Id == g.EnemyId || piece is not null && u.BoardEntityId == piece.Id) is { } unit)
                    (unit.Name, unit.Kind) = (g.Name, Kind(c, foe));
            }
        }
    }

    // Who the host means by a name or an id, under the one name everybody reads; null for somebody who has none on record.
    public static string? Called(Campaign c, string said)
    {
        string name = said.Trim();
        if (name.StartsWith("npc:", StringComparison.Ordinal)) name = name[4..];
        if (name.Length == 0) return null;
        if (PartyEngine.Characters(c).Where(p => p.Id == name || p.Character.Name == name).Select(p => p.Character.Name).FirstOrDefault() is { } member) return member;
        if (c.Combat?.Units.FirstOrDefault(u => u.Id == name || u.Name == name) is { } unit) return unit.Name;
        if (c.Board?.Entities.FirstOrDefault(e => e.Id == name || e.Kind == "creature" && e.Appearance.Name == name) is { } piece) return piece.Appearance.Name;
        if (Revealed.Meant(c, name) is { } id && c.Adventure!.Npcs.FirstOrDefault(n => n.Id == id) is { } npc) return ContentRuntime.PublicName(c, npc);
        var foes = Foes(c).ToArray();
        if (foes.Where(f => f.Id == name || f.Name == name).Select(f => f.Name).FirstOrDefault() is { } foe) return foe;
        if (foes.Where(f => f.Kind == name).ToArray() is [var only]) return only.Name;
        return WorldMemories.Read(c, [name], "npc", limit: 8).Entries.FirstOrDefault(e => e.Named && e.Name == name)?.Name;
    }
    // A foe's piece on the board, wherever it lies.
    public static BoardEntity? Piece(Campaign c, ContentEncounter encounter, ContentEnemy e) =>
        c.Board?.Entities.FirstOrDefault(p => p.Source.Kind == "enemy" && p.Source.EncounterId == encounter.Id && p.Source.Id == e.Id);
    // One struck down in an earlier fight does not stand up for the next.
    public static bool Fallen(Campaign c, ContentEncounter encounter, ContentEnemy e) =>
        Piece(c, encounter, e)?.Statistics is { } stats && (stats.HitPoints <= 0 || stats.Conditions?.Contains("Dead") == true);
    // Dead, or run from an earlier fight and away: not one of those here any more.
    public static bool Gone(Campaign c, ContentEncounter encounter, ContentEnemy e) => Fallen(c, encounter, e) || EscapedFoes.Away(c, encounter.Id, e.Id);
    // The foes where the party is, by name and by what they are.
    public static IEnumerable<(string Id, string Name, string Kind, string EncounterId)> Foes(Campaign c) =>
        ContentRuntime.WrittenHere(c).Concat(RuntimeEncounters.Current(c) is { } set ? [set.Definition] : [])
            .SelectMany(e => EncounterInstances(c, e).Where(x => !Gone(c, e, x)).Select(x => (x.Id, x.Name, Kind(c, x), e.Id)));
    // A few names nobody has yet, for whoever the host brings in: four in each manner.
    public static Dictionary<string, string[]> Spare(Campaign c)
    {
        var taken = Taken(c); taken.UnionWith(Foes(c).Select(f => f.Name));
        // Nor the name of anybody on the map, the fallen among them.
        taken.UnionWith((c.Board?.Entities ?? []).Where(e => e.Kind == "creature").Select(e => e.Appearance.Name));
        return All.Styles.Values.ToDictionary(s => s.Label, s => Shuffled(s.Given, c.Id).Concat(Full(s)).Where(n => Free(c, taken, n)).Take(4).ToArray());
    }
}
