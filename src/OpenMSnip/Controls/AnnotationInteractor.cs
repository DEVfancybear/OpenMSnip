using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip.Controls;

/// <summary>
/// Drawing, selecting, moving and resizing marks. Shared by the capture overlay, pinned images and the history editor.
/// Points are in the coordinate space of the renderer (logical points of the source image).
/// </summary>
public sealed class AnnotationInteractor
{
    enum Drag { None, Draw, Move, Handle, Erase }

    public sealed record TextEdit(Point Origin, string Text, int? Index);

    readonly Action _changed, _repaint;
    readonly Ref<Element> _editor = new();
    Drag _drag;
    Point _anchor, _last;
    Annotation? _original, _clipboard;
    AnnotationHandle _handle;
    Annotation? _copied;
    /// <summary>A press with a slightly unsteady hand selects a mark and does not shift it.</summary>
    bool _moved;
    const float MoveStart = 2.5f;
    int? _hover;
    AnnotationHandle? _hoverHandle;
    /// <summary>The style for new marks, while a finished text is edited with its own.</summary>
    AnnotationStyle? _outer;

    public AnnotationDocument Doc { get; private set; } = new();
    public ToolKind? Tool { get; private set; }
    public AnnotationStyle Style { get; private set; }
    public int? Selected { get; private set; }
    public Annotation? Draft { get; private set; }
    public TextEdit? Editing { get; private set; }
    public Rect Limit { get; set; }
    public Point Pointer { get; private set; }
    public bool IsDragging => _drag != Drag.None;
    public event Action<AnnotationStyle>? StyleChanged;
    /// <summary>The text box is gone; the host should take the keyboard focus back.</summary>
    public event Action? EditingEnded;

    public AnnotationInteractor(AnnotationStyle style, Action changed, Action repaint) => (Style, _changed, _repaint) = (style, changed, repaint);

    public IReadOnlyList<Annotation> Items => Doc.Items;
    Annotation? SelectedItem => Selected is { } i && i < Doc.Items.Count ? Doc.Items[i] : null;
    /// <summary>What the style controls act on: the text being typed, the selected mark or the active tool.</summary>
    public ToolKind? StyledTool => Editing is not null ? ToolKind.Text : SelectedItem?.Tool ?? Tool;
    public AnnotationStyle ShownStyle => Editing is null && SelectedItem is { } s ? s.Style : Style;

    public void Reset()
    {
        if (_outer is { } outer) (Style, _outer) = (outer, null);
        (Doc, Selected, Draft, Editing, _drag, Tool) = (new(), null, null, null, Drag.None, null);
        Changed();
    }

    public void Load(IEnumerable<Annotation> items)
    {
        Reset();
        Doc.AddRange(items);
        Changed();
    }

    void Changed() { _changed(); _repaint(); }

    public void ToggleTool(ToolKind? tool)
    {
        CommitText();
        Tool = Tool == tool ? null : tool;
        Selected = null;
        Changed();
    }

    /// <summary>Removes every mark as one step.</summary>
    public void Clear() { CommitText(); Selected = null; Doc.Clear(); Changed(); }

    /// <summary>The picture below moved; the marks follow it. This is no step of its own for undo.</summary>
    public void MoveAll(float dx, float dy)
    {
        Doc.MoveAll(dx, dy);
        // Only the text box is part of the tree; marks are just painted again.
        if (Editing is { } edit) { Editing = edit with { Origin = new Point(edit.Origin.X + dx, edit.Origin.Y + dy) }; _changed(); }
        _repaint();
    }

    public void SetStyle(Func<AnnotationStyle, AnnotationStyle> change)
    {
        Style = change(Style);
        if (_outer is not null) _outer = change(_outer);
        StyleChanged?.Invoke(_outer ?? Style);
        if (Editing is null && SelectedItem is { } item && Selected is { } i)
        {
            var changed = item with { Style = change(item.Style) };
            if (changed.Tool == ToolKind.Text) changed = changed with { Box = new Rect(changed.Box.TopLeft, TextRendering.MeasureAnnotation(changed.Text, changed.Style)) };
            Doc.Begin();
            Doc.Replace(i, changed);
            Doc.Commit();
        }
        Changed();
    }

