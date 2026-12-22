using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenMSnip.Core;

public sealed class ServiceException(string message, int status = 0) : Exception(message) { public int Status => status; }

/// <summary>Chat requests for four protocols: OpenAI Chat, OpenAI Responses, Anthropic Messages and Gemini.</summary>
public sealed class LlmClient(HttpClient http)
{
    static bool HasVersion(string url) => url[(url.LastIndexOf('/') + 1)..] is { Length: >= 2 } last && last[0] == 'v' && char.IsAsciiDigit(last[1]);

    /// <summary>Accepts a bare host, a versioned base or the full address.</summary>
    public static Uri Resolve(TranslatorKind kind, string endpoint, string model, bool stream)
    {
        var url = endpoint.Trim().TrimEnd('/');
        if (url.Length == 0) url = kind switch { TranslatorKind.Anthropic => "https://api.anthropic.com/v1", TranslatorKind.Gemini => "https://generativelanguage.googleapis.com/v1beta", _ => "https://api.openai.com/v1" };
        if (!url.Contains("://")) url = "https://" + url;
        if (kind == TranslatorKind.Gemini)
        {
            if (!url.Contains(":generateContent") && !url.Contains(":streamGenerateContent"))
            {
                if (url.EndsWith("/models")) url = url[..^7];
                if (!HasVersion(url)) url += "/v1beta";
                url += $"/models/{Uri.EscapeDataString(model.Replace("models/", ""))}:{(stream ? "streamGenerateContent?alt=sse" : "generateContent")}";
            }
        }
        else
        {
            string path = kind switch { TranslatorKind.Anthropic => "/messages", TranslatorKind.OpenAiResponses => "/responses", _ => "/chat/completions" };
            if (!url.EndsWith(path)) url += HasVersion(url) ? path : "/v1" + path;
        }
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri! : throw new ServiceException(L.T("The service address is not valid: {0}", endpoint));
    }

    static bool FixedTemperature(string model)
    {
        var leaf = model.ToLowerInvariant()[(model.LastIndexOf('/') + 1)..];
        return leaf.StartsWith("o1") || leaf.StartsWith("o3") || leaf.StartsWith("o4") || leaf.StartsWith("gpt-5") || leaf.StartsWith("kimi-k2.5");
    }

