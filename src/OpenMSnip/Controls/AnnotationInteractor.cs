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

    public void Reset()
    {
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

    public void SetStyle(Func<AnnotationStyle, AnnotationStyle> change)
    {
        Style = change(Style);
        StyleChanged?.Invoke(Style);
        if (SelectedItem is { } item && Selected is { } i)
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
            var (tool, style) = SelectedItem is { } s ? (s.Tool, s.Style) : (Tool ?? ToolKind.Rect, Style);
            return tool switch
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
        var tool = SelectedItem?.Tool ?? Tool;
        SetStyle(s => tool switch { ToolKind.Text => s with { FontSize = value }, ToolKind.Mosaic or ToolKind.Blur => s with { BlockSize = value }, _ => s with { LineWidth = value } });
    }

    // ---- pointer ----

    /// <summary>Starts a drawing or editing action. Returns false when the point belongs to the host.</summary>
    public bool PointerDown(Point p, KeyModifiers modifiers, int clicks)
    {
        Pointer = _anchor = _last = p;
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
            case Drag.Move when _original is { } o && Selected is { } i:
                var delta = o.ClampMove(p.X - _anchor.X, p.Y - _anchor.Y, Limit);
                Doc.Replace(i, o.Translate(delta.X, delta.Y));
                _repaint();
                break;
            case Drag.Handle when _original is { } o && Selected is { } i:
                var resized = o.Resize(_handle, Geometry.Clamp(p, Limit), shift);
                if (resized.Tool == ToolKind.Text) resized = resized with { Box = new Rect(resized.Box.TopLeft, TextRendering.MeasureAnnotation(resized.Text, resized.Style)) };
                Doc.Replace(i, resized);
                _repaint();
                break;
            case Drag.Erase:
                if (Doc.Erase(_last, p, Style.EraserRadius)) Selected = null;
                _repaint();
                break;
            default: if (Tool == ToolKind.Eraser) _repaint(); break;
        }
        _last = p;
    }

    public void PointerUp()
    {
        var drag = _drag;
        _drag = Drag.None;
        switch (drag)
        {
            case Drag.Draw when Draft is { } d:
                Draft = null;
                if (!d.IsTrivial) Doc.Add(d);
                break;
            case Drag.Move or Drag.Handle or Drag.Erase: Doc.Commit(); break;
            default: return;
        }
        _original = null;
        Changed();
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
                case PhysicalKey.KeyC when !shift && SelectedItem is { } item: _clipboard = item; _copied = null; return true;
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
            default: return false;
        }
    }

    // ---- text ----

    void BeginText(Point origin, string text, int? index)
    {
        Editing = new TextEdit(origin, text, index);
        if (index is { } i) Style = Doc.Items[i].Style;
        Selected = null;
        Changed();
        Ui.FocusWhenReady(_editor);
    }

    public void CommitText()
    {
        if (Editing is not { } edit) return;
        Editing = null;
        var text = edit.Text.TrimEnd();
        if (edit.Index is { } i && i < Doc.Items.Count)
        {
            if (text.Length == 0) Doc.RemoveAt(i);
            else if (text != Doc.Items[i].Text)
            {
                Doc.Begin();
                Doc.Replace(i, Doc.Items[i] with { Text = text, Box = new Rect(edit.Origin, TextRendering.MeasureAnnotation(text, Doc.Items[i].Style)) });
                Doc.Commit();
            }
        }
        else if (text.Trim().Length > 0)
            Doc.Add(new Annotation { Tool = ToolKind.Text, Style = Style, Text = text, Box = new Rect(edit.Origin, TextRendering.MeasureAnnotation(text, Style)) });
        Changed();
        EditingEnded?.Invoke();
    }

    void CancelText() { Editing = null; Changed(); EditingEnded?.Invoke(); }

    /// <summary>The live text box. Offset and scale map renderer points to window points.</summary>
    public Node? BuildEditor(Point offset, float scale = 1)
    {
        if (Editing is not { } edit) return null;
        var size = TextRendering.MeasureAnnotation(edit.Text.Length == 0 ? "M" : edit.Text + "M", Style);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string color = Style.TextCapsule && Style.Color is { R: > .8f, G: > .8f } ? "#1c1e24" : Style.TextCapsule ? "#ffffff" : Hex(Style.Color);
        return new TextArea
        {
            Id = "annotation-text", Ref = _editor, Value = edit.Text,
            Style = string.Create(inv, $"position:absolute;left:{offset.X + edit.Origin.X * scale - 3}px;top:{offset.Y + edit.Origin.Y * scale - 2}px;width:{(size.Width + 12) * scale}px;height:{(size.Height + 6) * scale}px;font-size:{Style.FontSize * scale}px;font-weight:600;line-height:1.33;padding:1px 2px;border:1px dashed #60a5fa;border-radius:4px;min-width:0;min-height:0;resize:none;overflow:hidden;color:{color};background-color:{(Style.TextCapsule ? Hex(Style.Color) : "#00000040")};"),
            OnInput = e => { if (Editing is { } now) { Editing = now with { Text = e.Value }; _changed(); } },
            OnPointerDown = e => e.StopPropagation(),
            OnBlur = _ => CommitText(),
            OnKeyDownCapture = e =>
            {
                if (e.IsComposing) return;
                if (e.PhysicalKey == PhysicalKey.Escape) { e.PreventDefault(); e.StopPropagation(); CancelText(); }
                else if (e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumpadEnter && !e.Modifiers.Has(KeyModifiers.Shift)) { e.PreventDefault(); e.StopPropagation(); CommitText(); }
            },
            OnKeyDown = e => e.StopPropagation(),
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
        if (SelectedItem is { } s)
        {
            if (s.HandleBox is { } box) dc.StrokeRect(box.Inflate(2), Color.White.WithAlpha(0.9f), new Stroke(1));
            foreach (var (_, p) in s.Handles())
            {
                dc.FillCircle(p, 4.5f, Color.White);
                dc.FillCircle(p, 3.2f, Color.Parse("#3b82f6"));
            }
        }
        if (Tool == ToolKind.Eraser && Limit.Contains(Pointer))
        {
            var r = Style.EraserRadius;
            dc.StrokePath(VectorPath.FromEllipse(new Rect(Pointer.X - r, Pointer.Y - r, r * 2, r * 2)), Color.White, new Stroke(1.5f));
            dc.StrokePath(VectorPath.FromEllipse(new Rect(Pointer.X - r - 1, Pointer.Y - r - 1, r * 2 + 2, r * 2 + 2)), Color.Black.WithAlpha(0.5f), new Stroke(1));
        }
    }

    public string Cursor(Point p)
    {
        if (SelectedItem?.HitHandle(p) is not null) return "pointer";
        if (Tool != ToolKind.Eraser && Doc.HitMoveIndex(p, Selected, Tool, false) is not null) return "move";
        return Tool switch { null => "", ToolKind.Text => "text", ToolKind.Eraser => "none", _ => "crosshair" };
    }
}
