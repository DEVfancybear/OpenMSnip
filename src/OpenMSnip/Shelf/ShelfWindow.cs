using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Pins;
using OpenMSnip.Services;

namespace OpenMSnip.Shelf;

/// <summary>A strip at the top of the screen for pictures, files and text that are needed again soon.</summary>
public sealed class ShelfWindow : IDisposable
{
    const int LeftButton = 0x01, Escape = 0x1B;
    const float Height = 176;
    readonly CancellationTokenSource _stop = new();
    readonly ShelfWatch _watch = new();
    Window? _window;
    ShelfView? _view;
    Display? _display;
    ShelfTrigger? _trigger;
    PixelRect _bounds;
    bool _held;

    /// <summary>Mouse buttons and keys, whichever program has the focus. Replaced by tests.</summary>
    internal static Func<int, int> KeyState = vk => Win32.GetAsyncKeyState(vk);
    /// <summary>Games, videos and presentations use the whole screen.</summary>
    internal static Func<Display, bool> IsFullScreen = WindowFinder.IsFullScreen;
    internal static Func<long> Clock = () => Environment.TickCount64;
    /// <summary>
    /// Explorer, browsers and most programs drag files, pictures and text with a small picture at the pointer, which is a window of
    /// this class. A window that is moved, a tab or a selection has none.
    /// </summary>
    internal static Func<bool> IsCarrying = () => Win32.FindWindowW("SysDragImage", null) is var picture and not 0 && Win32.IsWindowVisible(picture) != 0;

    public bool IsOpen => _window is { IsClosed: false };
    /// <summary>Stays open until it is closed by hand.</summary>
    public bool IsKept { get; private set; }
    static bool Always => App.Config.ShelfTrigger == ShelfTrigger.AlwaysShown;
    internal PixelRect Bounds => _bounds;
    internal float Scale => _display?.Scale ?? 1;

    public ShelfWindow() => Ui.Run("shelf", Watch);

    public void Toggle() { if (IsOpen) Close(); else Open(Displays.UnderCursor(), byHand: true); }

    /// <summary>A change in the settings takes effect at once.</summary>
    public void Apply()
    {
        if (App.Config.ShelfTrigger == _trigger) return;
        bool before = _trigger == ShelfTrigger.AlwaysShown;
        _trigger = App.Config.ShelfTrigger;
        if (Always) Open(Displays.UnderCursor(), byHand: true); else if (before && !IsKept) Close();
    }

    /// <summary>Something came by itself. A shelf that is always shown comes back even after it was closed.</summary>
    public void Arrived() { if (Always) Open(Displays.UnderCursor(), byHand: true); }

    public void ToggleKept()
    {
        IsKept = !IsKept;
        Stand();
        _view?.Refresh();
        _watch.Opened(Clock(), byHand: false);
    }

