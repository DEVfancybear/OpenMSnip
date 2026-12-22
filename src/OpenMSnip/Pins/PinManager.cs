using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Pins;

public sealed class PinManager
{
    readonly List<PinWindow> _pins = [];
    readonly Stack<(PinContent Content, PixelRect Bounds)> _closed = new();
    bool _hidden, _discarding;

    public int Count => _pins.Count;
    internal IReadOnlyList<PinWindow> All => _pins;
    public bool Hidden => _hidden;
    public int ClickThroughCount => _pins.Count(p => p.ClickThrough);
    /// <summary>Number, visibility or click through of the pins changed.</summary>
    public event Action? Changed;
    internal void Notify() => Changed?.Invoke();
    public bool CanReopen => _closed.Count > 0;

    /// <summary>Pins at the captured place when a region is given, otherwise near the cursor.</summary>
    public PinWindow Pin(Bitmap image, float scale, PixelRect? region = null, string? text = null, Bitmap? original = null)
    {
        ShowAll();
        var content = new PinContent(image, scale, text, original);
        var pin = new PinWindow(this, content, region ?? NearCursor(content));
        _pins.Add(pin);
        Notify();
        return pin;
    }

    static PixelRect NearCursor(PinContent content)
    {
        var d = Displays.UnderCursor();
        var c = Win32.CursorPosition;
        float fit = MathF.Min(1, MathF.Min(d.WorkArea.Width * 0.8f / (content.LogicalSize.Width * d.Scale), d.WorkArea.Height * 0.8f / (content.LogicalSize.Height * d.Scale)));
        int w = Math.Max(1, (int)(content.LogicalSize.Width * d.Scale * fit)), h = Math.Max(1, (int)(content.LogicalSize.Height * d.Scale * fit));
        int x = Math.Clamp(c.X - w / 2, d.WorkArea.X, Math.Max(d.WorkArea.X, d.WorkArea.X + d.WorkArea.Width - w)), y = Math.Clamp(c.Y - h / 2, d.WorkArea.Y, Math.Max(d.WorkArea.Y, d.WorkArea.Y + d.WorkArea.Height - h));
        return new PixelRect(x, y, w, h);
    }

    /// <summary>Pins whatever the clipboard holds: an image, image files, a color or text.</summary>
    public async Task<bool> PinClipboardAsync()
    {
        var clipboard = Application.Current!.Platform.Clipboard;
        float scale = Displays.UnderCursor().Scale;
        if (await clipboard.GetImageAsync() is { } image) { Pin(image, scale); return true; }
        var files = await clipboard.GetFilesAsync();
        bool any = false;
        foreach (var file in files.Take(12)) if (await ImageActions.LoadAsync(file.Path) is { } loaded) { Pin(loaded, scale); any = true; }
        if (any) return true;
        var text = await clipboard.GetTextAsync();
        if (string.IsNullOrWhiteSpace(text)) return false;
        PinText(text);
        return true;
    }

    public void PinText(string text)
    {
        float scale = Displays.UnderCursor().Scale;
        Pin(ColorFormats.TryParse(text, out var color) ? RenderColor(color, scale) : RenderText(text.Trim(), scale), scale, text: text.Trim());
    }

    static Bitmap RenderText(string text, float scale)
    {
        if (text.Length > 6000) text = text[..6000] + "…";
        var layout = TextRendering.Layout(text.ReplaceLineEndings("\n"), 14, Color.Parse("#e8eaf0"), maxWidth: 560);
        var size = new Size(MathF.Ceiling(layout.Width) + 32, MathF.Ceiling(layout.Height) + 26);
        return Pixels.Render(new PixelSize((int)(size.Width * scale), (int)(size.Height * scale)), scale, dc => layout.Paint(dc, new Point(16, 13)), Color.Parse("#1f232b"));
    }

    static Bitmap RenderColor(Rgb color, float scale) => Pixels.Render(new PixelSize((int)(190 * scale), (int)(120 * scale)), scale, dc =>
    {
        var ink = color.Luma > 150 ? Color.Parse("#15171c") : Color.White;
        TextRendering.Layout(color.Format(ColorCopyFormat.Hex), 20, ink, bold: true).Paint(dc, new Point(16, 40));
        TextRendering.Layout(color.Format(ColorCopyFormat.Rgb), 12, ink).Paint(dc, new Point(16, 72));
        TextRendering.Layout(color.Format(ColorCopyFormat.Hsl), 12, ink).Paint(dc, new Point(16, 90));
    }, color.ToColor());

    internal void OnClosed(PinWindow pin)
    {
        _pins.Remove(pin);
        if (_discarding) return;
        _closed.Push((pin.Content, pin.ImageBounds));
        Notify();
        // Keep a few closed pins only: each one holds a full image in memory.
        if (_closed.Count > 10) { var keep = _closed.Take(10).Reverse().ToList(); _closed.Clear(); foreach (var k in keep) _closed.Push(k); }
    }

    public void ReopenLast()
    {
        if (!_closed.TryPop(out var last)) return;
        _pins.Add(new PinWindow(this, last.Content, last.Bounds));
        Notify();
    }

    public void ToggleAll() { if (_hidden) ShowAll(); else HideAll(); }

    void HideAll()
    {
        if (_pins.Count == 0) return;
        _hidden = true;
        foreach (var p in _pins) p.Window.Hide();
        Notify();
    }

    void ShowAll()
    {
        if (!_hidden) return;
        _hidden = false;
        foreach (var p in _pins) p.Window.Show();
        Notify();
    }

    public void DisableClickThrough() { foreach (var p in _pins.Where(p => p.ClickThrough)) p.SetClickThrough(false); }
    public void CloseAll(PinWindow? except = null) { foreach (var p in _pins.Where(p => p != except).ToList()) p.Close(); }
    public void Shutdown() { _discarding = true; CloseAll(); }
}
