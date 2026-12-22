using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenMSnip.Core;

public enum LatexEngine { LanguageModel, SimpleTex, Mathpix, Offline }
/// <summary>What is put around a formula when it is copied.</summary>
public enum LatexFormat { Plain, Inline, Block, Brackets, Equation }

public sealed record LatexOptions
{
    public LatexEngine Engine { get; init; }
    /// <summary>Id of the language model profile that reads the picture, and a model that replaces the one of the profile.</summary>
    public string ProfileId { get; init; } = "";
    public string Model { get; init; } = "";
    public string MathpixAppId { get; init; } = "";
    public LatexFormat CopyFormat { get; init; } = LatexFormat.Block;
}

/// <summary>Turns a picture of a formula into LaTeX with a service of the user's choice.</summary>
public sealed class LatexRecognizer(HttpClient http)
{
    public const string SimpleTexSecret = "latex.simpletex", MathpixSecret = "latex.mathpix";
    /// <summary>The largest picture that is sent: its longer side in pixels, and its bytes.</summary>
    public static readonly (int Edge, int Bytes) Limits = (1600, 2_800_000);
    public static LatexRecognizer Shared { get; } = new(Translator.SharedHttp);

    const string Prompt = "You read mathematical formulas in pictures. Convert the formula into accurate, clean LaTeX. Output only the LaTeX code, without code fences, comments or outer $ or \\[ \\]. "
        + "Use \\begin{aligned} ... \\end{aligned} only when the picture has several separate equations. Keep the notation of the picture, including subscripts, superscripts, matrices and Greek letters.";

    public static string Name(LatexEngine engine) => engine switch { LatexEngine.SimpleTex => "SimpleTex", LatexEngine.Mathpix => "Mathpix", LatexEngine.Offline => L.T("Offline, simple formulas"), _ => L.T("Language model") };
    /// <summary>The page where the user gets the key.</summary>
    public static string? KeyPage(LatexEngine engine) => engine switch { LatexEngine.SimpleTex => "https://simpletex.cn", LatexEngine.Mathpix => "https://console.mathpix.com", _ => null };

    /// <summary>What the user has to enter before the service can be used, or null when it is ready.</summary>
    public static string? Missing(LatexOptions options, TranslatorProfile? model, Func<string, string> secret) => options.Engine switch
    {
        LatexEngine.LanguageModel when model is null => L.T("Formula recognition needs a language model. Add one in the settings under Translation"),
        LatexEngine.SimpleTex when secret(SimpleTexSecret).Trim().Length == 0 => L.T("SimpleTex needs a token. You get a free one on its web page"),
        LatexEngine.Mathpix when secret(MathpixSecret).Trim().Length == 0 || options.MathpixAppId.Trim().Length == 0 => L.T("Mathpix needs an app ID and a key"),
        _ => null,
    };

    public Task<ServiceAnswer> RecognizeAsync(LatexOptions options, TranslatorProfile? model, Func<string, string> secret, EncodedImage image, CancellationToken cancel = default) => ServiceAnswer.From(async () =>
    {
        if (Missing(options, model, secret) is { } missing) throw new ServiceException(missing);
        switch (options.Engine)
        {
            case LatexEngine.SimpleTex:
            {
                using var form = new MultipartFormDataContent();
                var file = new ByteArrayContent(image.Bytes);
                file.Headers.ContentType = new MediaTypeHeaderValue(image.MimeType);
                form.Add(file, "file", image.MimeType == "image/png" ? "formula.png" : "formula.jpg");
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://server.simpletex.cn/api/latex_ocr") { Content = form };
                request.Headers.TryAddWithoutValidation("token", secret(SimpleTexSecret).Trim());
                var n = await Send(request, cancel);
                if (n?["status"]?.ToString() == "false" && (n["err_info"]?["err_msg"] ?? n["msg"])?.ToString() is { Length: > 0 } error) throw new ServiceException("SimpleTex: " + error);
                return Clean(n?["res"]?["latex"]?.ToString());
            }
            case LatexEngine.Mathpix:
            {
                var body = new JsonObject { ["src"] = $"data:{image.MimeType};base64,{image.Base64}", ["formats"] = new JsonArray("latex_styled", "text") };
                using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.mathpix.com/v3/text") { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
                request.Headers.TryAddWithoutValidation("app_id", options.MathpixAppId.Trim());
                request.Headers.TryAddWithoutValidation("app_key", secret(MathpixSecret).Trim());
                var n = await Send(request, cancel);
                return Clean(n?["latex_styled"]?.ToString() ?? n?["text"]?.ToString());
            }
            case LatexEngine.LanguageModel: return Clean(await new LlmClient(http).AskAsync(model!, secret(model!.Id), Prompt, "Transcribe the formula in this image into pure LaTeX:", image.Bytes, null, cancel));
            default: throw new ArgumentException("The offline engine is a part of the program", nameof(options));
        }
    }, cancel);

    async Task<JsonNode?> Send(HttpRequestMessage request, CancellationToken cancel)
    {
        using var response = await http.SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode) throw await LlmClient.Failure(response, cancel);
        JsonNode? node;
        try { node = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancel)); } catch (JsonException) { throw new ServiceException(L.T("The service sent an unexpected answer")); }
        return LlmClient.Error(node) is { } error ? throw new ServiceException(error) : node;
    }

    /// <summary>Removes code fences and outer math delimiters.</summary>
    public static string Clean(string? text) => Bare(text) is { Length: > 0 } s ? s : throw new ServiceException(L.T("No formula was found"));

    static readonly (string Open, string Close)[] s_delimiters = [("$$", "$$"), (@"\[", @"\]"), (@"\(", @"\)"), ("$", "$")];

    static string Bare(string? text)
    {
        var s = (text ?? "").Trim();
        if (s.StartsWith("```"))
        {
            int line = s.IndexOf('\n');
            if (line > 0) s = s[(line + 1)..];
            if (s.EndsWith("```")) s = s[..^3];
            s = s.Trim();
        }
        foreach (var (open, close) in s_delimiters)
            if (s.Length > open.Length + close.Length && s.StartsWith(open) && s.EndsWith(close) && !s[open.Length..^close.Length].Contains(open)) { s = s[open.Length..^close.Length].Trim(); break; }
        return s;
    }

    /// <summary>The code as it is copied. Delimiters that are already there are not doubled.</summary>
    public static string Wrap(string code, LatexFormat format) => Bare(code) is not { Length: > 0 } s ? "" : format switch
    {
        LatexFormat.Inline => $"${s}$", LatexFormat.Block => $"$$\n{s}\n$$", LatexFormat.Brackets => $"\\[\n{s}\n\\]", LatexFormat.Equation => $"\\begin{{equation}}\n{s}\n\\end{{equation}}", _ => s,
    };
}
