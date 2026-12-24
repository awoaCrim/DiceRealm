using System.Security.Cryptography;

namespace DiceRealm.Server.Domain;

public interface IDice { int Roll(int sides); }
public sealed class ServerDice : IDice
{
    public int Roll(int sides) => RandomNumberGenerator.GetInt32(1, checked(sides + 1));
}

public sealed class RulesEngine(IDice dice)
{
    public IDice Dice => dice;
    public static int AbilityModifier(int score) => (int)Math.Floor((score - 10) / 2d);
    public int[] RollDice(int count, int sides)
    {
        if (count is < 1 or > 100 || sides is not (4 or 6 or 8 or 10 or 12 or 20)) throw new ArgumentOutOfRangeException(nameof(count));
        var result = Enumerable.Range(0, count).Select(_ => dice.Roll(sides)).ToArray();
        if (result.Any(n => n < 1 || n > sides)) throw new InvalidOperationException("Invalid dice source.");
        return result;
    }

    // Halfling Luck rerolls a natural 1 once and keeps the new roll.
    public int Reroll(Character c) => D20(c) is var roll and >= 1 and <= 20 ? roll : throw new InvalidOperationException("Invalid dice source.");
    private int D20(Character c) => dice.Roll(20) is var roll && roll == 1 && c.Build?.SpeciesId == "halfling" ? dice.Roll(20) : roll;

    public static string[] SavingProficiencies(Character c) => c.BuildMechanics?.Saves ??
        BuildCatalog.Get().Classes.FirstOrDefault(x => x.Name == c.ClassName)?.Saves.Select(BuildCatalog.AbilityName).ToArray() ?? [];
    public static int TestModifier(Character c, string ability, string skill, bool savingThrow) => TestModifierParts(c, ability, skill, savingThrow).Sum(p => p.Value);
    // The terms of a d20 test's modifier, each named (the roll card lists them); the ability's always, the rest when not zero.
    public static RollPart[] TestModifierParts(Character c, string ability, string skill, bool savingThrow)
    {
        List<RollPart> parts = [new("ability", CharacterEngine.Ability(c, ability))];
        if (savingThrow) parts.Add(new("proficiency", SavingProficiencies(c).Contains(ability) ? c.ProficiencyBonus : 0));
        else
        {
            parts.Add(new("proficiency", c.Skills.Contains(skill) ? c.ProficiencyBonus : 0));
            parts.Add(new("expertise", (c.Expertise ?? []).Contains(skill) ? c.ProficiencyBonus : 0));
            parts.Add(new("feature", BuildRuntime.ExtraSkillBonus(c, skill, ability)));
        }
        parts.Add(new("equipment", savingThrow ? WearableEquipment.SaveBonus(c) : WearableEquipment.SkillBonus(c, ability, skill)));
        parts.Add(new("exhaustion", -2 * c.Exhaustion)); parts.Add(new("ordeal", -c.Ordeal));
        return [.. parts.Where(p => p.Kind == "ability" || p.Value != 0)];
    }
    // A death saving throw has no ability: what the equipment adds and exhaustion takes away.
    public static RollPart[] DeathSaveParts(Character c) =>
        [.. new RollPart[] { new("equipment", WearableEquipment.SaveBonus(c)), new("exhaustion", -2 * c.Exhaustion), new("ordeal", -c.Ordeal) }.Where(p => p.Value != 0)];
    public static bool AutomaticSaveFailure(Character c, string ability) =>
        ability is "strength" or "dexterity" && c.Conditions.Any(x => x is "Unconscious" or "Stunned" or "Paralyzed" or "Petrified");

    // XPHB p.372: current check bonus plus 10, +/-5 for effective advantage/disadvantage.
    // This is a score, never a rolled d20 or an automatic discovery.
    public static int PassivePerception(Character c, string mode = "normal")
    {
        bool advantage = mode == "advantage" || WearableEquipment.Advantage(c, "wisdom", "Perception");
        bool disadvantage = mode == "disadvantage" || c.Conditions.Contains("Poisoned");
        return 10 + TestModifier(c, "wisdom", "Perception", false) + (advantage == disadvantage ? 0 : advantage ? 5 : -5);
    }

    // Evasion (Rogue and Monk 7): a DEX save for half damage takes none on a success and half on a failure, unless Incapacitated.
    public static bool Evasion(Character c) => (NaturalActions.ClassLevel(c, "rogue") >= 7 || NaturalActions.ClassLevel(c, "monk") >= 7) &&
        !c.Conditions.Any(x => x is "Incapacitated" or "Paralyzed" or "Petrified" or "Stunned" or "Unconscious");

