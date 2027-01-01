using DiceRealm.Server.Domain;

namespace DiceRealm.Server.Application;

// 中立业务 DTO：只表达战役、内容准备、行动、回答、本人确认和结果。
// 运行器、工具、绑定、模型次数与哈希属于服务端内部，不进入这些边界。
// 内容版本（草稿 / 已发布 / 已启用）属于内容准备本身，保留。
public sealed record AdventureActionRequest(string RequestId, int ExpectedVersion, string Text);

public sealed record AdventureConfirmation(string Kind, string WaitId, string Prompt,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Over = false);

public sealed record AdventureSessionView(string SessionId, string Phase, string Question, AdventureConfirmation? Confirmation,
    string Outcome, string Notice, string ActionText, bool Replayed, string ActionId = "",
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? BattleSessionId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Role = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? ParentSessionId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Opening = false,
    // While working: "understand" (reading the action), "check" (a check or the fight's rules) or "describe" (the narration).
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Stage = null,
    // In a fight, only the telling of what is settled is left: the player goes on meanwhile.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Telling = false);

// Host-only progress includes the submitted action; step bodies are loaded separately.
// Neither projection exposes provider continuation/thought metadata or private run internals.
public sealed record AdventureProgressActor(string Id, string Name);
public sealed record AdventureRunProgress(string Id, string ActorId, string ActorName, string Status, bool Succeeded,
    HarnessProgressStep[] Steps, string ActionId = "", int Version = 0, string Input = "",
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Recovery = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Notice = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Error = null);
public sealed record AdventureProgress(AdventureRunProgress[] Runs);
public sealed record AdventureStepDetail(string RunId, string ActionId, string ActorId, int Number, string Kind,
    string Status, string Tool, System.Text.Json.JsonElement? Request, System.Text.Json.JsonElement? Response);

// State: "heard" (the host is on it), "waiting" (for the host), "turn" (kept for the speaker's own turn in the fight).
// Answer: said to the host's question about that action.
public sealed record AdventureWord(string Id, string ActorId, string ActionId, string Text, string State, bool Answer = false);
public sealed record AdventureQuestion(string ActorId, string Question,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Table = false);
// What each seat is in the middle of, for the whole table to see. State: host (the host is on their words), asked (the host
// waits for their answer), roll, initiative, consent (a yes or no to a teammate's proposal), choice, react, turn. What: for a
// roll the skill or ability tested, for a reaction what it is; Done: initiative already confirmed.
public sealed record AdventureSeat(string ActorId, string State,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] string? What = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Save = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Done = false,
    // Owes a teammate's proposal a yes or no as well, once the roll or the choice before it is made.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Nod = false,
    // Since when the table has waited for it: the roll or question was put to them, or the last thing done in the fight.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? Since = null)
{
    // The others at the table may agree to go on without them: from SkipAt on, when SkipNeed of them do. SkipVotes: who has.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public DateTimeOffset? SkipAt { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int SkipNeed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string[]? SkipVotes { get; init; }
}
public sealed record AdventureWritingRequest(bool Writing);
public sealed record AdventureBoard(AdventureSessionView[] Sessions)
{
    // Teammates (actor ids) whose action the host is working on now, so a seat can see it before
    // sending into a busy host. Absent when there are none.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? OthersActing { get; init; }
    // What the host has asked teammates and still waits to hear: the whole table reads the question.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AdventureQuestion[]? OthersAsked { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AdventureSeat[]? Seats { get; init; }
    // Everything said at the table that is not on record yet, this seat's words among it.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AdventureWord[]? Words { get; init; }
    // What teammates are pointing at or signalling right now (TableSignals).
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Infrastructure.TableSignal[]? Signals { get; init; }
    // Teammates writing something at this moment.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Writing { get; init; }
    // The host is writing down a turn of the fight that has passed; play goes on beside it.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Telling { get; init; }
    // This seat's most recent action: a page holding an older, finished one lets it go.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Latest { get; init; }
}

public sealed record AdventureMemoryEntry(string ActionText, string Outcome, int OriginSequence, bool Corrected);

public sealed record AdventureMemory(AdventureMemoryEntry[] Entries);

public sealed record AdventureMethod(string Id, string Description, string Content);

// Fingerprint 只是客户端对比服务器内容的基线；内容标识/版本是内容业务元数据，随请求显式传输，
// 不隐藏，也不在主界面展示。
public sealed record AdventureContentSettings(string ContentId, int ContentVersion, string Prompt,
    AdventureMethod[] Methods, string Fingerprint,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CombatPrompt = null);

public sealed record AdventureSettingsView(int SettingsVersion, int ActiveRevision, int LatestRevision,
    AdventureContentSettings Draft, AdventureContentSettings Active, bool MatchesActive, string? DefaultCombatPrompt = null);

public sealed record AdventureSettingsPreviewRequest(string ContentId, int ContentVersion, string Prompt,
    AdventureMethod[] Methods,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CombatPrompt = null);

public sealed record AdventureSettingsPreview(string ContentId, int ContentVersion, string Prompt, AdventureMethod[] Methods,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CombatPrompt = null);

// 内容标识/版本由客户端随草稿冻结并原样重传；服务端不得从可变当前状态重建已发送命令的身份。
public sealed record SaveAdventureSettingsDraftRequest(string RequestId, int ExpectedSettingsVersion,
    string ContentId, int ContentVersion, string Prompt, AdventureMethod[] Methods,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CombatPrompt = null);

public sealed record PublishAdventureSettingsRequest(string RequestId, int ExpectedSettingsVersion);

public sealed record ActivateAdventureSettingsRequest(string RequestId, int ExpectedSettingsVersion, int Revision);

public sealed record AdventureSettingsResult(AdventureSettingsView Settings, bool Replayed);

public sealed record AdventureSettingsHistoryItem(int Revision, DateTimeOffset SavedAt);

public sealed record AdventureSettingsHistory(AdventureSettingsHistoryItem[] Items, int? NextBefore);

public sealed record AdventureSettingsRevision(int Revision, DateTimeOffset SavedAt, string Prompt, AdventureMethod[] Methods,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CombatPrompt = null);

public sealed record CreateCampaignFromContentRequest(string Name, string CharacterName = "",
    [property: System.Text.Json.Serialization.JsonRequired] AdventureDocument Adventure = null!,
    [property: System.Text.Json.Serialization.JsonRequired] string Prompt = "", AdventureMethod[]? Methods = null, string TemplateId = CharacterEngine.Fighter,
    CharacterCreationChoices? Creation = null, CharacterBuild? Build = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CombatPrompt = null);

// 业务阶段投影。`unconfirmed` 表示已有模型步骤开始但没有可靠回执：禁止补发，也不回滚已提交效果。
public static class AdventureSessions
{
    // Said, and waiting for the host to be free.
    public const string Queued = "queued";
    public const string Working = "working";
    public const string Delegated = "delegated";
    public const string NeedsAnswer = "needsAnswer";
    public const string NeedsConfirmation = "needsConfirmation";
    public const string Ready = "ready";
    public const string Unconfirmed = "unconfirmed";
    public const string Stopping = "stopping";
    public const string Stopped = "stopped";
    public const string Failed = "failed";
    public const string Blocked = "blocked";
    public const string Done = "done";

    public static bool HasUnconfirmedSteps(HarnessRunView run) =>
        run.Progress?.Any(step => step.Kind == "model" && step.Status == "started") ?? false;

    private static bool Settled(HarnessRunView run) => (run.Progress ?? []).Any(step =>
        step.Kind == "tool" && step.Status == "done" && step.Version is not null && (step.Tool == "world_record" || Settles(step.Tool)));

    public static string Phase(HarnessRunView run) => run.Recovery == "blocked" ? Blocked : run.Recovery is "delegation" or "return" ? Ready : run.Status switch
    {
        "queued" => Queued,
        "running" => Working,
        "delegated" => Delegated,
        "waiting" => run.Wait?.Kind == "player" ? NeedsAnswer : NeedsConfirmation,
        "interrupted" => HasUnconfirmedSteps(run) ? Unconfirmed : Ready,
        // The model never answered and nothing had been done yet: the words go back to the player as they were.
        "unknown" => run.Opening || Settled(run) ? Unconfirmed : Failed,
        "cancelling" => Stopping,
        "cancelled" => Stopped,
        // A run stopped because its character died or the game ended told everything there was; the end is the outcome.
        "failed" when run.Error is "character_dead" or "game_over" => Done,
        // What was settled stands: sent again, the same words would do it twice.
        "failed" => Settled(run) ? Unconfirmed : Failed,
        _ => Done
    };

    // 停止披露只说明业务后果与去哪个本人入口处理；不把 rolls/respond、decision=cancel、
    // intentId/rollId 等内核协议字段展示给普通用户（原兼容 API 仍保留原文）。
    public static string ContextFailureNotice(string error) => error switch
    {
        "harness_transport_limit" => "主持暂时无法回应：这次的资料太大，没能发给模型。已发生的事都保存着，请联系管理员。",
        "harness_context_budget_unknown" => "主持暂时无法回应：模型配置有问题。已发生的事都保存着，请联系管理员。",
        "harness_model_refused" => "主持暂时无法回应：模型服务拒绝了请求，多半是余额用完或密钥失效。已发生的事都保存着，请联系管理员。",
        "harness_model_quota_exceeded" => "主持暂时无法回应：模型调用次数已用完。已发生的事都保存着，请联系管理员。",
        "harness_context_limit" => "主持暂时无法回应：资料超出了模型能读的长度。已发生的事都保存着，请联系管理员。",
        _ => ""
    };

    public static string Notice(HarnessRunView run)
    {
        if (run.Status == "failed" && ContextFailureNotice(run.Error) is { Length: > 0 } contextNotice) return contextNotice;
        if (run.Error == "combat_prompt_required")
            return "这个房间还没有战斗主持提示词，战斗没法开始。站位和骰点都保存着，请联系管理员。";
        // The provider broke off: what was settled stands, only the telling is missing, and any new words go on from it.
        if (run.Notice.Length == 0 && run.Status == "unknown" && Phase(run) == Failed) return "主持没有回应，什么都还没有发生。原话已放回输入框，可以再发一次。";
        if (run.Notice.Length == 0) return Phase(run) == Unconfirmed ? "主持中途断线，没能讲完。已经发生的事都保存着，再说一句就能接着演。" : "";
        if (run.Status == "delegated" || run.Recovery is not null) return run.Notice;
        return run.Wait?.Kind switch
        {
            "roll" => "已停下，已经发生的事不会撤回。待投的骰子还在，可以投掷或取消。",
            "intent" => "已停下，已经发生的事不会撤回。待选的事还在，可以选择或放弃。",
            "ruling" => "已停下，已经发生的事不会撤回。交给主持的请求还在。",
            _ => "已停下，已经发生的事不会撤回。"
        };
    }

    // 业务视图只保留用户回答/确认所需的内容；等待投掷或来源确认的机械细节仍以本人当前快照为准。
    public static AdventureSessionView View(HarnessRunView run) => new(run.Id, Phase(run), run.Wait?.Question ?? "",
        run.Wait is null || run.Wait.Kind == "player" ? null : new AdventureConfirmation(run.Wait.Kind, run.Wait.Id, run.Wait.Question, run.Wait.Over),
        run.Text, Notice(run), run.FirstCombatInput ? "" : run.Input, run.Replayed, run.IntentId, run.BattleSessionId, run.Role, run.ParentRunId, run.Opening, Stage(run), run.Telling);

    // The tools that settle rules: a check, a proposed action, starting or running the fight.
    private static readonly HashSet<string> Settling = ["check_request", "checks_result", "actions_propose", "encounter_engage", "combat_yield", "combat_condition", "combat_truce", "combat_delegate"];
    public static bool Settles(string? tool) => tool is not null && Settling.Contains(tool);
    // Where a working run is, from its steps: nothing settled yet is still reading the action; the last
    // step settling rules is the check; a model call after one (or the narration being saved) is the telling.
    public static string? Stage(HarnessRunView run)
    {
        if (run.Status != "running" || run.Recovery is not null) return null;
        if (run.Telling) return "describe";
        var steps = run.Progress ?? [];
        if (steps.Length == 0) return "understand";
        var last = steps[^1];
        if (last.Kind == "final" || last.Tool is "world_record" or "opening_commit") return "describe";
        if (!steps.Any(s => Settling.Contains(s.Tool))) return "understand";
        return last.Kind == "model" ? "describe" : "check";
    }
}
