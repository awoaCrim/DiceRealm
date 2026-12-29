using System.Globalization;

namespace DiceRealm.Server.Domain;

// The fixed commands of the old typed endpoint (actions/input, rooms without an AI host): a whole line that is one of them, never a
// word found inside one. No page of ours uses the endpoint; TODO: retire it with these words (docs/current-status.md).
public static class InputContinuation
{
    public static bool Cancel(string text) => text.Trim().ToLowerInvariant() is "取消" or "放弃" or "取消这次行动" or "cancel";
    public static bool Confirm(string text) => text.Trim().ToLowerInvariant() is "确认" or "确认行动" or "执行" or "好" or "好的" or "confirm" or "yes";
    public static bool Roll(string text) => text.Trim().ToLowerInvariant() is "投掷" or "掷骰" or "确认投掷" or "确认掷骰" or "roll";
    public static bool Refer(string text) => text.Trim().ToLowerInvariant() is "交给dm" or "交给 dm" or "请求dm裁定" or "请求 dm 裁定";
    public static string? Choose(PendingIntent intent, string text)
    {
        if (Confirm(text))
        {
            if (intent.Options.Length != 1) throw new GameException("input_choice_required", "当前不止一个选项，请输入选项编号或完整名称；不会替你选第一项。");
            return intent.Options[0].Id;
        }
        var exact = intent.Options.Where(o => o.Label.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        if (exact.Length == 1) return exact[0].Id;
        string number = text.Trim();
        if (number.StartsWith("选择", StringComparison.Ordinal)) number = number[2..].Trim();
        if (int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int index))
        {
            if (index < 1 || index > intent.Options.Length) throw new GameException("input_choice_required", "请输入当前列出的选项编号。");
            return intent.Options[index - 1].Id;
        }
        return null;
    }
    public static bool CanExecuteDirectly(Campaign c, ActionCandidate option)
    {
        // What the player said they do is done: changing gear, a spell or a feature by name. Where they left open which one to spend,
        // the host asks before proposing it. Attunement takes an hour of everyone's time and is confirmed.
        if (option.Character?.Operation is "wear" or "equip" or "loadout" or "execute") return true;
        if (option.Action is not { } action) return false;
        if (ContextualRolls.Describe(c, action) is not null) return true; // Still waits for explicit dice consent.
        if (StandardCombatEngine.IsUnpaidMissilePlan(c, action)) return true; // Only edits an uncast plan; final cast still requires own roll consent.
        // In a fight what the player says is done at once; only a step that lets a foe strike is asked about first.
        // Getting up and changing weapons cost nothing.
        if (action.Kind is "observe" or "travel" or "rest.recover" or "equipment.equip" || (action.Kind == "combat.move" ? StandardCombatEngine.SafeMove(c, action.Target) : action.Kind.StartsWith("combat.", StringComparison.Ordinal))) return true;
        var authored = ContentRuntime.FindAction(c, action.Kind, action.Target);
        return authored is not null && !authored.Always.Concat(authored.Success.Effects).Concat(authored.Failure.Effects)
            .Any(e => e.Op == "item" && e.Amount < 0);
    }
}
