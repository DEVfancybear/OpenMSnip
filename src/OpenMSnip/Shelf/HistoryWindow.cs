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

/// <summary>Recent screenshots, newest first.</summary>
public sealed class HistoryView : Component
{
    static Window? s_window;
    readonly Dictionary<string, PixelSize?> _sizes = [];
    string? _hover;

    public static void Show()
    {
        if (s_window is { IsClosed: false } open) { open.ForceForeground(); return; }
        s_window = ToolWindow.Show(L.T("Screenshot history"), new HistoryView(), new Size(820, 560), min: new Size(480, 320));
    }

    protected override void OnMount() => Library.History.Changed += Changed;
    protected override void OnUnmount() => Library.History.Changed -= Changed;
    void Changed() => Ui.Post(Invalidate);

    protected override string GlobalStyleSheet => """
        .hs { width: 100%; height: 100%; display: flex; flex-direction: column; gap: 10px; padding: 12px; }
        .hs-grid { flex: 1; min-height: 0; overflow-y: auto; display: flex; flex-direction: row; flex-wrap: wrap; align-content: flex-start; gap: 10px; }
        .hs-card { position: relative; width: 188px; height: 150px; border-radius: 9px; border: 1px solid var(--aw-border); background-color: #80808014; padding: 6px; display: flex; flex-direction: column; gap: 4px; cursor: pointer; }
        .hs-card:hover { border-color: #3b82f6; }
        .hs-thumb { flex: 1; min-height: 0; width: 100%; }
        .hs-tools { position: absolute; left: 6px; right: 6px; bottom: 6px; display: flex; flex-direction: row; justify-content: space-between; border-radius: 7px; background-color: var(--aw-bg); }
        .hs-empty { flex: 1; display: flex; align-items: center; justify-content: center; }
        """;

    protected override Node Build()
    {
        var items = Library.History.Items;
        return new Div
        {
            Class = "hs", Children =
            [
                Ui.Row(
                    new Text(App.Config.HistoryLimit == 0 ? L.T("The history is turned off in the settings") : L.T("{0} of at most {1} pictures. Double-click to copy.", items.Count, App.Config.HistoryLimit)) { Class = "muted grow" },
                    Ui.IconButton("trash", L.T("Delete all"), _ => Clear(), enabled: items.Count > 0, css: "danger", label: L.T("Delete all"))),
                items.Count == 0 ? new Div { Class = "hs-empty muted", Children = [new Text(L.T("New screenshots appear here"))] } : new Div { Class = "hs-grid", Children = [.. items.Select(Card)] },
            ],
        };
    }

    Node Card(StoredItem item)
    {
        var children = new NodeList
        {
            Thumb.Node(Library.Thumbnail(item, Invalidate), "hs-thumb", cover: false),
            new Text(SizeOf(item) is { } size ? $"{item.Added:g}  ·  {size.Width} × {size.Height}" : item.Added.ToString("g")) { Class = "muted" },
        };
        if (_hover == item.Id)
            children.Add(new Div { Class = "hs-tools", Children =
            [
                Ui.IconButton("fullscreen", L.T("Open in the viewer"), _ => View(item)), Ui.IconButton("copy", L.T("Copy"), _ => Library.Copy(item)), Ui.IconButton("pin", L.T("Pin to desktop"), _ => Library.Pin(item, Displays.UnderCursor().Scale)),
                Ui.IconButton("pen", L.T("Edit"), _ => Edit(item)), Ui.IconButton("more", L.T("More actions"), _ => ShowMenu(item)), Ui.IconButton("trash", L.T("Delete"), _ => Library.History.Remove([item.Id]), css: "danger"),
            ] });
        return new Div
        {
            Key = item.Id, Class = "hs-card", Children = children, AriaLabel = item.Name,
            OnPointerEnter = _ => { _hover = item.Id; Invalidate(); }, OnPointerLeave = _ => { if (_hover == item.Id) { _hover = null; Invalidate(); } },
            OnPointerDown = e => { if (e.Button == PointerButtons.Right) ShowMenu(item); }, OnDoubleClick = _ => Library.Copy(item),
        };
    }

