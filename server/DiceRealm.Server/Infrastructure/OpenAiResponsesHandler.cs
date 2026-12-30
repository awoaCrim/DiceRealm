using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DiceRealm.Server.Infrastructure;

// Speaks the OpenAI Responses API for every caller that writes chat completions. Requests to a /responses address are
// rewritten on the way out and the event stream, once complete, is read back as one chat completion. It sits outside the
// request log, which therefore keeps what really went over the wire. Always streamed: some providers accept nothing else.
public sealed class OpenAiResponsesHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri?.AbsolutePath.EndsWith("/responses", StringComparison.Ordinal) != true || request.Content is null)
            return await base.SendAsync(request, ct);
        request.Content = Json(Request(JsonNode.Parse(await request.Content.ReadAsStringAsync(ct))!.AsObject()));
        var response = await base.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return response;
        using (response)
        {
            var (status, body) = Reply(await response.Content.ReadAsStringAsync(ct));
            return new(status) { Content = Json(body), RequestMessage = request };
        }
    }
    private static StringContent Json(JsonNode body) => new(HarnessProviderJson.Serialize(body), Encoding.UTF8, "application/json");

    internal static JsonObject Request(JsonObject chat)
    {
        var input = new JsonArray();
        void Say(string role, params JsonNode[] content) => input.Add(new JsonObject { ["type"] = "message", ["role"] = role, ["content"] = new JsonArray(content) });
        string instructions = "";
        // Asked for JSON, the API wants the word itself among the input messages; the prompt that asks for it goes there.
        bool json = (string?)chat["response_format"]?["type"] == "json_object";
        foreach (var message in chat["messages"]!.AsArray().Select(m => m!.AsObject()))
        {
            string role = (string)message["role"]!; var content = message["content"];
            switch (role)
            {
                case "system" when !json && instructions.Length == 0 && input.Count == 0: instructions = (string)content!; break;
                case "system": Say("developer", Text("input_text", (string)content!)); break;
                case "user": Say("user", content is JsonArray parts ? parts.Select(Part).ToArray() : [Text("input_text", (string)content!)]); break;
                case "assistant":
                    if (content is not null && (string)content! is { Length: > 0 } said) Say("assistant", Text("output_text", said));
                    foreach (var call in message["tool_calls"]?.AsArray() ?? [])
                        input.Add(new JsonObject { ["type"] = "function_call", ["call_id"] = (string)call!["id"]!,
                            ["name"] = (string)call["function"]!["name"]!, ["arguments"] = (string)call["function"]!["arguments"]! });
                    break;
                case "tool": input.Add(new JsonObject { ["type"] = "function_call_output", ["call_id"] = (string)message["tool_call_id"]!, ["output"] = (string)content! }); break;
                default: throw new InvalidDataException("Unknown message role.");
            }
        }
        var body = new JsonObject { ["model"] = (string)chat["model"]!, ["input"] = input, ["stream"] = true, ["store"] = false };
        if (instructions.Length > 0) body["instructions"] = instructions;
        if (chat["tools"]?.AsArray() is { Count: > 0 } tools)
            // The Responses API checks schemas strictly unless told not to; the tools' schemas have optional fields.
            body["tools"] = new JsonArray(tools.Select(t => { var f = t!["function"]!.DeepClone().AsObject(); f["type"] = "function"; f["strict"] = false; return (JsonNode)f; }).ToArray());
        if (chat["reasoning_effort"] is { } effort) body["reasoning"] = new JsonObject { ["effort"] = (string)effort! };
        if (chat["temperature"] is { } temperature) body["temperature"] = (double)temperature!;
        if (chat["max_tokens"] is { } most) body["max_output_tokens"] = (int)most!;
        if (chat["response_format"] is { } format) body["text"] = new JsonObject { ["format"] = format.DeepClone() };
        return body;
    }
    private static JsonNode Text(string type, string text) => new JsonObject { ["type"] = type, ["text"] = text };
    private static JsonNode Part(JsonNode? part) => (string)part!["type"]! == "image_url"
        ? new JsonObject { ["type"] = "input_image", ["image_url"] = (string)part["image_url"]!["url"]! } : Text("input_text", (string)part["text"]!);

    internal static (HttpStatusCode Status, JsonObject Body) Reply(string stream)
    {
        // Relays differ: some repeat the whole output in the closing event, some leave it empty there.
        var items = new List<JsonNode>(); JsonObject? closed = null;
        foreach (string line in stream.Split('\n'))
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal) || line[5..].Trim() is not { Length: > 0 } data || data == "[DONE]") continue;
            var happened = JsonNode.Parse(data)!.AsObject();
            switch ((string?)happened["type"])
            {
                case "response.output_item.done": items.Add(happened["item"]!.DeepClone()); break;
                case "response.completed" or "response.incomplete": closed = happened["response"]!.AsObject(); break;
                case "response.failed": return Failed(happened["response"]?["error"]);
                case "error": return Failed(happened["error"] ?? happened);
            }
        }
        // A provider that does not stream after all answers with the response itself.
        if (closed is null && stream.TrimStart().StartsWith('{')) closed = JsonNode.Parse(stream)!.AsObject();
        if (closed is null) throw new IOException("The provider's stream ended before its answer was complete.");
        if (closed["output"] is JsonArray { Count: > 0 } output) items = output.Select(o => o!.DeepClone()).ToList();
        string text = "", refusal = ""; var calls = new JsonArray();
        foreach (var item in items)
            if ((string?)item["type"] == "function_call")
                calls.Add(new JsonObject { ["id"] = (string?)item["call_id"], ["type"] = "function", ["function"] = new JsonObject {
                    ["name"] = (string?)item["name"], ["arguments"] = (string?)item["arguments"] is { Length: > 0 } arguments ? arguments : "{}" } });
            else if ((string?)item["type"] == "message")
                foreach (var part in item["content"]!.AsArray())
                    if ((string?)part!["type"] == "output_text") text += (string?)part["text"]; else if ((string?)part["type"] == "refusal") refusal += (string?)part["refusal"];
        string finish = (string?)closed["status"] == "incomplete" ? (string?)closed["incomplete_details"]?["reason"] == "content_filter" ? "content_filter" : "length"
            : calls.Count > 0 ? "tool_calls" : "stop";
        var message = new JsonObject { ["role"] = "assistant", ["content"] = text };
        if (calls.Count > 0) message["tool_calls"] = calls;
        if (refusal.Length > 0) message["refusal"] = refusal;
        var body = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["message"] = message, ["finish_reason"] = finish }) };
        if (closed["usage"] is JsonObject usage) body["usage"] = new JsonObject { ["prompt_tokens"] = usage["input_tokens"]?.DeepClone(), ["completion_tokens"] = usage["output_tokens"]?.DeepClone() };
        return (HttpStatusCode.OK, body);
    }
    // A failure told inside a stream that opened with 200 gets the status it would have had, so it is retried like any other.
    private static (HttpStatusCode, JsonObject) Failed(JsonNode? error)
    {
        string code = (string?)error?["code"] ?? "";
        return (code.Contains("rate_limit", StringComparison.Ordinal) || code.Contains("cooldown", StringComparison.Ordinal) ? HttpStatusCode.TooManyRequests
            : code is "invalid_prompt" or "context_length_exceeded" || (string?)error?["type"] == "invalid_request_error" ? HttpStatusCode.BadRequest : HttpStatusCode.BadGateway,
            new JsonObject { ["error"] = new JsonObject { ["code"] = code, ["message"] = (string?)error?["message"] ?? "" } });
    }
}
