using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OpenMSnip.Core;

public sealed class ServiceException(string message, int status = 0) : Exception(message) { public int Status => status; }

/// <summary>Chat requests for four protocols: OpenAI Chat, OpenAI Responses, Anthropic Messages and Gemini.</summary>
public sealed partial class LlmClient(HttpClient http)
{
    /// <summary>A stream that stays silent for this long has died.</summary>
    static readonly TimeSpan s_silence = TimeSpan.FromSeconds(60);

    static string DefaultAddress(TranslatorKind kind) => kind switch { TranslatorKind.Anthropic => "https://api.anthropic.com/v1", TranslatorKind.Gemini => "https://generativelanguage.googleapis.com/v1beta", _ => "https://api.openai.com/v1" };
    static bool HasVersion(string url) => url[(url.LastIndexOf('/') + 1)..] is ['v', var digit, ..] && char.IsAsciiDigit(digit);
    static readonly string[] s_paths = ["/chat/completions", "/responses", "/messages", "/models"];

    /// <summary>The address up to the version, whatever part of the full address the user entered.</summary>
    static string Base(TranslatorKind kind, string endpoint)
    {
        var url = endpoint.Trim().TrimEnd('/');
        if (url.Length == 0) url = DefaultAddress(kind);
        if (!url.Contains("://")) url = "https://" + url;
        if (kind == TranslatorKind.Gemini && url.IndexOf("/models/", StringComparison.Ordinal) is > 0 and var at) return url[..at];
        // Also a full address of another protocol, which is meant for the same server.
        foreach (var path in s_paths) if (url.EndsWith(path, StringComparison.OrdinalIgnoreCase)) return url[..^path.Length];
        return HasVersion(url) ? url : url + (kind == TranslatorKind.Gemini ? "/v1beta" : "/v1");
    }

    static Uri Valid(string url, string endpoint) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri! : throw new ServiceException(L.T("The service address is not valid: {0}", endpoint));

    /// <summary>Accepts a bare host, a versioned base or the full address.</summary>
    public static Uri Resolve(TranslatorKind kind, string endpoint, string model, bool stream) => Valid(Base(kind, endpoint) + kind switch
    {
        TranslatorKind.Gemini => $"/models/{Uri.EscapeDataString(model.Replace("models/", ""))}:{(stream ? "streamGenerateContent?alt=sse" : "generateContent")}",
        TranslatorKind.Anthropic => "/messages", TranslatorKind.OpenAiResponses => "/responses", _ => "/chat/completions",
    }, endpoint);

    static string Leaf(string model) => model.ToLowerInvariant()[(model.LastIndexOf('/') + 1)..];

    static bool Starts(string leaf, params ReadOnlySpan<string> with) { foreach (var s in with) if (leaf.StartsWith(s, StringComparison.Ordinal)) return true; return false; }
    static bool FixedTemperature(string leaf) => Starts(leaf, "o1", "o3", "o4", "gpt-5", "kimi-k2.5", "qwen-mt");
    static bool NoSystemRole(string leaf) => Starts(leaf, "o1-mini", "o1-preview", "qwen-mt");

    // ---- fields that not every server knows ----

    [Flags] enum Extra { None = 0, Temperature = 1, Stream = 2, NoReasoning = 4, Store = 8, System = 16 }

    /// <summary>What a server has refused, so that it is asked only once.</summary>
    static readonly ConcurrentDictionary<string, Extra> s_refused = new();

    static Extra Named(string message, Extra sent)
    {
        bool Has(string word) => message.Contains(word, StringComparison.OrdinalIgnoreCase);
        var named = Has("thinking") || Has("reasoning") || Has("effort") || Has("output_config") ? Extra.NoReasoning : Extra.None;
        if (Has("temperature")) named |= Extra.Temperature;
        if (Has("store")) named |= Extra.Store;
        if (Has("system") || Has("instructions")) named |= Extra.System;
        if (Has("stream")) named |= Extra.Stream;
        return named & sent;
    }

