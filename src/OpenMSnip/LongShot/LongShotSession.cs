using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.LongShot;

public enum LongShotOutcome { Copy, Save, Pin, Ocr }

/// <summary>Records a region while the user (or the auto scroller) moves the content, and joins the frames.</summary>
public sealed class LongShotSession
{
    static LongShotSession? s_current;
    readonly Display _display;
    readonly PixelRect _region;
    readonly Action<Bitmap, LongShotOutcome> _completed;
    readonly CancellationTokenSource _stop = new();
    readonly List<IDisposable> _keys = [];
    readonly Lock _lock = new();
    readonly Window _frame, _panel;
    readonly LongShotPanel _view;
    ScrollStitcher _stitcher = new();
    bool _closed, _auto;

    public static bool IsActive => s_current is not null;
    internal static LongShotSession? Current => s_current;
    internal PixelRect Region => _region;
    public bool AutoScrolling => _auto;
    public bool Horizontal => _stitcher.Horizontal;

    public LongShotSession(Display display, PixelRect region, Action<Bitmap, LongShotOutcome> completed)
    {
        (_display, _region, _completed) = (display, region, completed);
        s_current = this;
        _frame = RegionFrame.Create(display, region, "#3b82f6");
        _view = new LongShotPanel(this);
        const float width = 212, height = 430;
        _panel = new Window(new WindowOptions
        {
            Title = "OpenMSnip Scrolling Screenshot", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false,
            CanActivate = false, Resizable = false, Size = new Size(width, height), Position = new Point(display.Bounds.X / display.Scale, display.Bounds.Y / display.Scale),
        }) { Content = _view };
        _panel.Show();
        _panel.SetPhysicalBounds(PlaceBeside(display, region, (int)(width * display.Scale), (int)(height * display.Scale)));
        _panel.ExcludeFromCapture();
        var hotKeys = Application.Current!.Platform.HotKeys;
        void Key(PhysicalKey key, Action action) { if (hotKeys.Register(new GlobalHotKeyGesture(key, KeyModifiers.None), action) is { } k) _keys.Add(k); }
        Key(PhysicalKey.Escape, Cancel);
        Key(PhysicalKey.Enter, () => Finish(LongShotOutcome.Copy));
        _ = Task.Run(CaptureLoop);
    }

    /// <summary>Right of the region if there is room, otherwise left of it, otherwise inside its corner.</summary>
    public static PixelRect PlaceBeside(Display d, PixelRect r, int w, int h)
    {
        int gap = (int)(12 * d.Scale), y = Math.Clamp(r.Y, d.WorkArea.Y, Math.Max(d.WorkArea.Y, d.WorkArea.Y + d.WorkArea.Height - h));
        int x = r.X + r.Width + gap;
        if (x + w > d.WorkArea.X + d.WorkArea.Width) x = r.X - gap - w;
        if (x < d.WorkArea.X) x = Math.Max(d.WorkArea.X, d.WorkArea.X + d.WorkArea.Width - w - gap);
        return new PixelRect(x, y, w, h);
    }

    void CaptureLoop()
    {
        try
        {
            using var grabber = new ScreenCapture.Grabber(_region.Width, _region.Height);
            byte[]? previous = null;
            while (!_stop.IsCancellationRequested)
            {
                long started = Environment.TickCount64;
                grabber.Grab(_region.X, _region.Y, includeCursor: false);
                // Identical frames cost one comparison only.
                if (previous is null || !grabber.Pixels.SequenceEqual(previous))
                {
                    previous = grabber.Pixels.ToArray();
                    using var image = grabber.ToBitmap();
                    ScrollStep step;
                    (Bitmap, float, float)? preview;
                    int width, length;
                    lock (_lock)
                    {
                        step = _stitcher.Add(image);
                        preview = _stitcher.Preview(180, 270);
                        (width, length) = (_stitcher.Width, _stitcher.Length);
                    }
                    Ui.Post(() => { if (!_closed) _view.Update(step, preview, width, length); });
                }
                _stop.Token.WaitHandle.WaitOne((int)Math.Max(5, 45 - (Environment.TickCount64 - started)));
            }
        }
        catch (Exception e)
        {
            Log.Error("longshot", "Capture loop failed", e);
            Ui.Post(() => { Toast.Show(L.T("Screen capture failed: {0}", e.Message), ToastKind.Error); Cancel(); });
        }
    }

    public void ToggleAutoScroll()
    {
        _auto = !_auto;
        _view.Refresh();
        if (_auto) Ui.Run("longshot", AutoScroll);
    }

    /// <summary>Turns the wheel over the region until the content stops moving or the user moves the mouse.</summary>
    async Task AutoScroll()
    {
        int x = _region.X + _region.Width / 2, y = _region.Y + _region.Height / 2, still = 0, last = -1;
        Win32.SetCursorPos(x, y);
        while (_auto && !_stop.IsCancellationRequested)
        {
            InputSimulator.Wheel(-120, Horizontal);
            await Task.Delay(320, _stop.Token);
            var p = Win32.CursorPosition;
            if (Math.Abs(p.X - x) + Math.Abs(p.Y - y) > 12) break;
            int length;
            lock (_lock) length = _stitcher.Length;
            still = length == last ? still + 1 : 0;
            last = length;
            if (still >= 5) break;
        }
        _auto = false;
        if (!_closed) _view.Refresh();
    }

    public void Restart(bool horizontal)
    {
        lock (_lock) _stitcher = new ScrollStitcher(horizontal);
        _view.Refresh();
    }

    public void Undo()
    {
        (Bitmap, float, float)? preview;
        int width, length;
        lock (_lock) { _stitcher.Undo(); preview = _stitcher.Preview(180, 270); (width, length) = (_stitcher.Width, _stitcher.Length); }
        _view.Update(ScrollStep.Moved, preview, width, length);
    }

