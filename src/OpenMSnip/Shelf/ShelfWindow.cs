using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Shelf;

/// <summary>A strip at the top of the screen for pictures, files and text that are needed again soon.</summary>
public sealed class ShelfWindow : IDisposable
{
    const float Width = 720, Height = 172;
    readonly CancellationTokenSource _stop = new();
    Window? _window;
    ShelfView? _view;
    PixelRect _bounds;
    bool _kept;

    public bool IsOpen => _window is { IsClosed: false };

    public ShelfWindow() => Ui.Run("shelf", Watch);

    public void Toggle() { if (IsOpen) Close(); else Open(Displays.UnderCursor(), keep: true); }

    void Open(Display d, bool keep)
    {
        _kept = keep;
        if (IsOpen) return;
        int w = (int)(MathF.Min(Width, d.Bounds.Width / d.Scale) * d.Scale), h = (int)(Height * d.Scale);
        _bounds = new PixelRect(d.WorkArea.X + (d.WorkArea.Width - w) / 2, d.WorkArea.Y, w, h);
        _view = new ShelfView(this);
        _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Shelf", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, Size = new Size(w / d.Scale, h / d.Scale), Position = new Point(_bounds.X / d.Scale, _bounds.Y / d.Scale),
        }) { Content = _view };
        _window.Show();
        _window.SetPhysicalBounds(_bounds);
    }

    public void Keep() => _kept = true;
    public void Close() { _window?.Close(); _window = null; }

    /// <summary>Opens when the pointer rests at the top edge and closes after it has left. Asking a few times a second costs nothing measurable.</summary>
    async Task Watch()
    {
        int resting = 0, away = 0;
        while (!_stop.IsCancellationRequested)
        {
            await Task.Delay(IsOpen || resting > 0 ? 60 : 120, _stop.Token);
            var p = Win32.CursorPosition;
            if (IsOpen)
            {
                int margin = 24;
                bool inside = p.X >= _bounds.X - margin && p.X < _bounds.X + _bounds.Width + margin && p.Y < _bounds.Y + _bounds.Height + margin;
                away = inside || _kept || _view!.IsDragging ? 0 : away + 1;
                if (away > 8) { Close(); away = 0; }
                continue;
            }
            if (App.Config.ShelfTrigger != ShelfTrigger.TopEdgeHover || Capture.CaptureSession.IsActive) { resting = 0; continue; }
            var d = Displays.At(p.X, p.Y);
            bool atEdge = p.Y <= d.Bounds.Y + 1 && Math.Abs(p.X - (d.Bounds.X + d.Bounds.Width / 2)) < d.Bounds.Width * 0.18;
            resting = atEdge ? resting + 1 : 0;
            if (resting < 6) continue;
            resting = 0;
            // Games, videos and presentations use the whole screen.
            if (!WindowFinder.IsFullScreen(d)) Open(d, keep: false);
        }
    }

    public void Dispose() { _stop.Cancel(); Close(); }
}

sealed class ShelfView(ShelfWindow owner) : Component
{
    readonly HashSet<string> _selected = [];
    string? _tip, _hover;
    bool _over;
    (string Id, Point At)? _pressed;

    public bool IsDragging { get; private set; }

    protected override void OnMount() => Library.Shelf.Changed += Changed;
    protected override void OnUnmount() => Library.Shelf.Changed -= Changed;
    void Changed() => Ui.Post(() => { _selected.IntersectWith(Library.Shelf.Items.Select(i => i.Id)); Invalidate(); });

