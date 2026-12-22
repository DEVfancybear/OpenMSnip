using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Recording;

/// <summary>
/// Shows the countdown, mouse clicks and pressed shortcuts inside the recorded region. It is part of the picture.
/// Plain typing is never shown, so that passwords and messages do not end up in a recording.
/// </summary>
public sealed class InteractionHud : IDisposable
{
    readonly record struct Click(float X, float Y, int Button, long Time);

    static readonly Color s_leftClick = Color.Parse("#3b82f6"), s_rightClick = Color.Parse("#f59e0b"), s_keysBack = Color.Parse("#15181ee0"), s_countBack = Color.Parse("#15181ed0"), s_record = Color.Parse("#ef4444");

    readonly Display _display;
    readonly PixelRect _region;
    readonly Window _window;
    readonly Ref<Element> _surface = new();
    readonly List<Click> _clicks = [];
    InputHook? _hook;
    string _keys = "", _countdown = "", _badge = "";
    float _left;
    long _keysAt;
    bool _animating, _closed;

    public InteractionHud(Display display, PixelRect region)
    {
        (_display, _region) = (display, region);
        _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Recording", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, InputRegion = WindowInputRegion.Empty, CornerPreference = WindowCornerPreference.None,
            Size = new Size(region.Width / display.Scale, region.Height / display.Scale), Position = new Point(region.X / display.Scale, region.Y / display.Scale),
        }) { Content = new DrawingSurface(Paint) { Ref = _surface, Style = "position:absolute;left:0;top:0;right:0;bottom:0" } };
        _window.Show();
        _window.SetPhysicalBounds(region);
        // The recorded program stays usable. The window itself is recorded on purpose.
        _window.SetClickThrough();
    }

    /// <summary>A number in a ring that empties, with the format below. No text removes it.</summary>
    public void Countdown(string text, float left = 1, string badge = "") { (_countdown, _left, _badge) = (text, left, badge); Repaint(); }

    /// <summary>Turns the display of clicks and shortcuts on or off, also while recording.</summary>
    public void Watch(bool on)
    {
        if (on) { _hook ??= Hook(); return; }
        _hook?.Dispose();
        _hook = null;
        _clicks.Clear();
        _keys = "";
        Repaint();
    }

    InputHook Hook()
    {
        var pressed = new HashSet<int>();
        return new(m => { if (m.Kind == MouseKind.Down) Ui.Post(() => Add(m.X, m.Y, m.Button)); }, (vk, down) =>
        {
            // Runs on the hook thread; only shortcuts leave it.
            if (!down) { pressed.Remove(vk); return; }
            if (!pressed.Add(vk) || Describe(vk, Held) is not { } text) return;
            Ui.Post(() => { (_keys, _keysAt) = (text, Environment.TickCount64); Animate(); });
        });
    }

    static bool Held(int vk) => Win32.GetAsyncKeyState(vk) < 0;

    /// <summary>Text for a shortcut or a special key, null for modifiers alone and for ordinary typing.</summary>
    public static string? Describe(int vk, Func<int, bool> held)
    {
        string? name = vk switch
        {
            0x08 => "Backspace", 0x09 => "Tab", 0x0D => "Enter", 0x1B => "Esc", 0x20 => "Space", 0x21 => "Page Up", 0x22 => "Page Down", 0x23 => "End", 0x24 => "Home",
            0x25 => "←", 0x26 => "↑", 0x27 => "→", 0x28 => "↓", 0x2C => "Print Screen", 0x2D => "Insert", 0x2E => "Delete", >= 0x70 and <= 0x7B => "F" + (vk - 0x6F),
            >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)vk).ToString(), 0xBB => "+", 0xBC => ",", 0xBD => "-", 0xBE => ".", 0xBF => "/", _ => null,
        };
        if (name is null) return null;
        bool ctrl = held(0x11), alt = held(0x12), win = held(0x5B) || held(0x5C), shift = held(0x10);
        // AltGr reports Ctrl+Alt and types a character.
        bool typing = vk is 0x08 or 0x20 or (>= 0x30 and <= 0x5A) or >= 0xBB, altGr = held(0xA5);
        if (typing && (!(ctrl || alt || win) || altGr)) return null;
        return string.Join(" + ", new[] { ctrl ? "Ctrl" : null, alt ? "Alt" : null, win ? "Win" : null, shift ? "Shift" : null, name }.OfType<string>());
    }

    void Add(int x, int y, int button)
    {
        if (_closed || x < _region.X || y < _region.Y || x >= _region.X + _region.Width || y >= _region.Y + _region.Height) return;
        _clicks.Add(new Click((x - _region.X) / _display.Scale, (y - _region.Y) / _display.Scale, button, Environment.TickCount64));
        Animate();
    }

    async void Animate()
    {
        if (_animating) return;
        _animating = true;
        for (int step = 0; !_closed; step++)
        {
            long now = Environment.TickCount64;
            _clicks.RemoveAll(c => now - c.Time > 450);
            if (now - _keysAt > 1600) _keys = "";
            // A click may bring a window to the front that also stays on top.
            if (step % 5 == 1) _window.BringToTop();
            Repaint();
            if (_clicks.Count == 0 && _keys.Length == 0) break;
            await Task.Delay(16);
        }
        _animating = false;
    }

    void Repaint() => (_surface.Current as DrawingSurfaceElement)?.InvalidatePaint();

    void Paint(DrawingSurfacePaintContext c)
    {
        var dc = c.DrawingContext;
        var box = c.ContentBox;
        foreach (var click in _clicks)
        {
            float t = Math.Clamp((Environment.TickCount64 - click.Time) / 450f, 0, 1), r = 8 + 20 * (1 - (1 - t) * (1 - t));
            var tone = click.Button == 1 ? s_rightClick : s_leftClick;
            var center = new Point(box.X + click.X, box.Y + click.Y);
            dc.FillCircle(center, r, new Color(tone.R, tone.G, tone.B, 0.25f * (1 - t)));
            dc.StrokeRoundRect(new RoundRect(new Rect(center.X - r, center.Y - r, r * 2, r * 2), r), new Color(tone.R, tone.G, tone.B, 0.9f * (1 - t)), new Stroke(2.5f));
        }
        if (_keys.Length > 0)
        {
            var text = TextRendering.Layout(_keys, 18, Color.White, bold: true);
            float w = text.Width + 32, h = 40;
            var at = new Rect(box.X + (box.Width - w) / 2, box.Bottom - h - 24, w, h);
            dc.FillRoundRect(new RoundRect(at, 10), s_keysBack);
            text.Paint(dc, new Point(at.X + 16, at.Y + (h - text.Height) / 2));
        }
        if (_countdown.Length > 0)
        {
            // Small regions get a small countdown.
            float r = MathF.Min(62, MathF.Min(box.Width, box.Height) * 0.36f), below = _badge.Length > 0 && box.Height > r * 2 + 90 ? 18 : 0;
            var text = TextRendering.Layout(_countdown, r, Color.White, bold: true);
            var center = new Point(box.X + box.Width / 2, box.Y + box.Height / 2 - below);
            dc.FillCircle(center, r, s_countBack);
            text.Paint(dc, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
            dc.StrokePath(VectorPath.FromEllipse(new Rect(center.X - r + 4, center.Y - r + 4, r * 2 - 8, r * 2 - 8)), Color.White.WithAlpha(0.18f), new Stroke(4));
            if (_left > 0) dc.StrokePath(Arc(center, r - 4, _left), s_record, new Stroke(4, StrokeCap.Round));
            if (below == 0) return;
            var badge = TextRendering.Layout(_badge, 14, Color.White, bold: true);
            var pill = new Rect(center.X - badge.Width / 2 - 12, center.Y + r + 12, badge.Width + 24, 26);
            dc.FillRoundRect(new RoundRect(pill, 13), s_record);
            badge.Paint(dc, new Point(pill.X + 12, pill.Y + (26 - badge.Height) / 2));
        }
    }

    /// <summary>Part of a circle, clockwise from the top.</summary>
    static VectorPath Arc(Point center, float radius, float part)
    {
        const int steps = 60;
        Point At(float share) => new(center.X + radius * MathF.Sin(share * MathF.Tau), center.Y - radius * MathF.Cos(share * MathF.Tau));
        var path = new PathBuilder().MoveTo(At(0));
        for (int i = 1; i <= steps; i++) path.LineTo(At(part * i / steps));
        return path.ToPath();
    }

    public void Dispose()
    {
        _closed = true;
        _hook?.Dispose();
        _window.Close();
    }
}
