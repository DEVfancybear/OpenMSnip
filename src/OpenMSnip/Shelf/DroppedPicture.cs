using System.Net;
using System.Text.RegularExpressions;
using AwAUI.Graphics;
using AwAUI.Platform;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Shelf;

/// <summary>A picture that is dragged from a browser, which hands over a piece of the page with the address instead of a file.</summary>
static partial class DroppedPicture
{
    const int MaxBytes = 40_000_000;

    /// <summary>Asks only the address of the dropped picture. Tests replace it and use no network.</summary>
    internal static HttpClient Http = new(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) }) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = MaxBytes };

    [GeneratedRegex("""<img\b[^>]*?\bsrc\s*=\s*(?:"([^"]+)"|'([^']+)')""", RegexOptions.IgnoreCase)]
    private static partial Regex Image();
    [GeneratedRegex("<!--.*?-->|<[^>]*>", RegexOptions.Singleline)]
    private static partial Regex Markup();

    /// <summary>The address of the picture. Null for everything else, also for selected text with pictures in it.</summary>
    public static string? AddressIn(DataTransfer data)
    {
        if (data.Html is { } html && Image().Match(html) is { Success: true } image && string.IsNullOrWhiteSpace(WebUtility.HtmlDecode(Markup().Replace(html, ""))))
        {
            var address = WebUtility.HtmlDecode(image.Groups[1].Success ? image.Groups[1].Value : image.Groups[2].Value).Trim();
            if (address.StartsWith("//")) address = "https:" + address;
            if (address.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) || IsWeb(address)) return address;
        }
        return data.Uris.FirstOrDefault(u => u.IsAbsoluteUri && IsWeb(u.AbsoluteUri) && Library.IsPicturePath(u.AbsolutePath))?.AbsoluteUri;
    }

    static bool IsWeb(string address) => Uri.TryCreate(address, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

    public static async Task<Bitmap?> LoadAsync(string address)
    {
        try
        {
            byte[] bytes;
            if (address.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = address.IndexOf(',');
                if (comma < 0 || !address.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return null;
                bytes = Convert.FromBase64String(Uri.UnescapeDataString(address[(comma + 1)..]));
            }
            else
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                // Several servers refuse a request without a name.
                request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (compatible; OpenMSnip)");
                using var response = await Http.SendAsync(request);
                response.EnsureSuccessStatusCode();
                bytes = await response.Content.ReadAsByteArrayAsync();
            }
            return await ImageActions.DecodeAsync(bytes);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or FormatException) { Log.Warn("shelf", $"Loading a dropped picture failed: {e.GetType().Name}"); return null; }
    }
}
