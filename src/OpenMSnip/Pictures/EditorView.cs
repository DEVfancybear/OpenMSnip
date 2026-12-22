using System.Numerics;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Pictures;

/// <summary>A picture to edit. The marks of an earlier round can be changed again, and "Original" is what the user can go back to.</summary>
public sealed record EditRequest(Bitmap Image, float Scale, string Title)
{
    public Bitmap? Original { get; init; }
    public IReadOnlyList<Annotation> Marks { get; init; } = [];
    /// <summary>Begins with the crop frame.</summary>
    public bool Crop { get; init; }
}

/// <summary>The finished picture, and its base and marks to go on later.</summary>
public sealed record EditedPicture(Bitmap Image, Bitmap Base, IReadOnlyList<Annotation> Marks);

/// <summary>
/// Draws on a picture, crops, turns and flips it. It fills a window of its own or takes the place of the viewer.
/// "finished" gets the result, or null when the user went back without one.
/// </summary>
public sealed class EditorView : Component, IPictureHost
{
    const int MaxSteps = 6;
    readonly EditRequest _request;
    readonly Action<EditedPicture?> _finished;
    readonly Ref<Element> _root = new();
    readonly PictureSurface _surface;
    readonly ZoomBar _zoom;
    readonly AnnotationInteractor _ink;
    readonly ClickCounter _clicks = new();
    /// <summary>The pictures before each crop, turn and flip, with the marks they had.</summary>
    readonly List<(Bitmap Base, IReadOnlyList<Annotation> Marks)> _steps = [];
    AnnotationRenderer _renderer;
    Bitmap _base;
    (Bitmap Base, IReadOnlyList<Annotation> Marks) _kept;
    CropFrame? _crop;
    string? _hint;
    bool _busy, _asking, _hiding, _closed;

    public EditorView(EditRequest request, Action<EditedPicture?> finished)
    {
        (_request, _finished, _base, _kept) = (request, finished, request.Image, (request.Image, request.Marks));
        _surface = new PictureSurface(this);
        _surface.Moved += () => _crop?.Refresh();
        _zoom = new ZoomBar(_surface);
        _renderer = new AnnotationRenderer(_base, request.Scale);
        _ink = new AnnotationInteractor(App.Config.DefaultStyle(), () => { Invalidate(); _surface.Refresh(); }, _surface.Repaint);
        _ink.EditingEnded += Focus;
        SetPicture(request.Image, request.Marks);
        _ink.ToggleTool(ToolKind.Arrow);
        if (request.Crop) BeginCrop();
    }

    Bitmap Original => _request.Original ?? _request.Image;
    static bool Same((Bitmap Base, IReadOnlyList<Annotation> Marks) a, (Bitmap Base, IReadOnlyList<Annotation> Marks) b) => ReferenceEquals(a.Base, b.Base) && a.Marks.SequenceEqual(b.Marks);
    public ZoomStage Stage => _surface.Stage;
    /// <summary>There are changes that were neither handed over nor copied, saved or pinned.</summary>
    public bool Unsaved => !Same((_base, _ink.Items), _kept);

    void Focus() => Ui.Post(() => _root.Current?.Focus());
    protected override void OnMount() => Ui.FocusWhenReady(_root);

    protected override void OnUnmount()
    {
        _closed = true;
        _renderer.Dispose();
        PicturePainter.Release(_steps.Select(s => s.Base));
    }

    void SetPicture(Bitmap image, IReadOnlyList<Annotation> marks)
    {
        var tool = _ink.Tool;
        _base = image;
        _renderer.Dispose();
        _renderer = new AnnotationRenderer(image, _request.Scale);
        _ink.Limit = new Rect(0, 0, image.Width / _request.Scale, image.Height / _request.Scale);
        _ink.Load(marks);
        if (tool is not null) _ink.ToggleTool(tool);
        _surface.Show(image, keepPlace: true);
        Invalidate();
    }

    Bitmap Bake(Bitmap image, IReadOnlyList<Annotation> marks) =>
        marks.Count == 0 ? image : AnnotationRenderer.Export(image, _request.Scale, new Rect(0, 0, image.Width / _request.Scale, image.Height / _request.Scale), marks, new ExportOptions());

    // ---- crop, turn and flip ----

    /// <summary>Marks become part of the picture when its shape changes, but the step can be taken back with them.</summary>
    void Transform(Func<Bitmap, Bitmap> change) => Ui.Run("editor", async () =>
    {
        if (_busy) return;
        _ink.CommitText();
        var before = (Base: _base, Marks: _ink.Items);
        _busy = true;
        try
        {
            var image = await Task.Run(() => change(Bake(before.Base, before.Marks)));
            if (_closed) return;
            Remember(before);
            SetPicture(image, []);
        }
        finally { _busy = false; }
    });

