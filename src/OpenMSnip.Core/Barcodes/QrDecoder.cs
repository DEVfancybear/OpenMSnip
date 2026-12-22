using System.Text;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

public sealed record QrCode(string Text, Rect Bounds);

/// <summary>Finds and reads QR codes in a picture, including rotated, skewed and inverted ones.</summary>
public static class QrDecoder
{
    readonly record struct Finder(float X, float Y, float Module, int Hits);

    public static List<QrCode> Decode(Bitmap image)
    {
        // Very small codes are enlarged, very large pictures are reduced.
        var gray = Gray(image);
        var result = Decode(gray, image.Width, image.Height, 1);
        if (result.Count > 0) return result;
        if (Math.Min(image.Width, image.Height) < 160)
            return Decode(Gray(image.Resize(image.Width * 3, image.Height * 3)), image.Width * 3, image.Height * 3, 1 / 3f);
        if (Math.Max(image.Width, image.Height) > 1400)
            return Decode(Gray(image.Resize(image.Width / 2, image.Height / 2)), image.Width / 2, image.Height / 2, 2);
        return result;
    }

    static byte[] Gray(Bitmap b)
    {
        var gray = new byte[b.Width * b.Height];
        Parallel.For(0, b.Height, y =>
        {
            var row = b.GetRow(y);
            for (int x = 0, i = 0; x < b.Width; x++, i += 4) gray[y * b.Width + x] = (byte)((row[i] + 2 * row[i + 1] + row[i + 2]) / 4);
        });
        return gray;
    }

    static List<QrCode> Decode(byte[] gray, int w, int h, float scale)
    {
        var found = new List<QrCode>();
        foreach (bool adaptive in (bool[])[true, false])
            foreach (bool inverted in (bool[])[false, true])
            {
                var dark = Binarize(gray, w, h, adaptive, inverted);
                foreach (var code in Search(dark, w, h))
                {
                    var b = code.Bounds;
                    var scaled = new Rect(b.X * scale, b.Y * scale, b.Width * scale, b.Height * scale);
                    if (!found.Any(f => f.Text == code.Text && !f.Bounds.Intersect(scaled).IsEmpty)) found.Add(new QrCode(code.Text, scaled));
                }
                if (found.Count > 0) return found;
            }
        return found;
    }

