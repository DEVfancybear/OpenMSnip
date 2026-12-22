using System.Text;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Ocr;

/// <summary>A picture whose recognized words can be selected with the mouse, like text on a page.</summary>
public sealed class LiveTextView(Bitmap image) : Component
{
    List<(OcrWord Word, int Line)> _words = [];
    List<QrCode> _codes = [];
    int _anchor = -1, _head = -1, _hover = -1;
    bool _dragging;
    readonly Ref<Element> _surface = new();
    readonly ClickCounter _clicks = new();
    Rect _box;

    public event Action<string>? CodeClicked;

    public void SetResult(OcrOutput output)
    {
        _words = [.. OcrText.Rows(output.Page.Lines).SelectMany((row, i) => row.SelectMany(l => l.Words).Select(w => (w, i)))];
        _codes = output.Codes;
        _anchor = _head = _hover = -1;
        Repaint();
    }

    public string SelectedText
    {
        get
        {
            if (_anchor < 0 || _head < 0) return "";
            var sb = new StringBuilder();
            foreach (var row in _words[Math.Min(_anchor, _head)..(Math.Max(_anchor, _head) + 1)].GroupBy(w => w.Line)) sb.Append(sb.Length > 0 ? "\n" : "").Append(OcrText.Join(row.Select(w => w.Word.Text)));
            return sb.ToString();
        }
    }

    void Repaint() => (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();

    Rect Fit(Size space)
    {
        float s = MathF.Min(1, MathF.Min(space.Width / image.Width, space.Height / image.Height));
        return new Rect((space.Width - image.Width * s) / 2, (space.Height - image.Height * s) / 2, image.Width * s, image.Height * s);
    }

    Point ToImage(Point window)
    {
        var origin = _surface.Current!.GetBoundingRect();
        float s = MathF.Max(0.001f, _box.Width / image.Width);
        return new Point((window.X - origin.X - _box.X) / s, (window.Y - origin.Y - _box.Y) / s);
    }

    int Nearest(Point p, bool exact)
    {
        for (int i = 0; i < _words.Count; i++) if (_words[i].Word.Bounds.Inflate(3).Contains(p)) return i;
        if (exact || _words.Count == 0) return -1;
        return Enumerable.Range(0, _words.Count).MinBy(i =>
        {
            var b = _words[i].Word.Bounds;
            float dx = MathF.Max(0, MathF.Max(b.X - p.X, p.X - b.Right)), dy = MathF.Max(0, MathF.Max(b.Y - p.Y, p.Y - b.Bottom));
            return dx + dy * 6;
        });
    }

    protected override Node Build() => new Div
    {
        Style = "position:absolute;left:8px;top:8px;right:8px;bottom:8px;outline:none", TabIndex = 0, Children = [new DrawingSurface(Paint) { Ref = _surface, Style = $"position:absolute;left:0;top:0;width:100%;height:100%;cursor:{(_hover >= 0 ? "text" : "default")}" }],
        OnPointerDown = e =>
        {
            if (e.Button != PointerButtons.Left) return;
            var p = ToImage(e.Position);
            if (_codes.FirstOrDefault(c => c.Bounds.Contains(p)) is { } code) { CodeClicked?.Invoke(code.Text); return; }
            _anchor = _head = Nearest(p, exact: true);
            _dragging = _anchor >= 0;
            if (_clicks.Press(e) >= 2 && _anchor >= 0) { int line = _words[_anchor].Line; (_anchor, _head, _dragging) = (_words.FindIndex(w => w.Line == line), _words.FindLastIndex(w => w.Line == line), false); }
            if (_dragging) _surface.Current?.SetPointerCapture(e.PointerId);
            Repaint();
        },
        OnPointerMove = e =>
        {
            var p = ToImage(e.Position);
            if (_dragging) { int head = Nearest(p, exact: false); if (head != _head) { _head = head; Repaint(); } return; }
            int hover = Nearest(p, exact: true);
            if (hover >= 0 != _hover >= 0) { _hover = hover; Invalidate(); }
        },
        OnPointerUp = e => { if (_dragging) _surface.Current?.ReleasePointerCapture(e.PointerId); _dragging = false; },
        OnKeyDown = e =>
        {
            if (!e.Modifiers.Has(KeyModifiers.Control)) return;
            if (e.PhysicalKey == PhysicalKey.KeyA) { if (_words.Count > 0) (_anchor, _head) = (0, _words.Count - 1); Repaint(); e.PreventDefault(); }
            else if (e.PhysicalKey == PhysicalKey.KeyC && SelectedText is { Length: > 0 } text) { ImageActions.CopyText(text); e.PreventDefault(); e.StopPropagation(); }
        },
    };

    void Paint(DrawingSurfacePaintContext c)
    {
        var dc = c.DrawingContext;
        _box = Fit(c.ContentBox.Size);
        var at = _box.Offset(c.ContentBox.X, c.ContentBox.Y);
        dc.DrawImage(image, at, ImageSampling.Linear);
        float s = at.Width / image.Width;
        Rect Map(Rect r) => new(at.X + r.X * s, at.Y + r.Y * s, r.Width * s, r.Height * s);
        if (_anchor >= 0 && _head >= 0)
            foreach (var row in _words[Math.Min(_anchor, _head)..(Math.Max(_anchor, _head) + 1)].GroupBy(w => w.Line))
                dc.FillRect(Map(row.Select(w => w.Word.Bounds).Aggregate(OcrText.Union).Inflate(2)), Theme.Accent.WithAlpha(0.38f));
        foreach (var code in _codes) dc.StrokeRect(Map(code.Bounds).Inflate(3), Color.Parse("#22c55e"), new Stroke(2));
    }
}
