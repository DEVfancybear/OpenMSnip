using AwAUI;
using AwAUI.Controls;
using AwAUI.Controls.Primitives;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using OpenMSnip.Shelf;

namespace OpenMSnip.Pictures;

/// <summary>
/// Shows one picture of a list and pages through the others. In memory are the shown picture, the next one and those that
/// were changed here. Files are never changed.
/// </summary>
public sealed partial class ViewerView : Component, IPictureHost
{
    public const float HeaderHeight = 42, StripHeight = 52;
    const float CellWidth = 56, ArrowStep = 140;

    /// <summary>A picture that was changed here, with what the editor needs to go on. "Open" says that the drawing is nowhere else yet.</summary>
    sealed record Change(Bitmap Image, Bitmap Base, IReadOnlyList<Annotation> Marks, float Scale, bool Open);
    /// <summary>A cell of the row of thumbnails. Equal cells are not built again.</summary>
    sealed record Cell(int Index, PictureItem Picture, Bitmap? Changed, bool Current);

    readonly Ref<Element> _root = new();
    readonly PictureSurface _surface;
    readonly ZoomBar _zoom;
    readonly ScrollController _stripScroll = new();
    readonly Func<object?, Node> _cellTemplate;
    readonly Func<object?, object> _cellKey = static c => ((Cell)c!).Index;
    readonly Dictionary<int, Change> _changes = [];
    IReadOnlyList<PictureItem> _pictures;
    List<Cell> _cells = [];
    int _index, _turn;
    Bitmap? _image;
    (int Index, Task<Bitmap?> Picture)? _ahead;
    EditorView? _editor;
    string? _message, _hint;
    bool _strip = true, _busy, _asking, _closed;

    public ViewerView(IReadOnlyList<PictureItem> pictures, int index)
    {
        _surface = new PictureSurface(this);
        _zoom = new ZoomBar(_surface);
        _cellTemplate = c => CellNode((Cell)c!);
        (_pictures, _index) = (pictures, index);
    }

    public ZoomStage Stage => _surface.Stage;
    public int Index => _index;
    public Bitmap? Picture => _image;
    /// <summary>Another list may take the place of this one: nothing that was drawn would be lost.</summary>
    public bool Replaceable => _editor is null && !_changes.Values.Any(c => c.Open);
    PictureItem Item => _pictures[_index];
    float Scale => _surface.Stage.DisplayScale;

    protected override void OnMount() { Go(_index, 1); Ui.FocusWhenReady(_root); }

    protected override void OnUnmount()
    {
        _closed = true;
        PicturePainter.Release([_image, .. _changes.Values.Select(c => c.Image), .. _changes.Values.Select(c => c.Base)]);
        (_image, _ahead) = (null, null);
        _changes.Clear();
    }

    /// <summary>Shows other pictures in the window that is already open.</summary>
    public void Open(IReadOnlyList<PictureItem> pictures, int index)
    {
        PicturePainter.Release(_image);
        (_pictures, _index, _ahead, _image) = (pictures, index, null, null);
        _changes.Clear();
        Go(index, 1);
    }

    // ---- paging ----

    int Wrap(int index) => (index % _pictures.Count + _pictures.Count) % _pictures.Count;
    void Page(int step) { if (_pictures.Count > 1) Go(Wrap(_index + step), step); }

    /// <summary>Shows a picture, or the next one in that direction that can be read.</summary>
    void Go(int index, int step) => Ui.Run("viewer", async () =>
    {
        int turn = ++_turn;
        var pictures = _pictures;
        for (int tries = 0; tries < pictures.Count; tries++, index = Wrap(index + step))
        {
            var image = index == _index && _image is not null ? _image : _changes.TryGetValue(index, out var change) ? change.Image : await (_ahead is { } ahead && ahead.Index == index ? ahead.Picture : pictures[index].Load());
            if (_closed || turn != _turn) return;
            if (image is null) continue;
            Present(index, image);
            Prepare(Wrap(index + step));
            return;
        }
        _message = L.T("The picture cannot be read");
        Present(_index, null);
    });

