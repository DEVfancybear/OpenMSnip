using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using AwAUI;

namespace OpenMSnip.Core;

public enum BackdropStyle { None, OceanAurora, WarmSunset, EmeraldMist, CleanStudio, NoirCarbon }
public enum BackdropAspect { Auto, Ratio16x9, Ratio4x3, Ratio1x1 }
public enum WatermarkStyle { None, Corner, Tiled }

public sealed record WatermarkConfig
{
    public WatermarkStyle Style { get; init; } = WatermarkStyle.None;
    public string Text { get; init; } = "";
    public float Opacity { get; init; } = 0.78f;
    public float SizeScale { get; init; } = 1;
    public bool IncludeDate { get; init; }

    public string ResolvedText(DateTime? now = null)
    {
        var text = string.IsNullOrWhiteSpace(Text) ? "OpenMSnip" : Text.Trim();
        return IncludeDate ? $"{text} · {(now ?? DateTime.Now).ToString("yyyy.MM.dd", CultureInfo.InvariantCulture)}" : text;
    }
}

public sealed record ExportOptions
{
    public float CornerRadius { get; init; }
    public BackdropStyle Backdrop { get; init; }
    public BackdropAspect Aspect { get; init; }
    public WatermarkConfig Watermark { get; init; } = new();

    public bool IsPlain => CornerRadius <= 0.5f && Backdrop == BackdropStyle.None && Watermark.Style == WatermarkStyle.None;
}

public static class Backdrops
{
    public static Color[] Stops(this BackdropStyle style) => style switch
    {
        BackdropStyle.OceanAurora => [Color.FromRgb(67, 56, 202), Color.FromRgb(126, 34, 206), Color.FromRgb(14, 165, 233)],
        BackdropStyle.WarmSunset => [Color.FromRgb(244, 63, 94), Color.FromRgb(249, 115, 22), Color.FromRgb(251, 191, 36)],
        BackdropStyle.EmeraldMist => [Color.FromRgb(13, 148, 136), Color.FromRgb(16, 185, 129), Color.FromRgb(110, 231, 183)],
        BackdropStyle.CleanStudio => [Color.FromRgb(236, 240, 246), Color.FromRgb(214, 222, 235), Color.FromRgb(201, 211, 227)],
        BackdropStyle.NoirCarbon => [Color.FromRgb(34, 39, 52), Color.FromRgb(20, 23, 32), Color.FromRgb(13, 15, 22)],
        _ => [],
    };

    public static float Padding(Size card) => MathF.Round(Math.Clamp(MathF.Min(card.Width, card.Height) * 0.12f, 32, 68));

    public static float? Ratio(this BackdropAspect aspect) => aspect switch
    {
        BackdropAspect.Ratio16x9 => 16f / 9, BackdropAspect.Ratio4x3 => 4f / 3, BackdropAspect.Ratio1x1 => 1, _ => null,
    };
}

public static class FilenameTemplate
{
    public const string Default = "OpenMSnip-{date}-{time}";
    static readonly SearchValues<char> s_forbidden = SearchValues.Create(Path.GetInvalidFileNameChars());
    /// <summary>Names of devices, with any extension.</summary>
    static readonly FrozenSet<string> s_devices = [with(StringComparer.OrdinalIgnoreCase), "CON", "PRN", "AUX", "NUL", .. Enumerable.Range(0, 10).SelectMany(i => (string[])[$"COM{i}", $"LPT{i}"])];

    public static string Render(string? template, DateTime now, int width, int height, string extension)
    {
        var c = CultureInfo.InvariantCulture;
        var stem = string.IsNullOrWhiteSpace(template) ? Default : template.Trim();
        (string, string)[] tokens =
        [
            ("{date}", now.ToString("yyyyMMdd", c)), ("{time}", now.ToString("HHmmss", c)), ("{yyyy}", now.ToString("yyyy", c)),
            ("{MM}", now.ToString("MM", c)), ("{dd}", now.ToString("dd", c)), ("{HH}", now.ToString("HH", c)), ("{mm}", now.ToString("mm", c)),
            ("{ss}", now.ToString("ss", c)), ("{SSS}", now.ToString("fff", c)), ("{w}", width.ToString(c)), ("{h}", height.ToString(c)),
        ];
        foreach (var (token, value) in tokens) stem = stem.Replace(token, value);
        if (stem.AsSpan().ContainsAny(s_forbidden)) stem = string.Create(stem.Length, stem, (safe, text) => { text.CopyTo(safe); safe.ReplaceAny(s_forbidden, '-'); });
        stem = stem.Replace("..", "-").Trim('.', ' ');
        if (stem.Length > 100) stem = stem[..100];
        if (stem.Length == 0 || IsReserved(stem)) stem = $"OpenMSnip-{now.ToString("yyyyMMdd-HHmmss", c)}";
        return $"{stem}.{extension.TrimStart('.')}";
    }

    static bool IsReserved(string stem) => s_devices.GetAlternateLookup<ReadOnlySpan<char>>().Contains(stem.IndexOf('.') is >= 0 and var dot ? stem.AsSpan(0, dot) : stem);

    /// <summary>First free path in the folder; existing files are never overwritten.</summary>
    public static string UniquePath(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        for (int i = 2; File.Exists(path); i++)
            path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(fileName)}-{i}{Path.GetExtension(fileName)}");
        return path;
    }
}
