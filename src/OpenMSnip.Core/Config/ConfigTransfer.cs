using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenMSnip.Core;

/// <summary>What importing a file came to.</summary>
public closed record ImportResult
{
    /// <summary>The settings to use, and the addresses that translations may go to and that were not set up here before.</summary>
    public sealed record Read(AppConfig Config, IReadOnlyList<string> NewAddresses) : ImportResult;
    public sealed record NotSettings : ImportResult;
}

/// <summary>Settings as a file for another computer or another person. Keys, accounts, folders and window sizes stay here, on both ways.</summary>
public static class ConfigTransfer
{
    public const int MaxLength = 1_000_000;
    const string Mark = "openMSnipSettings";

    /// <summary>What belongs to this computer.</summary>
    static readonly FrozenSet<string> s_local = ["saveDirectory", "recentFolders", "windowSizes", "windowPlaces", "tipsSeen", "toolbarHintSeen", "updateTried", "startMenuFor", "desktopFor", Mark];
    static readonly string[] s_secretWords = ["key", "token", "secret", "password", "auth", "sign", "credential", "account", "appid", "app_id"];

    static readonly JsonDocumentOptions s_strict = new() { AllowDuplicateProperties = false };

    public static string FileName(DateTime now) => $"OpenMSnip-settings-{now:yyyyMMdd}.json";

    static JsonObject ToNode(AppConfig config) => (JsonObject)JsonSerializer.SerializeToNode(config, CoreJson.Default.AppConfig)!;

    // ---- export ----

    public static string Export(AppConfig config)
    {
        var root = ToNode(config);
        foreach (var name in s_local) root.Remove(name);
        foreach (var node in root["translators"] as JsonArray ?? [])
        {
            if (node is not JsonObject profile) continue;
            profile.Remove("account");
            profile["endpoint"] = Address(profile["endpoint"]?.ToString());
            if (WithoutSecrets(profile["bodyTemplate"]?.ToString()) is { } template) profile["bodyTemplate"] = template; else profile.Remove("bodyTemplate");
        }
        (root["latex"] as JsonObject)?.Remove("mathpixAppId");
        root.Insert(0, Mark, 1);
        return root.ToJsonString(CoreJson.Default.Options);
    }

    /// <summary>Some addresses carry a password or a key.</summary>
    static string Address(string? address)
    {
        address = address?.Trim() ?? "";
        if (address.AsSpan().IndexOfAny('@', '?', '#') < 0) return address;
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) ? $"{uri.Scheme}://{uri.Authority}{uri.AbsolutePath}" : "";
    }

    /// <summary>People write keys into the request of a service of their own.</summary>
    static string? WithoutSecrets(string? template)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(template ?? "", documentOptions: s_strict); } catch (JsonException) { return null; }
        Clean(node);
        return node?.ToJsonString();

        static void Clean(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    foreach (var (name, value) in o.ToList())
                        if (value is JsonValue && s_secretWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase)) && !value.ToString().StartsWith("{{", StringComparison.Ordinal)) o[name] = ""; else Clean(value);
                    break;
                case JsonArray a: foreach (var item in a) Clean(item); break;
            }
        }
    }

    // ---- import ----

    /// <summary>Reads a file that may come from anywhere. Every value goes through the same checks as the own settings file.</summary>
    public static ImportResult Import(string json, AppConfig current)
    {
        JsonObject? file = null;
        try { if (json.Length <= MaxLength) file = JsonNode.Parse(json, documentOptions: s_strict) as JsonObject; } catch (JsonException) { }
        var merged = ToNode(current);
        // A copy of config.json will do as well, but not just any JSON file.
        if (file is null || !file.ContainsKey(Mark) && file.Count(p => merged.ContainsKey(p.Key)) < 5) return new ImportResult.NotSettings();

        foreach (var name in s_local) file.Remove(name);
        var known = current.Translators;
        HashSet<string> addresses = [with(StringComparer.OrdinalIgnoreCase)];
        if (file["translators"] is JsonArray services) Adopt(file, services, known, addresses);
        (file["latex"] as JsonObject)?["mathpixAppId"] = current.Latex.MathpixAppId;
        foreach (var (name, value) in file) if (merged.ContainsKey(name)) merged[name] = value?.DeepClone();
        var config = AppConfig.Parse(merged.ToJsonString());
        // Services that exist only here are kept: their keys could not be brought back.
        config.Translators.AddRange(known.Where(k => config.Translators.All(t => t.Id != k.Id)));
        return new ImportResult.Read(config, [.. addresses]);
    }

    /// <summary>
    /// The key of a service is stored under its id. Only a service that is the same here, kind and address included, may keep that id;
    /// any other gets a new one, so that a file cannot send a stored key to an address of its choice.
    /// </summary>
    static void Adopt(JsonObject file, JsonArray services, List<TranslatorProfile> known, HashSet<string> addresses)
    {
        Dictionary<string, string> ids = [];
        foreach (var node in services)
        {
            if (node is not JsonObject service) continue;
            string id = service["id"]?.ToString() ?? "", kind = service["kind"]?.ToString() ?? "", address = service["endpoint"]?.ToString() ?? "";
            bool Same(TranslatorProfile p) => p.Kind.ToString() == kind && Address(p.Endpoint) == Address(address);
            var own = known.Find(p => p.Id == id && Same(p)) ?? known.Find(p => Same(p) && p.Name == (service["name"]?.ToString() ?? "") && p.Model == (service["model"]?.ToString() ?? ""));
            var next = own?.Id ?? Guid.NewGuid().ToString("N")[..12];
            if (id.Length > 0) ids[id] = next;
            service["id"] = next;
            service["account"] = own?.Account ?? "";
            if (own is not null)
            {
                // The own file comes back without what was taken out of it.
                service["endpoint"] = own.Endpoint;
                if (WithoutSecrets(own.BodyTemplate) == service["bodyTemplate"]?.ToString()) service["bodyTemplate"] = own.BodyTemplate;
            }
            else if (address.Trim().Length > 0) addresses.Add(Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.Host : address.Trim());
        }
        // Other settings name services by their ids.
        foreach (var (name, value) in file.ToList()) if (name != "translators") file[name] = Renamed(value);

        JsonNode? Renamed(JsonNode? node)
        {
            switch (node)
            {
                case JsonValue v when v.TryGetValue(out string? text) && ids.TryGetValue(text, out var id): return id;
                case JsonObject o: foreach (var (name, value) in o.ToList()) if (Renamed(value) is var next && next != value) o[name] = next; return o;
                case JsonArray a: for (int i = 0; i < a.Count; i++) if (Renamed(a[i]) is var next && next != a[i]) a[i] = next; return a;
                default: return node;
            }
        }
    }
}
