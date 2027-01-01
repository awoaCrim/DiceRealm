namespace DiceRealm.Server.Domain;

// Additive state belongs only to an explicitly opted-in standard encounter.
public sealed class StandardCombatState
{
    public int SchemaVersion { get; set; } = 1;
    public int TurnSerial { get; set; }
    public StandardCombatWait? Wait { get; set; }
    // Ground a spell makes Difficult Terrain while its caster concentrates (a card's Terrain: Entangle).
    public StandardZone[] Zones { get; set; } = [];
    // The ways out of this place, where the map has them: whoever runs makes for one. Null: any edge will do.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardWay[]? Ways { get; set; }
    // On a player's page: squares inside the map to leave it from (StandardCombatEngine.Doorsteps).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int[][]? Leave { get; set; }
    // On a player's page: what this place's ground does, where the adventure gives its own numbers.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Ground { get; set; }
}
// Unfound: the party has yet to find it.
public sealed record StandardWay(string SceneId, int X, int Y,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Unfound = false);
// The round a creature was last burnt in, and by which of a fire's two harms.
public sealed record StandardScorch(int Round, bool Stood, bool Lay);
// A spell's ground or area that lasts (Grease, Moonbeam, Spirit Guardians): its cells, save DC, slot, and who it already struck
// on entering during turn StruckTurn (a creature is struck that way once a turn). RoundsLeft: the caster's turn ends it has left
// after the turn it began (Since), 0 while it lasts with concentration. Type: the damage type the caster chose. X, Y: where it was
// placed (a sphere's center, a cube's corner; -1 for one around its caster), to move it from.
public sealed record StandardZone(string SpellId, string CasterId, int[][] Cells, int Dc = 0, int RoundsLeft = 0, int Slot = 0,
    string[]? Struck = null, int StruckTurn = 0, int Since = 0, string Type = "", int X = -1, int Y = -1, int Dealt = 0,
    // Antilife Shell: the creatures that may cross it.
    string[]? Admits = null);
