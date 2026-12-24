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
    public string? Introduction { get; init; }
    public string PublicName => KnownAs ?? Name;
    public NpcView Public() => this with { Name = PublicName, Summary = Introduction ?? "", KnownAs = null, Introduction = null };
}
public sealed record FactionView(string Id, string Name, int Reputation, string Standing);
public sealed record BranchView(string Id, string Choice, string Label);
public sealed record WorldView(QuestView[] Quests, NpcView[] Npcs, FactionView[] Factions, BranchView[] Branches);

// Journal projection of the imported document; no authored story logic lives here.
public static class StoryEngine
{
    public static WorldView Snapshot(Campaign c) => ContentRuntime.World(c);
}
