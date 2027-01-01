using System.Text.Json.Serialization;

namespace DiceRealm.Server.Domain;

// Import format v1: data only. No scripts, expressions, URLs, or arbitrary state patches.
// Rules and supported operations stay in the engine; all fiction is supplied by the host.
public sealed record ContentCondition
{
    public string[] All { get; init; } = [];
    public string[] Any { get; init; } = [];
    public string[] None { get; init; } = [];
}
public sealed record ContentEffect(string Op, string Key = "", int Amount = 0);
public sealed record ContentOutcome(string Text, ContentEffect[] Effects);
// Fall: failing by Margin or more is a fall of Feet; the server rolls its damage and the character lands Prone.
public sealed record ContentFall(int Margin, int Feet);
public sealed record ContentCheck(string Ability, string Skill, int Dc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ContentFall? Fall = null);
public sealed record ContentAction
{
    public string Id { get; init; } = "";
    public string Kind { get; init; } = "script.action";
    public string Target { get; init; } = "";
    public string Label { get; init; } = "";
    public ContentCondition When { get; init; } = new();
    public bool Repeatable { get; init; }
    public ContentCheck? Check { get; init; }
    public ContentOutcome Success { get; init; } = new("", []);
    public ContentOutcome Failure { get; init; } = new("", []);
    public ContentEffect[] Always { get; init; } = [];
}
// Side: which way out of the place it leads (MapExits.Sides). Its map has it there, and whoever comes back through it stands there.
public sealed record ContentExit(string Target, ContentCondition When, int Seconds = 600,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Side = null);
public sealed record ContentVariant(ContentCondition When, string Title, string Summary, string ImagePrompt);
public sealed record ContentScene
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    // The title gives the place away (龙之塔, 克拉格的洞穴): nothing the players read has it before they know the place (Revealed.Veil).
    // Without it the title may be a word anybody says of any house (后门, 储藏室), or one people speak of, and running text keeps it.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TellingTitle { get; init; }
    public string Summary { get; init; } = "";
    public string Arrival { get; init; } = "";
    public string ImagePrompt { get; init; } = "";
    // What a map of the place shows where the summary also tells of whoever is there: the ground, and what does not walk about.
    // Pieces stand for people and beasts, and a drawing asked for with them in it has them twice.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ground { get; init; }
    public float X { get; init; } = .5f;
    public float Y { get; init; } = .5f;
    // Prepared scenes have no authored position evidence. The default keeps old document
    // fingerprints byte-identical; prepared scenes set it true and are not drawn on a map.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unlocated { get; init; }
    public bool SafeRest { get; init; }
    // What the place is like to be in: its weather (clear, rain, fog) and its sound (inn). The table's light,
    // rain and sound come from these and the world clock, never from reading the prose. Absent stays absent.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Weather { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ambience { get; init; }
    // What kind of place it is (dungeon, town, wild): the music there (SceneMusic). Absent sounds like the open country.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Setting { get; init; }
    // How many rounds a standoff here may stand still before the host is told to move it on (ScenePressure); 0 never.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Patience { get; init; }
    public bool PreGenerate { get; init; }
    public ContentExit[] Exits { get; init; } = [];
    public ContentAction[] Actions { get; init; } = [];
    public ContentVariant[] Variants { get; init; } = [];
    public ContentEncounter? Encounter { get; init; }
    // Ground that hurts otherwise than the rules' own improvised damage (StandardCombatGround), for every fight here.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ContentHazard[]? Hazards { get; init; }
}
// An adventure item: a narrative-only one, or a magic item whose mechanics come with it (granted by party_award).
public sealed record ContentItem(string Id, string Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MagicItemData? Magic = null);
public sealed record ContentObjective(string Text, ContentCondition Complete)
{
    // Null keeps legacy objectives public and their serialized content fingerprint unchanged.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ContentCondition? Visible { get; init; }
}
public sealed record ContentQuest(string Id, string Title, string Summary, string Reward, ContentCondition Visible,
    ContentCondition Active, ContentCondition Complete, ContentObjective[] Objectives);
