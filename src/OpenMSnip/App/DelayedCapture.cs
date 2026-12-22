using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip;

/// <summary>The countdown before a delayed capture: a small bar at the top of the screen that never takes the focus, so that an open menu stays open.</summary>
public sealed class DelayedCapture
{
    static DelayedCapture? s_current;
    readonly long _started = Environment.TickCount64;
    readonly int _seconds;
    readonly Action _fire;
    readonly Window _window;
    readonly IDisposable? _escape;
    bool _closed;

    /// <summary>A countdown started or ended.</summary>
    public static event Action? Changed;
    public static bool IsRunning => s_current is not null;
    /// <summary>Replaced by tests, which have no mouse.</summary>
    internal static Func<POINT> Cursor = () => Win32.CursorPosition;
    internal static PixelRect? Place => s_current?._bounds;

    PixelRect _bounds;
    float Left => MathF.Max(0, _seconds - (Environment.TickCount64 - _started) / 1000f);

    DelayedCapture(int seconds, Action fire)
    {
        (_seconds, _fire) = (Math.Clamp(seconds, 1, 60), fire);
        var view = new CapsuleView(this);
        var d = Displays.UnderCursor();
        var size = view.Size;
        int w = (int)(size.Width * d.Scale), h = (int)(size.Height * d.Scale);
        _bounds = new PixelRect(d.WorkArea.X + (d.WorkArea.Width - w) / 2, d.WorkArea.Y + (int)(8 * d.Scale), w, h);
        _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Countdown", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, Size = size, Position = new Point(d.Bounds.X / d.Scale, d.Bounds.Y / d.Scale),
        }) { Content = view };
        _window.Show();
        _window.SetPhysicalBounds(_bounds);
        _window.ExcludeFromCapture();
        _escape = Application.Current!.Platform.HotKeys.Register(new GlobalHotKeyGesture(PhysicalKey.Escape, KeyModifiers.None), () => Cancel());
        Ui.Run("delay", async () =>
        {
            while (!_closed && Left > 0.01f) { view.Repaint(); await Task.Delay(33); }
            if (!_closed) Fire();
        });
    }

    /// <summary>Starts the countdown. While one is running, the same command ends it instead.</summary>
    public static void Toggle(int seconds, Action fire)
    {
        if (s_current is not null) { Cancel(); return; }
        s_current = new DelayedCapture(seconds, fire);
        Changed?.Invoke();
    }

    public static void Cancel(bool tell = true)
    {
        if (s_current is not { } running) return;
        running.Close();
        if (tell) Toast.Show(L.T("Delayed screenshot cancelled"), ToastKind.Info);
    }

    void Fire()
    {
        Close();
        // The bar has to be gone from the screen before that is frozen.
        Ui.After(60, _fire);
    }

    void Close()
    {
        if (_closed) return;
        _closed = true;
        if (s_current == this) s_current = null;
        _escape?.Dispose();
        _window.Close();
        Changed?.Invoke();
    }

    void MoveTo(int x, int y)
    {
        _bounds = new PixelRect(x, y, _bounds.Width, _bounds.Height);
        _window.MovePhysical(x, y);
    }

    sealed class CapsuleView(DelayedCapture owner) : Component
    {
        const float Shadow = 8, Bar = 44;
        readonly Ref<Element> _ring = new(), _root = new();
        POINT? _grab;
        PixelRect _start;

        static string Label => L.T("About to freeze the screen");
        static string Now => L.T("Freeze now");
        /// <summary>The window is as wide as its texts need.</summary>
        public Size Size { get; } = new(MathF.Ceiling(TextRendering.Layout(Label, 13, Color.White).Width + TextRendering.Layout(Now, 12, Color.White, bold: true).Width) + 150 + Shadow * 2, Bar + Shadow * 2);

        public void Repaint() => (_ring.Current as DrawingSurfaceElement)?.InvalidatePaint();

        protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
            .wait { width: 100%; height: 100%; padding: 8px; cursor: move; }
            .tb.wait-bar { width: 100%; height: 44px; padding: 0 9px; gap: 9px; border-radius: 22px; }
            .wait-ring { width: 28px; height: 28px; flex-shrink: 0; }
            .wait-text { flex: 1; min-width: 0; font-size: 13px; white-space: nowrap; }
            .tb.wait-bar .ib { border-radius: 13px; }
            """;

        protected override Node Build() => new Div
        {
            Class = "root wait " + AnnotationToolbar.Tone, Ref = _root, Children =
            [
                new Div { Class = "tb wait-bar", Children =
                [
                    new DrawingSurface(Paint) { Class = "wait-ring", Ref = _ring }, new Text(Label) { Class = "wait-text" },
                    Ui.IconButton("camera", Now, _ => owner.Fire(), css: "primary", label: Now), Ui.IconButton("close", L.T("Cancel") + " (Esc)", _ => Cancel(), css: "danger"),
                ] },
            ],
            OnPointerDown = e =>
            {
                if (e.Button != PointerButtons.Left) return;
                _root.Current?.SetPointerCapture(e.PointerId);
                (_grab, _start) = (Cursor(), owner._bounds);
            },
            OnPointerMove = _ => { if (_grab is { } from) { var at = Cursor(); owner.MoveTo(_start.X + at.X - from.X, _start.Y + at.Y - from.Y); } },
            // Pressing already cancels in other bars, but the menu that a program opens on release would then appear under it.
            OnPointerUp = e => { _root.Current?.ReleasePointerCapture(e.PointerId); _grab = null; if (e.Button == PointerButtons.Right) Cancel(); },
        };

        void Paint(DrawingSurfacePaintContext c)
        {
            var box = c.ContentBox;
            var center = box.Center;
            const float radius = 11.5f;
            float left = owner.Left, share = left / owner._seconds;
            var dc = c.DrawingContext;
            dc.StrokeRoundRect(new RoundRect(new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2), radius), Color.Parse("#8a94a666"), new Stroke(2.5f));
            if (share > 0.01f)
            {
                var path = new PathBuilder().MoveTo(new Point(center.X, center.Y - radius));
                int steps = Math.Max(2, (int)(share * 64));
                for (int i = 1; i <= steps; i++) { var (sin, cos) = MathF.SinCos(MathF.Tau * share * i / steps); path.LineTo(new Point(center.X + sin * radius, center.Y - cos * radius)); }
                dc.StrokePath(path.ToPath(), Theme.Accent, new Stroke(2.5f, StrokeCap.Round, StrokeJoin.Round));
            }
            int number = Math.Max(1, (int)MathF.Ceiling(left));
            var text = TextRendering.Layout(number.ToString(), number > 9 ? 10.5f : 12.5f, App.Config.DarkTools ? Color.Parse("#f2f5fa") : Color.Parse("#141923"), bold: true);
            text.Paint(dc, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
        }
    }
}
