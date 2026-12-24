namespace DiceRealm.Server.Domain;

// What a character may spend on its own D20 Test, chosen with the roll. Before the roll, a Luck Point gives Advantage
// (Lucky). After a failure against a known DC or Armor Class, in this order and only while it still fails: Heroic
// Inspiration rerolls the d20, a Bardic Inspiration die is added, and Tactical Mind (Fighter 2, ability checks) adds 1d10,
// spending Second Wind only if the check then succeeds. Test: "ability", "save" or "attack".
public sealed record RollAid(string Id, string Label, bool OnFailure)
{
    // Shown, and of no use to this roll: the label says why.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Off { get; init; }
}

public static class RollAids
{
    // A teammate standing by (PartyHand): "help:<their seat>".
    public const string Help = "help:";
    public const string Luck = "luck", Heroic = "heroic", Bardic = "bardic", Tactical = "tactical";
    // The die a bard gave, held for an hour: "bardic-inspiration/<faces>".
    public const string BardicEffect = "bardic-inspiration/";

    public static int BardicDie(Character bard) => NaturalActions.ClassLevel(bard, "bard") switch { >= 15 => 12, >= 10 => 10, >= 5 => 8, _ => 6 };
    public static TimedEffect? HeldDie(Campaign c, Character ch) =>
        (ch.Effects ?? []).FirstOrDefault(e => e.Id.StartsWith(BardicEffect, StringComparison.Ordinal) && e.ExpiresAtSeconds > c.ElapsedSeconds);
    private static int Faces(TimedEffect held) => int.Parse(held.Id[BardicEffect.Length..]);

    public static RollAid[] Offered(Campaign c, Character ch, string test, bool hasDc)
    {
        var result = new List<RollAid>();
        if (CharacterEngine.Value(ch, "Luck Points") > 0) result.Add(new(Luck, "幸运点 · 优势", false));
        if (!hasDc) return result.ToArray();
        if (CharacterEngine.Value(ch, "Heroic Inspiration") > 0) result.Add(new(Heroic, "英雄激励 · 失败时重掷", true));
        if (HeldDie(c, ch) is { } held) result.Add(new(Bardic, $"诗人激励 d{Faces(held)} · 失败时加骰", true));
        if (test == "ability" && NaturalActions.ClassLevel(ch, "fighter") >= 2 && CharacterEngine.Value(ch, "Second Wind") > 0)
            result.Add(new(Tactical, "Tactical Mind · 失败时加 1d10", true));
        return result.ToArray();
    }

    // What the roller can spend on this pending roll: a DM's scene check, or a fight roll of the seat's own.
    public static RollAid[] ForRoll(Campaign c, PendingRoll roll) => Test(c, roll) is not { } test ? [] : [.. Helpers(c, roll, test.Test), .. Offered(c, c.ActingCharacter, test.Test, test.HasDc)];
    // Help with an ability check (PHB Help): someone proficient in the skill tested, on their feet, gives it Advantage.
    private static IEnumerable<RollAid> Helpers(Campaign c, PendingRoll roll, string test) => test != "ability" || roll.SceneCheck is not { Skill: { Length: > 0 } skill } || CombatEngine.InCombat(c) ? []
        : (c.Helps ?? []).Where(h => h.Target == roll.ActorId && PartyEngine.Characters(c).Any(p => p.Id == h.Helper) && PartyEngine.CharacterFor(c, h.Helper) is { HitPoints: > 0 } who &&
                !who.Conditions.Contains("Unconscious"))
            .Select(h => (h.Helper, Who: PartyEngine.CharacterFor(c, h.Helper))).Select(h => (h.Helper, h.Who.Name, Able: h.Who.Skills.Contains(skill, StringComparer.OrdinalIgnoreCase)))
            .OrderByDescending(h => h.Able).Take(1).Select(h => new RollAid(Help + h.Helper, h.Name + (h.Able ? "协助 · 优势" : "协助 · 不熟练这项技能"), false) { Off = !h.Able });
    // Whether what was chosen for the roll gives it Advantage.
    public static bool Lifts(string[] use) => use.Any(u => u == Luck || u.StartsWith(Help, StringComparison.Ordinal));
    // The seat's own d20 this roll makes ("ability", "save" or "attack"), if any.
    public static (string Test, bool HasDc)? Test(Campaign c, PendingRoll roll) =>
        roll.SceneCheck is { } spec ? (spec.CheckType == "save" ? "save" : "ability", spec.Dc.HasValue)
        : roll.Ruling is { Outcome: "check" } ruling ? (ruling.CheckType == "save" ? "save" : "ability", true)
        : roll.GroupId != "" || roll.Intent is not { } intent ? null
        : intent.Kind == "character.death_save" ? ("save", true)
        : ContentRuntime.FindAction(c, intent.Kind, intent.Target)?.Check is not null ? ("ability", true)
        : StandardCombatEngine.AidedTest(c, intent);
    // The roll making the seat's d20 takes what was chosen for it, once (Campaign.RollUse).
    public static string[] Take(Campaign c) { var use = c.RollUse; c.RollUse = []; return use; }