// Roll: how the attack came out that a "strike" wait stands on: hit, critical or miss.
public sealed record StandardCombatWait(string Kind, string ActorId, string TargetId, string Description,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Roll = null);
// X, Y: the square it is held to. Dcs: the checks still to pass. Tried: the round it was last strained at.
public sealed record StandardTether(string Anchor, string By, int X, int Y, int Feet, int[] Dcs, int Tried = 0);
public sealed record StandardHalf(string Size, string? From = null);
// Form: the shape chosen at casting (SpellSummon's Forms); Profile: its stat block at the slot it was cast with.
public sealed record StandardSummon(string CasterId, string SpellId, string Form, int Slot, ContentEnemy Profile);
public sealed class StandardCombatUnit
{
    public int DeathSuccesses { get; set; }
    public int DeathFailures { get; set; }
    public bool Stable { get; set; }
    public bool Dead { get; set; }
    // Laid down arms: out of the fight on the board, no longer anyone's opponent and takes no turns.
    // The party may still strike them; that is their choice, not the engine's.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Yielded { get; set; }
    // Held on a chain or a rope (StandardCombatTether.cs). Null: free to go where it likes.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardTether? Tether { get; set; }
    // On the run: the scene it makes for, "" for the nearest way out. With Withdrawn, it got away.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Fleeing { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardScorch? Scorch { get; set; }
    public bool ZeroHitPointUnconscious { get; set; }
    // A Tiny creature's space hinders nobody.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Tiny { get; set; }
    public int TemporaryHitPoints { get; set; }
    public string[] Conditions { get; set; } = [];
    public StandardDroppedItem[] DroppedItems { get; set; } = [];
    public int AttacksRemaining { get; set; }
    public int DashesThisTurn { get; set; }
    public bool ActionSurgeUsed { get; set; }
    public int SlotSpentTurn { get; set; }
    // The free weapon change before an attack of the Attack action is spent until the next attack.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool WeaponSwitched { get; set; }
    // The rays or beams of one casting still to fire this turn after the first one (Eldritch Blast, Scorching Ray).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int BeamsRemaining { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BeamSource { get; set; }
    // The creatures this casting's rays have struck (Steel Wind Strike strikes each only once).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? BeamStruck { get; set; }
    // A spell that may leap on from a creature it hit (Chromatic Orb) during this casting.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardLeap? Leap { get; set; }
    // Rage: own turn ends left before it lapses (2 when started or extended in the own turn, else 1).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RageTurnEnds { get; set; }
    // What this unit has already done this turn; null is a fresh turn.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardTurn? Turn { get; set; }
    public StandardMasteryEffect[] MasteryEffects { get; set; } = [];
    // Effects holding this creature, a monster's or a spell's: a grapple, a paralysis, a fear, Bless, Hex.
    public StandardHold[] Holds { get; set; } = [];
    // A creature a spell summoned to the party's side (Summon Beast), fighting with its stat block.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardSummon? Summon { get; set; }
    // A creature that split (an ochre jelly): its size now, and for the half that came of it, the unit it came from.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardHalf? Half { get; set; }
    // A readied attack, held until its next turn starts.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Readied { get; set; }
    // On the Ethereal Plane (Blink): off the board until its next turn starts, still in the fight.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Ethereal { get; set; }
    // A monster's save actions waiting for their Recharge, and its uses of the limited ones.
    public string[] Spent { get; set; } = [];
    public string[] Used { get; set; } = [];
    // "sourceId/action" pairs this creature is immune to after a successful save.
    public string[] ActionImmunities { get; set; } = [];
    // A monster's Regeneration fails at its next turn start: it took the damage that stops it.
    public bool RegenerationStopped { get; set; }
}
// Since: the turn serial when it began ("its next turn" ends after a later one). Ability and Dc: the repeated save.
// RoundsLeft: own turn ends left for a timed effect (0 untimed). TurnDamage at the "start" or "end" of each own turn.
// Mods: what it changes while it holds.
public sealed record StandardHold(string SourceId, string Action, string Label, string[] Conditions, string Ends, int Since,
    string Ability = "", int Dc = 0, int EscapeDc = 0, int RoundsLeft = 0, bool Wake = false,
    RuleDamage[]? TurnDamage = null, string TurnDamageAt = "", RuleEffect? Then = null, bool LocksAttack = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RuleMods? Mods = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool HurtSave = false,
    // Spent: the turn its once-a-turn benefit was last used (Resistance).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Spent = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Command = null,
    // "repeat-three": the saves passed and failed so far.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Passed = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Failed = 0,
    // Hiding: the party's members who know all the same where it is; to them it is as plain as anybody.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Found = null);
// Reckless lasts to the start of the own next turn; SteadyAim and Rooted to the end of the own turn;
// Sneak is once per turn (anyone's); the rest belong to the own turn.
// Run: feet moved in one straight direction (RunDx, RunDy) up to now, for a charge.
public sealed record StandardTurn(bool Attacked = false, bool Light = false, bool ExtraLight = false, bool Sneak = false, bool Reckless = false,
    bool Frenzy = false, bool Fury = false, string CleaveFrom = "", bool Cleaved = false, int Flurry = 0, bool SteadyAim = false, bool Rooted = false,
    int Run = 0, int RunDx = 0, int RunDy = 0, bool Again = false, bool Hasted = false, bool Shifted = false, bool Maintained = false,
    // Swift Quiver: the attacks its casting gave this turn, and whether the attack being made is one of them.
    int Volley = 0, bool FreeShot = false);
public sealed record StandardMasteryEffect(string Kind, string SourceId, int TurnEndsRemaining);
public sealed record StandardDroppedItem(string Id, int X, int Y,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Slot = null);
// Never projected to a client. The remaining continuation is saved with the triggering event.
public sealed class StandardCombatFlow
{
    public int SchemaVersion { get; set; } = 1;
    public List<StandardCombatStep> Steps { get; set; } = [];
    // Null preserves historical batch execution; a value is the last narrated log sequence.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NarratedThrough { get; set; }
}
public sealed class StandardCombatStep
{
    public string Kind { get; set; } = "";
    public string ActorId { get; set; } = "";
    public string TargetId { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? MonsterAttack { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public string[] Reacted { get; set; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardStrike? Strike { get; set; }
    public int SaveDc { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardAreaHit? Area { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public StandardMissiles? Missiles { get; set; }
}
// A leap: from the creature last hit to one not yet struck within the card's Leap feet. Remaining: leaps left;
// Ready: the last hit allows one now; the slot and damage type stay the casting's.
public sealed record StandardLeap(string SpellId, string FromId, int Remaining, int Slot, string Type, string[] Struck, bool Ready);
public sealed record StandardStrike(AttackRoll Roll, int Dice, int Die, string DamageType, bool Opportunity, bool Savage, bool GreatWeaponFighting, int GrazeDamage, bool UseMastery = false, int AbilityModifier = 0,
    // "ranged" or "thrown" (null is melee), the weapon, spell or stat-block attack name for the log, and the attack cantrip.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Mode = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? SpellId = null,
    // The player's weapon ("unarmed" for an Unarmed Strike), kept because a thrown one has left the hand, and damage added to the hit.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Arm = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StandardExtra[]? Extra = null,
    // A spell's damage dice that may add a die on their top roll (up to this many), and the slot level it was cast with.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Explode = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Slot = 0,
    // A Battle Master's maneuver on this attack (Maneuvers), with the second target of a Sweeping Attack; Parried: the damage a Parry takes off it.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Maneuver = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Parried = 0,
    // A magic weapon that deals its weapon dice's maximum to this target (Hew against plants): those dice are not rolled.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Maximum = false);
// Sneak Attack, Divine Smite and the like: dice doubled by a critical hit, then a flat amount.
// Source: the resource it was paid with, for what may be used only once on a hit.
public sealed record StandardExtra(string Name, int Dice, int Die, int Flat, string DamageType,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Source = null);

// The darts of a spell (Magic Missile) and where they go.
public sealed record StandardMissiles(string SpellId, string SourceKey, int Count, string[] Targets, int SlotLevel);
// Parts: a spell's damage, rolled once for everyone it reaches (Ice Storm's Bludgeoning and Cold). Slot: the spell's slot level,
// for the per-turn damage of what a failed save leaves (Ensnaring Strike).
public sealed record StandardAreaHit(string SpellId, string Ability, int Dc, StandardDamagePart[] Parts, bool HalfOnSave, int CoverBonus = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Slot = 0,
    // A monster's save (SpellId ""): its action, the effect and the damage already rolled for this target.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] StandardMonsterHit? Monster = null,
    // The caster's pick for this target: Command's order, Blindness/Deafness's condition.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Choice = null);
public sealed record StandardMonsterHit(string Action, string Label, RuleEffect Effect, StandardDamagePart[] Damage);
public sealed record StandardDamagePart(int Amount, string Type);
