using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Services;

public enum ToastKind { Success, Info, Error, Busy }

/// <summary>A button in a message.</summary>
public sealed record ToastAction(string Label, Action Run);

/// <summary>One short message at the bottom of the screen under the cursor. It never takes the focus.</summary>
public static class Toast
{
    static Window? s_window;
    static ToastView? s_view;
    static int s_version;
    /// <summary>Puts the message where it belongs, once more when something else has taken the place.</summary>
    static Action? s_settle;

    /// <summary>Where the last message is, in pixels.</summary>
    internal static PixelRect Bounds { get; private set; }

    /// <summary>The number of the message on the screen, 0 when there is none.</summary>
    internal static int Current => s_window is { IsClosed: false } ? s_version : 0;

    /// <summary>Shows a message instead of the last one. The number of the message is for <see cref="Update"/>.</summary>
    public static int Show(string message, ToastKind kind = ToastKind.Success, Rgb? swatch = null, double? seconds = null, string? detail = null, params ToastAction[] actions)
    {
        Close();
        // Everyday messages can be turned off; errors and questions stay.
        if (App.Config.ToastSeconds <= 0 && (kind == ToastKind.Success || kind == ToastKind.Info && actions.Length == 0)) return 0;
        int version = ++s_version;
        var pointer = Win32.CursorPosition;
        var display = Displays.At(pointer.X, pointer.Y);
        var view = s_view = new ToastView(message, kind, swatch, detail, actions);
        var text = TextRendering.Layout(message, 13, Color.White, maxWidth: 520);
        var second = detail is null ? null : TextRendering.Layout(detail, 11.5f, Color.White, maxWidth: 520);
        float buttons = actions.Sum(a => TextRendering.Layout(a.Label, 13, Color.White, bold: true).Width + 34) + (actions.Length > 0 ? 36 : 0);
        float width = Math.Clamp(MathF.Max(text.Width, second?.Width ?? 0) + (swatch is null ? 62 : 86) + (kind == ToastKind.Busy && actions.Length > 0 ? 40 : 0) + buttons, 120, 860);
        float height = MathF.Max(30 + text.Height + (second?.Height ?? 0), actions.Length > 0 ? 50 : 0);
        var window = s_window = new Window(new WindowOptions
        {
            Title = "OpenMSnip", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false,
            ShowActivated = false, CanActivate = false, Resizable = false, Size = new Size(width, height), InputRegion = actions.Length > 0 ? null : WindowInputRegion.Empty,
            Position = new Point(display.Bounds.X / display.Scale, display.Bounds.Y / display.Scale),
        }) { Content = view };
        window.Show();
        s_settle = () => window.SetPhysicalBounds(Bounds = Place(display, (int)(width * display.Scale), (int)(height * display.Scale), swatch is null ? null : (pointer.X, pointer.Y), MainBar.Taken));
        s_settle();
        if (actions.Length == 0) window.SetClickThrough();
        window.LeaveOut();
        if (kind == ToastKind.Busy) return version;
        double shown = seconds ?? (App.Config.ToastSeconds > 0 ? App.Config.ToastSeconds : 2.3);
        Leave(actions.Length > 0 && seconds is null ? Math.Clamp(shown * 2, 5, 12) : shown);
        return version;

        // A message under the pointer stays, so that its button can be reached.
        void Leave(double after) => Ui.After((int)(after * 1000), () => { if (s_version != version) return; if (view.Hovered) Leave(1); else Close(); });
    }

    /// <summary>
    /// At the bottom of the display, or beside the point where the user is looking, such as that of a picked colour.
    /// The toolbar stands at the bottom too, and a message must not lie on its buttons: then it is above the toolbar.
    /// </summary>
    internal static PixelRect Place(Display display, int width, int height, (int X, int Y)? near, PixelRect? toolbar = null)
    {
        var area = display.WorkArea;
        if (near is { } p) return BarPlacement.Place(p.X, p.Y, null, width, height, area, display.Scale);
        var place = new PixelRect(area.X + (area.Width - width) / 2, area.Y + area.Height - height - (int)(56 * display.Scale), width, height);
        if (toolbar is not { } bar || place.X >= bar.Right || place.Right <= bar.X || place.Y >= bar.Bottom || place.Bottom <= bar.Y) return place;
        // The name of a button appears between them.
        int gap = (int)(20 * display.Scale), above = bar.Y - gap - height;
        return new(place.X, above >= area.Y ? above : bar.Bottom + gap, width, height);
    }

    /// <summary>The toolbar has come to the screen, maybe where a message is.</summary>
    internal static void MakeRoom() => s_settle?.Invoke();

    /// <summary>Changes the words of a message without flicker, unless another one has taken its place.</summary>
    public static void Update(int version, string message) { if (version == s_version) s_view?.Update(message); }

    public static void Close()
    {
        s_window?.Close();
        (s_window, s_view, s_settle) = (null, null, null);
    }

    sealed class ToastView(string message, ToastKind kind, Rgb? swatch, string? detail, ToastAction[] actions) : Component
    {
        string _message = message;
        public bool Hovered { get; private set; }
        public void Update(string text) { _message = text; Invalidate(); }

        protected override string GlobalStyleSheet => Theme.Css + """
            .toast { width: 100%; height: 100%; padding: 0 14px; display: flex; flex-direction: row; align-items: center; justify-content: center; gap: 9px; border-radius: 12px; }
            .toast-icon { color: #4ade80; }
            .toast-icon.quiet { color: #7db2ff; }
            .toast-icon.error { color: #f87171; }
            .toast-swatch { width: 16px; height: 16px; border-radius: 4px; border: 1px solid #ffffff66; }
            .toast-text { font-size: 13px; max-width: 520px; }
            .toast-detail { font-size: 11.500px; max-width: 520px; color: #aab3c4; }
            .toast-button { height: 30px; padding: 0 13px; border-radius: 7px; display: flex; align-items: center; font-size: 13px; font-weight: 600; color: #ffffff; background-color: #0c6ef3; cursor: pointer; flex-shrink: 0; }
            .toast-button:hover { background-color: #2f85f7; }
            """;
        protected override Node Build()
        {
            var icon = kind switch { ToastKind.Error => "close", ToastKind.Info => "info", ToastKind.Busy => "retry", _ => "check" };
            return new Div
            {
                Class = "root", OnPointerEnter = _ => Hovered = true, OnPointerLeave = _ => Hovered = false, Children = [new Div { Class = "panel toast", Children =
                [
                    new Div { Class = ClassValue.Cx("toast-icon", ("error", kind == ToastKind.Error), ("quiet", kind is ToastKind.Info or ToastKind.Busy)), Children = [Icons.Get(icon)] },
                    // Only the colour itself cannot be a class.
                    .. swatch is { } c ? [new Div { Class = "toast-swatch", Style = $"background-color:{c.Format(ColorCopyFormat.Hex)}" }] : Array.Empty<Node>(),
                    detail is null ? new Text(_message) { Class = "toast-text" } : new Div { Children = [new Text(_message) { Class = "toast-text" }, new Text(detail) { Class = "toast-detail" }] },
                    .. actions.Select(a => new Div { Class = "toast-button", Role = Role.Button, AriaLabel = a.Label, Children = [new Text(a.Label)], OnClick = _ => { Close(); a.Run(); } }),
                    .. actions.Length > 0 ? [Ui.IconButton("close", L.T("Close"), _ => Close())] : Array.Empty<Node>(),
                ] }],
            };
        }
    }
}
