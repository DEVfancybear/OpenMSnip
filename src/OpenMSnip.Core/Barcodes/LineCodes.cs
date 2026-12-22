using System.Text;

namespace OpenMSnip.Core;

/// <summary>Reads EAN-13, EAN-8, UPC-A, UPC-E, Code 128 and Code 39 from the parts of a scan line.</summary>
static class LineCodes
{
    /// <summary>A text and how many parts it took. Weak codes have no or only a short check and must be seen on more lines.</summary>
    public readonly record struct Hit(string Text, int Parts, bool Weak);

    /// <summary>Looks for a code whose first bar is parts[1]. parts[0] is the quiet zone in front of it.</summary>
    public static Hit? Read(ReadOnlySpan<float> parts)
    {
        if (parts.Length < 27 || parts[0] < parts[1] * 2) return null;
        return Ean(parts) ?? Code128(parts) ?? Code39(parts);
    }

    /// <summary>How far the parts are from a pattern, in modules; endless when one part is far off.</summary>
    static float Error(ReadOnlySpan<float> parts, float module, ReadOnlySpan<byte> pattern)
    {
        float sum = 0;
        for (int i = 0; i < pattern.Length; i++)
        {
            float d = MathF.Abs(parts[i] / module - pattern[i]);
            if (d > 0.7f) return float.PositiveInfinity;
            sum += d;
        }
        return sum;
    }

    static float Sum(ReadOnlySpan<float> parts)
    {
        float sum = 0;
        foreach (float p in parts) sum += p;
        return sum;
    }

    // ---- EAN and UPC ----

    /// <summary>The widths of a digit: light, dark, light, dark. The second set is the same from right to left.</summary>
    internal static readonly byte[][] Digits = [[3, 2, 1, 1], [2, 2, 2, 1], [2, 1, 2, 2], [1, 4, 1, 1], [1, 1, 3, 2], [1, 2, 3, 1], [1, 1, 1, 4], [1, 3, 1, 2], [1, 2, 1, 3], [3, 1, 1, 2]];
    /// <summary>Which of six digits come from the second set, for the first digit of EAN-13. UPC-E uses it for its check digit.</summary>
    internal static ReadOnlySpan<byte> Sets => [0b000000, 0b001011, 0b001101, 0b001110, 0b010011, 0b011001, 0b011100, 0b010101, 0b010110, 0b011010];

    static Hit? Ean(ReadOnlySpan<float> parts)
    {
        float module = (parts[1] + parts[2] + parts[3]) / 3;
        if (Error(parts[1..], module, [1, 1, 1]) > 1.1f || parts[0] < module * 5) return null;
        return Long(parts, 6) ?? Long(parts, 4) ?? Short(parts);
    }

    /// <summary>EAN-13 and EAN-8: two halves with a mark between them.</summary>
    static Hit? Long(ReadOnlySpan<float> parts, int half)
    {
        int count = 3 + half * 4 + 5 + half * 4 + 3;
        if (parts.Length < count + 2) return null;
        float module = Sum(parts.Slice(1, count)) / (half * 14 + 11);
        if (Error(parts[1..], module, [1, 1, 1]) > 1.4f || Error(parts[(4 + half * 4)..], module, [1, 1, 1, 1, 1]) > 2 || Error(parts[(count - 2)..], module, [1, 1, 1]) > 1.4f || parts[count + 1] < module * 5) return null;
        Span<int> digits = stackalloc int[13];
        int sets = 0, at = 13 - 2 * half;
        for (int i = 0; i < 2 * half; i++)
        {
            int start = i < half ? 4 + i * 4 : 9 + i * 4;
            if (Digit(parts.Slice(start, 4), module) is not var (digit, second) || i >= half && second) return null;
            digits[at + i] = digit;
            if (second) sets |= 1 << (half - 1 - i);
        }
        if (half == 4 ? sets != 0 : (digits[0] = Sets.IndexOf((byte)sets)) < 0) return null;
        int sum = 0;
        for (int i = 0; i < 13; i++) sum += digits[i] * (i % 2 == 0 ? 1 : 3);
        if (sum % 10 != 0) return null;
        // An EAN-13 that starts with zero is printed as UPC-A with twelve digits.
        return new Hit(Join(digits[(half == 4 ? 5 : digits[0] == 0 ? 1 : 0)..]), count, half == 4);
    }

