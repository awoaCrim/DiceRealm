namespace DiceRealm.Server.Domain;

// A monster's stat block from the local rules package (XMM), frozen onto an enemy when it is placed.
// The server resolves with these numbers; the full text stays with the DM.
// Name: the stat block's own (English) name, which multiattack refers to; Label: the Chinese name players see.
public sealed record MonsterAttack(string Name, string Label, bool Melee, bool Ranged, int Bonus, int Reach, int Range, int LongRange,
    RuleDamage[] Damage, RuleDamage[] AdvantageDamage, RuleEffect? Effect, MonsterBloodied? Bloodied = null);
// While the monster (or Target: the one it hits) is Bloodied, this stands in for the first part of the damage: a swarm thinned out.
public sealed record MonsterBloodied(bool Target, RuleDamage Damage);
// Split: a reaction of a creature of these sizes with this many Hit Points left as it becomes Bloodied or meets this damage:
// two creatures one size smaller share its Hit Points. Rampage: a Bonus Action after hurting a creature already Bloodied
// (Uses times a day): half its Speed and one Attack.
public sealed record MonsterSplit(string[] Sizes, int HitPoints, string[] Damage);
public sealed record MonsterRampage(string Name, string Label, int Uses, string Attack);
// Shape: "one" creature within Range, "cone"/"line" (Size long, Width wide) and "emanation" (Size) from the monster,
// "sphere" (Size radius) on a point within Range, "space" (creatures in its space), "grappled" (one it holds), "" unknown.
// Seeing: the target must see the monster. Foes: only the monster's enemies ("each enemy", "of its choice").
public sealed record MonsterArea(string Shape, int Size, int Width, int Range, string? MaxSize, bool Seeing, bool Foes);
// Recharge: usable again on a d6 of at least this at the start of its turn; Uses: times per day (0 unlimited).
// When: "action", "bonus" (a Bonus Action), "death" (as it dies), "near-turn-start" (whoever starts a turn in the area saves),
// "own-turn-end" (an aura that harms at the end of its turns, with no save). WhileAble: not while it is Incapacitated.
// Spell: a spell from its Spellcasting, cast at this level (Magic Missile's darts land with no save; Counterspell can stop it).
public sealed record MonsterSaveAction(string Name, string Label, int Recharge, int Uses, string When, bool WhileAble, MonsterArea Area, RuleEffect Effect, int Spell = 0);
// Traits, Bonus Actions and Reactions the server applies, recognized by their wording. Advantage on its attack rolls:
// "ally-near-target" (an able ally within 5 feet of the target), "bloodied", "bloodied-melee", "target-hurt" (the target lacks Hit Points);
// "bloodied-saves" is Advantage on its saves.
// Regeneration at the start of its turns, unless it took RegenerationStoppedBy damage since its last. Evasion: on DEX saves for half.
// BonusActions: Dash, Disengage, Hide as a Bonus Action. Parry: AC against a melee hit; UncannyDodge: halves an attack's damage.
public sealed record MonsterFeatures(bool MagicResistance, int LegendaryResistance, string[] Advantage, bool Flyby, int Regeneration,
    string[] RegenerationStoppedBy, bool Evasion, bool UndeadFortitude, string[] BonusActions, int Parry, bool UncannyDodge,
    MonsterSplit? Split = null, MonsterRampage? Rampage = null)
{
    public bool Valid() => LegendaryResistance is >= 0 and <= 9 && Advantage is { Length: <= 4 } &&
        Advantage.All(a => a is "ally-near-target" or "bloodied" or "bloodied-melee" or "bloodied-saves" or "target-hurt") && Regeneration is >= 0 and <= 100 &&
        RegenerationStoppedBy is { Length: <= 3 } && (Regeneration > 0 || RegenerationStoppedBy.Length == 0) &&
        BonusActions is { Length: <= 3 } && BonusActions.All(a => a is "Dash" or "Disengage" or "Hide") && Parry is >= 0 and <= 10 &&
        (Split is null || Split.Sizes is { Length: 1 or 2 } && Split.Sizes.All(s => s is "S" or "M" or "L" or "H" or "G") && Split.HitPoints is >= 2 and <= 100 &&
            Split.Damage is { Length: <= 3 } && Split.Damage.All(Rules.DamageTypes.Contains)) &&
        (Rampage is null || Rampage.Name is { Length: > 0 and <= 120 } && Rampage.Label is { Length: > 0 and <= 120 } && Rampage.Uses is >= 0 and <= 9);
}
// Multiattack: each option maps attack names to counts; "any" is a count of attacks taken from the listed names in any mix.
public sealed record MonsterStats(string[] Size, string Type, string Cr, int ProficiencyBonus, int ArmorClass, int HitPoints, string HitDice,
    Dictionary<string, int> Speed, int Initiative, Dictionary<string, int> Abilities, Dictionary<string, int> Saves, Dictionary<string, int> Skills,
    int PassivePerception, string[] Resistances, string[] Immunities, string[] Vulnerabilities, string[] ConditionImmunities,
    MonsterAttack[] Attacks, MonsterSaveAction[] SaveActions, Dictionary<string, int>[]? Multiattack, bool MultiattackComplete,
    MonsterFeatures Features)
{
    private static bool Dice(RuleDamage d) => Rules.Dice(d);
    private static bool Size1(string? s) => Rules.Size(s);
    private static bool Effect(RuleEffect? e) => Rules.Valid(e);
    private static bool Names(string[]? values) => values is { Length: <= 40 } && values.All(v => v is { Length: > 0 and <= 120 });
    public bool Valid() =>
        Size is { Length: > 0 and <= 6 } && Size.All(s => s is "T" or "S" or "M" or "L" or "H" or "G") && Type is { Length: > 0 and <= 40 } && Cr is { Length: > 0 and <= 8 } &&
        ProficiencyBonus is >= 2 and <= 9 && ArmorClass is >= 1 and <= 30 && HitPoints is >= 1 and <= 1000 && HitDice is { Length: <= 40 } &&
        Speed is { Count: > 0 and <= 5 } && Speed.All(p => p.Key is "walk" or "fly" or "swim" or "climb" or "burrow" && p.Value is >= 0 and <= 200) &&
        Initiative is >= -10 and <= 30 && Rules.AbilityNames.All(a => Abilities?.GetValueOrDefault(a) is >= 1 and <= 30) && Abilities!.Count == 6 &&
        Rules.AbilityNames.All(a => Saves?.GetValueOrDefault(a, int.MinValue) is >= -10 and <= 30) && Saves!.Count == 6 &&
        Skills is { Count: <= 18 } && Skills.All(p => p.Key.Length is > 0 and <= 40 && p.Value is >= -10 and <= 30) && PassivePerception is >= 0 and <= 40 &&
        Names(Resistances) && Names(Immunities) && Names(Vulnerabilities) && Names(ConditionImmunities) && Features is not null && Features.Valid() &&
        Features.RegenerationStoppedBy.All(Rules.DamageTypes.Contains) &&
        Attacks is { Length: <= 12 } && Attacks.All(a => a is not null && a.Name is { Length: > 0 and <= 120 } && a.Label is { Length: > 0 and <= 120 } && (a.Melee || a.Ranged) && a.Bonus is >= -5 and <= 30 &&
            a.Reach is >= 0 and <= 30 && (a.Melee ? a.Reach >= 5 : a.Reach == 0) && (a.Ranged ? a.Range >= 5 && a.LongRange >= a.Range && a.LongRange <= 1000 : a.Range == 0 && a.LongRange == 0) &&
            a.Damage is { Length: > 0 and <= 4 } && a.Damage.All(Dice) && a.AdvantageDamage is { Length: <= 2 } && a.AdvantageDamage.All(Dice) && Effect(a.Effect) && (a.Bloodied is null || Dice(a.Bloodied.Damage))) &&
        (Features.Rampage is null || Attacks.Any(a => a.Name == Features.Rampage.Attack)) &&
        Attacks.Select(a => a.Name).Distinct().Count() == Attacks.Length &&
        SaveActions is { Length: <= 12 } && SaveActions.Select(s => s?.Name).Distinct().Count() == SaveActions.Length &&
        SaveActions.All(s => s is not null && s.Name is { Length: > 0 and <= 120 } && s.Label is { Length: > 0 and <= 120 } && s.Recharge is 0 or >= 2 and <= 6 &&
            s.When is "action" or "bonus" or "death" or "near-turn-start" or "own-turn-end" &&
            s.Uses is >= 0 and <= 9 && s.Area is { } a && a.Shape is "" or "one" or "cone" or "line" or "emanation" or "sphere" or "space" or "grappled" &&
            a.Size is >= 0 and <= 600 && a.Width is >= 0 and <= 60 && a.Range is >= 0 and <= 1000 && Size1(a.MaxSize) &&
            s.Spell is >= 0 and <= 9 && (s.Effect?.Save is not null || s.When == "own-turn-end" || s.Spell > 0 && s.Effect is { Damage.Length: > 0 }) && Effect(s.Effect)) &&
        (Multiattack is null || Multiattack.Length is > 0 and <= 4 && Multiattack.All(o => o is { Count: > 0 and <= 6 } &&
            o.All(p => p.Key == "any" ? p.Value is >= 2 and <= 8 : Attacks.Any(a => a.Name == p.Key) && p.Value is >= 0 and <= 8) &&
            (o.ContainsKey("any") ? o.Count >= 2 && o.Where(p => p.Key != "any").All(p => p.Value == 0) : o.Values.Sum() is >= 1 and <= 8))) &&
        (MultiattackComplete || Multiattack is null);
}
