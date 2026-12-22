namespace OpenMSnip.Core;

/// <summary>Constants of the QR code standard (ISO/IEC 18004), model 2.</summary>
static class QrTables
{
    // Index: error correction level L, M, Q, H; then version - 1.
    static readonly byte[][] EcPerBlock =
    [
        [7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28],
        [13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
        [17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30],
    ];
    static readonly byte[][] BlockCount =
    [
        [1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25],
        [1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49],
        [1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68],
        [1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81],
    ];
    /// <summary>The two format bits of each level: L=01, M=00, Q=11, H=10.</summary>
    static readonly int[] LevelOfBits = [1, 0, 3, 2];

    public static int Size(int version) => version * 4 + 17;
    public static int EcLength(int version, int level) => EcPerBlock[level][version - 1];
    public static int Blocks(int version, int level) => BlockCount[level][version - 1];

    public static int TotalCodewords(int version)
    {
        int modules = (16 * version + 128) * version + 64;
        if (version >= 2)
        {
            int n = version / 7 + 2;
            modules -= (25 * n - 10) * n - 55;
            if (version >= 7) modules -= 36;
        }
        return modules / 8;
    }

    public static int[] AlignmentPositions(int version)
    {
        if (version == 1) return [];
        int n = version / 7 + 2, step = version == 32 ? 26 : (version * 4 + n * 2 + 1) / (n * 2 - 2) * 2;
        var result = new int[n];
        result[0] = 6;
        for (int i = n - 1, at = Size(version) - 7; i >= 1; i--, at -= step) result[i] = at;
        return result;
    }

    /// <summary>The 15-bit format word for five data bits, including the mask of the standard.</summary>
    public static int FormatWord(int data)
    {
        int rem = data;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        return ((data << 10) | rem) ^ 0x5412;
    }

    public static int LevelFromBits(int bits) => LevelOfBits[bits];
    public static int BitsFromLevel(int level) => Array.IndexOf(LevelOfBits, level);

    public static bool Mask(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0, 1 => y % 2 == 0, 2 => x % 3 == 0, 3 => (x + y) % 3 == 0, 4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0, 6 => (x * y % 2 + x * y % 3) % 2 == 0, _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    /// <summary>True for modules that hold finder, timing, alignment, format or version patterns.</summary>
    public static bool[,] FunctionModules(int version)
    {
        int n = Size(version);
        var f = new bool[n, n];
        void Fill(int x0, int y0, int w, int h) { for (int y = Math.Max(0, y0); y < Math.Min(n, y0 + h); y++) for (int x = Math.Max(0, x0); x < Math.Min(n, x0 + w); x++) f[x, y] = true; }
        Fill(0, 0, 9, 9); Fill(n - 8, 0, 8, 9); Fill(0, n - 8, 9, 8);
        Fill(6, 0, 1, n); Fill(0, 6, n, 1);
        var a = AlignmentPositions(version);
        for (int i = 0; i < a.Length; i++)
            for (int j = 0; j < a.Length; j++)
                if (!(i == 0 && j == 0 || i == 0 && j == a.Length - 1 || i == a.Length - 1 && j == 0)) Fill(a[i] - 2, a[j] - 2, 5, 5);
        if (version >= 7) { Fill(n - 11, 0, 3, 6); Fill(0, n - 11, 6, 3); }
        return f;
    }

    /// <summary>Data modules in the zigzag order of the standard.</summary>
    public static IEnumerable<(int X, int Y)> DataPath(int version)
    {
        int n = Size(version);
        var f = FunctionModules(version);
        bool up = true;
        for (int right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int i = 0; i < n; i++)
            {
                int y = up ? n - 1 - i : i;
                for (int j = 0; j < 2; j++) if (!f[right - j, y]) yield return (right - j, y);
            }
            up = !up;
        }
    }
}

/// <summary>Reed-Solomon codes over GF(256) with the polynomial 0x11D.</summary>
static class ReedSolomon
{
    static readonly byte[] Exp = new byte[512];
    static readonly byte[] Log = new byte[256];

