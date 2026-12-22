namespace OpenMSnip.Core;

public enum TranslatorKind { Google, Microsoft, DeepL, OpenAiChat, OpenAiResponses, Anthropic, Gemini, Tencent, Baidu, Youdao, Caiyun, Niutrans, Webhook }

/// <summary>One configured service. The secret key is kept in <see cref="SecretStore"/> under the same id.</summary>
public sealed record TranslatorProfile
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..12];
    public TranslatorKind Kind { get; init; }
    public string Name { get; init; } = "";
    public bool Enabled { get; init; } = true;
    /// <summary>Empty means the official address.</summary>
    public string Endpoint { get; init; } = "";
    public string Model { get; init; } = "";
    /// <summary>App id, secret id or Azure region, depending on the service.</summary>
    public string Account { get; init; } = "";
    public string Prompt { get; init; } = "";
    /// <summary>Webhook only: JSON body with {{text}}, {{from}} and {{to}}, and the path of the result, such as "data.text".</summary>
    public string BodyTemplate { get; init; } = """{"text":"{{text}}","from":"{{from}}","to":"{{to}}"}""";
    public string ResponsePath { get; init; } = "data";

    public bool IsLlm => Kind is TranslatorKind.OpenAiChat or TranslatorKind.OpenAiResponses or TranslatorKind.Anthropic or TranslatorKind.Gemini;
    public string DisplayName => Name.Length > 0 ? Name : DefaultName(Kind);

    public static string DefaultName(TranslatorKind kind) => kind switch
    {
        TranslatorKind.Google => "Google Translate", TranslatorKind.Microsoft => "Microsoft Translator", TranslatorKind.OpenAiChat => "OpenAI compatible", TranslatorKind.OpenAiResponses => "OpenAI Responses",
        TranslatorKind.Anthropic => "Claude", TranslatorKind.Gemini => "Gemini", TranslatorKind.Tencent => "Tencent Cloud", TranslatorKind.Baidu => "Baidu", TranslatorKind.Youdao => "Youdao",
        TranslatorKind.Caiyun => "Caiyun", TranslatorKind.Niutrans => "NiuTrans", TranslatorKind.Webhook => L.T("Custom HTTP service"), _ => kind.ToString(),
    };

    /// <summary>Label of the account field, or null when the service has none.</summary>
    public static string? AccountLabel(TranslatorKind kind) => kind switch
    {
        TranslatorKind.Microsoft => L.T("Region"), TranslatorKind.Tencent => "SecretId", TranslatorKind.Baidu or TranslatorKind.Youdao => "App ID", _ => null,
    };
}

public sealed record LlmPreset(string Name, TranslatorKind Kind, string Endpoint, string Model, string? KeyPage = null);

public static class LlmPresets
{
    public static readonly IReadOnlyList<LlmPreset> All =
    [
        new("OpenAI", TranslatorKind.OpenAiChat, "https://api.openai.com/v1", "gpt-4o-mini", "https://platform.openai.com/api-keys"),
        new("Claude", TranslatorKind.Anthropic, "https://api.anthropic.com/v1", "claude-haiku-5-5", "https://console.anthropic.com/settings/keys"),
        new("Gemini", TranslatorKind.Gemini, "https://generativelanguage.googleapis.com/v1beta", "gemini-2.5-flash", "https://aistudio.google.com/app/apikey"),
        new("DeepSeek", TranslatorKind.OpenAiChat, "https://api.deepseek.com/v1", "deepseek-chat", "https://platform.deepseek.com/api_keys"),
        new("Zhipu GLM", TranslatorKind.OpenAiChat, "https://open.bigmodel.cn/api/paas/v4", "glm-4-flash", "https://open.bigmodel.cn/usercenter/apikeys"),
        new("Qwen", TranslatorKind.OpenAiChat, "https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen-turbo", "https://bailian.console.aliyun.com/?apiKey=1"),
        new("Doubao", TranslatorKind.OpenAiChat, "https://ark.cn-beijing.volces.com/api/v3", "doubao-1-5-lite-32k-250115", "https://console.volcengine.com/ark/region:ark+cn-beijing/apiKey"),
        new("Kimi", TranslatorKind.OpenAiChat, "https://api.moonshot.cn/v1", "moonshot-v1-8k", "https://platform.moonshot.cn/console/api-keys"),
        new("SiliconFlow", TranslatorKind.OpenAiChat, "https://api.siliconflow.cn/v1", "Qwen/Qwen3-8B", "https://cloud.siliconflow.cn/account/ak"),
        new("xAI", TranslatorKind.OpenAiChat, "https://api.x.ai/v1", "grok-3-mini", "https://console.x.ai/"),
        new("Groq", TranslatorKind.OpenAiChat, "https://api.groq.com/openai/v1", "llama-3.3-70b-versatile", "https://console.groq.com/keys"),
        new("Mistral", TranslatorKind.OpenAiChat, "https://api.mistral.ai/v1", "mistral-small-latest", "https://console.mistral.ai/api-keys"),
        new("OpenRouter", TranslatorKind.OpenAiChat, "https://openrouter.ai/api/v1", "google/gemini-2.5-flash", "https://openrouter.ai/settings/keys"),
        new("Ollama (local)", TranslatorKind.OpenAiChat, "http://127.0.0.1:11434/v1", "qwen2.5:7b"),
        new("LM Studio (local)", TranslatorKind.OpenAiChat, "http://127.0.0.1:1234/v1", "local-model"),
    ];
}
