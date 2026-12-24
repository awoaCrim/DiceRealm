namespace DiceRealm.Server.Domain;

// The vocabulary monster stat blocks and spell cards share. Choices lists the damage types an attacker
// may pick from; the first is the default.
public sealed record RuleDamage(int Count, int Die, int Bonus, string Type,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Choices = null);
public sealed record RuleSave(string Ability, int Dc);
// What a hit or a failed save does (a monster's attack or save action, a spell) beyond the attack's damage, in a small vocabulary the server applies:
// - who: MaxSize (Large or smaller), Exempt (creature types or species it skips), Charge (feet moved straight toward the target first);
// - Save: none means it simply happens on the hit; Damage lands on a failure (Half on a success);
// - Conditions hold until Ends: "" (Prone: until stood up; with EscapeDc: until the grapple ends), "target-turn-end",
//   "spell" (until the spell ends), "target-turn-start", "source-turn-start", "source-turn-end", "repeat" (save at the end of each of its turns),
//   "repeat-start" (save at the start of each of its turns, after its TurnDamage), "repeat-source-start" (one save at the start of its
//   source's next turn: a success ends it, a failure brings Then; Prismatic Spray's violet ray), "target-turn-end-save"
//   (save again at the end of its next turn; failing brings Then), "repeat-unseen" (save at the end of each of its turns that it
//   ends out of its source's sight: Fear), "repeat-three" (save at the end of each of its turns until three successes end it or
//   three failures bring Then, or keep it: Flesh to Stone, Contagion); Minutes caps it, Wake ends it on damage;
// - Grapples: how many creatures the monster can hold this way at once; LocksAttack: it can't use this attack while holding;
// - TurnDamage at the "start" or "end" of each of the held creature's turns, or when its repeated save "failed" (Phantasmal Killer); Push in feet (negative pulls);
//   Drain lowers the Hit Point maximum by the damage taken; ImmuneOnSave: a success makes the target immune to this action;
// - Mods: what it changes on the creature while it holds (a spell's buff or mark); HurtSave: each time it takes damage it repeats
//   the save, with Advantage; Flee: it must use its Reaction at once to move as far from the source as it can;
//   Command: what it does on its turns while it holds (Command: approach, drop, flee, grovel, halt); Distracts: it loses Concentration (Sleet Storm).
// Complete is false when the text says more than this; the remainder is the DM's.
public sealed record RuleEffect(string? MaxSize, string[] Exempt, int Charge, RuleSave? Save, RuleDamage[] Damage, bool Half,
    string[] Conditions, int EscapeDc, int Grapples, bool LocksAttack, string Ends, int Minutes, bool Wake,
    RuleDamage[] TurnDamage, string TurnDamageAt, int Push, bool Drain, bool ImmuneOnSave, RuleEffect? Then, bool Complete,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] RuleMods? Mods = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool HurtSave = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Flee = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Command = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Distracts = false);
