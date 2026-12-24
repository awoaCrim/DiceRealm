using System.Text;
using System.Text.Json;
using DiceRealm.Server.Application;

namespace DiceRealm.Server.Infrastructure;

public sealed record AiProbeRequest(string RequestId, long ExpectedVersion, string Role, bool ConfirmProviderUse);
public sealed record AiProbeResult(string RequestId, long Version, string Role, string Status, string Message);

// One explicit, billed, minimal completion. No gameplay/prompt content, automatic retry or raw response; a refusal's own words are shown to the operator.
public sealed class AiConnectionTester(AiConfigurationStore store, IHttpClientFactory clients, ProviderBudget budget)
{
    // What the provider says is wrong, on one line; the key never appears in it, even where the provider repeats it.
    private static async Task<string> Reason(HttpResponseMessage response, string key, CancellationToken stop)
    {
        string text;
        try { text = Encoding.UTF8.GetString(await BoundedHttp.Read(response.Content, 32768, stop)); }
        catch (Exception ex) when (ex is IOException or HttpRequestException or InvalidDataException) { return ""; }
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement.ValueKind == JsonValueKind.Array && document.RootElement.GetArrayLength() > 0 ? document.RootElement[0] : document.RootElement;
            string? Said(JsonElement at, string name) => at.ValueKind == JsonValueKind.Object && at.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } said ? said : null;
            var error = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var inner) ? inner : root;
            text = Said(error, "message") ?? Said(error, "code") ?? Said(root, "error") ?? Said(root, "detail") ?? "";
        }
        catch (JsonException) { if (text.TrimStart().StartsWith('<')) return ""; }
        if (key.Length > 0) text = text.Replace(key, "…", StringComparison.Ordinal);
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length > 300 ? text[..300] + "…" : text;
    }
    public async Task<AiProbeResult> Test(AiProbeRequest request)
    {
        var (snapshot, receipt) = store.BeginProbe(request);
        if (snapshot is null) return receipt;
        try
        {
            bool main = request.Role == "main";
            var profile = main ? snapshot.Main : snapshot.Helper;
            var probeConfiguration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["TextAi:Endpoint"] = profile.EndpointIsComplete ? profile.BaseUrl : profile.Provider,
                ["TextAi:BaseUrl"] = profile.EndpointIsComplete ? "" : profile.BaseUrl,
                ["TextAi:Model"] = profile.Model,
                ["TextAi:ApiKey"] = profile.ApiKey,
                // Asked as the game asks: a model that refuses the chosen level fails here, not in play.
                ["TextAi:ThinkingLevel"] = main ? snapshot.ThinkingLevel : snapshot.HelperThinkingLevel
            }).Build();
            var provider = new TextProviderProtocol(probeConfiguration);
            using var message = provider.CreateRequest([], "Reply with OK.", jsonOutput: false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            using var client = clients.CreateClient(provider.IsGemini ? nameof(GeminiHarnessModel) : nameof(OpenAiHarnessModel));
            budget.Reserve("text", "");
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return store.FinishProbe(receipt with { Status = "failed", Message = $"供应商返回 HTTP {(int)response.StatusCode}" +
                    (await Reason(response, profile.ApiKey, timeout.Token) is { Length: > 0 } reason ? "：" + reason : "。") });
            var bytes = await BoundedHttp.Read(response.Content, 32768, timeout.Token);
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var root = document.RootElement;
            _ = TextProviderProtocol.ReadText(root, provider.IsGemini);
            budget.RecordTextUsage("", root, provider.IsGemini);
            return store.FinishProbe(receipt with { Status = "success", Message = "已收到有效模型回复。测试只验证基本连通与鉴权，不代表完整工具调用或叙事质量已验收。" });
        }
        catch (HarnessModelNotSentException) { return store.FinishProbe(receipt with { Status = "failed", Message = "配置或凭证校验未通过，未向供应商发送请求。" }); }
        catch (ProviderQuotaException) { return store.FinishProbe(receipt with { Status = "failed", Message = "文字调用额度不足，未向供应商发送请求。" }); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        {
            return store.FinishProbe(receipt with { Status = "failed", Message = "连接超时、传输失败或模型响应不符合协议。请求可能已经计费；不会自动重试。" });
        }
    }
}
