using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>A connected piece of ink in a picture and the corners of the outline without dents around it.</summary>
sealed record InkShape(List<Point> Outline, bool Inverted)
{
    /// <summary>A part of a row in one tone. Parts that touch point to a common one.</summary>
    record struct Run(int Row, int Start, int End, int Parent, int Next);
    record struct Extent(int Left, int Top, int Right, int Bottom, int Ink, int First);

    /// <summary>All pieces that can hold the finder of a square code.</summary>
    public static List<InkShape> Find(GrayPicture picture, bool inverted, int smallest)
    {
        var runs = Runs(picture, inverted ? GrayPicture.Light : GrayPicture.Dark);
        var all = CollectionsMarshal.AsSpan(runs);
        var extents = new Dictionary<int, Extent>();
        for (int i = all.Length - 1; i >= 0; i--)
        {
            var run = all[i];
            ref var e = ref CollectionsMarshal.GetValueRefOrAddDefault(extents, Root(all, i), out bool known);
            if (!known) e = new(run.Start, run.Row, run.End, run.Row, 0, -1);
            // Backwards, so that the list of a piece goes from top to bottom.
            all[i].Next = e.First;
            e = new(Math.Min(e.Left, run.Start), run.Row, Math.Max(e.Right, run.End), e.Bottom, e.Ink + run.End - run.Start, i);
        }
        var shapes = new List<InkShape>();
        foreach (var e in extents.Values)
        {
            int width = e.Right - e.Left, height = e.Bottom - e.Top + 1;
            if (width < smallest || height < smallest || Math.Max(width, height) > 5 * Math.Min(width, height)) continue;
            // Two thin lines are the least and a full area is the most.
            float part = e.Ink / (width * (float)height);
            if (part is > 0.02f and < 0.9f) shapes.Add(new InkShape(Corners(all, e), inverted));
        }
        return shapes;
    }

    static List<Run> Runs(GrayPicture picture, byte tone)
    {
        List<Run> runs = [with(capacity: picture.Height * 8)];
        var tones = picture.Tones;
        int above = 0, aboveEnd = 0;
        for (int y = 0; y < picture.Height; y++)
        {
            var row = tones.Slice(y * picture.Width, picture.Width);
            int first = runs.Count, candidate = above;
            for (int x = 0; ;)
            {
                int start = row[x..].IndexOf(tone);
                if (start < 0) break;
                start += x;
                int length = row[start..].IndexOfAnyExcept(tone), end = length < 0 ? row.Length : start + length, me = runs.Count;
                runs.Add(new Run(y, start, end, me, -1));
                var all = CollectionsMarshal.AsSpan(runs);
                // Pieces also touch at a corner.
                while (candidate < aboveEnd && all[candidate].End < start) candidate++;
                for (int c = candidate; c < aboveEnd && all[c].Start <= end; c++) Join(all, c, me);
                if (end >= row.Length) break;
                x = end;
            }
            (above, aboveEnd) = (first, runs.Count);
        }
        return runs;
    }

    static int Root(Span<Run> runs, int i)
    {
        while (runs[i].Parent != i) i = runs[i].Parent = runs[runs[i].Parent].Parent;
        return i;
    }

    static void Join(Span<Run> runs, int a, int b)
    {
        (a, b) = (Root(runs, a), Root(runs, b));
        if (a < b) runs[b].Parent = a; else runs[a].Parent = b;
    }

    static List<Point> Corners(ReadOnlySpan<Run> runs, Extent e)
    {
        // The left and the right end of every row, first down and then up again.
        int height = e.Bottom - e.Top + 1;
        var ends = new (int Left, int Right)[height];
        Array.Fill(ends, (int.MaxValue, int.MinValue));
        for (int i = e.First; i >= 0; i = runs[i].Next)
        {
            ref var end = ref ends[runs[i].Row - e.Top];
            end = (Math.Min(end.Left, runs[i].Start), Math.Max(end.Right, runs[i].End));
        }
        var outline = new List<Point>();
        for (int y = 0; y < height; y++) { Add(outline, 0, ends[y].Left, e.Top + y); Add(outline, 0, ends[y].Left, e.Top + y + 1); }
        int turn = outline.Count - 1;
        for (int y = height - 1; y >= 0; y--) { Add(outline, turn, ends[y].Right, e.Top + y + 1); Add(outline, turn, ends[y].Right, e.Top + y); }

        // Corners that hardly stand out come from the pixels.
        float least = MathF.Max(0.8f, 0.012f * MathF.Max(e.Right - e.Left, height));
        while (outline.Count > 3)
        {
            int weakest = 0;
            float lowest = float.MaxValue;
            for (int i = 0; i < outline.Count; i++)
                if (Distance(outline[(i + outline.Count - 1) % outline.Count], outline[i], outline[(i + 1) % outline.Count]) is var d && d < lowest) (weakest, lowest) = (i, d);
            if (lowest >= least) break;
            outline.RemoveAt(weakest);
        }
        return outline;
    }

    /// <summary>Adds a point and removes the ones before it that lie in a dent now.</summary>
    static void Add(List<Point> outline, int from, float x, float y)
    {
        while (outline.Count - from >= 2)
        {
            Point a = outline[^2], b = outline[^1];
            if ((b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X) < 0) break;
            outline.RemoveAt(outline.Count - 1);
        }
        outline.Add(new Point(x, y));
    }

    static float Distance(Point a, Point at, Point b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y, length = MathF.Sqrt(dx * dx + dy * dy);
        return length < 0.01f ? 0 : MathF.Abs((at.X - a.X) * dy - (at.Y - a.Y) * dx) / length;
    }
}
