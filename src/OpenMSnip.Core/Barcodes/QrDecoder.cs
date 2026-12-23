using System.Buffers;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

public sealed record QrCode(string Text, Rect Bounds);

/// <summary>Finds and reads QR codes in a picture, including rotated, skewed and inverted ones.</summary>
public static class QrDecoder
{
    readonly record struct Finder(float X, float Y, float Module, int Hits);

    /// <summary>A picture in which the pixels of one tone count as dark.</summary>
    readonly ref struct Ink
    {
        readonly ReadOnlySpan<byte> _tones;
        public readonly byte Tone;
        public readonly int Width, Height;

        public Ink(ReadOnlySpan<byte> tones, int width, byte tone)
        {
            _tones = tones;
            (Width, Height, Tone) = (width, tones.Length / width, tone);
        }

        public bool this[int x, int y] => _tones[y * Width + x] == Tone;
        public ReadOnlySpan<byte> Row(int y) => _tones.Slice(y * Width, Width);
    }

    public static List<QrCode> Decode(Bitmap image)
    {
        using var picture = new GrayPicture(image);
        return Decode(image, picture);
    }

    /// <summary>For callers that need the brightness of the picture for other codes too.</summary>
    internal static List<QrCode> Decode(Bitmap image, GrayPicture picture)
    {
        var found = Decode(picture, 1);
        if (found.Count > 0) return found;
        // Very small codes are enlarged, very large pictures are reduced.
        if (Math.Min(image.Width, image.Height) < 160)
        {
            using var large = image.Resize(image.Width * 3, image.Height * 3);
            using var enlarged = new GrayPicture(large);
            return Decode(enlarged, 1 / 3f);
        }
        if (Math.Max(image.Width, image.Height) <= 1400) return found;
        using var half = picture.Half();
        return Decode(half, 2);
    }

    internal static List<QrCode> Decode(GrayPicture picture, float scale)
    {
        List<QrCode> found = [];
        for (int pass = 0; pass < 4 && found.Count == 0; pass++)
        {
            // First compared with the surroundings, then with one level for the whole picture; dark codes before light ones.
            Ink ink = new(pass < 2 ? picture.Tones : picture.PlainTones, picture.Width, pass % 2 == 0 ? GrayPicture.Dark : GrayPicture.Light);
            foreach (var code in Search(ink))
            {
                var b = code.Bounds;
                Rect scaled = new(b.X * scale, b.Y * scale, b.Width * scale, b.Height * scale);
                if (!found.Exists(f => f.Text == code.Text && !f.Bounds.Intersect(scaled).IsEmpty)) found.Add(new QrCode(code.Text, scaled));
            }
        }
        return found;
    }

    static List<QrCode> Search(Ink ink)
    {
        var finders = Finders(ink);
        List<QrCode> result = [];
        List<(int A, int B, int C, float Error)> triples = [];
        for (int a = 0; a < finders.Count; a++)
            for (int b = 0; b < finders.Count; b++)
                for (int c = b + 1; c < finders.Count; c++)
                {
                    if (a == b || a == c) continue;
                    var (p, q, r) = (finders[a], finders[b], finders[c]);
                    float m = (p.Module + q.Module + r.Module) / 3;
                    if (MathF.Max(p.Module, MathF.Max(q.Module, r.Module)) > 1.5f * MathF.Min(p.Module, MathF.Min(q.Module, r.Module))) continue;
                    float ab = Distance(p, q), ac = Distance(p, r), bc = Distance(q, r);
                    if (ab < m * 12 || ac < m * 12 || ab > m * 190) continue;
                    float error = MathF.Abs(ab - ac) / MathF.Max(ab, ac) + MathF.Abs(bc * bc - ab * ab - ac * ac) / (bc * bc);
                    if (error < 0.45f) triples.Add((a, b, c, error));
                }
        if (triples.Count == 0) return result;
        var modules = ArrayPool<bool>.Shared.Rent(QrTables.Size(40) * QrTables.Size(40));
        // One bit for every finder that belongs to a code. There are at most 24.
        int used = 0;
        foreach (var t in triples.OrderBy(t => t.Error).Take(60))
        {
            int three = 1 << t.A | 1 << t.B | 1 << t.C;
            if ((used & three) != 0) continue;
            var (top, right, bottom) = (finders[t.A], finders[t.B], finders[t.C]);
            // Make "right" the clockwise neighbour, so that the code is not mirrored.
            if ((right.X - top.X) * (bottom.Y - top.Y) - (right.Y - top.Y) * (bottom.X - top.X) < 0) (right, bottom) = (bottom, right);
            if (Read(ink, top, right, bottom, modules) is not { } code) continue;
            result.Add(code);
            used |= three;
        }
        ArrayPool<bool>.Shared.Return(modules);
        return result;
    }

