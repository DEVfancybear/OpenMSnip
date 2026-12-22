using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>
/// Finds cards, buttons and panels around a point from the pixels alone, for programs that draw their own surface and tell
/// Windows nothing about it. Rays from the point collect edges, and a rectangle counts when all four sides hold up.
/// </summary>
public static class VisualDetector
{
    const int Edge = 20, Along = 18, Split = 24, MaxEdges = 20;

    /// <summary>Rectangles around the point inside the limits, from the smallest to the largest. The limits themselves are not among them.</summary>
    public static List<PixelRect> Find(Bitmap image, int x, int y, PixelRect limits, float scale, CancellationToken cancel = default)
    {
        int left = Math.Max(0, limits.X), top = Math.Max(0, limits.Y), right = Math.Min(image.Width, limits.X + limits.Width), bottom = Math.Min(image.Height, limits.Y + limits.Height);
        // Near the rim the user means the window.
        int rim = (int)(10 * scale);
        if (x < left + rim || y < top + rim || x >= right - rim || y >= bottom - rim) return [];
        return new Search(image, scale, left, top, right, bottom, cancel).Run(x, y);
    }

    readonly struct Search(Bitmap image, float scale, int left, int top, int right, int bottom, CancellationToken cancel)
    {
        readonly int _sharp = Math.Max(1, (int)MathF.Round(scale)), _wide = Math.Max(2, (int)(1.5f * scale)), _gap = Math.Max(6, (int)(7 * scale));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        uint Pixel(int x, int y) => Unsafe.Add(ref Unsafe.As<byte, uint>(ref MemoryMarshal.GetReference(image.GetRow(Math.Clamp(y, top, bottom - 1)))), Math.Clamp(x, left, right - 1));

        /// <summary>Sum of the differences of the three color channels.</summary>
        static int Difference(uint a, uint b) => Math.Abs((int)(a & 255) - (int)(b & 255)) + Math.Abs((int)(a >> 8 & 255) - (int)(b >> 8 & 255)) + Math.Abs((int)(a >> 16 & 255) - (int)(b >> 16 & 255));

        /// <summary>The two pixels beside an edge that runs through <paramref name="at"/>; a line one pixel wide counts from either side.</summary>
        (uint Before, uint After) Sides(bool vertical, int at, int along, int reach) => vertical ? (Pixel(at - reach, along), Pixel(at + reach - 1, along)) : (Pixel(along, at - reach), Pixel(along, at + reach - 1));

        int Strength(bool vertical, int at, int along)
        {
            var (a, b) = Sides(vertical, at, along, _sharp);
            var (c, d) = Sides(vertical, at, along, _wide);
            return Math.Max(Difference(a, b), Difference(c, d));
        }

        /// <summary>Letters have edges too, but those do not go on above and below.</summary>
        bool GoesOn(bool vertical, int at, int along, bool shortSide)
        {
            ReadOnlySpan<int> offsets = (vertical, shortSide) switch { (true, false) => [-16, -8, 8, 16], (true, true) => [-7, -3, 3, 7], (false, false) => [-18, -9, 9, 18], (false, true) => [-8, -4, 4, 8] };
            int hits = 0;
            foreach (int offset in offsets) if (Strength(vertical, at, along + (int)(offset * scale)) >= Along) hits++;
            return hits >= 3;
        }

        /// <summary>Edges from the point to one side, the nearest first, and the limit as the last one.</summary>
        List<int> Ray(bool vertical, int from, int along, int step)
        {
            int end = vertical ? step < 0 ? left : right : step < 0 ? top : bottom;
            var edges = new List<int>(MaxEdges + 1);
            for (int at = from; at != end && edges.Count < MaxEdges; at += step)
            {
                if (Strength(vertical, at, along) < Edge || edges.Count > 0 && Math.Abs(edges[^1] - at) < _gap) continue;
                int best = Settle(vertical, at, along, step, end);
                if (GoesOn(vertical, best, along, false) || edges.Count < 12 && GoesOn(vertical, best, along, true)) edges.Add(best);
            }
            if (edges.Count == 0 || edges[^1] != end) edges.Add(end);
            return edges;
        }

        /// <summary>The first hit is still a little beside the edge. The outermost sharp step counts, so that a thin border belongs to the element.</summary>
        int Settle(bool vertical, int at, int along, int step, int end)
        {
            int best = at, most = 0, sharpest = 0;
            for (int i = 0; i <= _wide + 1 && at + i * step != end; i++)
            {
                int here = at + i * step, strength = Strength(vertical, here, along);
                var (before, after) = Sides(vertical, here, along, 1);
                int sharp = Difference(before, after);
                if (sharp >= Edge && sharp * 3 >= sharpest) (best, sharpest) = (here, Math.Max(sharp, sharpest));
                else if (sharpest == 0 && strength > most) (best, most) = (here, strength);
            }
            return best;
        }

        /// <summary>Whether an edge runs along the whole side. Round corners are left out in a second try.</summary>
        bool Holds(bool vertical, int at, int from, int to)
        {
            if (at == (vertical ? left : top) || at == (vertical ? right : bottom)) return true;
            int span = to - from;
            bool full = from == (vertical ? top : left) && to == (vertical ? bottom : right);
            return Holds(vertical, at, from, to, (int)MathF.Min(5 * scale, span / 8f), full) || Holds(vertical, at, from, to, (int)MathF.Min(22 * scale, span / 4f), full);
        }

        bool Holds(bool vertical, int at, int from, int to, int inset, bool full)
        {
            int length = to - from - 2 * inset, samples = Math.Clamp((int)(length / (6 * scale)), 14, 28), allowed = Math.Max(1, samples / 14);
            int misses = 0, inRow = 0, brighter = 0, darker = 0, evenBefore = 0, evenAfter = 0;
            uint lastBefore = 0, lastAfter = 0;
            for (int i = 0; i < samples; i++)
            {
                int along = from + inset + (int)((i + 0.5f) * length / samples);
                if (Strength(vertical, at, along) < (full ? Split : Along))
                {
                    if (++misses > allowed || ++inRow > 1) return false;
                    continue;
                }
                inRow = 0;
                var (before, after) = Sides(vertical, at, along, _wide);
                int step = Brightness(after) - Brightness(before);
                if (step > 0) brighter++; else if (step < 0) darker++;
                if (Difference(before, lastBefore) < 24) evenBefore++;
                if (Difference(after, lastAfter) < 24) evenAfter++;
                (lastBefore, lastAfter) = (before, after);
            }
            // The edge of an element is a step in one direction, or one of its sides is even. A row of letters is neither.
            return Math.Max(brighter, darker) >= 0.7f * samples || Math.Max(evenBefore, evenAfter) >= 0.72f * samples;
        }

        static int Brightness(uint p) => (int)(p & 255) + (int)(p >> 8 & 255) + (int)(p >> 16 & 255);

        bool Plausible(int l, int t, int r, int b)
        {
            float w = (r - l) / scale, h = (b - t) / scale;
            if (w < 24 || h < 18 || w > 24 * h || h > 16 * w || w > 18 * h && h < 28 || h > 14 * w && w < 44) return false;
            bool wide = l == left && r == right, tall = t == top && b == bottom;
            // Title and status bars are parts of the window that nobody wants alone.
            return !(wide && tall) && !(wide && h <= 72 && (t == top || b == bottom));
        }

        public List<PixelRect> Run(int x, int y)
        {
            List<int> lefts = Ray(true, x, y, -1), rights = Ray(true, x + 1, y, 1), tops = Ray(false, y, x, -1), bottoms = Ray(false, y + 1, x, 1);
            var (found, self) = (new List<PixelRect>(), this);
            // A horizontal side is checked once for each pair of vertical ones, not once for each rectangle.
            var known = new Dictionary<(int At, int From, int To), bool>();
            foreach (int t in tops)
                foreach (int b in bottoms)
                {
                    if (cancel.IsCancellationRequested) return [];
                    if (b - t < 18 * scale) continue;
                    foreach (int l in lefts)
                    {
                        if (!Holds(true, l, t, b)) continue;
                        foreach (int r in rights)
                            if (Plausible(l, t, r, b) && Level(t, l, r) && Level(b, l, r) && Holds(true, r, t, b)) found.Add(new PixelRect(l, t, r - l, b - t));
                    }
                }
            return Distinct(found);

            bool Level(int at, int from, int to)
            {
                ref bool holds = ref CollectionsMarshal.GetValueRefOrAddDefault(known, (at, from, to), out bool exists);
                return exists ? holds : holds = self.Holds(false, at, from, to);
            }
        }

        /// <summary>A border has an inner and an outer edge; the wheel should not stop at both.</summary>
        List<PixelRect> Distinct(List<PixelRect> found)
        {
            float near = 5 * scale;
            var kept = new List<PixelRect>();
            foreach (var r in found.OrderBy(r => (long)r.Width * r.Height))
            {
                bool repeated = false;
                foreach (var k in kept)
                {
                    long both = (long)Math.Max(0, Math.Min(k.X + k.Width, r.X + r.Width) - Math.Max(k.X, r.X)) * Math.Max(0, Math.Min(k.Y + k.Height, r.Y + r.Height) - Math.Max(k.Y, r.Y));
                    repeated = both > 0.86 * ((long)k.Width * k.Height + (long)r.Width * r.Height - both)
                        || Math.Abs(k.X - r.X) < near && Math.Abs(k.Y - r.Y) < near && Math.Abs(k.X + k.Width - r.X - r.Width) < near && Math.Abs(k.Y + k.Height - r.Y - r.Height) < near;
                    if (repeated) break;
                }
                if (!repeated) kept.Add(r);
            }
            return kept;
        }
    }
}