    static Hit? Short(ReadOnlySpan<float> parts)
    {
        const int count = 33;
        if (parts.Length < count + 2) return null;
        float module = Sum(parts.Slice(1, count)) / 51;
        if (Error(parts[1..], module, [1, 1, 1]) > 1.4f || Error(parts[28..], module, [1, 1, 1, 1, 1, 1]) > 2.2f || parts[count + 1] < module * 5) return null;
        Span<int> d = stackalloc int[6];
        int sets = 0;
        for (int i = 0; i < 6; i++)
        {
            if (Digit(parts.Slice(4 + i * 4, 4), module) is not var (digit, second)) return null;
            d[i] = digit;
            if (second) sets |= 1 << (5 - i);
        }
        // The sets tell the number system, zero or one, and the check digit.
        for (int system = 0; system < 2; system++)
            for (int check = 0; check < 10; check++)
            {
                int pattern = check == 0 ? 0b000111 : Sets[check];
                if (sets != (system == 0 ? pattern ^ 0b111111 : pattern)) continue;
                int[] all = d[5] switch
                {
                    <= 2 => [system, d[0], d[1], d[5], 0, 0, 0, 0, d[2], d[3], d[4]], 3 => [system, d[0], d[1], d[2], 0, 0, 0, 0, 0, d[3], d[4]],
                    4 => [system, d[0], d[1], d[2], d[3], 0, 0, 0, 0, 0, d[4]], _ => [system, d[0], d[1], d[2], d[3], d[4], 0, 0, 0, 0, d[5]],
                };
                int sum = check;
                for (int i = 0; i < all.Length; i++) sum += all[i] * (i % 2 == 0 ? 3 : 1);
                return sum % 10 == 0 ? new Hit($"{system}{Join(d)}{check}", count, true) : null;
            }
        return null;
    }

    static (int Digit, bool Second)? Digit(ReadOnlySpan<float> parts, float module)
    {
        // The sharper measure is the own width of the digit.
        float own = Sum(parts) / 7;
        if (MathF.Abs(own - module) > module * 0.16f) return null;
        (int Digit, bool Second) best = default;
        float least = 1.6f;
        Span<float> back = [parts[3], parts[2], parts[1], parts[0]];
        for (int i = 0; i < 10; i++)
        {
            if (Error(parts, own, Digits[i]) is var a && a < least) (least, best) = (a, (i, false));
            if (Error(back, own, Digits[i]) is var b && b < least) (least, best) = (b, (i, true));
        }
        return least < 1.6f ? best : null;
    }

    static string Join(ReadOnlySpan<int> digits)
    {
        Span<char> text = stackalloc char[digits.Length];
        for (int i = 0; i < text.Length; i++) text[i] = (char)('0' + digits[i]);
        return new string(text);
    }

    // ---- Code 128 ----

    /// <summary>Six widths for every value, beginning with a bar. 103 to 105 start a code and 106 ends it.</summary>
    internal static readonly byte[][] Values =
    [
        .. (
            "212222 222122 222221 121223 121322 131222 122213 122312 132212 221213 221312 231212 112232 122132 122231 113222 123122 123221 223211 221132 221231 213212 223112 312131 311222 321122 321221 312212 322112 322211 "
            + "212123 212321 232121 111323 131123 131321 112313 132113 132311 211313 231113 231311 112133 112331 132131 113123 113321 133121 313121 211331 231131 213113 213311 213131 311123 311321 331121 312113 312311 332111 "
            + "314111 221411 431111 111224 111422 121124 121421 141122 141221 112214 112412 122114 122411 142112 142211 241211 221114 413111 241112 134111 111242 121142 121241 114212 124112 124211 411212 421112 421211 212141 "
            + "214121 412121 111143 111341 131141 114113 114311 411113 411311 113141 114131 311141 411131 211412 211214 211232 233111").Split(' ').Select(v => v.Select(c => (byte)(c - '0')).ToArray()),
    ];

    static int Value(ReadOnlySpan<float> parts, float module, int from)
    {
        float own = Sum(parts[..6]) / 11, least = 2;
        if (MathF.Abs(own - module) > module * 0.13f) return -1;
        int best = -1;
        for (int i = from; i < Values.Length; i++) if (Error(parts, own, Values[i]) is var e && e < least) (least, best) = (e, i);
        return best;
    }

