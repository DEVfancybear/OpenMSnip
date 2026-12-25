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
    Point _levelAt;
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
        if (Config.AutoSnap == AutoSnapMode.WindowAndControls) AddSeen(found, window, x, y);
        found.Add(_display.Bounds);
        var next = found.Select(r => WindowFinder.Intersect(r, _display.Bounds)).Where(r => r.Width > 8 && r.Height > 8)
            .Distinct().OrderBy(r => (long)r.Width * r.Height).Select(_display.ToLocal).ToList();
        // A level chosen with the wheel belongs to the place where it was chosen.
        if (handle != _hoverWindow || _level > 0 && Geometry.Distance(_levelAt, _mouse) > 14) { _hoverWindow = handle; _level = 0; }
        _candidates = next;
        _level = Math.Clamp(_level, 0, Math.Max(0, next.Count - 1));
    }

    /// <summary>What the pixels showed around the pointer: the place it was looked for, and the rectangles in desktop pixels.</summary>
    (PixelRect Zone, List<PixelRect> Found)? _seen;
    bool _looking;

    /// <summary>Programs that draw everything themselves report no elements. Their cards and buttons are found in the picture instead.</summary>
    void AddSeen(List<PixelRect> found, WindowInfo? window, int x, int y)
    {
        var area = WindowFinder.Intersect(window?.Bounds ?? _display.Bounds, _display.Bounds);
        if (window is not null && (!_paths.TryGetValue(window.Handle, out var asked) || !WindowFinder.Contains(asked.Zone, x, y))) return;
        if (found.Any(r => (long)r.Width * r.Height < 0.92 * area.Width * area.Height)) return;
        if (_seen is { } seen && WindowFinder.Contains(seen.Zone, x, y)) { found.AddRange(seen.Found.Where(r => WindowFinder.Contains(r, x, y))); return; }
        if (_looking || _drag is not null) return;
        _looking = true;
        var (cancel, origin) = (_closing.Token, _display.Bounds);
        Task.Run(() =>
        {
            var rects = VisualDetector.Find(_shot, x - origin.X, y - origin.Y, new PixelRect(area.X - origin.X, area.Y - origin.Y, area.Width, area.Height), _display.Scale, cancel);
            Ui.Post(() =>
            {
                _looking = false;
                if (cancel.IsCancellationRequested) return;
                int near = (int)(6 * _display.Scale);
                _seen = (new PixelRect(x - near, y - near, near * 2, near * 2), [.. rects.Select(r => new PixelRect(r.X + origin.X, r.Y + origin.Y, r.Width, r.Height))]);
                if (_selection is null) { UpdateSnap(); Repaint(); }
            });
        }, cancel);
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
        // A click beside the text box only finishes the text.
        bool typing = _ink.Editing is not null;
        _root.Current?.Focus();
        if (typing) { _ink.CommitText(); return; }
        _shiftAlone = false;
        if (TranslationPointer(e, down: true)) return;
        var p = _mouse = e.Position;
        _hasMouse = true;
        if (e.Button == PointerButtons.Right) { StepBack(); return; }
        if (e.Button == PointerButtons.Middle) { Finish(CaptureAction.Pin); return; }
        if (e.Button != PointerButtons.Left) return;
        // A click beside the open menu only closes it.
        if (_saveMenu || _moreMenu) { (_saveMenu, _moreMenu) = (false, false); Refresh(); return; }
        if (_nextClick is { Do: var act }) { OnNextClick(null); act(); return; }
        if (_caliper && _ink.Doc.IsEmpty && _drag is null && Measured is { Width: >= 8, Height: >= 8 } measured) { _caliper = false; TakeRegion(measured); return; }
        _root.Current?.SetPointerCapture(e.PointerId);
        if (_eyedropper || _selection is not null && e.Modifiers.Has(KeyModifiers.Alt)) { PickColor(); return; }
        if (_selection is { } selection)
        {
            void Start(Drag drag) { _drag = drag; Refresh(); }
            // The selected mark comes first, then the corners of the region, then the other marks.
            if (_ink.HandleAt(p) is null)
            {
                if (Geometry.HitHandle(p, selection) is { } corner) { Start(new Drag.Resize(p, selection, corner)); return; }
                if (_space && selection.Contains(p)) { Start(new Drag.Move(p, selection)); return; }
            }
            if (_ink.PointerDown(p, e.Modifiers, _clicks.Press(e))) { Refresh(); return; }
            if (Geometry.HitHandleOrEdge(p, selection) is { } handle) { Start(new Drag.Resize(p, selection, handle)); return; }
            if (selection.Contains(p)) { Start(new Drag.Move(p, selection)); return; }
            // Marks belong to the region, so a stray click outside must not discard them.
            if (!_ink.Doc.IsEmpty || _ink.Tool is not null) return;
        }
        _session.Claim(this);
        _hasMouse = true;
        _drag = new Drag.Press(p);
        Refresh();
    }

    void PointerMove(PointerEvent e)
    {
        var p = e.Position;
        bool shift = e.Modifiers.Has(KeyModifiers.Shift);
        if (_translation is not null || DragBars(p)) return;
        var previous = _mouse;
        _mouse = p;
        _alt = e.Modifiers.Has(KeyModifiers.Alt);
        if (_tipsBox.Intersects(NearPointer)) Invalidate();
        if (!_hasMouse) { _hasMouse = true; Invalidate(); }
        if (_ink.IsDragging) { _ink.PointerMove(p, e.Modifiers); return; }
        if (_drag is Drag.Press { Anchor: var pressed } && Geometry.Distance(pressed, p) > 4) _drag = new Drag.Create(pressed);
        switch (_drag)
        {
            case Drag.Create { Anchor: var anchor }:
                // Space takes the whole region along while it is drawn.
                if (_space) _drag = new Drag.Create(anchor = new Point(anchor.X + p.X - previous.X, anchor.Y + p.Y - previous.Y));
                SetSelection(Geometry.Normalized(anchor, Geometry.Clamp(shift ? Geometry.SquareEnd(anchor, p) : p, Bounds)));
                break;
            case Drag.Move m: MoveSelection(m.Initial.Offset(p.X - m.Anchor.X, p.Y - m.Anchor.Y)); break;
            case Drag.Resize r:
                SetSelection(Geometry.Resize(r.Handle, r.Initial, new Point(p.X - r.Anchor.X, p.Y - r.Anchor.Y), keepAspect: shift).Intersect(Bounds));
                break;
            case Drag.Press or null:
                if (OverBars(p)) _ink.ClearHover(); else _ink.PointerMove(p, e.Modifiers);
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
        if (_drag is not null || _ink.IsDragging || _barsGrip is not null) PointerMove(e);
        _root.Current?.ReleasePointerCapture(e.PointerId);
        if (ReleaseBars()) return;
        if (_ink.IsDragging)
        {
            // Two clicks on an empty place copy with a tool in the hand as well.
            if (_ink.PointerUp()) _still = default;
            else if (_selection is { } region && ClickedTwice(e.Position, region)) Finish(CaptureAction.Copy);
            return;
        }
        var drag = _drag;
        _drag = null;
        switch (drag)
        {
            case Drag.Move { Initial: var before } when _selection == before && ClickedTwice(e.Position, before): Finish(CaptureAction.Copy); return;
            // Alt and a click take the window alone; the overlay stays until its picture is there.
            case Drag.Press when e.Modifiers.Has(KeyModifiers.Alt) && _session.Immediate is null: TakeWindow(CaptureAction.Copy); Refresh(); return;
            case Drag.Press: SetSelection(HoverRect); break;
            case Drag.Create when _selection is { Width: < 3 } or { Height: < 3 }: SetSelection(null); break;
        }
        if (drag is Drag.Press or Drag.Create && _selection is not null && _session.Immediate is { } action) { Finish(action); return; }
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
            bool onMark = _ink.HandleAt(_mouse) is not null;
            var corner = onMark ? null : Geometry.HitHandle(_mouse, s);
            cursor = _space && !onMark && s.Contains(_mouse) ? "move" : _ink.Cursor(_mouse);
            if (corner is not null || cursor.Length == 0)
                cursor = (corner ?? Geometry.HitHandleOrEdge(_mouse, s)) switch
                {
                    ResizeHandle.TopLeft or ResizeHandle.BottomRight => "nwse-resize", ResizeHandle.TopRight or ResizeHandle.BottomLeft => "nesw-resize",
                    ResizeHandle.Top or ResizeHandle.Bottom => "ns-resize", ResizeHandle.Left or ResizeHandle.Right => "ew-resize",
                    _ => cursor.Length > 0 ? cursor : s.Contains(_mouse) ? "move" : "crosshair",
                };
        }
        if (cursor != _cursor) { _cursor = cursor; Invalidate(); }
    }

    /// <summary>Uses a region that was not dragged: with one purpose the capture is finished, otherwise the tools appear.</summary>
    void TakeRegion(Rect region)
    {
        SetSelection(region);
        if (_session.Immediate is { } action) { Finish(action); return; }
        UpdateCursor();
        Refresh();
    }

    void Wheel(WheelEvent e)
    {
        if (_translation is not null) return;
        int direction = e.DeltaY < 0 ? 1 : -1;
        if (_selection is null && _drag is null) { StepLevel(direction); return; }
        if (_ink.StyledTool is not null) _ink.AdjustSize(direction);
    }

    void StepLevel(int direction)
    {
        (_level, _levelAt, _pull) = (Math.Clamp(_level + direction, 0, Math.Max(0, _candidates.Count - 1)), _mouse, SnapGlide.Level);
        Repaint();
    }

    /// <summary>Esc and right click undo one thing at a time and finally leave the capture.</summary>
    void StepBack()
    {
        if (_saveMenu || _moreMenu) (_saveMenu, _moreMenu) = (false, false);
        else if (_nextClick is not null) OnNextClick(null);
        else if (_caliper) _caliper = false;
        else if (_eyedropper) _eyedropper = false;
        else if (_panel != Panel.None) _panel = Panel.None;
        else if (_ink.StepBack()) { }
        else if (_drag is { } drag)
        {
            _drag = null;
            switch (drag)
            {
                case Drag.Press or Drag.Create: SetSelection(null); break;
                case Drag.Move m: MoveSelection(m.Initial); break;
                case Drag.Resize r: SetSelection(r.Initial); break;
            }
        }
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
    readonly StrayCopy _stray = new();

    void KeyUp(KeyEvent e)
    {
        if (e.PhysicalKey == PhysicalKey.Space) { _space = false; UpdateCursor(); }
        if (e.PhysicalKey is PhysicalKey.AltLeft or PhysicalKey.AltRight) { _alt = false; Repaint(); }
        // Shift is also part of other shortcuts and of drags, so only a tap of its own counts.
        if (e.PhysicalKey is PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight && _shiftAlone) { _shiftAlone = false; CycleColorFormat(); }
    }

    void KeyDown(KeyEvent e)
    {
        if (_stray.Ignores(e)) return;
        bool isShift = e.PhysicalKey is PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight;
        _shiftAlone = isShift && (_shiftAlone || !e.IsRepeat) && _ink.Editing is null && _drag is null;
        if (_ink.Editing is not null || TranslationKey(e)) return;
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control), shift = e.Modifiers.Has(KeyModifiers.Shift), alt = e.Modifiers.Has(KeyModifiers.Alt);
        if (isShift) return;
        if (e.PhysicalKey is PhysicalKey.AltLeft or PhysicalKey.AltRight) { _alt = true; Repaint(); return; }
        if (Config.HotKey(GlobalAction.Pin) is { } pin && pin.Key == e.PhysicalKey && pin.Modifiers == e.Modifiers) { Finish(CaptureAction.Pin); return; }
        if (_selection is not null && _ink.KeyDown(e)) return;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Escape: if (!e.IsRepeat) StepBack(); return;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter:
                if (e.IsRepeat) return;
                if (shift && _session.Immediate is null) TakeWindow(alt ? CaptureAction.Pin : CaptureAction.Copy);
                else Finish(_session.Immediate ?? (alt ? CaptureAction.CopyPath : CaptureAction.Copy));
                return;
            case PhysicalKey.Tab: CycleColorFormat(); return;
            case PhysicalKey.Space: _space = true; UpdateCursor(); return;
            case PhysicalKey.ArrowLeft: Nudge(-1, 0, ctrl, shift); return;
            case PhysicalKey.ArrowRight: Nudge(1, 0, ctrl, shift); return;
            case PhysicalKey.ArrowUp: Nudge(0, -1, ctrl, shift); return;
            case PhysicalKey.ArrowDown: Nudge(0, 1, ctrl, shift); return;
            case PhysicalKey.BracketLeft or PhysicalKey.Minus: StepLevel(-1); return;
            case PhysicalKey.BracketRight or PhysicalKey.Equal: StepLevel(1); return;
            // The settings can give this sign to another command.
            case PhysicalKey.Backquote when CanvasKeys.Find(Config.CanvasKeyOverrides, e.PhysicalKey) is null: if (!e.IsRepeat) Run(CanvasAction.ToggleMagnifier, false, false); return;
            case PhysicalKey.Slash: if (!e.IsRepeat) Run(CanvasAction.ToggleTips, false, false); return;
        }
        if (_session.Immediate is not null)
        {
            // The purpose is fixed, but looking, measuring and choosing the region work as always.
            if (!ctrl && !e.IsRepeat && CanvasKeys.Find(Config.CanvasKeyOverrides, e.PhysicalKey) is { } allowed && (allowed is CanvasAction.Cancel or CanvasAction.Caliper or CanvasAction.Copy or CanvasAction.CopyCoordinates or CanvasAction.RelativeCoordinates
                or CanvasAction.ToggleMagnifier or CanvasAction.ToggleTips or CanvasAction.ToggleAutoSnap or CanvasAction.Eraser or CanvasAction.SnapWindow)) Run(allowed, false, false);
            return;
        }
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
            case CanvasAction.Ocr: Finish(shift ? CaptureAction.Latex : Command(CaptureAction.Ocr, alt)); break;
            case CanvasAction.Translate: Finish(Command(CaptureAction.Translate, alt)); break;
            case CanvasAction.LongShot: Finish(CaptureAction.LongShot); break;
            case CanvasAction.Record: Finish(CaptureAction.Record); break;
            case CanvasAction.Cancel: _session.Cancel(); break;
            case CanvasAction.Rect or CanvasAction.Arrow or CanvasAction.Pen or CanvasAction.Text or CanvasAction.Step or CanvasAction.Mosaic: UseTool(AnnotationInteractor.ToolOf(action, shift)!.Value); break;
            case CanvasAction.Eraser when _selection is null && CaptureSession.LastRegionOn(_display) is { } last: TakeRegion(_display.ToLocal(last)); return;
            case CanvasAction.Eraser when _selection is not null: UseTool(ToolKind.Eraser); break;
            case CanvasAction.TextCapsule: _ink.ToggleTextBackground(); break;
            case CanvasAction.CornerRadius when alt: SetCorners(0); break;
            case CanvasAction.CornerRadius when _selection is not null: TogglePanel(Panel.Radius); break;
            case CanvasAction.RelativeCoordinates: _relative = !_relative; break;
            case CanvasAction.Watermark when alt: _watermark = WatermarkStyle.None; break;
            case CanvasAction.Watermark when _selection is not null: TogglePanel(Panel.Watermark); break;
            case CanvasAction.SnapWindow:
                if (alt) { TakeWindow(CaptureAction.Copy); return; }
                FitToWindow();
                if (_selection is { } fitted && _session.Immediate is not null) { TakeRegion(fitted); return; }
                break;
            case CanvasAction.Caliper: _caliper = !_caliper; break;
            case CanvasAction.Eyedropper: if (_selection is null) SetSelection(HoverRect); _eyedropper = !_eyedropper; break;
            case CanvasAction.CopyCoordinates when shift: _relative = !_relative; break;
            case CanvasAction.CopyCoordinates: CopyCoordinates(); return;
            case CanvasAction.ToggleMagnifier when _selection is not null: _magnifierForced = !_magnifierForced; break;
            case CanvasAction.ToggleMagnifier: bool magnify = !_magnifier; _session.ForEach(v => { v._magnifier = magnify; v.Refresh(); }); break;
            case CanvasAction.ToggleTips: bool tips = Config.ShowShortcutTips = !_tips; _session.ForEach(v => { v._tips = tips; v.Refresh(); }); App.SaveConfig(); break;
            case CanvasAction.ToggleAutoSnap:
                bool snap = !_autoSnap;
                _session.ForEach(v => { v._autoSnap = snap; v.UpdateSnap(); v.Refresh(); });
                Toast.Show(L.T(snap ? "Windows and elements are detected (this capture only)" : "Detection is off, drag over the region (this capture only)"), ToastKind.Info);
                break;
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
        else { MoveSelection(s.Offset(dx * step, dy * step)); Refresh(); return; }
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
            if (!_relative || (_selection ?? HoverRect) is not { } s) return (_display.Bounds.X + x, _display.Bounds.Y + y);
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
