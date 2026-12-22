using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace OpenMSnip.Core;

public enum LatexEngine { LanguageModel, SimpleTex, Mathpix }

public sealed record LatexOptions
{
    public LatexEngine Engine { get; init; }
    /// <summary>Id of the language model profile that reads the picture.</summary>
    public string ProfileId { get; init; } = "";
    public string MathpixAppId { get; init; } = "";
}

/// <summary>Turns a picture of a formula into LaTeX with a service of the user's choice.</summary>
public sealed class LatexRecognizer(HttpClient http)
{
    public const string SimpleTexSecret = "latex.simpletex", MathpixSecret = "latex.mathpix";

    const string Prompt = "You read mathematical formulas in pictures. Convert the formula into accurate, clean LaTeX. Output only the LaTeX code, without code fences, comments or outer $ or \\[ \\]. "
        + "Use \\begin{aligned} ... \\end{aligned} only when the picture has several separate equations. Keep the notation of the picture, including subscripts, superscripts, matrices and Greek letters.";

    public async Task<string> RecognizeAsync(LatexOptions options, TranslatorProfile? model, Func<string, string> secret, byte[] png, CancellationToken cancel = default)
    {
        switch (options.Engine)
        {
            case LatexEngine.SimpleTex:
            {
                var key = Key(secret, SimpleTexSecret);
                using var form = new MultipartFormDataContent();
                var file = new ByteArrayContent(png);
                file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                form.Add(file, "file", "formula.png");
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://server.simpletex.cn/api/latex_ocr") { Content = form };
                request.Headers.TryAddWithoutValidation("token", key);
                return Clean((await Send(request, cancel))?["res"]?["latex"]?.ToString());
            }
            case LatexEngine.Mathpix:
            {
                var key = Key(secret, MathpixSecret);
                var body = new JsonObject { ["src"] = "data:image/png;base64," + Convert.ToBase64String(png), ["formats"] = new JsonArray("latex_styled", "text") };
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.mathpix.com/v3/text") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                request.Headers.TryAddWithoutValidation("app_id", options.MathpixAppId);
                request.Headers.TryAddWithoutValidation("app_key", key);
                var n = await Send(request, cancel);
                return Clean(n?["latex_styled"]?.ToString() ?? n?["text"]?.ToString());
            }
            default:
                if (model is null) throw new ServiceException(L.T("Formula recognition needs a language model. Add one in the settings under Translation"));
                return Clean(await new LlmClient(http).AskAsync(model, secret(model.Id), Prompt, "Write the formula in this picture as LaTeX.", png, null, cancel));
        }
    }

    static string Key(Func<string, string> secret, string id) => secret(id) is { Length: > 0 } key ? key : throw new ServiceException(L.T("Enter the key of this service in the settings first"));

    async Task<JsonNode?> Send(HttpRequestMessage request, CancellationToken cancel)
    {
        using var response = await http.SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode) throw await LlmClient.Failure(response, cancel);
        var node = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancel));
        return LlmClient.Error(node) is { } error ? throw new ServiceException(error) : node;
    }

    /// <summary>Removes code fences and outer math delimiters.</summary>
    public static string Clean(string? text)
    {
        var s = (text ?? "").Trim();
        if (s.StartsWith("```"))
        {
            int line = s.IndexOf('\n');
            if (line > 0) s = s[(line + 1)..];
            if (s.EndsWith("```")) s = s[..^3];
            s = s.Trim();
        }
        foreach (var (open, close) in ((string, string)[])[("$$", "$$"), (@"\[", @"\]"), (@"\(", @"\)"), ("$", "$")])
            if (s.Length > open.Length + close.Length && s.StartsWith(open) && s.EndsWith(close) && !s[open.Length..^close.Length].Contains(open)) { s = s[open.Length..^close.Length].Trim(); break; }
        return s.Length > 0 ? s : throw new ServiceException(L.T("No formula was found"));
    }
}
