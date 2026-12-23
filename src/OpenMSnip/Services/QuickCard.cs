using System.Collections.Frozen;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Pictures;
using OpenMSnip.Services;

namespace OpenMSnip.Shelf;

/// <summary>A small card in the lower right corner after a screenshot or a recording, with the next likely actions.</summary>
public static class QuickCard
{
    const float Width = 264, Height = 200;
    static readonly FrozenSet<string> s_stills = [with(StringComparer.OrdinalIgnoreCase), ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".webp"];
    static Window? s_window;

    /// <summary>Shows a picture, with the file it was saved to. For a file that moves, such as a recording, the picture is only the preview.</summary>
    public static void Show(Bitmap image, float scale, string? path)
    {
        Close();
        var d = Displays.UnderCursor();
        int w = (int)(Width * d.Scale), h = (int)(Height * d.Scale), gap = (int)(8 * d.Scale);
        CardContent content = path is null || s_stills.Contains(Path.GetExtension(path)) ? new CardContent.Picture(image, scale, path) : new CardContent.Clip(image, path);
        Window? window = null;
        window = s_window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Preview", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, Size = new Size(Width, Height), Position = new Point(d.Bounds.X / d.Scale, d.Bounds.Y / d.Scale),
        }) { Content = new QuickCardView(content, () => { if (s_window == window) Close(); }) };
        window.Show();
        window.SetPhysicalBounds(new PixelRect(d.WorkArea.X + d.WorkArea.Width - w - gap, d.WorkArea.Y + d.WorkArea.Height - h - gap, w, h));
        window.ExcludeFromCapture();
    }

    public static void Close() { s_window?.Close(); s_window = null; }
}

closed record CardContent(Bitmap Preview)
{
    public sealed record Picture(Bitmap Image, float Scale, string? Path) : CardContent(Image);
    public sealed record Clip(Bitmap Preview, string Path) : CardContent(Preview);
}

sealed class QuickCardView(CardContent content, Action close) : Component
{
    /// <summary>How long the card stays, and how long after the pointer left it. The bar in the style sheet takes as long.</summary>
    const int Stay = 3500, StayAfterHover = 1600;

    CardContent _content = content;
    string? _tip;
    Point? _pressed;
    bool _hovered;
    /// <summary>Counts the starts of the countdown. Only the last one closes the card.</summary>
    int _round;

    protected override void OnMount() => CloseAfter(Stay);
    protected override void OnUnmount() { _round++; Housekeeping.WindowClosed(); }

    void CloseAfter(int time)
    {
        int round = ++_round;
        Ui.After(time, () => { if (round == _round) close(); });
    }

    void Hover(bool on)
    {
        _hovered = on;
        if (on) _round++; else CloseAfter(StayAfterHover);
        Invalidate();
    }

    protected override string GlobalStyleSheet => Theme.Css + """
        .qc { width: 100%; height: 100%; padding: 8px; }
        .qc-panel { width: 100%; height: 100%; padding: 8px 8px 6px 8px; display: flex; flex-direction: column; gap: 5px; }
        .qc-thumb { flex: 1; min-height: 0; width: 100%; cursor: grab; }
        .qc-name { font-size: 12px; color: #a9b1c2; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .qc-row { display: flex; flex-direction: row; justify-content: space-between; }
        .qc-time { height: 2px; border-radius: 1px; background-color: #7db2ff; transform-origin: 0 50%; }
        .qc-time.long { animation: qc-time 3500ms linear forwards; }
        .qc-time.short { animation: qc-time 1600ms linear forwards; }
        @keyframes qc-time { from { transform: scaleX(1); } to { transform: scaleX(0); } }
        """;

    void Tip(string? t) { _tip = t; Invalidate(); }

    string Name => _content switch
    {
        CardContent.Picture { Path: null, Image: var i } => $"{i.Width} × {i.Height}",
        CardContent.Picture { Path: { } path } => Path.GetFileName(path),
        CardContent.Clip c => Path.GetFileName(c.Path),
    };

