using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiceRealm.Server.Domain;

// What the server settles for each spell a character can learn (scripts/build_spell_cards.py writes them from
// the rules source). Complete: the card covers the whole spell; otherwise the DM rules on it.
// Time: "action", "bonus", "reaction" (Trigger "hit", "damaged", "falling"), "after-hit" (a Bonus Action right
// after a "melee-hit", "ranged-hit" or "weapon-hit"), "long" (a minute or more: not in combat).
// Range in feet (0 self; Touch: 5). Target: "self", "creature", "creatures" (up to Count, PerSlot more per
// slot level above the spell's), "area", "none". Who it may be: "any", "ally", "foe"; Seen: one the caster sees (for an area: only creatures that can see it, Hypnotic Pattern).
// Attack "melee"/"ranged", or Save (Half on a success; NoCover ignores cover; SaveAdvantage "fighting" or
// "large"; AutoSucceed "sleepless"). Damage (DamageChoices: the caster picks the type) grows by Upcast per slot
// level above (on the per-turn damage when there is no other), and a cantrip's by tier. HurtDie: the die against
// a wounded target; Explode: a top roll adds a die, up to the spellcasting modifier; Beams: a cantrip's tiers
// are separate attacks; Rays: a spell's separate attacks, PerSlot more per slot level above (Scorching Ray); Darts: Magic Missile; Leap: a hit may leap within this many feet.
// Heal and TempHp (+ the spellcasting modifier with HealAbility) grow per slot level as well. Effect: what a hit,
// a failed save or (with neither) the casting does; RepeatSave: the ability of its repeated save when there is no first
// one (Searing Smite); TurnUpcast: its per-turn damage per slot level above; Versus: creature types that take
// VersusDamage more (added to the first damage part); Ready: the casting readies the attack, and while it lasts a Magic
// action makes it (Produce Flame); Skills: the skills the caster picks one of (Guidance); Commands: the orders the caster chooses from, one for every target (Command);
// ZoneSave: the area lasts, and a creature that enters it (once a turn) or ends its turn there saves again against the damage and
// effect, or just takes the damage when there is no save (Grease, Insect Plague).; Sustain: on the caster's later turns, a Bonus Action deals it again to the creature
// the spell holds, hit or miss, until it is out of range or behind Total Cover (Witch Bolt); Escape: an action's Athletics check against the save DC ends it,
// by the creature itself ("self") or one within its reach ("reach"), or another creature within reach ends it with an action and no check ("shake"), or the creature spends its action to repeat the save ("save");
// Revive: a dead creature that died no more than this many seconds ago returns to life, with 1 Hit Point or all of them (ReviveFull),
// its poisons (Cures) gone, and with Ordeal a penalty to its D20 Tests (Raise Dead);
// ZoneBlocks: nothing passes through the area (Wall of Force, Wall of Stone); one that deals damage as it appears goes up where
// creatures stand, each moved out to the nearest free space before it saves (Wall of Ice); ZoneOpaque: no one sees through it (Wall of Fire);
// ZoneCover: the cover it gives across it (Blade Barrier: 5); ZoneStartDamage: damage, no save, to a creature starting its turn in it
// (Hunger of Hadar's cold); ZoneNoVerbal: no spell with a Verbal component is cast in it (Jallarzi's Storm of Radiance);
// CastSeconds: a casting of a minute or more takes this long (only outside a fight); ZoneCap: the area is gone once it has dealt this much damage (Guardian of Faith).
// HpAtMost: the target's Hit Points decide (Power Word Stun, Kill): at most this, the Effect lands (Kills: it dies); more, the damage
// or the SavedEffect instead. TempHpPool: Temporary Hit Points shared evenly among the targets (Power Word Fortify);
// ConditionChoices: the condition of the effect is the caster's pick (Blindness/Deafness); SavedEffect: what a successful save brings instead; Moves: when its creature drops to 0 HP, a later
// Bonus Action moves it to another; Terrain: the area is Difficult Terrain while the spell lasts (its concentration, or its duration). Burst: a save around
// the target after the attack. Area Others: it spares the caster. Duration in rounds.
// Damage may have several parts, each of its own type, rolled once for everyone (Ice Storm); DamageChoices replaces the type of the part
// whose type is the first choice, and an Upcast part adds to the part of its type. MissHalf: a miss still deals half the first damage
// (Melf's Acid Arrow). SaveWorse: creature types with Disadvantage on the save (Shatter); AutoFail: types that fail it (Blight).
// Drain: a failed save lowers the Hit Point maximum by the damage taken, not below 1 (Harm); Dust: a creature it drops to 0 HP dies
// (Disintegrate). Chain: after the first target, Count more within this many feet of it (Chain Lightning). HealFull: the target regains
// all its Hit Points; HealPool: Hit Points shared out among the targets, the most hurt first (Mass Heal); Cures: conditions the healing
// ends ("exhaustion": one level, "drain": a lowered maximum, "curse": a curse spell's hold), CureOne: only the one the caster picks.
// Curse: its hold is a curse (Greater Restoration ends it). Abilities: the caster picks one for the effect's CheckFavored (Enhance
// Ability). Tiers: slot levels from which the effect's WeaponBonus, Strikes dice and MaxHp grow by their base again (Magic Weapon:
// +2 from 3rd, +3 from 6th; Aid: 5 more for each level above 2nd).
// A lasting area (Lasting): ZoneWhen, when a creature saves against it or just takes its damage ("cast": those in it when it appears,
// "enter": moving or being moved into it, once a turn, "start"/"end": starting or ending its turn there, "caster": one of the caster's
// foes in it at the start of each of the caster's turns, Faithful Hound's bite); ZoneSlow: it is Difficult
// Terrain for the caster's foes only (Spirit Guardians halves their Speed); ZoneObscures: it is Heavily Obscured (Fog Cloud, Darkness:
// no one sees into or out of it); ZoneSilent: no sound (no spells with a Verbal component cast in it, Immunity to Thunder there);
// ZoneMoveDamage: the damage again for every 5 feet moved in it (Spike Growth); ZoneFollows: an emanation that moves with its caster;
// ZoneMove: feet the area can be moved on later turns with ZoneMoveTime ("action" or "bonus"; Moonbeam, Flaming Sphere), creatures it
// moves onto save; ZoneDrift: feet it drifts away from the caster at each of the caster's turn starts (Cloudkill); Aura: the effect
// holds on the caster and its allies while they are in the area (Crusader's Mantle). Again: on later turns while it lasts, the casting's
// attack, area or healing is made again without a slot, as an "action", a "bonus" action, or once each "turn" for free (Call Lightning,
// Spiritual Weapon, Aura of Vitality). DamageAbility: the spellcasting modifier is added to the first damage part; Lifesteal: the caster
// regains half the damage dealt (Vampiric Touch). AreaPerSlot: feet the area's size grows per slot level above (Fog Cloud).
// Teleport: the caster teleports up to this many feet to an unoccupied space (one it can see when Seen: Misty Step); Companion: one
// willing creature within 5 feet comes along, to a space next to the caster's (Dimension Door).
public sealed record SpellDice(int Count, int Die, int Bonus);
// A wall: a straight line Size feet long anywhere in range, Side feet more on the side away from the caster (Wall of Fire's burning side).
public sealed record SpellArea(string Shape, int Size, string Origin, bool Choice, bool Others, int Side = 0, int Width = 0);
// A cantrip that works through a weapon: Ids, the weapons it takes (none: any held weapon the caster is proficient with);
// Melee: only its melee attacks; Type: a damage type the hit can deal instead of the weapon's; Dice: the weapon's damage dice
// by cantrip tier (levels 1/5/11/17; none: unchanged); Extra: extra damage by tier; Strike: casting makes one attack with
// the weapon now (True Strike), else the caster holds the effect for the duration (Shillelagh). The attack uses the
// spellcasting ability.
public sealed record SpellWeapon(string[] Ids, bool Melee, string Type, RuleDamage[] Dice, RuleDamage[] Extra, bool Strike);
// A material component with a cost: Items, the inventory items that are it; Consumed: casting uses one up.
public sealed record SpellMaterial(string[] Items, bool Consumed);
// ZoneWards: its emanation is a barrier no creature crosses but its caster and those of these types (Antilife Shell: Constructs and
// Undead); the spell ends if the caster's move would force another across.
// ZoneGlobe: spells of this level or lower (one higher per slot level above) cast from outside its emanation, which stays where it was
// laid, can't affect anything within it, its caster's own space included (Globe of Invulnerability).
// Dispels: the spells on its target end, those no higher than the slot at once, each higher one on a check of the spellcasting ability
// against 10 plus its level (Dispel Magic).
// Counters: a creature casting a spell (Trigger "cast") that fails its save loses the spell and the action it took (Counterspell).
// Respite: its targets also gain a Short Rest's benefits, and none can be affected by it again before a Long Rest (Prayer of Healing).
// ZoneShots: the area is gone once it has struck this many times, two more per slot level above (Cordon of Arrows).
// HitDice: the caster rolls and expends this many of its Hit Point Dice (one more per slot level above), regaining their total plus its
// spellcasting modifier (Arcane Vigor).
// ZoneDeflects: ranged weapon attacks whose line crosses the wall miss (Wind Wall).
// HoldsOne: a lasting area that holds one creature at a time: while its effect is on anyone, no other is made to save (Conjure Elemental).
// Volley: its casting gives that many attacks with one of these ammunition weapons, needing no Attack action and no ammunition
// (Swift Quiver; Again "bonus" makes it each later turn).
// Variants: the named effects the caster picks one of for each target (Bestow Curse's curses), in place of Effect; an effect's
// Damage is rolled for its target, halved on a success when Half (Prismatic Spray's rays). VariantRoll: each target's is rolled
// instead, a die with one face more than there are variants, the top face meaning two of them (rolled again, the top face rerolled).
// Breath: the area its effect's holder may exhale with a Magic action while it lasts, each creature in it saving against the caster's DC
// (Dragon's Breath); the damage is the effect's Breath, its type the one picked from DamageChoices.
// AllyEffect: what it does to the caster's side, with no save, while a foe saves against Effect (Enlarge on a friend, Reduce on a foe).
// Answer: while its effect lasts, right after taking damage from a creature it sees within Range feet, the caster may take a
// Reaction to make that creature save or suffer Effect (Fount of Moonlight's blinding glare).
public sealed record SpellVolley(int Attacks, string[] Weapons);
public sealed record SpellVariant(string Id, string Label, RuleEffect Effect);
public sealed record SpellAnswer(int Range, string Save, RuleEffect Effect);
// Dispel Evil and Good: a Magic action that ends the spell, sending a creature of these types within Range home on a failed save, or
// freeing a creature within Range of a charm or fear from them.
public sealed record SpellDismissal(int Range, string Save, string[] Types);
public sealed record SpellBurst(SpellArea Area, string Save, bool Half, RuleDamage[] Damage, RuleDamage[] Upcast);
// Summon: creatures on the caster's side (Summon Beast) in one of Forms, their stat block at the spell's base Level, placed on a free
// space within Range. A higher slot adds AcPerSlot AC, HpPerSlot Hit Points and 1 to each attack's first damage (a die of it when
// DicePerSlot: Animate Objects), and they make attacks equal to half the slot; the attack bonus, save DCs and Proficiency Bonus are the
// caster's, and AbilityDamage adds the caster's spellcasting modifier to the first damage. Forms: the shapes chosen at casting (Air,
// Land, Water); a form's Weight is how many of the caster's spellcasting modifier one creature counts as (0: just one is summoned).
public sealed record SpellSummon(string Name, int Level, int HpPerSlot, int AcPerSlot, bool DicePerSlot, bool AbilityDamage, SummonForm[] Forms)
{
    public bool Valid(int level) => Level == level && Name is { Length: > 0 and <= 40 } && HpPerSlot is >= 0 and <= 20 && AcPerSlot is 0 or 1 && Forms is { Length: > 0 and <= 6 } &&
        Forms.All(f => f is not null && f.Id is { Length: > 0 and <= 40 } && f.Label is { Length: > 0 and <= 40 } && f.Stats is not null && f.Stats.Valid() && f.Stats.Attacks.Length > 0 &&
            f.Weight is >= 0 and <= 3) && Forms.Select(f => f.Id).Distinct().Count() == Forms.Length;
    // How many of a form one casting makes, given the caster's spellcasting modifier.
    public static int Count(SummonForm form, int ability) => form.Weight == 0 ? 1 : Math.Max(0, ability) / form.Weight;
    // The stat block cast with a slot: the caster's attack bonus, save DC, Proficiency Bonus and spellcasting modifier.
    public MonsterStats At(SummonForm form, int slot, int attackBonus, int dc, int proficiency, int ability)
    {
        int above = slot - Level; var s = form.Stats;
        static RuleEffect? Dc(RuleEffect? e, int dc) => e is null ? null :
            e with { Save = e.Save is { } save ? save with { Dc = dc } : null, EscapeDc = e.EscapeDc > 0 ? dc : 0, Then = Dc(e.Then, dc) };
        return s with
        {
            ArmorClass = s.ArmorClass + AcPerSlot * above, HitPoints = s.HitPoints + HpPerSlot * above, ProficiencyBonus = proficiency,
            Attacks = s.Attacks.Select(a => a with
            {
                Bonus = attackBonus, Effect = Dc(a.Effect, dc),
                Damage = [a.Damage[0] with { Count = a.Damage[0].Count + (DicePerSlot ? above : 0), Bonus = a.Damage[0].Bonus + (DicePerSlot ? 0 : above) + (AbilityDamage ? ability : 0) }, .. a.Damage[1..]]
            }).ToArray(),
            SaveActions = s.SaveActions.Select(a => a with { Effect = Dc(a.Effect, dc)! }).ToArray(),
            Multiattack = s.Multiattack?.Select(o => o.ToDictionary(p => p.Key, p => p.Value == 0 ? 0 : slot / 2)).ToArray()
        };
    }
}
// Replaces: an after-hit spell whose damage the target takes instead of the attack's own damage and effects, half of it on a miss
// (Lightning Arrow, cast on a "ranged-attack": a ranged weapon attack that hits or misses); its Burst follows either way.
// Distinct: each of its Rays at a creature it hasn't struck this casting (Steel Wind Strike); Beside: after each attack the caster
// teleports to a free space beside the target, provoking nothing.
// Maintain: on each later turn the caster must spend this ("action") to keep the spell, or it ends (Crown of Madness).
// HpTiers: on a failed save, the tier with the lowest HpAtMost the target's current Hit Points are within (Divine Word): its Effect, or
// death when it Kills; after a smite's damage, the tier the target is left within brings its save (Banishing Smite). Exiles: creature types a failed save sends off the battlefield for good (back to their own plane).
public sealed record SpellHpTier(int HpAtMost, bool Kills, RuleEffect? Effect);
public sealed record SummonForm(string Id, string Label, MonsterStats Stats, int Weight);
public sealed record SpellCard(string Id, string Label, int Level, string Time, string Trigger, int Range, bool Touch, string Target, string Who,
    int Count, int PerSlot, bool Seen, string[] CreatureTypes, SpellArea? Area, string Attack, string Save, bool Half, bool NoCover,
    string SaveAdvantage, string AutoSucceed, RuleDamage[] Damage, string[] DamageChoices, RuleDamage[] Upcast, bool Cantrip, int HurtDie,
    bool Explode, bool Beams, int Rays, int Darts, int Leap, SpellDice? Heal, bool HealAbility, SpellDice? HealUpcast, SpellDice? TempHp, SpellDice? TempHpUpcast,
    bool Stabilize, RuleEffect? Effect, string RepeatSave, RuleDamage[] TurnUpcast, string[] Versus, RuleDamage[] VersusDamage, bool Ready, RuleDamage[] Sustain, SpellWeapon? Weapon, string[] Skills, string[] Commands, bool ZoneSave,
    SpellMaterial? Material, string Escape, bool Moves, bool Terrain, SpellBurst? Burst,
    bool MissHalf, string[] SaveWorse, string[] AutoFail, bool Drain, bool Dust, int Chain, bool HealFull, int HealPool, string[] Cures, bool CureOne, bool Curse, string[] Abilities, int[] Tiers,
    string[] ZoneWhen, bool ZoneSlow, bool ZoneObscures, bool ZoneSilent, bool ZoneMoveDamage, bool ZoneFollows, int ZoneMove, string ZoneMoveTime, int ZoneDrift,
    bool Aura, string Again, bool DamageAbility, bool Lifesteal, int AreaPerSlot, int Teleport, bool Companion, string[] ConditionChoices, RuleEffect? SavedEffect, long Revive, bool ReviveFull, bool Ordeal, int HpAtMost, bool Kills, int TempHpPool,
    bool ZoneBlocks, bool ZoneOpaque, int ZoneCover, RuleDamage[] ZoneStartDamage, int ZoneCap, int CastSeconds, bool ZoneNoVerbal, SpellSummon? Summon, SpellHpTier[] HpTiers, string[] Exiles, string Maintain, bool Distinct, bool Beside, bool Replaces, SpellAnswer? Answer, RuleEffect? AllyEffect, SpellBurst? Breath, SpellVariant[] Variants, bool VariantRoll, SpellVolley? Volley, bool HoldsOne, bool ZoneDeflects, string[] ZoneWards, int HitDice, int ZoneShots, SpellDismissal? Dismissal, bool Respite, bool Counters, bool Dispels, int ZoneGlobe,
    int Duration, bool Concentration, bool Complete)
{
    private static bool Dice(SpellDice? d) => d is null || d.Count is >= 0 and <= 20 && d.Die is 0 or 4 or 6 or 8 or 10 or 12 && (d.Count == 0) == (d.Die == 0) && d.Bonus is >= 0 and <= 100;
    public static readonly string[] Curable = [.. Rules.Conditions, "exhaustion", "drain", "curse"];
    private static bool Shape(SpellArea? a) => a is null || a.Shape is "sphere" or "cylinder" or "cone" or "cube" or "emanation" or "line" or "square" or "wall" &&
        a.Size is >= 5 and <= 120 && a.Size % 5 == 0 && a.Origin is "self" or "point" or "target" && (a.Shape == "wall" ? a.Origin == "point" : a.Side == 0) && a.Side is >= 0 and <= 20 && a.Side % 5 == 0 &&
        (a.Width == 0 || a.Shape == "line" && a.Width is >= 10 and <= 30 && a.Width % 5 == 0);
    private static bool Ability(string s) => s == "" || Rules.AbilityNames.Contains(s);
    // An area that stays on the board while the spell lasts.
    [JsonIgnore] public bool Lasting => ZoneGlobe > 0 || ZoneWards.Length > 0 || ZoneDeflects || Terrain || ZoneSave || ZoneSlow || ZoneObscures || ZoneSilent || ZoneMoveDamage || Aura || ZoneBlocks || ZoneOpaque || ZoneCover > 0 || ZoneNoVerbal ||
        ZoneStartDamage.Length > 0;
    public bool Valid() => Id is { Length: > 0 and <= 80 } && Label is { Length: > 0 and <= 80 } && Level is >= 0 and <= 9 &&
        Time is "action" or "bonus" or "reaction" or "after-hit" or "long" &&
        (Time == "reaction" ? Trigger is "hit" or "damaged" or "falling" or "cast" : Time == "after-hit" ? Trigger is "melee-hit" or "ranged-hit" or "weapon-hit" or "ranged-attack" : Trigger == "") &&
        Range is >= 0 and <= 2640000 && (!Touch || Range == 5) && Target is "self" or "creature" or "creatures" or "area" or "none" && Who is "any" or "ally" or "foe" &&
        Count is >= 1 and <= 12 && PerSlot is 0 or 1 && (Target == "area") == (Area is not null) && Shape(Area) &&
        CreatureTypes is { Length: <= 4 } && Attack is "" or "melee" or "ranged" && Ability(Save) && (Attack == "" || Save == "" || Burst is not null) &&
        (!Half || Save != "") && SaveAdvantage is "" or "fighting" or "large" && (AutoSucceed is "" or "sleepless" or "construct" or "undead") &&
        Damage is { Length: <= 3 } && Damage.All(Rules.Dice) && DamageChoices is { Length: 0 or > 1 } && DamageChoices.All(Rules.DamageTypes.Contains) &&
        (DamageChoices.Length == 0 || Damage.Length == 0 || Damage.Any(d => d.Type == DamageChoices[0])) && Damage.Select(d => d.Type).Distinct().Count() == Damage.Length &&
        Upcast is { Length: <= 3 } && Upcast.All(Rules.Dice) && Upcast.All(u => Damage.Any(d => d.Type == u.Type) || Damage.Length == 0 && Effect?.Mods?.Strikes.Any(d => d.Type == u.Type) == true) && HurtDie is 0 or 12 && (Rays == 0 || Rays is >= 2 and <= 10 && Attack != "" && !Cantrip && !Beams) && Darts is >= 0 and <= 10 && Leap is >= 0 and <= 60 &&
        Dice(Heal) && Dice(HealUpcast) && Dice(TempHp) && Dice(TempHpUpcast) && Rules.Valid(Effect) && Escape is "" or "self" or "reach" or "shake" or "save" && Rules.Valid(SavedEffect) && (SavedEffect is null || (Save != "" || HpAtMost > 0) && Effect is not null) &&
        ConditionChoices is { Length: 0 or > 1 and <= 4 } && ConditionChoices.All(Rules.Conditions.Contains) &&
        (ConditionChoices.Length == 0 || Effect?.Conditions is [var picked] && picked == ConditionChoices[0] && Commands.Length == 0) &&
        Ability(RepeatSave) && (RepeatSave == "" || Save == "" && Effect?.Ends is "repeat" or "repeat-start") && TurnUpcast is { Length: <= 1 } && TurnUpcast.All(Rules.Dice) &&
        Versus is { Length: <= 4 } && (Versus.Length == 0) == (VersusDamage.Length == 0) && VersusDamage.All(v => Damage.Length > 0 && v.Die == Damage[0].Die && v.Type == Damage[0].Type && v.Bonus == 0) &&
        VersusDamage.Length <= 1 && (!Ready || Attack != "" && Time == "bonus") && Sustain is { Length: <= 1 } && Sustain.All(Rules.Dice) &&
        (Sustain.Length == 0 || Concentration && Attack != "" && Effect is not null) &&
        Skills is { Length: <= 18 } && Skills.All(Rules.Skills.Contains) && (Skills.Length == 0 || Effect?.Mods is { Guide: > 0 }) &&
        (Effect?.Mods is not { Reduce: > 0 } || DamageChoices.Length > 1) &&
        Commands is { Length: <= 5 } && Commands.All(Rules.Orders.Contains) && (Commands.Length == 0 || Save != "" && Effect is not null && Damage.Length == 0) &&
        (!ZoneSave || Area is not null && (Concentration || Duration > 0) && (Save != "" || Damage.Length > 0) && (Effect is not null || Damage.Length > 0)) &&
        (Material is not { } m || m.Items is { Length: > 0 and <= 6 } && m.Items.All(id => id is { Length: > 0 and <= 40 })) &&
        (Weapon is not { } w || Cantrip && Damage.Length == 0 && Attack == "" && Save == "" && w.Ids.Length <= 4 && w.Ids.All(id => id is { Length: > 0 and <= 40 }) &&
            Rules.DamageTypes.Contains(w.Type) && w.Dice.Length is 0 or 4 && w.Extra.Length is 0 or 4 && w.Dice.Concat(w.Extra).All(Rules.Dice) &&
            (w.Strike ? Target == "creature" && Effect is null : Target == "self" && Effect is not null)) &&
        (Escape is "" or "shake" or "save" || Effect?.Conditions.Any(x => x is "Restrained" or "Grappled") == true) && (!Moves || Concentration) && (!Terrain || Area is not null) &&
        (Burst is null || Shape(Burst.Area) && Burst.Area.Origin == "target" && Rules.AbilityNames.Contains(Burst.Save) && Burst.Damage.All(Rules.Dice) && Burst.Upcast.All(Rules.Dice)) &&
        (!MissHalf || Attack != "" && Damage.Length > 0) && SaveWorse is { Length: <= 4 } && AutoFail is { Length: <= 4 } && (SaveWorse.Length + AutoFail.Length == 0 || Save != "") &&
        (!Drain && !Dust || Save != "" && Damage.Length > 0) && Chain is 0 or >= 5 and <= 60 && (Chain == 0 || Target == "creatures" && Save != "") &&
        (!HealFull && HealPool == 0 || Heal is null) && HealPool is >= 0 and <= 1000 && Cures is { Length: <= 8 } && Cures.All(Curable.Contains) && (!CureOne || Cures.Length > 1) &&
        Abilities is { Length: 0 or > 1 } && Abilities.All(Rules.AbilityNames.Contains) && (Abilities.Length == 0 || Effect?.Mods is { CheckFavored: "" }) &&
        Tiers is { Length: <= 8 } && Tiers.All(t => t > Level && t <= 9) && Tiers.Distinct().Count() == Tiers.Length &&
        (Effect?.Mods is not { ResistChoice: true } || DamageChoices.Length > 1) &&
        ZoneWhen is { Length: <= 4 } && ZoneWhen.All(w => w is "cast" or "enter" or "start" or "end" or "caster") && ZoneWhen.Distinct().Count() == ZoneWhen.Length &&
        (ZoneWhen.Length > 0) == ZoneSave && (!Lasting || Area is not null) && (!ZoneFollows || Area is { Origin: "self", Shape: "emanation" }) &&
        ZoneMove is >= 0 and <= 120 && (ZoneMove == 0 ? ZoneMoveTime == "" : ZoneMoveTime is "action" or "bonus" or "free" && Area is { Origin: "point" } or { Origin: "self", Shape: "line" or "cone" }) &&
        ZoneDrift is >= 0 and <= 30 && (ZoneDrift == 0 || Area is { Origin: "point" }) && (!Aura || ZoneFollows && Effect?.Mods is not null && Save == "") &&
        (Time == "long") == (CastSeconds > 0) && CastSeconds <= 86400 && (!ZoneNoVerbal || Area is not null) &&
        ZoneCover is 0 or 2 or 5 && ZoneStartDamage is { Length: <= 1 } && ZoneStartDamage.All(Rules.Dice) && ZoneCap is >= 0 and <= 500 && (ZoneCap == 0 || ZoneSave) &&
        (!ZoneBlocks || Area?.Shape == "wall" && (Damage.Length == 0 || ZoneWhen is ["cast"] && Save != "")) &&
        HpAtMost is >= 0 and <= 500 && (HpAtMost == 0 ? !Kills : Target == "creature" && Save == "" && Attack == "" && (Kills ? Effect is null : Effect is not null)) &&
        TempHpPool is >= 0 and <= 500 && (TempHpPool == 0 || TempHp is null && Target is "creature" or "creatures") &&
        Revive >= 0 && (Revive == 0 ? !ReviveFull && !Ordeal : Target == "creature" && Touch && Who == "ally" && Heal is null && Effect is null) &&
        HpTiers is { Length: <= 4 } && HpTiers.All(t => t is not null && t.HpAtMost is > 0 and <= 500 && t.Kills == (t.Effect is null) && Rules.Valid(t.Effect)) &&
        HpTiers.Select(t => t.HpAtMost).Distinct().Count() == HpTiers.Length && (HpTiers.Length == 0 || Save != "" && Effect is null) &&
        (Answer is null || Target == "self" && Concentration && Effect is not null && Answer.Range is >= 5 and <= 120 && Rules.AbilityNames.Contains(Answer.Save) &&
            Rules.Valid(Answer.Effect) && Answer.Effect.Conditions.Length > 0) &&
        Variants is { Length: <= 12 } && Variants.Select(v => v?.Id).Distinct().Count() == Variants.Length &&
        Variants.All(v => v is not null && v.Id is { Length: > 0 and <= 40 } && v.Label is { Length: > 0 and <= 40 } && v.Effect is not null && Rules.Valid(v.Effect)) &&
        (!VariantRoll || Variants.Length is >= 2 and <= 11 && Target == "area") &&
        (Variants.Length == 0 || Save != "" && Effect is not null && Commands.Length == 0 && Abilities.Length == 0 && ConditionChoices.Length == 0) &&
        (Dismissal is null || Dismissal.Range is > 0 and <= 30 && Ability(Dismissal.Save) && Dismissal.Save != "" && Dismissal.Types is { Length: > 0 and <= 6 } && Concentration && Target == "self") &&
        ZoneGlobe is >= 0 and <= 9 && (ZoneGlobe == 0 || Area is { Origin: "self", Shape: "emanation" } && !ZoneFollows) &&
        (!Dispels || Target == "creature" && Save == "" && Effect is null && Damage.Length == 0) &&
        (!Counters || Trigger == "cast" && Target == "creature" && Save != "" && Effect is null && Damage.Length == 0) &&
        (!Respite || Time == "long" && Target == "creatures" && Who == "ally" && Heal is not null) &&
        ZoneShots is >= 0 and <= 4 && (ZoneShots == 0 || ZoneSave && ZoneCap == 0 && Damage.Length > 0) &&
        HitDice is >= 0 and <= 2 && (HitDice == 0 || Target == "self" && Effect is null && Damage.Length == 0 && Heal is null) &&
        (ZoneWards.Length == 0 || ZoneFollows && ZoneWards.Length <= 4) &&
        (!ZoneDeflects || Area?.Shape == "wall") &&
        (!HoldsOne || ZoneSave && Effect is not null) &&
        (Volley is null || Target == "self" && Effect is null && Damage.Length == 0 && Volley.Attacks is >= 1 and <= 4 && Volley.Weapons is { Length: > 0 and <= 8 } &&
            Volley.Weapons.All(id => PlayCatalog.Equipment(id)?.Properties.Contains("A") == true)) &&
        (Breath is null || Shape(Breath.Area) && Breath.Area.Origin == "self" && Breath.Area.Shape is "cone" or "line" && Rules.AbilityNames.Contains(Breath.Save) &&
            Breath.Damage is [var breathed] && Rules.Dice(breathed) && Breath.Upcast.All(Rules.Dice) && Target is "self" or "creature" && Effect?.Mods is not null && Damage.Length == 0) &&
        (AllyEffect is null || Who == "any" && Target is "creature" or "creatures" or "area" && Save != "" && Effect is not null && Rules.Valid(AllyEffect)) &&
        (!Distinct || Rays > 1) && (!Replaces || Time == "after-hit" && Damage.Length > 0 && Target == "creature") && (!Beside || Attack != "" && Target == "creature") &&
        Exiles is { Length: <= 6 } && (Maintain == "" || Maintain == "action" && Concentration) && (Exiles.Length == 0 || Save != "") &&
        (Summon is null || Target == "self" && Effect is null && Damage.Length == 0 && Summon.Valid(Level)) &&
        Teleport is >= 0 and <= 1000 && Teleport % 5 == 0 && (Teleport == 0 || Target == "self" && Effect is null) && (!Companion || Teleport > 0) &&
        AreaPerSlot is 0 or 5 or 10 or 20 && (AreaPerSlot == 0 || Area is not null) && Again is "" or "action" or "bonus" or "turn" && (Again == "" || Concentration) && (!DamageAbility || Damage.Length > 0) && (!Lifesteal || Attack != "" && Damage.Length > 0) &&
        Duration is >= 0 and <= 432000;
}

public static class SpellCards
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true
    };
    private static readonly Lazy<Dictionary<string, SpellCard>> cards = new(() =>
    {
        using var stream = typeof(SpellCards).Assembly.GetManifestResourceStream("DiceRealm.Play.spell-cards.json")!;
        var all = JsonSerializer.Deserialize<SpellCard[]>(stream, Json)!;
        if (all.Any(c => c is null || !c.Valid()) || all.Select(c => c.Id).Distinct().Count() != all.Length ||
            !all.Select(c => c.Id).Order().SequenceEqual(AdvancementCatalog.Get().Spells.Select(s => s.Id).Order()))
            throw new InvalidDataException("Spell cards do not match the spell catalog: " + string.Join(", ", all.Where(c => c is null || !c.Valid()).Select(c => c?.Id ?? "null")));
        return all.ToDictionary(c => c.Id);
    });
    public static IReadOnlyDictionary<string, SpellCard> All => cards.Value;
    public static SpellCard Get(string id) => cards.Value[id];
}
