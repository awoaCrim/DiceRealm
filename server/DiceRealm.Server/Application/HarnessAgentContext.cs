using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

public sealed record HarnessAgentContext(string Role, string? SessionId, string? EncounterId, CombatAgentHandoff? Handoff,
    CombatAgentPerson[]? People = null, int PeopleTotal = 0, int? HistoryAfter = null,
    string[]? RecentCombatSessions = null, int CompletedCombatSessions = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessCombatAftermath? AfterCombat = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? CombatPromptReady = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessCombatNarration? Narration = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessCombatCommand? Command = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessBefore[]? Before = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessFoe[]? Foes = null,
    // What the speaker has already done in the turn still going on and nobody has told: the answer to their words tells it.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessCombatNarration? Done = null);

public sealed record HarnessBefore(string ActorName, string Kind, string Text);
// The other side before initiative, while the board is still bare: the engine sets everyone out when the fight begins.
public sealed record HarnessFoe(string Name, string RulesId, int Count, int HitPoints, int ArmorClass, string Tactic,
    // What it takes to notice one that keeps out of sight: 10 and its Stealth.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? HideDc = null,
    // What a creeping party has to beat (null in a run saved before it was told).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? PassivePerception = null,
    // What each of them is called; Name says what they are.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Names = null,
    // What they strike with: the token and the fight's log show the same, so a threat before the fight already names it.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[]? Arms = null)
{
    // As the party would name them. One still in disguise goes by the alias and without the stat block that would give it away.
    public static HarnessFoe[]? Capture(Campaign c, ContentEncounter? encounter) => encounter?.Enemies.Where(e => !NpcNames.Gone(c, encounter, e)).Select(e => (Enemy: e, Name: NpcNames.Kind(c, e)))
        .GroupBy(x => (x.Name, RulesId: x.Enemy.NpcId is not null && x.Name != x.Enemy.Name ? "" : x.Enemy.RulesId ?? "", x.Enemy.HitPoints, x.Enemy.ArmorClass, Tactic: x.Enemy.Tactic ?? "", HideDc: 10 + StandardMonsters.Skill(x.Enemy, "stealth", "dexterity"), Notices: Notices(x.Enemy)))
        .Select(g => new HarnessFoe(g.Key.Name, g.Key.RulesId, g.Count(), g.Key.HitPoints, g.Key.ArmorClass, g.Key.Tactic, g.Key.HideDc, g.Key.Notices,
            g.Select(x => NpcNames.InstanceName(c, encounter, x.Enemy)).Where(n => n != g.Key.Name).ToArray() is { Length: > 0 } names ? names : null,
            g.Key.RulesId.Length > 0 && g.First().Enemy.Stats?.Attacks.Select(a => RuleNames.Name(a.Name)).Distinct().ToArray() is { Length: > 0 } arms ? arms : null)).ToArray();
    public static int Notices(ContentEnemy enemy) => enemy.Stats?.PassivePerception ?? 10 + StandardMonsters.Skill(enemy, "perception", "wisdom");
}

public sealed record HarnessCombatCommand(CombatCommandSource Source, string Instruction);

// Through: the last record of the fight this frame covers; what the players do meanwhile is left for the next telling.
// Words: what the players said to have these things done, told with them.
public sealed record HarnessCombatNarration(bool Pending, HarnessCombatBeat[] Records,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Through = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessSpoken[]? Words = null)
{
    // Only journals written before 2026-12-24 carry it; the queue no longer stops for a telling.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public bool? CanContinue { get; init; }
}
// Landed: the die these words waited for has been thrown, and what came of it is about to be told.
public sealed record HarnessSpoken(string Name, string Text,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Landed = false);
public sealed record HarnessCombatBeat(int Sequence, string ActorId, string Kind, string Text, string Audience,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Feet = null);

public sealed record HarnessCombatAftermath(string SessionId, string ReturnId, int Version, string Instruction);


public static class HarnessAgentContexts
{
    internal const string AftermathInstruction = "战斗子代理的文字已经直接交付给玩家。当前是战后承接，不是再次响应开战前的攻击输入，也不是重写战报。只依据权威终态交代眼下处境、仍待决定的问题和下一步；不要重新描述攻击经过、补写伤害、追击或玩家选择。原输入只是被中断的历史意图，须结合后续选择重新判断是否仍成立。战报（combatReturn）里没有而又要引用的细节，才用combat_history_read查，不凭空补全。本人发现仍只给本人，已结算的结果不重做。";

    internal static bool Allows(string tool, bool combat) => combat
        ? tool is "context_read" or "actions_list" or "actions_propose" or "checks_result" or "world_record" or "narrative_commit" or
            "combat_yield" or "combat_condition" or "combat_truce" or "combat_return" or "combat_history_read" or "ctx_search" or "ctx_expand" or "story_shared_read" or "ask_player" or "rules_search" or "rules_read" or HarnessToolShelf.Open or "dm_reference" or "token_read" or "encounter_read" or "encounter_engage"
        : tool is not ("encounter_engage" or "combat_yield" or "combat_condition" or "combat_truce" or "combat_return");

    public static HarnessToolDescriptor Present(HarnessToolDescriptor tool, bool combat) =>
        combat && HarnessTools.Combat.TryGetValue(tool.Name, out var variant) ? variant : tool;

    internal static bool Candidate(ActionCandidate candidate, bool combat) => combat
        ? candidate.Action?.Kind.StartsWith("combat.", StringComparison.Ordinal) == true || candidate.Character?.Operation is "equip" or "loadout" or "wear" or "execute" ||
            // The scene's own authored moves (accepting a surrender, a parley): outside a battle's turns only, as Choices gives them.
            candidate.Action is { } action && ContentRuntime.IsContentKind(action.Kind)
        : true;
}
