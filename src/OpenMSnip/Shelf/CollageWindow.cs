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

/// <summary>Joins several pictures into one, with a live preview. This part holds the pictures and what is done with them.</summary>
public sealed partial class CollageView : Component
{
    const int PreviewSide = 1440, ThumbSide = 240, RecentShown = 10, RecentAtStart = 2;

    /// <summary>One picture of the collage. "Edit" lets the marks on it be changed again.</summary>
    sealed record Source(int Id, Bitmap Image, Bitmap Original, Bitmap Thumb)
    {
        public EditedPicture? Edit { get; init; }
        public Source With(Bitmap image, EditedPicture? edit) => this with { Image = image, Thumb = Reduce(image), Edit = edit };
    }

    /// <summary>The joined picture after it was drawn on. "Joined" is what it was before, made with "Options".</summary>
    sealed record Drawing(EditedPicture Picture, Bitmap Joined, CollageOptions Options);

    readonly List<Source> _sources = [];
    readonly Ref<Element> _root = new(), _surface = new();
    readonly ScrollController _listScroll = new();
    readonly float _scale = Displays.UnderCursor().Scale;
    CollageOptions _options = App.Config.Collage;
    PicturePainter? _preview;
    Drawing? _drawing;
    EditorView? _editor;
    int _selected = -1, _ids, _version, _stored = -1;
    bool _rendering, _stale, _busy, _asking, _undelivered, _closed;

    internal CollageView(IEnumerable<Bitmap> images) { foreach (var i in images) Add(i); }

    /// <summary>Without pictures it starts with the last screenshots.</summary>
    public static Window Show(IReadOnlyList<Bitmap> images)
    {
        var view = new CollageView(images);
        var window = ToolWindow.Show(L.T("Join pictures"), view, new Size(1060, 700), min: new Size(820, 540));
        LetterKeys.Serve(window);
        window.ClosingRequested += view.Closing;
        if (images.Count == 0) view.AddItems(Library.History.Items.Take(RecentAtStart).Reverse());
        return window;
    }

    /// <summary>Joins cards of the shelf. Texts become pictures of notes.</summary>
    public static void Open(IEnumerable<StoredItem> items) => Ui.Run("collage", async () =>
    {
        var images = new List<Bitmap>();
        foreach (var i in items) if (await LoadAsync(i) is { } image) images.Add(image);
        if (images.Count == 0) Toast.Show(L.T("Choose some pictures first"), ToastKind.Info); else Show(images);
    });

    static async Task<Bitmap?> LoadAsync(StoredItem item) =>
        Library.IsPicture(item) ? await ImageActions.LoadAsync(item.Path) : string.IsNullOrWhiteSpace(item.Text) ? null : Note(item.Text, Displays.UnderCursor().Scale);

    /// <summary>A text as a sheet of paper.</summary>
    internal static Bitmap Note(string text, float scale)
    {
        const float width = 460, margin = 24;
        text = text.Trim();
        if (text.Length > 3000) text = text[..3000] + "…";
        var layout = TextRendering.Layout(text.ReplaceLineEndings("\n"), 15, Color.Parse("#2b2f38"), maxWidth: width);
        var size = new Size(MathF.Max(200, MathF.Ceiling(layout.Width)) + margin * 2, MathF.Ceiling(layout.Height) + margin * 2);
        return Pixels.Render(new PixelSize((int)(size.Width * scale), (int)(size.Height * scale)), scale, dc => layout.Paint(dc, new Point(margin, margin)), Color.Parse("#fffbe8"));
    }

