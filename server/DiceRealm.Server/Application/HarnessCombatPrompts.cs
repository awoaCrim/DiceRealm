using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public static class HarnessCombatPrompts
{
    public static readonly string Default = ReadDefault();

    // Resolve only when capturing/delegating a new battle. Saved sessions keep their profile.
    public static HarnessPreset? Resolve(HarnessPreset preset) =>
        preset.CombatSystemPrompt is { } custom
            ? preset with { SystemPrompt = custom, CombatSystemPrompt = null }
            : new("dicerealm-combat", 3, Default);

    private static string ReadDefault()
    {
        using var stream = typeof(HarnessCombatPrompts).Assembly.GetManifestResourceStream("DiceRealm.Prompts.combat.md")
            ?? throw new InvalidOperationException("缺少内置战斗主持提示词。");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