    void Open(Display d, bool byHand)
    {
        _watch.Opened(Clock(), byHand);
        if (IsOpen) return;
        // Presses from before do not count.
        foreach (int vk in (ReadOnlySpan<int>)[LeftButton, Escape]) KeyState(vk);
        _display = d;
        _bounds = BoundsFor(Library.Shelf.Items.Count, d);
        _view = new ShelfView(this);
        _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Shelf", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, Size = new Size(_bounds.Width / d.Scale, _bounds.Height / d.Scale), Position = new Point(_bounds.X / d.Scale, _bounds.Y / d.Scale),
        }) { Content = _view };
        _window.Show();
        _window.Place(_bounds, d.Scale);
        Stand();
        // A file that was moved in the meantime can only disappoint.
        Task.Run(Library.Shelf.Refresh);
    }

    /// <summary>A shelf that stays would be in the way on every screenshot.</summary>
    void Stand() => _window?.ExcludeFromCapture(IsKept || Always);

    static PixelRect BoundsFor(int cards, Display d)
    {
        float width = MathF.Min(cards == 0 ? 440 : Math.Clamp(ShelfView.WidthOf(cards), 360, 1140), d.Bounds.Width / d.Scale - 40);
        int w = (int)MathF.Round(width * d.Scale), h = (int)MathF.Round(Height * d.Scale);
        return new PixelRect(d.WorkArea.X + (d.WorkArea.Width - w) / 2, d.WorkArea.Y, w, h);
    }

    /// <summary>The strip is as wide as its cards need.</summary>
    internal void Fit(int cards)
    {
        if (!IsOpen || _display is not { } d || BoundsFor(cards, d) is var bounds && bounds == _bounds) return;
        _bounds = bounds;
        _window!.Place(bounds, d.Scale);
    }

    internal void Hint(string? text) { if (text is null || _display is not { } d) Tip.Hide(); else Tip.Show(text, _bounds, d); }

    public void Close()
    {
        IsKept = false;
        Tip.Hide();
        _window?.Close();
        _window = null;
    }

    /// <summary>Asking for the pointer a few times a second costs nothing measurable.</summary>
    async Task Watch()
    {
        while (!_stop.IsCancellationRequested)
        {
            await Task.Delay(IsOpen || _watch.IsResting ? 60 : 120, _stop.Token);
            Look();
        }
    }

    internal void Look()
    {
        long time = Clock();
        if (IsOpen)
        {
            if (Always || IsKept || _view!.IsBusy) _watch.Opened(time, byHand: false);
            else if (_watch.ShouldClose(Moment(time, _display!))) Close();
            return;
        }
        if (App.Config.ShelfTrigger == ShelfTrigger.ManualOnly || Capture.CaptureSession.IsActive) return;
        var p = Win32.CursorPosition;
        var d = Displays.At(p.X, p.Y);
        if (_watch.ShouldOpen(Moment(time, d), Library.Shelf.Items.Count == 0) && !IsFullScreen(d)) Open(d, byHand: false);
    }

    ShelfMoment Moment(long time, Display d)
    {
        var p = Win32.CursorPosition;
        // The lowest bit tells of a press since the last question, so quick ones are not missed. A button that is still held is no new press.
        int button = KeyState(LeftButton);
        bool held = (button & 0x8000) != 0, inside = IsOpen && p.X >= _bounds.X && p.X < _bounds.Right && p.Y >= _bounds.Y && p.Y < _bounds.Bottom, atEdge = p.Y <= d.Bounds.Y + 1 && Math.Abs(p.X - (d.Bounds.X + d.Bounds.Width / 2)) < d.Bounds.Width * 0.18;
        bool clicked = (button & 1) != 0 || held && !_held;
        _held = held;
        int near = (int)(24 * d.Scale);
        return new ShelfMoment(time, atEdge, AtTop: !inside && d.Contains(p.X, p.Y) && p.Y < d.Bounds.Y + 30 * d.Scale,
            Near: p.X >= _bounds.X - near && p.X < _bounds.Right + near && p.Y < _bounds.Bottom + near, inside, held, clicked,
            Carrying: held && atEdge && IsCarrying(), Alt: (KeyState(InputSimulator.Alt) & 0x8000) != 0, Escape: KeyState(Escape) != 0);
    }

    public void Dispose() { _stop.Cancel(); Close(); }
}

sealed class ShelfView(ShelfWindow owner) : Component
{
    const float CardWidth = 116, Gap = 8, Page = 340;
    /// <summary>Chosen cards in the order in which they were chosen, which is the order of a collage.</summary>
    readonly List<string> _chosen = [];
    readonly ScrollController _scroll = new();
    string? _hover;
    bool _over, _menu, _dragging;
    (string Id, Point At)? _pressed;

    /// <summary>The space for this many cards without scrolling.</summary>
    public static float WidthOf(int cards) => cards * (CardWidth + Gap) - Gap + 42;

    public void Refresh() => Invalidate();

    /// <summary>A menu is open or a card is on its way to another program.</summary>
    public bool IsBusy => _menu || _dragging;

    protected override void OnMount() => Library.Shelf.Changed += Changed;
    protected override void OnUnmount() => Library.Shelf.Changed -= Changed;
    void Changed() => Ui.Post(() =>
    {
        var items = Library.Shelf.Items;
        HashSet<string> known = [with(capacity: items.Count), .. items.Select(i => i.Id)];
        _chosen.RemoveAll(id => !known.Contains(id));
        owner.Fit(items.Count);
        Invalidate();
    });

