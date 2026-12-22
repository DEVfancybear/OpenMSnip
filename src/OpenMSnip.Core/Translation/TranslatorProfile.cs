using System.Net;
using System.Text.Json.Serialization;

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
    /// <summary>Data center, Tencent only.</summary>
    public string Region { get; init; } = DefaultRegion;
    public const string DefaultRegion = "ap-guangzhou";
    /// <summary>Extra request headers as a JSON object. They often carry a token, so they are kept in <see cref="SecretStore"/> and never in the settings file.</summary>
    [JsonIgnore] public string Headers { get; init; } = "";
    public static string HeadersSecret(string id) => id + ".headers";
    public string Prompt { get; init; } = "";
    /// <summary>Webhook only: JSON body with {{text}}, {{from}} and {{to}}, and the path of the result, such as "data.text".</summary>
    public string BodyTemplate { get; init; } = """{"text":"{{text}}","from":"{{from}}","to":"{{to}}"}""";
    public string ResponsePath { get; init; } = "data";

    public bool IsLlm => Kind is TranslatorKind.OpenAiChat or TranslatorKind.OpenAiResponses or TranslatorKind.Anthropic or TranslatorKind.Gemini;
    public bool HasHeaders => IsLlm || Kind == TranslatorKind.Webhook;

    /// <summary>What still has to be entered before the service can answer. Null when it is ready.</summary>
    public string? Missing(string key)
    {
        if (Kind == TranslatorKind.Webhook) return Endpoint.Trim().Length == 0 ? L.T("the address is missing") : null;
        bool free = Kind == TranslatorKind.Google || IsLlm && (IsLocal(Endpoint) || Headers.Trim().Length > 0) || Kind == TranslatorKind.DeepL && Endpoint.Trim().Length > 0 && !Endpoint.Contains("deepl.com", StringComparison.OrdinalIgnoreCase);
        if (!free && key.Trim().Length == 0) return L.T("the key is missing");
        return Kind is TranslatorKind.Tencent or TranslatorKind.Baidu or TranslatorKind.Youdao && Account.Trim().Length == 0 ? L.T("{0} is missing", AccountLabel(Kind)) : null;
    }

    /// <summary>A server on this computer or in the own network usually works without a key.</summary>
    public static bool IsLocal(string address)
    {
        address = address.Trim();
        if (!Uri.TryCreate(address.Contains("://") ? address : "http://" + address, UriKind.Absolute, out var uri)) return false;
        if (uri.IsLoopback || uri.Port == 11434 || uri.Host.EndsWith(".local", StringComparison.Ordinal) || uri.Host.EndsWith(".lan", StringComparison.Ordinal) || uri.Host.EndsWith(".internal", StringComparison.Ordinal)) return true;
        return IPAddress.TryParse(uri.Host, out var ip) && ip.GetAddressBytes() is [10, _, _, _] or [192, 168, _, _] or [172, >= 16 and <= 31, _, _];
    }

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

    /// <summary>Where the user gets a key. Null when the service needs none.</summary>
    public static string? KeyPage(TranslatorKind kind) => kind switch
    {
        TranslatorKind.Microsoft => "https://portal.azure.com/#create/Microsoft.CognitiveServicesTextTranslation", TranslatorKind.DeepL => "https://www.deepl.com/account/summary",
        TranslatorKind.Tencent => "https://console.cloud.tencent.com/cam/capi", TranslatorKind.Baidu => "https://fanyi-api.baidu.com/manage/developer", TranslatorKind.Youdao => "https://ai.youdao.com/console/",
        TranslatorKind.Caiyun => "https://dashboard.caiyunapp.com/", TranslatorKind.Niutrans => "https://niutrans.com/cloud/account_info/info", _ => null,
    };

    /// <summary>The official address, shown as an example in the empty field.</summary>
    public static string OfficialAddress(TranslatorKind kind) => kind switch
    {
        TranslatorKind.Google => "https://translate.google.com", TranslatorKind.Microsoft => "https://api.cognitive.microsofttranslator.com", TranslatorKind.DeepL => "https://api.deepl.com",
        TranslatorKind.Tencent => "https://tmt.tencentcloudapi.com", TranslatorKind.Baidu => "https://fanyi-api.baidu.com", TranslatorKind.Youdao => "https://openapi.youdao.com",
        TranslatorKind.Caiyun => "https://api.interpreter.caiyunai.com", TranslatorKind.Niutrans => "https://api.niutrans.com", _ => "https://",
    };
}

public enum PresetGroup { International, China, Local }
public sealed record LlmPreset(string Name, TranslatorKind Kind, string Endpoint, string Model, string? KeyPage = null, PresetGroup Group = PresetGroup.International);