    // The chosen aids must all be offered now; Luck is spent here, before the dice.
    public static bool Begin(Campaign c, string id, string[] use, RollAid[] offered)
    {
        if (use.Distinct().Count() != use.Length || use.Any(u => offered.All(o => o.Id != u || o.Off)))
            throw new GameException("roll_aid_unavailable", "所选的激励、幸运点或能力现在不能用于这次投掷，请刷新后重选。", 409);
        c.Helps?.RemoveAll(h => use.Contains(Help + h.Helper));
        if (!use.Contains(Luck)) return false;
        Spend(c, id, "Luck Points");
        return true;
    }

    // naturals: an attack roll or a death save, where a natural 20 succeeds and a natural 1 fails whatever is added.
    public static DiceCheck Finish(Campaign c, string id, DiceCheck check, string[] use, RulesEngine rules, bool naturals = false)
    {
        if (check.Mode == "automatic-failure" || !check.HasDc) return check;
        var ch = PartyEngine.CharacterFor(c, id);
        DiceCheck With(DiceCheck x, int total) => x with { Total = total, Success = naturals ? x.Selected == 20 || x.Selected != 1 && total >= x.Dc : total >= x.Dc };
        bool Helps(DiceCheck x) => !x.Success && !(naturals && x.Selected == 1);
        if (!check.Success && use.Contains(Heroic))
        {
            // Reroll the lowest d20: with Advantage the higher still counts, with Disadvantage the new one may.
            int at = Array.IndexOf(check.Rolls, check.Rolls.Min());
            int[] rolls = [.. check.Rolls]; rolls[at] = rules.Reroll(ch);
            int selected = check.Mode == "advantage" ? rolls.Max() : check.Mode == "disadvantage" ? rolls.Min() : rolls[0];
            check = With(check with { Rolls = rolls, Selected = selected, Rerolled = check.Rolls }, check.Total - check.Selected + selected);
            Spend(c, id, "Heroic Inspiration");
        }
        if (Helps(check) && use.Contains(Bardic) && HeldDie(c, PartyEngine.CharacterFor(c, id)) is { } held)
        {
            int die = rules.RollDice(1, Faces(held))[0];
            check = Add(With(check, check.Total + die), die, "Bardic Inspiration");
            var holder = PartyEngine.CharacterFor(c, id);
            PartyEngine.SetCharacter(c, id, holder with { Effects = holder.Effects!.Where(e => e != held).ToArray() });
        }
        if (Helps(check) && use.Contains(Tactical))
        {
            int die = rules.RollDice(1, 10)[0];
            check = Add(With(check, check.Total + die), die, "Tactical Mind");
            if (check.Success) Spend(c, id, "Second Wind");
        }
        return check;
    }

    private static DiceCheck Add(DiceCheck x, int die, string source) => x with { BonusRolls = [.. x.BonusRolls ?? [], die],
        BonusSource = string.Join("、", new[] { x.BonusSource, source }.Where(s => s != "")) };
    private static void Spend(Campaign c, string id, string resource)
    {
        var ch = PartyEngine.CharacterFor(c, id);
        PartyEngine.SetCharacter(c, id, ch with { Resources = ch.Resources.Select(r => r.Name == resource ? r with { Current = r.Current - 1 } : r).ToArray() });
    }
}