    /// <summary>One size control for every tool: font size for text, block size for mosaic and blur, stroke width otherwise.</summary>
    public (string Label, float Value, float Min, float Max) SizeControl
    {
        get
        {
            var style = ShownStyle;
            return StyledTool switch
            {
                ToolKind.Text => (L.T("Font size"), style.FontSize, 10, 96), ToolKind.Mosaic or ToolKind.Blur => (L.T("Strength"), style.BlockSize, 4, 40),
                _ => (L.T("Width"), style.LineWidth, 1, 18),
            };
        }
    }

    public void AdjustSize(float delta)
    {
        var (_, value, min, max) = SizeControl;
        SetSize(Math.Clamp(value + delta, min, max));
    }

    public void SetSize(float value)
    {
        var tool = StyledTool;
        SetStyle(s => tool switch { ToolKind.Text => s with { FontSize = value }, ToolKind.Mosaic or ToolKind.Blur => s with { BlockSize = value }, _ => s with { LineWidth = value } });
    }

    // ---- pointer ----

    /// <summary>The handle of the selected mark at a point.</summary>
    public AnnotationHandle? HandleAt(Point p) => Editing is null ? SelectedItem?.HitHandle(p) : null;

    /// <summary>Starts a drawing or editing action. Returns false when the point belongs to the host.</summary>
    public bool PointerDown(Point p, KeyModifiers modifiers, int clicks)
    {
        Pointer = _anchor = _last = p;
        (_moved, _hover, _hoverHandle) = (false, null, null);
        if (Editing is not null) { CommitText(); return true; }
        bool ctrl = modifiers.Has(KeyModifiers.Control);
        if (SelectedItem is { } current && current.HitHandle(p) is { } handle)
        {
            (_drag, _handle, _original) = (Drag.Handle, handle, current);
            Doc.Begin();
            return true;
        }
        if (Tool != ToolKind.Eraser && Doc.HitMoveIndex(p, Selected, Tool, ctrl) is { } hit)
        {
            if (clicks >= 2 && Doc.Items[hit] is { Tool: ToolKind.Text } text) { BeginText(text.Box.TopLeft, text.Text, hit); return true; }
            (Selected, _drag, _original) = (hit, Drag.Move, Doc.Items[hit]);
            Doc.Begin();
            Changed();
            return true;
        }
        if (Selected is not null) { Selected = null; Changed(); if (Tool is null) return false; }
        if (Tool is not { } tool || !Limit.Contains(p)) return false;
        switch (tool)
        {
            case ToolKind.Eraser:
                _drag = Drag.Erase;
                Doc.Begin();
                if (Doc.Erase(p, p, Style.EraserRadius)) _repaint();
                return true;
            case ToolKind.Text: BeginText(p, "", null); return true;
            case ToolKind.Step: Draft = new Annotation { Tool = tool, Style = Style, Start = p, End = p, Number = Doc.NextStepNumber() }; break;
            case ToolKind.Pen or ToolKind.Highlighter: Draft = new Annotation { Tool = tool, Style = Style, Points = [p] }; break;
            default: Draft = new Annotation { Tool = tool, Style = Style, Start = p, End = p, Box = new Rect(p.X, p.Y, 0, 0) }; break;
        }
        _drag = Drag.Draw;
        _repaint();
        return true;
    }