// AttackDie and SaveDie: a die added to its attack rolls and saving throws (negative: taken from them); Ac and Speed (feet) are added;
// Exposed: attack rolls against it have Advantage; Warded: an attacker takes this die from the roll; Hampered: its attack rolls have
// Disadvantage; NoReactions, NoOpportunity (no Opportunity Attacks), NoHealing (regains no Hit Points); Dash: it may Dash as a Bonus
// Action (a spell's casting is the first Dash); Marked: extra damage when the source hits it with an attack roll; Strikes: extra damage
// its weapon attacks deal on a hit; Immune: spells (ids) that deal it no damage; Once: the first roll it changes ends it;
// Prevents: conditions it can't gain (only from creatures of the Guards types when there are any); Guards: creature types whose
// attack rolls against it have Disadvantage; TurnTempHp: Temporary Hit Points equal to the source's spellcasting modifier at the
// start of each of its turns; Retort: damage to a creature that hits it with a melee attack; NeedsTempHp: it ends when its
// Temporary Hit Points run out; Deters: a creature targeting it with an attack roll must pass this save against the source's DC or
// choose another target or lose the attack, and it ends when the holder attacks or casts a spell; Reduce: once a turn, damage of
// ReduceType it takes is a die less (Resistance); Guide: a die added to its ability checks with GuideSkill (Guidance). The type and
// skill are the caster's choice, filled in when the spell lands; ArmorBase: without armor its base AC is this plus DEX (Mage Armor),
// and donning armor ends it. Duel (Compelled Duel): Disadvantage on attack rolls against anyone but its source, no willing move to
// a space more than 30 feet from the source; it ends when the source attacks or casts a spell on another enemy, an ally of the
// source damages it, or the source ends a turn more than 30 feet away.
// Resist: damage types it has Resistance to (ResistChoice: the one the caster picks); Invisible: it can't be seen; Breaks: it ends
// when the holder makes an attack roll, deals damage or casts a spell (Invisibility); Blurred: attack rolls against it have
// Disadvantage; Images: duplicates that may take a hit instead (Mirror Image: a d6 each, 3 or higher); AcFloor: its AC is at least
// this (Barkskin); WeaponBonus: attack and damage rolls with Weapon (the weapon it held when the spell landed) gain it, and Strikes
// only come with that weapon then; MaxHp: its Hit Point maximum and current Hit Points rise by this (Aid); DeathWard: the first drop
// to 0 HP leaves it at 1 and ends it; Favored: saves with Advantage (an ability, "death" saves, or saves against a condition);
// CheckFavored: ability checks with this ability have Advantage (Enhance Ability; the caster's pick when empty and the card offers
// abilities); MaxHealing: healing it receives from spells is the most the dice can give (Beacon of Hope); SaveBonus: added to its
// saving throws; Bond: damage it takes is dealt to the source too, and it ends if they are more than 60 feet apart or the source
// drops to 0 HP (Warding Bond). NoActions: it can take neither an action nor a Bonus Action (Stinking Cloud). Undrained: its Hit Point
// maximum can't be reduced; Rallies: starting its turn at 0 HP it regains 1 (Aura of Life). Halted: its Speed is 0 (Hypnotic Pattern).
// Hindered: abilities whose D20 Tests have Disadvantage (saves, and for Strength its melee attack rolls); Weakens: a die taken from
// the damage it deals (Ray of Enfeeblement). SaveBonusAbility: SaveBonus applies only to this ability's saves.
// Hasted: Speed doubled, and on each of its turns one more action for one attack, a Dash or a Disengage; when it ends, Incapacitated
// with Speed 0 until the end of its next turn. Slowed: Speed halved; an action or a Bonus Action on its turn, not both; one attack in
// an Attack action; a spell with a Somatic component fails on a d4 roll of 1 (Slow). Muddled: a die taken from its attack rolls,
// ability checks and Concentration saves (Synaptic Static). ResistOther: Resistance to the card's other damage choice, not the
// one picked (Fire Shield: a warm shield's retort is Fire, its resistance Cold). SeesInvisible: Invisible creatures are seen.
// NoSpells: it can't cast spells (Befuddlement). Advantaged: its attack rolls and ability checks have Advantage (Foresight).
// TurnHeal: Hit Points it regains at the start of each of its turns (Regenerate). Turned: it fights on its source's side (Dominate Person).
// Shielded: damage types it has Immunity to (Mind Blank: Psychic). Mist: its only Speed is its Fly Speed, and it can't attack (Gaseous Form).
// Aloft: held in the air (Levitate): it and creatures on the ground are out of each other's melee reach.
// Sealed: enclosed (Otiluke's Resilient Sphere): nothing from outside harms or affects it, and it moves at half Speed.
// Nearby: its Strikes come on any attack roll of its own that hits a creature within this many feet of it, spells too; Mire: the
// ground within this many feet of it is Difficult Terrain for its enemies (Conjure Minor Elementals).
// Fly: a Fly Speed of this many feet; on the flat board its Speed is at least this and Difficult Terrain costs it nothing extra (Fly).
// Spellguard: its saves against spells have Advantage, and one that succeeds against half damage takes none (Circle of Power).
// Goaded: its attack rolls against anyone but its source have Disadvantage (Goading Attack).
// Averse: its attack rolls against its source have Disadvantage; Dodges: at the start of each of its turns it saves (its hold's
// ability and DC) or must take the Dodge action that turn (Bestow Curse).
// Breath: the damage of the card's Breath its holder may exhale (Dragon's Breath), at the slot and type it was cast with.
// Unfavored: abilities whose checks and saves have Disadvantage, not its attack rolls (Reduce).
// A Strike with no damage type deals the weapon's (Enlarge).
// Melee: its Strikes come on melee attacks only, Unarmed Strikes too (Fount of Moonlight).
// Blinks: at the end of each of its turns a d6 of 4–6 sends it to the Ethereal Plane until its next turn starts (Blink).
// Confused: no Bonus Action or Reaction, and a d10 at the start of each of its turns decides what it does (Confusion). Banished: it is off the board while it lasts, and comes back where it was
// or to the nearest free space (Banishment). Unhindered: Difficult Terrain costs no extra, magic can't lower its Speed, and 5 feet of movement ends a grapple (Freedom of Movement).
public sealed record RuleMods(int AttackDie, int SaveDie, int Ac, int Speed, bool Exposed, int Warded, bool Hampered, bool NoReactions,
    bool NoOpportunity, bool NoHealing, bool Dash, RuleDamage[] Marked, RuleDamage[] Strikes, string[] Immune, bool Once,
    string[] Prevents, string[] Guards, bool TurnTempHp, RuleDamage[] Retort, bool NeedsTempHp, string Deters,
    int Reduce, string ReduceType, int Guide, string GuideSkill, int ArmorBase, bool Duel,
    string[]? Resist = null, bool ResistChoice = false, bool Invisible = false, bool Breaks = false, bool Blurred = false, int Images = 0,
    int AcFloor = 0, int WeaponBonus = 0, string Weapon = "", int MaxHp = 0, bool DeathWard = false, string[]? Favored = null,
    string CheckFavored = "", bool MaxHealing = false, int SaveBonus = 0, bool Bond = false, bool NoActions = false, bool Undrained = false, bool Rallies = false,
    bool Halted = false, string[]? Hindered = null, int Weakens = 0, string SaveBonusAbility = "", bool Hasted = false, bool Slowed = false,
    int Muddled = 0, bool ResistOther = false, bool SeesInvisible = false, bool Unhindered = false, bool NoSpells = false, bool Banished = false, bool Advantaged = false, int TurnHeal = 0, bool Turned = false, bool Confused = false, bool Blinks = false, bool Melee = false, string[]? Unfavored = null, RuleDamage[]? Breath = null, bool Averse = false, bool Dodges = false, bool Spellguard = false, int Fly = 0, int Nearby = 0, int Mire = 0, bool Sealed = false, bool Aloft = false, string[]? Shielded = null, bool Mist = false, bool Goaded = false);

