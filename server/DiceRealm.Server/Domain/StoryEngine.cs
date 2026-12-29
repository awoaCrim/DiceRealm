namespace DiceRealm.Server.Domain;

public sealed record QuestObjective(string Text, bool Complete);
public sealed record QuestView(string Id, string Title, string Status, string Summary, QuestObjective[] Objectives, string Reward);
// Portrait: the NPC's painted head-and-shoulders once ready (GameService adds it to the player's snapshot).
// Name and Summary are the host's: the true name and what the host knows. KnownAs is what the party calls them
// while their name is not yet out; Introduction is what the party knows of them. Public() is the player's view.
public sealed record NpcView(string Id, string Name, string SceneId, string FactionId, bool Met, string Summary,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ArtView? Portrait = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? KnownAs { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? ShortNames { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Introduction { get; init; }
    public string PublicName => KnownAs ?? Name;
    public NpcView Public() => this with { Name = PublicName, Summary = Introduction ?? "", KnownAs = null, Introduction = null };
}
public sealed record FactionView(string Id, string Name, int Reputation, string Standing);
public sealed record BranchView(string Id, string Choice, string Label);
// One of the module's enemies the table has met before or without a fight, or somebody the host brought in, with their painted face.
public sealed record FaceView(string Name, ArtView Portrait,
    // What a foe with a name of its own is (红标帮恶霸).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Kind = null);
public sealed record WorldView(QuestView[] Quests, NpcView[] Npcs, FactionView[] Factions, BranchView[] Branches,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] FaceView[]? Faces = null);

// Journal projection of the imported document; no authored story logic lives here.
public static class StoryEngine
{
    public static WorldView Snapshot(Campaign c) => ContentRuntime.World(c);
}
