using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Pictures;
using OpenMSnip.Services;

namespace OpenMSnip.Ocr;

/// <summary>A picture whose recognized text can be selected with the mouse, like text on a page.</summary>
public sealed class LiveTextView(Bitmap image) : Component
{
    enum Unit { Character, Word, Row }

    LiveText? _text;
    LivePosition _anchor, _head;
    (LivePosition From, LivePosition To) _origin;
    Unit _unit;
    bool _pressed, _dragging;
    Point _press;
    LiveLink? _hover;
    bool _overText;
    readonly Ref<Element> _surface = new(), _root = new();
    readonly ClickCounter _clicks = new();
    Rect _box;
    PicturePainter? _painter;

    /// <summary>The host draws the picture itself and lays this view exactly over it. Presses beside the text then reach the host.</summary>
    public bool Overlay { get; init; }

    public event Action? SelectionChanged;

    public void SetResult(OcrOutput output)
    {
        _text = new LiveText(output.Page, output.Codes);
        (_anchor, _head, _hover, _pressed, _dragging) = (default, default, null, false, false);
        Invalidate();
        Changed();
    }

    public bool HasSelection => _anchor != _head;
    public string SelectedText => _text?.Text(_anchor, _head) ?? "";
    public void ClearSelection() => Select(_head, _head);
    public void SelectAll() { if (_text is { } t) Select(t.Start, t.End); }

    /// <summary>Is there text, a link or a code at this place of the window?</summary>
    public bool HasContentAt(Point window) => _text is { } t && ToImage(window) is var p && (t.At(p, Margin) is not null || t.LinkAt(p, Margin) is not null);

    void Select(LivePosition anchor, LivePosition head)
    {
        if ((anchor, head) == (_anchor, _head)) return;
        (_anchor, _head) = (anchor, head);
        Changed();
    }