public static class Rules
{
    public static readonly string[] Skills = ["Acrobatics", "Animal Handling", "Arcana", "Athletics", "Deception", "History", "Insight", "Intimidation",
        "Investigation", "Medicine", "Nature", "Perception", "Performance", "Persuasion", "Religion", "Sleight of Hand", "Stealth", "Survival"];
    public static readonly string[] AbilityNames = ["strength", "dexterity", "constitution", "intelligence", "wisdom", "charisma"];
    public static readonly string[] Conditions = ["Blinded", "Charmed", "Deafened", "Frightened", "Grappled", "Incapacitated", "Invisible", "Paralyzed", "Petrified",
        "Poisoned", "Prone", "Restrained", "Stunned", "Unconscious"];
    public static readonly RuleMods NoMods = new(0, 0, 0, 0, false, 0, false, false, false, false, false, [], [], [], false, [], [], false, [], false, "", 0, "", 0, "", 0, false);
    public static readonly string[] Orders = ["approach", "drop", "flee", "grovel", "halt"];
    public static readonly string[] DamageTypes = ["Acid", "Bludgeoning", "Cold", "Fire", "Force", "Lightning", "Necrotic", "Piercing", "Poison", "Psychic", "Radiant", "Slashing", "Thunder"];
    public static bool Dice(RuleDamage d) => d is not null && d.Count is >= 0 and <= 40 && d.Die is 0 or 4 or 6 or 8 or 10 or 12 or 20 && (d.Count == 0) == (d.Die == 0) &&
        d.Bonus is >= -10 and <= 60 && DamageTypes.Contains(d.Type) && (d.Choices is null || d.Choices.Length is > 1 and <= 13 && d.Choices.All(DamageTypes.Contains) && d.Choices[0] == d.Type);
    public static bool Size(string? s) => s is null or "T" or "S" or "M" or "L" or "H" or "G";
    public static bool Valid(RuleEffect? e, bool nested = false) => e is null || e.Exempt is { Length: <= 4 } && e.Exempt.All(x => x is { Length: > 0 and <= 40 }) &&
        Size(e.MaxSize) && e.Charge is >= 0 and <= 60 && (e.Save is null || AbilityNames.Contains(e.Save.Ability) && e.Save.Dc is >= 5 and <= 30) &&
        e.Damage is { Length: <= 4 } && e.Damage.All(Dice) && e.Conditions is { Length: <= 4 } && e.Conditions.All(Conditions.Contains) && e.Conditions.Distinct().Count() == e.Conditions.Length &&
        e.EscapeDc is 0 or >= 5 and <= 30 && (e.EscapeDc == 0 || e.Conditions.Contains("Grappled")) && e.Grapples is >= 0 and <= 8 &&
        (e.Command is null || Orders.Contains(e.Command)) && e.Ends is "" or "spell" or "target-turn-end" or "target-turn-start" or "source-turn-start" or "source-turn-end" or "repeat" or "repeat-start" or "repeat-source-start" or "target-turn-end-save" or "repeat-unseen" or "repeat-three" && e.Minutes is >= 0 and <= 1440 &&
        e.TurnDamage is { Length: <= 2 } && e.TurnDamage.All(Dice) && (e.TurnDamage.Length == 0 ? e.TurnDamageAt == "" : e.TurnDamageAt is "start" or "end" or "source" || e.TurnDamageAt == "failed" && e.Ends is "repeat" or "repeat-start" or "repeat-unseen" or "repeat-three") &&
        e.Push is >= -60 and <= 60 && (e.Then is null || !nested && Valid(e.Then, true)) && Valid(e.Mods);
    public static bool Valid(RuleMods? m) => m is null || m.AttackDie is 0 or 4 or -4 && m.SaveDie is 0 or 4 or -4 && m.Ac is >= -5 and <= 5 &&
        m.Speed is >= -30 and <= 30 && m.Speed % 5 == 0 && m.Warded is 0 or 4 && m.Marked is { Length: <= 1 } && m.Marked.All(Dice) &&
        m.Strikes is { Length: <= 1 } && m.Strikes.All(d => Dice(d) || d.Type == "" && Dice(d with { Type = "Force" })) && (m.Breath ?? []) is { Length: <= 1 } && (m.Breath ?? []).All(Dice) && m.Fly is >= 0 and <= 120 && m.Fly % 5 == 0 && m.Nearby is >= 0 and <= 60 && m.Mire is >= 0 and <= 60 && m.Immune is { Length: <= 2 } && m.Immune.All(id => id is { Length: > 0 and <= 80 }) &&
        m.Prevents is { Length: <= 4 } && m.Prevents.All(Conditions.Contains) && m.Guards is { Length: <= 8 } && m.Guards.All(t => t is { Length: > 0 and <= 40 }) &&
        m.Retort is { Length: <= 1 } && m.Retort.All(Dice) && (m.Deters == "" || AbilityNames.Contains(m.Deters)) &&
        m.Reduce is 0 or 4 && (m.ReduceType == "" || m.Reduce > 0 && DamageTypes.Contains(m.ReduceType)) &&
        m.Guide is 0 or 4 && (m.GuideSkill == "" || m.Guide > 0 && Skills.Contains(m.GuideSkill)) && m.ArmorBase is 0 or >= 11 and <= 20 &&
        (m.Resist ?? []) is { Length: <= 13 } && (m.Resist ?? []).All(DamageTypes.Contains) && (m.Shielded ?? []).All(DamageTypes.Contains) && (!m.Mist || m.Fly > 0) && m.Images is >= 0 and <= 3 && m.AcFloor is 0 or >= 10 and <= 25 &&
        m.WeaponBonus is >= 0 and <= 3 && m.Weapon.Length <= 80 && m.MaxHp is >= 0 and <= 100 && (m.Favored ?? []) is { Length: <= 8 } && (m.Unfavored ?? []).All(a => AbilityNames.Contains(a)) &&
        (m.Favored ?? []).All(f => AbilityNames.Contains(f) || f == "death" || Conditions.Contains(f)) && (m.CheckFavored == "" || AbilityNames.Contains(m.CheckFavored)) &&
        m.SaveBonus is >= -5 and <= 5 && (m.SaveBonusAbility == "" || m.SaveBonus != 0 && AbilityNames.Contains(m.SaveBonusAbility)) && (m.Hindered ?? []) is { Length: <= 6 } && (m.Hindered ?? []).All(AbilityNames.Contains) && m.Weakens is 0 or 4 or 6 or 8 && m.Muddled is 0 or 4 or 6 && m.TurnHeal is >= 0 and <= 10;
}
