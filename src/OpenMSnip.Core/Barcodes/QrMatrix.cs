using System.Runtime.InteropServices;
using System.Text;

namespace OpenMSnip.Core;

/// <summary>Reads the text out of the modules of a QR code.</summary>
static class QrMatrix
{
    /// <summary>Takes n rows of n modules; true is dark.</summary>
    public static string? Decode(ReadOnlySpan<bool> modules, int n)
    {
        int version = (n - 17) / 4;
        if (n < 21 || n > 177 || n % 4 != 1) return null;
        // The format stands twice in the picture. The word of the standard that is nearest to one of them counts.
        int a = 0, b = 0;
        for (int i = 0; i <= 5; i++) a |= Bit(modules[i * n + 8], i);
        a |= Bit(modules[7 * n + 8], 6) | Bit(modules[8 * n + 8], 7) | Bit(modules[8 * n + 7], 8);
        for (int i = 9; i < 15; i++) a |= Bit(modules[8 * n + 14 - i], i);
        for (int i = 0; i < 8; i++) b |= Bit(modules[8 * n + n - 1 - i], i);
        for (int i = 8; i < 15; i++) b |= Bit(modules[(n - 15 + i) * n + 8], i);
        int format = 0, distance = 15;
        for (int bits = 0; bits < 32; bits++)
        {
            int word = QrTables.FormatWord(bits), wrong = Math.Min(int.PopCount(word ^ a), int.PopCount(word ^ b));
            if (wrong < distance) (format, distance) = (bits, wrong);
        }
        if (distance > 3) return null;
        int level = QrTables.LevelFromBits(format >> 3), mask = format & 7, total = QrTables.TotalCodewords(version);

        // The largest code has 3706 bytes.
        Span<byte> raw = stackalloc byte[total];
        raw.Clear();
        int bit = 0;
        foreach (var (x, y) in QrTables.DataPath(version).AsSpan(0, total * 8))
        {
            if (modules[y * n + x] != QrTables.Mask(mask, x, y)) raw[bit >> 3] |= (byte)(0x80 >> (bit & 7));
            bit++;
        }

        // The bytes of all blocks take turns: first the data, where the last blocks have one byte more, and then the check bytes.
        int ec = QrTables.EcLength(version, level), blocks = QrTables.Blocks(version, level), shorter = blocks - total % blocks, length = total / blocks - ec, dataLength = total - ec * blocks;
        Span<byte> data = stackalloc byte[dataLength], block = stackalloc byte[length + 1 + ec];
        for (int j = 0, at = 0; j < blocks; j++)
        {
            int own = j < shorter ? length : length + 1;
            var part = block[..(own + ec)];
            for (int i = 0; i < length; i++) part[i] = raw[i * blocks + j];
            if (own > length) part[length] = raw[length * blocks + j - shorter];
            for (int i = 0; i < ec; i++) part[own + i] = raw[dataLength + i * blocks + j];
            if (!ReedSolomon.Correct(part, ec)) return null;
            part[..own].CopyTo(data[at..]);
            at += own;
        }
        return Text(data, version);
    }

    static int Bit(bool value, int position) => value ? 1 << position : 0;

    /// <summary>Takes numbers of any length from the bits of a text. Behind the end are zeros.</summary>
    ref struct Bits(ReadOnlySpan<byte> data)
    {
        readonly ReadOnlySpan<byte> _data = data;
        int _at;
        public readonly int Left => _data.Length * 8 - _at;

        public int Take(int count)
        {
            int v = 0;
            for (int i = 0; i < count; i++, _at++) v = v << 1 | (_at < _data.Length * 8 ? _data[_at >> 3] >> (7 - (_at & 7)) & 1 : 0);
            return v;
        }
    }

    static string? Text(ReadOnlySpan<byte> data, int version)
    {
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";
        var bits = new Bits(data);
        int size = version < 10 ? 0 : version < 27 ? 1 : 2;
        List<byte> bytes = [];
        StringBuilder text = new();
        Encoding? encoding = null;
        while (bits.Left >= 4)
        {
            int mode = bits.Take(4);
            if (mode == 0) break;
            // Bytes that follow each other are one text, even when they come in parts.
            if (mode is 1 or 2 or 7 or 8) Flush();
            switch (mode)
            {
                case 1:
                    int digits = bits.Take(10 + size * 2);
                    if (digits > 7089) return null;
                    for (; digits >= 3; digits -= 3) text.Append(bits.Take(10).ToString("000"));
                    if (digits == 2) text.Append(bits.Take(7).ToString("00")); else if (digits == 1) text.Append(bits.Take(4));
                    break;
                case 2:
                    int count = bits.Take(size == 0 ? 9 : size == 1 ? 11 : 13);
                    for (; count >= 2; count -= 2) { int v = bits.Take(11); if (v >= 45 * 45) return null; text.Append(alphabet[v / 45]).Append(alphabet[v % 45]); }
                    if (count == 1) { int v = bits.Take(6); if (v >= 45) return null; text.Append(alphabet[v]); }
                    break;
                case 4:
                    int length = bits.Take(size == 0 ? 8 : 16);
                    if (length * 8 > bits.Left) return null;
                    for (; length > 0; length--) bytes.Add((byte)bits.Take(8));
                    break;
                case 8:
                    int kanji = bits.Take(size == 0 ? 8 : size == 1 ? 10 : 12);
                    List<byte> signs = [with(capacity: Math.Min(kanji * 2, data.Length * 2))];
                    for (; kanji > 0; kanji--) { int v = bits.Take(13), c = (v / 0xC0 << 8) + v % 0xC0; c += c < 0x1F00 ? 0x8140 : 0xC140; signs.Add((byte)(c >> 8)); signs.Add((byte)c); }
                    text.Append(CodeText.Page(932).GetString(CollectionsMarshal.AsSpan(signs)));
                    break;
                case 7:
                    int eci = bits.Take(8);
                    if ((eci & 0x80) != 0) eci = (eci & 0xC0) == 0x80 ? (eci & 0x3F) << 8 | bits.Take(8) : (eci & 0x1F) << 16 | bits.Take(16);
                    encoding = CodeText.ForEci(eci);
                    break;
                case 3: bits.Take(16); break;
                case 5: break;
                case 9: bits.Take(8); break;
                default: return null;
            }
        }
        Flush();
        return text.Length == 0 ? null : text.ToString();

        void Flush()
        {
            if (bytes.Count == 0) return;
            text.Append(CodeText.Decode(CollectionsMarshal.AsSpan(bytes), encoding, usual: 936));
            bytes.Clear();
        }
    }
}