    [GeneratedRegex(@"claude-(?<name>[a-z]+)-(?<major>\d{1,2})(?:-(?<minor>\d{1,2}))?(?!\d)")] private static partial Regex ClaudeVersion();

    /// <summary>Asks for an answer without a long consideration first. Translations need none, and the first words come much sooner.</summary>
    static void AddNoReasoning(JsonObject body, TranslatorKind kind, string leaf)
    {
        switch (kind)
        {
            case TranslatorKind.Anthropic:
                var version = ClaudeVersion().Match(leaf);
                if (leaf.Contains("claude") && (!version.Success || int.Parse(version.Groups["major"].ValueSpan) < 5)) return; // thinks only when asked
                switch (version.Success ? version.Groups["name"].Value + version.Groups["minor"].Value : "")
                {
                    case "" or "opus" or "sonnet" or "haiku5": body["thinking"] = new JsonObject { ["type"] = "disabled" }; return;
                    case "sonnet5": body["thinking"] = new JsonObject { ["type"] = "between_tools" }; return;
                    default: body["output_config"] = new JsonObject { ["effort"] = "low" }; return; // always thinks
                }
            case TranslatorKind.Gemini:
                if (leaf.Contains("flash") && (leaf.Contains("2.5") || leaf.Contains("gemini-3"))) body["generationConfig"]!["thinkingConfig"] = new JsonObject { ["thinkingBudget"] = 0 };
                return;
            case TranslatorKind.OpenAiResponses:
                if (Starts(leaf, "gpt-5")) body["reasoning"] = new JsonObject { ["effort"] = Starts(leaf, "gpt-5.") ? "none" : "minimal" };
                else if (Starts(leaf, "o1", "o3", "o4")) body["reasoning"] = new JsonObject { ["effort"] = "low" };
                return;
            default:
                if (Starts(leaf, "gpt-5")) body["reasoning_effort"] = Starts(leaf, "gpt-5.") ? "none" : "minimal";
                else if (Starts(leaf, "deepseek", "qwen3", "qwen-plus", "qwen-turbo", "qwen-max", "qwq", "gemini-2.5", "gemini-3", "doubao-seed", "glm-4.5", "glm-4.6", "glm-z1", "kimi-k2", "claude-3-7", "claude-sonnet-4", "claude-opus-4", "claude-haiku-4", "claude-4", "claude-5")) body["reasoning_effort"] = "none";
                return;
        }
    }

