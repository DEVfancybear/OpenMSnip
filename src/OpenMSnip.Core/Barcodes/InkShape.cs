using System.Buffers;
using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>A connected piece of ink in a picture and the corners of the outline without dents around it.</summary>
sealed record InkShape(List<Point> Outline, bool Inverted)
{
    /// <summary>A part of a row in one tone. Parts that touch point to an earlier one, and later to the number of their piece.</summary>
    record struct Run(int Row, int Start, int End, int Parent, int Next);
    record struct Piece(int Left, int Top, int Right, int Bottom, int Ink, int First, int Last);

    /// <summary>All pieces that can hold the finder of a square code.</summary>
    public static List<InkShape> Find(GrayPicture picture, bool inverted, int smallest)
    {
        // A page of text has hundreds of thousands of parts, so their memory is borrowed.
        var memory = ArrayPool<Run>.Shared.Rent(picture.Height * 16);
        int count = Collect(picture, inverted ? GrayPicture.Light : GrayPicture.Dark, ref memory);
        var runs = memory.AsSpan(0, count);
        List<Piece> pieces = [];
        for (int i = 0; i < runs.Length; i++)
        {
            ref var run = ref runs[i];
            run.Next = -1;
            // An earlier part already has the number of its piece.
            if (run.Parent == i)
            {
                run.Parent = pieces.Count;
                pieces.Add(new(run.Start, run.Row, run.End, run.Row, run.End - run.Start, i, i));
                continue;
            }
            run.Parent = runs[run.Parent].Parent;
            ref var piece = ref CollectionsMarshal.AsSpan(pieces)[run.Parent];
            runs[piece.Last].Next = i;
            piece = new(Math.Min(piece.Left, run.Start), piece.Top, Math.Max(piece.Right, run.End), run.Row, piece.Ink + run.End - run.Start, piece.First, i);
        }
        List<InkShape> shapes = [];
        foreach (var e in pieces)
        {
            int width = e.Right - e.Left, height = e.Bottom - e.Top + 1;
            if (width < smallest || height < smallest || Math.Max(width, height) > 5 * Math.Min(width, height)) continue;
            // Two thin lines are the least and a full area is the most.
            float part = e.Ink / (width * (float)height);
            if (part is > 0.02f and < 0.9f) shapes.Add(new InkShape(Corners(runs, e), inverted));
        }
        ArrayPool<Run>.Shared.Return(memory);
        return shapes;
    }

    static int Collect(GrayPicture picture, byte tone, ref Run[] runs)
    {
        var tones = picture.Tones;
        int count = 0, above = 0;
        for (int y = 0; y < picture.Height; y++)
        {
            var row = tones.Slice(y * picture.Width, picture.Width);
            if (runs.Length - count < row.Length / 2 + 1)
            {
                var larger = ArrayPool<Run>.Shared.Rent(runs.Length * 2 + row.Length);
                runs.AsSpan(0, count).CopyTo(larger);
                ArrayPool<Run>.Shared.Return(runs);
                runs = larger;
            }
            int first = count, candidate = above;
            for (int x = 0; ;)
            {
                int start = row[x..].IndexOf(tone);
                if (start < 0) break;
                start += x;
                int length = row[start..].IndexOfAnyExcept(tone), end = length < 0 ? row.Length : start + length;
                runs[count] = new Run(y, start, end, count, -1);
                // Pieces also touch at a corner.
                while (candidate < first && runs[candidate].End < start) candidate++;
                for (int c = candidate; c < first && runs[c].Start <= end; c++) Join(runs, c, count);
                count++;
                if (end >= row.Length) break;
                x = end;
            }
            above = first;
        }
        return count;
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

    static List<Point> Corners(ReadOnlySpan<Run> runs, Piece e)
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
