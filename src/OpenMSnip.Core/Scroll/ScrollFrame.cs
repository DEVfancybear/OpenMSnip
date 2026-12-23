using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace OpenMSnip.Core;

/// <summary>Mean brightness of 64 column bands of one row. Rows are compared by it before their pixels are looked at.</summary>
[InlineArray(ScrollFrame.Bands)]
struct RowSignature { byte _band; }

/// <summary>One bit for every tile column of a row.</summary>
[InlineArray(4)]
struct TileSet { ulong _word; }

static class TileSets
{
    public static bool Has(this in TileSet set, int column) => (set[column >> 6] >> (column & 63) & 1) != 0;
    public static void Set(this ref TileSet set, int column) => set[column >> 6] |= 1UL << (column & 63);
    public static void Clear(this ref TileSet set, int column) => set[column >> 6] &= ~(1UL << (column & 63));
    public static bool IsEmpty(this in TileSet set) => (set[0] | set[1] | set[2] | set[3]) == 0;
}

/// <summary>One picture of the scrolling area, turned so that it always scrolls from top to bottom, with a description of its rows.</summary>
sealed class ScrollFrame
{
    public const int Bands = 64;
    /// <summary>Largest difference of a color channel, and of a band, that still counts as equal.</summary>
    const byte PixelTolerance = 10, BandTolerance = 3;
    static readonly ParallelOptions s_parallel = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) };

    public readonly int Width, Height;
    /// <summary>Side length of a tile, the unit in which moving and fixed parts are told apart.</summary>
    public readonly int Tile;
    public readonly int Columns;
    /// <summary>Tile columns left of the zone where a scroll bar may be, which moves against the content.</summary>
    public readonly int Matched;
    public readonly uint[] Pixels;
    public readonly byte[] Signature;
    /// <summary>For every row the bands that differ from the row above or below. Only those say something about the position.</summary>
    public readonly ulong[] Ink;
    readonly bool _horizontal;

    public ScrollFrame(int width, int height, bool horizontal)
    {
        _horizontal = horizontal;
        (Width, Height) = horizontal ? (height, width) : (width, height);
        Tile = Width < 640 ? 8 : Width <= 4096 ? 16 : Math.Max(32, (int)BitOperations.RoundUpToPowerOf2((uint)(Width + 255) / 256));
        Columns = (Width + Tile - 1) / Tile;
        Matched = Math.Max(1, (Width - BarZone(Width)) / Tile);
        (Pixels, Signature, Ink) = (new uint[Width * Height], new byte[Height * Bands], new ulong[Height]);
    }

    /// <summary>Width of the zone at the far edge where a scroll bar is expected.</summary>
    public static int BarZone(int width) => Math.Clamp(width / 18, Math.Min(10, width / 2), 42);

    public Span<uint> Row(int y) => Pixels.AsSpan(y * Width, Width);
    public ReadOnlySpan<byte> Bandwise(int y) => Signature.AsSpan(y * Bands, Bands);

    /// <summary>Runs a loop over rows in a few parts side by side.</summary>
    public static void Rows(int count, Action<int, int> part) => Rows(count, 48, part);

    /// <param name="least">Rows that are worth a thread.</param>
    public static void Rows(int count, int least, Action<int, int> part)
    {
        int parts = Math.Clamp(count / least, 1, s_parallel.MaxDegreeOfParallelism * 2);
        if (parts == 1) part(0, count);
        else Parallel.For(0, parts, s_parallel, i => part((int)((long)count * i / parts), (int)((long)count * (i + 1) / parts)));
    }

    /// <summary>Takes over the pixels. The fourth byte is undefined in screen captures, so every pixel is made opaque.</summary>
    public unsafe void Read(ReadOnlySpan<byte> source, int rowBytes)
    {
        var (columns, rows) = _horizontal ? (Height, Width) : (Width, Height);
        if (source.Length < (long)(rows - 1) * rowBytes + columns * 4L) throw new ArgumentException($"{source.Length} bytes are too few for {columns} x {rows} pixels");
        // SAFETY: the check above covers every row, and the threads end before the memory may move again.
        fixed (byte* first = source)
        {
            nint start = (nint)first;
            Rows(Height, (from, to) =>
            {
                if (_horizontal) Turn(start, rowBytes, from, to);
                else for (int y = from; y < to; y++) Opaque(new ReadOnlySpan<uint>((void*)(start + (nint)y * rowBytes), Width), Row(y));
                for (int y = from; y < to; y++) Describe(Row(y), Signature.AsSpan(y * Bands, Bands));
            });
        }
        for (int y = 0; y < Height; y++) Ink[y] = (y > 0 ? ~Alike(Bandwise(y), Bandwise(y - 1)) : 0) | (y + 1 < Height ? ~Alike(Bandwise(y), Bandwise(y + 1)) : 0);
    }

    static void Opaque(ReadOnlySpan<uint> source, Span<uint> target)
    {
        int x = 0;
        ref uint s = ref MemoryMarshal.GetReference(source), t = ref MemoryMarshal.GetReference(target);
        for (var alpha = Vector128.Create(0xFF000000u); x + 4 <= source.Length; x += 4) (Vector128.LoadUnsafe(ref s, (nuint)x) | alpha).StoreUnsafe(ref t, (nuint)x);
        for (; x < source.Length; x++) target[x] = source[x] | 0xFF000000;
    }

    /// <summary>Columns become rows, in small blocks because reading a picture down its columns is slow.</summary>
    unsafe void Turn(nint start, int rowBytes, int from, int to)
    {
        for (int y0 = from; y0 < to; y0 += 16)
            for (int x = 0; x < Width; x++)
            {
                // SAFETY: a row of the source has Height pixels when the picture is turned.
                var source = (uint*)(start + (nint)x * rowBytes);
                for (int y = y0, end = Math.Min(to, y0 + 16); y < end; y++) Pixels[y * Width + x] = source[y] | 0xFF000000;
            }
    }

    public static void Describe(ReadOnlySpan<uint> row, Span<byte> signature)
    {
        int used = Math.Max(1, row.Length - BarZone(row.Length)), step = Math.Max(1, used / (Bands * 16));
        for (int b = 0; b < Bands; b++)
        {
            int x = b * used / Bands, end = Math.Max(x + 1, (b + 1) * used / Bands), sum = 0, n = 0;
            for (; x < end; x += step, n++)
            {
                uint p = row[x];
                sum += (int)((p & 255) * 29 + ((p >> 8) & 255) * 150 + ((p >> 16) & 255) * 77);
            }
            signature[b] = (byte)(sum / n >> 8);
        }
    }

    /// <summary>One bit for every band that is equal in both rows.</summary>
    public static ulong Alike(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) => Alike(ref MemoryMarshal.GetReference(a), ref MemoryMarshal.GetReference(b));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ulong Alike(ref byte a, ref byte b)
    {
        ulong result = 0;
        for (int i = 0; i < Bands; i += 16)
        {
            Vector128<byte> p = Vector128.LoadUnsafe(ref a, (nuint)i), q = Vector128.LoadUnsafe(ref b, (nuint)i), difference = Vector128.Max(p, q) - Vector128.Min(p, q);
            result |= (ulong)Vector128.Equals(Vector128.Min(difference, Vector128.Create(BandTolerance)), difference).ExtractMostSignificantBits() << i;
        }
        return result;
    }

    /// <summary>Counts for every tile column the pixels that differ between two rows.</summary>
    public static void Differences(ReadOnlySpan<uint> a, ReadOnlySpan<uint> b, int tile, Span<byte> counts, byte tolerance = PixelTolerance)
    {
        ref uint p = ref MemoryMarshal.GetReference(a), q = ref MemoryMarshal.GetReference(b);
        var limit = Vector128.Create(tolerance);
        for (int c = 0, x = 0; c < counts.Length; c++)
        {
            int end = Math.Min(a.Length, x + tile), equal = 0, first = x;
            var lanes = Vector128<uint>.Zero;
            for (; x + 4 <= end; x += 4)
            {
                Vector128<byte> v = Vector128.LoadUnsafe(ref p, (nuint)x).AsByte(), w = Vector128.LoadUnsafe(ref q, (nuint)x).AsByte(), difference = Vector128.Max(v, w) - Vector128.Min(v, w);
                // Minus one in every lane whose four channels are all within the tolerance.
                lanes -= Vector128.Equals(Vector128.Equals(Vector128.Min(difference, limit), difference).AsUInt32(), Vector128<uint>.AllBitsSet);
            }
            equal = (int)Vector128.Sum(lanes);
            for (; x < end; x++) if (Close(a[x], b[x], tolerance)) equal++;
            counts[c] = (byte)Math.Min(255, end - first - equal);
        }
    }

    public static bool Close(uint a, uint b, int tolerance = PixelTolerance) =>
        Math.Abs((int)(a & 255) - (int)(b & 255)) <= tolerance && Math.Abs((int)((a >> 8) & 255) - (int)((b >> 8) & 255)) <= tolerance && Math.Abs((int)((a >> 16) & 255) - (int)((b >> 16) & 255)) <= tolerance;

    /// <summary>
    /// The places at which this frame looks most like the reference rows, best first: row y of the frame is row y + place
    /// of the reference. Only the description of the rows is compared, so the caller has to check the pixels.
    /// </summary>
    public List<int> Places(byte[] reference, int rows, int top, int bottom, int overlap, ulong bands, int probes)
    {
        int low = overlap - bottom, count = rows - top - overlap - low + 1;
        if (count <= 0 || bottom <= top) return [];
        var ints = ArrayPool<int>.Shared;
        // The rows with ink, or some of them at even distances, and before each of them the bands of all earlier ones.
        int[] probe = ints.Rent(bottom - top);
        int used = 0;
        for (int y = top; y < bottom; y++) if ((Ink[y] & bands) != 0) probe[used++] = y;
        if (used == 0) { ints.Return(probe); return []; }
        if (used > probes)
        {
            for (int i = 0; i < probes; i++) probe[i] = probe[(int)((long)i * used / probes)];
            used = probes;
        }
        int[] weight = ints.Rent(used + 1), hits = ints.Rent(count), asked = ints.Rent(count);
        weight[0] = 0;
        for (int i = 0; i < used; i++) weight[i + 1] = weight[i] + BitOperations.PopCount(Ink[probe[i]] & bands);

        Rows(count, (from, to) =>
        {
            ref byte frame = ref MemoryMarshal.GetArrayDataReference(Signature), other = ref MemoryMarshal.GetArrayDataReference(reference);
            for (int i = from; i < to; i++)
            {
                int place = low + i, a = 0, b = used, sum = 0;
                while (a < b && probe[a] + place < 0) a++;
                while (b > a && probe[b - 1] + place >= rows) b--;
                for (int k = a; k < b; k++)
                {
                    int y = probe[k];
                    sum += BitOperations.PopCount(Alike(ref Unsafe.Add(ref other, (y + place) * Bands), ref Unsafe.Add(ref frame, y * Bands)) & Ink[y] & bands);
                }
                (hits[i], asked[i]) = (sum, weight[b] - weight[a]);
            }
        });

        // Any two rows have some equal bands. What counts is how far a place stands out from the usual share.
        List<int> found = [];
        float[] scores = ArrayPool<float>.Shared.Rent(count);
        int shares = 0;
        for (int i = 0; i < count; i++) if (asked[i] > 0) scores[shares++] = (float)hits[i] / asked[i];
        if (shares > 0)
        {
            scores.AsSpan(0, shares).Sort();
            float usual = scores[shares / 2] + 0.04f;
            int least = Math.Max(4, weight[used] / 40);
            for (int i = 0; i < count; i++) scores[i] = hits[i] - usual * asked[i];
            Take(scores.AsSpan(0, count), 5, low, found);
            // A short overlap after a big jump has few rows, but all of them fit.
            for (int i = 0; i < count; i++) scores[i] = asked[i] >= least ? (float)hits[i] / asked[i] - usual : 0;
            Take(scores.AsSpan(0, count), 3, low, found);
        }
        ArrayPool<float>.Shared.Return(scores);
        foreach (var memory in (ReadOnlySpan<int[]>)[probe, weight, hits, asked]) ints.Return(memory);
        return found;
    }

    /// <summary>Adds the best places that are not beside one that was found before.</summary>
    static void Take(ReadOnlySpan<float> scores, int most, int low, List<int> found)
    {
        for (; most > 0; most--)
        {
            int best = -1;
            float top = 0;
            for (int i = 0; i < scores.Length; i++) if (scores[i] > top && !IsNear(found, low + i, 1)) (best, top) = (i, scores[i]);
            if (best < 0) return;
            found.Add(low + best);
        }
    }

    static bool IsNear(List<int> found, int place, int distance)
    {
        foreach (int f in found) if (Math.Abs(f - place) <= distance) return true;
        return false;
    }

    /// <summary>
    /// Shifts at which this frame fits best to the older one as a whole. Soft pictures and gradients have no edges to
    /// look for, but their brightness still tells the place.
    /// </summary>
    public List<int> SoftPlaces(ScrollFrame older, int top, int bottom, ulong bands)
    {
        int size = bottom - top, overlap = Math.Max(Math.Min(12, size), size / 6), low = overlap - size, count = 1 - low * 2, step = Math.Max(1, size / 160), used = BitOperations.PopCount(bands);
        if (size <= 0 || used == 0) return [];
        var mean = ArrayPool<float>.Shared.Rent(count);
        Rows(count, (from, to) =>
        {
            for (int i = from; i < to; i++)
            {
                int shift = low + i, rows = 0;
                long sum = 0;
                for (int y = Math.Max(top, top - shift), end = Math.Min(bottom, bottom - shift); y < end; y += step, rows++) sum += Difference(Bandwise(y), older.Bandwise(y + shift), bands);
                mean[i] = sum / (float)(rows * used);
            }
        });
        List<int> found = [];
        while (found.Count < 4)
        {
            int best = -1;
            for (int i = 0; i < count; i++) if (mean[i] < (best < 0 ? 6 : mean[best]) && !IsNear(found, low + i, 4)) best = i;
            if (best < 0) break;
            found.Add(low + best);
        }
        ArrayPool<float>.Shared.Return(mean);
        return found;
    }

    static uint Difference(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ulong bands)
    {
        ref byte p = ref MemoryMarshal.GetReference(a), q = ref MemoryMarshal.GetReference(b);
        var sum = Vector128<ushort>.Zero;
        var bits = Vector128.Create(0x8040201008040201ul).AsByte();
        for (nuint i = 0; i < Bands; i += 16, bands >>= 16)
        {
            // A mask of whole bytes for the bands that count.
            var mask = Vector128.Equals(Vector128.Create(Vector64.Create((byte)bands), Vector64.Create((byte)(bands >> 8))) & bits, bits);
            Vector128<byte> v = Vector128.LoadUnsafe(ref p, i), w = Vector128.LoadUnsafe(ref q, i), difference = Vector128.Max(v, w) - Vector128.Min(v, w) & mask;
            sum += Vector128.WidenLower(difference) + Vector128.WidenUpper(difference);
        }
        return Vector128.Sum(Vector128.WidenLower(sum) + Vector128.WidenUpper(sum));
    }
}