    static JsonObject Body(TranslatorKind kind, string model, string system, string user, byte[]? picture, double temperature, bool think, Extra use)
    {
        var data = picture is null ? null : Convert.ToBase64String(picture);
        var type = EncodedImage.Mime(picture);
        bool stream = use.HasFlag(Extra.Stream);
        if (!use.HasFlag(Extra.System)) (system, user) = ("", system + "\n\n" + user);
        JsonObject body;
        switch (kind)
        {
            case TranslatorKind.OpenAiResponses:
                var input = new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = user });
                if (data is not null) input.Add((JsonNode)new JsonObject { ["type"] = "input_image", ["image_url"] = $"data:{type};base64,{data}" });
                body = new JsonObject { ["model"] = model, ["input"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = input }), ["stream"] = stream };
                if (system.Length > 0) body["instructions"] = system;
                if (use.HasFlag(Extra.Store)) body["store"] = false;
                if (use.HasFlag(Extra.Temperature)) body["temperature"] = temperature;
                break;
            case TranslatorKind.Anthropic:
                var content = new JsonArray();
                if (data is not null) content.Add((JsonNode)new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = type, ["data"] = data } });
                content.Add((JsonNode)new JsonObject { ["type"] = "text", ["text"] = user });
                body = new JsonObject { ["model"] = model, ["max_tokens"] = 8192, ["stream"] = stream, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = content }) };
                if (system.Length > 0) body["system"] = system;
                break;
            case TranslatorKind.Gemini:
                var parts = new JsonArray(new JsonObject { ["text"] = user });
                if (data is not null) parts.Add((JsonNode)new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = type, ["data"] = data } });
                body = new JsonObject { ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = parts }), ["generationConfig"] = new JsonObject() };
                if (system.Length > 0) body["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) };
                if (use.HasFlag(Extra.Temperature)) body["generationConfig"]!["temperature"] = temperature;
                break;
            default:
                JsonNode message = data is null ? user : new JsonArray(new JsonObject { ["type"] = "text", ["text"] = user }, new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = $"data:{type};base64,{data}" } });
                var messages = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = message });
                if (system.Length > 0) messages.Insert(0, new JsonObject { ["role"] = "system", ["content"] = system });
                body = new JsonObject { ["model"] = model, ["stream"] = stream, ["messages"] = messages };
                if (use.HasFlag(Extra.Temperature)) body["temperature"] = temperature;
                break;
        }
        if (!think && use.HasFlag(Extra.NoReasoning)) AddNoReasoning(body, kind, Leaf(model));
        return body;
    }

    /// <summary>Sends one request. Partial text goes to <paramref name="partial"/> while it arrives.</summary>
    /// <param name="picture">PNG or JPEG.</param>
    /// <param name="think">False asks models that reason before they answer not to do so.</param>
    public async Task<string> AskAsync(TranslatorProfile profile, string key, string system, string user, byte[]? picture = null, Action<string>? partial = null, CancellationToken cancel = default, double temperature = 0.2, bool think = true)
    {
        string model = profile.Model.Trim() is { Length: > 0 } m ? m : profile.Kind switch { TranslatorKind.Anthropic => "claude-haiku-5-5", TranslatorKind.Gemini => "gemini-2.5-flash", _ => "gpt-4o-mini" }, leaf = Leaf(model);
        var server = $"{profile.Kind} {profile.Endpoint} {model}";
        var use = Extra.NoReasoning | Extra.Store | (FixedTemperature(leaf) ? 0 : Extra.Temperature) | (NoSystemRole(leaf) ? 0 : Extra.System) | (partial is null ? 0 : Extra.Stream);
        use &= ~s_refused.GetValueOrDefault(server);
        var refused = Extra.None;
        while (true)
        {
            bool stream = use.HasFlag(Extra.Stream);
            try
            {
                var answer = await Send(profile, Resolve(profile.Kind, profile.Endpoint, model, stream), key, Body(profile.Kind, model, system, user, picture, temperature, think, use), partial, cancel);
                if (refused != Extra.None) s_refused.AddOrUpdate(server, refused, (_, old) => old | refused);
                // Some relays accept a stream and then send nothing.
                if (answer.Length == 0 && stream) { use &= ~Extra.Stream; continue; }
                return answer.Length > 0 ? answer : throw new ServiceException(L.T("The service returned no text"));
            }
            catch (ServiceException e) when (e.Status is 400 or 422 && Named(e.Message, use) != Extra.None)
            {
                var named = Named(e.Message, use);
                use &= ~named;
                refused |= named;
            }
        }
    }

    /// <summary>Extra headers of the user, as a JSON object.</summary>
    public static void AddHeaders(HttpRequestMessage request, string json)
    {
        if (json.Trim().Length == 0) return;
        JsonObject? headers;
        try { headers = JsonNode.Parse(json) as JsonObject; } catch (JsonException) { headers = null; }
        if (headers is null) throw new ServiceException(L.T("The extra headers of this service are not valid JSON"));
        foreach (var (name, value) in headers)
        {
            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) continue;
            request.Headers.Remove(name);
            request.Headers.TryAddWithoutValidation(name, value?.ToString());
        }
    }

    static void Sign(HttpRequestMessage request, TranslatorProfile profile, string key)
    {
        if (profile.Kind == TranslatorKind.Anthropic) request.Headers.Add("anthropic-version", "2023-06-01");
        if (key.Length > 0)
        {
            if (profile.Kind == TranslatorKind.Anthropic) request.Headers.TryAddWithoutValidation("x-api-key", key);
            else if (profile.Kind == TranslatorKind.Gemini) request.Headers.TryAddWithoutValidation("x-goog-api-key", key);
            else request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        }
        AddHeaders(request, profile.Headers);
    }

    async Task<string> Send(TranslatorProfile profile, Uri uri, string key, JsonObject body, Action<string>? partial, CancellationToken cancel)
    {
        var kind = profile.Kind;
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        Sign(request, profile, key.Trim());
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (!response.IsSuccessStatusCode) throw await Failure(response, cancel);
        using var alive = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        alive.CancelAfter(s_silence);
        var text = new StringBuilder();
        if (response.Content.Headers.ContentType?.MediaType is "text/event-stream")
        {
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(alive.Token), Encoding.UTF8);
            long shown = 0;
            while (await reader.ReadLineAsync(alive.Token) is { } line)
            {
                alive.CancelAfter(s_silence);
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var data = line[5..].Trim();
                if (data is "" or "[DONE]") continue;
                JsonNode? node;
                try { node = JsonNode.Parse(data); } catch (JsonException) { continue; }
                if (Error(node) is { } message) throw new ServiceException(message);
                if (Delta(kind, node) is not { Length: > 0 } delta) continue;
                text.Append(delta);
                // Words arrive faster than anybody reads, and each report draws a window again.
                if (partial is null || Environment.TickCount64 - shown < 40 || Clean(text.ToString()) is not { Length: > 0 } clean) continue;
                shown = Environment.TickCount64;
                partial(clean);
            }
        }
        else
        {
            JsonNode? node;
            try { node = JsonNode.Parse(await response.Content.ReadAsStringAsync(alive.Token)); } catch (JsonException) { throw new ServiceException(L.T("The service sent an unexpected answer")); }
            if (Error(node) is { } message) throw new ServiceException(message);
            text.Append(Complete(kind, node));
        }
        var result = Clean(text.ToString()).Trim();
        if (result.Length > 0) partial?.Invoke(result);
        return result;
    }

    public static async Task<ServiceException> Failure(HttpResponseMessage response, CancellationToken cancel)
    {
        string text = "";
        try { text = await response.Content.ReadAsStringAsync(cancel); } catch (HttpRequestException) { }
        string? message = null;
        try { message = JsonNode.Parse(text) is var node && Error(node) is { } error ? error : ((node as JsonObject)?["message"] ?? (node as JsonObject)?["msg"])?.ToString(); } catch (JsonException) { }
        int status = (int)response.StatusCode;
        if (string.IsNullOrWhiteSpace(message)) message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => L.T("The key was refused"), HttpStatusCode.TooManyRequests => L.T("Too many requests. Try again later"),
            // Small servers answer with plain text. A web page says nothing to the user.
            _ => text.Trim() is { Length: > 0 and <= 240 } said && said[0] != '<' ? said : response.ReasonPhrase ?? "",
        };
        return new ServiceException($"HTTP {status}: {message}", status);
    }

    public static string? Error(JsonNode? node)
    {
        if (node is JsonArray { Count: > 0 } array) node = array[0];
        if (node is not JsonObject o || (o["error"] ?? (o["response"] as JsonObject)?["error"]) is not { } error) return null;
        return error is JsonObject e ? (e["message"] ?? e["msg"])?.ToString() ?? e.ToJsonString() : error.ToString();
    }

    static JsonNode? First(JsonNode? list) => (list as JsonArray)?.FirstOrDefault();

    /// <summary>Text of a content field, which is a string or a list of parts. Considerations of the model are left out.</summary>
    static string? Content(JsonNode? content) => content is JsonArray parts
        ? string.Concat(parts.Where(p => p?["type"]?.ToString() is not ("thinking" or "redacted_thinking" or "reasoning") && p?["thought"]?.ToString() != "true").Select(p => p?["text"]?.ToString())) : content?.ToString();

    static string? Delta(TranslatorKind kind, JsonNode? n) => kind switch
    {
        TranslatorKind.OpenAiResponses => n?["type"]?.ToString() == "response.output_text.delta" ? n["delta"]?.ToString() : null,
        TranslatorKind.Anthropic when n?["choices"] is null => n?["type"]?.ToString() == "content_block_delta" ? n["delta"]?["text"]?.ToString() : null,
        TranslatorKind.Gemini => Content(First(n?["candidates"])?["content"]?["parts"]),
        _ => Content(First(n?["choices"])?["delta"]?["content"]),
    };

    static string? Complete(TranslatorKind kind, JsonNode? n) => kind switch
    {
        TranslatorKind.OpenAiResponses => n?["output"] is JsonArray output ? string.Concat(output.Where(o => o?["type"]?.ToString() == "message").Select(o => Content(o!["content"]))) : null,
        TranslatorKind.Anthropic when n?["choices"] is null => Content(n?["content"]),
        TranslatorKind.Gemini => Content(First(n?["candidates"])?["content"]?["parts"]),
        _ => Content(First(n?["choices"])?["message"]?["content"]),
    };

    [GeneratedRegex(@"<(think|thinking|thought)>.*?(</\1>|\z)", RegexOptions.Singleline)] private static partial Regex Consideration();
    [GeneratedRegex(@"\A.*</(think|thinking|thought)>", RegexOptions.Singleline)] private static partial Regex OpenConsideration();

    /// <summary>Removes the considerations that some open models put into their answer, also when only the closing mark is there.</summary>
    static string Clean(string text) => text.Contains('<') && OpenConsideration().Replace(Consideration().Replace(text, ""), "") is var clean && clean.Length != text.Length ? clean.TrimStart() : text;

    // ---- models ----

    static readonly ConcurrentDictionary<string, IReadOnlyList<string>> s_models = new();

    /// <summary>Models that the service has listed before, without asking again.</summary>
    public static IReadOnlyList<string> KnownModels(TranslatorProfile profile) => s_models.GetValueOrDefault($"{profile.Kind} {profile.Endpoint}") ?? [];

    /// <summary>Asks a service for its models.</summary>
    public async Task<IReadOnlyList<string>> ModelsAsync(TranslatorProfile profile, string key, CancellationToken cancel = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        using var request = new HttpRequestMessage(HttpMethod.Get, Valid(Base(profile.Kind, profile.Endpoint) + profile.Kind switch { TranslatorKind.Gemini => "/models?pageSize=1000", TranslatorKind.Anthropic => "/models?limit=1000", _ => "/models" }, profile.Endpoint));
        Sign(request, profile, key.Trim());
        using var response = await http.SendAsync(request, limit.Token);
        if (!response.IsSuccessStatusCode) throw await Failure(response, limit.Token);
        JsonNode? node;
        try { node = JsonNode.Parse(await response.Content.ReadAsStringAsync(limit.Token)); } catch (JsonException) { node = null; }
        var list = node as JsonArray ?? (node as JsonObject)?["data"] as JsonArray ?? (node as JsonObject)?["models"] as JsonArray ?? throw new ServiceException(L.T("The service sent an unexpected answer"));
        var names = list.Select(m => (m is JsonObject o ? o["id"]?.ToString() is { } id && !id.Contains("://") ? id : o["name"]?.ToString() : m?.ToString())?.Replace("models/", "")).OfType<string>().Where(n => n.Length > 0).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count > 0) s_models[$"{profile.Kind} {profile.Endpoint}"] = names;
        return names;
    }
}
