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

    /// <summary>Shows a message instead of the last one. The number of the message is for <see cref="Update"/>.</summary>
    public static int Show(string message, ToastKind kind = ToastKind.Success, Rgb? swatch = null, double? seconds = null, string? detail = null, params ToastAction[] actions)
    {
        Close();
        // Everyday messages can be turned off; errors and questions stay.
        if (App.Config.ToastSeconds <= 0 && kind is ToastKind.Success or ToastKind.Info && actions.Length == 0) return 0;
        int version = ++s_version;
        var display = Displays.UnderCursor();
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
        int w = (int)(width * display.Scale), h = (int)(height * display.Scale);
        window.SetPhysicalBounds(new PixelRect(display.WorkArea.X + (display.WorkArea.Width - w) / 2, display.WorkArea.Y + display.WorkArea.Height - h - (int)(56 * display.Scale), w, h));
        if (actions.Length == 0) window.SetClickThrough();
        window.ExcludeFromCapture();
        if (kind == ToastKind.Busy) return version;
        double shown = seconds ?? (App.Config.ToastSeconds > 0 ? App.Config.ToastSeconds : 2.3);
        Leave(actions.Length > 0 && seconds is null ? Math.Clamp(shown * 2, 5, 12) : shown);
        return version;

        // A message under the pointer stays, so that its button can be reached.
        void Leave(double after) => Ui.After((int)(after * 1000), () => { if (s_version != version) return; if (view.Hovered) Leave(1); else Close(); });
    }

    /// <summary>Changes the words of a message without flicker, unless another one has taken its place.</summary>
    public static void Update(int version, string message) { if (version == s_version) s_view?.Update(message); }

    public static void Close()
    {
        s_window?.Close();
        (s_window, s_view) = (null, null);
    }

    sealed class ToastView(string message, ToastKind kind, Rgb? swatch, string? detail, ToastAction[] actions) : Component
    {
        string _message = message;
        public bool Hovered { get; private set; }
        public void Update(string text) { _message = text; Invalidate(); }

        protected override string GlobalStyleSheet => Theme.Css + """
            .toast { width: 100%; height: 100%; padding: 0 14px; display: flex; flex-direction: row; align-items: center; justify-content: center; gap: 9px; border-radius: 12px; }
            .toast-text { font-size: 13px; max-width: 520px; }
            .toast-detail { font-size: 11.500px; max-width: 520px; color: #aab3c4; }
            .toast-button { height: 30px; padding: 0 13px; border-radius: 7px; display: flex; align-items: center; font-size: 13px; font-weight: 600; color: #ffffff; background-color: #0c6ef3; cursor: pointer; flex-shrink: 0; }
            .toast-button:hover { background-color: #2f85f7; }
            """;
        protected override Node Build()
        {
            var (icon, color) = kind switch { ToastKind.Error => ("close", "#f87171"), ToastKind.Info => ("info", "#7db2ff"), ToastKind.Busy => ("retry", "#7db2ff"), _ => ("check", "#4ade80") };
            return new Div
            {
                Class = "root", OnPointerEnter = _ => Hovered = true, OnPointerLeave = _ => Hovered = false, Children = [new Div { Class = "panel toast", Children =
                [
                    new Div { Style = $"color:{color}", Children = [Icons.Get(icon)] },
                    .. swatch is { } c ? [new Div { Style = $"width:16px;height:16px;border-radius:4px;border:1px solid #ffffff66;background-color:{c.Format(ColorCopyFormat.Hex)}" }] : Array.Empty<Node>(),
                    detail is null ? new Text(_message) { Class = "toast-text" } : new Div { Children = [new Text(_message) { Class = "toast-text" }, new Text(detail) { Class = "toast-detail" }] },
                    .. actions.Select(a => new Div { Class = "toast-button", Role = Role.Button, AriaLabel = a.Label, Children = [new Text(a.Label)], OnClick = _ => { Close(); a.Run(); } }),
                    .. actions.Length > 0 ? [Ui.IconButton("close", L.T("Close"), _ => Close())] : Array.Empty<Node>(),
                ] }],
            };
        }
    }
}
