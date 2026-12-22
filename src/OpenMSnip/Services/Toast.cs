using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Services;

public enum ToastKind { Success, Info, Error, Busy }

/// <summary>One short message at the bottom of the screen under the cursor. It never takes the focus.</summary>
public static class Toast
{
    static Window? s_window;
    static int s_version;

    public static void Show(string message, ToastKind kind = ToastKind.Success, Rgb? swatch = null, double? seconds = null)
    {
        Close();
        int version = ++s_version;
        var display = Displays.UnderCursor();
        var view = new ToastView(message, kind, swatch);
        float width = Math.Clamp(TextRendering.Layout(message, 13, Color.White, maxWidth: 520).Width + (swatch is null ? 62 : 86), 120, 600);
        float height = 30 + TextRendering.Layout(message, 13, Color.White, maxWidth: 520).Height;
        var window = s_window = new Window(new WindowOptions
        {
            Title = "OpenMSnip", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false,
            ShowActivated = false, CanActivate = false, Resizable = false, Size = new Size(width, height), InputRegion = WindowInputRegion.Empty,
            Position = new Point(display.Bounds.X / display.Scale, display.Bounds.Y / display.Scale),
        }) { Content = view };
        window.Show();
        int w = (int)(width * display.Scale), h = (int)(height * display.Scale);
        window.SetPhysicalBounds(new PixelRect(display.WorkArea.X + (display.WorkArea.Width - w) / 2, display.WorkArea.Y + display.WorkArea.Height - h - (int)(56 * display.Scale), w, h));
        window.SetClickThrough();
        window.ExcludeFromCapture();
        if (kind == ToastKind.Busy) return;
        Ui.After((int)((seconds ?? App.Config.ToastSeconds) * 1000), () => { if (s_version == version) Close(); });
    }

    public static void Close()
    {
        s_window?.Close();
        s_window = null;
    }

    sealed class ToastView(string message, ToastKind kind, Rgb? swatch) : Component
    {
        protected override string GlobalStyleSheet => Theme.Css + """
            .toast { width: 100%; height: 100%; padding: 0 14px; display: flex; flex-direction: row; align-items: center; justify-content: center; gap: 9px; border-radius: 12px; }
            .toast-text { font-size: 13px; max-width: 520px; }
            """;
        protected override Node Build()
        {
            var (icon, color) = kind switch { ToastKind.Error => ("close", "#f87171"), ToastKind.Info => ("info", "#7db2ff"), ToastKind.Busy => ("retry", "#7db2ff"), _ => ("check", "#4ade80") };
            return new Div
            {
                Class = "root", Children = [new Div { Class = "panel toast", Children =
                [
                    new Div { Style = $"color:{color}", Children = [Icons.Get(icon)] },
                    .. swatch is { } c ? [new Div { Style = $"width:16px;height:16px;border-radius:4px;border:1px solid #ffffff66;background-color:{c.Format(ColorCopyFormat.Hex)}" }] : Array.Empty<Node>(),
                    new Text(message) { Class = "toast-text" },
                ] }],
            };
        }
    }
}
