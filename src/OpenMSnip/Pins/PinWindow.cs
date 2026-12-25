using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Pins;

/// <summary>Content of a pin. Text pins keep their text so that it can be copied again.</summary>
/// <remarks>A translated picture also keeps the original, so that both can be compared.</remarks>
public sealed record PinContent(Bitmap Image, float Scale, string? Text = null, Bitmap? Original = null)
{
    public Size LogicalSize => new(Image.Width / Scale, Image.Height / Scale);
    /// <summary>The file to copy instead of the picture. An animated GIF would lose its movement otherwise.</summary>
    public string? File { get; init; }
    /// <summary>What was drawn on the picture, as long as it can still be changed.</summary>
    public PinMarks? Marks { get; init; }
}

/// <summary>The picture below the drawing and the marks with their history.</summary>
public sealed record PinMarks(Bitmap Below, AnnotationDocument.State State);

/// <summary>An always-on-top image. Drag moves it, its border resizes it, the wheel zooms, Ctrl+wheel fades and a double click closes it.</summary>
public sealed class PinWindow
{
    public const float Margin = 14;
    readonly PinView _view;
    readonly PinManager _manager;
    PixelRect _imageBounds;
    bool _clickThrough;
    /// <summary>The opacity from before "click through", which makes a solid pin a little transparent.</summary>
    double? _solid;

    public PinContent Content { get; private set; }
    public Window Window { get; }
    public float Zoom { get; private set; } = 1;
    public double Opacity { get; private set; } = 1;
    public bool ClickThrough => _clickThrough;
    /// <summary>Position of the picture itself, without the shadow margin.</summary>
    public PixelRect ImageBounds => _imageBounds;
    public PinManager Manager => _manager;
    internal PinView View => _view;