public sealed record ContentNpc(string Id, string Name, string SceneId, string FactionId, string Summary,
    ContentCondition Visible, ContentCondition Met, ContentLocation[] Locations)
{
    // How the NPC looks, for their portrait (age, build, face, hair, clothes). Absent stays absent.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Appearance { get; init; }
    // What people call them for short once their name is known (巴森 for 艾尔玛·巴森).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? ShortNames { get; init; }
    // What the party calls them until their own name comes out (a title or epithet such as 玻璃手杖);
    // Named is when it does. The two go together.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Alias { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ContentCondition? Named { get; init; }
    // What the party knows of them on meeting. Summary is the host's own knowledge and never reaches a player.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Introduction { get; init; }
}
public sealed record ContentLocation(ContentCondition When, string SceneId);
public sealed record ContentAdjustment(ContentCondition When, int Amount);
public sealed record ContentFaction(string Id, string Name, ContentCondition Visible, ContentAdjustment[] Adjustments);
// Experience the adventure awards, given by the server once, as soon as When holds. Each: Amount is every member's own;
// otherwise it is the total the living share. About: the people, places and encounters (ids) its Reason speaks of; the players read
// the reason when they know of all of them, and without About only what they earned.
public sealed record ContentExperience(string Id, string Reason, int Amount, ContentCondition When, bool Each = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? About = null);
// Where the adventure brings the dead back: NpcId performs the rite in SceneId for gold, Prices[0] for a level 1 character
// and so on, the last for every higher level. Text tells the rite (Revivals).
public sealed record ContentRevival(string SceneId, string NpcId, int[] Prices, string Text);
public sealed record ContentBranch(string Id, string Choice, string Label, ContentCondition When);
// HitPoints, ArmorClass and Speed may be left out when RulesId names a package monster: they come from its stat block. Hit
// Points the adventure does give stand over the block's.
public sealed record ContentEnemy(string Id, string Name, int X, int Y, int HitPoints = 0, int ArmorClass = 0, int Speed = 0,
    int InitiativeModifier = 1, int AttackBonus = 3, int DamageDice = 1, int DamageDie = 4, int DamageBonus = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Tactic = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RulesId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, int>? SavingThrows = null,
    // The rules package's stat block for RulesId ("monster:xmm:bandit"), frozen when the enemy is placed.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MonsterStats? Stats = null,
    // The adventure's person this enemy is: the fight names them as the party knows them then.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NpcId = null,
    // When this enemy gives up: at or below these hit points as its turn begins, and what that settles.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ContentYield? Yield = null,
    // What it is (地精). With it, Name is this one's own name; without it, Name says what it is and the room gives it a name (NpcNames).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Kind = null,
    // The manner of that name where its stat block's is not the one (npc-names.json).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NameStyle = null,
    // How this one looks, for its portrait.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Appearance = null,
    // When this enemy runs, and where to.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ContentFlight? Flee = null,
    // What keeps this enemy near the place it stands at (a chained wolf).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ContentTether? Tether = null);
// By: what holds it (铁链). It gets no farther than Feet from where the fight finds it. Those of one Anchor are held by the same
// thing and strain at it together, once a round while somebody they cannot reach is in sight: a Strength check against the first
// of Dcs, and each success leaves the next; past the last they are all loose, for good. No Dcs: it holds whatever they do.
public sealed record ContentTether(string Anchor, string By, int Feet, int[] Dcs);
public sealed record ContentYield(int HitPoints, ContentEffect[] Effects);
// It runs as its turn begins once any of these holds: all of Fallen (enemies of this encounter) are out of the fight, at most Left
// of them are still in it, itself included, or it is down to half its Hit Points (Bloodied). To: the place it makes for, near or
// far; without one, the nearest way out. Effects: what its getting away settles.
public sealed record ContentFlight(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? To = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Fallen = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Left = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Bloodied = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ContentEffect[]? Effects = null);
// What the ground of a place does where the adventure gives its own numbers: "fire" (stepped into or ended a turn in), "gap" (pushed
// over the edge) or "topple" (a stack come down). Prone: what a fire does to whoever lies in it. Each strikes a creature once a round.
public sealed record ContentHazard(string Terrain, RuleDamage Damage,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RuleDamage? Prone = null);
public sealed record ContentEncounter
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string StartLabel { get; init; } = "";
    public ContentCondition When { get; init; } = new();
    public bool Repeatable { get; init; }
    public bool Nonlethal { get; init; } = true;
    // An ambush: the enemies lie hidden until it springs. Their Stealth meets each member's passive
    // Perception then; a member who noticed none is surprised. Its start is the host's, never offered.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Hidden { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mode { get; init; }
    public ContentEnemy[] Enemies { get; init; } = [];
    public BattleCell[] Cells { get; init; } = [];
    public ContentEffect[] OnStart { get; init; } = [];
    public ContentOutcome Victory { get; init; } = new("", []);
}
// Non-mechanical opening knowledge prepared from the host's own text. It carries no reward,
// fact, HP, inventory, DC or combat parameter and is seeded as public world memory on activation.
public sealed record InitialKnowledgeEntry(string Id, string Kind, string Name, string Summary, string SceneId,
    string Visibility, string RevealSceneId = "");
