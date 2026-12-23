using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Pins;

/// <summary>
/// The buttons that appear next to a pin while the pointer is on it. One window serves all pins. It is no part of the pin:
/// a larger window would take the clicks meant for what lies around the pin.
/// </summary>
sealed class PinBar : Component
{
    /// <summary>Room for the shadow. It is small, so that the bar does not cover the border that resizes the pin.</summary>
    const float Shadow = 3;
    static readonly Size s_size = new(265, 30);

    readonly PinManager _manager;
    Window? _window;
    PinWindow? _pin;
    int _version;
    (POINT Pointer, PixelRect Pin)? _grab;
    readonly Ref<Element> _grip = new();

    public PinBar(PinManager manager) => _manager = manager;

    public bool IsShown(PinWindow pin) => _pin == pin;

    /// <summary>The pointer is on a pin or on the bar.</summary>
    public void Enter(PinWindow pin)
    {
        _version++;
        if (_pin == pin || pin.ClickThrough || pin.View.IsBusy || pin.Window.IsClosed) return;
        _pin = pin;
        if (_window is { IsClosed: false } open) { Follow(pin); open.ShowAgain(); }
        else
        {
            var (bounds, scale) = Bounds(pin);
            _window = new Window(new WindowOptions
            {
                Title = "OpenMSnip Pin Bar", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
                Resizable = false, CornerPreference = WindowCornerPreference.None, Position = new Point(bounds.X / scale, bounds.Y / scale), Size = new Size(bounds.Width / scale, bounds.Height / scale),
            }) { Content = this };
            _window.Closed += _ => { _window = null; _pin = null; Tip.Hide(); };
            _window.Show();
            // The bar is no part of the picture that somebody may want to capture.
            _window.ExcludeFromCapture();
            Follow(pin);
        }
        Raise(pin);
        Invalidate();
    }

    /// <summary>The way from the pin to the bar crosses a gap, so the bar waits a moment.</summary>
    public void Leave()
    {
        int version = ++_version;
        Ui.After(240, () => { if (version == _version && _grab is null) Hide(); });
    }

    public void Hide(PinWindow? pin = null)
    {
        if (_pin is null || pin is not null && pin != _pin) return;
        (_pin, _grab) = (null, null);
        _version++;
        Tip.Hide();
        // Without pins the window goes away for good.
        if (_manager.Count == 0) Close(); else _window?.Hide();
    }

    public void Close() => _window?.Close();

    static (PixelRect Bounds, float Scale) Bounds(PinWindow pin)
    {
        var display = pin.Display;
        float s = display.Scale;
        int shadow = (int)MathF.Round(Shadow * s);
        var r = PinGeometry.HoverBar(pin.ImageBounds, new PixelSize((int)MathF.Round(s_size.Width * s), (int)MathF.Round(s_size.Height * s)), display.WorkArea, s);
        return (new PixelRect(r.X - shadow, r.Y - shadow, r.Width + shadow * 2, r.Height + shadow * 2), s);
    }

    public void Follow(PinWindow pin)
    {
        if (_pin != pin || _window is null) return;
        var (bounds, scale) = Bounds(pin);
        _window.Place(bounds, scale);
    }

