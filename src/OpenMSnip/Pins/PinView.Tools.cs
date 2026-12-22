using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Pins;

/// <summary>Drawing on a pin and cropping it.</summary>
sealed partial class PinView
{
    AnnotationInteractor? _ink;
    /// <summary>The picture without its marks while they are being changed.</summary>
    Bitmap _below = null!;
    AnnotationDocument.State? _before;
    CropFrame? _crop;
    PinPanel? _panel;
    bool _hiding;

    internal AnnotationInteractor? Ink => _ink;
    public bool Editing => _ink is not null;
    public bool Cropping => _crop is not null;

    AnnotationRenderer Renderer => _renderer ??= new AnnotationRenderer(_below, _pin.Content.Scale);
    Point ToImage(Point p) => new((p.X - PinWindow.Margin) / _pin.Zoom, (p.Y - PinWindow.Margin) / _pin.Zoom);

    void AddTools(NodeList children)
    {
        if (_ink?.BuildEditor(new Point(PinWindow.Margin, PinWindow.Margin), _pin.Zoom) is { } editor) children.Add(editor);
        if (_crop is not null) children.Add(_crop);
    }

    void EndTools()
    {
        (_ink, _crop, _before) = (null, null, null);
        _panel?.Close();
        _panel = null;
    }

    /// <summary>The window gets the keyboard: the bar was clicked, and the pin may be behind the window in use.</summary>
    void Begin(Func<IReadOnlyList<Node>> rows)
    {
        _pin.Manager.Bar.Hide(_pin);
        SetCursor("default");
        _panel = new PinPanel(_pin, rows);
        _pin.Window.ForceForeground();
        _root.Current?.Focus();
        Refresh();
    }

    // ---- drawing ----

    public void BeginEdit()
    {
        if (Editing || Cropping) return;
        var content = _pin.Content;
        _ink = new AnnotationInteractor(App.Config.DefaultStyle(), () => { Refresh(); _panel?.Refresh(); }, Repaint) { Limit = new Rect(0, 0, content.LogicalSize.Width, content.LogicalSize.Height) };
        _below = content.Marks?.Below ?? content.Image;
        ContentChanged();
        if (content.Marks is { } marks) _ink.Doc.Restore(marks.State);
        _before = _ink.Doc.Save();
        _ink.EditingEnded += () => Ui.Post(() => _root.Current?.Focus());
        // Existing marks are probably meant to be changed, on an empty picture something is to be drawn.
        if (_ink.Doc.IsEmpty) _ink.ToggleTool(ToolKind.Rect);
        Begin(EditorRows);
    }

    IReadOnlyList<Node> EditorRows()
    {
        if (_ink is not { } ink) return [new Div()];
        void Hint(string? text) => _panel?.Hint(text);
        var tools = new NodeList();
        foreach (var n in AnnotationToolbar.Tools(ink, Hint)) tools.Add(n);
        tools.Add(AnnotationToolbar.Separator());
        tools.Add(Ui.IconButton("close", L.T("Discard changes") + " (Esc)", _ => EndEdit(false), hover: Hint, css: "danger"));
        tools.Add(Ui.IconButton("check", L.T("Done") + " (Enter)", _ => EndEdit(true), hover: Hint, css: "primary", label: L.T("Done")));
        var bar = new Div { Class = "pp-tools", Children = tools };
        return AnnotationToolbar.StyleRow(ink, Hint, new(HidePrivateData: HidePrivateData, Hiding: _hiding)) is { } row ? [bar, row] : [bar];
    }

    void EndEdit(bool keep)
    {
        if (_ink is not { } ink || _before is not { } before) return;
        ink.CommitText();
        bool changed = !ink.Items.SequenceEqual(before.Items);
        EndTools();
        if (keep && changed)
        {
            var content = _pin.Content;
            var image = ink.Doc.IsEmpty ? _below : AnnotationRenderer.Export(_below, content.Scale, ink.Limit, ink.Items, new ExportOptions());
            _pin.Replace(content with { Image = image, Text = null, Original = null, File = null, Marks = new PinMarks(_below, ink.Doc.Save()) });
        }
        else ContentChanged();
    }

    void PaintInk(DrawingContext dc, Rect r)
    {
        if (_ink is not { } ink) return;
        dc.Save();
        dc.Translate(r.X, r.Y);
        dc.Transform(System.Numerics.Matrix3x2.CreateScale(_pin.Zoom));
        ink.Paint(dc, Renderer, ink.Limit);
        dc.Restore();
    }

    bool InkDown(PointerEvent e, int clicks)
    {
        if (_ink is not { } ink || !ink.PointerDown(ToImage(e.Position), e.Modifiers, clicks)) return false;
        Refresh();
        return true;
    }

