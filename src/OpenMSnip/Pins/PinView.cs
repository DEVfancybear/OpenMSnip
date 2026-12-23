using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Pictures;
using OpenMSnip.Services;

namespace OpenMSnip.Pins;

/// <summary>The picture of a pin with its frame, mouse and keys. Drawing and cropping are in the other part.</summary>
sealed partial class PinView : Component
{
    /// <summary>What the pressed left button does. Pointer and picture are those of the beginning.</summary>
    closed record Drag(POINT Pointer, PixelRect Bounds)
    {
        public sealed record Move(POINT Pointer, PixelRect Bounds) : Drag(Pointer, Bounds);
        public sealed record Resize(POINT Pointer, PixelRect Bounds, float Zoom, ResizeHandle Handle) : Drag(Pointer, Bounds);
        public sealed record Out(POINT Pointer, PixelRect Bounds) : Drag(Pointer, Bounds);
    }

    readonly PinWindow _pin;
    readonly Ref<Element> _surface = new(), _root = new();
    ClickCounter _clicks = new();
    AnnotationRenderer? _renderer;
    PicturePainter? _painter;
    Drag? _drag;
    bool _hover;
    /// <summary>Where the middle button was pressed.</summary>
    POINT _middle;
    Point _menuAt;
    string _cursor = "default";
    string? _badge;
    int _badgeVersion;
    float? _corner;

    public PinView(PinWindow pin) => _pin = pin;

    /// <summary>The bar with the buttons waits until the pin is only looked at again.</summary>
    public bool IsBusy => Editing || Cropping || _drag is Drag.Resize or Drag.Out;