// A chapter of the adventure as its book tells it, for the AI host alone: the places it covers and the text itself.
// The scenes, exits and actions below are what the engine can settle; where they fall short, this text decides.
public sealed record ContentChapter(string Id, string Title, string[] SceneIds, string Text);
// Goods the party has the run of in these scenes while Here holds (a cart they escort): so many of each, and no more. An item is
// the catalogue's by ItemId, or a thing without rules by Name, drawn as Look (ItemLooks).
public sealed record ContentStockItem(string ItemId, int Quantity, string Unit, string Name = "", string Look = "");
// Goods of the adventure's own and what they are kept in (StoryStores). Follows: it goes where the party goes until somebody leaves it.
public sealed record ContentStock(string Id, string Name, string[] SceneIds, ContentCondition Here, ContentStockItem[] Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Kind = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Follows = false);
public sealed record AdventureDocument
{
    public int FormatVersion { get; init; } = 1;
    public string Id { get; init; } = "";
    public string Version { get; init; } = "";
    public string Name { get; init; } = "";
    public string StartSceneId { get; init; } = "";
    // The time of day the adventure begins, in minutes after midnight; with it the world keeps a clock.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Clock { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ContentOpening? Opening { get; init; }
    public string SourceText { get; init; } = "";
    public string StyleProfile { get; init; } = "";
    public string[] VisualConstraints { get; init; } = [];
    public ContentCondition? Level2Milestone { get; init; }
    // How many characters its encounters were written for (EncounterFit). Null: they are met as written.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PartySize { get; init; }
    // Null: the adventure writes no experience down, and a won encounter is worth its stat blocks.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ContentExperience[]? Experience { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ContentStock[]? Stocks { get; init; }
    // Null: only the party's own magic brings anyone back.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ContentRevival? Revival { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ContentChapter[]? Chapters { get; init; }
    public ContentScene[] Scenes { get; init; } = [];
    // Null is omitted from serialization so documents authored before this field keep their
    // exact content binding fingerprint; legacy saves deserialize it as absent.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InitialKnowledgeEntry[]? InitialKnowledge { get; init; }
    public ContentItem[] Items { get; init; } = [];
    public ContentQuest[] Quests { get; init; } = [];
    public ContentNpc[] Npcs { get; init; } = [];
    // Whom its text names besides these: the dead, the absent, a name on a door. Each as it is written, and each short form.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? People { get; init; }
    public ContentFaction[] Factions { get; init; } = [];
    public ContentBranch[] Branches { get; init; } = [];
}
public sealed record ContentBinding(string Id, string Version, string Name, string Hash);
public sealed record CampaignContentView(string Status, ContentBinding? Adventure, ContentBinding? Prompts, string Message, bool OfflineTrial = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool InitialSetup = false);
public sealed record PromptRevision(ContentBinding Binding, PromptBundle Document, DateTimeOffset? SavedAt);
public sealed record PromptCallTrace(string Purpose, ContentBinding Binding, string Outcome);