    protected override string GlobalStyleSheet => Theme.Css + """
        .sh { width: 100%; height: 100%; padding: 0 10px 12px 10px; }
        .sh-panel { width: 100%; height: 100%; border-top-left-radius: 0; border-top-right-radius: 0; border-top-width: 0; padding: 6px 10px 10px 10px; display: flex; flex-direction: column; gap: 6px; }
        .sh-over { border-color: #3b82f6; background-color: #22304af2; }
        .sh-list { flex: 1; min-height: 0; display: flex; flex-direction: row; gap: 8px; overflow-x: auto; overflow-y: hidden; }
        .sh-card { position: relative; width: 128px; height: 100%; flex-shrink: 0; border-radius: 8px; padding: 4px; background-color: #ffffff12; border: 1px solid #ffffff14; cursor: pointer; display: flex; flex-direction: column; gap: 3px; }
        .sh-card:hover { background-color: #ffffff20; }
        .sh-card.on { border-color: #3b82f6; background-color: #3b82f633; }
        .sh-thumb { flex: 1; min-height: 0; width: 100%; }
        .sh-text { flex: 1; min-height: 0; overflow: hidden; font-size: 11px; line-height: 1.3; color: #cfd5e2; padding: 2px 4px; }
        .sh-name { font-size: 11px; color: #a9b1c2; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; padding: 0 3px; }
        .sh-tools { position: absolute; right: 4px; top: 4px; display: flex; flex-direction: row; border-radius: 7px; background-color: #15181ee6; }
        .sh-empty { flex: 1; display: flex; align-items: center; justify-content: center; color: #a9b1c2; }
        """;

    protected override Node Build()
    {
        var items = Library.Shelf.Items;
        void Tip(string? t) { _tip = t; Invalidate(); }
        var chosen = items.Where(i => _selected.Contains(i.Id)).ToList();
        return new Div
        {
            Class = "root sh", Children = [new Div
            {
                Class = _over ? "panel sh-panel sh-over" : "panel sh-panel",
                OnDragOver = e => { e.Effect = DragDropEffects.Copy; if (!_over) { _over = true; Invalidate(); } },
                OnDragLeave = _ => { _over = false; Invalidate(); },
                OnDrop = e => { _over = false; e.Effect = DragDropEffects.Copy; Drop(e.Data); Invalidate(); },
                Children =
                [
                    Ui.Row(
                        new Text(_tip ?? (chosen.Count > 0 ? L.T("{0} selected", chosen.Count) : L.T("Shelf · {0}", items.Count))) { Class = "ib-label grow" },
                        chosen.Count > 0 ? Ui.IconButton("copy", L.T("Copy the files"), _ => CopyFiles(chosen), hover: Tip) : null,
                        chosen.Count > 0 ? Ui.IconButton("trash", L.T("Remove from the shelf"), _ => Library.Shelf.Remove(chosen.Select(i => i.Id)), hover: Tip, css: "danger") : null,
                        Ui.IconButton("collage", L.T("Join the pictures"), _ => { Library.OpenCollage((chosen.Count > 0 ? chosen : [.. items]).AsEnumerable().Reverse()); owner.Close(); }, hover: Tip, enabled: items.Any(Library.IsPicture)),
                        Ui.IconButton("plus", L.T("Add the clipboard"), _ => Ui.Run("shelf", AddClipboard), hover: Tip),
                        Ui.IconButton("history", L.T("History"), _ => { HistoryView.Show(); owner.Close(); }, hover: Tip),
                        Ui.IconButton("close", L.T("Close"), _ => owner.Close(), hover: Tip, css: "danger")),
                    items.Count == 0
                        ? new Div { Class = "sh-empty", Children = [new Text(L.T("Drop pictures, files or text here"))] }
                        : new Div { Class = "sh-list", Children = [.. items.Select(Card)] },
                ],
            }],
        };
    }