    static JsonObject Body(TranslatorKind kind, string model, string system, string user, byte[]? image, bool stream, bool temperature)
    {
        string? base64 = image is null ? null : Convert.ToBase64String(image), mime = EncodedImage.Mime(image);
        // Reading a picture has one right answer, a translation has several.
        double heat = image is null ? 0.2 : 0.1;
        JsonObject body;
        switch (kind)
        {
            case TranslatorKind.OpenAiResponses:
                var input = new JsonArray(new JsonObject { ["type"] = "input_text", ["text"] = user });
                if (base64 is not null) input.Add((JsonNode)new JsonObject { ["type"] = "input_image", ["image_url"] = $"data:{mime};base64,{base64}" });
                body = new JsonObject { ["model"] = model, ["instructions"] = system, ["input"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = input }), ["stream"] = stream, ["store"] = false };
                if (temperature) body["temperature"] = heat;
                return body;
            case TranslatorKind.Anthropic:
                var content = new JsonArray();
                if (base64 is not null) content.Add((JsonNode)new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = mime, ["data"] = base64 } });
                content.Add((JsonNode)new JsonObject { ["type"] = "text", ["text"] = user });
                return new JsonObject { ["model"] = model, ["max_tokens"] = 8192, ["system"] = system, ["stream"] = stream, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = content }) };
            case TranslatorKind.Gemini:
                var parts = new JsonArray(new JsonObject { ["text"] = user });
                if (base64 is not null) parts.Add((JsonNode)new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = mime, ["data"] = base64 } });
                return new JsonObject { ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) }, ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = parts }) };
            default:
                JsonNode message = base64 is null ? user : new JsonArray(new JsonObject { ["type"] = "text", ["text"] = user }, new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = $"data:{mime};base64,{base64}" } });
                body = new JsonObject { ["model"] = model, ["stream"] = stream, ["messages"] = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = system }, new JsonObject { ["role"] = "user", ["content"] = message }) };
                if (temperature) body["temperature"] = heat;
                return body;
        }
    }

    /// <summary>Sends one request. Partial text goes to <paramref name="partial"/> while it arrives.</summary>
    public async Task<string> AskAsync(TranslatorProfile profile, string key, string system, string user, byte[]? image = null, Action<string>? partial = null, CancellationToken cancel = default)
    {
        string model = profile.Model.Trim() is { Length: > 0 } m ? m : profile.Kind switch { TranslatorKind.Anthropic => "claude-haiku-5-5", TranslatorKind.Gemini => "gemini-2.5-flash", _ => "gpt-4o-mini" };
        bool temperature = !FixedTemperature(model), stream = partial is not null;
        for (int attempt = 0; ; attempt++)
        {
            try { return await Send(profile.Kind, Resolve(profile.Kind, profile.Endpoint, model, stream), key, Body(profile.Kind, model, system, user, image, stream, temperature), stream, partial, cancel); }
            // Some servers refuse optional fields. Drop them and try once more.
            catch (ServiceException e) when (attempt < 2 && e.Status is 400 or 422 && (temperature && e.Message.Contains("temperature", StringComparison.OrdinalIgnoreCase) || stream && e.Message.Contains("stream", StringComparison.OrdinalIgnoreCase)))
            {
                if (e.Message.Contains("temperature", StringComparison.OrdinalIgnoreCase)) temperature = false; else stream = false;
            }
        }
    }

    async Task<string> Send(TranslatorKind kind, Uri uri, string key, JsonObject body, bool stream, Action<string>? partial, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        if (kind == TranslatorKind.Anthropic) request.Headers.Add("anthropic-version", "2023-06-01");
        if (key.Length > 0)
        {
            if (kind == TranslatorKind.Anthropic) request.Headers.TryAddWithoutValidation("x-api-key", key);
            else if (kind == TranslatorKind.Gemini) request.Headers.TryAddWithoutValidation("x-goog-api-key", key);
            else request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        }
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
        if (!response.IsSuccessStatusCode) throw await Failure(response, cancel);
        var text = new StringBuilder();
        if (stream && response.Content.Headers.ContentType?.MediaType is "text/event-stream")
        {
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancel), Encoding.UTF8);
            while (await reader.ReadLineAsync(cancel) is { } line)
            {
                if (!line.StartsWith("data:")) continue;
                var data = line[5..].Trim();
                if (data is "" or "[DONE]") continue;
                JsonNode? node;
                try { node = JsonNode.Parse(data); } catch (JsonException) { continue; }
                if (Error(node) is { } message) throw new ServiceException(message);
                if (Delta(kind, node) is { Length: > 0 } delta) { text.Append(delta); partial?.Invoke(Clean(text.ToString())); }
            }
        }
        else
        {
            var node = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancel));
            if (Error(node) is { } message) throw new ServiceException(message);
            text.Append(Complete(kind, node));
            if (text.Length > 0) partial?.Invoke(Clean(text.ToString()));
        }
        var result = Clean(text.ToString()).Trim();
        return result.Length > 0 ? result : throw new ServiceException(L.T("The service returned no text"));
    }

    public static async Task<ServiceException> Failure(HttpResponseMessage response, CancellationToken cancel)
    {
        string text = "";
        try { text = await response.Content.ReadAsStringAsync(cancel); } catch (HttpRequestException) { }
        string? message = null;
        try { message = Error(JsonNode.Parse(text)); } catch (JsonException) { }
        int status = (int)response.StatusCode;
        message ??= response.StatusCode switch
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
        if (node is not JsonObject o || o["error"] is not { } error) return null;
        return error is JsonObject e ? e["message"]?.ToString() ?? e.ToJsonString() : error.ToString();
    }

    static string? Delta(TranslatorKind kind, JsonNode? n) => kind switch
    {
        TranslatorKind.OpenAiResponses => n?["type"]?.ToString() == "response.output_text.delta" ? n["delta"]?.ToString() : null,
        TranslatorKind.Anthropic => n?["type"]?.ToString() == "content_block_delta" ? n["delta"]?["text"]?.ToString() : null,
        TranslatorKind.Gemini => GeminiText(n),
        _ => (n?["choices"] as JsonArray)?.FirstOrDefault()?["delta"]?["content"]?.ToString(),
    };

    static string? GeminiText(JsonNode? n) => (n?["candidates"] as JsonArray)?.FirstOrDefault()?["content"]?["parts"] is JsonArray parts
        ? string.Concat(parts.Where(p => p?["thought"]?.ToString() != "true").Select(p => p?["text"]?.ToString())) : null;

    static string? Complete(TranslatorKind kind, JsonNode? n) => kind switch
    {
        TranslatorKind.OpenAiResponses => n?["output"] is JsonArray output
            ? string.Concat(output.Where(o => o?["type"]?.ToString() == "message").SelectMany(o => o!["content"] as JsonArray ?? []).Select(c => c?["text"]?.ToString())) : null,
        TranslatorKind.Anthropic => n?["content"] is JsonArray content ? string.Concat(content.Where(c => c?["type"]?.ToString() == "text").Select(c => c!["text"]?.ToString())) : null,
        TranslatorKind.Gemini => GeminiText(n),
        _ => (n?["choices"] as JsonArray)?.FirstOrDefault()?["message"]?["content"]?.ToString(),
    };

    /// <summary>Removes the reasoning block that some open models put into their answer.</summary>
    static string Clean(string text)
    {
        int start = text.IndexOf("<think>", StringComparison.Ordinal);
        if (start < 0) return text;
        int end = text.IndexOf("</think>", start, StringComparison.Ordinal);
        return end < 0 ? text[..start] : (text[..start] + text[(end + 8)..]).TrimStart();
    }
}