    public void Finish(LongShotOutcome outcome)
    {
        if (_closed) return;
        Close();
        Ui.Run("longshot", async () =>
        {
            var image = await Task.Run(() => { lock (_lock) return _stitcher.Length > 0 ? _stitcher.Compose() : null; });
            if (image is not null) _completed(image, outcome);
        });
    }

    public void Cancel() => Close();
    public static void CancelCurrent() => s_current?.Cancel();

    void Close()
    {
        if (_closed) return;
        (_closed, _auto) = (true, false);
        if (s_current == this) s_current = null;
        _stop.Cancel();
        foreach (var k in _keys) k.Dispose();
        _frame.Close();
        _panel.Close();
    }
}

/// <summary>A border around a live region. Clicks pass through it and it never appears in captures.</summary>
public static class RegionFrame
{
    public static Window Create(Display display, PixelRect region, string color)
    {
        int pad = (int)MathF.Ceiling(4 * display.Scale);
        var bounds = new PixelRect(region.X - pad, region.Y - pad, region.Width + pad * 2, region.Height + pad * 2);
        var tone = Color.Parse(color);
        var window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Region", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false, Resizable = false,
            InputRegion = WindowInputRegion.Empty, Size = new Size(bounds.Width / display.Scale, bounds.Height / display.Scale), Position = new Point(bounds.X / display.Scale, bounds.Y / display.Scale),
            CornerPreference = WindowCornerPreference.None,
        })
        {
            Content = new DrawingSurface(c =>
            {
                float inset = pad / display.Scale - 1;
                c.DrawingContext.StrokeRect(c.ContentBox.Inflate(-inset), tone, new Stroke(2));
            }) { Style = "position:absolute;left:0;top:0;right:0;bottom:0" },
        };
        window.Show();
        window.SetPhysicalBounds(bounds);
        window.SetClickThrough();
        window.ExcludeFromCapture();
        return window;
    }
}

sealed class LongShotPanel(LongShotSession session) : Component
{
    (Bitmap Image, float ViewTop, float ViewHeight)? _preview;
    string _status = L.T("Scroll the content slowly");
    bool _lost;
    int _length;
    readonly Ref<Element> _surface = new();

    public void Refresh() => Invalidate();

    public void Update(ScrollStep step, (Bitmap, float, float)? preview, int width, int length)
    {
        _preview = preview;
        _length = length;
        _lost = step == ScrollStep.Lost;
        _status = step switch
        {
            ScrollStep.Lost => L.T("Lost track. Scroll back a little"), ScrollStep.LimitReached => L.T("Maximum length reached"),
            _ => session.Horizontal ? $"{length} × {width} px" : $"{width} × {length} px",
        };
        Invalidate();
        (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    }

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .ls { width: 100%; height: 100%; padding: 8px; }
        .tb.ls-panel { width: 100%; height: 100%; padding: 10px; flex-direction: column; align-items: stretch; gap: 8px; }
        .ls-view { flex: 1; min-height: 0; border-radius: 6px; background-color: var(--tb-hover); }
        .ls-status { font-size: 12px; color: var(--tb-soft); }
        .ls-lost { color: #d97706; font-weight: 600; }
        .ls-row { display: flex; flex-direction: row; justify-content: space-between; align-items: center; }
        """;

    protected override Node Build() => new Div
    {
        Class = "root ls " + AnnotationToolbar.Tone, Children = [new Div { Class = "tb ls-panel", Children =
        [
            new DrawingSurface(Paint) { Class = "ls-view", Ref = _surface },
            new Text(_status) { Class = _lost ? "ls-status ls-lost" : "ls-status" },
            Ui.Box("ls-row",
                Ui.IconButton(session.AutoScrolling ? "pause" : "play", L.T("Scroll automatically"), _ => session.ToggleAutoScroll(), session.AutoScrolling),
                Ui.IconButton("swap", L.T("Switch between vertical and horizontal"), _ => session.Restart(!session.Horizontal), session.Horizontal),
                Ui.IconButton("undo", L.T("Remove the last part"), _ => session.Undo(), enabled: _length > 0),
                Ui.IconButton("retry", L.T("Start again"), _ => session.Restart(session.Horizontal)),
                Ui.IconButton("close", L.T("Cancel") + " (Esc)", _ => session.Cancel(), css: "danger")),
            Ui.Box("ls-row",
                Ui.IconButton("pin", L.T("Pin to desktop"), _ => session.Finish(LongShotOutcome.Pin)),
                Ui.IconButton("ocr", L.T("Recognize text"), _ => session.Finish(LongShotOutcome.Ocr)),
                Ui.IconButton("save", L.T("Save"), _ => session.Finish(LongShotOutcome.Save)),
                Ui.IconButton("check", L.T("Copy to clipboard") + " (Enter)", _ => session.Finish(LongShotOutcome.Copy), css: "primary", label: L.T("Copy"))),
        ] }],
    };

    void Paint(DrawingSurfacePaintContext c)
    {
        if (_preview is not { } p) return;
        var box = c.ContentBox;
        float scale = MathF.Min(1, MathF.Min(box.Width / p.Image.Width, box.Height / p.Image.Height)), w = p.Image.Width * scale, h = p.Image.Height * scale;
        var at = new Rect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        c.DrawingContext.DrawImage(p.Image, at, ImageSampling.Linear);
        c.DrawingContext.StrokeRect(new Rect(at.X, at.Y + p.ViewTop * scale, w, p.ViewHeight * scale).Intersect(at).Inflate(-1), Theme.Accent, new Stroke(2));
    }
}