    static Bitmap Reduce(Bitmap image)
    {
        float scale = Math.Min(1, (float)ThumbSide / Math.Max(image.Width, image.Height));
        return scale == 1 ? image : image.Resize(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)));
    }

    protected override void OnMount() { Refresh(); Ui.FocusWhenReady(_root); }

    protected override void OnUnmount()
    {
        _closed = true;
        _preview?.Forget();
        PicturePainter.Release([_preview?.Image, _drawing?.Picture.Image, _drawing?.Joined, .. _sources.Select(s => s.Image)]);
        (_preview, _drawing) = (null, null);
        _sources.Clear();
        App.Config.Collage = _options;
        App.SaveConfig();
    }

    // ---- preview ----

    /// <summary>Draws a small version in the background. While one is drawn, only the newest request waits.</summary>
    void Refresh()
    {
        Invalidate();
        _stale = true;
        if (!_rendering) Ui.Run("collage", RenderAsync);
    }

    async Task RenderAsync()
    {
        _rendering = true;
        try
        {
            while (_stale && !_closed)
            {
                await Task.Delay(30);
                _stale = false;
                var (images, options, drawing) = (Images(), _options, _drawing);
                var picture = images.Length == 0 ? null : drawing is not null ? drawing.Picture.Image : await Task.Run(() => Collage.Render(images, options, PreviewSide));
                if (_closed) return;
                if (!ReferenceEquals(_preview?.Image, picture)) PicturePainter.Release(_preview?.Image);
                _preview?.Forget();
                _preview = picture is null ? null : new PicturePainter(picture, () => (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint());
                Invalidate();
                (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
            }
        }
        finally { _rendering = false; }
    }

    internal IReadOnlyList<Bitmap> Pictures => Images();
    internal CollageOptions Options => _options;
    Bitmap[] Images() => [.. _sources.Select(s => s.Image)];
    PixelSize OutputSize => _drawing is { } d ? Collage.OutputSize(d.Picture.Image.Size, _options.Percent) : Collage.OutputSize([.. _sources.Select(s => s.Image.Size)], _options);

    /// <summary>The joined picture in the chosen size.</summary>
    async Task<Bitmap> ResultAsync()
    {
        var (images, options, drawing) = (Images(), _options, _drawing);
        return await Task.Run(() => drawing is null ? Collage.Render(images, options) : Collage.Resized(drawing.Picture.Image, options.Percent));
    }

    // ---- what is joined ----

    void Set(CollageOptions options) { _options = options; Rearranged(); }
    /// <summary>The size of the result changes neither the preview nor what was drawn on it.</summary>
    void SetPercent(int percent) { _options = _options with { Percent = percent }; _version++; Invalidate(); }
    /// <summary>The own text of the watermark stays.</summary>
    void ResetStyle() { _custom = false; Set(new CollageOptions { Watermark = new() { Text = _options.Watermark.Text } }); }

    /// <summary>Marks belong to the old arrangement, so they are put aside. For a moment they can be brought back.</summary>
    void Rearranged()
    {
        _version++;
        if (_drawing is { } drawing)
        {
            (_drawing, bool open) = (null, _undelivered);
            _undelivered = false;
            if (_sources.Count > 0)
                Toast.Show(L.T("The arrangement has changed. What you drew was put aside."), ToastKind.Info, seconds: 7.5, actions: new ToastAction(L.T("Restore the drawing"), () =>
                {
                    if (_closed || _sources.Count == 0) return;
                    // With the arrangement that it was drawn on, so that the panel shows what is seen.
                    (_drawing, _undelivered, _options, _custom) = (drawing, open, drawing.Options with { Percent = _options.Percent }, false);
                    _version++;
                    Refresh();
                }));
        }
        Refresh();
    }

    void Add(Bitmap image) => _sources.Add(new Source(_ids++, image, image, Reduce(image)));

    void AddAll(IReadOnlyList<Bitmap> images)
    {
        if (images.Count == 0 || _closed) return;
        foreach (var i in images) Add(i);
        Rearranged();
    }

    void AddItems(IEnumerable<StoredItem> items) => Ui.Run("collage", async () =>
    {
        var images = new List<Bitmap>();
        foreach (var i in items) if (await LoadAsync(i) is { } image) images.Add(image);
        AddAll(images);
    });

    void AddFiles() => Ui.Run("collage", async () =>
    {
        var type = new FilePickerFileType(L.T("Pictures"));
        foreach (var p in (string[])["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp", "*.tif", "*.tiff"]) type.Patterns.Add(p);
        var options = new FilePickerOptions { Title = L.T("Add pictures"), AllowMultiple = true };
        options.FileTypes.Add(type);
        var picked = await Application.Current!.Platform.Files.PickFilesAsync(options);
        if (picked.Status == PickerStatus.Ok && picked.Value is not null) await AddFilesAsync(picked.Value);
    });

    async Task<bool> AddFilesAsync(IEnumerable<StorageFile> files)
    {
        var images = new List<Bitmap>();
        foreach (var f in files) if (f.Path is { } path && await ImageActions.LoadAsync(path) is { } image) images.Add(image);
        AddAll(images);
        return images.Count > 0;
    }

    /// <summary>Files come first: programs that copy a picture file often put a small picture of it beside it.</summary>
    void Paste() => Ui.Run("collage", async () =>
    {
        var clipboard = Application.Current!.Platform.Clipboard;
        if (await AddFilesAsync(await clipboard.GetFilesAsync())) return;
        if (await ClipboardPicture.ReadAsync() is { } image) AddAll([image]);
        else Toast.Show(L.T("There is no picture in the clipboard"), ToastKind.Info);
    });

    void Drop(DataTransfer data) => Ui.Run("collage", async () =>
    {
        if (!await AddFilesAsync(data.Files)) Toast.Show(L.T("Only pictures can be joined"), ToastKind.Info);
    });

    void RecentMenu()
    {
        if (HostWindow is not { } window) return;
        var menu = new PopupMenu();
        foreach (var item in Library.History.Items.Take(RecentShown))
        {
            var time = item.Added.Date == DateTime.Today ? item.Added.ToString("HH:mm:ss") : item.Added.ToString("g");
            menu.Add(PngHeader.Size(item.Path) is { } size ? $"{time}  ·  {size.Width} × {size.Height}" : time, () => AddItems([item]));
        }
        menu.Show(window);
    }

    bool Movable(int by) => _selected >= 0 && _selected + by >= 0 && _selected + by < _sources.Count;

    void Move(int by)
    {
        if (!Movable(by)) return;
        (_sources[_selected], _sources[_selected + by]) = (_sources[_selected + by], _sources[_selected]);
        _selected += by;
        Rearranged();
    }

    void Remove()
    {
        if (_selected < 0) return;
        _sources.RemoveAt(_selected);
        _selected = -1;
        Rearranged();
    }

    void Clear() => Ui.Run("collage", async () =>
    {
        if (_asking || _sources.Count == 0) return;
        if (_sources.Count > 1 || _drawing is not null || _sources.Exists(s => !ReferenceEquals(s.Image, s.Original)))
        {
            _asking = true;
            try { if (!await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Remove all pictures?"), L.T("The pictures on your computer stay as they are."), L.T("Remove"), L.T("Cancel"), destructive: true)) return; }
            finally { _asking = false; }
        }
        _sources.Clear();
        _selected = -1;
        Rearranged();
    });

    // ---- one picture ----

    /// <summary>The picture may have moved or gone while something was done with it.</summary>
    void Replace(int id, Func<Source, Source> change)
    {
        int at = _sources.FindIndex(s => s.Id == id);
        if (at < 0 || _closed) return;
        _sources[at] = change(_sources[at]);
        Rearranged();
    }

    void EditSource(bool crop = false)
    {
        if (_selected < 0) return;
        var source = _sources[_selected];
        _editor = new EditorView(new EditRequest(source.Edit?.Base ?? source.Image, _scale, L.T("Picture {0}", _selected + 1)) { Marks = source.Edit?.Marks ?? [], Original = source.Original, Crop = crop }, edited =>
        {
            CloseEditor();
            if (edited is null || ReferenceEquals(edited.Image, source.Image) || source.Edit is { } before && ReferenceEquals(edited.Base, before.Base) && edited.Marks.SequenceEqual(before.Marks)) return;
            Replace(source.Id, s => s.With(edited.Image, edited));
        });
        Invalidate();
    }

    /// <summary>The button that opened the editor is gone before the pointer leaves it, so its hint is taken away here.</summary>
    void CloseEditor() { (_editor, _hint) = (null, null); Invalidate(); Ui.FocusWhenReady(_root); }

    void Transform(Func<Bitmap, Bitmap> change) => Ui.Run("collage", async () =>
    {
        if (_selected < 0 || _busy) return;
        var source = _sources[_selected];
        _busy = true;
        try
        {
            var image = await Task.Run(() => change(source.Image));
            Replace(source.Id, s => ReferenceEquals(s.Image, source.Image) ? s.With(image, null) : s);
        }
        finally { _busy = false; }
    });

    void RestoreSource() { if (_selected >= 0) Replace(_sources[_selected].Id, s => s.With(s.Original, null)); }

    /// <summary>All pictures in the viewer. What is changed there is changed here.</summary>
    void ViewSource(int index)
    {
        if (index < 0) return;
        PictureViewer.Show([.. _sources.Select((s, i) => new PictureItem(L.T("Picture {0}", i + 1), () => Task.FromResult<Bitmap?>(s.Image)) { Edited = image => Replace(s.Id, now => ReferenceEquals(now.Image, image) ? now : now.With(image, null)) })], index);
    }

    PopupMenu SourceMenu()
    {
        var menu = new PopupMenu().Add(L.T("Edit"), () => EditSource()).Add(L.T("Crop"), () => EditSource(crop: true)).Add(L.T("Open in the viewer"), () => ViewSource(_selected))
            .Separator()
            .Add(L.T("Rotate right"), () => Transform(Pixels.RotateClockwise)).Add(L.T("Rotate left"), () => Transform(Pixels.RotateCounterClockwise)).Add(L.T("Flip horizontally"), () => Transform(Pixels.FlipHorizontal));
        if (_selected >= 0 && _sources[_selected] is var s && !ReferenceEquals(s.Image, s.Original)) menu.Add(L.T("Back to the original"), RestoreSource);
        return menu.Separator().Add(L.T("Remove"), Remove);
    }

    void ShowSourceMenu() { if (_selected >= 0 && HostWindow is { } window) SourceMenu().Show(window); }

    // ---- the joined picture ----

    void DrawOnResult() => Ui.Run("collage", async () =>
    {
        if (_busy || _sources.Count == 0) return;
        _busy = true;
        try
        {
            var (before, version, images, options) = (_drawing, _version, Images(), _options with { Percent = 100 });
            // The size is applied to the drawn picture later, so its marks stay sharp and can be changed again.
            var joined = before?.Joined ?? await Task.Run(() => Collage.Render(images, options));
            if (_closed || version != _version) return;
            _editor = new EditorView(new EditRequest(before?.Picture.Base ?? joined, _scale, L.T("Joined picture")) { Marks = before?.Picture.Marks ?? [], Original = joined }, edited =>
            {
                CloseEditor();
                if (edited is null || before is not null && ReferenceEquals(edited.Base, before.Picture.Base) && edited.Marks.SequenceEqual(before.Picture.Marks)) return;
                Drawn(edited, joined);
            });
            Invalidate();
        }
        finally { _busy = false; }
    });

    void Drawn(EditedPicture edited, Bitmap joined)
    {
        bool plain = ReferenceEquals(edited.Image, joined);
        (_drawing, _undelivered) = (plain ? null : new Drawing(edited, joined, _options), !plain);
        _version++;
        Refresh();
    }

    void ViewResult() => Ui.Run("collage", async () =>
    {
        if (_sources.Count == 0) return;
        int version = _version;
        var (images, options, drawing) = (Images(), _options with { Percent = 100 }, _drawing);
        var joined = drawing?.Joined ?? await Task.Run(() => Collage.Render(images, options));
        var shown = drawing?.Picture.Image ?? joined;
        if (!_closed) PictureViewer.Show([new PictureItem(L.T("Joined picture"), () => Task.FromResult<Bitmap?>(shown))
        {
            Edited = image => { if (!_closed && version == _version) { Drawn(new EditedPicture(image, image, []), joined); version = _version; } },
        }]);
    });

    /// <summary>Makes the picture and hands it to an action. "keep" puts it into the history, once for each state.</summary>
    void Finish(Func<Bitmap, Task<bool>> action, bool keep = false, bool close = false) => Ui.Run("collage", async () =>
    {
        if (_sources.Count == 0 || _busy) return;
        _busy = true;
        try
        {
            int version = _version;
            Toast.Show(L.T("Joining…"), ToastKind.Busy);
            Bitmap image;
            try { image = await ResultAsync(); } finally { Toast.Close(); }
            if (!await action(image)) return;
            if (version == _version) _undelivered = false;
            if (keep && _stored != version) { _stored = version; await Library.AddPictureAsync(Library.History, image); }
            if (close && !_closed) HostWindow?.Close();
        }
        finally { _busy = false; }
    });

    void Copy() => Finish(i => ImageActions.CopyImageAsync(i, L.T("Copied {0} × {1}", i.Width, i.Height)), keep: true);
    void Save(bool choose) => Finish(async i => (choose ? await ImageActions.SaveAsAsync(i) : await ImageActions.QuickSaveAsync(i)) is not null);
    void Pin() => Finish(i => { App.Controller.Pins.Pin(i, Displays.UnderCursor().Scale); return Task.FromResult(true); }, keep: true, close: true);

    // ---- closing and keys ----

    /// <summary>Asks when something was drawn on the result that is nowhere else.</summary>
    internal void Closing(WindowClosingEventArgs e)
    {
        if (e.IsProgrammatic) return;
        _editor?.Closing(e);
        if (e.Cancel || !_undelivered) return;
        e.Cancel = true;
        Leave();
    }

    void Leave() => Ui.Run("collage", async () =>
    {
        if (_asking) return;
        if (_undelivered)
        {
            _asking = true;
            try { if (!await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Discard the changes?"), L.T("What you drew and cropped is lost."), L.T("Discard"), L.T("Cancel"), destructive: true)) return; }
            finally { _asking = false; }
        }
        if (!_closed) HostWindow?.Close();
    });

    void KeyDown(KeyEvent e)
    {
        if (e.IsRepeat || !Handle(e)) return;
        e.PreventDefault();
        e.StopPropagation();
    }

    bool Handle(KeyEvent e)
    {
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control);
        if (e.PhysicalKey == PhysicalKey.Escape || ctrl && e.PhysicalKey == PhysicalKey.KeyW) { Leave(); return true; }
        // In a text box these keys belong to the text.
        if (e.Target is InputElement) return false;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.KeyC when ctrl: Copy(); return true;
            case PhysicalKey.KeyV when ctrl: Paste(); return true;
            case PhysicalKey.KeyS when ctrl: Save(e.Modifiers.Has(KeyModifiers.Shift)); return true;
            case PhysicalKey.Delete when _selected >= 0: Remove(); return true;
            default: return false;
        }
    }
}
