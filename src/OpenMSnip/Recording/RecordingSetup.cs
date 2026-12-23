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
    static readonly Color s_dim = Color.Black.WithAlpha(0.34f), s_tone = Color.Parse("#ef4444"), s_label = Color.Parse("#15181ee0");

    /// <summary>What the pressed mouse does. "From" is where it began.</summary>
    closed record Drag(Point From);
    sealed record NewRegion(Point From) : Drag(From);
    sealed record MoveRegion(Point From, Rect Region) : Drag(From);
    sealed record ResizeRegion(Point From, Rect Region, ResizeHandle Handle) : Drag(From);

    readonly Ref<Element> _root = new(), _surface = new(), _options = new();
    readonly State<string> _size = new(session.Size);
    readonly State<string?> _tip = new((string?)null);
    Rect _region = display.ToLocal(session.Region);
    readonly ClickCounter _clicks = new();
    Drag? _drag;
    bool _start;
    string _cursor = "default";

    Rect Screen => new(0, 0, display.LogicalSize.Width, display.LogicalSize.Height);
    static bool Video => App.Config.RecordingFormat == RecordingFormat.Mp4;

    protected override void OnMount() { _root.Current?.Focus(); PlaceOptions(); }

    void Change(Rect region)
    {
        _region = region;
        changed(region);
        // Only the size, the place of the bar and the picture follow the mouse; nothing is built again.
        _size.Value = session.Size;
        PlaceOptions();
        (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    }

    void PlaceOptions()
    {
        var place = display.ToLocal(RecordingSession.PlaceBelow(display, session.Region, (int)(BarWidth * display.Scale), (int)(BarHeight * display.Scale)));
        _options.Current?.SetVisualOverride(new VisualProps { TranslateX = place.X, TranslateY = place.Y });
    }

    // ---- mouse and keys ----

    void Down(PointerEvent e)
    {
        if (e.Button == PointerButtons.Right) { session.Cancel(); return; }
        if (e.Button != PointerButtons.Left) return;
        _root.Current!.SetPointerCapture(e.PointerId);
        _start = _clicks.Press(e) >= 2 && _region.Contains(e.Position);
        _drag = Hit(e.Position) is { } handle ? new ResizeRegion(e.Position, _region, handle) : _region.Contains(e.Position) ? new MoveRegion(e.Position, _region) : new NewRegion(e.Position);
    }

    ResizeHandle? Hit(Point p) => Geometry.HitHandleOrEdge(p, _region, 9);

    void Move(PointerEvent e)
    {
        if (_drag is not { } drag) { Hover(e.Position); return; }
        var delta = new Point(e.Position.X - drag.From.X, e.Position.Y - drag.From.Y);
        if (Geometry.Distance(drag.From, e.Position) >= 6) _start = false;
        else if (drag is NewRegion) return;
        const int least = RecordingSession.LeastSide;
        float? ratio = e.Modifiers.Has(KeyModifiers.Shift) ? 1 : null;
        Change(drag switch
        {
            NewRegion => CropGeometry.FromCorner(drag.From, e.Position, Screen, ratio, least),
            MoveRegion move => Geometry.Clamp(move.Region.Offset(delta.X, delta.Y), Screen),
            ResizeRegion size => Resized(size),
        });

        Rect Resized(ResizeRegion size)
        {
            var at = Geometry.HandlePoint(size.Handle, size.Region);
            return CropGeometry.Resize(size.Region, size.Handle, new Point(at.X + delta.X, at.Y + delta.Y), Screen, ratio, least);
        }
    }

    /// <summary>Shows the right pointer.</summary>
    void Hover(Point p)
    {
        var cursor = Hit(p) switch
        {
            ResizeHandle.TopLeft or ResizeHandle.BottomRight => "nwse-resize", ResizeHandle.TopRight or ResizeHandle.BottomLeft => "nesw-resize",
            ResizeHandle.Left or ResizeHandle.Right => "ew-resize", ResizeHandle.Top or ResizeHandle.Bottom => "ns-resize", _ => _region.Contains(p) ? "move" : "default",
        };
        if (cursor == _cursor) return;
        _cursor = cursor;
        Invalidate();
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

    void SetFormat(RecordingFormat format)
    {
        App.Config.RecordingFormat = format;
        App.SaveConfig();
        (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    }

    /// <summary>GIF has no sound, so turning sound on chooses MP4.</summary>
    void ToggleSound(bool microphone)
    {
        var o = App.Config.Recording;
        bool on = !Video || !(microphone ? o.Microphone : o.SystemAudio);
        if (!Video) { SetFormat(RecordingFormat.Mp4); Toast.Show(L.T("Changed to MP4, because a GIF has no sound"), ToastKind.Info); }
        Set(x => microphone ? x with { Microphone = on } : x with { SystemAudio = on });
        Invalidate();
    }

    Node Toggle(string icon, string tip, bool on, Action change) => Ui.IconButton(icon, tip, _ => { change(); Invalidate(); }, on, hover: t => _tip.Value = t);

    /// <summary>What the button under the mouse does, otherwise the size of the region.</summary>
    Text Tip()
    {
        var text = Text.Bind(() => _tip.Value ?? _size.Value);
        text.Class = "rec-tip";
        return text;
    }

    Node Bar()
    {
        var o = App.Config.Recording;
        return new Div
        {
            Class = "tb rec-panel " + AnnotationToolbar.Tone, OnPointerDown = e => e.StopPropagation(), OnPointerMove = e => { if (_drag is null) e.StopPropagation(); }, Children =
            [
                Ui.IconButton("image", "GIF", _ => { SetFormat(RecordingFormat.Gif); Invalidate(); }, !Video, label: "GIF"),
                Ui.IconButton("video", "MP4", _ => { SetFormat(RecordingFormat.Mp4); Invalidate(); }, Video, label: "MP4"),
                AnnotationToolbar.Separator(),
                Toggle("speaker", L.T("Record system sound"), Video && o.SystemAudio, () => ToggleSound(false)),
                Toggle("mic", L.T("Record the microphone"), Video && o.Microphone, () => ToggleSound(true)),
                Toggle("cursor", L.T("Show the mouse pointer"), o.ShowCursor, () => Set(x => x with { ShowCursor = !x.ShowCursor })),
                Toggle("keyboard", L.T("Show clicks and shortcuts"), App.Config.RecordInteractionHud, () => { App.Config.RecordInteractionHud = !App.Config.RecordInteractionHud; App.SaveConfig(); }),
                Tip(),
                Ui.IconButton("camera", L.T("Back to the screenshot"), _ => session.BackToCapture(), label: L.T("Screenshot")),
                Ui.IconButton("close", L.T("Cancel") + " (Esc)", _ => session.Cancel(), css: "danger"),
                Ui.IconButton("record", L.T("Start") + " (Enter)", _ => session.Start(), css: "primary", label: L.T("Record")),
            ],
        };
    }

    // ---- view ----

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + RecordingBar.StyleSheet + $$"""
        .rec-setup { position: relative; outline: none; }
        .rec-surface { position: absolute; left: 0; top: 0; right: 0; bottom: 0; }
        .rec-options { position: absolute; left: 0; top: 0; width: {{BarWidth}}px; height: {{BarHeight}}px; display: flex; justify-content: center; cursor: default; }
        """;

    protected override Node Build() => new Div
    {
        Class = "root rec-setup", TabIndex = 0, Ref = _root, OnKeyDown = KeyDown, OnPointerDown = Down, OnPointerMove = Move, OnPointerUp = Up, Style = $"cursor:{_cursor}",
        Children =
        [
            new DrawingSurface(c => Paint(c.DrawingContext)) { Ref = _surface, Class = "rec-surface" },
            new Div { Class = "rec-options", Ref = _options, Children = [Bar()] },
        ],
    };

    void Paint(DrawingContext dc)
    {
        var (all, r) = (Screen, _region);
        dc.FillRect(Rect.FromLTRB(0, 0, all.Right, r.Y), s_dim);
        dc.FillRect(Rect.FromLTRB(0, r.Bottom, all.Right, all.Bottom), s_dim);
        dc.FillRect(Rect.FromLTRB(0, r.Y, r.X, r.Bottom), s_dim);
        dc.FillRect(Rect.FromLTRB(r.Right, r.Y, all.Right, r.Bottom), s_dim);
        dc.StrokeRect(r.Inflate(1), s_tone, new Stroke(2));
        foreach (var handle in Geometry.AllHandles)
        {
            var p = Geometry.HandlePoint(handle, r);
            dc.FillCircle(p, 5.5f, Color.White);
            dc.FillCircle(p, 3.8f, s_tone);
        }
        var text = TextRendering.Layout(session.Size + "  →  " + ClipDelivery.Outcome(session.Region, App.Config.RecordingFormat) + "  ·  " + L.T("Drag to move, double-click or Enter to start"), 12, Color.White, bold: true);
        float y = r.Y >= 34 ? r.Y - 32 : r.Y + 8, x = Math.Clamp(r.X, 4, MathF.Max(4, all.Right - text.Width - 24));
        dc.FillRoundRect(new RoundRect(new Rect(x, y, text.Width + 20, 24), 6), s_label);
        text.Paint(dc, new Point(x + 10, y + (24 - text.Height) / 2));
    }
}