    protected override string GlobalStyleSheet => Theme.Css + """
        .sh { width: 100%; height: 100%; padding: 0 10px 12px 10px; }
        .sh-panel { width: 100%; height: 100%; border-top-left-radius: 0; border-top-right-radius: 0; border-top-width: 0; padding: 6px 10px 10px 10px; display: flex; flex-direction: column; gap: 6px; }
        .sh-over { border-color: #3b82f6; background-color: #22304af2; }
        .sh-body { position: relative; flex: 1; min-height: 0; display: flex; flex-direction: column; }
        .sh-list { flex: 1; min-height: 0; display: flex; flex-direction: row; gap: 8px; overflow-x: auto; overflow-y: hidden; scrollbar-width: none; }
        .sh-page { position: absolute; top: 34px; width: 26px; height: 40px; border-radius: 8px; background-color: #15181eee; border: 1px solid #ffffff26; display: flex; align-items: center; justify-content: center; color: #e8eaf0; cursor: pointer; }
        .sh-page:hover { background-color: #2b3140; }
        .sh-left { left: 2px; }
        .sh-right { right: 2px; }
        .sh-card { position: relative; width: 116px; height: 100%; flex-shrink: 0; border-radius: 8px; padding: 4px; background-color: #ffffff12; border: 1px solid #ffffff14; cursor: pointer; display: flex; flex-direction: column; gap: 3px; }
        .sh-card:hover { background-color: #ffffff20; }
        .sh-card.on { border-color: #3b82f6; background-color: #3b82f633; }
        .sh-thumb { flex: 1; min-height: 0; width: 100%; }
        .sh-text { flex: 1; min-height: 0; overflow: hidden; font-size: 11px; line-height: 1.3; color: #cfd5e2; padding: 2px 4px; }
        .sh-foot { display: flex; flex-direction: row; gap: 5px; padding: 0 3px; font-size: 10.5px; color: #dfe3ec; }
        .sh-name { flex: 1; min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .sh-kind { flex-shrink: 0; white-space: nowrap; color: #a9b1c2; }
        .sh-tools { position: absolute; left: 4px; right: 4px; bottom: 21px; display: flex; flex-direction: row; justify-content: center; border-radius: 7px; background-color: #15181ee6; }
        .sh-tools .ib, .sh-remove .ib { min-width: 25px; width: 25px; height: 25px; padding: 0; }
        .sh-remove { position: absolute; right: 4px; top: 4px; border-radius: 7px; background-color: #15181ee6; }
        .sh-order { position: absolute; left: 6px; top: 6px; min-width: 20px; height: 20px; padding: 0 5px; border-radius: 10px; display: flex; align-items: center; justify-content: center; font-size: 11px; font-weight: 700; color: #ffffff; background-color: #3b82f6; border: 1px solid #ffffffcc; }
        .sh-empty { flex: 1; display: flex; align-items: center; justify-content: center; color: #a9b1c2; }
        .sh-title { overflow: hidden; text-overflow: ellipsis; }
        """;

    IReadOnlyList<StoredItem> Chosen { get { var items = Library.Shelf.Items; return [.. _chosen.Select(id => items.FirstOrDefault(i => i.Id == id)).OfType<StoredItem>()]; } }

    protected override Node Build()
    {
        var items = Library.Shelf.Items;
        var chosen = Chosen;
        int pictures = chosen.Count(Library.IsPicture);
        var join = pictures > 0 ? L.T("Join the pictures ({0})", pictures) : L.T("Join the pictures");
        return new Div
        {
            Class = "root sh", Children = [new Div
            {
                Class = Cx("panel sh-panel", ("sh-over", _over)),
                OnDragOver = e => { e.Effect = DragDropEffects.Copy; if (!_over) { _over = true; Invalidate(); } },
                OnDragLeave = _ => { _over = false; Invalidate(); },
                // A card dropped back on the shelf is already there.
                OnDrop = e => { _over = false; e.Effect = DragDropEffects.Copy; Invalidate(); if (!_dragging) { var data = e.Data; Ui.Run("shelf", () => Library.AddAsync(data)); } },
                Children =
                [
                    Ui.Row(
                        new Text(chosen.Count > 0 ? L.T("{0} selected", chosen.Count) : L.T("Shelf · {0}", items.Count)) { Class = "ib-label grow sh-title" },
                        chosen.Count > 0 ? Ui.IconButton("copy", L.T("Copy the files"), _ => CopyFiles(chosen), hover: owner.Hint) : null,
                        chosen.Count > 0 ? Ui.IconButton("trash", L.T("Remove from the shelf"), _ => Library.Shelf.Remove(chosen.Select(i => i.Id)), hover: owner.Hint, css: "danger") : null,
                        Ui.IconButton("collage", join, _ => Join(pictures > 0 ? chosen : [.. items.Where(Library.IsPicture).Take(2).Reverse()]), hover: owner.Hint, enabled: items.Any(Library.IsPicture), label: pictures > 0 ? pictures.ToString() : null),
                        Ui.IconButton("plus", L.T("Add the clipboard"), _ => Ui.Run("shelf", AddClipboard), hover: owner.Hint),
                        Ui.IconButton("history", L.T("History"), _ => { HistoryView.Show(); Leave(); }, hover: owner.Hint),
                        Ui.IconButton("pin", owner.IsKept ? L.T("Close by itself again") : L.T("Keep the shelf open"), _ => owner.ToggleKept(), active: owner.IsKept, hover: owner.Hint),
                        Ui.IconButton("close", L.T("Close"), _ => owner.Close(), hover: owner.Hint, css: "danger")),
                    items.Count == 0
                        ? new Div { Class = "sh-empty", Children = [new Text(L.T("Drop pictures, files or text here"))] }
                        : new Div { Class = "sh-body", Children = Cards(items) },
                ],
            }],
        };
    }