    Node Card(StoredItem item)
    {
        void BeginDrag(PointerEvent e)
        {
            if (_pressed is not { } p || p.Id != item.Id) return;
            _pressed = null;
            var source = e.CurrentTarget as Element;
            Ui.Run("shelf", () => DragOut(source, item));
        }
        var children = new NodeList();
        if (item.Kind == ItemKind.Text) children.Add(new Text(item.Text.Length > 220 ? item.Text[..220] : item.Text) { Class = "sh-text" });
        else if (Library.IsPicture(item)) children.Add(Thumb.Node(Library.Thumbnail(item, Invalidate), "sh-thumb"));
        else children.Add(new Div { Class = "sh-empty", Children = [Icons.Get("folder", 28)] });
        if (item.Kind == ItemKind.File) children.Add(new Text(item.Name) { Class = "sh-name" });
        if (_hover == item.Id)
            children.Add(new Div { Class = "sh-tools", Children =
            [
                Ui.IconButton("copy", L.T("Copy"), _ => Library.Copy(item)), Ui.IconButton("pin", L.T("Pin to desktop"), _ => Library.Pin(item, Displays.UnderCursor().Scale)),
                Ui.IconButton("close", L.T("Remove"), _ => Library.Shelf.Remove([item.Id]), css: "danger"),
            ] });
        return new Div
        {
            Key = item.Id, Class = _selected.Contains(item.Id) ? "sh-card on" : "sh-card", Children = children, AriaLabel = item.Name,
            OnPointerEnter = _ => { _hover = item.Id; Invalidate(); },
            OnPointerLeave = e =>
            {
                if (_hover == item.Id) { _hover = null; Invalidate(); }
                // A quick movement leaves the card before a move is reported inside it.
                BeginDrag(e);
            },
            OnClick = _ => { if (!_selected.Remove(item.Id)) _selected.Add(item.Id); Invalidate(); },
            OnDoubleClick = _ => { _selected.Remove(item.Id); Library.Copy(item); owner.Close(); },
            OnPointerDown = e => _pressed = (item.Id, e.Position), OnPointerUp = _ => _pressed = null,
            OnPointerMove = e => { if (_pressed is { } p && MathF.Abs(e.Position.X - p.At.X) + MathF.Abs(e.Position.Y - p.At.Y) >= 7) BeginDrag(e); },
        };
    }

    /// <summary>Drags the selection, or only this card when it is not part of the selection.</summary>
    async Task DragOut(Element? source, StoredItem item)
    {
        var items = _selected.Contains(item.Id) ? Library.Shelf.Items.Where(i => _selected.Contains(i.Id)).ToList() : [item];
        if (source is null || await Library.TransferAsync(items) is not { } data) return;
        IsDragging = true;
        try { await source.StartDragAsync(data); } finally { IsDragging = false; }
    }

    static void CopyFiles(IReadOnlyList<StoredItem> items) => Ui.Run("shelf", async () =>
    {
        if (items.All(i => i.Kind == ItemKind.Text)) { ImageActions.CopyText(string.Join("\n", items.Select(i => i.Text))); return; }
        var files = items.Where(i => i.Kind != ItemKind.Text).Select(i => i.Path).ToList();
        if (await ImageActions.CopyFilesAsync(files)) Toast.Show(L.T("Copied {0} files", files.Count));
    });

    void Drop(DataTransfer data)
    {
        // A card dropped back on the shelf is already there.
        if (IsDragging) return;
        foreach (var f in data.Files) Library.Shelf.AddFile(f.Path);
        if (data.Files.Count == 0 && !string.IsNullOrWhiteSpace(data.Text)) Library.Shelf.AddText(data.Text);
    }

    static async Task AddClipboard()
    {
        var clipboard = Application.Current!.Platform.Clipboard;
        var files = await clipboard.GetFilesAsync();
        if (files.Count > 0) { foreach (var f in files) Library.Shelf.AddFile(f.Path); return; }
        if (await clipboard.GetImageAsync() is { } image) { await Library.AddPictureAsync(Library.Shelf, image); return; }
        if (await clipboard.GetTextAsync() is { } text && !string.IsNullOrWhiteSpace(text)) Library.Shelf.AddText(text);
        else Toast.Show(L.T("The clipboard is empty"), ToastKind.Info);
    }
}
