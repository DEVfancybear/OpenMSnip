using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Capture;

public sealed partial class CaptureView
{
    // ---- window and control detection ----

    readonly Dictionary<nint, (PixelRect Zone, List<PixelRect> Path)> _paths = [];
    List<Rect> _candidates = [];
    int _level;
    nint _hoverWindow;
    bool _probing;

    Rect? HoverRect => _autoSnap && _candidates.Count > 0 ? _candidates[Math.Clamp(_level, 0, _candidates.Count - 1)] : null;

    /// <summary>Candidates run from the smallest element under the cursor up to the whole display.</summary>
    void UpdateSnap()
    {
        if (!_autoSnap || !_hasMouse) { _candidates = []; return; }
        int x = _display.Bounds.X + (int)(_mouse.X * _display.Scale), y = _display.Bounds.Y + (int)(_mouse.Y * _display.Scale);
        var window = WindowFinder.At(_session.Windows, x, y);
        nint handle = window?.Handle ?? 0;
        var found = new List<PixelRect>();
        if (window is not null)
        {
            if (Config.AutoSnap == AutoSnapMode.WindowAndControls)
            {
                found.AddRange(window.Children.Where(c => WindowFinder.Contains(c, x, y)));
                if (_paths.TryGetValue(handle, out var known) && WindowFinder.Contains(known.Zone, x, y)) found.AddRange(known.Path.Where(c => WindowFinder.Contains(c, x, y)));
                else ProbeControls(window, x, y);
            }
            found.Add(window.Bounds);
        }
        found.Add(_display.Bounds);
        var next = found.Select(r => WindowFinder.Intersect(r, _display.Bounds)).Where(r => r.Width > 8 && r.Height > 8)
            .Distinct().OrderBy(r => (long)r.Width * r.Height).Select(_display.ToLocal).ToList();
        if (handle != _hoverWindow) { _hoverWindow = handle; _level = 0; }
        _candidates = next;
        _level = Math.Clamp(_level, 0, Math.Max(0, next.Count - 1));
    }

    /// <summary>UI Automation can block on a busy program, so it runs in the background and only refines the result.</summary>
    void ProbeControls(WindowInfo window, int x, int y)
    {
        if (_probing) return;
        _probing = true;
        var cancel = _closing.Token;
        Task.Run(() =>
        {
            List<PixelRect> path = [];
            try { using var uia = Uia.Create(); path = uia?.ControlPath(window.Handle, x, y, 14, cancel) ?? []; }
            catch (Exception e) { Log.Warn("snap", "UI Automation failed", e); }
            Ui.Post(() =>
            {
                _probing = false;
                if (cancel.IsCancellationRequested) return;
                _paths[window.Handle] = (path.Count > 0 ? path[^1] : new PixelRect(x - 4, y - 4, 8, 8), path);
                if (_selection is null) { UpdateSnap(); Repaint(); }
            });
        }, cancel);
    }

    // ---- pointer ----

    readonly ClickCounter _clicks = new();
    (long Time, Point Place, Rect Region) _still;

    void PointerDown(PointerEvent e)
    {
        _root.Current?.Focus();
        _shiftAlone = false;
        if (TranslationPointer(e, down: true)) return;
        var p = _mouse = e.Position;
        _hasMouse = true;
        if (e.Button == PointerButtons.Right) { StepBack(); return; }
        if (e.Button == PointerButtons.Middle) { Finish(CaptureAction.Pin); return; }
        if (e.Button != PointerButtons.Left) return;
        _root.Current?.SetPointerCapture(e.PointerId);
        if (_eyedropper) { PickColor(); return; }
        if (_selection is { } selection)
        {
            if (_ink.PointerDown(p, e.Modifiers, _clicks.Press(e))) { Refresh(); return; }
            if (Geometry.HitHandleOrEdge(p, selection) is { } handle) { (_drag, _handle, _initial, _anchor) = (Drag.Resize, handle, selection, p); Refresh(); return; }
            if (selection.Contains(p))
            {
                (_drag, _initial, _anchor) = (Drag.Move, selection, p);
                Refresh();
                return;
            }
            // Marks belong to the region, so a stray click outside must not discard them.
            if (!_ink.Doc.IsEmpty || _ink.Tool is not null) return;
        }
        _session.Claim(this);
        _hasMouse = true;
        (_drag, _anchor) = (Drag.Pending, p);
        Refresh();
    }

