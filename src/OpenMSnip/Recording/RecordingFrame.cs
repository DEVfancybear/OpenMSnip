using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Recording;

/// <summary>The border around the recorded region with a line of text above it. Neither is part of the recording.</summary>
sealed class RecordingFrame : IDisposable
{
    const float Pad = 4, Label = 26;
    static readonly Color s_running = Color.Parse("#ef4444"), s_paused = Color.Parse("#f59e0b");
    readonly Window _window;
    readonly Ref<Element> _surface = new();
    readonly bool _above;
    string _text = "";
    bool _paused;

    public RecordingFrame(Display display, PixelRect region)
    {
        int pad = (int)MathF.Ceiling(Pad * display.Scale), label = (int)MathF.Ceiling(Label * display.Scale), least = (int)(420 * display.Scale);
        _above = region.Y - pad - label >= display.Bounds.Y;
        // The text needs some room, also above a narrow region.
        int width = Math.Max(region.Width + pad * 2, Math.Min(least, display.Bounds.X + display.Bounds.Width - region.X + pad));
        var bounds = new PixelRect(region.X - pad, region.Y - pad - (_above ? label : 0), width, region.Height + pad * 2 + (_above ? label : 0));
        var frame = new Rect(1, 1 + (_above ? Label : 0), region.Width / display.Scale + Pad * 2 - 2, region.Height / display.Scale + Pad * 2 - 2);
        _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Region", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false, Resizable = false,
            InputRegion = WindowInputRegion.Empty, Size = new Size(bounds.Width / display.Scale, bounds.Height / display.Scale), Position = new Point(bounds.X / display.Scale, bounds.Y / display.Scale),
            CornerPreference = WindowCornerPreference.None,
        }) { Content = new DrawingSurface(c => Paint(c.DrawingContext, frame.Offset(c.ContentBox.X, c.ContentBox.Y))) { Ref = _surface, Style = "position:absolute;left:0;top:0;right:0;bottom:0" } };
        _window.Show();
        _window.SetPhysicalBounds(bounds);
        _window.SetClickThrough();
        _window.ExcludeFromCapture();
    }

    public void Show(string text, bool paused)
    {
        if (_text == text && _paused == paused) return;
        (_text, _paused) = (text, paused);
        (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    }

    void Paint(DrawingContext dc, Rect frame)
    {
        var tone = _paused ? s_paused : s_running;
        dc.StrokeRect(frame, tone, _paused ? new Stroke(2, dashes: [9, 6]) : new Stroke(2));
        if (_text.Length == 0) return;
        var text = TextRendering.Layout(_text, 12, Color.White, bold: true);
        // Without room above, the text is inside the region, where only the user sees it.
        var pill = new Rect(frame.X, _above ? frame.Y - Label + 1 : frame.Y + 6, text.Width + 20, 22);
        if (!_above) pill = pill.Offset(6, 0);
        dc.FillRoundRect(new RoundRect(pill, 6), tone);
        text.Paint(dc, new Point(pill.X + 10, pill.Y + (pill.Height - text.Height) / 2));
    }

    public void Dispose() => _window.Close();
}