    /// <summary>Read once from the first bytes of the file. Null when it is gone.</summary>
    PixelSize? SizeOf(StoredItem item)
    {
        if (!_sizes.TryGetValue(item.Path, out var size)) _sizes[item.Path] = size = PngHeader.Size(item.Path);
        return size;
    }

    static void View(StoredItem item)
    {
        var items = Library.History.Items;
        PictureViewer.Show([.. items.Select(i => new PictureItem(i.Name, () => ImageActions.LoadAsync(i.Path), i.Path, i.Added))], Math.Max(0, items.ToList().FindIndex(i => i.Id == item.Id)));
    }

    /// <summary>The file in the history stays as it is; the result is copied.</summary>
    static void Edit(StoredItem item) => With(item, image => { PictureEditor.Show(image, Displays.UnderCursor().Scale); return Task.CompletedTask; });
    static void Shelve(StoredItem item) => With(item, async image => { await Library.AddPictureAsync(Library.Shelf, image); Toast.Show(L.T("Added to the shelf")); });

    void ShowMenu(StoredItem item)
    {
        if (HostWindow is not { } window) return;
        new PopupMenu()
            .Add(L.T("Open in the viewer"), () => View(item)).Add(L.T("Copy"), () => Library.Copy(item)).Add(L.T("Pin to desktop"), () => Library.Pin(item, Displays.UnderCursor().Scale))
            .Add(L.T("Edit"), () => Edit(item)).Add(L.T("Recognize text"), () => With(item, image => { App.Controller.RecognizeText(image, false); return Task.CompletedTask; }))
            .Separator()
            .Add(L.T("Add to shelf"), () => Shelve(item)).Add(L.T("Save"), () => With(item, image => ImageActions.QuickSaveAsync(image))).Add(L.T("Save as…"), () => With(item, ImageActions.SaveAsAsync)).Add(L.T("Show in folder"), () => ImageActions.Reveal(item.Path))
            .Separator()
            .Add(L.T("Delete"), () => Library.History.Remove([item.Id]))
            .Show(window);
    }

    static void With(StoredItem item, Func<Bitmap, Task> action) => Ui.Run("history", async () => { if (await ImageActions.LoadAsync(item.Path) is { } image) await action(image); });

    static void Clear() => Ui.Run("history", async () =>
    {
        if (await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Delete the whole history?"), L.T("The pictures are deleted from this computer. Saved files stay."), L.T("Delete"), L.T("Cancel"), destructive: true))
            Library.History.Remove(Library.History.Items.Select(i => i.Id));
    });
}

/// <summary>A small card in the lower right corner after a screenshot, with the next likely actions.</summary>
public static class QuickCard
{
    static Window? s_window;
    static int s_version;

    public static void Show(Bitmap image, float scale, string? path)
    {
        Close();
        var d = Displays.UnderCursor();
        int w = (int)(252 * d.Scale), h = (int)(196 * d.Scale), gap = (int)(8 * d.Scale);
        int version = ++s_version;
        s_window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Preview", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, Size = new Size(252, 196), Position = new Point(d.Bounds.X / d.Scale, d.Bounds.Y / d.Scale),
        }) { Content = new QuickCardView(image, scale, path, () => { if (version == s_version) Close(); }) };
        s_window.Show();
        s_window.SetPhysicalBounds(new PixelRect(d.WorkArea.X + d.WorkArea.Width - w - gap, d.WorkArea.Y + d.WorkArea.Height - h - gap, w, h));
        s_window.ExcludeFromCapture();
    }

    public static void Close() { s_window?.Close(); s_window = null; }
}

sealed class QuickCardView(Bitmap image, float scale, string? path, Action close) : Component
{
    bool _hover, _closed;
    string? _tip;
    Point? _pressed;