    void PointerMove(PointerEvent e)
    {
        var p = e.Position;
        bool shift = e.Modifiers.Has(KeyModifiers.Shift);
        if (_translation is not null || DragBars(p)) return;
        var previous = _mouse;
        _mouse = p;
        if (!_hasMouse) { _hasMouse = true; Invalidate(); }
        if (_ink.IsDragging) { _ink.PointerMove(p, e.Modifiers); return; }
        switch (_drag)
        {
            case Drag.Pending when Geometry.Distance(_anchor, p) > 4:
                _drag = Drag.Create;
                goto case Drag.Create;
            case Drag.Create:
                if (_space) _anchor = new Point(_anchor.X + p.X - previous.X, _anchor.Y + p.Y - previous.Y);
                SetSelection(Geometry.Normalized(_anchor, Geometry.Clamp(shift ? Geometry.SquareEnd(_anchor, p) : p, Bounds)));
                break;
            case Drag.Move:
                SetSelection(_initial.Offset(p.X - _anchor.X, p.Y - _anchor.Y));
                break;
            case Drag.Resize:
                SetSelection(Geometry.Resize(_handle, _initial, new Point(p.X - _anchor.X, p.Y - _anchor.Y), keepAspect: shift).Intersect(Bounds));
                break;
            default:
                _ink.PointerMove(p, e.Modifiers);
                if (_selection is null) UpdateSnap();
                break;
        }
        UpdateCursor();
        Repaint();
    }

    void PointerUp(PointerEvent e)
    {
        if (TranslationPointer(e, down: false)) return;
        // The framework may leave out or predict moves, so the place of the release decides.
        if (_drag != Drag.None || _ink.IsDragging || _barsGrip is not null) PointerMove(e);
        _root.Current?.ReleasePointerCapture(e.PointerId);
        if (_barsGrip is not null) { _barsGrip = null; return; }
        if (_ink.IsDragging) { _ink.PointerUp(); return; }
        var drag = _drag;
        _drag = Drag.None;
        if (drag == Drag.Move && _selection == _initial && ClickedTwice(e.Position, _initial)) { Finish(CaptureAction.Copy); return; }
        if (drag == Drag.Pending) SetSelection(HoverRect);
        if (drag == Drag.Create && _selection is { Width: < 3 } or { Height: < 3 }) SetSelection(null);
        if (drag is Drag.Pending or Drag.Create && _selection is not null && _session.Immediate is { } action) { Finish(action); return; }
        UpdateCursor();
        Refresh();
    }

    /// <summary>Both clicks must lie in the same finished region, so that a drag or the click that chose a window never copies at once.</summary>
    bool ClickedTwice(Point p, Rect region)
    {
        var last = _still;
        _still = (Environment.TickCount64, p, region);
        return last.Region == region && _still.Time - last.Time <= ClickCounter.Interval && Geometry.Distance(last.Place, p) <= 6;
    }

    void UpdateCursor()
    {
        string cursor = "crosshair";
        if (_translation is not null) cursor = "default";
        else if (_selection is { } s && !_eyedropper)
        {
            cursor = _ink.Cursor(_mouse);
            if (cursor.Length == 0 || cursor == "crosshair")
                cursor = Geometry.HitHandleOrEdge(_mouse, s) switch
                {
                    ResizeHandle.TopLeft or ResizeHandle.BottomRight => "nwse-resize", ResizeHandle.TopRight or ResizeHandle.BottomLeft => "nesw-resize",
                    ResizeHandle.Top or ResizeHandle.Bottom => "ns-resize", ResizeHandle.Left or ResizeHandle.Right => "ew-resize",
                    _ => cursor.Length > 0 ? cursor : s.Contains(_mouse) ? "move" : "crosshair",
                };
        }
        if (cursor != _cursor) { _cursor = cursor; Invalidate(); }
    }

