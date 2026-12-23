using AwAUI;

namespace OpenMSnip.Core;

/// <summary>A module of a square code whose color the standard fixes.</summary>
readonly record struct KnownModule(float X, float Y, bool Dark);

/// <summary>The even grid of a square code in a picture. (0, 0) is the corner of the first module, and X and Y are the steps to the next one.</summary>
readonly record struct ModuleGrid(Point Origin, Point X, Point Y)
{
    public Point At(float x, float y) => new(Origin.X + X.X * x + Y.X * y, Origin.Y + X.Y * x + Y.Y * y);
    public float Module => MathF.Sqrt(MathF.Abs(X.X * Y.Y - X.Y * Y.X));

    /// <summary>The brightness in the middle of a module, from five points when there is room for them.</summary>
    public float Level(GrayPicture picture, float x, float y)
    {
        var p = At(x + 0.5f, y + 0.5f);
        float middle = picture.At(p.X, p.Y), d = Module * 0.2f;
        return d < 0.5f ? middle : (middle * 2 + picture.At(p.X - d, p.Y) + picture.At(p.X + d, p.Y) + picture.At(p.X, p.Y - d) + picture.At(p.X, p.Y + d)) / 6;
    }

    /// <summary>How well the known modules differ: the mean of the light ones minus the mean of the dark ones, and the level between them.</summary>
    public (float Contrast, float Threshold) Compare(GrayPicture picture, ReadOnlySpan<KnownModule> known)
    {
        float dark = 0, light = 0;
        int darks = 0;
        foreach (var k in known) { float v = Level(picture, k.X, k.Y); if (k.Dark) { dark += v; darks++; } else light += v; }
        dark /= Math.Max(1, darks);
        light /= Math.Max(1, known.Length - darks);
        return (light - dark, (light + dark) / 2);
    }

    /// <summary>The part of the known modules that has the right color.</summary>
    public float Agreement(GrayPicture picture, ReadOnlySpan<KnownModule> known, float threshold, bool inverted)
    {
        int right = 0;
        foreach (var k in known) if (Level(picture, k.X, k.Y) < threshold == (k.Dark != inverted)) right++;
        return right / (float)known.Length;
    }

    /// <summary>Moves three corners of the grid in ever smaller steps until the known modules differ most.</summary>
    public ModuleGrid Fit(GrayPicture picture, ReadOnlySpan<KnownModule> known, float columns, float rows, bool inverted)
    {
        float sign = inverted ? -1 : 1;
        Span<float> at = [Origin.X, Origin.Y, At(columns, 0).X, At(columns, 0).Y, At(0, rows).X, At(0, rows).Y];
        var best = this;
        float score = sign * Compare(picture, known).Contrast;
        for (float step = Module * 0.4f; step > Module * 0.04f; step /= 2)
            for (int round = 0; round < 4; round++)
            {
                bool moved = false;
                for (int i = 0; i < at.Length * 2; i++)
                {
                    float before = at[i / 2];
                    at[i / 2] += i % 2 == 0 ? step : -step;
                    ModuleGrid next = new(new(at[0], at[1]), new((at[2] - at[0]) / columns, (at[3] - at[1]) / columns), new((at[4] - at[0]) / rows, (at[5] - at[1]) / rows));
                    float contrast = sign * next.Compare(picture, known).Contrast;
                    if (contrast > score + 0.05f) (best, score, moved) = (next, contrast, true); else at[i / 2] = before;
                }
                if (!moved) break;
            }
        return best;
    }

    /// <summary>The upright box around a code of this size.</summary>
    public Rect Bounds(float columns, float rows)
    {
        Point a = At(0, 0), b = At(columns, 0), c = At(columns, rows), d = At(0, rows);
        float x = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X)), y = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        return new Rect(x, y, MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X)) - x, MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y)) - y);
    }
}