    protected override void OnMount() => Ui.Run("card", async () =>
    {
        // The time runs only while the pointer is somewhere else.
        for (int left = 50; left > 0 && !_closed; left--) { if (_hover) left = Math.Max(left, 20) + 1; await Task.Delay(100); }
        if (!_closed) close();
    });

    protected override void OnUnmount() => _closed = true;

    protected override string GlobalStyleSheet => Theme.Css + """
        .qc { width: 100%; height: 100%; padding: 8px; }
        .qc-panel { width: 100%; height: 100%; padding: 8px; display: flex; flex-direction: column; gap: 5px; }
        .qc-thumb { flex: 1; min-height: 0; width: 100%; cursor: grab; }
        .qc-row { display: flex; flex-direction: row; justify-content: space-between; }
        """;

    void Tip(string? t) { _tip = t; Invalidate(); }

    protected override Node Build()
    {
        var picture = Thumb.Node(image, "qc-thumb", cover: false);
        picture.OnPointerDown = e => _pressed = e.Position;
        picture.OnPointerUp = _ => _pressed = null;
        void BeginDrag(PointerEvent e)
        {
            if (_pressed is null) return;
            _pressed = null;
            var source = e.CurrentTarget as Element;
            Ui.Run("card", () => DragOut(source));
        }
        picture.OnPointerMove = e => { if (_pressed is { } p && MathF.Abs(e.Position.X - p.X) + MathF.Abs(e.Position.Y - p.Y) >= 7) BeginDrag(e); };
        // A quick movement leaves the picture before a move is reported inside it.
        picture.OnPointerLeave = BeginDrag;
        return new Div
        {
            Class = "root qc", OnPointerEnter = _ => _hover = true, OnPointerLeave = _ => _hover = false,
            Children = [new Div { Class = "panel qc-panel", Children =
            [
                picture,
                new Text(_tip ?? (path is null ? $"{image.Width} × {image.Height}" : Path.GetFileName(path))) { Class = "ib-label", Style = "color:#a9b1c2;overflow:hidden;text-overflow:ellipsis" },
                new Div { Class = "qc-row", Children =
                [
                    Ui.IconButton("copy", L.T("Copy"), _ => Ui.Run("card", () => ImageActions.CopyImageAsync(image, L.T("Copied {0} × {1}", image.Width, image.Height))), hover: Tip),
                    path is null ? Ui.IconButton("save", L.T("Save"), _ => Ui.Run("card", async () => { path = await ImageActions.QuickSaveAsync(image) ?? path; Invalidate(); }), hover: Tip) : Ui.IconButton("folder", L.T("Show in folder"), _ => ImageActions.Reveal(path), hover: Tip),
                    Ui.IconButton("pin", L.T("Pin to desktop"), _ => { App.Controller.Pins.Pin(image, scale); close(); }, hover: Tip),
                    Ui.IconButton("ocr", L.T("Recognize text"), _ => { App.Controller.RecognizeText(image, false); close(); }, hover: Tip),
                    Ui.IconButton("shelf", L.T("Add to shelf"), _ => { App.Controller.AddToShelf(image); close(); }, hover: Tip),
                    Ui.IconButton("close", L.T("Close"), _ => close(), hover: Tip, css: "danger"),
                ] },
            ] }],
        };
    }

    async Task DragOut(Element? source)
    {
        if (source is null) return;
        var file = path;
        if (file is null)
        {
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "OpenMSnip", "drag")).FullName;
            file = await ImageActions.WriteAsync(image, FilenameTemplate.UniquePath(folder, FilenameTemplate.Render(App.Config.FilenameTemplate, DateTime.Now, image.Width, image.Height, "png")));
        }
        if (await Application.Current!.Platform.Files.TryGetFileFromPathAsync(file) is { } f) await source.StartDragAsync(new AwAUI.Platform.DataTransfer { Files = [f] });
    }
}
