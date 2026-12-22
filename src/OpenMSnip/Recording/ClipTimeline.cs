using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;

namespace OpenMSnip.Recording;

/// <summary>Places the parts of a clip one after the other on a bar, and finds what is under the mouse.</summary>
sealed class ClipTimeline
{
    public enum Target { Part, Start, End }

    const float Edge = 10, Gap = 4;
    /// <summary>Frozen while an end is dragged, so that the end stays under the pointer.</summary>
    float? _scale;
    int _anchor = -1;
    float _shift;

    public Rect Box { get; set; }
    Rect Strip => new(Box.X + Edge, Box.Y + 4, Box.Width - Edge * 2, Box.Height - 8);

    float Natural(ClipState s) => MathF.Max(1, Strip.Width - Gap * (s.Parts.Length - 1)) / Math.Max(1, s.Length);
    float Scale(ClipState s) => _scale ?? Natural(s);

    public Rect Card(ClipState s, int part)
    {
        float scale = Scale(s);
        return new Rect(Strip.X + s.Offset(part) * scale + part * Gap + (part <= _anchor ? _shift : 0), Strip.Y, MathF.Max(2, s.Parts[part].Length * scale), Strip.Height);
    }

    public float X(ClipState s, long position)
    {
        int part = s.PartAt(position);
        var card = Card(s, part);
        return Math.Clamp(card.X + (position - s.Offset(part)) * Scale(s), card.X, card.Right);
    }

    public long PositionAt(ClipState s, float x)
    {
        for (int i = 0; i < s.Parts.Length; i++)
        {
            var card = Card(s, i);
            if (x <= card.Right + Gap / 2 || i == s.Parts.Length - 1) return s.Offset(i) + Math.Clamp((long)((x - card.X) / Scale(s)), 0, s.Parts[i].Length);
        }
        return 0;
    }

    /// <summary>The selected part has the wider ends, because its handles are visible.</summary>
    public (int Part, Target Target) Hit(ClipState s, float x)
    {
        (int, Target)? found = null;
        float nearest = float.MaxValue;
        for (int i = 0; i < s.Parts.Length; i++)
        {
            var card = Card(s, i);
            float reach = MathF.Min(i == s.Selected ? 10 : 7, card.Width / 3 + 2);
            foreach (var (at, target) in (ReadOnlySpan<(float, Target)>)[(card.X, Target.Start), (card.Right, Target.End)])
            {
                bool outside = target == Target.Start ? x < at : x > at;
                float distance = MathF.Abs(x - at);
                if (distance <= reach + (outside ? 6 : 0) && distance < nearest) (found, nearest) = ((i, target), distance);
            }
        }
        return found ?? (s.PartAt(PositionAt(s, x)), Target.Part);
    }

    /// <summary>Milliseconds of one point while an end is dragged.</summary>
    public double BeginTrim(ClipState s) { _scale = Natural(s); return 1 / (double)_scale.Value; }

    /// <summary>When the start of a part moves, the parts before it move along and the rest stays.</summary>
    public void Shift(int part, float distance) => (_anchor, _shift) = (part, distance);

    public void EndTrim() => (_scale, _anchor, _shift) = (null, -1, 0);

    public void Paint(DrawingContext dc, ClipState s, long position, double speed, Func<long, Bitmap?> thumbnail, (int Part, Target Target)? trimming)
    {
        var strip = Strip;
        dc.FillRoundRect(new RoundRect(strip, 6), Color.Parse("#00000050"));
        var tone = Color.Parse("#fbbf24");
        for (int i = 0; i < s.Parts.Length; i++)
        {
            var card = Card(s, i);
            var shape = new RoundRect(card, 6);
            dc.Save();
            dc.ClipRoundRect(shape);
            float tile = strip.Height * 1.1f;
            for (float x = card.X; x < card.Right; x += tile)
            {
                if (thumbnail(Math.Min(s.Parts[i].End - 1, s.Parts[i].Start + (long)((x + tile / 2 - card.X) / Scale(s)))) is not { } t) continue;
                // Cover the tile with the middle of the picture.
                float zoom = MathF.Max(tile / t.Width, strip.Height / t.Height), w = tile / zoom, h = strip.Height / zoom;
                dc.DrawImage(t, new Rect((t.Width - w) / 2, (t.Height - h) / 2, w, h), new Rect(x, strip.Y, tile, strip.Height), ImageSampling.Linear);
            }
            bool selected = i == s.Selected;
            if (!selected) dc.FillRect(card, Color.Black.WithAlpha(0.34f));
            if (card.Width > 52)
            {
                var length = TextRendering.Layout($"{s.Parts[i].Length / 1000.0 / speed:0.0} s", 11, Color.White, bold: true);
                var badge = new Rect(card.X + 13, card.Bottom - 20, length.Width + 10, 16);
                dc.FillRoundRect(new RoundRect(badge, 4), Color.Black.WithAlpha(0.6f));
                length.Paint(dc, new Point(badge.X + 5, badge.Y + (16 - length.Height) / 2));
            }
            if (selected)
                foreach (float x in (ReadOnlySpan<float>)[card.X, card.Right - 9])
                {
                    dc.FillRect(new Rect(x, card.Y, 9, card.Height), tone);
                    dc.FillRect(new Rect(x + 3.75f, card.Center.Y - 8, 1.5f, 16), Color.Black.WithAlpha(0.5f));
                }
            dc.Restore();
            if (selected) dc.StrokeRoundRect(new RoundRect(card.Inflate(-1), 5), tone, new Stroke(2.2f));
        }
        float at = X(s, position);
        dc.FillRect(new Rect(at - 1, strip.Y - 4, 2, strip.Height + 8), Color.White);
        dc.FillRoundRect(new RoundRect(new Rect(at - 4, strip.Y - 4, 8, 6), 2), Color.White);
        if (trimming is not { } drag) return;
        var edge = Card(s, drag.Part);
        var part = s.Parts[drag.Part];
        var text = TextRendering.Layout(ClipEditor.Time(drag.Target == Target.Start ? part.Start : part.End), 12, Color.White, bold: true);
        float width = text.Width + 14, left = Math.Clamp((drag.Target == Target.Start ? edge.X : edge.Right) - width / 2, Box.X, Box.Right - width);
        dc.FillRoundRect(new RoundRect(new Rect(left, strip.Y + 6, width, 20), 5), Color.Black.WithAlpha(0.82f));
        text.Paint(dc, new Point(left + 7, strip.Y + 6 + (20 - text.Height) / 2));
    }
}
