using System.Net;
using System.Text.Json.Nodes;
using OpenMSnip.Core;

namespace OpenMSnip.Services;

/// <summary>Looks for a newer release, only when the user asks. Nothing is downloaded or installed.</summary>
public static class Updates
{
    public const string Repository = "https://github.com/DEVfancybear/OpenMSnip";

    /// <summary>The page is set when the release is newer than this program.</summary>
    public static async Task<(string? Version, string? Page, string? Error)> CheckAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/DEVfancybear/OpenMSnip/releases/latest");
            request.Headers.UserAgent.ParseAdd("OpenMSnip");
            using var response = await Translator.SharedHttp.SendAsync(request);
            if (response.StatusCode == HttpStatusCode.NotFound) return default;
            response.EnsureSuccessStatusCode();
            var tag = JsonNode.Parse(await response.Content.ReadAsStringAsync())?["tag_name"]?.ToString() ?? "";
            return (tag, IsNewer(tag, App.Version) ? Repository + "/releases" : null, null);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { return (null, null, L.T("Could not check: {0}", e.Message)); }
    }

    public static bool IsNewer(string tag, string current) =>
        Version.TryParse(tag.TrimStart('v', 'V').Split('-', '+')[0], out var a) && Version.TryParse(current, out var b) && a > b;
}

/// <summary>Entry in the current user's Run key.</summary>
public static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "OpenMSnip";
    static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool IsEnabled
    {
        get { using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key); return key?.GetValue(Name) is string s && s.Equals(Command, StringComparison.OrdinalIgnoreCase); }
    }

    public static void Set(bool on)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key);
        if (on) key.SetValue(Name, Command); else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