    public void Refresh() { Invalidate(); Repaint(); }
    void Repaint() => (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    public void ContentChanged() { _renderer?.Dispose(); (_renderer, _corner) = (null, null); ForgetText(); Refresh(); }
    /// <summary>The pin has moved or changed its size.</summary>
    public void Follow() { _panel?.Place(); _crop?.Refresh(); }
    public void Closed() { EndTools(); _renderer?.Dispose(); _painter?.Forget(); (_renderer, _painter) = (null, null); Housekeeping.WindowClosed(); }

    Rect ImageRect
    {
        get
        {
            var s = _pin.Content.LogicalSize;
            return new Rect(PinWindow.Margin, PinWindow.Margin, s.Width * _pin.Zoom, s.Height * _pin.Zoom);
        }
    }

    protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
        .pin { position: relative; width: 100%; height: 100%; outline: none; overflow: hidden; }
        .pin-surface { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
        .pin-text { position: absolute; }
        .pin-through { pointer-events: none; }
        """;

    protected override Node Build()
    {
        var children = new NodeList { new DrawingSurface(Paint) { Class = "pin-surface", Ref = _surface } };
        AddText(children);
        AddTools(children);
        return new Div
        {
            Class = "root pin " + AnnotationToolbar.Tone, Ref = _root, TabIndex = 0, Children = children, Style = $"cursor:{_cursor}",
            OnPointerDownCapture = DownFirst, OnPointerDown = Down, OnPointerMove = Move, OnPointerUp = Up, OnPointerCancel = _ => Stop(), OnWheel = Wheel, OnKeyDown = KeyDown,
            OnPointerLeave = _ => Hover(false),
        };
    }

    // ---- picture and frame ----

    void Paint(DrawingSurfacePaintContext context)
    {
        var dc = context.DrawingContext;
        var r = ImageRect;
        float alpha = (float)_pin.Opacity;
        PaintGlow(dc, r, alpha);
        var pixels = _ink is null ? _pin.Content.Image : _below;
        if (_painter?.Image != pixels) { _painter?.Forget(); _painter = new PicturePainter(pixels, Repaint); }
        // A pin that was moved to another display can be off by a part of a pixel, which must not blur it.
        if (MathF.Abs(r.Width * context.Scale - pixels.Width) < 1) dc.DrawImage(pixels, r, ImageSampling.Nearest, alpha);
        else _painter.Paint(dc, r, context.ContentBox, context.Scale, alpha);
        PaintLines(dc, r);
        PaintInk(dc, r);
        PaintBadge(dc, r);
    }

    /// <summary>
    /// The light around the pin lies outside of the picture, whose pixels stay as they are. It is blue while the pin is used or lets clicks through.
    /// </summary>
    void PaintGlow(DrawingContext dc, Rect r, float alpha)
    {
        float s = Math.Clamp(App.Config.PinGlow, 0, 100) / 100f;
        bool active = _hover || Editing || Cropping;
        if (!active && s < 0.01f) return;
        _corner ??= PinGeometry.CornerRadius(_pin.Content.Image) / _pin.Content.Image.Width;
        float radius = _corner.Value * r.Width;
        void Light(float blur, Color color) => dc.DrawBoxShadow(new RoundRect(r, MathF.Max(2, radius)), new BoxShadow(0, 0, blur, 0, color));
        void Line(float width, Color color) => dc.StrokeRoundRect(new RoundRect(r.Inflate(width / 2), radius > 0 ? radius + width / 2 : 0), color, new Stroke(width));
        var blue = Color.Parse("#247fff");
        if (active || _pin.ClickThrough)
        {
            float strength = active ? MathF.Max(0.35f, s) : s;
            Light(3.5f + 8.5f * strength, blue.WithAlpha((0.58f + 0.34f * strength) * (active ? 1 : 0.6f)));
            Line(active ? 1.5f : 1, Color.Parse("#52a8ff").WithAlpha(active ? 0.92f : 0.7f));
            return;
        }
        // Dark and light together can be seen on every background.
        Light(3 + 8.6f * s, Color.Black.WithAlpha((0.2f + 0.3f * s) * alpha));
        Light(2 + 6 * s, Color.White.WithAlpha((0.2f + 0.44f * s) * alpha));
        Line(1, Color.White.WithAlpha((0.32f + 0.36f * s) * alpha));
    }

    /// <summary>Tells the size, opacity or glow while it changes.</summary>
    void ShowBadge(string text, bool stay = false)
    {
        int version = ++_badgeVersion;
        _badge = text;
        Repaint();
        if (!stay) Ui.After(900, () => { if (version == _badgeVersion) { _badge = null; Repaint(); } });
    }

    string SizeText => $"{_pin.ImageBounds.Width} × {_pin.ImageBounds.Height} · {MathF.Max(1, MathF.Round(_pin.Zoom * 100))}%";

    void PaintBadge(DrawingContext dc, Rect r)
    {
        if (_badge is not { } badge || r.Width < 96 || r.Height < 44) return;
        var text = TextRendering.Layout(badge, 11.5f, Color.White, bold: true);
        var box = new Rect(r.Center.X - text.Width / 2 - 9, r.Bottom - 32, text.Width + 18, 22);
        dc.FillRoundRect(new RoundRect(box, 11), Color.Black.WithAlpha(0.72f));
        text.Paint(dc, new Point(box.X + 9, box.Center.Y - text.Height / 2));
    }

    // ---- mouse ----

    void Hover(bool on)
    {
        if (on) _pin.Manager.Bar.Enter(_pin); else _pin.Manager.Bar.Leave();
        if (on == _hover) return;
        bool text = TextVisible;
        _hover = on;
        if (on) LookForTextSoon();
        Refresh();
        // The text layer may have had the keyboard focus, and the keys of the pin must go on working.
        if (text && !TextVisible) _root.Current?.Focus();
    }

    void SetCursor(string cursor) { if (cursor != _cursor) { _cursor = cursor; Invalidate(); } }

    /// <summary>The border, the menu and the keys for moving and dragging out come before the text of the picture.</summary>
    void DownFirst(PointerEvent e)
    {
        _root.Current?.Focus();
        _pin.Manager.Bar.Raise(_pin);
        _panel?.Raise();
        if (Editing || Cropping) return;
        var pointer = Win32.CursorPosition;
        if (e.Button == PointerButtons.Right)
        {
            e.StopPropagation();
            _menuAt = e.Position;
            _pin.ShowMenu();
        }
        else if (e.Button == PointerButtons.Left && PinGeometry.HitBorder(e.Position, ImageRect) is { } handle)
        {
            e.StopPropagation();
            Begin(e, new Drag.Resize(pointer, _pin.ImageBounds, _pin.Zoom, handle));
            _pin.Manager.Bar.Hide(_pin);
            ShowBadge(SizeText, stay: true);
        }
        else if (e.Button == PointerButtons.Left && (e.Modifiers.Has(KeyModifiers.Control) || e.Modifiers.Has(KeyModifiers.Alt)))
        {
            e.StopPropagation();
            Begin(e, e.Modifiers.Has(KeyModifiers.Control) ? new Drag.Out(pointer, _pin.ImageBounds) : new Drag.Move(pointer, _pin.ImageBounds));
        }
    }

    void Begin(PointerEvent e, Drag drag)
    {
        _drag = drag;
        _root.Current?.SetPointerCapture(e.PointerId);
    }

    void Down(PointerEvent e)
    {
        if (Cropping) return;
        var pointer = Win32.CursorPosition;
        if (e.Button == PointerButtons.Middle) _middle = pointer;
        if (e.Button != PointerButtons.Left) return;
        int clicks = _clicks.Press(e);
        if (InkDown(e, clicks)) { _root.Current?.SetPointerCapture(e.PointerId); return; }
        if (!Editing && clicks >= 2) { _pin.Close(); return; }
        Begin(e, new Drag.Move(pointer, _pin.ImageBounds));
    }

    void Move(PointerEvent e)
    {
        if (_drag is { } drag)
        {
            var now = Win32.CursorPosition;
            int dx = now.X - drag.Pointer.X, dy = now.Y - drag.Pointer.Y;
            switch (drag)
            {
                case Drag.Move: _pin.DragTo(drag.Bounds.X + dx, drag.Bounds.Y + dy, snap: !e.Modifiers.Has(KeyModifiers.Alt)); break;
                case Drag.Resize resize: _pin.ResizeFrom(resize.Bounds, resize.Zoom, resize.Handle, dx, dy); ShowBadge(SizeText, stay: true); break;
                case Drag.Out when Math.Abs(dx) + Math.Abs(dy) >= 5:
                    Stop();
                    _root.Current?.ReleasePointerCapture(e.PointerId);
                    Ui.Run("pin", DragOut);
                    break;
            }
            return;
        }
        InkMove(e);
        bool inside = ImageRect.Inflate(4).Contains(e.Position);
        if (!Editing && !Cropping) SetCursor(PinGeometry.HitBorder(e.Position, ImageRect) switch
        {
            ResizeHandle.TopLeft or ResizeHandle.BottomRight => "nwse-resize", ResizeHandle.TopRight or ResizeHandle.BottomLeft => "nesw-resize",
            ResizeHandle.Left or ResizeHandle.Right => "ew-resize", ResizeHandle.Top or ResizeHandle.Bottom => "ns-resize", _ => "default",
        });
        // The wide margin around the picture belongs to the glow and is not the pin.
        Hover(inside);
    }

    void Up(PointerEvent e)
    {
        _root.Current?.ReleasePointerCapture(e.PointerId);
        if (e.Button == PointerButtons.Middle && !Editing && !Cropping)
        {
            var now = Win32.CursorPosition;
            if (Math.Abs(now.X - _middle.X) < 6 && Math.Abs(now.Y - _middle.Y) < 6) _pin.Close();
            return;
        }
        InkUp();
        Stop();
    }

    void Stop()
    {
        if (_drag is not { } drag) return;
        _drag = null;
        // The pin moves with the pointer, so the next press is at the same place of the window. It must not count as a double click, which closes.
        if (_pin.ImageBounds != drag.Bounds) _clicks = new();
        if (drag is Drag.Resize) { ShowBadge(SizeText); if (_hover) Hover(true); }
    }

    /// <summary>With Ctrl the picture itself is dragged as a file, into a chat, a mail or a folder.</summary>
    async Task DragOut()
    {
        if (_root.Current is not { } source) return;
        _pin.Manager.Bar.Hide(_pin);
        var path = await PinFiles.WriteAsync(_pin.Content);
        if (await Application.Current!.Platform.Files.TryGetFileFromPathAsync(path) is { } file) await source.StartDragAsync(new DataTransfer { Files = [file] });
    }

    void Wheel(WheelEvent e)
    {
        int direction = e.DeltaY < 0 ? 1 : -1;
        if (Cropping) return;
        if (_ink is { } ink) { ink.AdjustSize(direction); return; }
        if (e.Modifiers.Has(KeyModifiers.Alt))
        {
            _pin.Manager.SetGlow(App.Config.PinGlow + direction * 8);
            ShowBadge(L.T("Glow {0}%", App.Config.PinGlow));
        }
        else if (e.Modifiers.Has(KeyModifiers.Control))
        {
            _pin.SetOpacity(_pin.Opacity + direction * 0.08);
            ShowBadge(L.T("Opacity {0}%", (int)Math.Round(_pin.Opacity * 100)));
        }
        else
        {
            _pin.SetZoom(_pin.Zoom * (direction > 0 ? 1.1f : 1 / 1.1f), Win32.CursorPosition);
            ShowBadge(SizeText);
        }
    }

    // ---- keyboard ----

    void KeyDown(KeyEvent e)
    {
        if (ToolsKeyDown(e) || _text?.KeyDown(e) == true) return;
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control), alt = e.Modifiers.Has(KeyModifiers.Alt), shift = e.Modifiers.Has(KeyModifiers.Shift);
        int step = shift ? 10 : 1;
        var at = _pin.ImageBounds;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.KeyC when ctrl: _pin.Copy(); break;
            case PhysicalKey.KeyS when ctrl && !e.IsRepeat: _pin.Save(choose: shift); break;
            case PhysicalKey.Escape when !e.IsRepeat: _pin.Close(); break;
            case PhysicalKey.ArrowLeft: _pin.MoveTo(at.X - step, at.Y); break;
            case PhysicalKey.ArrowRight: _pin.MoveTo(at.X + step, at.Y); break;
            case PhysicalKey.ArrowUp: _pin.MoveTo(at.X, at.Y - step); break;
            case PhysicalKey.ArrowDown: _pin.MoveTo(at.X, at.Y + step); break;
            case PhysicalKey.Equal or PhysicalKey.NumpadAdd: _pin.SetZoom(_pin.Zoom * 1.1f); ShowBadge(SizeText); break;
            case PhysicalKey.Minus or PhysicalKey.NumpadSubtract: _pin.SetZoom(_pin.Zoom / 1.1f); ShowBadge(SizeText); break;
            case var key when !ctrl && !alt && !e.IsRepeat: Command(key); break;
        }
    }

    void Command(PhysicalKey key)
    {
        switch (key)
        {
            case PhysicalKey.KeyE or PhysicalKey.Space: BeginEdit(); break;
            case PhysicalKey.KeyC: BeginCrop(); break;
            case PhysicalKey.KeyT: _pin.Recognize(); break;
            case PhysicalKey.KeyY: _pin.Translate(); break;
            case PhysicalKey.KeyP: _pin.SetClickThrough(true); break;
            case PhysicalKey.KeyR: _pin.Rotate(); break;
            case PhysicalKey.KeyH or PhysicalKey.KeyF: _pin.Flip(); break;
            case PhysicalKey.Tab: _pin.ToggleOriginal(); break;
            case PhysicalKey.Digit0 or PhysicalKey.Digit1 or PhysicalKey.Numpad0: _pin.ResetView(); break;
        }
    }
}
