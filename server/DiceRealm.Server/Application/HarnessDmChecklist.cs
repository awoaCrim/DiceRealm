using System.Text.Json;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed record HarnessPendingOperation(string Kind, string Id, string Status);
public sealed record HarnessProgressReceipt(string StepId, string Tool, int Version, bool IsError,
    bool? Applied, HarnessWait? WaitAtCall);
public sealed record HarnessRulingProgress(string Id, string Status, string Outcome, string Rationale,
    string RollId, DiceCheck? Check, CharacterChangeView[] Effects, StorySettlement? Story);
public sealed record HarnessActionProgress(string IntentId, string ActorId, int Version,
    HarnessActionStep[] RecordedSteps, HarnessPendingOperation[] Pending, HarnessRulingProgress[] Rulings,
    HarnessProgressReceipt[] ToolReceipts, string Notice,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessTeammateRoll[]? TeammateRolls = null);
// What a teammate rolled for a check of this action, or for an earlier one after it had been told.
public sealed record HarnessTeammateRoll(string ActorId, string Name, string Check, string Status, int? Total, bool? Success,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Harm = null)
{
    public static HarnessTeammateRoll[]? Capture(Campaign c, PendingRoll[] asked)
    {
        int told = c.Events.LastOrDefault(e => e.Narrative.Length > 0 && !e.HostOnly)?.Sequence ?? 0;
        bool Untold(PendingRoll r) => c.Events.Any(e => e.Sequence > told && e.Resolution is { Kind: "check.resolve" } done && done.RollId == r.Id);
        var rolls = c.PendingRolls.Where(r => r.JoinsRollId is { } id && r.ActorId != c.ActingActorId && r.Status is "pending" or "resolved" &&
            (asked.Any(a => a.Id == id) || r.Status == "resolved" && Untold(r)))
            .Select(r => new HarnessTeammateRoll(r.ActorId, PartyEngine.CharacterFor(c, r.ActorId).Name, r.Label, r.Status, r.Result?.Check?.Total, r.Result?.Check?.Success,
                r.SceneCheck?.Harm is null ? null : r.Result?.Summary)).ToArray();
        return rolls.Length > 0 ? rolls : null;
    }
}

// One versioned, parent-owned operating contract per provider request. Never appended to
// the SDK transcript, imported system prompt, tool results or player-visible narrative.
public sealed record HarnessDmChecklist(string Instructions, HarnessActionProgress Progress)
{
    public const string ProgressNotice = "这是本次行动的权威记录，不是重新生成的行动计划。recordedSteps保留实际结果与当时的消耗，rulings保留精确关联的主持裁定及实际检定/后果（它们不一定写入原行动步骤）；toolReceipts只表示工具调用已处理，applied=true也可能只是读取或进入等待，不代表整项行动成功。waitAtCall是当时的等待，当前是否仍在等待只看pending和最新状态。空步骤不表示无需移动/检定，空pending不表示组合意图已经全部完成。结合原始输入、后续玩家答复、回执和当前board/combat/self判断尚需处理的部分，不重做已有成功结果。";

    public static string InstructionsFor(bool combatAgent) =>
        combatAgent ? HarnessFrameTexts.CombatChecklist : HarnessFrameTexts.ExplorationChecklist;

    public static HarnessDmChecklist Capture(Campaign c, string intentId, string input, bool combatAgent = false)
    {
        var intent = c.PendingIntents.FirstOrDefault(i => i.Id == intentId);
        if (intent is not null && (intent.ActorId != c.ActingActorId || intent.Text != input))
            throw HarnessJson.Conflict("harness_profile_changed");
        // Copy the exact current action, not recent history or a synthesized remaining plan.
        // Detach mutable arrays before leaving the authorized campaign gate.
        var rulings = c.PendingRulings.Where(r => r.ActorId == c.ActingActorId && intent is { RootSequence: > 0 } &&
            r.OriginSequence == intent.RootSequence).ToArray();
        var rulingIds = rulings.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        // DM-requested rolls are linked by RulingId, not PendingRoll.IntentId. Their settled
        // results live on the ruling, not in HarnessSteps; do not manufacture step sequences.
        var rolls = c.PendingRolls.Where(r => r.ActorId == c.ActingActorId &&
            (r.IntentId == intentId || r.Ruling is { } ruling && rulingIds.Contains(ruling.RulingId))).ToArray();
        var pending = rolls.Where(r => r.Status == "pending")
            .Select(r => new HarnessPendingOperation("roll", r.Id, r.Confirmed ? "confirmed_waiting_group" : r.Status))
            .Concat(c.PendingIntents.Where(i => i.ActorId == c.ActingActorId && i.Id == intentId && i.Status == "pending")
                .Select(i => new HarnessPendingOperation("intent", i.Id, i.Status)))
            .Concat(rulings.Where(r => r.Status is "pending" or "awaiting_roll")
                .Select(r => new HarnessPendingOperation("ruling", r.Id, r.Status))).ToArray();
        var results = rulings.Select(r => new HarnessRulingProgress(r.Id, r.Status, r.Outcome, r.Rationale,
            rolls.LastOrDefault(roll => roll.Ruling?.RulingId == r.Id && roll.Status != "cancelled")?.Id ?? "",
            r.Check, r.Effects ?? [], r.Story)).ToArray();
        var progress = new HarnessActionProgress(intentId, c.ActingActorId, c.Version,
            intent?.HarnessSteps?.ToArray() ?? [], pending, results, [], ProgressNotice, HarnessTeammateRoll.Capture(c, rolls));
        progress = progress with { RecordedSteps = progress.RecordedSteps.Select(step => step with
        { Result = CombatVisibility.ForViewer(c, step.Result, publicOnly: true), Origin = CombatVisibility.ProjectOrigin(c, step.Origin, step.Result, publicOnly: true) }).ToArray() };
        return new(InstructionsFor(combatAgent), HarnessJson.Read<HarnessActionProgress>(HarnessJson.Element(progress)));
    }