public static class LlmPresets
{
    public static readonly IReadOnlyList<LlmPreset> All =
    [
        new("OpenAI", TranslatorKind.OpenAiChat, "https://api.openai.com/v1", "gpt-4o-mini", "https://platform.openai.com/api-keys"),
        new("Claude", TranslatorKind.Anthropic, "https://api.anthropic.com/v1", "claude-haiku-5-5", "https://console.anthropic.com/settings/keys"),
        new("Gemini", TranslatorKind.Gemini, "https://generativelanguage.googleapis.com/v1beta", "gemini-2.5-flash", "https://aistudio.google.com/app/apikey"),
        new("OpenRouter", TranslatorKind.OpenAiChat, "https://openrouter.ai/api/v1", "google/gemini-2.5-flash", "https://openrouter.ai/settings/keys"),
        new("xAI", TranslatorKind.OpenAiChat, "https://api.x.ai/v1", "grok-3-mini", "https://console.x.ai/"),
        new("Groq", TranslatorKind.OpenAiChat, "https://api.groq.com/openai/v1", "llama-3.3-70b-versatile", "https://console.groq.com/keys"),
        new("Mistral", TranslatorKind.OpenAiChat, "https://api.mistral.ai/v1", "mistral-small-latest", "https://console.mistral.ai/api-keys"),
        new("Cerebras", TranslatorKind.OpenAiChat, "https://api.cerebras.ai/v1", "llama-3.3-70b", "https://cloud.cerebras.ai/"),
        new("Together", TranslatorKind.OpenAiChat, "https://api.together.xyz/v1", "meta-llama/Llama-3.3-70B-Instruct-Turbo", "https://api.together.xyz/settings/api-keys"),
        new("Fireworks", TranslatorKind.OpenAiChat, "https://api.fireworks.ai/inference/v1", "accounts/fireworks/models/deepseek-v3", "https://fireworks.ai/account/api-keys"),
        new("GitHub Models", TranslatorKind.OpenAiChat, "https://models.inference.ai.azure.com/chat/completions", "gpt-4o-mini", "https://github.com/settings/tokens"),
        new("NVIDIA NIM", TranslatorKind.OpenAiChat, "https://integrate.api.nvidia.com/v1", "meta/llama-3.3-70b-instruct", "https://build.nvidia.com/explore/discover"),
        new("DeepSeek", TranslatorKind.OpenAiChat, "https://api.deepseek.com/v1", "deepseek-chat", "https://platform.deepseek.com/api_keys", PresetGroup.China),
        new("Zhipu GLM", TranslatorKind.OpenAiChat, "https://open.bigmodel.cn/api/paas/v4", "glm-4-flash", "https://open.bigmodel.cn/usercenter/apikeys", PresetGroup.China),
        new("Qwen", TranslatorKind.OpenAiChat, "https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen-turbo", "https://bailian.console.aliyun.com/?apiKey=1", PresetGroup.China),
        new("Doubao", TranslatorKind.OpenAiChat, "https://ark.cn-beijing.volces.com/api/v3", "doubao-1-5-lite-32k-250115", "https://console.volcengine.com/ark/region:ark+cn-beijing/apiKey", PresetGroup.China),
        new("Kimi", TranslatorKind.OpenAiChat, "https://api.moonshot.cn/v1", "moonshot-v1-8k", "https://platform.moonshot.cn/console/api-keys", PresetGroup.China),
        new("SiliconFlow", TranslatorKind.OpenAiChat, "https://api.siliconflow.cn/v1", "Qwen/Qwen3-8B", "https://cloud.siliconflow.cn/account/ak", PresetGroup.China),
        new("Tencent Hunyuan", TranslatorKind.OpenAiChat, "https://api.hunyuan.cloud.tencent.com/v1", "hunyuan-lite", "https://console.cloud.tencent.com/hunyuan/api-key", PresetGroup.China),
        new("Baidu Qianfan", TranslatorKind.OpenAiChat, "https://qianfan.baidubce.com/v2", "ernie-speed-128k", "https://console.bce.baidu.com/iam/#/iam/apikey/list", PresetGroup.China),
        new("MiniMax", TranslatorKind.OpenAiChat, "https://api.minimaxi.com/v1", "MiniMax-Text-01", "https://platform.minimaxi.com/user-center/basic-information/interface-key", PresetGroup.China),
        new("iFlytek Spark", TranslatorKind.OpenAiChat, "https://spark-api-open.xf-yun.com/v1", "lite", "https://console.xfyun.cn/services/bm35", PresetGroup.China),
        new("StepFun", TranslatorKind.OpenAiChat, "https://api.stepfun.com/v1", "step-2-mini", "https://platform.stepfun.com/interface-key", PresetGroup.China),
        new("ModelScope", TranslatorKind.OpenAiChat, "https://api-inference.modelscope.cn/v1", "Qwen/Qwen2.5-72B-Instruct", "https://modelscope.cn/my/myaccesstoken", PresetGroup.China),
        new("Ollama", TranslatorKind.OpenAiChat, "http://127.0.0.1:11434/v1", "qwen2.5:7b", Group: PresetGroup.Local),
        new("LM Studio", TranslatorKind.OpenAiChat, "http://127.0.0.1:1234/v1", "local-model", Group: PresetGroup.Local),
        new("vLLM, llama.cpp", TranslatorKind.OpenAiChat, "http://127.0.0.1:8080/v1", "default_model", Group: PresetGroup.Local),
    ];
}