    void Copy() => Ui.Run("card", async () =>
    {
        switch (_content)
        {
            case CardContent.Picture p: await ImageActions.CopyImageAsync(p.Image, L.T("Copied {0} × {1}", p.Image.Width, p.Image.Height)); break;
            case CardContent.Clip c: if (await ImageActions.CopyFilesAsync([c.Path])) Toast.Show(L.T("Copied the file")); else Toast.Show(L.T("The clipboard is in use by another program"), ToastKind.Error); break;
        }
    });

    void Save(CardContent.Picture picture) => Ui.Run("card", async () =>
    {
        if (await ImageActions.QuickSaveAsync(picture.Image) is { } path) { _content = picture with { Path = path }; Invalidate(); }
    });

    Div Button(string icon, string name, Action run, bool closes = false, string css = "") => Ui.IconButton(icon, name, _ => { run(); if (closes) close(); }, hover: Tip, css: css);

    Div[] Actions() => _content switch
    {
        CardContent.Picture p =>
        [
            Button("copy", L.T("Copy"), Copy), p.Path is { } path ? Button("folder", L.T("Show in folder"), () => Opener.Reveal(path)) : Button("save", L.T("Save"), () => Save(p)),
            Button("pen", L.T("Draw on the picture"), () => PictureEditor.Show(p.Image, p.Scale), closes: true), Button("pin", L.T("Pin to desktop"), () => App.Controller.Pins.Pin(p.Image, p.Scale), closes: true),
            Button("ocr", L.T("Recognize text"), () => App.Controller.RecognizeText(p.Image, false), closes: true), Button("shelf", L.T("Add to shelf"), () => App.Controller.AddToShelf(p.Image), closes: true),
        ],
        CardContent.Clip c => [Button("copy", L.T("Copy file"), Copy), Button("folder", L.T("Show in folder"), () => Opener.Reveal(c.Path)), Button("play", L.T("Open file"), () => Opener.File(c.Path), closes: true)],
    };

    protected override Node Build()
    {
        var picture = Thumb.Node(_content.Preview, "qc-thumb", cover: false);
        picture.OnPointerDown = e => _pressed = e.Position;
        // A click copies once more, a movement takes the file along.
        picture.OnPointerUp = _ => { if (_pressed is not null) Copy(); _pressed = null; };
        picture.OnPointerMove = e => { if (_pressed is { } p && MathF.Abs(e.Position.X - p.X) + MathF.Abs(e.Position.Y - p.Y) >= 7) BeginDrag(e); };
        // A quick movement leaves the picture before a move is reported inside it.
        picture.OnPointerLeave = BeginDrag;
        return new Div
        {
            Class = "root qc", OnPointerEnter = _ => Hover(true), OnPointerLeave = _ => Hover(false),
            Children = [new Div { Class = "panel qc-panel", Children =
            [
                picture, new Text(_tip ?? Name) { Class = "qc-name" },
                new Div { Class = "qc-row", Children = [.. Actions(), Button("close", L.T("Close"), close, css: "danger")] },
                // A new key starts the animation again.
                new Div { Key = $"time{(_hovered ? 0 : _round)}", Class = ClassValue.Cx("qc-time", ("long", !_hovered && _round == 1), ("short", !_hovered && _round > 1)) },
            ] }],
        };
    }

    void BeginDrag(PointerEvent e)
    {
        if (_pressed is null) return;
        _pressed = null;
        var source = e.CurrentTarget as Element;
        Ui.Run("card", () => DragOut(source));
    }

    async Task DragOut(Element? source)
    {
        if (source is null) return;
        var file = _content switch { CardContent.Picture p => p.Path ?? await WriteForDrag(p.Image), CardContent.Clip c => c.Path };
        if (await Application.Current!.Platform.Files.TryGetFileFromPathAsync(file) is { } f) await source.StartDragAsync(new DataTransfer { Files = [f] });
    }

    static Task<string> WriteForDrag(Bitmap image)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "OpenMSnip", "drag")).FullName;
        return ImageActions.WriteAsync(image, FilenameTemplate.UniquePath(folder, FilenameTemplate.Render(App.Config.FilenameTemplate, DateTime.Now, image.Width, image.Height, "png")));
    }
}
