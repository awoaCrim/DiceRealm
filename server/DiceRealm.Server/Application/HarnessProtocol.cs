using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiceRealm.Server.Domain;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed record CreateHarnessCampaignRequest(string Name, string CharacterName = "",
    [property: System.Text.Json.Serialization.JsonRequired] AdventureDocument Adventure = null!,
    [property: System.Text.Json.Serialization.JsonRequired] HarnessPreset Preset = null!,
    HarnessSkill[]? Skills = null, string TemplateId = CharacterEngine.Fighter, CharacterCreationChoices? Creation = null, CharacterBuild? Build = null);
public sealed record HarnessInputRequest(string RequestId, int ExpectedVersion, string Text);
public sealed record HarnessResumeRequest(string RequestId, int ExpectedVersion, string Text = "");
// Over: what was waited on is off (a companion stabilised the dying before they rolled); going on only closes the action. Seen, never saved.
public sealed record HarnessWait(string Kind, string Id, string Question = "",
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Over = false,
    // Asked of the whole table: anyone's word answers it. Otherwise it waits for the one it was put to.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Table = false);
public sealed record HarnessRunView(string Id, string Status, int Version, HarnessWait? Wait, string Text, string Error,
    int ModelAttempts, int ToolSteps, bool Replayed = false, string Notice = "", string Input = "", string IntentId = "",
    HarnessRunBinding? Binding = null, HarnessProgressStep[]? Progress = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? BattleSessionId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Role = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? ParentRunId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Recovery = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Opening = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool FirstCombatInput = false,
    // In a fight, only the telling of what is settled is left: nothing the player waits on.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool Telling = false);
public sealed record HarnessRunBinding(string PresetId, int PresetVersion, string ProfileHash, string[] SkillIds);
public sealed record HarnessProgressStep(int Number, string Kind, string Status, string Tool, int? Version, string WaitKind);
public sealed record HarnessActiveRuns(HarnessRunView[] Runs)
{
    // Other seats whose action the host is processing right now. Only the player's adventure
    // board carries it; the harness endpoint's shape is unchanged.
    [System.Text.Json.Serialization.JsonIgnore] public string[] OthersActing { get; init; } = [];
    // What the host has asked other seats and still waits to hear.
    [System.Text.Json.Serialization.JsonIgnore] public AdventureQuestion[] OthersAsked { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public AdventureWord[] Words { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public AdventureSeat[] Seats { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public string[] Writing { get; init; } = [];
    // The host is writing down a turn of the fight that has passed.
    [System.Text.Json.Serialization.JsonIgnore] public bool Telling { get; init; }
    // This seat's most recent action, finished or not: a page that remembers an older one lets it go.
    [System.Text.Json.Serialization.JsonIgnore] public string? Latest { get; init; }
}
public sealed record HarnessAuthorization(string ActorId, int Version, HarnessProfile Profile, bool OfflineTrial, bool OpeningNeeded = false, string? TimelineId = null,
    string[]? Party = null);
public sealed record HarnessToolDescriptor(string Name, string Description, JsonElement InputSchema);
public sealed record HarnessLimits(int MaxModelCalls = 16, int MaxToolCalls = 32, int MaxOutputCharacters = 8192, int MaxContextBytes = 131072, bool ProviderDefaultOutput = false);
public sealed record HarnessExecution(string ExecutionId, string SystemPrompt, string[] Turns, HarnessToolDescriptor[] Tools, HarnessLimits Limits,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? ContextPolicy = null);
public sealed record HarnessCallback(string Id, string Kind, int Turn, int Sequence, JsonElement Payload);
public sealed record HarnessToolCall(string Id, string Name, JsonElement Arguments);
public sealed record HarnessImage(string MediaType, string Base64);
public sealed record HarnessChatMessage(string Role, string Content, HarnessToolCall[]? ToolCalls = null,
    string? ToolCallId = null, string? Name = null, bool? IsError = null)
{
    // Parent-owned images for the latest execution_state, never Node/HTTP input or transcript data.
    [System.Text.Json.Serialization.JsonIgnore]
    public HarnessImage[] Images { get; init; } = [];
}
public sealed record HarnessModelRequest(string System, HarnessChatMessage[] Messages, HarnessToolDescriptor[] Tools, int MaxTokens)
{
    // v63: the server's standing rules, sent as a second system part after the adventure's
    // own prompt. Set by the parent's frame projection, never accepted from Node.
    [System.Text.Json.Serialization.JsonIgnore]
    public string Rules { get; init; } = "";
    // Selected by the parent from the frozen Run contract, never accepted from Node.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ContextPolicy { get; init; }
    // A combat-session frame: the provider uses the combat thinking level.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Combat { get; init; }
    // A fight's turn being written down (tell.deeds): the provider uses the report's thinking level.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Report { get; init; }
    // Nothing is judged in this round, only written: the opening, or what a fight's dice have already settled.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Writing { get; init; }
    // A small errand of the server's own (reading a picture) says how much thought it is worth; otherwise the settings do.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Thinking { get; init; }
    // Parent-owned history, never accepted from or sent to the Node wire/HTTP clients.
    [System.Text.Json.Serialization.JsonIgnore]
    public HarnessModelExchange[] ProviderHistory { get; init; } = [];
    // Retain identity binding even if compaction omits every old native assistant exchange.
    [System.Text.Json.Serialization.JsonIgnore]
    public string[] PriorProviderIdentities { get; init; } = [];
    // Trusted live-slot callback. Each extra HTTP attempt reauthorizes and persists its count;
    // never supplied by Node, HTTP, saved records or the provider itself.
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<CancellationToken, Task>? BeforeProviderRetry { get; init; }
    // Freeze selected endpoint/model identity before the first possible send, including
    // requests whose response is lost. This is never provider/wire supplied authority.
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<string, CancellationToken, Task>? BeforeProviderRequest { get; init; }
}
public sealed record HarnessModelReply(string Text, HarnessToolCall[] ToolCalls, int InputTokens, int OutputTokens)
{
    // Null means absent/legacy fallback usage. Only actual response usage informs later history planning.
    [System.Text.Json.Serialization.JsonIgnore]
    public int? ReportedInputTokens { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public HarnessProviderContinuation? ProviderContinuation { get; init; }
    // Put in by the server (HarnessRunService.Called): no model wrote it, so no provider has a record of its own for it.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ByServer { get; init; }
}
public sealed record HarnessModelExchange(HarnessModelReply Reply, HarnessProviderContinuation? Continuation);
public sealed record HarnessProviderContinuation(string Identity, JsonElement Data)
{
    public void Validate()
    {
        if (Identity is null || Identity.Length != 64 || Identity.Any(c => !char.IsAsciiHexDigit(c)) || Data.ValueKind != JsonValueKind.Object)
            throw HarnessJson.Conflict("harness_model_output");
        HarnessJson.Validate(Data);
        HarnessJson.Bound(this);
    }
}
public sealed record HarnessToolRequest(string Name, JsonElement Arguments, string ToolCallId);
public sealed record HarnessToolReply(string Content, bool IsError = false, bool Stop = false);
public sealed record HarnessToolOutcome(int Version, HarnessToolReply Reply, HarnessWait? Wait = null, string[]? OfferedIds = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string[]? OfferedMemoryIds = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? CompletedNarrative = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? DelegatedSessionId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? ContinueCombat = null); // Only old journals carry ContinueCombat; no fight waits for a telling any more.
public sealed record HarnessCompletion(bool Stopped, string Text, int ModelCalls, int ToolCalls);
// Settled: a fight's words are carried out with this answer, and nothing is left to ask the model.
public sealed record HarnessContinuation(int Version, string Text, HarnessWait? Wait = null, bool Cancelled = false, bool Settled = false);

public interface IHarnessRuntime
{
    // Local preparation only: no execution, campaign state or model callback.
    Task Prepare(CancellationToken ct) => Task.CompletedTask;
    Task<HarnessCompletion> Execute(HarnessExecution execution, Func<HarnessCallback, CancellationToken, Task<JsonElement>> callback, CancellationToken ct);
}
public interface IHarnessModel
{
    bool Enabled { get; }
    IHarnessModel Capture() => this;
    // The helper model of the settings, for a small piece of writing outside the story; the main one while there is no helper.
    IHarnessModel Helper() => Capture();
    Task<HarnessModelReply> Complete(HarnessModelRequest request, string campaignId, CancellationToken ct);
}

// Only a trusted model adapter may assert that no generation happened: it was never sent, or the provider refused the
// one request outright (Refused, by its HTTP status). In-process port contract, never evidence derived from error strings.
public enum HarnessModelRejection { Disabled, Endpoint, Contract, ContextLimit, Quota, Credentials, TransportLimit, BudgetUnknown, Refused }
public sealed class HarnessModelNotSentException(HarnessModelRejection reason) : Exception("Model generation rejected before send.")
{
    public string Code { get; } = reason switch
    {
        HarnessModelRejection.Disabled => "harness_model_disabled",
        HarnessModelRejection.Endpoint => "harness_model_endpoint",
        HarnessModelRejection.Credentials => "harness_model_credentials",
        HarnessModelRejection.Contract => "harness_model_contract",
        HarnessModelRejection.ContextLimit => "harness_context_limit",
        HarnessModelRejection.TransportLimit => "harness_transport_limit",
        HarnessModelRejection.BudgetUnknown => "harness_context_budget_unknown",
        HarnessModelRejection.Quota => "harness_model_quota_exceeded",
        HarnessModelRejection.Refused => "harness_model_refused",
        _ => throw new ArgumentOutOfRangeException(nameof(reason))
    };
}

// One strict parser for untrusted model/wire/tool data; stable canonical hashes ignore object
// property order only, never text, array/tool order, number values or protocol fields.
public static class HarnessJson
{
    public static readonly JsonSerializerOptions Options = new(JsonFiles.Options)
    { WriteIndented = false, PropertyNameCaseInsensitive = false, RespectRequiredConstructorParameters = true, MaxDepth = 32 };
    public static string ProfileHash(HarnessPreset preset, HarnessSkill[] skills) => JsonFiles.Hash(Serialize(new { preset, skills }));
    public static JsonElement Element<T>(T value) => JsonSerializer.SerializeToElement(value, Options);
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(JsonElement value)
    {
        Validate(value);
        try { return value.Deserialize<T>(Options) ?? throw new JsonException(); }
        catch (JsonException error)
        {
            // Which field it was, or whoever sent it can only guess: the names in quotes, without the program's own types.
            var fields = System.Text.RegularExpressions.Regex.Matches(error.Message, "'([A-Za-z]+)'").Select(m => m.Groups[1].Value).Distinct().ToArray();
            string where = error.Path is { Length: > 1 } path ? path + " " : "", what = fields.Length == 0 ? "" :
                (error.Message.Contains("missing required", StringComparison.Ordinal) ? "缺少 " : "不认得 ") + string.Join("、", fields);
            throw new GameException("harness_invalid_payload", "运行器或工具参数不符合合同" + (where + what is { Length: > 0 } detail ? "：" + detail.TrimEnd() : "") + "。");
        }
    }
    public static void Validate(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in value.EnumerateObject())
            {
                if (!keys.Add(p.Name)) throw new GameException("harness_invalid_payload", "重复的 JSON 字段。");
                Validate(p.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array) foreach (var child in value.EnumerateArray()) Validate(child);
    }
    public static string Fingerprint(JsonElement value)
    {
        Validate(value);
        JsonNode? Sort(JsonElement x) => x.ValueKind switch
        {
            JsonValueKind.Object => new JsonObject(x.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => new KeyValuePair<string, JsonNode?>(p.Name, Sort(p.Value)))),
            JsonValueKind.Array => new JsonArray(x.EnumerateArray().Select(Sort).ToArray()),
            // A number is its value: the TypeScript runtime echoes 0.70833333333333337 back as 0.7083333333333334.
            JsonValueKind.Number when x.TryGetDouble(out double number) => JsonValue.Create(number),
            _ => JsonNode.Parse(x.GetRawText())
        };
        return JsonFiles.Hash(Sort(value)?.ToJsonString() ?? "null");
    }
    public static void Bound<T>(T value, int maximum = 131072)
    {
        if (Encoding.UTF8.GetByteCount(Serialize(value)) > maximum)
            throw new GameException("harness_context_limit", "运行上下文超过限制；不会自动压缩或再次外发。", 409);
    }
    // What a player can run into says what to do; the rest are the host's own faults, told by their code.
    public static GameException Conflict(string code) => new(code, code switch
    {
        "intent_pending" or "harness_waiting_consent" => "先处理眼前的事，再说下一步。",
        "opening_required" => "开场还没写好，写好再说第一句。",
        "stale_version" or "combat_session_changed" or "opening_context_changed" => "局面刚变过，请再试一次。",
        "intent_unavailable" or "intent_option_unavailable" or "roll_unavailable" => "这一步已经不用做了。",
        _ => "这一步没有完成，已经发生的事都保存着。"
    }, 409);
}
