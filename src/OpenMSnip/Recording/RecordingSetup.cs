using System.Globalization;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Recording;

/// <summary>Covers the display before a recording: the region can be moved and resized, and the bar has the options.</summary>
sealed class RecordingSetup(RecordingSession session, Display display, Action<Rect> changed) : Component
{
    const float BarWidth = 620, BarHeight = 42;
    readonly Ref<Element> _root = new(), _surface = new();
    Rect _region = display.ToLocal(session.Region);
    readonly ClickCounter _clicks = new();
    (Point From, Rect Region, ResizeHandle? Handle, bool New)? _drag;
    bool _start;
    string? _tip;

    Rect Screen => new(0, 0, display.LogicalSize.Width, display.LogicalSize.Height);
    static bool Video => App.Config.RecordingFormat == RecordingFormat.Mp4;

    protected override void OnMount() => _root.Current?.Focus();

    void Change(Rect region)
    {
        _region = region;
        changed(region);
        Invalidate();
        (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    }

    // ---- mouse and keys ----

    void Down(PointerEvent e)
    {
        if (e.Button == PointerButtons.Right) { session.Cancel(); return; }
        if (e.Button != PointerButtons.Left) return;
        _root.Current!.SetPointerCapture(e.PointerId);
        var handle = Geometry.HitHandleOrEdge(e.Position, _region, 9);
        _start = _clicks.Press(e) >= 2 && _region.Contains(e.Position);
        _drag = (e.Position, _region, handle, handle is null && !_region.Contains(e.Position));
    }

    void Move(PointerEvent e)
    {
        if (_drag is not { } d) return;
        var delta = new Point(e.Position.X - d.From.X, e.Position.Y - d.From.Y);
        if (Geometry.Distance(d.From, e.Position) >= 6) _start = false;
        else if (d.New) return;
        const int least = RecordingSession.LeastSide;
        float? ratio = e.Modifiers.Has(KeyModifiers.Shift) ? 1 : null;
        if (d.New) Change(CropGeometry.FromCorner(d.From, e.Position, Screen, ratio, least));
        else if (d.Handle is { } handle)
        {
            var at = Geometry.HandlePoint(handle, d.Region);
            Change(CropGeometry.Resize(d.Region, handle, new Point(at.X + delta.X, at.Y + delta.Y), Screen, ratio, least));
        }
        else Change(Geometry.Clamp(d.Region.Offset(delta.X, delta.Y), Screen));
    }

    void Up(PointerEvent e)
    {
        if (_drag is null) return;
        _root.Current!.ReleasePointerCapture(e.PointerId);
        _drag = null;
        if (_start) session.Start();
    }

    void KeyDown(KeyEvent e)
    {
        float step = e.Modifiers.Has(KeyModifiers.Shift) ? 10 : 1;
        Point? move = e.PhysicalKey switch
        {
            PhysicalKey.ArrowLeft => new Point(-step, 0), PhysicalKey.ArrowRight => new Point(step, 0), PhysicalKey.ArrowUp => new Point(0, -step), PhysicalKey.ArrowDown => new Point(0, step), _ => null,
        };
        if (move is { } by) Change(Geometry.Clamp(_region.Offset(by.X, by.Y), Screen));
        else if (e.PhysicalKey == PhysicalKey.Escape && !e.IsRepeat) session.Cancel();
        else if (e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumpadEnter && !e.IsRepeat) session.Start();
        else return;
        e.PreventDefault();
    }

    // ---- options ----

    static void Set(Func<RecordingOptions, RecordingOptions> change) { App.Config.Recording = change(App.Config.Recording); App.SaveConfig(); }

    static void SetFormat(RecordingFormat format) { App.Config.RecordingFormat = format; App.SaveConfig(); }

    /// <summary>GIF has no sound, so turning sound on chooses MP4.</summary>
    void ToggleSound(bool microphone)
    {
        var o = App.Config.Recording;
        bool on = !Video || !(microphone ? o.Microphone : o.SystemAudio);
        if (!Video) { SetFormat(RecordingFormat.Mp4); Toast.Show(L.T("Changed to MP4, because a GIF has no sound"), ToastKind.Info); }
        Set(x => microphone ? x with { Microphone = on } : x with { SystemAudio = on });
        Invalidate();
    }

    Node Toggle(string icon, string tip, bool on, Action change) => Ui.IconButton(icon, tip, _ => { change(); Invalidate(); }, on, hover: t => { _tip = t; Invalidate(); });

    Node Bar()
    {
        var o = App.Config.Recording;
        return new Div
        {
            Class = "tb rec-panel " + AnnotationToolbar.Tone, OnPointerDown = e => e.StopPropagation(), Children =
            [
                Ui.IconButton("image", "GIF", _ => { SetFormat(RecordingFormat.Gif); Invalidate(); }, !Video, label: "GIF"),
                Ui.IconButton("video", "MP4", _ => { SetFormat(RecordingFormat.Mp4); Invalidate(); }, Video, label: "MP4"),
                AnnotationToolbar.Separator(),
                Toggle("speaker", L.T("Record system sound"), Video && o.SystemAudio, () => ToggleSound(false)),
                Toggle("mic", L.T("Record the microphone"), Video && o.Microphone, () => ToggleSound(true)),
                Toggle("cursor", L.T("Show the mouse pointer"), o.ShowCursor, () => Set(x => x with { ShowCursor = !x.ShowCursor })),
                Toggle("keyboard", L.T("Show clicks and shortcuts"), App.Config.RecordInteractionHud, () => { App.Config.RecordInteractionHud = !App.Config.RecordInteractionHud; App.SaveConfig(); }),
                new Text(_tip ?? session.Size) { Class = "rec-tip" },
                Ui.IconButton("camera", L.T("Back to the screenshot"), _ => session.BackToCapture(), label: L.T("Screenshot")),
                Ui.IconButton("close", L.T("Cancel") + " (Esc)", _ => session.Cancel(), css: "danger"),
                Ui.IconButton("record", L.T("Start") + " (Enter)", _ => session.Start(), css: "primary", label: L.T("Record")),
            ],
        };
    }

    // ---- view ----

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + RecordingBar.StyleSheet + ".rec-setup { position: relative; outline: none; } .rec-options { position: absolute; display: flex; justify-content: center; }";

    static string Cursor(ResizeHandle? handle) => handle switch
    {
        ResizeHandle.TopLeft or ResizeHandle.BottomRight => "nwse-resize", ResizeHandle.TopRight or ResizeHandle.BottomLeft => "nesw-resize",
        ResizeHandle.Left or ResizeHandle.Right => "ew-resize", ResizeHandle.Top or ResizeHandle.Bottom => "ns-resize", _ => "default",
    };

    protected override Node Build()
    {
        var place = display.ToLocal(RecordingSession.PlaceBelow(display, session.Region, (int)(BarWidth * display.Scale), (int)(BarHeight * display.Scale)));
        return new Div
        {
            Class = "root rec-setup", TabIndex = 0, Ref = _root, OnKeyDown = KeyDown, OnPointerDown = Down, OnPointerMove = Move, OnPointerUp = Up,
            Children =
            [
                new DrawingSurface(c => Paint(c.DrawingContext)) { Ref = _surface, Style = "position:absolute;left:0;top:0;right:0;bottom:0" },
                new Div { Style = Css($"position:absolute;left:{_region.X}px;top:{_region.Y}px;width:{_region.Width}px;height:{_region.Height}px;cursor:move") },
                .. Geometry.AllHandles.Select(Grip),
                new Div { Class = "rec-options", Style = Css($"left:{place.X}px;top:{place.Y}px;width:{place.Width}px;height:{place.Height}px"), Children = [Bar()] },
            ],
        };
    }

    /// <summary>Shows the right pointer; the mouse itself is handled for the whole window.</summary>
    Node Grip(ResizeHandle handle)
    {
        var p = Geometry.HandlePoint(handle, _region);
        return new Div { Key = handle.ToString(), Style = Css($"position:absolute;left:{p.X - 9}px;top:{p.Y - 9}px;width:18px;height:18px;cursor:{Cursor(handle)}") };
    }

    static string Css(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    void Paint(DrawingContext dc)
    {
        var (all, r) = (Screen, _region);
        var dim = Color.Black.WithAlpha(0.34f);
        dc.FillRect(Rect.FromLTRB(0, 0, all.Right, r.Y), dim);
        dc.FillRect(Rect.FromLTRB(0, r.Bottom, all.Right, all.Bottom), dim);
        dc.FillRect(Rect.FromLTRB(0, r.Y, r.X, r.Bottom), dim);
        dc.FillRect(Rect.FromLTRB(r.Right, r.Y, all.Right, r.Bottom), dim);
        var tone = Color.Parse("#ef4444");
        dc.StrokeRect(r.Inflate(1), tone, new Stroke(2));
        foreach (var handle in Geometry.AllHandles)
        {
            var p = Geometry.HandlePoint(handle, r);
            dc.FillCircle(p, 5.5f, Color.White);
            dc.FillCircle(p, 3.8f, tone);
        }
        var text = TextRendering.Layout(session.Size + "  ·  " + L.T("Drag to move, double-click or Enter to start"), 12, Color.White, bold: true);
        float y = r.Y >= 34 ? r.Y - 32 : r.Y + 8, x = Math.Clamp(r.X, 4, MathF.Max(4, all.Right - text.Width - 24));
        dc.FillRoundRect(new RoundRect(new Rect(x, y, text.Width + 20, 24), 6), Color.Parse("#15181ee0"));
        text.Paint(dc, new Point(x + 10, y + (24 - text.Height) / 2));
    }
}