    void Present(int index, Bitmap? image)
    {
        if (!ReferenceEquals(image, _image)) PicturePainter.Release(_image);
        (_index, _image, _hint) = (index, image, null);
        if (image is not null) _message = null;
        _surface.Show(image);
        ReadText();
        ShowCells();
        Invalidate();
    }

    /// <summary>Reads the picture that probably comes next. The one that was read ahead before is let go.</summary>
    void Prepare(int index)
    {
        if (_ahead is { } old && old.Index != index && old.Index != _index && old.Picture.IsCompletedSuccessfully) PicturePainter.Release(old.Picture.Result);
        _ahead = index == _index || _changes.ContainsKey(index) ? null : _ahead is { } same && same.Index == index ? same : (index, _pictures[index].Load());
    }

    // ---- changes ----

    void Transform(Func<Bitmap, Bitmap> change) => Ui.Run("viewer", async () =>
    {
        if (_busy || _image is not { } before) return;
        int index = _index;
        _busy = true;
        try
        {
            var image = await Task.Run(() => change(before));
            if (!_closed && index == _index && ReferenceEquals(before, _image)) Keep(new Change(image, image, [], Scale, _changes.GetValueOrDefault(index)?.Open ?? false));
        }
        finally { _busy = false; }
    });

    void Keep(Change change)
    {
        // The owner of the list keeps what it receives, so nothing can be lost with the window.
        _changes[_index] = change with { Open = change.Open && Item.Edited is null };
        Item.Edited?.Invoke(change.Image);
        Present(_index, change.Image);
    }

    void Edit() => Ui.Run("viewer", async () =>
    {
        if (_busy || _editor is not null || _image is not { } image) return;
        int index = _index;
        var change = _changes.GetValueOrDefault(index);
        _busy = true;
        try
        {
            var original = change is null ? image : await Item.Load() ?? change.Base;
            if (_closed || index != _index) return;
            _editor = new EditorView(new EditRequest(change?.Base ?? image, change?.Scale ?? Scale, Item.Name) { Marks = change?.Marks ?? [], Original = original }, edited => EndEdit(edited, original, change));
            Invalidate();
        }
        finally { _busy = false; }
    });

    void EndEdit(EditedPicture? edited, Bitmap original, Change? before)
    {
        _editor = null;
        if (edited is not null && ReferenceEquals(edited.Image, original)) { if (_changes.ContainsKey(_index)) Restore(original); }
        else if (edited is not null && !(before is not null && ReferenceEquals(edited.Base, before.Base) && edited.Marks.SequenceEqual(before.Marks))) Keep(new Change(edited.Image, edited.Base, edited.Marks, before?.Scale ?? Scale, true));
        Invalidate();
        Ui.FocusWhenReady(_root);
    }

    void BackToOriginal() => Ui.Run("viewer", async () =>
    {
        int index = _index;
        if (_changes.ContainsKey(index) && await Item.Load() is { } original && index == _index && !_closed) Restore(original);
    });

    void Restore(Bitmap original)
    {
        _changes.Remove(_index);
        Item.Edited?.Invoke(original);
        Present(_index, original);
    }

    // ---- output ----

    /// <summary>A drawing that was copied, saved or stored is no longer lost with the window.</summary>
    void Deliver(Func<Bitmap, Task<bool>> action, bool close = false) => Ui.Run("viewer", async () =>
    {
        if (_image is not { } image) return;
        int index = _index;
        if (!await action(image)) return;
        if (_changes.TryGetValue(index, out var change) && ReferenceEquals(change.Image, image)) _changes[index] = change with { Open = false };
        if (close && !_closed) HostWindow?.Close();
    });

    void Copy(bool close = false) => Deliver(image => ImageActions.CopyImageAsync(image, L.T("Copied {0} × {1}", image.Width, image.Height)), close);
    void Save(bool choose) => Deliver(async image => (choose ? await ImageActions.SaveAsAsync(image) : await ImageActions.QuickSaveAsync(image)) is not null);
    void Pin() => Deliver(image => { App.Controller.Pins.Pin(image, Scale); return Task.FromResult(true); });
    void Recognize() { if (_image is { } image) App.Controller.RecognizeText(image, false); }
    void Shelve() => Deliver(async image => { await Library.AddPictureAsync(Library.Shelf, image); Toast.Show(L.T("Added to the shelf")); return true; });
    void Share() => Deliver(async image => { if (HostWindow is { } window) await ShareSheet.ShowAsync(window, image, Item.Name); return false; });