    public HarnessDmChecklist WithReceipts(IEnumerable<HarnessStep> steps) => this with
    {
        Progress = Progress with
        {
            ToolReceipts = steps.Where(s => s.Kind == "tool" && s.Status == "done" && s.Outcome is not null)
                .Select(s => new HarnessProgressReceipt(s.Id, s.ToolName!, s.Outcome!.Version, s.Outcome.Reply.IsError,
                    Applied(s.Outcome.Reply.Content), s.Outcome.Wait)).ToArray()
        }
    };

    private static bool? Applied(string content)
    {
        using var json = JsonDocument.Parse(content);
        if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("protocol", out var protocol) &&
            protocol.TryGetProperty("applied", out var applied) && applied.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return applied.GetBoolean();
        return null; // Some successful read tools return arrays, not transition envelopes.
    }

    public void Validate(HarnessExecutionFrame frame)
    {
        if (string.IsNullOrEmpty(Instructions) || Progress is not { } p || string.IsNullOrEmpty(p.Notice) ||
            !Guid.TryParseExact(p.IntentId, "D", out _) || p.ActorId != frame.Self?.ActorId || p.Version != frame.Version ||
            p.RecordedSteps is null || p.RecordedSteps.Length > 64 || p.Pending is null || p.Pending.Length > 64 ||
            p.Rulings is null || p.Rulings.Length > 64 || p.Rulings.Any(r => r is null || !Guid.TryParseExact(r.Id, "D", out _) ||
                r.Status is not ("pending" or "awaiting_roll" or "resolved") || r.Rationale is null || r.Effects is null ||
                r.RollId is null || r.RollId.Length > 0 && !Guid.TryParseExact(r.RollId, "D", out _)) ||
            p.Rulings.Select(r => r.Id).Distinct().Count() != p.Rulings.Length ||
            p.ToolReceipts is null || p.ToolReceipts.Length > 64 ||
            p.RecordedSteps.Any(s => s?.Result is null || s.Sequence < 1 || s.Sequence > p.Version || s.Result.IntentId != p.IntentId) ||
            !p.RecordedSteps.Select(s => s.Sequence).SequenceEqual(p.RecordedSteps.Select(s => s.Sequence).Distinct().Order()) ||
            p.Pending.Any(w => w is null || !Guid.TryParseExact(w.Id, "D", out _) || w.Kind is not ("roll" or "intent" or "ruling") ||
                w.Status is not ("pending" or "awaiting_roll" or "confirmed_waiting_group") || w.Kind == "intent" && w.Id != p.IntentId) ||
            p.Pending.Select(w => (w.Kind, w.Id)).Distinct().Count() != p.Pending.Length ||
            p.ToolReceipts.Any(r => r is null || string.IsNullOrEmpty(r.StepId) || r.StepId.Length > 64 ||
                string.IsNullOrEmpty(r.Tool) || r.Tool.Length > 64 || r.Version < 1 || r.Version > p.Version ||
                r.WaitAtCall is { } wait && (wait.Kind is not ("roll" or "intent" or "ruling" or "player") || string.IsNullOrEmpty(wait.Id))) ||
            p.ToolReceipts.Select(r => r.StepId).Distinct().Count() != p.ToolReceipts.Length)
            throw new InvalidDataException("Invalid DM checklist progress.");
    }
}