    void Remember((Bitmap, IReadOnlyList<Annotation>) step)
    {
        _steps.Add(step);
        if (_steps.Count <= MaxSteps) return;
        PicturePainter.Release(_steps[0].Base);
        _steps.RemoveAt(0);
    }

    void TakeBack()
    {
        if (_steps is not [.., var last]) return;
        _steps.RemoveAt(_steps.Count - 1);
        PicturePainter.Release(_base);
        SetPicture(last.Base, last.Marks);
    }

    void BackToOriginal()
    {
        if (ReferenceEquals(_base, Original) && _ink.Items.Count == 0) return;
        Remember((_base, _ink.Items));
        SetPicture(Original, []);
    }

    void BeginCrop()
    {
        if (_crop is not null) { EndCrop(); return; }
        _ink.CommitText();
        _crop = new CropFrame(_base.Size, () => _surface.Stage.Place, region =>
        {
            EndCrop();
            if (region != _base.Full()) Transform(b => b.Crop(region));
        }, EndCrop);
        Changed();
    }

    void EndCrop() { _crop = null; Changed(); Focus(); }
    void Changed() { _hint = null; Invalidate(); _surface.Refresh(); }

    /// <summary>Finds private data on this computer and covers it. The user still has to look at the result.</summary>
    void HidePrivateData() => Ui.Run("redact", async () =>
    {
        if (_hiding) return;
        _hiding = true;
        Invalidate();
        try
        {
            var image = _base;
            var output = await Ocr.OcrService.RecognizeAsync(image, codes: false);
            if (_closed || !ReferenceEquals(image, _base)) return;
            float scale = _request.Scale;
            var tool = _ink.Tool == ToolKind.Blur ? ToolKind.Blur : ToolKind.Mosaic;
            var marks = SensitiveText.Boxes(output.Page).Select(b => new Annotation
            {
                Tool = tool, Style = _ink.Style with { BlockSize = MathF.Max(14, _ink.Style.BlockSize) }, Box = new Rect(b.X / scale, b.Y / scale, b.Width / scale, b.Height / scale),
            }).ToList();
            _ink.Doc.AddRange(marks);
            Toast.Show(marks.Count == 0 ? L.T("No private data was found. Please check the picture yourself") : L.T("Covered {0} places. Please check the picture yourself", marks.Count), marks.Count == 0 ? ToastKind.Info : ToastKind.Success, seconds: 3);
        }
        finally { _hiding = false; if (!_closed) Changed(); }
    });

    // ---- results ----

    /// <summary>Hands the picture with its marks to an action. Successful output counts as kept.</summary>
    void Deliver(Func<Bitmap, Task<bool>> action) => Ui.Run("editor", async () =>
    {
        _ink.CommitText();
        var state = (Base: _base, Marks: _ink.Items);
        if (await action(await Task.Run(() => Bake(state.Base, state.Marks)))) _kept = state;
    });

    void Copy() => Deliver(image => ImageActions.CopyImageAsync(image, L.T("Copied {0} × {1}", image.Width, image.Height)));
    void Save(bool choose) => Deliver(async image => (choose ? await ImageActions.SaveAsAsync(image) : await ImageActions.QuickSaveAsync(image)) is not null);
    void Pin() => Deliver(image => { App.Controller.Pins.Pin(image, _request.Scale); return Task.FromResult(true); });

    void Finish() => Ui.Run("editor", async () =>
    {
        if (_busy) return;
        _ink.CommitText();
        var state = (Base: _base, Marks: _ink.Items);
        _busy = true;
        try
        {
            var image = await Task.Run(() => Bake(state.Base, state.Marks));
            if (_closed) return;
            _kept = state;
            _finished(new EditedPicture(image, state.Base, state.Marks));
        }
        finally { _busy = false; }
    });