    void Wheel(WheelEvent e)
    {
        if (_translation is not null) return;
        int direction = e.DeltaY < 0 ? 1 : -1;
        if (_selection is null && _drag == Drag.None) { StepLevel(direction); return; }
        if (_ink.Tool is not null || _ink.Selected is not null) _ink.AdjustSize(direction);
    }

    void StepLevel(int direction) { _level = Math.Clamp(_level + direction, 0, Math.Max(0, _candidates.Count - 1)); Repaint(); }

    /// <summary>Esc and right click undo one thing at a time and finally leave the capture.</summary>
    void StepBack()
    {
        if (_saveMenu) _saveMenu = false;
        else if (_caliper) _caliper = false;
        else if (_eyedropper) _eyedropper = false;
        else if (_panel != Panel.None) _panel = Panel.None;
        else if (_ink.StepBack()) { }
        else if (_drag is Drag.Pending or Drag.Create) { _drag = Drag.None; SetSelection(null); }
        else if (_drag != Drag.None) { _drag = Drag.None; SetSelection(_initial); }
        else if (_selection is not null && _session.Immediate is null)
        {
            SetSelection(null);
            _barsAt = null;
            _ink.Reset();
            (_backdrop, _watermark) = (BackdropStyle.None, WatermarkStyle.None);
            UpdateSnap();
        }
        else { _session.Cancel(); return; }
        UpdateCursor();
        Refresh();
    }

    // ---- keyboard ----

    bool _shiftAlone;

    void KeyUp(KeyEvent e)
    {
        if (e.PhysicalKey == PhysicalKey.Space) _space = false;
        // Shift is also part of other shortcuts and of drags, so only a tap of its own counts.
        if (e.PhysicalKey is PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight && _shiftAlone) { _shiftAlone = false; CycleColorFormat(); }
    }

