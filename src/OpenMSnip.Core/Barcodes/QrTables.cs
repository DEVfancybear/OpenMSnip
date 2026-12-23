using System.Buffers;

namespace OpenMSnip.Core;

/// <summary>Constants of the QR code standard (ISO/IEC 18004), model 2.</summary>
static class QrTables
{
    // Index: 40 × the error correction level L, M, Q, H; then version - 1.
    static ReadOnlySpan<byte> EcPerBlock =>
    [
        7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30,
        10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
        13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30,
        17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30,
    ];
    static ReadOnlySpan<byte> BlockCount =>
    [
        1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25,
        1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49,
        1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68,
        1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81,
    ];
    /// <summary>The two format bits of each level: L=01, M=00, Q=11, H=10.</summary>
    static ReadOnlySpan<int> LevelOfBits => [1, 0, 3, 2];

    public static int Size(int version) => version * 4 + 17;
    public static int EcLength(int version, int level) => EcPerBlock[level * 40 + version - 1];
    public static int Blocks(int version, int level) => BlockCount[level * 40 + version - 1];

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
    public static int BitsFromLevel(int level) => LevelOfBits.IndexOf(level);

    public static bool Mask(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0, 1 => y % 2 == 0, 2 => x % 3 == 0, 3 => (x + y) % 3 == 0, 4 => (x / 3 + y / 2) % 2 == 0,
        5 => x * y % 2 + x * y % 3 == 0, 6 => (x * y % 2 + x * y % 3) % 2 == 0, _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
    };

    /// <summary>Marks the modules that hold finder, timing, alignment, format or version patterns, row by row.</summary>
    static void MarkPatterns(int version, Span<bool> marks)
    {
        int n = Size(version);
        Fill(marks, 0, 0, 9, 9); Fill(marks, n - 8, 0, 8, 9); Fill(marks, 0, n - 8, 9, 8);
        Fill(marks, 6, 0, 1, n); Fill(marks, 0, 6, n, 1);
        var a = AlignmentPositions(version);
        for (int i = 0; i < a.Length; i++)
            for (int j = 0; j < a.Length; j++)
                if (!(i == 0 && j == 0 || i == 0 && j == a.Length - 1 || i == a.Length - 1 && j == 0)) Fill(marks, a[i] - 2, a[j] - 2, 5, 5);
        if (version >= 7) { Fill(marks, n - 11, 0, 3, 6); Fill(marks, 0, n - 11, 6, 3); }

        void Fill(Span<bool> marks, int x, int y, int width, int height) { for (int row = y; row < y + height; row++) marks.Slice(row * n + x, width).Fill(true); }
    }

    static readonly (byte X, byte Y)[]?[] s_paths = new (byte, byte)[]?[41];

    /// <summary>Data modules in the zigzag order of the standard. A wrong guess of the size asks again and again, so the list of a version is kept: two bytes per module.</summary>
    public static (byte X, byte Y)[] DataPath(int version) => s_paths[version] ??= CreatePath(version);

    static (byte X, byte Y)[] CreatePath(int version)
    {
        int n = Size(version), count = 0;
        var marks = ArrayPool<bool>.Shared.Rent(n * n);
        var pattern = marks.AsSpan(0, n * n);
        pattern.Clear();
        MarkPatterns(version, pattern);
        var path = new (byte X, byte Y)[pattern.Count(false)];
        bool up = true;
        for (int right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int i = 0; i < n; i++)
            {
                int y = up ? n - 1 - i : i;
                for (int x = right; x > right - 2; x--) if (!pattern[y * n + x]) path[count++] = ((byte)x, (byte)y);
            }
            up = !up;
        }
        ArrayPool<bool>.Shared.Return(marks);
        return path;
    }
}

/// <summary>Reed-Solomon codes of the QR standard, over GF(256) with the polynomial 0x11D.</summary>
static class ReedSolomon
{
    public static byte[] Remainder(ReadOnlySpan<byte> data, int length)
    {
        var field = GaloisField.Qr;
        Span<int> generator = stackalloc int[length], rest = stackalloc int[length];
        generator.Clear();
        rest.Clear();
        generator[^1] = 1;
        for (int i = 0; i < length; i++)
            for (int j = 0; j < length; j++) generator[j] = field.Multiply(generator[j], field.Exp(i)) ^ (j + 1 < length ? generator[j + 1] : 0);
        foreach (byte b in data)
        {
            int factor = b ^ rest[0];
            rest[1..].CopyTo(rest);
            rest[^1] = 0;
            for (int i = 0; i < length; i++) rest[i] ^= field.Multiply(generator[i], factor);
        }
        var result = new byte[length];
        for (int i = 0; i < length; i++) result[i] = (byte)rest[i];
        return result;
    }

    /// <summary>Corrects a block (data followed by check bytes) in place. False when there are too many errors.</summary>
    public static bool Correct(Span<byte> block, int ec)
    {
        Span<int> numbers = stackalloc int[block.Length];
        for (int i = 0; i < block.Length; i++) numbers[i] = block[i];
        if (!GaloisField.Qr.Correct(numbers, ec)) return false;
        for (int i = 0; i < block.Length; i++) block[i] = (byte)numbers[i];
        return true;
    }
}