    public void Raise(PinWindow pin) { if (_pin == pin) _window?.BringToTop(); }

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .pb { padding: 3px; }
        .pb .tb { width: 100%; height: 100%; padding: 0 4px; gap: 1px; border-radius: 8px; box-shadow: 0 1px 3px #0a142959; }
        .pb .tb .ib { min-width: 26px; width: 26px; height: 24px; padding: 0; }
        .pb .grip { width: 15px; height: 100%; opacity: 1; }
        """;

    protected override Node Build()
    {
        if (_pin is not { } pin) return new Div { Class = "root" };
        void Hint(string? text) { if (text is null) Tip.Hide(); else if (_window is { } w) Tip.Show(text, Bounds(pin).Bounds, pin.Display); }
        void Do(Action action) { Tip.Hide(); action(); }
        bool text = pin.Content.Text is not null && pin.Content.Original is null;
        return new Div
        {
            Class = "root pb " + AnnotationToolbar.Tone, OnPointerEnter = _ => Enter(pin), OnPointerMove = _ => _version++, OnPointerLeave = _ => Leave(),
            Children = [new Div { Class = "tb", Children =
            [
                new Div
                {
                    Class = "grip", Ref = _grip, AriaLabel = L.T("Move the pin"), Children = [Icons.Get("grip", 14)], OnPointerEnter = _ => Hint(L.T("Move the pin")), OnPointerLeave = _ => Hint(null),
                    OnPointerDown = e =>
                    {
                        if (e.Button != PointerButtons.Left) return;
                        Tip.Hide();
                        _grab = (Win32.CursorPosition, pin.ImageBounds);
                        _grip.Current?.SetPointerCapture(e.PointerId);
                    },
                    OnPointerMove = e =>
                    {
                        if (_grab is not { } from) return;
                        var now = Win32.CursorPosition;
                        pin.DragTo(from.Pin.X + now.X - from.Pointer.X, from.Pin.Y + now.Y - from.Pointer.Y, snap: !e.Modifiers.Has(KeyModifiers.Alt));
                    },
                    OnPointerUp = e => { _grab = null; _grip.Current?.ReleasePointerCapture(e.PointerId); }, OnPointerCancel = _ => _grab = null,
                },
                Ui.IconButton("pen", L.T("Draw on this pin") + " (E)", _ => Do(pin.View.BeginEdit), hover: Hint),
                Ui.IconButton("crop", L.T("Crop") + " (C)", _ => Do(pin.View.BeginCrop), hover: Hint),
                Ui.IconButton("ocr", L.T("Recognize text") + " (T)", _ => Do(pin.Recognize), hover: Hint),
                Ui.IconButton("translate", L.T("Translate") + " (Y)", _ => Do(pin.Translate), hover: Hint),
                AnnotationToolbar.Separator(),
                Ui.IconButton("copy", (text ? L.T("Copy text") : L.T("Copy")) + " (Ctrl+C)", _ => Do(pin.Copy), hover: Hint),
                Ui.IconButton("save", L.T("Save") + " (Ctrl+S, Shift: " + L.T("save as") + ")", e => { bool choose = e.Modifiers.Has(KeyModifiers.Shift); Do(() => pin.Save(choose)); }, hover: Hint),
                Ui.IconButton("more", L.T("More: zoom, rotate, opacity, click through…"), _ => Do(pin.ShowMenu), hover: Hint),
                Ui.IconButton("close", L.T("Close") + " (Esc)", _ => Do(pin.Close), hover: Hint, css: "danger"),
            ] }],
        };
    }
}

/// <summary>Names the button under the pointer in a small window next to a bar, because the windows of bars have no room for it.</summary>
static class Tip
{
    static Window? s_window;
    static int s_version;

    /// <param name="near">The window of the bar in physical pixels. The tip stands above it, or below it at the top of the display.</param>
    public static void Show(string text, PixelRect near, Display display)
    {
        // After the first tip, the others follow the pointer without waiting.
        int version = ++s_version, wait = s_window is null ? 400 : 0;
        Close();
        Ui.After(wait, () => { if (version == s_version) Open(text, near, display); });
    }

    public static void Hide()
    {
        int version = ++s_version;
        Ui.After(60, () => { if (version == s_version) Close(); });
    }

    static void Close() { s_window?.Close(); s_window = null; }

    static void Open(string text, PixelRect near, Display display)
    {
        Close();
        float s = display.Scale;
        var size = new Size(MathF.Ceiling(TextRendering.Layout(text, 12, Color.White).Width) + 20, 24);
        int w = (int)MathF.Round(size.Width * s), h = (int)MathF.Round(size.Height * s), gap = (int)MathF.Round(2 * s);
        int y = near.Y - h - gap >= display.WorkArea.Y ? near.Y - h - gap : near.Bottom + gap;
        var bounds = PinGeometry.Inside(new PixelRect(near.X + (near.Width - w) / 2, y, w, h), display.WorkArea, gap);
        var window = s_window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Tip", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false, Resizable = false,
            CornerPreference = WindowCornerPreference.None, InputRegion = WindowInputRegion.Empty, Position = new Point(bounds.X / s, bounds.Y / s), Size = size,
        }) { Content = new TipView(text) };
        window.Show();
        window.Place(bounds, s);
        window.SetClickThrough();
        window.ExcludeFromCapture();
    }

    sealed class TipView(string text) : Component
    {
        protected override string GlobalStyleSheet => Theme.Css + ".tip { width: 100%; height: 100%; display: flex; align-items: center; justify-content: center; font-size: 12px; white-space: nowrap; color: #ffffff; background-color: #1b1f27f5; border: 1px solid #ffffff26; border-radius: 6px; }";
        protected override Node Build() => new Div { Class = "root", Children = [new Div { Class = "tip", Children = [new Text(text)] }] };
    }
}
