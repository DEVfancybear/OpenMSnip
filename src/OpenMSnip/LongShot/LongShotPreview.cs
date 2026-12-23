using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.LongShot;

/// <summary>Shows the end of the picture that grows, how long it is, and where the view is inside of it.</summary>
sealed class LongShotPreview : Component
{
    /// <summary>Room around the picture: the padding, and the strip that shows the position in the whole picture.</summary>
    const float Edge = 14, Strip = 8;

    readonly Ref<Element> _surface = new();
    LongShotState _state = LongShotState.Empty;
    ScrollPreview? _picture;

    /// <summary>As high as the region for a page that scrolls down, a wide window for one that scrolls sideways.</summary>
    public static Size SizeFor(Display display, PixelRect region, bool horizontal)
    {
        float s = display.Scale, w = region.Width / s, h = region.Height / s;
        return horizontal
            ? new(MathF.Round(Math.Clamp(w, 320, MathF.Max(320, display.WorkArea.Width / s))), 176)
            : new(MathF.Round(Math.Clamp(w * 0.4f, 220, 320)), MathF.Round(Math.Clamp(h, 240, MathF.Max(240, display.WorkArea.Height / s))));
    }

    /// <summary>Logical pixels for the picture, across and along the scroll direction.</summary>
    public static (float Across, float Along) PictureRoom(Size window, bool horizontal) => horizontal
        ? (window.Height - Edge * 2 - Strip, window.Width - Edge * 2) : (window.Width - Edge * 2 - Strip, window.Height - Edge * 2);

    /// <summary>Takes over the picture and frees the one before.</summary>
    public void Show(LongShotState state, ScrollPreview? picture)
    {
        _picture?.Dispose();
        (_state, _picture) = (state, picture);
        Invalidate();
        (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    }

    protected override void OnUnmount()
    {
        _picture?.Dispose();
        _picture = null;
        base.OnUnmount();
    }

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .lsp { position: relative; width: 100%; height: 100%; padding: 6px; }
        .tb.lsp-panel { width: 100%; height: 100%; padding: 0; }
        .lsp-surface { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
        .lsp-badge { position: absolute; left: 20px; top: 20px; padding: 2px 7px; font-size: 12px; font-weight: 600; border-radius: 6px; }
        """;

    protected override Node Build() => new Div
    {
        Class = "root lsp " + AnnotationToolbar.Tone, AriaLabel = L.T("Preview of the picture"), Children =
        [
            new Div { Class = "tb lsp-panel" },
            new DrawingSurface(Paint) { Class = "lsp-surface", Ref = _surface },
            _picture is not null ? new Div { Class = "panel lsp-badge", Children = [new Text(_state.Screens)] } : null,
        ],
    };

    void Paint(DrawingSurfacePaintContext c)
    {
        if (_picture is not { } p) return;
        var dc = c.DrawingContext;
        var box = c.ContentBox;
        var room = PictureRoom(new Size(box.Width, box.Height), p.Horizontal);
        float w = p.Image.Width / c.Scale, h = p.Image.Height / c.Scale;
        // Pixel for pixel, in the middle across the scroll direction. It begins at the start until it fills the room.
        var at = p.Horizontal ? new Rect(Edge, Edge + MathF.Max(0, (room.Across - h) / 2), w, h) : new Rect(Edge + MathF.Max(0, (room.Across - w) / 2), Edge, w, h);
        at = new Rect(MathF.Round(at.X * c.Scale) / c.Scale, MathF.Round(at.Y * c.Scale) / c.Scale, w, h);
        dc.DrawImage(p.Image, at, ImageSampling.Nearest);
        float start = p.ViewStart / c.Scale, length = p.ViewLength / c.Scale;
        var view = p.Horizontal ? new Rect(at.X + start, at.Y, length, h) : new Rect(at.X, at.Y + start, w, length);
        dc.StrokeRect(view.Intersect(at).Inflate(-1), Theme.Accent, new Stroke(2));
        if (p.Shown >= 0.999f) return;
        var track = p.Horizontal ? new Rect(Edge, box.Height - Edge + 1, room.Along, 3) : new Rect(box.Width - Edge + 1, Edge, 3, room.Along);
        var part = p.Horizontal ? new Rect(track.X + track.Width * p.First, track.Y, MathF.Max(6, track.Width * p.Shown), 3) : new Rect(track.X, track.Y + track.Height * p.First, 3, MathF.Max(6, track.Height * p.Shown));
        dc.FillRoundRect(new RoundRect(track, 1.5f), Theme.Accent.WithAlpha(0.2f));
        dc.FillRoundRect(new RoundRect(part, 1.5f), Theme.Accent);
    }
}
