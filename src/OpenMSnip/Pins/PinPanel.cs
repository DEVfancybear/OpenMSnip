using System.Globalization;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Pins;

/// <summary>
/// The tools for drawing on a pin or cropping it, in a window of their own: below the pin, above it or inside, wherever there is room.
/// The window never takes the keyboard, which stays with the pin.
/// </summary>
sealed class PinPanel : Component
{
    const float Shadow = 8;

    readonly PinWindow _pin;
    readonly Func<IReadOnlyList<Node>> _rows;
    readonly Ref<Element> _box = new(), _grip = new();
    readonly Window _window;
    Size _size = new(520, 80);
    bool _measured, _above;
    (int X, int Y)? _moved;
    (POINT Pointer, PixelRect Bar)? _grab;

    /// <param name="rows">The main bar and, when there is one, the row that belongs to it.</param>
    public PinPanel(PinWindow pin, Func<IReadOnlyList<Node>> rows)
    {
        (_pin, _rows) = (pin, rows);
        var (r, scale) = (pin.ImageBounds, pin.Display.Scale);
        _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Pin Tools", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, CornerPreference = WindowCornerPreference.None, Position = new Point(r.X / scale, r.Bottom / scale), Size = new Size(_size.Width + Shadow * 2, _size.Height + Shadow * 2),
        }) { Content = this };
        _window.Show();
        _window.ExcludeFromCapture();
        Place();
    }

    public void Refresh() => Invalidate();
    public void Close() { Tip.Hide(); _window.Close(); }
    public void Raise() => _window.BringToTop();
    public void Hint(string? text) { if (text is null) Tip.Hide(); else Tip.Show(text, Outer(Bar()), _pin.Display); }

    PixelRect Bar()
    {
        var display = _pin.Display;
        float s = display.Scale;
        var size = new PixelSize((int)MathF.Ceiling(_size.Width * s), (int)MathF.Ceiling(_size.Height * s));
        return _moved is { } at ? PinGeometry.Inside(new PixelRect(at.X, at.Y, size.Width, size.Height), Displays.At(at.X + size.Width / 2, at.Y + size.Height / 2).WorkArea, (int)(6 * s))
            : PinGeometry.EditorBar(_pin.ImageBounds, size, display.WorkArea, s);
    }

    PixelRect Outer(PixelRect bar) { int m = (int)MathF.Round(Shadow * _pin.Display.Scale); return new PixelRect(bar.X - m, bar.Y - m, bar.Width + m * 2, bar.Height + m * 2); }

    public void Place()
    {
        var bar = Bar();
        _window.Place(Outer(bar), _pin.Display.Scale);
        // The main bar stays next to the pin.
        bool above = bar.Bottom <= _pin.ImageBounds.Y;
        if (above != _above) { _above = above; Invalidate(); }
    }

    /// <summary>The window follows the size of its content, which is known after the layout.</summary>
    void Measure()
    {
        if (_window.IsClosed || _box.Current is not { IsAttached: true } box) return;
        var size = box.GetBoundingClientRect().Size;
        if (size.Width < 1 || _measured && size == _size) return;
        (_size, _measured) = (size, true);
        Place();
        Invalidate();
    }

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .pp-rows { position: absolute; left: 8px; top: 8px; display: flex; flex-direction: column; gap: 4px; align-items: center; }
        .pp-rows .tb { box-shadow: 0 2px 7px #0a142940; }
        .pp-rows .tb .tb { height: auto; padding: 0; border-width: 0; background-image: none; box-shadow: none; }
        .pp-tools { display: flex; flex-direction: row; align-items: center; gap: 2px; }
        .pp-wait { opacity: 0; }
        """;

    protected override Node Build()
    {
        Ui.After(15, Measure);
        var rows = _rows();
        var main = new Div
        {
            Class = "tb", Children =
            [
                new Div
                {
                    Class = "grip", Ref = _grip, AriaLabel = L.T("Move the tool bar"), Children = [Icons.Get("grip", 14)],
                    OnPointerDown = e => { if (e.Button != PointerButtons.Left) return; _grab = (Win32.CursorPosition, Bar()); _grip.Current?.SetPointerCapture(e.PointerId); },
                    OnPointerMove = _ =>
                    {
                        if (_grab is not { } from) return;
                        var now = Win32.CursorPosition;
                        _moved = (from.Bar.X + now.X - from.Pointer.X, from.Bar.Y + now.Y - from.Pointer.Y);
                        Place();
                    },
                    OnPointerUp = e => { _grab = null; _grip.Current?.ReleasePointerCapture(e.PointerId); }, OnPointerCancel = _ => _grab = null,
                },
                rows[0],
            ],
        };
        Node[] all = [main, .. rows.Skip(1)];
        if (_above) all.Reverse();
        return new Div
        {
            Class = "root " + AnnotationToolbar.Tone,
            Children = [new Div { Class = _measured ? "pp-rows" : "pp-rows pp-wait", Ref = _box, Style = string.Create(CultureInfo.InvariantCulture, $"left:{Shadow}px;top:{Shadow}px"), Children = [.. all] }],
        };
    }
}