    // Shared read-only mode projection for consent preview and the actual sheet test.
    // extraAdvantage: one more source of Advantage the roller adds (a Luck Point), cancelled by any Disadvantage.
    // Why: what gives the Advantage or Disadvantage, or both cancelling out, as players read it.
    public static (string Mode, string? Why) SheetTestMode(Character c, string ability, string skill, bool savingThrow, string mode, bool extraAdvantage = false, string? because = null)
    {
        if (savingThrow && AutomaticSaveFailure(c, ability)) return ("automatic-failure", null);
        List<string> favoring = [], hampering = [];
        if (mode == "advantage") favoring.Add(because ?? "处境有利"); else if (mode == "disadvantage") hampering.Add(because ?? "处境不利");
        if (extraAdvantage) favoring.Add("幸运点");
        if (savingThrow && ability == "dexterity" && NaturalActions.ClassLevel(c, "barbarian") >= 2 && !c.Conditions.Contains("Incapacitated")) favoring.Add("危机感知");
        // A lasting spell: saves of an ability (Haste, Beacon of Hope), checks of an ability (Enhance Ability).
        favoring.AddRange((c.Effects ?? []).Where(e => e.Hold?.Mods is { } m && (savingThrow ? (m.Favored ?? []).Contains(ability) : m.CheckFavored == ability)).Select(e => e.Hold!.Label));
        if (!savingThrow)
        {
            if (WearableEquipment.Advantage(c, ability, skill)) favoring.Add("装备");
            if (c.Conditions.Contains("Poisoned")) hampering.Add(ConditionNames.Name("Poisoned"));
            if (skill == "Stealth" && BuildRuntime.StealthDisadvantage(c)) hampering.Add("护甲笨重");
        }
        return Edge([.. favoring.Distinct()], [.. hampering.Distinct()]);
    }
    // Advantage and Disadvantage cancel out however many there are of each; the reasons stay with the roll.
    public static (string Mode, string? Why) Edge(string[] favoring, string[] hampering) => favoring.Length > 0 && hampering.Length > 0
        ? ("normal", $"{string.Join("、", favoring)}；{string.Join("、", hampering)}：优势劣势抵消")
        : favoring.Length > 0 ? ("advantage", string.Join("、", favoring)) : hampering.Length > 0 ? ("disadvantage", string.Join("、", hampering)) : ("normal", null);

    public DiceCheck SheetTest(Character c, SheetCheckOption option, string mode, bool extraAdvantage = false, string? because = null)
    {
        int modifier=TestModifier(c,option.Ability,option.Skill,option.SavingThrow);
        var (effective, why) = SheetTestMode(c, option.Ability, option.Skill, option.SavingThrow, mode, extraAdvantage, because);
        if(effective == "automatic-failure")
            return new(option.Ability,"",[],0,modifier,0,0,false,"automatic-failure",HasDc:false,TestKind:"save");
        int[] rolls=effective=="normal"?[D20(c)]:[D20(c),D20(c)];
        if(rolls.Any(x=>x is <1 or >20))throw new InvalidOperationException("Invalid dice source.");
        int selected=effective=="advantage"?rolls.Max():effective=="disadvantage"?rolls.Min():rolls[0];
        return new(option.Ability,option.Skill,rolls,selected,modifier,selected+modifier,0,false,effective,HasDc:false,TestKind:option.SavingThrow?"save":"ability",Why:why);
    }

    public DiceCheck AbilityCheck(Character character, string ability, string skill, int dc,
        bool advantage = false, bool disadvantage = false)
    {
        var modifier = TestModifier(character, ability, skill, false);
        advantage |= WearableEquipment.Advantage(character, ability, skill);
        // Any amount of both advantage and disadvantage cancels. No stacking.
        disadvantage |= ability == "dexterity" && skill == "Stealth" && BuildRuntime.StealthDisadvantage(character);
        var mode = advantage == disadvantage ? "normal" : advantage ? "advantage" : "disadvantage";
        var rolls = mode == "normal" ? new[] { D20(character) } : new[] { D20(character), D20(character) };
        if (rolls.Any(r => r is < 1 or > 20)) throw new InvalidOperationException("Invalid dice source.");
        var selected = mode switch
        {
            "advantage" => rolls.Max(), "disadvantage" => rolls.Min(), _ => rolls[0]
        };
        // Ability checks do not use attack-roll critical success/failure rules.
        return new(ability, skill, rolls, selected, modifier, selected + modifier, dc,
            selected + modifier >= dc, mode);
    }
}

public static class StarterCharacter
{
    // Additive upgrade is limited to the only historical preset, which previously had no rest commands.
    public static Character Create(string name)
    {
        int[] scores = [17, 13, 15, 10, 12, 8];
        string[] names = ["strength", "dexterity", "constitution", "intelligence", "wisdom", "charisma"];
        return new(Guid.NewGuid().ToString(), name, "human-fighter-soldier-2024", "Human", "Fighter",
            "Soldier", 1, 12, 12, 16, 2,
            names.Select((n, i) => new Ability(n, scores[i], RulesEngine.AbilityModifier(scores[i]))).ToArray(),
            ["Athletics", "Intimidation", "Perception", "Survival", "Investigation"],
            [new("greatsword", "Greatsword", 1, true), new("chain-mail", "Chain Mail", 1, true),
             new("flail", "Flail", 1, false), new("javelin", "Javelin", 8, false),
             new("dungeoneers-pack", "Dungeoneer's Pack", 1, false),
             new("gold-piece", "Gold Piece", 54, false)],
            [], ["Resourceful: Heroic Inspiration after Long Rest (reroll needs adjudication)", "Skillful: Investigation", "Versatile: Alert (+2 initiative; solo, no swap)",
                "Savage Attacker (Greatsword: better weapon dice set once per turn)", "Great Weapon Fighting (Greatsword: damage dice 1/2 treated as 3)",
                "Weapon Mastery: Greatsword (Graze); Flail/Javelin not automated",
                "Gaming Set proficiency: Dice Set", "Languages: Common, Dwarvish, Elvish",
                "Size: Medium; speed: 30 ft", "Saving throw proficiencies: Strength, Constitution"],
            [new("Second Wind", 2, 2), new("Hit Dice (d10)", 1, 1), new("Heroic Inspiration", 0, 1)], "XPHB", Effects: []);
    }
}