    static float Distance(Finder a, Finder b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // ---- finder patterns ----

    static List<Finder> Finders(Ink ink)
    {
        List<Finder> all = [];
        // The newest finder in every column, so that a picture full of small spots is not compared with all finders before.
        var newest = new int[ink.Width];
        Array.Fill(newest, -1);
        Span<int> runs = stackalloc int[5];
        for (int y = 0; y < ink.Height; y++)
        {
            var row = ink.Row(y);
            int x = 0;
            for (int darks = 1; ; darks++)
            {
                int light = row[x..].IndexOf(ink.Tone);
                if (light < 0) break;
                x += light;
                int dark = row[x..].IndexOfAnyExcept(ink.Tone);
                if (dark < 0) dark = row.Length - x;
                x += dark;
                runs[2..].CopyTo(runs);
                (runs[3], runs[4]) = (light, dark);
                // A finder ends when its last dark run ends.
                if (darks >= 3 && Ratio(runs, out float module) && CrossCheck(ink, x - runs[4] - runs[3] - runs[2] / 2f, y, module) is { } f) Merge(all, newest, f);
            }
        }
        return [.. all.Where(f => f.Hits >= 2).OrderByDescending(f => f.Hits).Take(24)];
    }

    static bool Ratio(ReadOnlySpan<int> r, out float module)
    {
        int total = r[0] + r[1] + r[2] + r[3] + r[4];
        module = total / 7f;
        if (total < 7) return false;
        float limit = module * 0.55f + 0.5f;
        return MathF.Abs(r[0] - module) < limit && MathF.Abs(r[1] - module) < limit && MathF.Abs(r[2] - 3 * module) < 3 * limit && MathF.Abs(r[3] - module) < limit && MathF.Abs(r[4] - module) < limit;
    }

    static Finder? CrossCheck(Ink ink, float cx, int y, float module)
    {
        if (Through(ink, (int)cx, y, 0, 1, module) is not { } vertical) return null;
        float cy = vertical.Center;
        if (Through(ink, (int)cx, (int)cy, 1, 0, module) is not { } horizontal) return null;
        if (vertical.Module > horizontal.Module * 1.6f || horizontal.Module > vertical.Module * 1.6f) return null;
        return new Finder(horizontal.Center, cy, (vertical.Module + horizontal.Module) / 2, 1);
    }

    /// <summary>Measures the five runs through a point in one direction.</summary>
    static (float Center, float Module)? Through(Ink ink, int x, int y, int dx, int dy, float module)
    {
        if (x < 0 || y < 0 || x >= ink.Width || y >= ink.Height || !ink[x, y]) return null;
        Span<int> runs = stackalloc int[5];
        int limit = (int)(module * 6) + 4;
        int back = Count(ink, x, y, -dx, -dy, true, limit), forward = Count(ink, x + dx, y + dy, dx, dy, true, limit);
        runs[2] = back + forward;
        runs[1] = Count(ink, x - dx * back, y - dy * back, -dx, -dy, false, limit);
        runs[0] = Count(ink, x - dx * (back + runs[1]), y - dy * (back + runs[1]), -dx, -dy, true, limit);
        runs[3] = Count(ink, x + dx * (forward + 1), y + dy * (forward + 1), dx, dy, false, limit);
        runs[4] = Count(ink, x + dx * (forward + 1 + runs[3]), y + dy * (forward + 1 + runs[3]), dx, dy, true, limit);
        if (!Ratio(runs, out float m)) return null;
        float start = (dx != 0 ? x : y) - back + 1;
        return (start + runs[2] / 2f, m);

        static int Count(Ink ink, int x, int y, int dx, int dy, bool dark, int limit)
        {
            int n = 0;
            while (x >= 0 && y >= 0 && x < ink.Width && y < ink.Height && ink[x, y] == dark && n <= limit) (n, x, y) = (n + 1, x + dx, y + dy);
            return n;
        }
    }

    static void Merge(List<Finder> all, Span<int> newest, Finder f)
    {
        float near = f.Module * 2;
        int column = Math.Clamp((int)f.X, 0, newest.Length - 1);
        foreach (int i in newest[Math.Max(0, (int)(f.X - near))..Math.Min(newest.Length, (int)(f.X + near) + 1)])
        {
            if (i < 0 || all[i] is var a && (MathF.Abs(a.X - f.X) > a.Module * 2 || MathF.Abs(a.Y - f.Y) > a.Module * 2)) continue;
            int n = a.Hits;
            all[i] = new Finder((a.X * n + f.X) / (n + 1), (a.Y * n + f.Y) / (n + 1), (a.Module * n + f.Module) / (n + 1), n + 1);
            newest[column] = i;
            return;
        }
        newest[column] = all.Count;
        all.Add(f);
    }

    // ---- sampling ----

    static QrCode? Read(Ink ink, Finder top, Finder right, Finder bottom, bool[] buffer)
    {
        float module = (top.Module + right.Module + bottom.Module) / 3;
        float estimate = (Distance(top, right) + Distance(top, bottom)) / 2 / module + 7;
        int nearest = Math.Clamp((int)MathF.Round((estimate - 17) / 4), 1, 40);
        // The five nearest versions: 0, -1, +1, -2, +2 and so on.
        for (int step = 0, tried = 0; tried < 5; step++)
        {
            int version = nearest + (step % 2 == 0 ? step / 2 : -(step + 1) / 2);
            if (version is < 1 or > 40) continue;
            tried++;
            int n = QrTables.Size(version);
            float mx = right.X + bottom.X - top.X, my = right.Y + bottom.Y - top.Y;
            // The alignment pattern is 3 modules inside the corner that has no finder.
            float k = 1 - 3f / (n - 7);
            if (version >= 2 && Alignment(ink, top.X + k * (mx - top.X), top.Y + k * (my - top.Y), module) is var (ax, ay) && Read(ink, top, right, bottom, ax, ay, n - 6.5f, n, buffer) is { } aligned) return aligned;
            if (Read(ink, top, right, bottom, mx, my, n - 3.5f, n, buffer) is { } code) return code;
        }
        return null;
    }

    /// <summary>Reads a code of n modules when the module (at, at) lies at (x, y).</summary>
    static QrCode? Read(Ink ink, Finder top, Finder right, Finder bottom, float x, float y, float at, int n, bool[] buffer)
    {
        if (Homography.Create([(3.5f, 3.5f), (n - 3.5f, 3.5f), (at, at), (3.5f, n - 3.5f)], [(top.X, top.Y), (right.X, right.Y), (x, y), (bottom.X, bottom.Y)]) is not { } map) return null;
        var modules = buffer.AsSpan(0, n * n);
        for (int j = 0; j < n; j++)
        {
            var row = modules.Slice(j * n, n);
            for (int i = 0; i < row.Length; i++)
            {
                var (px, py) = map.Map(i + 0.5f, j + 0.5f);
                int ix = (int)px, iy = (int)py;
                if (ix < -1 || iy < -1 || ix > ink.Width || iy > ink.Height) return null;
                row[i] = ink[Math.Clamp(ix, 0, ink.Width - 1), Math.Clamp(iy, 0, ink.Height - 1)];
            }
        }
        if (QrMatrix.Decode(modules, n) is not { } text) return null;
        (float X, float Y)[] corners = [map.Map(0, 0), map.Map(n, 0), map.Map(n, n), map.Map(0, n)];
        float x0 = corners.Min(c => c.X), y0 = corners.Min(c => c.Y);
        return new QrCode(text, new Rect(x0, y0, corners.Max(c => c.X) - x0, corners.Max(c => c.Y) - y0));
    }

    /// <summary>The middle of the small square near a place: a dark center, a light ring and a dark ring.</summary>
    static (float X, float Y)? Alignment(Ink ink, float ax, float ay, float module)
    {
        List<(float X, float Y)> hits = [];
        int radius = (int)(module * 6), best = 21;
        for (int y = Math.Max(0, (int)ay - radius); y < Math.Min(ink.Height, (int)ay + radius); y++)
        {
            places: for (int x = Math.Max(0, (int)ax - radius); x < Math.Min(ink.Width, (int)ax + radius); x++)
            {
                if (!ink[x, y]) continue;
                int score = 25;
                for (int j = -2; j <= 2; j++)
                    for (int i = -2; i <= 2; i++)
                    {
                        int px = (int)(x + 0.5f + i * module), py = (int)(y + 0.5f + j * module);
                        if (px < 0 || py < 0 || px >= ink.Width || py >= ink.Height) continue places;
                        if (ink[px, py] == (Math.Max(Math.Abs(i), Math.Abs(j)) == 1) && --score < best) continue places;
                    }
                // Only the best places count.
                if (score > best) hits.Clear();
                best = score;
                hits.Add((x + 0.5f, y + 0.5f));
            }
        }
        if (hits.Count == 0) return null;
        // Average the cluster around the hit nearest to the prediction.
        var seed = hits.MinBy(p => (p.X - ax) * (p.X - ax) + (p.Y - ay) * (p.Y - ay));
        hits.RemoveAll(p => MathF.Abs(p.X - seed.X) >= module * 1.2f || MathF.Abs(p.Y - seed.Y) >= module * 1.2f);
        return (hits.Average(p => p.X), hits.Average(p => p.Y));
    }

    readonly record struct Homography(double A, double B, double C, double D, double E, double F, double G, double H)
    {
        public (float X, float Y) Map(float x, float y)
        {
            double k = G * x + H * y + 1;
            return ((float)((A * x + B * y + C) / k), (float)((D * x + E * y + F) / k));
        }

        /// <summary>Solves the eight unknowns with Gaussian elimination.</summary>
        public static Homography? Create(ReadOnlySpan<(float X, float Y)> from, ReadOnlySpan<(float X, float Y)> to)
        {
            const int width = 9;
            Span<double> m = stackalloc double[8 * width];
            for (int i = 0; i < 4; i++)
            {
                var (x, y) = from[i]; var (u, v) = to[i];
                ((ReadOnlySpan<double>)[x, y, 1, 0, 0, 0, -u * x, -u * y, u]).CopyTo(m[(i * 2 * width)..]);
                ((ReadOnlySpan<double>)[0, 0, 0, x, y, 1, -v * x, -v * y, v]).CopyTo(m[((i * 2 + 1) * width)..]);
            }
            for (int c = 0; c < 8; c++)
            {
                int pivot = c;
                for (int r = c + 1; r < 8; r++) if (Math.Abs(m[r * width + c]) > Math.Abs(m[pivot * width + c])) pivot = r;
                if (Math.Abs(m[pivot * width + c]) < 1e-9) return null;
                for (int j = 0; j < width; j++) (m[c * width + j], m[pivot * width + j]) = (m[pivot * width + j], m[c * width + j]);
                for (int r = 0; r < 8; r++)
                {
                    if (r == c) continue;
                    double k = m[r * width + c] / m[c * width + c];
                    for (int j = c; j < width; j++) m[r * width + j] -= k * m[c * width + j];
                }
            }
            for (int i = 0; i < 8; i++) m[i] = m[i * width + 8] / m[i * width + i];
            return new Homography(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7]);
        }
    }
}