    NodeList Cards(IReadOnlyList<StoredItem> items)
    {
        var list = new NodeList { new Div { Class = "sh-list", ScrollController = _scroll, Children = [.. items.Select(Card)], OnWheel = e => { e.PreventDefault(); Scroll(e.DeltaY < 0 ? -120 : 120); } } };
        if (owner.Bounds.Width >= WidthOf(items.Count) * owner.Scale) return list;
        Div Arrow(string icon, string name, string css, float by) => new() { Class = "sh-page " + css, Role = Role.Button, AriaLabel = name, Children = [Icons.Get(icon)], OnClick = _ => Scroll(by) };
        list.Add(Arrow("chevron-left", L.T("Previous"), "sh-left", -Page));
        list.Add(Arrow("chevron-right", L.T("Next"), "sh-right", Page));
        return list;
    }

    void Scroll(float by) => _ = _scroll.ScrollTo(_scroll.OffsetX + by, 0, new ScrollAnimation());

    /// <summary>The shelf goes out of the way of a window that it opened, unless it is to stay.</summary>
    void Leave() { if (!owner.IsKept) owner.Close(); }

    void Join(IReadOnlyList<StoredItem> items) { Library.OpenCollage(items); Leave(); }

    static string TimeOf(StoredItem item) => item.Added.Date == DateTime.Today ? $"{item.Added:HH:mm}" : $"{item.Added:dd/MM HH:mm}";

    static (string Name, string Kind) Caption(StoredItem item) => item switch
    {
        StoredPicture p => (TimeOf(p), Library.SizeOf(p) is { } s ? $"{s.Width}×{s.Height}" : ""),
        StoredFile f => (Path.GetFileNameWithoutExtension(f.Name), Path.GetExtension(f.Name).TrimStart('.').ToUpperInvariant() is { Length: > 0 } type ? type : L.T("Folder")),
        StoredText t => (TimeOf(t), L.T("{0} characters", t.Content.Length)),
    };

    Node Card(StoredItem item)
    {
        bool picture = Library.IsPicture(item);
        int order = _chosen.IndexOf(item.Id) + 1;
        void BeginDrag(PointerEvent e)
        {
            if (_pressed is not { } p || p.Id != item.Id) return;
            _pressed = null;
            var source = e.CurrentTarget as Element;
            Ui.Run("shelf", () => DragOut(source, item));
        }
        var (name, kind) = Caption(item);
        var children = new NodeList();
        if (item is StoredText { Content: var content }) children.Add(new Text(content.Length > 220 ? content[..220] : content) { Class = "sh-text" });
        else if (Library.Thumbnail(item, Invalidate) is { } thumb) children.Add(Thumb.Node(thumb, "sh-thumb", cover: picture));
        else children.Add(new Div { Class = "sh-empty", Children = [Icons.Get(picture ? "image" : Path.HasExtension(item.Path) ? "file" : "folder", 28)] });
        children.Add(new Div { Class = "sh-foot", Children = [new Text(name) { Class = "sh-name" }, new Text(kind) { Class = "sh-kind" }] });
        if (order > 0) children.Add(new Div { Class = "sh-order", Children = [new Text(order.ToString())] });
        if (_hover == item.Id)
        {
            var tools = new NodeList { Ui.IconButton("copy", item is StoredText ? L.T("Copy text") : L.T("Copy"), _ => Library.Copy(item), hover: owner.Hint) };
            if (picture || item is StoredText) tools.Add(Ui.IconButton("pin", L.T("Pin to desktop"), _ => Library.Pin(item, Displays.UnderCursor().Scale), hover: owner.Hint));
            else tools.Add(Ui.IconButton("folder", L.T("Show in folder"), _ => ImageActions.Reveal(item.Path), hover: owner.Hint));
            if (picture)
            {
                tools.Add(Ui.IconButton("pen", L.T("Edit"), _ => Edit(item), hover: owner.Hint));
                tools.Add(Ui.IconButton("ocr", L.T("Recognize text"), _ => Recognize(item), hover: owner.Hint));
            }
            children.Add(new Div { Key = "tools", Class = "sh-tools", Children = tools });
            children.Add(new Div { Key = "remove", Class = "sh-remove", Children = [Ui.IconButton("close", L.T("Remove"), _ => Library.Shelf.Remove([item.Id]), hover: owner.Hint, css: "danger")] });
        }
        return new Div
        {
            Key = item.Id, Class = Cx("sh-card", ("on", order > 0)), Children = children, AriaLabel = item.Name,
            OnPointerEnter = _ => { _hover = item.Id; Invalidate(); },
            OnPointerLeave = e =>
            {
                if (_hover == item.Id) { _hover = null; Invalidate(); }
                // A quick movement leaves the card before a move is reported inside it.
                BeginDrag(e);
            },
            OnClick = e =>
            {
                if (!e.Modifiers.Has(KeyModifiers.Control)) { Library.Copy(item); return; }
                if (!_chosen.Remove(item.Id)) _chosen.Add(item.Id);
                Invalidate();
            },
            OnPointerDown = e => { if (e.Button == PointerButtons.Right) ShowMenu(item); else if (e.Button == PointerButtons.Left) _pressed = (item.Id, e.Position); }, OnPointerUp = _ => _pressed = null,
            OnPointerMove = e => { if (_pressed is { } p && MathF.Abs(e.Position.X - p.At.X) + MathF.Abs(e.Position.Y - p.At.Y) >= 7) BeginDrag(e); },
        };
    }

