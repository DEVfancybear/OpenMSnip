using System.Numerics;
using System.Text;
using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;

namespace OpenMSnip.Tests;

/// <summary>Draws the codes for the tests, written from the standards and apart from the readers.</summary>
static class BarcodeEncoder
{
    // ---- bars ----

    /// <summary>Bars as one row of modules, from widths that begin with a bar.</summary>
    static bool[,] Bars(IEnumerable<int> widths)
    {
        var row = new List<bool>();
        bool dark = true;
        foreach (int w in widths) { row.AddRange(Enumerable.Repeat(dark, w)); dark = !dark; }
        var m = new bool[row.Count, 1];
        for (int i = 0; i < row.Count; i++) m[i, 0] = row[i];
        return m;
    }

    static bool[,] Bars(string modules) { var m = new bool[modules.Length, 1]; for (int i = 0; i < modules.Length; i++) m[i, 0] = modules[i] == '1'; return m; }

    // The digits of the second half. The first half has them inverted, and its other set is that from right to left.
    static readonly string[] s_right = ["1110010", "1100110", "1101100", "1000010", "1011100", "1001110", "1010000", "1000100", "1001000", "1110100"];
    static readonly string[] s_sets = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];
    static string Left(char digit, char set) => set == 'L' ? Invert(s_right[digit - '0']) : new string([.. s_right[digit - '0'].Reverse()]);
    static string Invert(string s) => new([.. s.Select(c => c == '1' ? '0' : '1')]);

    /// <summary>The digit that makes a number right: from the end, every second digit counts three times.</summary>
    public static string WithCheck(string digits) => digits + (10 - digits.Reverse().Select((c, i) => (c - '0') * (i % 2 == 0 ? 3 : 1)).Sum() % 10) % 10;

    /// <summary>EAN-13 for 13 digits, UPC-A for 12 and EAN-8 for 8.</summary>
    public static bool[,] Ean(string digits)
    {
        if (digits.Length == 12) digits = "0" + digits;
        var (first, left, right) = digits.Length == 8 ? ("LLLL", digits[..4], digits[4..]) : (s_sets[digits[0] - '0'], digits[1..7], digits[7..]);
        return Bars("101" + string.Concat(left.Zip(first).Select(p => Left(p.First, p.Second))) + "01010" + string.Concat(right.Select(c => s_right[c - '0'])) + "101");
    }

    /// <summary>UPC-E for eight digits: the number system, six digits and the check digit.</summary>
    public static bool[,] UpcE(string digits)
    {
        string[] sets = ["GGGLLL", "GGLGLL", "GGLLGL", "GGLLLG", "GLGGLL", "GLLGGL", "GLLLGG", "GLGLGL", "GLGLLG", "GLLGLG"];
        var set = sets[digits[7] - '0'];
        if (digits[0] == '1') set = new([.. set.Select(c => c == 'G' ? 'L' : 'G')]);
        return Bars("101" + string.Concat(digits[1..7].Zip(set).Select(p => Left(p.First, p.Second))) + "010101");
    }

    public static bool[,] Code128(string text)
    {
        // Set C for even runs of digits, set A for control characters and set B for everything else.
        var values = new List<int>();
        char set = ' ';
        void Use(char to) { if (set != to) values.Add(set == ' ' ? to switch { 'A' => 103, 'B' => 104, _ => 105 } : to switch { 'A' => 101, 'B' => 100, _ => 99 }); set = to; }
        for (int i = 0; i < text.Length;)
        {
            int digits = text[i..].TakeWhile(char.IsAsciiDigit).Count();
            if (digits >= 4) { Use('C'); for (int k = 0; k < digits / 2; k++, i += 2) values.Add(int.Parse(text.AsSpan(i, 2))); continue; }
            if (text[i] < 32) { Use('A'); values.Add(text[i++] + 64); continue; }
            Use('B');
            // A character above 127 has a sign in front of it.
            if (text[i] > 127) { values.Add(100); values.Add(text[i++] - 128 - 32); } else values.Add(text[i++] - 32);
        }
        values.Add(values.Select((v, i) => v * Math.Max(1, i)).Sum() % 103);
        return Bars([.. values.SelectMany(v => LineCodes.Values[v].Select(b => (int)b)), 2, 3, 3, 1, 1, 1, 2]);
    }

    /// <summary>Nine bits per character, bars and spaces in turn; a set bit is a wide one.</summary>
    static readonly int[] s_code39 =
    [
        0x034, 0x121, 0x061, 0x160, 0x031, 0x130, 0x070, 0x025, 0x124, 0x064, 0x109, 0x049, 0x148, 0x019, 0x118, 0x058, 0x00D, 0x10C, 0x04C, 0x01C, 0x103, 0x043, 0x142, 0x013, 0x112, 0x052, 0x007, 0x106, 0x046, 0x016,
        0x181, 0x0C1, 0x1C0, 0x091, 0x190, 0x0D0, 0x085, 0x184, 0x0C4, 0x0A8, 0x0A2, 0x08A, 0x02A, 0x094,
    ];

    public static bool[,] Code39(string text, int wide = 3) => Bars($"*{text}*".SelectMany(c => (int[])[.. Enumerable.Range(0, 9).Select(i => (s_code39["0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%*".IndexOf(c)] >> (8 - i) & 1) != 0 ? wide : 1), 1]));

    // ---- error correction ----

    /// <summary>The check numbers of a message: the rest of a division by (x - a)(x - a²)…</summary>
    static int[] Check(int[] message, int count, int size, int polynomial)
    {
        bool prime = polynomial == 0;
        int Multiply(int a, int b)
        {
            if (prime) return a * b % size;
            int product = 0;
            for (; b > 0; b >>= 1) { if ((b & 1) != 0) product ^= a; if ((a <<= 1) >= size) a ^= polynomial; }
            return product;
        }
        int Minus(int a, int b) => prime ? (a - b + size) % size : a ^ b;
        int[] generator = [1];
        for (int i = 0, root = prime ? 3 : 2; i < count; i++, root = Multiply(root, prime ? 3 : 2))
        {
            var next = new int[generator.Length + 1];
            for (int k = 0; k < generator.Length; k++) { next[k] = prime ? (next[k] + generator[k]) % size : next[k] ^ generator[k]; next[k + 1] = Minus(next[k + 1], Multiply(generator[k], root)); }
            generator = next;
        }
        int[] rest = [.. message, .. new int[count]];
        for (int i = 0; i < message.Length; i++) for (int k = count, factor = rest[i]; k >= 0; k--) rest[i + k] = Minus(rest[i + k], Multiply(factor, generator[k]));
        return [.. rest[message.Length..].Select(r => Minus(0, r))];
    }

    static bool[] Bits(int value, int count) => [.. Enumerable.Range(0, count).Select(i => (value >> (count - 1 - i) & 1) != 0)];

    // ---- Data Matrix ----

    /// <summary>The bytes of a text: pairs of digits, ASCII, and one block of raw bytes for everything else.</summary>
    static List<int> DataMatrixBytes(string text)
    {
        var bytes = new List<int>();
        if (text.Any(c => c > 126))
        {
            var raw = Encoding.UTF8.GetBytes(text);
            bytes.Add(231);
            foreach (int v in raw.Length < 250 ? [raw.Length, .. raw] : (int[])[raw.Length / 250 + 249, raw.Length % 250, .. raw]) bytes.Add((v + 149 * (bytes.Count + 1) % 255 + 1) % 256);
            return bytes;
        }
        for (int i = 0; i < text.Length;)
            if (i + 1 < text.Length && char.IsAsciiDigit(text[i]) && char.IsAsciiDigit(text[i + 1])) { bytes.Add(130 + int.Parse(text.AsSpan(i, 2))); i += 2; }
            else bytes.Add(text[i++] + 1);
        return bytes;
    }

    public static bool[,] DataMatrix(string text, int rows = 0) => DataMatrix(DataMatrixBytes(text), rows);

    public static bool[,] DataMatrix(List<int> bytes, int rows = 0)
    {
        var s = Core.DataMatrix.Shapes.First(s => s.Data >= bytes.Count && (rows == 0 || s.Rows == rows));
        for (bool first = true; bytes.Count < s.Data; first = false)
            bytes.Add(first ? 129 : (129 + 149 * (bytes.Count + 1) % 253 + 1) is var pad && pad > 254 ? pad - 254 : pad);
        var all = new int[s.Data + s.Check];
        for (int i = 0; i < s.Data; i++) all[i] = bytes[i];
        for (int b = 0; b < s.Blocks; b++)
        {
            var check = Check([.. bytes.Where((_, i) => i % s.Blocks == b)], s.Check / s.Blocks, 256, 0x12D);
            for (int i = 0, at = s.Data + (b - s.Data % s.Blocks + s.Blocks) % s.Blocks; i < check.Length; i++, at += s.Blocks) all[at] = check[i];
        }
        var m = new bool[s.Columns, s.Rows];
        int regionRows = s.Rows / s.Down, regionColumns = s.Columns / s.Across;
        for (int y = 0; y < s.Rows; y++)
            for (int x = 0; x < s.Columns; x++)
                m[x, y] = x % regionColumns == 0 || y % regionRows == regionRows - 1 || y % regionRows == 0 && x % 2 == 0 || x % regionColumns == regionColumns - 1 && y % 2 == 1;
        for (int y = 0; y < s.Rows; y++) for (int x = 0; x < s.Columns; x++) if (y % regionRows == 0 && x % regionColumns == regionColumns - 1) m[x, y] = false;
        // A free corner has a fixed pattern.
        bool[,] map = new bool[s.MapColumns, s.MapRows], set = new bool[s.MapColumns, s.MapRows];
        foreach (var (at, bit, row, column) in Core.DataMatrix.Places(s.MapRows, s.MapColumns)) (map[column, row], set[column, row]) = ((all[at] >> (7 - bit) & 1) != 0, true);
        if (!set[s.MapColumns - 1, s.MapRows - 1]) map[s.MapColumns - 1, s.MapRows - 1] = map[s.MapColumns - 2, s.MapRows - 2] = true;
        for (int y = 0; y < s.MapRows; y++) for (int x = 0; x < s.MapColumns; x++) m[x + 2 * (x / (regionColumns - 2)) + 1, y + 2 * (y / (regionRows - 2)) + 1] = map[x, y];
        return m;
    }

    // ---- Aztec ----

    /// <summary>Capitals and digits in their own sets, everything else as raw bytes.</summary>
    static List<bool> AztecBits(string text)
    {
        var bits = new List<bool>();
        if (text.All(c => c is ' ' or >= 'A' and <= 'Z')) { foreach (char c in text) bits.AddRange(Bits(c == ' ' ? 1 : c - 'A' + 2, 5)); return bits; }
        if (text.All(char.IsAsciiDigit)) { bits.AddRange(Bits(30, 5)); foreach (char c in text) bits.AddRange(Bits(c - '0' + 2, 4)); return bits; }
        var raw = Encoding.UTF8.GetBytes(text);
        bits.AddRange(Bits(31, 5));
        bits.AddRange(raw.Length < 32 ? Bits(raw.Length, 5) : [.. Bits(0, 5), .. Bits(raw.Length - 31, 11)]);
        foreach (byte b in raw) bits.AddRange(Bits(b, 8));
        return bits;
    }

    public static bool[,] Aztec(string text, int layers = 0, bool compact = true) => Aztec(AztecBits(text), layers, compact);

    public static bool[,] Aztec(List<bool> bits, int layers = 0, bool compact = true)
    {
        for (layers = Math.Max(layers, 1); ; layers++)
        {
            if (compact && layers > 4) compact = false;
            int length = layers <= 2 ? 6 : layers <= 8 ? 8 : layers <= 22 ? 10 : 12, total = ((compact ? 88 : 112) + 16 * layers) * layers, count = total / length;
            // A word must not have the same bit everywhere, so one is put in where that would happen.
            var words = new List<int>();
            for (int i = 0; i < bits.Count;)
            {
                int word = 0;
                for (int k = 0; k < length; k++) word = word << 1 | (i + k >= bits.Count || bits[i + k] ? 1 : 0);
                int mask = (1 << length) - 2;
                if ((word & mask) == mask) { words.Add(word & mask); i += length - 1; } else if ((word & mask) == 0) { words.Add(word | 1); i += length - 1; } else { words.Add(word); i += length; }
            }
            if (words.Count + Math.Max(3, count / 5) > count || compact && words.Count > 64) continue;
            var (size, polynomial) = length switch { 6 => (64, 0x43), 8 => (256, 0x12D), 10 => (1024, 0x409), _ => (4096, 0x1069) };
            int[] all = [.. words, .. Check([.. words], count - words.Count, size, polynomial)];
            bool[] stream = [.. new bool[total % length], .. all.SelectMany(w => Bits(w, length))];
            int[] mode = compact ? [(layers - 1) << 2 | (words.Count - 1) >> 4, (words.Count - 1) & 15] : [.. Enumerable.Range(0, 4).Select(i => ((layers - 1) << 11 | (words.Count - 1)) >> (12 - 4 * i) & 15)];
            return Place(stream, [.. mode.Concat(Check(mode, compact ? 5 : 6, 16, 0x13)).SelectMany(w => Bits(w, 4))], layers, compact);
        }
    }

    static bool[,] Place(bool[] stream, bool[] mode, int layers, bool compact)
    {
        int plain = (compact ? 11 : 14) + layers * 4, size = compact ? plain : plain + 1 + 2 * ((plain / 2 - 1) / 15), middle = size / 2;
        var map = new int[plain];
        for (int i = 0; i < plain; i++) map[i] = i;
        if (!compact) for (int i = 0; i < plain / 2; i++) (map[plain / 2 - i - 1], map[plain / 2 + i]) = (middle - (i + i / 15) - 1, middle + (i + i / 15) + 1);
        var m = new bool[size, size];
        for (int i = 0, offset = 0; i < layers; i++)
        {
            int row = (layers - i) * 4 + (compact ? 9 : 12), last = plain - 1 - i * 2;
            for (int j = 0; j < row; j++)
                for (int k = 0; k < 2; k++)
                {
                    m[map[i * 2 + k], map[i * 2 + j]] = stream[offset + j * 2 + k];
                    m[map[i * 2 + j], map[last - k]] = stream[offset + row * 2 + j * 2 + k];
                    m[map[last - k], map[last - j]] = stream[offset + row * 4 + j * 2 + k];
                    m[map[last - j], map[i * 2 + k]] = stream[offset + row * 6 + j * 2 + k];
                }
            offset += row * 8;
        }
        if (!compact) for (int j = 0; j <= middle; j += 16) for (int k = 0; k < size; k++) foreach (int l in (int[])[middle - j, middle + j]) m[l, k] = m[k, l] = (k - middle) % 2 == 0;
        int ring = compact ? 5 : 7;
        for (int y = -ring; y <= ring; y++) for (int x = -ring; x <= ring; x++) if (Math.Max(Math.Abs(x), Math.Abs(y)) is var r && (r < ring || Math.Abs(x) >= ring - 1 && Math.Abs(y) >= ring - 1)) m[middle + x, middle + y] = r < ring && r % 2 == 0;
        foreach (var (x, y) in ((int, int)[])[(-ring, -ring), (1 - ring, -ring), (-ring, 1 - ring), (ring, -ring), (ring, 1 - ring), (ring, ring - 1)]) m[middle + x, middle + y] = true;
        int side = compact ? 7 : 10;
        for (int i = 0; i < side; i++)
        {
            int at = middle + (compact ? i - 3 : i - 5 + i / 5);
            m[at, middle - ring] = mode[i]; m[middle + ring, at] = mode[i + side]; m[at, middle + ring] = mode[3 * side - 1 - i]; m[middle - ring, at] = mode[4 * side - 1 - i];
        }
        return m;
    }

    // ---- PDF417 ----

    /// <summary>Capitals and spaces as text, long numbers as numbers and everything else as bytes.</summary>
    static List<int> Pdf417Words(string text)
    {
        var words = new List<int>();
        if (text.All(c => c is ' ' or >= 'A' and <= 'Z'))
        {
            int[] v = [.. text.Select(c => c == ' ' ? 26 : c - 'A'), .. text.Length % 2 == 1 ? [29] : Array.Empty<int>()];
            for (int i = 0; i < v.Length; i += 2) words.Add(v[i] * 30 + v[i + 1]);
            return words;
        }
        if (text.All(char.IsAsciiDigit))
        {
            words.Add(902);
            foreach (var chunk in text.Chunk(44)) { var part = new List<int>(); for (var n = BigInteger.Parse("1" + new string(chunk)); n > 0; n /= 900) part.Insert(0, (int)(n % 900)); words.AddRange(part); }
            return words;
        }
        var raw = Encoding.UTF8.GetBytes(text);
        words.Add(raw.Length % 6 == 0 ? 924 : 901);
        foreach (var chunk in raw.Chunk(6))
        {
            if (chunk.Length < 6) { words.AddRange(chunk.Select(b => (int)b)); continue; }
            var part = new int[5];
            long n = chunk.Aggregate(0L, (sum, b) => sum << 8 | b);
            for (int i = 4; i >= 0; i--, n /= 900) part[i] = (int)(n % 900);
            words.AddRange(part);
        }
        return words;
    }

    public static bool[,] Pdf417(string text, int columns = 4, int level = 2, int height = 3) => Pdf417(Pdf417Words(text), columns, level, height);

    public static bool[,] Pdf417(List<int> words, int columns = 4, int level = 2, int height = 3)
    {
        int check = 2 << level, rows = Math.Max(3, (words.Count + 1 + check + columns - 1) / columns);
        words.Insert(0, rows * columns - check);
        while (words.Count < rows * columns - check) words.Add(900);
        words.AddRange(Check([.. words], check, 929, 0));
        var m = new bool[17 * (columns + 3) + 18, rows * height];
        for (int r = 0; r < rows; r++)
        {
            int a = (rows - 1) / 3, b = level * 3 + (rows - 1) % 3, c = columns - 1;
            var (left, right) = (r % 3) switch { 0 => (a, c), 1 => (b, a), _ => (c, b) };
            int Pattern(int value) => Core.Pdf417.Patterns[r % 3][value];
            int[] patterns = [81111113, Pattern(r / 3 * 30 + left), .. words[(r * columns)..((r + 1) * columns)].Select(Pattern), Pattern(r / 3 * 30 + right), 711311121];
            var row = Bars(patterns.SelectMany(p => p.ToString().Select(d => d - '0')));
            for (int x = 0; x < row.GetLength(0); x++) for (int y = 0; y < height; y++) m[x, r * height + y] = row[x, 0];
        }
        return m;
    }

    // ---- pictures ----

    /// <summary>Draws modules around the middle of a picture. <paramref name="blur"/> is the radius in pixels, and <paramref name="noise"/> the largest change of a pixel.</summary>
    public static Bitmap Draw(bool[,] m, float module, float tall = 0, float degrees = 0, bool inverted = false, int margin = 24, int blur = 0, int noise = 0, byte light = 255, byte dark = 0)
    {
        if (tall == 0) tall = module;
        int columns = m.GetLength(0), rows = m.GetLength(1);
        float radians = degrees * MathF.PI / 180, cos = MathF.Cos(radians), sin = MathF.Sin(radians), w = columns * module, h = rows * tall;
        int width = (int)MathF.Ceiling(MathF.Abs(cos) * w + MathF.Abs(sin) * h) + 2 * margin, height = (int)MathF.Ceiling(MathF.Abs(sin) * w + MathF.Abs(cos) * h) + 2 * margin;
        var values = new float[width, height];
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int hits = 0;
                for (int s = 0; s < 16; s++)
                {
                    float dx = x + (s % 4 + 0.5f) / 4 - width / 2f, dy = y + (s / 4 + 0.5f) / 4 - height / 2f;
                    int i = (int)MathF.Floor((dx * cos + dy * sin + w / 2) / module), j = (int)MathF.Floor((-dx * sin + dy * cos + h / 2) / tall);
                    if (i >= 0 && j >= 0 && i < columns && j < rows && m[i, j]) hits++;
                }
                values[x, y] = (inverted ? hits : 16 - hits) / 16f * (light - dark) + dark;
            }
        });
        if (blur > 0) values = Blur(values, blur);
        var random = new Random(7);
        var image = new Bitmap(new PixelSize(width, height), PixelFormat.Bgra8888);
        for (int y = 0; y < height; y++)
        {
            var row = image.GetRow(y);
            for (int x = 0; x < width; x++) { row[x * 4] = row[x * 4 + 1] = row[x * 4 + 2] = (byte)Math.Clamp(values[x, y] + random.Next(-noise, noise + 1), 0, 255); row[x * 4 + 3] = 255; }
        }
        return image;
    }

    static float[,] Blur(float[,] from, int radius)
    {
        // Twice the mean of a square is close to the blur of a camera.
        for (int pass = 0; pass < 2; pass++)
        {
            int w = from.GetLength(0), h = from.GetLength(1);
            var to = new float[w, h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float sum = 0;
                    for (int j = -radius; j <= radius; j++) for (int i = -radius; i <= radius; i++) sum += from[Math.Clamp(x + i, 0, w - 1), Math.Clamp(y + j, 0, h - 1)];
                    to[x, y] = sum / ((2 * radius + 1) * (2 * radius + 1));
                }
            from = to;
        }
        return from;
    }
}