    void InkMove(PointerEvent e)
    {
        if (_ink is not { } ink) return;
        var p = ToImage(e.Position);
        ink.PointerMove(p, e.Modifiers);
        SetCursor(ink.Cursor(p) is { Length: > 0 } cursor ? cursor : "default");
    }

    void InkUp() => _ink?.PointerUp();

    /// <summary>Covers e-mail addresses, phone and card numbers, keys and similar text, with a blur when that tool is active. One undo removes all covers.</summary>
    void HidePrivateData() => Ui.Run("redact", async () =>
    {
        if (_hiding || _ink is not { } ink) return;
        _hiding = true;
        _panel?.Refresh();
        try
        {
            float scale = _pin.Content.Scale;
            var output = await Ocr.OcrService.RecognizeAsync(_below, codes: false);
            // The drawing may have ended in the meantime.
            if (_ink != ink) return;
            var marks = SensitiveText.Boxes(output.Page).Select(b => new Annotation
            {
                Tool = ink.Tool == ToolKind.Blur ? ToolKind.Blur : ToolKind.Mosaic, Style = ink.Style with { BlockSize = MathF.Max(14, ink.Style.BlockSize) }, Box = new Rect(b.X / scale, b.Y / scale, b.Width / scale, b.Height / scale),
            }).ToList();
            ink.Doc.AddRange(marks);
            Toast.Show(marks.Count == 0 ? L.T("No private data was found. Please check the picture yourself") : L.T("Covered {0} places. Please check the picture yourself", marks.Count), marks.Count == 0 ? ToastKind.Info : ToastKind.Success, seconds: 3);
        }
        finally { _hiding = false; Refresh(); _panel?.Refresh(); }
    });

    // ---- cropping ----

    public void BeginCrop()
    {
        if (Editing || Cropping) return;
        var image = _pin.Content.Image;
        _crop = new CropFrame(image.Size, () => ImageRect, region => { EndCrop(); _pin.Crop(region); }, EndCrop);
        var bar = _crop.Bar;
        Begin(() => [bar]);
    }

    /// <summary>The bar of a hidden pin must not stay on the screen.</summary>
    public void LeaveTools() { if (Editing) EndEdit(true); if (Cropping) EndCrop(); }

    void EndCrop() { EndTools(); Refresh(); _root.Current?.Focus(); }

    // ---- keys ----

    /// <summary>True when the key belongs to the drawing or the crop frame.</summary>
    bool ToolsKeyDown(KeyEvent e)
    {
        if (_crop is { } crop) { crop.KeyDown(e); return true; }
        if (_ink is not { } ink) return false;
        if (ink.Editing is not null || ink.KeyDown(e)) return true;
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control), shift = e.Modifiers.Has(KeyModifiers.Shift);
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Escape: if (!e.IsRepeat && !ink.StepBack()) EndEdit(false); break;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter: if (!e.IsRepeat) EndEdit(true); break;
            case PhysicalKey.ArrowLeft or PhysicalKey.ArrowDown: ink.AdjustSize(shift ? -3 : -1); break;
            case PhysicalKey.ArrowRight or PhysicalKey.ArrowUp: ink.AdjustSize(shift ? 3 : 1); break;
            case >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9: ink.ToggleTool((ToolKind)(e.PhysicalKey - PhysicalKey.Digit0)); break;
            case PhysicalKey.KeyB when ctrl: ToggleBackground(); break;
            // The same letters as in a capture, which the buttons name too.
            case var key when !ctrl && !e.IsRepeat:
                switch (CanvasKeys.Find(App.Config.CanvasKeyOverrides, key))
                {
                    case CanvasAction.Rect: ink.ToggleTool(shift ? ToolKind.Ellipse : ToolKind.Rect); break;
                    case CanvasAction.Arrow: ink.ToggleTool(shift ? ToolKind.Line : ToolKind.Arrow); break;
                    case CanvasAction.Pen: ink.ToggleTool(shift ? ToolKind.Highlighter : ToolKind.Pen); break;
                    case CanvasAction.Text: ink.ToggleTool(ToolKind.Text); break;
                    case CanvasAction.Step: ink.ToggleTool(ToolKind.Step); break;
                    case CanvasAction.Mosaic: ink.ToggleTool(shift ? ToolKind.Blur : ToolKind.Mosaic); break;
                    case CanvasAction.Eraser: ink.ToggleTool(ToolKind.Eraser); break;
                    case CanvasAction.TextCapsule: ToggleBackground(); break;
                }
                break;
        }
        return true;

        void ToggleBackground() => ink.SetStyle(s => s with { TextCapsule = !s.TextCapsule });
    }
}