    // ---- commands of a card ----

    void Edit(StoredItem item)
    {
        float scale = Displays.UnderCursor().Scale;
        Library.With(item, image => { Pictures.PictureEditor.Show(image, scale, done: edited => Ui.Run("shelf", () => Library.KeepAsync(edited))); Leave(); });
    }

    void Recognize(StoredItem item) => Library.With(item, image => { App.Controller.RecognizeText(image, false); Leave(); });

    void ShowMenu(StoredItem item)
    {
        if (HostWindow is not { } window) return;
        _menu = true;
        try { Menu(item).Show(window); } finally { _menu = false; }
    }

    PopupMenu Menu(StoredItem item)
    {
        var menu = new PopupMenu();
        if (Library.IsPicture(item))
            menu.Add(L.T("Show large"), () => { Library.Preview(Library.Shelf.Items, item); Leave(); }).Separator()
                .Add(L.T("Copy"), () => Library.Copy(item))
                .Add(L.T("Pin to desktop"), () => Library.Pin(item, Displays.UnderCursor().Scale))
                .Add(L.T("Edit"), () => Edit(item))
                .Add(L.T("Recognize text"), () => Recognize(item));
        else if (item is StoredText)
            menu.Add(L.T("Copy text"), () => Library.Copy(item)).Add(L.T("Pin as a note"), () => Library.Pin(item, Displays.UnderCursor().Scale));
        else menu.Add(L.T("Open"), () => Library.Open(item));
        if (item is not StoredText)
            menu.Add(L.T("Copy the file"), () => Ui.Run("shelf", () => Library.CopyFileAsync(item))).Add(L.T("Show in folder"), () => ImageActions.Reveal(item.Path));
        return menu.Separator().Add(L.T("Remove"), () => Library.Shelf.Remove([item.Id]));
    }

    /// <summary>Drags the selection, or only this card when it is not part of the selection.</summary>
    async Task DragOut(Element? source, StoredItem item)
    {
        var items = _chosen.Contains(item.Id) ? Chosen : [item];
        if (source is null || await Library.TransferAsync(items) is not { } data) return;
        _dragging = true;
        try { await source.StartDragAsync(data); } finally { _dragging = false; }
    }

    static void CopyFiles(IReadOnlyList<StoredItem> items) => Ui.Run("shelf", async () =>
    {
        List<string> files = [with(capacity: items.Count), .. items.Where(i => i is not StoredText).Select(i => i.Path)];
        if (files.Count == 0) { ImageActions.CopyText(string.Join("\n", items.Select(i => i.Text))); return; }
        if (await ImageActions.CopyFilesAsync(files)) Toast.Show(L.T("Copied {0} files", files.Count));
    });

    static async Task AddClipboard()
    {
        var clipboard = Application.Current!.Platform.Clipboard;
        await Library.AddAsync(new DataTransfer { Files = [.. await clipboard.GetFilesAsync()], Text = await clipboard.GetTextAsync() }, await clipboard.GetImageAsync());
    }
}
