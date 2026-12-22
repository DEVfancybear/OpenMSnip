using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Pins;

public sealed class PinManager
{
    /// <summary>Each pin holds a whole picture in memory.</summary>
    public const int MaxPins = 20;

    readonly List<PinWindow> _pins = [];
    /// <summary>Each closed pin still holds a whole picture, so there are only a few, the newest one last.</summary>
    const int MaxClosed = 10;
    readonly List<(PinContent Content, PixelRect Bounds)> _closed = [];
    bool _hidden, _discarding;
    /// <summary>Counts pins without a place of their own, which stand a step beside the one before.</summary>
    int _placed;

    public PinManager() => Bar = new PinBar(this);

    internal PinBar Bar { get; }
    public int Count => _pins.Count;
    internal IReadOnlyList<PinWindow> All => _pins;
    public bool Hidden => _hidden;
    public int ClickThroughCount => _pins.Count(p => p.ClickThrough);
    public bool CanReopen => _closed.Count > 0;
    /// <summary>The number of pins or their state has changed, which the tray menu shows.</summary>
    public event Action? Changed;

    /// <summary>Pins at the captured place when a region is given, otherwise in the middle of the display with the pointer.</summary>
    public PinWindow Pin(Bitmap image, float scale, PixelRect? region = null, string? text = null, Bitmap? original = null) => Pin(new PinContent(image, scale, text, original), region);

    PinWindow Pin(PinContent content, PixelRect? region)
    {
        if (_hidden) ShowAll();
        if (_pins.Count >= MaxPins)
        {
            _pins[0].Close();
            Toast.Show(L.T("There can be {0} pins. The oldest one was closed", MaxPins), ToastKind.Info, actions: new ToastAction(L.T("Reopen"), ReopenLast));
        }
        if (_pins.Count == 0) _placed = 0;
        var pin = new PinWindow(this, content, region ?? Middle(content));
        _pins.Add(pin);
        Changed?.Invoke();
        return pin;
    }

    PixelRect Middle(PinContent content)
    {
        var d = Displays.UnderCursor();
        var size = content.LogicalSize;
        return PinGeometry.Fitted(new PixelSize(Math.Max(1, (int)MathF.Round(size.Width * d.Scale)), Math.Max(1, (int)MathF.Round(size.Height * d.Scale))), d.WorkArea, d.Scale, _placed++);
    }

    /// <summary>Pins a picture file. The file itself is copied later when it moves, because a picture would stand still.</summary>
    public async Task<PinWindow?> PinFileAsync(string path)
    {
        if (await ImageActions.LoadAsync(path) is not { } image) return null;
        return Pin(new PinContent(image, Displays.UnderCursor().Scale) { File = Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase) ? path : null }, null);
    }

    /// <summary>Pins whatever the clipboard holds: an image, image files, a color or text.</summary>
    public async Task<bool> PinClipboardAsync()
    {
        var clipboard = Application.Current!.Platform.Clipboard;
        // A copied file comes first: programs that copy an animated GIF add a still picture of it.
        var files = await clipboard.GetFilesAsync();
        bool any = false;
        foreach (var file in files.Take(12)) any |= await PinFileAsync(file.Path) is not null;
        if (any) return true;
        if (await clipboard.GetImageAsync() is { } image) { Pin(image, Displays.UnderCursor().Scale); return true; }
        var text = await clipboard.GetTextAsync();
        if (string.IsNullOrWhiteSpace(text)) return false;
        PinText(text);
        return true;
    }

    public void PinText(string text)
    {
        float scale = Displays.UnderCursor().Scale;
        Pin(ColorFormats.TryParse(text, out var color) ? NoteCard.ForColor(color, scale) : NoteCard.ForText(text, scale), scale, text: text.Trim());
    }

    /// <summary>The light around all pins, also remembered for later ones.</summary>
    public void SetGlow(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        if (percent == App.Config.PinGlow) return;
        App.Config.PinGlow = percent;
        App.SaveConfig();
        foreach (var p in _pins) p.View.Refresh();
        Settings.SettingsView.PinGlowChanged();
    }

    internal void OnClosed(PinWindow pin)
    {
        Bar.Hide(pin);
        _pins.Remove(pin);
        if (_pins.Count == 0) { _hidden = false; Bar.Close(); }
        if (_discarding) return;
        if (_closed.Count == MaxClosed) _closed.RemoveAt(0);
        _closed.Add((pin.Content, pin.ImageBounds));
        Changed?.Invoke();
    }

    public void ReopenLast()
    {
        if (_closed is not [.., var (content, bounds)]) { Toast.Show(L.T("No pin was closed"), ToastKind.Info); return; }
        _closed.RemoveAt(_closed.Count - 1);
        if (_hidden) ShowAll();
        _pins.Add(new PinWindow(this, content, bounds));
        Changed?.Invoke();
    }

    public void ToggleAll()
    {
        if (_pins.Count == 0) { Toast.Show(L.T("There are no pins"), ToastKind.Info); return; }
        if (_hidden) { ShowAll(); Toast.Show(L.T("Pins are shown ({0})", _pins.Count)); return; }
        _hidden = true;
        Bar.Hide();
        foreach (var p in _pins) { p.View.LeaveTools(); p.Window.Hide(); }
        Toast.Show(L.T("Pins are hidden ({0})", _pins.Count), ToastKind.Info, actions: new ToastAction(L.T("Show"), ToggleAll));
        Changed?.Invoke();
    }

    void ShowAll()
    {
        _hidden = false;
        foreach (var p in _pins) p.Window.Show();
        Changed?.Invoke();
    }

    public void DisableClickThrough()
    {
        int count = ClickThroughCount;
        foreach (var p in _pins) p.SetClickThrough(false);
        Toast.Show(count == 0 ? L.T("No pin lets clicks through") : L.T("Click through is off ({0})", count), count == 0 ? ToastKind.Info : ToastKind.Success);
    }

    internal void Notify() => Changed?.Invoke();
    public void CloseAll(PinWindow? except = null) { foreach (var p in (PinWindow[])[.. _pins]) if (p != except) p.Close(); }
    public void Shutdown() { _discarding = true; CloseAll(); Bar.Close(); }
}
