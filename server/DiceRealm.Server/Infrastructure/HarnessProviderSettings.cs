using System.Net;
using System.Net.Http.Headers;
using DiceRealm.Server.Application;

namespace DiceRealm.Server.Infrastructure;

// Operator configuration is snapshotted on startup. Never log or serialize this object.
internal sealed class HarnessProviderSettings(IConfiguration configuration)
{
    public string Model { get; } = configuration["HarnessAi:Model"] ?? "";
    private readonly string key = configuration["HarnessAi:ApiKey"] ?? "";
    private readonly string endpoint = configuration["HarnessAi:Endpoint"] ?? "";
    private readonly string baseUrl = configuration["HarnessAi:BaseUrl"] ?? "";
    public bool Enabled => !string.IsNullOrWhiteSpace(Model) && !string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(endpoint);
    public bool IsGemini => endpoint == "gemini";
    // Named protocols; anything else in Endpoint is a complete chat completions address.
    public static bool Named(string? endpoint) => endpoint is "gemini" or "openai-chat" or "openai-responses";
    private readonly string exploration = Level(configuration, "ThinkingLevel", "low"), combat = Level(configuration, "CombatThinkingLevel", "low"),
        report = Level(configuration, "ReportThinkingLevel", "low");
    public string ThinkingLevel(bool inCombat) => inCombat ? combat : exploration;
    // Writing down what a turn settled decides nothing, so it has a level of its own.
    public string ThinkingLevel(HarnessModelRequest request) => request.Thinking ?? (request.Report ? report : ThinkingLevel(request.Combat));
    // The host telling the story takes a looser hand than a fight or an errand of the server's own.
    private readonly double story = RuntimeSettings.Temperature(configuration, true), everyday = RuntimeSettings.Temperature(configuration, false);
    public double Temperature(bool writing) => writing ? story : everyday;
    // On the OpenAI protocols a model that thinks takes its own temperature, 1, and refuses a request with another.
    public double? OpenAiTemperature(bool writing, string thinking) => Temperature(writing) is var set && (thinking == "off" || set == 1) ? set : null;
    public bool IncludeThoughts { get; } = RuntimeSettings.Read(configuration, "HarnessAi:IncludeThoughts") == 1;
    public int RetryCount { get; } = RuntimeSettings.Read(configuration, "HarnessAi:RetryCount");
    public int RetryInitialDelayMilliseconds { get; } = RuntimeSettings.Read(configuration, "HarnessAi:RetryInitialDelayMilliseconds");
    // Each HTTP attempt has its own limit so a silent upstream hang becomes a retryable timeout.
    public TimeSpan AttemptTimeout { get; } = RuntimeSettings.Seconds(configuration, "HarnessAi:AttemptTimeoutSeconds");
    // Of answers that came, the slowest began after some eighty seconds in the provider's queue.
    public TimeSpan FirstAnswer { get; } = RuntimeSettings.Seconds(configuration, "HarnessAi:FirstAnswerSeconds");
    public TimeSpan Silence { get; } = RuntimeSettings.Seconds(configuration, "HarnessAi:SilenceSeconds");
    // A provider out of capacity (429) is waited out, some four minutes in all; one that is away (502, 503, 504, 529) for
    // about a minute: it may be back in a moment, or closed for the month.
    public int Retries(HttpStatusCode? status) => RetryCount == 0 ? 0 : Math.Max(RetryCount, status switch
    {
        HttpStatusCode.TooManyRequests => 9,
        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or (HttpStatusCode)529 => 6,
        _ => 0
    });
    public TimeSpan RetryDelay(int retry) => TimeSpan.FromMilliseconds(Math.Min(60000L, (long)RetryInitialDelayMilliseconds << (retry - 1)));
    private static string Level(IConfiguration configuration, string key, string fallback)
    {
        string value = configuration["HarnessAi:" + key] ?? fallback;
        if (value is not ("off" or "minimal" or "low" or "medium" or "high"))
            throw new InvalidOperationException("HarnessAi:" + key + " must be off, minimal, low, medium or high.");
        return value;
    }

    public Uri Resolve(string protocol)
    {
        if (!Enabled) throw new HarnessModelNotSentException(HarnessModelRejection.Disabled);
        string address;
        if (baseUrl.Length == 0)
        {
            // Backwards compatibility: the old Endpoint was a complete OpenAI URL.
            if (protocol != "openai-chat" || Named(endpoint)) throw InvalidEndpoint();
            address = endpoint;
        }
        else
        {
            // The Responses API is written as chat completions and translated on the way (OpenAiResponsesHandler).
            if ((endpoint == "openai-responses" ? "openai-chat" : endpoint) != protocol || !Named(endpoint) || !SafeUri(baseUrl, out _)) throw InvalidEndpoint();
            if (IsGemini && (Model.Length > 256 || Model.Length == 0 || !char.IsAsciiLetterOrDigit(Model[0]) ||
                Model.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')))) throw InvalidEndpoint();
            address = baseUrl.TrimEnd('/') + (IsGemini ? "/models/" + Uri.EscapeDataString(Model) + ":generateContent" : endpoint == "openai-responses" ? "/responses" : "/chat/completions");
        }
        if (!SafeUri(address, out var uri)) throw InvalidEndpoint();
        return uri!;
    }
    public void Authenticate(HttpRequestMessage message)
    {
        // Reject header injection/non-ASCII before Reserve or SendAsync, for both protocols.
        if (key.Length > 8192 || key.Any(c => c <= ' ' || c >= '\u007f'))
            throw new HarnessModelNotSentException(HarnessModelRejection.Credentials);
        try
        {
            if (IsGemini) message.Headers.Add("x-goog-api-key", key);
            else message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        { throw new HarnessModelNotSentException(HarnessModelRejection.Credentials); }
    }
    private static bool SafeUri(string value, out Uri? uri) => Uri.TryCreate(value, UriKind.Absolute, out uri) &&
        uri.UserInfo == "" && uri.Query == "" && uri.Fragment == "" &&
        (uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback);
    private static HarnessModelNotSentException InvalidEndpoint() => new(HarnessModelRejection.Endpoint);
}