    public PinWindow(PinManager manager, PinContent content, PixelRect bounds)
    {
        (_manager, Content, _imageBounds) = (manager, content, bounds);
        var display = Display;
        Zoom = bounds.Width / display.Scale / content.LogicalSize.Width;
        _view = new PinView(this);
        Window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Pin", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, Resizable = false, ShowActivated = false,
            CornerPreference = WindowCornerPreference.None, Position = new Point(bounds.X / display.Scale, bounds.Y / display.Scale),
            Size = new Size(bounds.Width / display.Scale + Margin * 2, bounds.Height / display.Scale + Margin * 2),
        }) { Content = _view };
        Window.Closed += _ => { _view.Closed(); _manager.OnClosed(this); };
        // Windows raises a pin that becomes active, also above its own bar.
        Window.Activated += _ => { MainBar.StayAbove(); _manager.Bar.Raise(this); };
        LetterKeys.Serve(Window);
        Window.Show();
        ApplyBounds();
        MainBar.StayAbove();
    }

    internal Display Display => Displays.At(_imageBounds.X + _imageBounds.Width / 2, _imageBounds.Y + _imageBounds.Height / 2);

    void ApplyBounds()
    {
        float scale = Display.Scale;
        int m = (int)MathF.Round(Margin * scale);
        Window.Place(new PixelRect(_imageBounds.X - m, _imageBounds.Y - m, _imageBounds.Width + m * 2, _imageBounds.Height + m * 2), scale, raise: false);
        Window.SetClickThrough(_clickThrough);
        _manager.Bar.Follow(this);
        _view.Follow();
    }

    /// <summary>The picture keeps its size in pixels on every display, so that it stays sharp and does not jump while it is dragged across.</summary>
    void SetBounds(PixelRect bounds)
    {
        float scale = Display.Scale;
        _imageBounds = bounds;
        ApplyBounds();
        if (Display.Scale is var now && now != scale) { Zoom = bounds.Width / now / Content.LogicalSize.Width; _view.Refresh(); }
    }

    public void MoveTo(int x, int y) => SetBounds(InReach(new PixelRect(x, y, _imageBounds.Width, _imageBounds.Height)));

    static PixelRect InReach(PixelRect bounds) => PinGeometry.Reachable(bounds, [.. Displays.All().Select(d => (d.WorkArea, d.Scale))]);

    /// <summary>Moves the pin with the mouse. It snaps to the edges of the display and of other pins unless Alt is held.</summary>
    internal void DragTo(int x, int y, bool snap)
    {
        var moved = new PixelRect(x, y, _imageBounds.Width, _imageBounds.Height);
        var display = Displays.UnderCursor();
        if (snap) moved = PinGeometry.Snapped(moved, display.WorkArea, _manager.All.Where(p => p != this && !p.Window.IsClosed).Select(p => p.ImageBounds), display.Scale);
        SetBounds(InReach(moved));
    }

    float Limited(float zoom)
    {
        var size = Content.LogicalSize;
        float side = MathF.Max(size.Width, size.Height);
        return Math.Clamp(zoom, MathF.Max(PinGeometry.MinZoom, 24 / side), MathF.Max(1, MathF.Min(PinGeometry.MaxZoom, 12000 / (side * Display.Scale))));
    }

    PixelSize SizeAt(float zoom)
    {
        var size = Content.LogicalSize;
        float s = zoom * Display.Scale;
        return new PixelSize(Math.Max(1, (int)MathF.Round(size.Width * s)), Math.Max(1, (int)MathF.Round(size.Height * s)));
    }

    void SetZoomed(float zoom, PixelRect bounds)
    {
        (Zoom, _imageBounds) = (zoom, bounds);
        ApplyBounds();
        _view.Refresh();
    }

    /// <summary>Zooms around a screen point, so the pixel under the cursor stays in place.</summary>
    public void SetZoom(float zoom, POINT? around = null)
    {
        zoom = Limited(zoom);
        if (MathF.Abs(zoom - 1) < 0.03f) zoom = 1;
        var c = around ?? new POINT { X = _imageBounds.X + _imageBounds.Width / 2, Y = _imageBounds.Y + _imageBounds.Height / 2 };
        SetZoomed(zoom, PinGeometry.Zoomed(_imageBounds, SizeAt(zoom), c.X, c.Y));
    }

    /// <summary>Drags an edge or corner of the pin as it was at the beginning. The opposite side stays.</summary>
    internal void ResizeFrom(PixelRect start, float zoom, ResizeHandle handle, int dx, int dy)
    {
        zoom = Limited(zoom * PinGeometry.ResizeFactor(start, handle, dx, dy));
        // The original size is easy to find again.
        if (Math.Abs(SizeAt(zoom).Width - SizeAt(1).Width) <= 3 * Display.Scale) zoom = 1;
        SetZoomed(zoom, PinGeometry.Resized(start, handle, SizeAt(zoom)));
    }

    /// <summary>As large as the display allows, but not larger than the picture, in the middle.</summary>
    public void FitToScreen()
    {
        var display = Display;
        var bounds = PinGeometry.Fitted(SizeAt(1), display.WorkArea, display.Scale);
        SetZoomed(bounds.Width / display.Scale / Content.LogicalSize.Width, bounds);
    }

    public void ResetView() { SetZoom(1); SetOpacity(1); }

    public void SetOpacity(double value) { Opacity = Math.Clamp(value, 0.2, 1); _solid = null; _view.Refresh(); }
    /// <summary>To read what is below the pin for a moment.</summary>
    public void ToggleOpacity() => SetOpacity(Opacity > 0.9 ? 0.55 : 1);

    public void SetClickThrough(bool on)
    {
        if (_clickThrough == on) return;
        _clickThrough = on;
        if (on) { double before = Opacity; if (before > 0.82) { SetOpacity(0.68); _solid = before; } _manager.Bar.Hide(this); }
        else if (_solid is { } solid) SetOpacity(solid);
        Window.SetClickThrough(on);
        _view.Refresh();
        _manager.Notify();
        if (on) Toast.Show(L.T("Clicks pass through this pin. Use the tray menu to turn it off."), ToastKind.Info, seconds: 3, actions: new ToastAction(L.T("Turn off"), () => SetClickThrough(false)));
    }

    public void Replace(PinContent content)
    {
        Content = content;
        SetZoom(Zoom);
        _view.ContentChanged();
    }

    public void Rotate()
    {
        Replace(Content with { Image = Content.Image.RotateClockwise(), Original = Content.Original?.RotateClockwise(), Marks = null, File = null });
        // A wide picture can be too tall for the display now.
        var work = Display.WorkArea;
        if (_imageBounds.Width > work.Width || _imageBounds.Height > work.Height) FitToScreen();
        Toast.Show(L.T("Rotated"));
    }

    public void Flip()
    {
        Replace(Content with { Image = Content.Image.FlipHorizontal(), Original = Content.Original?.FlipHorizontal(), Marks = null, File = null });
        Toast.Show(L.T("Flipped"));
    }

    /// <summary>Keeps a part of the picture, which stays at its place on the screen.</summary>
    internal void Crop(PixelRect region)
    {
        var image = Content.Image;
        if (region.Width < 1 || region.Height < 1 || region.Size == image.Size) return;
        double s = _imageBounds.Width / (double)image.Width;
        var at = new PixelRect((int)Math.Round(_imageBounds.X + region.X * s), (int)Math.Round(_imageBounds.Y + region.Y * s), Math.Max(1, (int)Math.Round(region.Width * s)), Math.Max(1, (int)Math.Round(region.Height * s)));
        Content = new PinContent(image.Crop(region), Content.Scale, Original: Content.Original?.Size == image.Size ? Content.Original.Crop(region) : null);
        SetZoomed(Zoom, at);
        _view.ContentChanged();
    }

    /// <summary>Exchanges the translated and the original picture.</summary>
    public void ToggleOriginal() { if (Content.Original is { } original) Replace(Content with { Image = original, Original = Content.Image, Marks = null }); }

    public void Close() { if (!Window.IsClosed) Window.Close(); }

    // ---- commands of the bar, the menu and the keys ----

    public void Copy()
    {
        if (Content.Text is { } text && Content.Original is null) { ImageActions.CopyText(text); return; }
        Ui.Run("pin", async () =>
        {
            if (Content.File is { } file && File.Exists(file) && await ImageActions.CopyFilesAsync([file])) Toast.Show(L.T("Copied the file"));
            else await ImageActions.CopyImageAsync(Content.Image, L.T("Copied"));
        });
    }

    public void Save(bool choose) => Ui.Run("pin", async () => _ = choose ? await ImageActions.SaveAsAsync(Content.Image) : await ImageActions.QuickSaveAsync(Content.Image));
    public void Recognize() => App.Controller.RecognizeText(Content.Image, false);
    public void Translate() => App.Controller.TranslateImage(Content.Image, null);
    public void ShowMenu() => Menu().Show(Window);

    /// <summary>For programs that take a path instead of a picture, such as a terminal: the picture is in a temporary file.</summary>
    void CopyPath() => Ui.Run("pin", async () => ImageActions.CopyText(await PinFiles.WriteAsync(Content), L.T("Copied the path of the picture")));

    void ScanCodes() => Ui.Run("pin", async () =>
    {
        var image = Content.Image;
        var codes = await Task.Run(() => BarcodeReader.Decode(image));
        if (codes.Count == 0) { Toast.Show(L.T("No code was found"), ToastKind.Info); return; }
        var text = string.Join("\n", codes.Select(c => c.Text));
        await Application.Current!.Platform.Clipboard.SetTextAsync(text);
        bool link = codes.Count == 1 && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
        Toast.Show(L.T("Copied the content of the code"), detail: text.Length > 160 ? text[..160] + "…" : text, actions: link ? [new ToastAction(L.T("Open link"), () => ImageActions.OpenLink(text))] : []);
    });

    PopupMenu Menu()
    {
        var menu = new PopupMenu();
        _view.AddMenu(menu);
        menu.Add(L.T("Copy") + "\tCtrl+C", Copy)
            .Add(L.T("Copy the path of the picture"), CopyPath)
            .Add(L.T("Save") + "\tCtrl+S", () => Save(false))
            .Add(L.T("Save as…") + "\tCtrl+Shift+S", () => Save(true));
        if (Content.Text is { } text) menu.Add(L.T("Copy text"), () => ImageActions.CopyText(text));
        if (Content.Original is not null) menu.Add(L.T("Switch between original and translation") + "\tTab", ToggleOriginal);
        return menu.Separator()
            .Add(L.T("Draw on this pin") + "\tE", _view.BeginEdit)
            .Add(L.T("Crop") + "\tC", _view.BeginCrop)
            .Add(L.T("Recognize text") + "\tT", Recognize)
            .Add(L.T("Translate") + "\tY", Translate)
            .Add(L.T("Read QR or bar code"), ScanCodes)
            .Add(L.T("Add to shelf"), () => App.Controller.AddToShelf(Content.Image))
            .Separator()
            .Submenu(L.T("Zoom"), Presets([25, 50, 75, 100, 150, 200, 300], v => $"{v}%", v => (int)MathF.Round(Zoom * 100) == v, v => SetZoom(v / 100f)))
            .Submenu(L.T("Opacity"), Presets([25, 50, 75, 90, 100], v => $"{v}%", v => (int)Math.Round(Opacity * 100) == v, v => SetOpacity(v / 100.0)))
            .Submenu(L.T("Glow"), Presets([0, 25, 45, 70, 100], v => v == 0 ? L.T("Off") : $"{v}%", v => App.Config.PinGlow == v, _manager.SetGlow))
            .Add(L.T("Fit to the screen"), FitToScreen)
            .Add(L.T("Original size, not transparent") + "\t0", ResetView)
            .Add(L.T("Half transparent"), ToggleOpacity, Opacity <= 0.9)
            .Add(L.T("Rotate right") + "\tR", Rotate)
            .Add(L.T("Flip horizontally") + "\tH", Flip)
            .Add(L.T("Click through") + "\tP", () => SetClickThrough(true))
            .Separator()
            .Add(L.T("Close other pins"), () => _manager.CloseAll(except: this), enabled: _manager.Count > 1)
            .Add(L.T("Close all pins"), () => _manager.CloseAll())
            .Add(L.T("Close") + "\tEsc", Close);
    }

    static PopupMenu Presets(int[] values, Func<int, string> name, Func<int, bool> on, Action<int> set)
    {
        var menu = new PopupMenu();
        foreach (int v in values) menu.Add(name(v), () => set(v), on(v));
        return menu;
    }
}