    public void PointerMove(Point p, KeyModifiers modifiers)
    {
        bool shift = modifiers.Has(KeyModifiers.Shift);
        Pointer = p;
        switch (_drag)
        {
            case Drag.Draw when Draft is { } d:
                p = Geometry.Clamp(p, Limit);
                Draft = d.Tool switch
                {
                    ToolKind.Pen or ToolKind.Highlighter => shift ? d with { Points = [d.Points[0], Geometry.AngleSnappedEnd(d.Points[0], p)] }
                        : Geometry.Distance(d.Points[^1], p) >= 1.5f ? d with { Points = d.Points.Add(p) } : d,
                    ToolKind.Arrow or ToolKind.Line => d with { End = shift ? Geometry.AngleSnappedEnd(d.Start, p) : p },
                    ToolKind.Step => d with { End = p, HasTail = Geometry.Distance(d.Start, p) > d.Style.StepRadius + 6 },
                    _ => d with { Box = Geometry.Normalized(d.Start, shift ? Geometry.SquareEnd(d.Start, p) : p) },
                };
                _repaint();
                break;
            case Drag.Move or Drag.Handle when !_moved && Geometry.Distance(_anchor, p) < MoveStart: break;
            case Drag.Move when _original is { } o && Selected is { } i:
                _moved = true;
                float dx = p.X - _anchor.X, dy = p.Y - _anchor.Y;
                // Shift keeps the mark on its row or in its column.
                if (shift) { if (MathF.Abs(dx) >= MathF.Abs(dy)) dy = 0; else dx = 0; }
                var delta = o.ClampMove(dx, dy, Limit);
                Doc.Replace(i, o.Translate(delta.X, delta.Y));
                _repaint();
                break;
            case Drag.Handle when _original is { } o && Selected is { } i:
                _moved = true;
                var resized = o.Resize(_handle, Geometry.Clamp(p, Limit), shift);
                if (resized.Tool == ToolKind.Text) resized = resized with { Box = new Rect(resized.Box.TopLeft, TextRendering.MeasureAnnotation(resized.Text, resized.Style)) };
                Doc.Replace(i, resized);
                _repaint();
                break;
            case Drag.Erase:
                if (Doc.Erase(_last, p, Style.EraserRadius)) Selected = null;
                _repaint();
                break;
            default: Hover(p, modifiers.Has(KeyModifiers.Control)); if (Tool == ToolKind.Eraser) _repaint(); break;
        }
        _last = p;
    }

    /// <summary>Shows which mark or handle a press would take.</summary>
    void Hover(Point p, bool ctrl)
    {
        var handle = HandleAt(p);
        int? mark = handle is null && Editing is null && Tool != ToolKind.Eraser && Limit.Contains(p) ? Doc.HitMoveIndex(p, Selected, Tool, ctrl) : null;
        if (mark == Selected) mark = null;
        if (mark == _hover && handle == _hoverHandle) return;
        (_hover, _hoverHandle) = (mark, handle);
        _repaint();
    }

    /// <summary>The pointer left the picture or lies over a tool bar.</summary>
    public void ClearHover()
    {
        if (_hover is null && _hoverHandle is null) return;
        (_hover, _hoverHandle) = (null, null);
        _repaint();
    }

    /// <summary>Returns false when a drawing tool was only clicked on an empty place.</summary>
    public bool PointerUp()
    {
        var drag = _drag;
        _drag = Drag.None;
        bool used = true;
        switch (drag)
        {
            case Drag.Draw when Draft is { } d:
                Draft = null;
                if (!d.IsTrivial)
                {
                    Doc.Add(d);
                    // The next click on a color or size is meant for the mark just drawn. Pen strokes usually follow each other.
                    if (!d.IsStroke) Selected = Doc.Items.Count - 1;
                }
                else if (Geometry.Distance(_anchor, _last) >= 3.5f) used = false;
                else if (Doc.HitMoveIndex(_last, null, null, true) is { } hit) Selected = hit;
                else used = false;
                break;
            case Drag.Move or Drag.Handle or Drag.Erase: Doc.Commit(); break;
            default: return true;
        }
        _original = null;
        Changed();
        return used;
    }

    /// <summary>One step back for Esc: text editing, drag, selected mark, then active tool.</summary>
    public bool StepBack()
    {
        if (Editing is not null) { CancelText(); return true; }
        if (_drag != Drag.None)
        {
            if (_drag != Drag.Draw) Doc.Rollback();
            (_drag, Draft, _original) = (Drag.None, null, null);
            Changed();
            return true;
        }
        if (Selected is not null) { Selected = null; Changed(); return true; }
        if (Tool is not null) { Tool = null; Changed(); return true; }
        return false;
    }

    // ---- keyboard ----

    public bool Undo() { Selected = null; bool r = Doc.Undo(); Changed(); return r; }
    public bool Redo() { Selected = null; bool r = Doc.Redo(); Changed(); return r; }

