namespace DiceRealm.Server.Domain;

public sealed record BattleCell(int X, int Y, string Terrain);
public sealed record AttackRoll(int[] Rolls, int Selected, int Modifier, int Total, int ArmorClass,
    string Mode, bool Hit, bool Critical, int[] DamageRolls, int[] AlternateRolls,
    int[] EffectiveDice, int DamageModifier, int Damage, bool Graze,
    string Source = "XPHB", string Ruleset = "dnd2024",
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] AttackExtra[]? Extras = null,
    // Bless (+d4) and Bane (−d4) dice, signed and already in Modifier, and the spells they come from.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int[]? BonusRolls = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? BonusSource = null,
    // What gave the roll its Advantage or Disadvantage, or both to cancel out, as players read it.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Why = null,
    // The type of the weapon's own damage; what a feature or spell adds has its own (Extras).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? DamageType = null);
// Damage added to a hit by a feature or spell; AttackRoll.Damage already includes it.
public sealed record AttackExtra(string Name, int[] Rolls, int Damage, string DamageType);
public sealed record CombatEntry(int Sequence, int Round, string Kind, string ActorId, string Text, AttackRoll? Attack = null, SpellRoll? Spell = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DiceCheck? Check = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Audience = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] CombatEntryPresentation? Presentation = null,
    // The movement a step took.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Feet = null);
public sealed class CombatUnit
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Team { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int HitPoints { get; set; }
    public int MaxHitPoints { get; set; }
    public int ArmorClass { get; set; }
    public int Speed { get; set; }
    public int InitiativeRoll { get; set; }
    public int InitiativeModifier { get; set; }
    public int Initiative { get; set; }
    public int MovementRemaining { get; set; }
    public bool ActionAvailable { get; set; }
    public bool BonusActionAvailable { get; set; }
    public bool ReactionAvailable { get; set; } = true;
    public bool Dodging { get; set; }
    public bool Disengaging { get; set; }
    public bool SavageAttackerUsed { get; set; }
    public bool SurgeAction { get; set; }
    public bool Withdrawn { get; set; }
    public bool RecoveryRestRequired { get; set; }
    public string DroppedWeaponId { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BoardEntityId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BoardCombatPosition? BoardPosition { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardCombatUnit? Standard { get; set; }
    // A player's own projection only: how badly a foe looks hurt (Wounds). Where it is set, the foe's numbers are left out (0).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Wound { get; set; }
    // Read projections only: how far a party member's ready weapon strikes, for the map's reach overlay.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public WeaponReach? Strike { get; set; }
    // Read projections only: the stances and spells it stands under.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CombatMark[]? Marks { get; set; }
    // Read projections only: the weapon an enemy's stat block leads with, as an equipment id, for its token.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Weapon { get; set; }
    // Read projections only: an enemy's painted portrait once it is ready.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ArtView? Portrait { get; set; }
    // What a foe with a name of its own is (红标帮恶霸), beside that name.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; set; }
}
public sealed record WeaponReach(int Reach, int Normal, int Long);
public sealed class CombatState
{
    public string Id { get; set; } = "";
    public string DefinitionId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Status { get; set; } = "active"; // active | victory | defeated | retreated | truce
    public int Width { get; set; } = 7;
    public int Height { get; set; } = 5;
    public int CellFeet { get; set; } = 5;
    public int Round { get; set; } = 1;
    public string ActiveActorId { get; set; } = "player";
    public string[] TurnOrder { get; set; } = [];
    public BattleCell[] Cells { get; set; } = [];
    public CombatUnit[] Units { get; set; } = [];
    public List<CombatEntry> Log { get; set; } = [];
    public int LogSequence { get; set; }
    public bool RecoveryRestRequired { get; set; }
    public string DroppedWeaponId { get; set; } = "greatsword";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BoardCombatLayout? BoardLayout { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardCombatState? Standard { get; set; }
}