    /// <summary>Leaves without a result, after a question when there are changes.</summary>
    public void Leave() => Ui.Run("editor", async () =>
    {
        if (_asking) return;
        _ink.CommitText();
        if (Unsaved)
        {
            _asking = true;
            try { if (!await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Discard the changes?"), L.T("What you drew and cropped is lost."), L.T("Discard"), L.T("Cancel"), destructive: true)) { Focus(); return; } }
            finally { _asking = false; }
        }
        if (!_closed) _finished(null);
    });

    /// <summary>The close button of the window asks as well.</summary>
    public void Closing(WindowClosingEventArgs e)
    {
        if (e.IsProgrammatic || !Unsaved) return;
        e.Cancel = true;
        Leave();
    }

    // ---- the picture ----

    Point ToInk(Point pixel) => new(pixel.X / _request.Scale, pixel.Y / _request.Scale);

    Node? IPictureHost.Above
    {
        get
        {
            if (_crop is not null) return _crop;
            var place = _surface.Stage.Place;
            return _ink.BuildEditor(place.TopLeft, _surface.Stage.PointsPerPixel * _request.Scale);
        }
    }

    bool IPictureHost.Press(PointerEvent e, Point pixel) => _busy || _ink.PointerDown(ToInk(pixel), e.Modifiers, _clicks.Press(e));
    void IPictureHost.Move(PointerEvent e, Point pixel) => _ink.PointerMove(ToInk(pixel), e.Modifiers);
    void IPictureHost.Release(PointerEvent e) => _ink.PointerUp();
    string IPictureHost.Cursor(Point pixel) => _ink.Cursor(ToInk(pixel));

    void IPictureHost.Paint(DrawingContext dc)
    {
        var stage = _surface.Stage;
        dc.Save();
        dc.Translate(stage.Place.X, stage.Place.Y);
        dc.Transform(Matrix3x2.CreateScale(stage.PointsPerPixel * _request.Scale));
        _ink.Paint(dc, _renderer, _ink.Limit);
        dc.Restore();
    }

    void IPictureHost.Menu()
    {
        if (_crop is not null || HostWindow is not { } window) return;
        Menu().Show(window);
    }

    public PopupMenu Menu() => new PopupMenu()
        .Add(L.T("Copy") + "\tCtrl+C", Copy).Add(L.T("Save") + "\tCtrl+S", () => Save(false)).Add(L.T("Save as…") + "\tCtrl+Shift+S", () => Save(true)).Add(L.T("Pin to desktop"), Pin)
        .Separator()
        .Add(L.T("Crop"), BeginCrop).Add(L.T("Rotate right"), () => Transform(Pixels.RotateClockwise)).Add(L.T("Rotate left"), () => Transform(Pixels.RotateCounterClockwise)).Add(L.T("Flip horizontally"), () => Transform(Pixels.FlipHorizontal))
        .Add(L.T("Back to the original"), BackToOriginal)
        .Separator()
        .Add(L.T("Whole picture") + "\tCtrl+0", _surface.FitToWindow).Add(L.T("Real size") + "\tCtrl+1", () => _surface.ZoomTo(1));

    // ---- keyboard ----

    void KeyDown(KeyEvent e)
    {
        if (_ink.Editing is not null || !Handle(e)) return;
        e.PreventDefault();
        e.StopPropagation();
    }

    bool Handle(KeyEvent e)
    {
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control), shift = e.Modifiers.Has(KeyModifiers.Shift);
        if (ctrl && e.PhysicalKey is PhysicalKey.Equal or PhysicalKey.NumpadAdd or PhysicalKey.Minus or PhysicalKey.NumpadSubtract or PhysicalKey.Digit0 or PhysicalKey.Numpad0 or PhysicalKey.Digit1 or PhysicalKey.Numpad1) return _surface.KeyDown(e);
        if (_crop is { } crop) return crop.KeyDown(e);
        if (ctrl && !e.IsRepeat)
            switch (e.PhysicalKey)
            {
                case PhysicalKey.KeyZ when !shift && !_ink.Doc.CanUndo && _steps.Count > 0: TakeBack(); return true;
                case PhysicalKey.KeyC when _ink.Selected is null: Copy(); return true;
                case PhysicalKey.KeyS: Save(shift); return true;
                case PhysicalKey.KeyW: Leave(); return true;
            }
        if (_ink.KeyDown(e)) return true;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Escape: if (!e.IsRepeat && !_ink.StepBack()) Leave(); return true;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter: if (!e.IsRepeat) Finish(); return true;
            case PhysicalKey.PageUp or PhysicalKey.PageDown or PhysicalKey.Home or PhysicalKey.End: return _surface.KeyDown(e);
        }
        return !ctrl && !e.IsRepeat && ToolKey(e.PhysicalKey, shift);
    }

