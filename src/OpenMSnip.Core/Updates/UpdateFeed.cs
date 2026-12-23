using System.Buffers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenMSnip.Core;

/// <summary>The program package of a release. GitHub computes the SHA-256 value when the file is uploaded.</summary>
public sealed record UpdateAsset(string Name, Uri Url, string Sha256, long Size);

public sealed record ReleaseInfo(Version Version, string Page, UpdateAsset? Asset);

/// <summary>Reads GitHub's answer about the newest release. Only addresses of this repository are accepted.</summary>
public static class UpdateFeed
{
    /// <summary>GitHub leads from the former name to this one, but its answers contain only addresses with the present name.</summary>
    const string Name = "FablePeak/OpenMSnip";
    public const string Repository = "https://github.com/" + Name;
    public const string LatestRelease = "https://api.github.com/repos/" + Name + "/releases/latest";
    /// <summary>No package of this program is near this size; it stops a broken or hostile answer from filling the disk.</summary>
    public const long MaxSize = 400_000_000;
    static readonly SearchValues<char> s_hex = SearchValues.Create("0123456789abcdefABCDEF");

    public static string PackageName(Version version, string architecture) => $"OpenMSnip-{version.ToString(3)}-win-{architecture}.zip";

    /// <summary>Packages exist for x64 only; Windows on ARM runs them as well.</summary>
    public static string Architecture => RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X86 ? "x86" : "x64";

    /// <summary>"v1.2" and "1.2.0" are the same version. Previews such as "1.2.0-beta" are not versions.</summary>
    public static Version? ParseVersion(string? text)
    {
        text = text?.Trim();
        if (text is ['v' or 'V', ..]) text = text[1..];
        return Version.TryParse(text, out var v) && v.Revision < 0 ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
    }

    /// <summary>Null when the answer is not a final release with a proper version.</summary>
    public static ReleaseInfo? Parse(string json, string architecture)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root || Flag(root, "draft") || Flag(root, "prerelease")) return null;
            var tag = root["tag_name"]?.ToString();
            if (ParseVersion(tag) is not { } version) return null;
            UpdateAsset? asset = null;
            foreach (var item in root["assets"] as JsonArray ?? [])
                if (item is JsonObject o && o["name"]?.ToString() == PackageName(version, architecture))
                    asset = ParseAsset(o);
            return new ReleaseInfo(version, $"{Repository}/releases/tag/{Uri.EscapeDataString(tag!.Trim())}", asset);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException) { return null; }
    }

    static bool Flag(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue(out bool on) && on;

    static UpdateAsset? ParseAsset(JsonObject o)
    {
        const string prefix = "sha256:";
        var digest = o["digest"]?.ToString() ?? "";
        if (!digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || digest.Length != prefix.Length + 64 || digest.AsSpan(prefix.Length).ContainsAnyExcept(s_hex)) return null;
        if (o["size"] is not JsonValue s || !s.TryGetValue(out long size) || size is <= 0 or > MaxSize) return null;
        if (!Uri.TryCreate(o["browser_download_url"]?.ToString(), UriKind.Absolute, out var url) || !IsTrusted(url)) return null;
        return new UpdateAsset(o["name"]!.ToString(), url, digest[prefix.Length..].ToLowerInvariant(), size);
    }

    public static bool IsTrusted(Uri url) =>
        url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0 && url.Host == "github.com" && url.AbsolutePath.StartsWith("/" + Name + "/releases/download/", StringComparison.Ordinal);
}