/// <summary>Pictures of pins as files, to drag them into other programs or to hand over a path.</summary>
static class PinFiles
{
    static readonly string s_folder = Path.Combine(Path.GetTempPath(), "OpenMSnip", "drag");

    /// <summary>A file that was only written to be dragged. Windows may delete it one day.</summary>
    public static bool IsTemporary(string path) => string.Equals(Path.GetDirectoryName(path), s_folder, StringComparison.OrdinalIgnoreCase);

    public static async Task<string> WriteAsync(PinContent content)
    {
        if (content.File is { } file && File.Exists(file)) return file;
        var folder = Directory.CreateDirectory(s_folder).FullName;
        return await ImageActions.WriteAsync(content.Image, FilenameTemplate.UniquePath(folder, FilenameTemplate.Render(App.Config.FilenameTemplate, DateTime.Now, content.Image.Width, content.Image.Height, "png")));
    }
}

static class Placing
{
    /// <summary>Physical pixels as with SetPhysicalBounds. Windows without a native handle, as in tests, get the same place in logical points.</summary>
    /// <param name="raise">False leaves the window below those that are above it now.</param>
    public static void Place(this Window w, PixelRect r, float scale, bool raise = true)
    {
        if (w.IsClosed) return;
        if (w.Hwnd() != 0) { w.SetPhysicalBounds(r, raise); return; }
        w.Position = new Point(r.X / scale, r.Y / scale);
        w.Resize(new Size(r.Width / scale, r.Height / scale));
    }
}
