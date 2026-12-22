using System.Globalization;

namespace OpenMSnip.Core;

public enum ColorCopyFormat { Hex, Rgb, Hsl, Hsv }

public static class ColorFormats
{
    public static string Format(this Rgb c, ColorCopyFormat format)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
        double hue = delta == 0 ? 0 : max == r ? 60 * (((g - b) / delta + 6) % 6) : max == g ? 60 * ((b - r) / delta + 2) : 60 * ((r - g) / delta + 4);
        double light = (max + min) / 2;
        double hslS = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * light - 1)), hsvS = max == 0 ? 0 : delta / max;
        static string N(double v) => Math.Round(v, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);
        return format switch
        {
            ColorCopyFormat.Rgb => $"rgb({c.R}, {c.G}, {c.B})",
            ColorCopyFormat.Hsl => $"hsl({N(hue)}, {N(hslS * 100)}%, {N(light * 100)}%)",
            ColorCopyFormat.Hsv => $"hsv({N(hue)}, {N(hsvS * 100)}%, {N(max * 100)}%)",
            _ => $"#{c.R:X2}{c.G:X2}{c.B:X2}",
        };
    }

    /// <summary>Accepts "#RGB", "#RRGGBB" and "rgb(r, g, b)", used when pinning a copied color.</summary>
    public static bool TryParse(string? text, out Rgb color)
    {
        color = default;
        var s = text.AsSpan().Trim();
        if (s.IsEmpty || s.Length > 40) return false;
        if (s[0] == '#')
        {
            var hex = s[1..];
            if (hex.Length is not (3 or 6) || !int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int v)) return false;
            // "#f80" stands for "#ff8800".
            color = hex.Length == 3 ? new Rgb((byte)((v >> 8) * 17), (byte)((v >> 4 & 15) * 17), (byte)((v & 15) * 17)) : new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return true;
        }
        if (!s.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) || s[^1] != ')') return false;
        s = s[4..^1];
        Span<Range> parts = stackalloc Range[4];
        if (s.Split(parts, ',') != 3 || !byte.TryParse(s[parts[0]], out byte r) || !byte.TryParse(s[parts[1]], out byte g) || !byte.TryParse(s[parts[2]], out byte b)) return false;
        color = new Rgb(r, g, b);
        return true;
    }
}