    void Changed() { (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint(); SelectionChanged?.Invoke(); }

    // ---- places ----

    float Zoom => MathF.Max(0.001f, _box.Width / image.Width);
    /// <summary>Four points on the screen around the text still count, in pixels of the picture.</summary>
    float Margin => 4 / Zoom;

    Rect Fit(Size space)
    {
        float s = MathF.Min(space.Width / image.Width, space.Height / image.Height);
        if (!Overlay) s = MathF.Min(1, s);
        return new Rect((space.Width - image.Width * s) / 2, (space.Height - image.Height * s) / 2, image.Width * s, image.Height * s);
    }

    Point ToImage(Point window)
    {
        if (_surface.Current is not { } surface) return new Point(-1e6f, -1e6f);
        var origin = surface.GetBoundingRect();
        return new Point((window.X - origin.X - _box.X) / Zoom, (window.Y - origin.Y - _box.Y) / Zoom);
    }

    // ---- mouse and keys ----

    (LivePosition From, LivePosition To) Around(LivePosition at) => _unit switch { Unit.Word => _text!.Word(at), Unit.Row => _text!.Row(at), _ => (at, at) };

    void Down(PointerEvent e)
    {
        if (_text is not { } text) return;
        var p = ToImage(e.Position);
        bool content = HasContentAt(e.Position);
        if (e.Button == PointerButtons.Right)
        {
            if (Overlay && !content && !HasSelection) return;
            e.StopPropagation();
            var menu = new PopupMenu();
            AddMenu(menu, e.Position);
            if (HostWindow is { } window) menu.Show(window);
            return;
        }
        if (e.Button != PointerButtons.Left) return;
        if (Overlay && !content) { ClearSelection(); return; }
        e.StopPropagation();
        _root.Current?.Focus();
        int clicks = _clicks.Press(e);
        if (text.LinkAt(p, Margin) is { } link && clicks == 1 && (link.Kind == LiveLinkKind.Code || e.Modifiers.Has(KeyModifiers.Control))) { Open(link); return; }
        if (!text.HasText) return;
        // The drag may start beside the text and takes the nearest character then.
        var at = text.At(p, Margin) ?? text.Nearest(p);
        (_pressed, _dragging, _press) = (true, false, e.Position);
        _surface.Current?.SetPointerCapture(e.PointerId);
        if (e.Modifiers.Has(KeyModifiers.Shift)) { (_unit, _origin) = (Unit.Character, (_anchor, _anchor)); Select(_anchor, at); return; }
        _unit = content ? (Unit)((clicks - 1) % 3) : Unit.Character;
        _origin = Around(at);
        Select(_origin.From, _origin.To);
    }

    void Move(PointerEvent e)
    {
        if (_text is not { } text) return;
        var p = ToImage(e.Position);
        if (_pressed)
        {
            // A click with an unsteady hand selects nothing.
            if (!_dragging && Geometry.Distance(e.Position, _press) < 2.5f) return;
            _dragging = true;
            var (from, to) = Around(text.At(p) ?? text.Nearest(p));
            if (from.CompareTo(_origin.From) < 0) Select(_origin.To, from); else Select(_origin.From, to.CompareTo(_origin.To) > 0 ? to : _origin.To);
            return;
        }
        Hover(text.LinkAt(p, Margin), text.At(p, Margin) is not null);
    }

    void Hover(LiveLink? link, bool overText)
    {
        if (link == _hover && overText == _overText) return;
        (_hover, _overText) = (link, overText);
        Invalidate();
        (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
    }

    void Up(PointerEvent e)
    {
        if (!_pressed) return;
        _surface.Current?.ReleasePointerCapture(e.PointerId);
        (_pressed, _dragging) = (false, false);
    }

    /// <summary>Opens a link; the content of a code without a link is copied.</summary>
    static void Open(LiveLink link)
    {
        if (link.Target is { } target) ImageActions.OpenLink(target); else ImageActions.CopyText(link.Text, L.T("Copied the content of the code"));
    }

    /// <summary>Adds the commands for the text at a place. A host puts them into its own menu.</summary>
    public void AddMenu(PopupMenu menu, Point window)
    {
        if (_text is not { } text) return;
        var link = text.LinkAt(ToImage(window), Margin);
        if (SelectedText is { Length: > 0 } selected)
            menu.Add(L.T("Copy") + "\tCtrl+C", () => ImageActions.CopyText(selected))
                .Add(L.T("Translate"), () => Translation.TranslateView.Show(selected))
                .Add(L.T("Search the web"), () => WebSearch.Open(selected))
                .Add(L.T("Pin to desktop"), () => App.Controller.Pins.PinText(selected)).Separator();
        if (link is not null)
        {
            if (link.Target is { } target) menu.Add(L.T("Open link"), () => ImageActions.OpenLink(target));
            menu.Add(link.Kind switch { LiveLinkKind.Code => L.T("Copy the content of the code"), LiveLinkKind.Mail => L.T("Copy mail address"), _ => L.T("Copy link") }, () => ImageActions.CopyText(link.Text)).Separator();
        }
        if (text.HasText) menu.Add(L.T("Select all") + "\tCtrl+A", SelectAll);
    }

    /// <summary>Ctrl+A, Ctrl+C and Esc for the selection. False when the key belongs to the host.</summary>
    public bool KeyDown(KeyEvent e)
    {
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control);
        switch (e.PhysicalKey)
        {
            case PhysicalKey.KeyA when ctrl && _text is { HasText: true }: SelectAll(); break;
            case PhysicalKey.KeyC when ctrl && HasSelection: ImageActions.CopyText(SelectedText); break;
            case PhysicalKey.Escape when HasSelection: ClearSelection(); break;
            default: return false;
        }
        e.PreventDefault();
        e.StopPropagation();
        return true;
    }

    // ---- drawing ----

    protected override string GlobalStyleSheet => """
        .live { position: absolute; left: 8px; top: 8px; right: 8px; bottom: 8px; outline: none; }
        .live.over { left: 0; top: 0; right: 0; bottom: 0; }
        .live-picture { position: absolute; left: 0; top: 0; width: 100%; height: 100%; cursor: default; }
        .live-picture.words { cursor: text; }
        .live-picture.code { cursor: pointer; }
        .live-tip { position: absolute; left: 0; bottom: 0; max-width: 100%; padding: 3px 8px; font-size: 12px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; color: #ffffff; background-color: #1b1f27e6; border-radius: 6px; pointer-events: none; }
        """;

    protected override Node Build()
    {
        var children = new NodeList { new DrawingSurface(Paint) { Ref = _surface, Class = ClassValue.Cx("live-picture", ("words", _overText), ("code", _hover?.Kind == LiveLinkKind.Code)) } };
        if (!Overlay && _hover is { } link)
            children.Add(new Text(link.Kind == LiveLinkKind.Code ? link.Text : L.T("{0} · Ctrl+click opens it", link.Text)) { Class = "live-tip" });
        return new Div
        {
            Ref = _root, TabIndex = 0, Class = ClassValue.Cx("live", ("over", Overlay)), Children = children,
            OnPointerDown = Down, OnPointerMove = Move, OnPointerUp = Up, OnPointerLeave = _ => Hover(null, false), OnKeyDown = e => KeyDown(e),
        };
    }

    void Paint(DrawingSurfacePaintContext c)
    {
        var dc = c.DrawingContext;
        _box = Fit(c.ContentBox.Size);
        var at = _box.Offset(c.ContentBox.X, c.ContentBox.Y);
        if (!Overlay) (_painter ??= new PicturePainter(image, () => (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint())).Paint(dc, at, c.ContentBox, c.Scale);
        if (_text is not { } text) return;
        float s = at.Width / image.Width;
        Rect Map(Rect r) => new(at.X + r.X * s, at.Y + r.Y * s, r.Width * s, r.Height * s);
        foreach (var box in text.Boxes(_anchor, _head)) dc.FillRoundRect(new RoundRect(Map(box).Inflate(1), 2), Theme.Accent.WithAlpha(0.38f));
        foreach (var link in text.Links)
        {
            var r = Map(link.Bounds);
            if (link.Kind == LiveLinkKind.Code) dc.StrokeRoundRect(new RoundRect(r.Inflate(3), 4), Color.Parse("#22c55e").WithAlpha(link == _hover ? 1 : 0.75f), new Stroke(link == _hover ? 3 : 2));
            else dc.DrawLine(new Point(r.X, r.Bottom + 0.5f), new Point(r.Right, r.Bottom + 0.5f), Theme.Accent.WithAlpha(link == _hover ? 1 : 0.6f), new Stroke(link == _hover ? 1.75f : 1.25f));
        }
    }
}