    public bool KeyDown(KeyEvent e)
    {
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control), shift = e.Modifiers.Has(KeyModifiers.Shift);
        if (ctrl)
            switch (e.PhysicalKey)
            {
                case PhysicalKey.KeyZ: _ = shift ? Redo() : Undo(); return true;
                case PhysicalKey.KeyY: Redo(); return true;
                case PhysicalKey.KeyC when !shift && SelectedItem is { } item:
                    (_clipboard, _copied) = (item, null);
                    Services.Toast.Show(L.T("Mark copied. Ctrl+V inserts it"), Services.ToastKind.Info);
                    return true;
                case PhysicalKey.KeyV when _clipboard is { } c:
                    if (Doc.PasteCopy(_copied ?? c, Limit) is { } pasted) { Selected = pasted; _copied = Doc.Items[pasted]; }
                    Changed();
                    return true;
                case PhysicalKey.KeyD when SelectedItem is { } item: Selected = Doc.PasteCopy(item, Limit); Changed(); return true;
                case PhysicalKey.Delete or PhysicalKey.Backspace when shift: Doc.Clear(); Selected = null; Changed(); return true;
                default: return false;
            }
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Delete or PhysicalKey.Backspace when Selected is { } i: Doc.RemoveAt(i); Selected = null; Changed(); return true;
            case PhysicalKey.BracketLeft or PhysicalKey.Minus: AdjustSize(shift ? -3 : -1); return true;
            case PhysicalKey.BracketRight or PhysicalKey.Equal: AdjustSize(shift ? 3 : 1); return true;
            case PhysicalKey.ArrowLeft or PhysicalKey.ArrowRight or PhysicalKey.ArrowUp or PhysicalKey.ArrowDown when SelectedItem is { } item && Selected is { } i:
                float step = shift ? 10 : 1;
                var d = item.ClampMove(e.PhysicalKey == PhysicalKey.ArrowLeft ? -step : e.PhysicalKey == PhysicalKey.ArrowRight ? step : 0,
                    e.PhysicalKey == PhysicalKey.ArrowUp ? -step : e.PhysicalKey == PhysicalKey.ArrowDown ? step : 0, Limit);
                Doc.Begin(); Doc.Replace(i, item.Translate(d.X, d.Y)); Doc.Commit();
                Changed();
                return true;
            // A tool in the hand gets bigger and smaller instead.
            case PhysicalKey.ArrowRight or PhysicalKey.ArrowUp when Tool is not (null or ToolKind.Spotlight): AdjustSize(shift ? 3 : 1); return true;
            case PhysicalKey.ArrowLeft or PhysicalKey.ArrowDown when Tool is not (null or ToolKind.Spotlight): AdjustSize(shift ? -3 : -1); return true;
            default: return false;
        }
    }

    /// <summary>The tool of a single-key command. Shift chooses the second tool of a group.</summary>
    public static ToolKind? ToolOf(CanvasAction action, bool shift) => action switch
    {
        CanvasAction.Rect => shift ? ToolKind.Ellipse : ToolKind.Rect, CanvasAction.Arrow => shift ? ToolKind.Line : ToolKind.Arrow, CanvasAction.Pen => shift ? ToolKind.Highlighter : ToolKind.Pen,
        CanvasAction.Text => ToolKind.Text, CanvasAction.Step => ToolKind.Step, CanvasAction.Mosaic => shift ? ToolKind.Blur : ToolKind.Mosaic, CanvasAction.Eraser => ToolKind.Eraser, _ => null,
    };

    public void ToggleTextBackground() => SetStyle(s => s with { TextCapsule = !s.TextCapsule });

    // ---- text ----

    void BeginText(Point origin, string text, int? index)
    {
        Editing = new TextEdit(origin, text, index);
        if (index is { } i) (_outer, Style) = (Style, Doc.Items[i].Style);
        Selected = null;
        Changed();
        Ui.FocusWhenReady(_editor);
    }

    public void CommitText()
    {
        if (Editing is not { } edit) return;
        var (text, style) = (edit.Text.TrimEnd(), Style);
        var box = new Rect(edit.Origin, TextRendering.MeasureAnnotation(text, style));
        bool empty = string.IsNullOrWhiteSpace(text);
        if (edit.Index is { } i && i < Doc.Items.Count)
        {
            if (empty) Doc.RemoveAt(i);
            else if (Doc.Items[i] is var old && (text != old.Text || style != old.Style)) Doc.Replace(i, old with { Text = text, Style = style, Box = box });
            Selected = empty ? null : i;
        }
        else if (!empty)
        {
            Doc.Add(new Annotation { Tool = ToolKind.Text, Style = style, Text = text, Box = box });
            Selected = Doc.Items.Count - 1;
        }
        CancelText();
    }

    void CancelText()
    {
        Editing = null;
        if (_outer is { } outer) (Style, _outer) = (outer, null);
        Changed();
        EditingEnded?.Invoke();
    }

    /// <summary>The live text box. Offset and scale map renderer points to window points.</summary>
    public Node? BuildEditor(Point offset, float scale = 1)
    {
        if (Editing is not { } edit) return null;
        string hint = L.T(Style.TextCapsule ? "Type a label" : "Type text");
        var size = TextRendering.MeasureAnnotation(edit.Text.Length == 0 ? hint : edit.Text + "M", Style);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string color = Style.TextCapsule && Style.Color is { R: > .8f, G: > .8f } ? "#1c1e24" : Style.TextCapsule ? "#ffffff" : Hex(Style.Color);
        float left = offset.X + edit.Origin.X * scale - 3, top = offset.Y + edit.Origin.Y * scale - 2, height = (size.Height + 6) * scale;
        var box = new TextArea
        {
            Id = "annotation-text", Ref = _editor, Value = edit.Text, Placeholder = hint,
            Style = string.Create(inv, $"position:absolute;left:{left}px;top:{top}px;width:{(size.Width + 12) * scale}px;height:{height}px;font-size:{Style.FontSize * scale}px;font-weight:600;line-height:1.33;padding:1px 2px;border:1px dashed #60a5fa;border-radius:4px;min-width:0;min-height:0;resize:none;overflow:hidden;color:{color};background-color:{(Style.TextCapsule ? Hex(Style.Color) : "#00000040")};"),
            OnInput = e => { if (Editing is { } now) { Editing = now with { Text = e.Value }; _changed(); } },
            OnPointerDown = e => e.StopPropagation(),
            OnBlur = _ => CommitText(),
            OnKeyDownCapture = e =>
            {
                if (e.IsComposing) return;
                if (e.PhysicalKey == PhysicalKey.Escape) { e.PreventDefault(); e.StopPropagation(); CancelText(); }
                else if (e.PhysicalKey == PhysicalKey.KeyB && e.Modifiers.Has(KeyModifiers.Control)) { e.PreventDefault(); e.StopPropagation(); ToggleTextBackground(); }
                else if (e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumpadEnter && !e.Modifiers.Has(KeyModifiers.Shift)) { e.PreventDefault(); e.StopPropagation(); CommitText(); }
            },
            OnKeyDown = e => e.StopPropagation(),
        };
        return new Div
        {
            Children =
            [
                box,
                new Div { Class = "text-hint", Style = string.Create(inv, $"left:{left}px;top:{top + height + 4}px;"), Children = [new Text(L.T(Style.TextCapsule ? "Enter: done · Ctrl+B: without background" : "Enter: done · Ctrl+B: background"))] },
            ],
        };
    }

    public static string Hex(Color c) => $"#{(int)MathF.Round(c.R * 255):x2}{(int)MathF.Round(c.G * 255):x2}{(int)MathF.Round(c.B * 255):x2}";

    // ---- paint ----

    public void Paint(DrawingContext dc, AnnotationRenderer renderer, Rect area)
    {
        IEnumerable<Annotation> items = Doc.Items;
        if (Editing?.Index is { } hidden) items = Doc.Items.Where((_, i) => i != hidden);
        if (Draft is { } draft) items = items.Append(draft);
        renderer.Draw(dc, items, area);
        if (Editing is null && _drag == Drag.None && _hover is { } h && h != Selected && h < Doc.Items.Count) PaintHover(dc, Doc.Items[h]);
        if (Editing is null && SelectedItem is { } s) PaintSelected(dc, s, renderer.Scale, area);
        if (Tool == ToolKind.Eraser && Limit.Contains(Pointer))
        {
            var r = Style.EraserRadius;
            dc.StrokePath(VectorPath.FromEllipse(new Rect(Pointer.X - r, Pointer.Y - r, r * 2, r * 2)), Color.White, new Stroke(1.5f));
            dc.StrokePath(VectorPath.FromEllipse(new Rect(Pointer.X - r - 1, Pointer.Y - r - 1, r * 2 + 2, r * 2 + 2)), Color.Black.WithAlpha(0.5f), new Stroke(1));
        }
    }

    static readonly Color s_accent = Color.Parse("#3b82f6"), s_badge = Color.Parse("#141a24db");
    static readonly float[] s_dash = [4, 3];

    /// <summary>A dashed frame that stays visible on light and dark pictures.</summary>
    static void PaintOutline(DrawingContext dc, Annotation a, Color line, Color under)
    {
        VectorPath? path = a.HandleBox is { } box ? new PathBuilder().AddRect(box.Inflate(2)).ToPath()
            : a.Tool == ToolKind.Step && a.Style.StepRadius + 3 is var r ? VectorPath.FromEllipse(new Rect(a.Start.X - r, a.Start.Y - r, r * 2, r * 2)) : null;
        if (path is null) return;
        dc.StrokePath(path, under, new Stroke(2.2f));
        dc.StrokePath(path, line, new Stroke(1.25f, dashes: s_dash));
    }

    static void PaintHover(DrawingContext dc, Annotation a)
    {
        PaintOutline(dc, a, s_accent, Color.White.WithAlpha(0.65f));
        // Lines have no frame, so their ends are shown.
        if (a.IsLine) foreach (var (_, p) in a.Handles()) Dot(dc, p, 3.2f, Color.White, s_accent);
    }

    static void Dot(DrawingContext dc, Point p, float radius, Color fill, Color edge)
    {
        dc.FillCircle(p, radius, edge);
        dc.FillCircle(p, radius - 1.4f, fill);
    }

    void PaintSelected(DrawingContext dc, Annotation a, float scale, Rect area)
    {
        PaintOutline(dc, a, Color.White, s_accent.WithAlpha(0.85f));
        AnnotationHandle? hot = _drag == Drag.Handle ? _handle : _hoverHandle;
        foreach (var (handle, p) in a.Handles())
            if (handle == hot) Dot(dc, p, 6, s_accent, Color.White); else Dot(dc, p, 4.8f, Color.White, s_accent);
        if (_drag != Drag.Handle || !_moved) return;
        var text = TextRendering.Layout(a.Readout(_handle, scale), 11.5f, Color.White, bold: true);
        var box = a.Bounds;
        float w = text.Width + 14, y = box.Y - 29 >= area.Y + 4 ? box.Y - 29 : MathF.Min(area.Bottom - 25, box.Bottom + 8);
        float x = Math.Clamp(box.Center.X - w / 2, area.X + 4, MathF.Max(area.X + 4, area.Right - w - 4));
        dc.FillRoundRect(new RoundRect(new Rect(x, y, w, 21), 5), s_badge);
        text.Paint(dc, new Point(x + 7, y + (21 - text.Height) / 2));
    }

    public string Cursor(Point p)
    {
        if (HandleAt(p) is { } handle)
            return handle switch
            {
                AnnotationHandle.Left or AnnotationHandle.Right => "ew-resize", AnnotationHandle.Top or AnnotationHandle.Bottom => "ns-resize",
                AnnotationHandle.TopLeft or AnnotationHandle.BottomRight or AnnotationHandle.StepRadius => "nwse-resize", AnnotationHandle.TopRight or AnnotationHandle.BottomLeft => "nesw-resize",
                _ => "pointer",
            };
        if (Tool != ToolKind.Eraser && Doc.HitMoveIndex(p, Selected, Tool, false) is not null) return "move";
        return Tool switch { null => "", ToolKind.Text => "text", ToolKind.Eraser => "none", _ => "crosshair" };
    }
}