    void OpenElsewhere() => Ui.Run("viewer", async () =>
    {
        var platform = Application.Current!.Platform;
        if (Item.Path is { } path && await platform.Files.TryGetFileFromPathAsync(path) is { } file) await platform.Launcher.LaunchFileAsync(file);
    });

    /// <summary>The close button asks when something was drawn that is nowhere else.</summary>
    public void Closing(WindowClosingEventArgs e)
    {
        if (e.IsProgrammatic) return;
        _editor?.Closing(e);
        if (e.Cancel || Replaceable) return;
        e.Cancel = true;
        Leave();
    }

    void Leave() => Ui.Run("viewer", async () =>
    {
        if (_asking) return;
        if (!Replaceable)
        {
            _asking = true;
            try { if (!await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Discard the changes?"), L.T("What you drew and cropped is lost."), L.T("Discard"), L.T("Cancel"), destructive: true)) return; }
            finally { _asking = false; }
        }
        if (!_closed) HostWindow?.Close();
    });

    // ---- the picture ----

    /// <summary>The mouse only moves the picture. The text above it, when it is shown, takes what is meant for it.</summary>
    bool IPictureHost.Press(PointerEvent e, Point pixel) => false;
    void IPictureHost.Move(PointerEvent e, Point pixel) { }
    void IPictureHost.Release(PointerEvent e) { }
    string IPictureHost.Cursor(Point pixel) => "";
    void IPictureHost.Paint(DrawingContext dc) { }
    Node? IPictureHost.Above => TextLayer();
    void IPictureHost.Menu() { if (_image is not null && HostWindow is { } window) Menu().Show(window); }

    /// <summary>Every action, for the "more" button and the right mouse button.</summary>
    public PopupMenu Menu()
    {
        var menu = new PopupMenu()
            .Add(L.T("Copy") + "\tCtrl+C", () => Copy()).Add(L.T("Copy and close") + "\tCtrl+Enter", () => Copy(close: true)).Add(L.T("Recognize text") + "\tO", Recognize).Add(L.T("Select text in the picture") + "\tX", ToggleText, _selecting).Add(L.T("Pin to desktop") + "\tP", Pin).Add(L.T("Edit") + "\tE", Edit)
            .Separator()
            .Add(L.T("Add to shelf"), Shelve).Add(L.T("Save") + "\tCtrl+S", () => Save(false)).Add(L.T("Save as…") + "\tCtrl+Shift+S", () => Save(true)).Add(L.T("Share…"), Share);
        if (Item.Path is { } path) menu.Add(L.T("Show in folder"), () => ImageActions.Reveal(path)).Add(L.T("Open in the default app"), OpenElsewhere);
        menu.Separator()
            .Add(L.T("Rotate right") + "\tR", () => Transform(Pixels.RotateClockwise)).Add(L.T("Rotate left") + "\tShift+R", () => Transform(Pixels.RotateCounterClockwise)).Add(L.T("Flip horizontally") + "\tH", () => Transform(Pixels.FlipHorizontal));
        if (_changes.ContainsKey(_index)) menu.Add(L.T("Back to the original"), BackToOriginal);
        menu.Separator()
            .Add(L.T("Whole picture") + "\t0", _surface.FitToWindow).Add(L.T("Real size") + "\t1", () => _surface.ZoomTo(1)).Add(L.T("Checkerboard behind transparent places") + "\tT", ToggleCheckers, _surface.Checkers);
        if (_pictures.Count > 1) menu.Add(L.T("Row of small pictures") + "\tF", ToggleStrip, _strip);
        return menu;
    }

    void ToggleCheckers() => _surface.Checkers = !_surface.Checkers;
    void ToggleStrip() { _strip = !_strip; ShowCells(); Invalidate(); }

    // ---- keyboard ----

    void KeyDown(KeyEvent e)
    {
        if (!Handle(e)) return;
        e.PreventDefault();
        e.StopPropagation();
    }

    bool Handle(KeyEvent e)
    {
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control), shift = e.Modifiers.Has(KeyModifiers.Shift), several = _pictures.Count > 1;
        if (e.Modifiers.Has(KeyModifiers.Alt)) return false;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.ArrowLeft when several: Page(-1); return true;
            case PhysicalKey.ArrowRight when several: Page(1); return true;
            case PhysicalKey.ArrowLeft: _surface.ScrollBy(-ArrowStep, 0); return true;
            case PhysicalKey.ArrowRight: _surface.ScrollBy(ArrowStep, 0); return true;
            case PhysicalKey.ArrowUp: _surface.ScrollBy(0, -ArrowStep); return true;
            case PhysicalKey.ArrowDown: _surface.ScrollBy(0, ArrowStep); return true;
        }
        if (_surface.KeyDown(e)) return true;
        if (e.IsRepeat) return false;
        if (TextKey(e.PhysicalKey, ctrl)) return true;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.KeyC when ctrl: Copy(); return true;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter when ctrl: Copy(close: true); return true;
            case PhysicalKey.KeyS when ctrl: Save(shift); return true;
            case PhysicalKey.KeyW when ctrl: Leave(); return true;
            case PhysicalKey.Escape or PhysicalKey.Space: Leave(); return true;
        }
        if (ctrl) return false;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.KeyR: Transform(shift ? Pixels.RotateCounterClockwise : Pixels.RotateClockwise); return true;
            case PhysicalKey.KeyH: Transform(Pixels.FlipHorizontal); return true;
            case PhysicalKey.KeyO: Recognize(); return true;
            case PhysicalKey.KeyX: ToggleText(); return true;
            case PhysicalKey.KeyP: Pin(); return true;
            case PhysicalKey.KeyE: Edit(); return true;
            case PhysicalKey.KeyT: ToggleCheckers(); return true;
            case PhysicalKey.KeyF when several: ToggleStrip(); return true;
            default: return false;
        }
    }

    // ---- layout ----

    protected override string GlobalStyleSheet => """
        .pv { width: 100%; height: 100%; display: flex; flex-direction: column; outline: none; }
        .pv-head { height: 42px; flex-shrink: 0; padding: 0 10px; display: flex; flex-direction: row; align-items: center; gap: 3px; border-bottom: 1px solid var(--aw-border); }
        .pv-title { flex: 1; min-width: 0; padding: 0 6px; font-size: 13px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .pv-stage { position: relative; flex: 1; min-height: 0; width: 100%; background-color: #8080802e; }
        .pv-page { position: absolute; top: 50%; margin-top: -20px; width: 36px; height: 40px; border-radius: 9px; background-color: rgba(20,22,28,0.62); color: #fff; display: flex; align-items: center; justify-content: center; }
        .pv-page.prev { left: 10px; }
        .pv-page.next { right: 20px; }
        .pv-text { position: absolute; }
        .pv-note { position: absolute; left: 0; top: 0; width: 100%; height: 100%; display: flex; align-items: center; justify-content: center; }
        .pv-strip { height: 52px; flex-shrink: 0; width: 100%; display: flex; flex-direction: row; justify-content: center; align-items: center; border-top: 1px solid var(--aw-border); }
        .pv-cells { height: 48px; max-width: 100%; padding: 0; border: none; background-color: transparent; }
        .pv-cells [part="item"] { display: block; padding: 0; border: none; }
        .pv-cell { width: 48px; height: 36px; margin: 5px 4px; border-radius: 6px; border: 2px solid transparent; background-color: #80808030; cursor: pointer; }
        .pv-cell:hover { border-color: #8080808c; }
        .pv-cell.on { border-color: #3b82f6; }
        .pv-thumb { width: 44px; height: 32px; }
        """;

    void Hint(string? hint) { if (_hint != hint) { _hint = hint; Invalidate(); } }

    protected override Node Build() => _editor is { } editor ? editor : new Div
    {
        Class = "pv", Ref = _root, TabIndex = 0, OnKeyDown = KeyDown, OnPointerDown = _ => _root.Current?.Focus(),
        Children = [Header(), Viewport(), .. _strip && _pictures.Count > 1 ? [Strip()] : Array.Empty<Node>()],
    };

    Div Header()
    {
        bool any = _image is not null;
        Node Button(string icon, string tip, Action click, string? label = null, string css = "", bool active = false) => Ui.IconButton(icon, tip, _ => click(), active, enabled: any, hover: Hint, css: css, label: label);
        return new Div
        {
            Class = "pv-head", Children =
            [
                new Text(_hint ?? Title()) { Class = "pv-title" }, _zoom, new Div { Class = "sep" },
                Button("text", L.T("Select text in the picture") + " (X)", ToggleText, active: _selecting), Button("ocr", L.T("Recognize text") + " (O)", Recognize), Button("pin", L.T("Pin to desktop") + " (P)", Pin), Button("pen", L.T("Edit") + " (E)", Edit),
                Button("save", L.T("Save") + " (Ctrl+S)", () => Save(false)), Button("copy", L.T("Copy") + " (Ctrl+C)", () => Copy(), L.T("Copy"), "primary"),
                Button("more", L.T("More actions"), () => ((IPictureHost)this).Menu()),
            ],
        };
    }

    string Title()
    {
        List<string> parts = [Item.Name];
        if (_image is { } image) parts.Add($"{image.Width} × {image.Height}");
        if (_pictures.Count > 1) parts.Add($"{_index + 1} / {_pictures.Count}");
        if (Item.Taken is { } taken) parts.Add(taken.ToString("g"));
        return string.Join("  ·  ", parts);
    }

    Div Viewport()
    {
        var children = new NodeList { _surface };
        if (_message is not null) children.Add(new Div { Class = "pv-note muted", Children = [new Text(_message)] });
        if (_pictures.Count > 1) { children.Add(PageButton("chevron-left", "prev", L.T("Previous picture") + " (←)", -1)); children.Add(PageButton("chevron-right", "next", L.T("Next picture") + " (→)", 1)); }
        return new Div { Class = "pv-stage", Children = children };
    }

    Div PageButton(string icon, string side, string tip, int step) => new()
    {
        Key = side, Class = "pv-page " + side, Role = Role.Button, AriaLabel = tip, Children = [Icons.Get(icon)],
        OnClick = e => { e.StopPropagation(); Page(step); }, OnPointerDown = e => e.StopPropagation(), OnDoubleClick = e => e.StopPropagation(),
        OnPointerEnter = _ => Hint(tip), OnPointerLeave = _ => Hint(null),
    };

    // ---- small pictures ----

    void ShowCells()
    {
        if (!_strip || _pictures.Count < 2) return;
        _cells = [with(capacity: _pictures.Count), .. _pictures.Select((p, i) => new Cell(i, p, _changes.GetValueOrDefault(i)?.Image, i == _index))];
        // After the build, when the row knows how wide it is.
        Ui.After(30, () =>
        {
            if (_closed || _stripScroll.ViewportSize.Width is not (> 0 and var width)) return;
            double left = _index * CellWidth, at = _stripScroll.OffsetX;
            if (left < at || left + CellWidth > at + width) _stripScroll.JumpTo(left - (width - CellWidth) / 2, 0);
        });
    }

    Div Strip() => new()
    {
        Class = "pv-strip", AriaLabel = L.T("Row of small pictures"),
        OnWheel = e => { e.PreventDefault(); e.StopPropagation(); _stripScroll.JumpTo(_stripScroll.OffsetX + e.DeltaX + e.DeltaY, 0); },
        Children =
        [
            new ItemsRepeater
            {
                Class = "pv-cells", Style = $"width:{_cells.Count * CellWidth}px", Orientation = Orientation.Horizontal, ItemWidth = CellWidth, Overscan = 2,
                ItemsSource = _cells, ItemTemplate = _cellTemplate, ItemKey = _cellKey, ScrollController = _stripScroll,
            },
        ],
    };

    Div CellNode(Cell cell) => new()
    {
        Class = ClassValue.Cx("pv-cell", ("on", cell.Current)), Role = Role.Button, AriaLabel = L.T("Picture {0}", cell.Index + 1), OnClick = _ => { if (cell.Index != _index) Go(cell.Index, 1); },
        Children = [new LazyThumb((object?)cell.Changed ?? cell.Picture, () => cell.Changed is { } changed ? Task.FromResult<Bitmap?>(changed) : cell.Picture.LoadSmall(96), 96, "pv-thumb", cover: true)],
    };
}
