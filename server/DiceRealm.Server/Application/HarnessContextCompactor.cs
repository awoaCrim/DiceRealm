using System.Text;
using System.Text.Json;
using DiceRealm.Server.Infrastructure;

namespace DiceRealm.Server.Application;

public sealed record HarnessContextPlan(string Policy, int OriginalBytes, int EffectiveBytes, string OriginalHash,
    string EffectiveHash, int[] RetainedAssistantIndices, int OmittedExchanges,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? OriginalMessages = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? EffectiveMessages = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HarnessInputBudget? InputBudget = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? ReportedInputTokens = null);
public sealed record HarnessPreparedContext(HarnessModelRequest Request, HarnessContextPlan? Plan);

// Compaction affects only a NEW provider request. Node's transcript, callback fingerprints,
// original tool outputs and native provider continuations remain intact for exact replay.
public static class HarnessContextCompactor
{
    public const string HistoryPolicy = "parent-history-v2";
    // Local transport/storage boundary, never a model token window. No text is cut to fit.
    public const int MaximumPreparedBytes = 4 * 1024 * 1024;
    public const int MaximumCallbackBytes = 1536 * 1024;
    private sealed record Group(int Start, int End, int AssistantIndex);
    private static int Footprint(HarnessModelRequest request) =>
        checked(Size(request) + request.ProviderHistory.Sum(h => h.Continuation is null ? 0 : Size(h.Continuation)));
    private static int Size<T>(T value) => Encoding.UTF8.GetByteCount(HarnessProviderJson.Serialize(value));

    // A tool result returning does not close the action that still needs to consume it.
    // Current-run exchanges (including waits/resumes) are indivisible; historical selection
    // belongs before this boundary and must never edit the saved provider Parts.
    public static HarnessPreparedContext PreserveCurrent(HarnessModelRequest request)
    {
        var groups = Groups(request);
        int bytes = Footprint(request);
        if (bytes > MaximumPreparedBytes) throw HarnessJson.Conflict("harness_transport_limit");
        string fingerprint = HarnessJson.Fingerprint(HarnessJson.Element(request));
        var plan = new HarnessContextPlan(HistoryPolicy, bytes, bytes, fingerprint, fingerprint,
            groups.Select(g => g.AssistantIndex).ToArray(), 0, request.Messages.Length, request.Messages.Length);
        return new(request with { ContextPolicy = HistoryPolicy }, plan);
    }

    private static List<Group> Groups(HarnessModelRequest request)
    {
        var groups = new List<Group>(); int assistant = 0;
        for (int i = 0; i < request.Messages.Length;)
        {
            var message = request.Messages[i];
            if (message.Role == "user") { i++; continue; }
            if (message.Role != "assistant" || assistant >= request.ProviderHistory.Length)
                throw HarnessJson.Conflict("harness_model_contract");
            var exchange = request.ProviderHistory[assistant];
            var calls = message.ToolCalls ?? [];
            if (exchange.Reply.Text != message.Content || HarnessJson.Fingerprint(HarnessJson.Element(exchange.Reply.ToolCalls)) !=
                HarnessJson.Fingerprint(HarnessJson.Element(calls))) throw HarnessJson.Conflict("harness_model_contract");
            if (calls.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != calls.Length) throw HarnessJson.Conflict("harness_model_contract");
            var remaining = calls.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);
            int start = i++;
            while (remaining.Count > 0)
            {
                if (i >= request.Messages.Length) throw HarnessJson.Conflict("harness_model_contract");
                var result = request.Messages[i++];
                if (result.Role != "tool" || result.ToolCallId is null || !remaining.Remove(result.ToolCallId, out string? name) || name != result.Name)
                    throw HarnessJson.Conflict("harness_model_contract");
            }
            groups.Add(new(start, i, assistant++));
        }
        if (assistant != request.ProviderHistory.Length) throw HarnessJson.Conflict("harness_model_contract");
        return groups;
    }
    public static void Validate(HarnessContextPlan plan, int maximumExchanges = 16)
    {
        bool Hash(string value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
        plan.InputBudget?.Validate();
        if (plan.ReportedInputTokens < 0 || plan.Policy != HistoryPolicy || plan.OriginalBytes is < 1 or > MaximumPreparedBytes ||
            plan.EffectiveBytes != plan.OriginalBytes || !Hash(plan.OriginalHash) || plan.EffectiveHash != plan.OriginalHash ||
            plan.OmittedExchanges != 0 || plan.RetainedAssistantIndices is null ||
            plan.RetainedAssistantIndices.Length > maximumExchanges ||
            !plan.RetainedAssistantIndices.SequenceEqual(Enumerable.Range(0, plan.RetainedAssistantIndices.Length)) ||
            plan.OriginalMessages is null or < 1 || plan.EffectiveMessages != plan.OriginalMessages)
            throw new InvalidDataException();
    }
}