    static ReedSolomon()
    {
        int x = 1;
        for (int i = 0; i < 255; i++) { Exp[i] = (byte)x; Log[x] = (byte)i; x <<= 1; if (x > 255) x ^= 0x11D; }
        for (int i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
    }

    static byte Mul(byte a, byte b) => a == 0 || b == 0 ? (byte)0 : Exp[Log[a] + Log[b]];
    static byte Div(byte a, byte b) => a == 0 ? (byte)0 : Exp[Log[a] + 255 - Log[b]];

    public static byte[] Remainder(ReadOnlySpan<byte> data, int length)
    {
        var generator = new byte[length];
        generator[^1] = 1;
        byte root = 1;
        for (int i = 0; i < length; i++)
        {
            for (int j = 0; j < length; j++) { generator[j] = Mul(generator[j], root); if (j + 1 < length) generator[j] ^= generator[j + 1]; }
            root = Mul(root, 2);
        }
        var result = new byte[length];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ result[0]);
            Array.Copy(result, 1, result, 0, length - 1);
            result[^1] = 0;
            for (int i = 0; i < length; i++) result[i] ^= Mul(generator[i], factor);
        }
        return result;
    }

    /// <summary>Corrects a block (data followed by check bytes) in place. False when there are too many errors.</summary>
    public static bool Correct(byte[] block, int ec)
    {
        var syndromes = new byte[ec];
        bool clean = true;
        for (int i = 0; i < ec; i++)
        {
            byte s = 0;
            foreach (byte b in block) s = (byte)(Mul(s, Exp[i]) ^ b);
            syndromes[i] = s;
            clean &= s == 0;
        }
        if (clean) return true;

        // Berlekamp-Massey. Polynomials are stored lowest degree first.
        byte[] sigma = [1], old = [1];
        int length = 0, m = 1;
        byte lastDelta = 1;
        for (int n = 0; n < ec; n++)
        {
            byte delta = syndromes[n];
            for (int i = 1; i <= length && i < sigma.Length; i++) delta ^= Mul(sigma[i], syndromes[n - i]);
            if (delta == 0) { m++; continue; }
            var next = new byte[Math.Max(sigma.Length, old.Length + m)];
            sigma.CopyTo(next, 0);
            byte factor = Div(delta, lastDelta);
            for (int i = 0; i < old.Length; i++) next[i + m] ^= Mul(old[i], factor);
            if (2 * length <= n) { (old, length, lastDelta, m) = (sigma, n + 1 - length, delta, 1); } else m++;
            sigma = next;
        }
        if (length * 2 > ec) return false;

        var omega = new byte[ec];
        for (int i = 0; i < ec; i++) for (int j = 0; j <= i && j < sigma.Length; j++) omega[i] ^= Mul(sigma[j], syndromes[i - j]);
        int found = 0;
        for (int position = 0; position < block.Length; position++)
        {
            byte inverse = Exp[(255 - position) % 255];
            if (Evaluate(sigma, inverse) != 0) continue;
            byte derivative = 0;
            for (int i = 1; i < sigma.Length; i += 2) derivative ^= Mul(sigma[i], Power(inverse, i - 1));
            if (derivative == 0) return false;
            // The first consecutive root is 2^0, so the magnitude has a factor X.
            block[block.Length - 1 - position] ^= Mul(Exp[position], Div(Evaluate(omega, inverse), derivative));
            found++;
        }
        return found == length;
    }

    static byte Power(byte a, int n) => a == 0 ? (byte)0 : Exp[Log[a] * n % 255];
    static byte Evaluate(byte[] p, byte x)
    {
        byte y = 0;
        for (int i = p.Length - 1; i >= 0; i--) y = (byte)(Mul(y, x) ^ p[i]);
        return y;
    }
}