    /// <summary>The same letters and digits as in a capture.</summary>
    bool ToolKey(PhysicalKey key, bool shift)
    {
        ToolKind? tool = key is >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 ? (ToolKind)(key - PhysicalKey.Digit0) : CanvasKeys.Find(App.Config.CanvasKeyOverrides, key) switch
        {
            CanvasAction.Rect => shift ? ToolKind.Ellipse : ToolKind.Rect, CanvasAction.Arrow => shift ? ToolKind.Line : ToolKind.Arrow, CanvasAction.Pen => shift ? ToolKind.Highlighter : ToolKind.Pen,
            CanvasAction.Text => ToolKind.Text, CanvasAction.Step => ToolKind.Step, CanvasAction.Mosaic => shift ? ToolKind.Blur : ToolKind.Mosaic, CanvasAction.Eraser => ToolKind.Eraser, _ => null,
        };
        if (tool is null) return false;
        _ink.ToggleTool(tool);
        return true;
    }

    // ---- layout ----

    protected override string GlobalStyleSheet => AnnotationToolbar.StyleSheet + """
        .pe { width: 100%; height: 100%; display: flex; flex-direction: column; outline: none; }
        .pe-head { height: 46px; flex-shrink: 0; padding: 0 10px; display: flex; flex-direction: row; align-items: center; gap: 3px; border-bottom: 1px solid var(--aw-border); }
        .pe-title { flex: 1; min-width: 0; padding: 0 8px; font-size: 13px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .pe-stage { flex: 1; min-height: 0; width: 100%; background-color: #8080802e; }
        .pe-dock { height: 90px; flex-shrink: 0; padding-top: 8px; display: flex; flex-direction: column; align-items: center; gap: 5px; border-top: 1px solid var(--aw-border); }
        """;

    void Hint(string? hint) { if (_hint != hint) { _hint = hint; Invalidate(); } }

    protected override Node Build() => new Div
    {
        Class = "pe " + AnnotationToolbar.Tone, Ref = _root, TabIndex = 0, OnKeyDown = KeyDown, OnPointerDown = _ => { if (_ink.Editing is null && _crop is null) _root.Current?.Focus(); },
        Children = [Header(), new Div { Class = "pe-stage", Children = [_surface] }, new Div { Class = "pe-dock", Children = [.. Dock()] }],
    };

    Div Header()
    {
        bool idle = _crop is null, changed = !ReferenceEquals(_base, Original) || _ink.Items.Count > 0;
        Node Button(string icon, string tip, Action click, bool on = false, bool enabled = true, string css = "", string? label = null) => Ui.IconButton(icon, tip, _ => click(), on, enabled, Hint, css, label);
        return new Div
        {
            Class = "pe-head", Children =
            [
                Button("chevron-left", L.T("Back without the changes") + " (Esc)", Leave, label: L.T("Cancel")),
                new Text(_hint ?? $"{_request.Title}  ·  {_base.Width} × {_base.Height}") { Class = "pe-title" },
                .. _steps.Count > 0 ? [Button("undo", L.T("Take the last crop or turn back") + " (Ctrl+Z)", TakeBack, enabled: idle)] : Array.Empty<Node>(),
                Button("crop", L.T("Crop this picture"), BeginCrop, on: !idle, label: L.T("Crop")),
                Button("rotate-left", L.T("Rotate left"), () => Transform(Pixels.RotateCounterClockwise), enabled: idle), Button("rotate", L.T("Rotate right"), () => Transform(Pixels.RotateClockwise), enabled: idle),
                Button("flip", L.T("Flip horizontally"), () => Transform(Pixels.FlipHorizontal), enabled: idle), Button("history", L.T("Back to the original"), BackToOriginal, enabled: idle && changed),
                new Div { Class = "sep" }, _zoom, new Div { Class = "sep" },
                Button("pin", L.T("Pin to desktop"), Pin, enabled: idle), Button("copy", L.T("Copy") + " (Ctrl+C)", Copy, enabled: idle),
                Button("save", L.T("Save") + " (Ctrl+S)", () => Save(false), enabled: idle), Button("folder", L.T("Save as…") + " (Ctrl+Shift+S)", () => Save(true), enabled: idle),
                Button("check", L.T("Done") + " (Enter)", Finish, enabled: idle, css: "primary", label: L.T("Done")),
            ],
        };
    }

    IEnumerable<Node> Dock()
    {
        if (_crop is not null) { yield return _crop.Bar; yield break; }
        yield return new Div { Class = "tb", Children = [.. AnnotationToolbar.Tools(_ink, Hint)] };
        if (AnnotationToolbar.StyleRow(_ink, Hint, new(HidePrivateData: HidePrivateData, Hiding: _hiding)) is { } row) yield return row;
    }
}
