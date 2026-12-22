using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>A small bar with actions next to text that was just selected with the mouse in any program.</summary>
public sealed class SelectionBar : IDisposable
{
    public static readonly IReadOnlyList<string> Actions = ["OpenLink", "OpenPath", "Translate", "Search", "Copy", "Pin", "Shelf"];

    readonly InputHook _hook;
    Window? _window;
    (int X, int Y, long Time) _down, _lastClick;
    int _version;
    PixelRect _bounds;

    public SelectionBar() => _hook = new InputHook(OnMouse);

    /// <summary>Runs on the hook thread.</summary>
    void OnMouse(MouseInput m)
    {
        if (m.Kind == MouseKind.Move) return;
        if (m.Kind == MouseKind.Down)
        {
            if (m.Button == 0) _down = (m.X, m.Y, Environment.TickCount64);
            var b = _bounds;
            if (b.Width > 0 && (m.X < b.X || m.Y < b.Y || m.X >= b.X + b.Width || m.Y >= b.Y + b.Height)) Ui.Post(Hide);
            return;
        }
        if (m.Kind == MouseKind.Wheel) { if (_bounds.Width > 0) Ui.Post(Hide); return; }
        if (m.Button != 0) return;
        long now = Environment.TickCount64;
        bool dragged = Math.Abs(m.X - _down.X) + Math.Abs(m.Y - _down.Y) > 10 && now - _down.Time > 90;
        bool twice = now - _lastClick.Time < 500 && Math.Abs(m.X - _lastClick.X) + Math.Abs(m.Y - _lastClick.Y) < 8;
        _lastClick = (m.X, m.Y, now);
        if (dragged || twice) Ui.Post(() => Ui.Run("selection", () => Check(m.X, m.Y)));
    }

    async Task Check(int x, int y)
    {
        int version = ++_version;
        if (CaptureSession.IsActive) return;
        var foreground = Win32.GetForegroundWindow();
        Win32.GetWindowThreadProcessId(foreground, out uint process);
        if (process == Environment.ProcessId) return;
        await Task.Delay(140);
        if (await SelectionReader.ReadAsync(allowClipboard: false) is not { } selection || version != _version) return;
        var text = selection.Text.Trim();
        if (text.Length is 0 or > 20_000) return;
        // Without a mouse position inside the selection the reading belongs to an older one.
        if (selection.Bounds is { } b && !b.IsEmpty && (x < b.X - 60 || x > b.X + b.Width + 60 || y < b.Y - 60 || y > b.Y + b.Height + 60)) return;
        Show(text, x, y, foreground, selection.Bounds);
    }

    public static string? PathIn(string text)
    {
        var t = text.Trim().Trim('"', '\'');
        if (t.Length is < 3 or > 260 || t.Contains('\n') || !Path.IsPathFullyQualified(t)) return null;
        // Network paths are not touched: asking for them would sign in to another computer.
        return !t.StartsWith(@"\\") && (File.Exists(t) || Directory.Exists(t)) ? t : null;
    }

    public static string? LinkIn(string text)
    {
        var t = text.Trim();
        if (t.Any(char.IsWhiteSpace) || t.Length > 2000) return null;
        if (t.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) t = "https://" + t;
        return Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u!.Host.Contains('.') ? t : null;
    }

    void Show(string text, int x, int y, nint origin, PixelRect? near)
    {
        Hide();
        var buttons = new List<(string Icon, string Tip, Action Run)>();
        foreach (var action in App.Config.SelectionBarActions)
            switch (action)
            {
                case "OpenLink" when LinkIn(text) is { } link: buttons.Add(("external", L.T("Open link"), () => ImageActions.OpenLink(link))); break;
                case "OpenPath" when PathIn(text) is { } path: buttons.Add(("folder", L.T("Show in folder"), () => ImageActions.Reveal(path))); break;
                case "Translate": buttons.Add(("translate", L.T("Translate"), () => TranslateView.Show(text, near ?? new PixelRect(x, y, 1, 1), origin))); break;
                case "Search": buttons.Add(("search", L.T("Search the web"), () => Ocr.WebSearch.Open(text))); break;
                case "Copy": buttons.Add(("copy", L.T("Copy"), () => ImageActions.CopyText(text))); break;
                case "Pin": buttons.Add(("pin", L.T("Pin to desktop"), () => App.Controller.Pins.PinText(text))); break;
                case "Shelf": buttons.Add(("shelf", L.T("Add to shelf"), () => App.Controller.AddTextToShelf(text))); break;
            }
        if (buttons.Count == 0) return;
        var d = Displays.At(x, y);
        float w = buttons.Count * 31 + 22, h = 48;
        int pw = (int)(w * d.Scale), ph = (int)(h * d.Scale), gap = (int)(10 * d.Scale);
        int px = Math.Clamp(x - pw / 2, d.WorkArea.X, d.WorkArea.X + d.WorkArea.Width - pw), py = y - ph - gap;
        if (py < d.WorkArea.Y) py = y + gap * 2;
        _bounds = new PixelRect(px, py, pw, ph);
        var window = _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Selection", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, Size = new Size(w, h), Position = new Point(px / d.Scale, py / d.Scale),
        }) { Content = new BarView(buttons, Hide) };
        window.Show();
        window.SetPhysicalBounds(_bounds);
        Ui.After(6000, () => { if (_window == window && !Contains(Win32.CursorPosition)) Hide(); });
    }

    bool Contains(POINT p) => p.X >= _bounds.X && p.Y >= _bounds.Y && p.X < _bounds.X + _bounds.Width && p.Y < _bounds.Y + _bounds.Height;

    void Hide()
    {
        _bounds = default;
        _window?.Close();
        _window = null;
    }

    public void Dispose() { _hook.Dispose(); Hide(); }

    sealed class BarView(List<(string Icon, string Tip, Action Run)> buttons, Action close) : Component
    {
        protected override string GlobalStyleSheet => Theme.Css + ".selbar { width: 100%; height: 100%; padding: 6px; } .selbar-in { width: 100%; height: 100%; display: flex; flex-direction: row; align-items: center; justify-content: center; gap: 3px; }";
        protected override Node Build() => new Div
        {
            Class = "root selbar", Children = [new Div { Class = "panel selbar-in", Children = [.. buttons.Select(b => (Node)Ui.IconButton(b.Icon, b.Tip, _ => { close(); Ui.Guard("selection", b.Run); }))] }],
        };
    }
}
