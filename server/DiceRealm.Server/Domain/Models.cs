using System.Text.Json.Serialization;

namespace DiceRealm.Server.Domain;

public sealed record Ability(string Name, int Score, int Modifier);
public sealed record HarnessSceneNarrationState(string SceneId, int Version);
public sealed record Item(string Id, string Name, int Quantity, bool Equipped,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RulesId = null,
    // An adventure's magic item carries its definition with it, and its own remaining charges.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MagicItemData? Magic = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Charges = null,
    // Its holder keeps it for everybody: any teammate may take it (PartyHand).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Shared = false,
    // The catalogue picture a thing without rules of its own is drawn as (ItemLooks).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Look = null);
public sealed record CharacterEquipmentStatus(string Armor, string Current, string Reserve, string[] Issues, string[] ArmorClassSources);
public sealed record Resource(string Name, int Current, int Maximum, string Recovery = "long", string Description = "", string Source = "XPHB");
public sealed record Character(
    string Id, string Name, string TemplateId, string Species, string ClassName,
    string Background, int Level, int HitPoints, int MaxHitPoints, int ArmorClass,
    int ProficiencyBonus, Ability[] Abilities, string[] Skills, Item[] Inventory,
    string[] Conditions, string[] Features, Resource[] Resources, string Source,
    Spellcasting? Spellcasting = null, TimedEffect[]? Effects = null, long NextLongRestAtSeconds = 0, string[]? Expertise = null, bool ShortRestDiceAvailable = false, CharacterCreationChoices? Creation = null, CharacterBuild? Build = null, BuildMechanics? BuildMechanics = null, CharacterPlayState? PlayState = null, int TemporaryHitPoints = 0, int Exhaustion = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CharacterAdvancement? Advancement = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ConcentrationEffect? Concentration = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CharacterEquipmentStatus? EquipmentStatus = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CharacterPortraitView? Portrait = null,
    // Hit Point maximum taken by Life Drain and the like; a Long Rest gives it back.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int DrainedHitPoints = 0,
    // Hit Point maximum a spell adds while it lasts (Aid), already counted in MaxHitPoints.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int BoostedHitPoints = 0,
    // At 0 Hit Points and not dead: the death saves so far, or Stable.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DeathSaves? Dying = null,
    // When it died (the campaign clock), for the spells that bring the dead back within a time.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long DiedAtSeconds = 0,
    // Coming back from the dead (Raise Dead, Resurrection): a penalty to its D20 Tests, one less after each Long Rest.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Ordeal = 0)
{
    // Exhaustion and the ordeal of coming back from the dead, taken from every D20 Test.
    [JsonIgnore] public int D20Penalty => 2 * Exhaustion + Ordeal;
}
// WakesAt: when a stable character comes round, 1d4 hours after they became stable.
public sealed record DeathSaves(int Successes, int Failures, bool Stable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? WakesAt = null);
// Slot: the level it was cast at, for what it does again on later turns (Call Lightning, Spiritual Weapon).
public sealed record ConcentrationEffect(string SpellId, string Source, long ExpiresAtSeconds, int Slot = 0);
public sealed record ActionDetails(string TargetLabel, string Cost, string Range, string Note = "", string UnavailableReason = "");
// Area: where an area spell lands (cell, radius in cells, the units it reaches as this player sees them),
// for the page's map preview. The choice's note stays the disclosure; the model's candidates omit it.
// Aim: the one creature (unit id) a spell is aimed at, so the page lets the player pick it on the map.
// Subject: the spell or item id the choice uses, so the page can show its picture.
// Path: a walk's cells after the start, as the engine routes it, so the page can draw it before the click.
public sealed record ActionChoice(string Kind, string Target, string Label, ActionDetails? Details = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ActionArea? Area = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Aim = null,
    // Aims: a spell on several creatures at once is taken by a press on any of them.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Aims = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subject = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[][]? Path = null,
    // HitChance: the attack's chance to hit in percent, shown on pointing at the target; HitWhy what it is made of, Damage
    // a weapon's dice and where its bonus comes from.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? HitChance = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HitWhy = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Damage = null,
    // "advantage" or "disadvantage", and what gives it (or both, cancelling out).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Edge = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EdgeWhy = null,
    // What of the turn it takes: action, bonus, reaction, move, extra (one more thing this turn gives, lost with it) or free.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Economy = null,
    // What a walk runs into: opportunity (an Opportunity Attack), fire. The note tells of them; Feet is the movement it takes.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Risks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Feet = null,
    // The spell or weapon by its name alone; Use one of several things it is used for (移动区域), Source which of several
    // sources of the same spell, Pay what the casting is paid with ("" for nothing).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Use = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Source = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pay = null,
    // What a spell does, and for how many minutes it is concentrated on.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Effect = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? FocusMinutes = null);
// A square of cells around X,Y within Radius; with Cells, exactly those [x, y] cells (a cube or a cone).
public sealed record ActionArea(int X, int Y, int Radius, string[] Targets,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[][]? Cells = null);
// Minute: the time of day (minutes after midnight) when the script keeps a clock, Daypart its name (黄昏), Day the day of the adventure;
// Weather and Ambience as the script names them for this place (WorldClock).
public sealed record SceneView(string Id, string Title, string Summary, bool Visited,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Minute = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Daypart = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Weather = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Ambience = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Day = null,
    // The music for what is going on here, and the mood the host gave it (SceneMusic).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Music = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mood = null,
    // The place's own name, without the state its title may add (三猪小径伏击点（伏击者已除）).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null);
// The scene's finished backdrop (Application/SceneArt.cs); absent until it is painted.
// A finished picture from an art catalog (a scene backdrop, an NPC portrait), fetched by id and content hash.
public sealed record ArtView(string Id, string ContentHash, int Width, int Height);
public sealed record DiceCheck(
    string Ability, string Skill, int[] Rolls, int Selected, int Modifier, int Total,
    int Dc, bool Success, string Mode, string Ruleset = "dnd2024", string Source = "XPHB", int[]? BonusRolls = null, string BonusSource = "", bool HasDc = true, string TestKind = "ability",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[]? DifficultyClasses = null,
    // The d20s as first rolled, when Heroic Inspiration rerolled one (Rolls are the ones that count).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int[]? Rerolled = null,
    // What gave the roll its Advantage or Disadvantage, as players read it.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Why = null);
public sealed record Resolution(
    string Status, string Kind, string Summary, DiceCheck? Check, string[] Changes,
    string RulingId = "", CombatEntry[]? CombatLog = null, string ContentActionId = "", string RollId = "", string IntentId = "",
    // What the party earned by it (ExperienceAwards), a line each: told apart from the summary, which may be a place's own prose.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Awards = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LedgerReceipt? Receipt = null,
    // What a check did to whoever rolled it, for the table to read under the roll; the summary says the same to the AI host.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Outcome = null);
// A booking made afterwards from what was told (LedgerClerk): in which run, and the words that say so.
public sealed record LedgerReceipt(string RunId, string Quote);
public sealed record GameEvent(
    string Id, int Sequence, string Kind, string Text, string Narrative,
    string NarrativeSource, DateTimeOffset CreatedAt, Resolution? Resolution, string ActorId = "player", PromptCallTrace[]? PromptCalls = null, ActionOrigin? Origin = null, string ReviewActorId = "", bool HostOnly = false, string PrivateText = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PrivateStoryPart? PrivatePart = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PrivateStoryMessage[]? PrivateMessages = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PrivateStoryPart[]? PrivateParts = null);
public sealed record PendingRuling(string Id, string Text, string Status, string Reason,
    string ActorId = "player", string SceneId = "", string CombatId = "", string Outcome = "",
    string Rationale = "", string RuleSource = "", string ResolvedBy = "", DateTimeOffset? ResolvedAt = null, DiceCheck? Check = null,
    string EffectsRequestId = "", CharacterChangeView[]? Effects = null, int OriginSequence = 0, StorySettlement? Story = null, string PrivateText = "",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BoardMoveId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PrivateStoryPart? PrivatePart = null);
public sealed record ReferenceImage(string Id, string Name, int ByteLength, DateTimeOffset CreatedAt);
public sealed record MapNode(string Id, string Title, string State, bool CanTravel, string Hint, float X, float Y,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Unlocated = false,
    // The players have no name for it yet: Title only says where it is.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Unnamed = false);
public sealed record MapEdge(string From, string To);
public sealed record ExplorationMap(string Title, MapNode[] Nodes, MapEdge[] Edges);
// Page: the version of the pages this server hands out; one still open under an older one loads itself anew when nothing is under way on it.
public sealed record CampaignChange(long Seen, string Page = "");
public sealed record CampaignSnapshot(
    string Id, string Name, string Ruleset, int Version, int Chapter,
    Character? Character, SceneView Scene, ActionChoice[] AvailableActions,
    GameEvent[] Events, string[] Facts, string[] VisitedScenes,
    PendingRuling[] PendingRulings, ArtView? SceneArt, ExplorationMap Map, CombatState? Combat = null, int ElapsedMinutes = 0, WorldView? World = null, long ElapsedSeconds = 0, PartyView? Party = null, bool Archived = false, CampaignContentView? Content = null, ActionChoice[]? ActionOptions = null, PendingRollView? PendingRoll = null, PendingIntentView? PendingIntent = null, WorldMemoryEntry[]? WorldMemory = null, AdventureCorrection[]? AdventureCorrections = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WorldMemoryPaging? WorldMemoryPaging = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SharedStory[]? SharedStories = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AdventureOpeningView? Opening = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TimelineId = null,
    CampaignLifecycle? Lifecycle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CombatFight[]? Fights = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PartyAsk? PartyAsk = null,
    // In a fight: what this seat can set aside to spend on its own rolls.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RollAid[]? RollAids = null,
    // What teammates put into this seat's hands lately, and who stands by whom for the next ability check (PartyHand).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PartyHanded[]? Handed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PartyHelp[]? Helps = null,
    // What the party keeps outside its packs, and the board everybody at the table writes on.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StoreView[]? Stores = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TableNoteView[]? Notes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TakenNoteView[]? NotesTaken = null);
public sealed record CreateCampaignRequest(string Name, string CharacterName = "", string TemplateId = CharacterEngine.Fighter, AdventureDocument? Adventure = null, PromptBundle? Prompts = null, bool StartImmediately = false, CharacterCreationChoices? Creation = null, CharacterBuild? Build = null);
public sealed record CreatedCampaign(string AccessToken, CampaignSnapshot Snapshot);
public sealed record ActionRequest(
    string RequestId, int ExpectedVersion, string Kind, string Target = "", string Text = "",
    // What the seat would spend on the d20 of this action (RollAids); what does not fit the roll is left alone.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Use = null);
public sealed record ActionResponse(CampaignSnapshot Snapshot, Resolution Resolution, bool Replayed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SharedStory? SharedStory = null);
public sealed record ActionReceipt(string RequestId, string Fingerprint, Resolution Resolution, string ActorId = "player",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] System.Text.Json.JsonElement? HarnessOutput = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BoardCommandResult? BoardOutput = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BoardOperation[]? BoardHistory = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SharedStory? SharedStoryOutput = null);

// The persistence aggregate is private to the server. Never serialize it to a client.
public sealed class Campaign
{
    public int SchemaVersion { get; init; } = 1;
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Ruleset { get; init; } = "dnd2024";
    public required string TokenHash { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OwnerUserId { get; init; }
    // Request-local secret for stable account room-command fingerprints; never persisted.
    [JsonIgnore] internal byte[]? AccountRoomFingerprintKey { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? TimelineId { get; set; }
    public int Version { get; set; } = 1;
    public int Chapter { get; set; } = 1;
    public bool Archived { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool GameEnded { get; set; }
    public required Character? Character { get; set; }
    // Missing/false retains legacy host-player saves. True explicitly records a DM-only seat.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HostOnlySeat { get; init; }
    public CharacterReview? HostReview { get; set; }
    public List<PartyMember> PartyMembers { get; init; } = [];
    public List<PartyInvite> Invitations { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RoomSettings? Room { get; set; }
    // Request-local actor context: never persisted or substituted into the leader character.
    [JsonIgnore] public string ActingActorId { get; set; } = PartyEngine.HostId;
    // What the acting seat chose to spend on the fight roll it is confirming (RollAids); the roll takes it, never saved.
    [JsonIgnore] public string[] RollUse { get; set; } = [];
    // Who moves on past the seat the fight waits on, whether or not it is at the table: 主持 or 同伴 (GameService.SkipPlayer); never saved.
    [JsonIgnore] public string? SkippedBy { get; set; }
    [JsonIgnore] public Character ActingCharacter
    {
        get => PartyEngine.CharacterFor(this, ActingActorId);
        set => PartyEngine.SetCharacter(this, ActingActorId, value);
    }
    [JsonIgnore] public PendingAbilityCheck? ActingPendingAbilityCheck
    {
        get => PartyEngine.IsHost(this) ? PendingAbilityCheck : PartyMembers.Single(m => m.Id == ActingActorId).PendingAbilityCheck;
        set { if (PartyEngine.IsHost(this)) PendingAbilityCheck = value; else PartyMembers.Single(m => m.Id == ActingActorId).PendingAbilityCheck = value; }
    }
    public AdventureDocument? Adventure { get; set; }
    public PromptBundle? Prompts { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public HarnessProfile? Harness { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool InitialAdventureSetup { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HarnessWorkspaceInitialized { get; set; }
    public List<PromptRevision> PromptRevisions { get; init; } = [];
    public bool OfflineTrial { get; init; }
    public string TrialSourceId { get; init; } = "";
    public string TrialFingerprint { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public AdventureOpeningState? Opening { get; set; }
    public bool ContentActivated { get; set; }
    public List<string> CompletedContentActions { get; init; } = [];
    public List<string> AttemptedEncounters { get; init; } = [];
    // Fights that are over for good: won, or settled without one. A fight lost or fled is still there to be taken up again.
    public List<string> SettledEncounters { get; init; } = [];
    // Written fights that had been let go (talked down, their reason gone) and that the host has open again: the foes are still
    // here and it comes to blows after all.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? ReopenedEncounters { get; set; }
    // Foes who ran from a fight and got away: alive, somewhere else.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<EscapedFoe>? Escaped { get; set; }
    // What the foes of an encounter have torn loose from, as "encounter/anchor" (StandardCombatTether.cs).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? BrokenTethers { get; set; }
    // Encounters the party has stood before and left without a fight: a later journey passes them by.
    public List<string> FacedEncounters { get; init; } = [];
    // Written encounters whose foes left their own place (a march with captives) and where they stand now.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<EncounterMove>? EncounterMoves { get; set; }
    // The place the party came to this one from: a map of the place drawn later still knows which side it came in by.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CameFrom { get; set; }
    // Who goes with the party without being of it (Companions).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<Companion>? Companions { get; set; }
    // What captors took off the party, by member, until someone gives it back (PartyGear).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<SeizedGear>? SeizedGear { get; set; }
    // The dead left behind, by member, and where they lie; every other body travels with the party (Remains).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, string>? RemainsAt { get; set; }
    public CombatState? Combat { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Difficulty { get; set; }
    // The room keeps the chance to hit to itself: a player aims without the percentage (Advantage and Disadvantage still show).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool HidesOdds { get; set; }
    // Written encounters as this party meets them (EncounterFit), kept from the moment they are laid out.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<ContentEncounter>? FittedEncounters { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<RuntimeEncounter>? RuntimeEncounters { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<CombatAgentSession>? CombatAgentSessions { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SharedBoardState? Board { get; set; }
    // What the players call the places they have walked into: named by the host from what can be seen there, because the
    // adventure's own titles (三猪小径伏击点, 陷阱大厅) say what is about to happen. Null until this campaign first needs one.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, string>? PlaceNames { get; set; }
    // What the foes met in this room are called (NpcNames).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<GivenName>? GivenNames { get; set; }
    // Whom and what of the adventure the players have been shown or told of by name (Revealed).
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<HeardOf>? Heard { get; set; }
    // The version of each seat's last operation on its own things, which leaves no event: the same seat's older request is stale.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, int>? OwnOperations { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<PartyHelp>? Helps { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SceneMood? Mood { get; set; }
    // Authorized actual image metadata supplied by Application inside the campaign gate.
    [JsonIgnore] public MapAssetView? BoardMapContext { get; set; }
    // The fight about to start has no map to be laid on: open ground (BoardCombat.OpenWidth).
    [JsonIgnore] public bool OpenField { get; set; }
    // Explicit state-only versions in this transaction, never persisted as operation history.
    // Save merges these with event versions to keep detecting accidental missing writes.
    [JsonIgnore] internal List<int> StateOnlyVersions { get; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public StandardCombatFlow? StandardCombatFlow { get; set; }
    public PendingAbilityCheck? PendingAbilityCheck { get; set; }
    public int ElapsedMinutes { get; set; }
    public long ElapsedSeconds { get; set; }
    // The clock when this transaction began, or at its last recorded step: what a step took is read from it.
    [JsonIgnore] public long? ClockBefore { get; set; }
    public string SceneId { get; set; } = "";
    public List<string> Facts { get; init; } = [];
    // Copper still owed for bringing a companion back; it stands only while the Revivals.Owed fact does.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long RevivalDebt { get; set; }
    public List<string> VisitedScenes { get; init; } = [];
    public List<PendingRuling> PendingRulings { get; init; } = [];
    public List<PendingRoll> PendingRolls { get; init; } = [];
    public List<PendingIntent> PendingIntents { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<StorySupply>? StorySupplies { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<StorePlace>? Stores { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<TableNote>? Notes { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<TakenNote>? NotesTaken { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ScenePressure? Pressure { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public HarnessSceneNarrationState? HarnessSceneNarration { get; set; }
    public List<WorldMemoryEntry> WorldMemory { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? WorldMemoryStorageVersion { get; set; }
    [JsonIgnore] public IWorldMemoryIndex? WorldMemoryIndex { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public WorldAtlas? WorldAtlas { get; set; }
    // Sharing changes knowledge, not the mechanical version used by rolls and frozen Runs.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<SharedStory>? SharedStories { get; set; }
    public List<AdventureCorrection> AdventureCorrections { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<AdvancementAward>? AdvancementAwards { get; set; }
    public List<GameEvent> Events { get; init; } = [];
    public List<ActionReceipt> Receipts { get; init; } = [];
}

public sealed class GameException(string code, string message, int status = 400) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}