    void KeyDown(KeyEvent e)
    {
        bool isShift = e.PhysicalKey is PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight;
        _shiftAlone = isShift && (_shiftAlone || !e.IsRepeat) && _ink.Editing is null && _drag == Drag.None;
        if (_ink.Editing is not null || TranslationKey(e)) return;
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control), shift = e.Modifiers.Has(KeyModifiers.Shift), alt = e.Modifiers.Has(KeyModifiers.Alt);
        if (isShift) return;
        if (Config.HotKey(GlobalAction.Pin) is { } pin && pin.Key == e.PhysicalKey && pin.Modifiers == e.Modifiers) { Finish(CaptureAction.Pin); return; }
        if (_selection is not null && _ink.KeyDown(e)) return;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Escape: if (!e.IsRepeat) StepBack(); return;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter:
                if (!e.IsRepeat) Finish(_session.Immediate ?? (alt ? CaptureAction.CopyPath : CaptureAction.Copy));
                return;
            case PhysicalKey.Tab: CycleColorFormat(); return;
            case PhysicalKey.Space: _space = true; return;
            case PhysicalKey.ArrowLeft: Nudge(-1, 0, ctrl, shift); return;
            case PhysicalKey.ArrowRight: Nudge(1, 0, ctrl, shift); return;
            case PhysicalKey.ArrowUp: Nudge(0, -1, ctrl, shift); return;
            case PhysicalKey.ArrowDown: Nudge(0, 1, ctrl, shift); return;
            case PhysicalKey.BracketLeft or PhysicalKey.Minus: StepLevel(-1); return;
            case PhysicalKey.BracketRight or PhysicalKey.Equal: StepLevel(1); return;
        }
        if (_session.Immediate is not null) { if (CanvasKeys.Find(Config.CanvasKeyOverrides, e.PhysicalKey) == CanvasAction.Cancel) _session.Cancel(); return; }
        if (ctrl)
        {
            switch (e.PhysicalKey)
            {
                case PhysicalKey.KeyC: Finish(shift ? CaptureAction.CopyPath : CaptureAction.Copy); break;
                case PhysicalKey.KeyS: Finish(shift ? CaptureAction.SaveAs : CaptureAction.QuickSave); break;
                case PhysicalKey.KeyO: Finish(CaptureAction.Ocr); break;
                case PhysicalKey.KeyB: Run(CanvasAction.TextCapsule, false, false); break;
                case PhysicalKey.KeyA: SetSelection(Bounds); Refresh(); break;
            }
            return;
        }
        if (e.PhysicalKey is >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9) { UseTool((ToolKind)(e.PhysicalKey - PhysicalKey.Digit0)); return; }
        if (CanvasKeys.Find(Config.CanvasKeyOverrides, e.PhysicalKey) is { } action && !e.IsRepeat) Run(action, shift, alt);
    }

    void UseTool(ToolKind tool)
    {
        _eyedropper = false;
        _panel = Panel.None;
        if (_selection is null) SetSelection(HoverRect ?? Bounds);
        _ink.ToggleTool(tool);
        UpdateCursor();
    }

    void Run(CanvasAction action, bool shift, bool alt)
    {
        switch (action)
        {
            case CanvasAction.Copy when _selection is null || _eyedropper || alt: CopyColor(); break;
            case CanvasAction.Copy: Finish(CaptureAction.Copy); break;
            case CanvasAction.QuickSave: Finish(shift ? CaptureAction.SaveAs : CaptureAction.QuickSave); break;
            case CanvasAction.Pin: Finish(CaptureAction.Pin); break;
            case CanvasAction.Ocr: Finish(shift ? CaptureAction.Latex : CaptureAction.Ocr, alt); break;
            case CanvasAction.Translate: Finish(CaptureAction.Translate, alt); break;
            case CanvasAction.LongShot: Finish(CaptureAction.LongShot); break;
            case CanvasAction.Record: Finish(CaptureAction.Record); break;
            case CanvasAction.Cancel: _session.Cancel(); break;
            case CanvasAction.Rect: UseTool(shift ? ToolKind.Ellipse : ToolKind.Rect); break;
            case CanvasAction.Arrow: UseTool(shift ? ToolKind.Line : ToolKind.Arrow); break;
            case CanvasAction.Pen: UseTool(shift ? ToolKind.Highlighter : ToolKind.Pen); break;
            case CanvasAction.Text: UseTool(ToolKind.Text); break;
            case CanvasAction.Step: UseTool(ToolKind.Step); break;
            case CanvasAction.Mosaic: UseTool(shift ? ToolKind.Blur : ToolKind.Mosaic); break;
            case CanvasAction.Eraser when _selection is null && CaptureSession.LastRegion is { } last && WindowFinder.Intersect(last, _display.Bounds) is { Width: > 2, Height: > 2 } visible:
                SetSelection(_display.ToLocal(visible)); break;
            case CanvasAction.Eraser when _selection is not null: UseTool(ToolKind.Eraser); break;
            case CanvasAction.TextCapsule: _ink.SetStyle(s => s with { TextCapsule = !s.TextCapsule }); break;
            case CanvasAction.CornerRadius when alt: _radiusRatio = 0; break;
            case CanvasAction.CornerRadius when _selection is not null: TogglePanel(Panel.Radius); break;
            case CanvasAction.RelativeCoordinates: _relative = !_relative; break;
            case CanvasAction.Watermark when alt: _watermark = WatermarkStyle.None; break;
            case CanvasAction.Watermark when _selection is not null: TogglePanel(Panel.Watermark); break;
            case CanvasAction.SnapWindow:
                var c = _display.ToPhysical(_selection is { } s ? new Rect(s.Center.X, s.Center.Y, 1, 1) : new Rect(_mouse.X, _mouse.Y, 1, 1));
                if (WindowFinder.At(_session.Windows, c.X, c.Y) is { } w) SetSelection(_display.ToLocal(WindowFinder.Intersect(w.Bounds, _display.Bounds)));
                if (alt) { Finish(CaptureAction.Copy); return; }
                break;
            case CanvasAction.Caliper: _caliper = !_caliper; break;
            case CanvasAction.Eyedropper: if (_selection is null) SetSelection(HoverRect); _eyedropper = !_eyedropper; break;
            case CanvasAction.CopyCoordinates: CopyCoordinates(); return;
            case CanvasAction.ToggleMagnifier: _magnifierForced = _selection is not null && !_magnifierForced; if (_selection is null) _magnifier = !_magnifier; break;
            case CanvasAction.ToggleTips: Config.ShowShortcutTips = _tips = !_tips; App.SaveConfig(); break;
            case CanvasAction.ToggleAutoSnap: _autoSnap = !_autoSnap; UpdateSnap(); break;
        }
        UpdateCursor();
        Refresh();
    }

    /// <summary>Arrows move the cursor before a region exists. Afterwards they move it, Ctrl grows it and Shift shrinks it.</summary>
    void Nudge(int dx, int dy, bool ctrl, bool shift)
    {
        float step = 1 / _display.Scale;
        if (_selection is not { } s)
        {
            var at = Win32.CursorPosition;
            int n = shift ? 5 : 1;
            Win32.SetCursorPos(at.X + dx * n, at.Y + dy * n);
            return;
        }
        if (ctrl) s = new Rect(dx < 0 ? s.X - step : s.X, dy < 0 ? s.Y - step : s.Y, s.Width + Math.Abs(dx) * step, s.Height + Math.Abs(dy) * step).Intersect(Bounds);
        else if (shift) s = new Rect(dx > 0 ? s.X + step : s.X, dy > 0 ? s.Y + step : s.Y, MathF.Max(4 * step, s.Width - Math.Abs(dx) * step), MathF.Max(4 * step, s.Height - Math.Abs(dy) * step));
        else s = s.Offset(dx * step, dy * step);
        SetSelection(s);
        Refresh();
    }

    // ---- color and coordinates ----

    (int X, int Y) MousePixel => (Math.Clamp((int)(_mouse.X * _display.Scale), 0, _shot.Width - 1), Math.Clamp((int)(_mouse.Y * _display.Scale), 0, _shot.Height - 1));
    Rgb MouseColor { get { var (x, y) = MousePixel; return _shot.Sample(x, y); } }

    (int X, int Y) Coordinates
    {
        get
        {
            var (x, y) = MousePixel;
            if (!_relative || _selection is not { } s) return (_display.Bounds.X + x, _display.Bounds.Y + y);
            return (x - (int)MathF.Round(s.X * _display.Scale), y - (int)MathF.Round(s.Y * _display.Scale));
        }
    }

    void CycleColorFormat()
    {
        _format = (ColorCopyFormat)(((int)_format + 1) % 4);
        Config.ColorFormat = _format;
        App.SaveConfig();
        Repaint();
    }

    void CopyColor()
    {
        var color = MouseColor;
        var text = color.Format(_format);
        bool stay = _selection is not null;
        if (!stay) _session.Cancel();
        ImageActions.CopyText(text, L.T("Color {0} copied", text), color);
        if (stay) Refresh();
    }

    void CopyCoordinates()
    {
        var (x, y) = Coordinates;
        if (_selection is null) _session.Cancel();
        ImageActions.CopyText($"{x}, {y}", L.T("Position {0} copied", $"{x}, {y}"));
    }

    void PickColor()
    {
        var color = MouseColor.ToColor();
        _eyedropper = false;
        _ink.SetStyle(s => s with { Color = color });
        UpdateCursor();
        Refresh();
    }
}