    /// <summary>Threshold per pixel from the mean of its surroundings, or one global threshold.</summary>
    static bool[] Binarize(byte[] gray, int w, int h, bool adaptive, bool inverted)
    {
        var dark = new bool[w * h];
        if (!adaptive)
        {
            var histogram = new long[256];
            foreach (byte g in gray) histogram[g]++;
            long total = gray.Length, sum = 0, sumB = 0, wB = 0;
            for (int i = 0; i < 256; i++) sum += i * histogram[i];
            double best = -1; int threshold = 128;
            for (int i = 0; i < 256; i++)
            {
                wB += histogram[i];
                if (wB == 0 || wB == total) continue;
                sumB += i * histogram[i];
                double mB = sumB / (double)wB, mF = (sum - sumB) / (double)(total - wB), between = (double)wB * (total - wB) * (mB - mF) * (mB - mF);
                if (between > best) (best, threshold) = (between, i);
            }
            for (int i = 0; i < gray.Length; i++) dark[i] = gray[i] <= threshold != inverted;
            return dark;
        }
        var integral = new long[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++)
        {
            long row = 0;
            for (int x = 0; x < w; x++) { row += gray[y * w + x]; integral[(y + 1) * (w + 1) + x + 1] = integral[y * (w + 1) + x + 1] + row; }
        }
        int r = Math.Clamp(Math.Min(w, h) / 10, 12, 60);
        Parallel.For(0, h, y =>
        {
            int y0 = Math.Max(0, y - r), y1 = Math.Min(h, y + r + 1);
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - r), x1 = Math.Min(w, x + r + 1);
                long sum = integral[y1 * (w + 1) + x1] - integral[y0 * (w + 1) + x1] - integral[y1 * (w + 1) + x0] + integral[y0 * (w + 1) + x0];
                int mean = (int)(sum / ((x1 - x0) * (y1 - y0)));
                dark[y * w + x] = inverted ? gray[y * w + x] > mean + 8 : gray[y * w + x] < mean - 8;
            }
        });
        return dark;
    }

    static List<QrCode> Search(bool[] dark, int w, int h)
    {
        var finders = Finders(dark, w, h);
        var result = new List<QrCode>();
        var used = new HashSet<int>();
        var triples = new List<(int A, int B, int C, float Error)>();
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
        foreach (var t in triples.OrderBy(t => t.Error).Take(60))
        {
            if (used.Contains(t.A) || used.Contains(t.B) || used.Contains(t.C)) continue;
            var (top, right, bottom) = (finders[t.A], finders[t.B], finders[t.C]);
            // Make "right" the clockwise neighbour, so that the code is not mirrored.
            if ((right.X - top.X) * (bottom.Y - top.Y) - (right.Y - top.Y) * (bottom.X - top.X) < 0) (right, bottom) = (bottom, right);
            if (Read(dark, w, h, top, right, bottom) is not { } code) continue;
            result.Add(code);
            used.UnionWith([t.A, t.B, t.C]);
        }
        return result;
    }

    static float Distance(Finder a, Finder b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // ---- finder patterns ----

    static List<Finder> Finders(bool[] dark, int w, int h)
    {
        var all = new List<Finder>();
        Span<int> runs = stackalloc int[5];
        for (int y = 0; y < h; y++)
        {
            runs.Clear();
            bool current = false;
            int filled = 0;
            for (int x = 0; x <= w; x++)
            {
                bool value = x < w && dark[y * w + x];
                if (x < w && value == current) { runs[4]++; continue; }
                // A finder ends when its last dark run ends.
                if (current && filled >= 5 && Ratio(runs, out float module))
                {
                    float cx = x - runs[4] - runs[3] - runs[2] / 2f;
                    if (CrossCheck(dark, w, h, cx, y, module) is { } f) Merge(all, f);
                }
                runs[1..].CopyTo(runs);
                runs[4] = 1;
                current = value;
                filled++;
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

    static Finder? CrossCheck(bool[] dark, int w, int h, float cx, int y, float module)
    {
        if (Through(dark, w, h, (int)cx, y, 0, 1, module) is not { } vertical) return null;
        float cy = vertical.Center;
        if (Through(dark, w, h, (int)cx, (int)cy, 1, 0, module) is not { } horizontal) return null;
        if (vertical.Module > horizontal.Module * 1.6f || horizontal.Module > vertical.Module * 1.6f) return null;
        return new Finder(horizontal.Center, cy, (vertical.Module + horizontal.Module) / 2, 1);
    }

    /// <summary>Measures the five runs through a point in one direction.</summary>
    static (float Center, float Module)? Through(bool[] dark, int w, int h, int x, int y, int dx, int dy, float module)
    {
        if (x < 0 || y < 0 || x >= w || y >= h || !dark[y * w + x]) return null;
        Span<int> runs = stackalloc int[5];
        int limit = (int)(module * 6) + 4;
        int Count(int px, int py, int sx, int sy, bool value)
        {
            int n = 0;
            while (px >= 0 && py >= 0 && px < w && py < h && dark[py * w + px] == value && n <= limit) { n++; px += sx; py += sy; }
            return n;
        }
        int back = Count(x, y, -dx, -dy, true), forward = Count(x + dx, y + dy, dx, dy, true);
        runs[2] = back + forward;
        runs[1] = Count(x - dx * back, y - dy * back, -dx, -dy, false);
        runs[0] = Count(x - dx * (back + runs[1]), y - dy * (back + runs[1]), -dx, -dy, true);
        runs[3] = Count(x + dx * (forward + 1), y + dy * (forward + 1), dx, dy, false);
        runs[4] = Count(x + dx * (forward + 1 + runs[3]), y + dy * (forward + 1 + runs[3]), dx, dy, true);
        if (!Ratio(runs, out float m)) return null;
        float start = (dx != 0 ? x : y) - back + 1;
        return (start + runs[2] / 2f, m);
    }

    static void Merge(List<Finder> all, Finder f)
    {
        for (int i = 0; i < all.Count; i++)
        {
            var a = all[i];
            if (MathF.Abs(a.X - f.X) > a.Module * 2 || MathF.Abs(a.Y - f.Y) > a.Module * 2) continue;
            int n = a.Hits;
            all[i] = new Finder((a.X * n + f.X) / (n + 1), (a.Y * n + f.Y) / (n + 1), (a.Module * n + f.Module) / (n + 1), n + 1);
            return;
        }
        all.Add(f);
    }

    // ---- sampling ----

    static QrCode? Read(bool[] dark, int w, int h, Finder top, Finder right, Finder bottom)
    {
        float module = (top.Module + right.Module + bottom.Module) / 3;
        float estimate = (Distance(top, right) + Distance(top, bottom)) / 2 / module + 7;
        int nearest = Math.Clamp((int)MathF.Round((estimate - 17) / 4), 1, 40);
        foreach (int version in Enumerable.Range(1, 40).OrderBy(v => Math.Abs(v - nearest)).Take(5))
        {
            int n = QrTables.Size(version);
            float mx = right.X + bottom.X - top.X, my = right.Y + bottom.Y - top.Y;
            var tries = new List<(float X, float Y, float At)>();
            if (version >= 2)
            {
                // The alignment pattern is 3 modules inside the corner that has no finder.
                float k = 1 - 3f / (n - 7), ax = top.X + k * (mx - top.X), ay = top.Y + k * (my - top.Y);
                foreach (var p in Alignment(dark, w, h, ax, ay, module)) tries.Add((p.X, p.Y, n - 6.5f));
            }
            tries.Add((mx, my, n - 3.5f));
            foreach (var (x, y, at) in tries)
            {
                var map = Homography.Create([(3.5f, 3.5f), (n - 3.5f, 3.5f), (at, at), (3.5f, n - 3.5f)], [(top.X, top.Y), (right.X, right.Y), (x, y), (bottom.X, bottom.Y)]);
                if (map is null) continue;
                var modules = new bool[n, n];
                bool inside = true;
                for (int j = 0; j < n && inside; j++)
                    for (int i = 0; i < n; i++)
                    {
                        var (px, py) = map.Value.Map(i + 0.5f, j + 0.5f);
                        int ix = (int)px, iy = (int)py;
                        if (ix < -1 || iy < -1 || ix > w || iy > h) { inside = false; break; }
                        modules[i, j] = dark[Math.Clamp(iy, 0, h - 1) * w + Math.Clamp(ix, 0, w - 1)];
                    }
                if (!inside || QrMatrix.Decode(modules) is not { } text) continue;
                (float X, float Y)[] corners = [map.Value.Map(0, 0), map.Value.Map(n, 0), map.Value.Map(n, n), map.Value.Map(0, n)];
                float x0 = corners.Min(c => c.X), y0 = corners.Min(c => c.Y);
                return new QrCode(text, new Rect(x0, y0, corners.Max(c => c.X) - x0, corners.Max(c => c.Y) - y0));
            }
        }
        return null;
    }

    static IEnumerable<(float X, float Y)> Alignment(bool[] dark, int w, int h, float ax, float ay, float module)
    {
        var hits = new List<(float X, float Y, float Score)>();
        int radius = (int)(module * 6);
        for (int y = Math.Max(0, (int)ay - radius); y < Math.Min(h, (int)ay + radius); y++)
            for (int x = Math.Max(0, (int)ax - radius); x < Math.Min(w, (int)ax + radius); x++)
            {
                if (!dark[y * w + x]) continue;
                // Dark centre, light ring, dark ring.
                int score = 0, total = 0;
                for (int j = -2; j <= 2; j++)
                    for (int i = -2; i <= 2; i++)
                    {
                        int px = (int)(x + 0.5f + i * module), py = (int)(y + 0.5f + j * module);
                        if (px < 0 || py < 0 || px >= w || py >= h) continue;
                        total++;
                        bool expected = Math.Max(Math.Abs(i), Math.Abs(j)) != 1;
                        if (dark[py * w + px] == expected) score++;
                    }
                if (total == 25 && score >= 21) hits.Add((x + 0.5f, y + 0.5f, score));
            }
        if (hits.Count == 0) yield break;
        float best = hits.Max(x => x.Score);
        var top = hits.Where(x => x.Score >= best).ToList();
        // Average the cluster around the hit nearest to the prediction.
        var seed = top.MinBy(p => (p.X - ax) * (p.X - ax) + (p.Y - ay) * (p.Y - ay));
        var cluster = top.Where(p => MathF.Abs(p.X - seed.X) < module * 1.2f && MathF.Abs(p.Y - seed.Y) < module * 1.2f).ToList();
        yield return (cluster.Average(p => p.X), cluster.Average(p => p.Y));
    }

    readonly record struct Homography(double A, double B, double C, double D, double E, double F, double G, double H)
    {
        public (float X, float Y) Map(float x, float y)
        {
            double k = G * x + H * y + 1;
            return ((float)((A * x + B * y + C) / k), (float)((D * x + E * y + F) / k));
        }

        /// <summary>Solves the eight unknowns with Gaussian elimination.</summary>
        public static Homography? Create((float X, float Y)[] from, (float X, float Y)[] to)
        {
            var m = new double[8, 9];
            for (int i = 0; i < 4; i++)
            {
                var (x, y) = from[i]; var (u, v) = to[i];
                double[] r0 = [x, y, 1, 0, 0, 0, -u * x, -u * y, u], r1 = [0, 0, 0, x, y, 1, -v * x, -v * y, v];
                for (int j = 0; j < 9; j++) { m[i * 2, j] = r0[j]; m[i * 2 + 1, j] = r1[j]; }
            }
            for (int c = 0; c < 8; c++)
            {
                int pivot = c;
                for (int r = c + 1; r < 8; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c])) pivot = r;
                if (Math.Abs(m[pivot, c]) < 1e-9) return null;
                for (int j = 0; j < 9; j++) (m[c, j], m[pivot, j]) = (m[pivot, j], m[c, j]);
                for (int r = 0; r < 8; r++)
                {
                    if (r == c) continue;
                    double k = m[r, c] / m[c, c];
                    for (int j = c; j < 9; j++) m[r, j] -= k * m[c, j];
                }
            }
            var s = new double[8];
            for (int i = 0; i < 8; i++) s[i] = m[i, 8] / m[i, i];
            return new Homography(s[0], s[1], s[2], s[3], s[4], s[5], s[6], s[7]);
        }
    }
}

/// <summary>Reads the text out of a sampled module grid, indexed [x, y].</summary>
public static class QrMatrix
{
    public static string? Decode(bool[,] m)
    {
        int n = m.GetLength(0), version = (n - 17) / 4;
        if (n < 21 || n > 177 || n % 4 != 1) return null;
        int a = 0, b = 0;
        for (int i = 0; i <= 5; i++) a |= Bit(m[8, i], i);
        a |= Bit(m[8, 7], 6) | Bit(m[8, 8], 7) | Bit(m[7, 8], 8);
        for (int i = 9; i < 15; i++) a |= Bit(m[14 - i, 8], i);
        for (int i = 0; i < 8; i++) b |= Bit(m[n - 1 - i, 8], i);
        for (int i = 8; i < 15; i++) b |= Bit(m[8, n - 15 + i], i);
        var (format, distance) = Enumerable.Range(0, 32).Select(d => (Data: d, Distance: Math.Min(int.PopCount(QrTables.FormatWord(d) ^ a), int.PopCount(QrTables.FormatWord(d) ^ b)))).MinBy(x => x.Distance);
        if (distance > 3) return null;
        int level = QrTables.LevelFromBits(format >> 3), mask = format & 7;

        int total = QrTables.TotalCodewords(version), bit = 0;
        var raw = new byte[total];
        foreach (var (x, y) in QrTables.DataPath(version))
        {
            if (bit >= total * 8) break;
            if (m[x, y] != QrTables.Mask(mask, x, y)) raw[bit >> 3] |= (byte)(0x80 >> (bit & 7));
            bit++;
        }

        int ec = QrTables.EcLength(version, level), blocks = QrTables.Blocks(version, level), shortBlocks = blocks - total % blocks, length = total / blocks;
        var parts = new byte[blocks][];
        for (int i = 0; i < blocks; i++) parts[i] = new byte[i < shortBlocks ? length : length + 1];
        int k = 0;
        for (int i = 0; i < length + 1 - ec; i++) for (int j = 0; j < blocks; j++) if (i < parts[j].Length - ec) parts[j][i] = raw[k++];
        for (int i = 0; i < ec; i++) for (int j = 0; j < blocks; j++) parts[j][parts[j].Length - ec + i] = raw[k++];
        var data = new List<byte>();
        foreach (var part in parts)
        {
            if (!ReedSolomon.Correct(part, ec)) return null;
            data.AddRange(part.AsSpan(0, part.Length - ec));
        }
        return Text([.. data], version);
    }

    static int Bit(bool value, int position) => value ? 1 << position : 0;

    static string? Text(byte[] data, int version)
    {
        int at = 0, end = data.Length * 8;
        int Take(int count)
        {
            int v = 0;
            for (int i = 0; i < count; i++, at++) v = (v << 1) | (at < end ? (data[at >> 3] >> (7 - (at & 7))) & 1 : 0);
            return v;
        }
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";
        int size = version < 10 ? 0 : version < 27 ? 1 : 2;
        var bytes = new List<byte>();
        var text = new StringBuilder();
        Encoding? encoding = null;
        void Flush()
        {
            if (bytes.Count == 0) return;
            text.Append((encoding ?? Guess([.. bytes])).GetString([.. bytes]));
            bytes.Clear();
        }
        while (at + 4 <= end)
        {
            int mode = Take(4);
            if (mode == 0) break;
            switch (mode)
            {
                case 1:
                    Flush();
                    int digits = Take(10 + size * 2);
                    if (digits > 7089) return null;
                    for (; digits >= 3; digits -= 3) text.Append(Take(10).ToString("000"));
                    if (digits == 2) text.Append(Take(7).ToString("00")); else if (digits == 1) text.Append(Take(4));
                    break;
                case 2:
                    Flush();
                    int count = Take(size == 0 ? 9 : size == 1 ? 11 : 13);
                    for (; count >= 2; count -= 2) { int v = Take(11); if (v >= 45 * 45) return null; text.Append(alphabet[v / 45]).Append(alphabet[v % 45]); }
                    if (count == 1) { int v = Take(6); if (v >= 45) return null; text.Append(alphabet[v]); }
                    break;
                case 4:
                    int length = Take(size == 0 ? 8 : 16);
                    if (at + length * 8 > end) return null;
                    for (; length > 0; length--) bytes.Add((byte)Take(8));
                    break;
                case 8:
                    Flush();
                    int kanji = Take(size == 0 ? 8 : size == 1 ? 10 : 12);
                    var sjis = new List<byte>();
                    for (; kanji > 0; kanji--) { int v = Take(13); int c = (v / 0xC0 << 8) + v % 0xC0; c += c < 0x1F00 ? 0x8140 : 0xC140; sjis.Add((byte)(c >> 8)); sjis.Add((byte)c); }
                    text.Append(CodePage(932).GetString([.. sjis]));
                    break;
                case 7:
                    Flush();
                    int eci = Take(8);
                    if ((eci & 0x80) != 0) eci = (eci & 0xC0) == 0x80 ? (eci & 0x3F) << 8 | Take(8) : (eci & 0x1F) << 16 | Take(16);
                    encoding = eci switch { 26 => Encoding.UTF8, 20 => CodePage(932), 29 => CodePage(936), 28 => CodePage(950), 3 or 1 => Encoding.Latin1, _ => null };
                    break;
                case 3: Take(16); break;
                case 5: break;
                case 9: Take(8); break;
                default: return null;
            }
        }
        Flush();
        return text.Length == 0 ? null : text.ToString();
    }

    static Encoding CodePage(int id)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(id);
    }

    static Encoding Guess(byte[] bytes)
    {
        try { _ = new UTF8Encoding(false, true).GetString(bytes); return Encoding.UTF8; }
        catch (DecoderFallbackException) { return CodePage(936); }
    }
}