    static Hit? Code128(ReadOnlySpan<float> parts)
    {
        float module = Sum(parts.Slice(1, 6)) / 11;
        if (parts[0] < module * 5 || MathF.Abs(parts[1] / module - 2) > 0.7f) return null;
        int set = Value(parts[1..], module, 103);
        if (set is < 103 or > 105) return null;
        var values = new List<int> { set };
        int at = 7;
        for (; ; at += 6)
        {
            int v = at + 8 <= parts.Length ? Value(parts[at..], module, 0) : -1;
            if (v == 106) break;
            if (v is < 0 or >= 103) return null;
            values.Add(v);
        }
        // The end has one more bar, then comes the quiet zone.
        if (values.Count < 3 || MathF.Abs(parts[at + 6] / module - 2) > 0.8f || parts[at + 7] < module * 5) return null;
        int sum = values[0];
        for (int i = 1; i < values.Count - 1; i++) sum += i * values[i];
        return sum % 103 == values[^1] && Text(values[1..^1], set) is { Length: > 0 } text ? new Hit(text, at + 6, false) : null;
    }

    static string Text(List<int> values, int start)
    {
        var text = new StringBuilder();
        // 100 is set B, 101 is set A and 99 is set C.
        int set = start switch { 103 => 101, 104 => 100, _ => 99 }, shifted = 0, high = 0;
        bool stays = false;
        foreach (int v in values)
        {
            int now = shifted != 0 ? shifted : set;
            shifted = 0;
            if (now == 99 && v < 100) { text.Append(v.ToString("00")); continue; }
            if (v == 102) { if (text.Length > 0) text.Append('\u001d'); continue; }
            if (v == now && now != 99) { (high, stays) = high == 0 ? (128, false) : (stays ? 0 : 128, !stays); continue; }
            if (v is 99 or 100 or 101) { set = v; continue; }
            if (v == 98) { shifted = now == 100 ? 101 : 100; continue; }
            if (v > 95) continue;
            // Set A has the control characters where set B has the small letters.
            text.Append((char)((now == 101 && v >= 64 ? v - 64 : v + 32) + high));
            if (!stays) high = 0;
        }
        return text.ToString();
    }

    // ---- Code 39 ----

    // Groups of ten characters: the wide bars tell the place in the group and the wide space the group.
    const string Characters = "1234567890ABCDEFGHIJKLMNOPQRSTUVWXYZ-. *";
    static ReadOnlySpan<byte> Bars => [0b10001, 0b01001, 0b11000, 0b00101, 0b10100, 0b01100, 0b00011, 0b10010, 0b01010, 0b00110];
    static ReadOnlySpan<byte> Spaces => [0b0100, 0b0010, 0b0001, 0b1000];

    static Hit? Code39(ReadOnlySpan<float> parts)
    {
        if (Character(parts[1..], out float narrow) != '*' || parts[0] < narrow * 6) return null;
        var text = new StringBuilder();
        for (int at = 11; at + 10 <= parts.Length; at += 10)
        {
            // A narrow space stands between two characters.
            if (parts[at - 1] > narrow * 4.5f || Character(parts[at..], out float own) is not { } c || MathF.Abs(own - narrow) > narrow * 0.4f + 0.3f) return null;
            if (c != '*') { text.Append(c); continue; }
            return text.Length >= 2 && parts[at + 9] >= narrow * 6 ? new Hit(text.ToString(), at + 8, true) : null;
        }
        return null;
    }

    static char? Character(ReadOnlySpan<float> parts, out float narrow)
    {
        // Three of nine parts are wide.
        Span<float> sorted = stackalloc float[9];
        parts[..9].CopyTo(sorted);
        sorted.Sort();
        narrow = Sum(sorted[..6]) / 6;
        if (sorted[6] < sorted[5] * 1.4f || sorted[6] < narrow * 1.6f || sorted[8] > sorted[6] * 1.8f || sorted[8] > narrow * 4 || sorted[5] > sorted[0] * 2.6f) return null;
        float limit = (sorted[5] + sorted[6]) / 2;
        int bars = 0, spaces = 0;
        for (int i = 0; i < 9; i++) if (i % 2 == 0) bars = bars << 1 | (parts[i] > limit ? 1 : 0); else spaces = spaces << 1 | (parts[i] > limit ? 1 : 0);
        if (bars == 0) return spaces switch { 0b1110 => '$', 0b1101 => '/', 0b1011 => '+', 0b0111 => '%', _ => null };
        int place = Bars.IndexOf((byte)bars), group = Spaces.IndexOf((byte)spaces);
        return place < 0 || group < 0 ? null : Characters[group * 10 + place];
    }

}
