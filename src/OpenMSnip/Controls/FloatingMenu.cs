using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Controls;

public closed record MenuEntry
{
    public sealed record Command(string Icon, string Text, Action Run, string Key = "") : MenuEntry;
    public sealed record Line : MenuEntry;
}

/// <summary>A menu in a window of its own that never takes the keyboard from the program below, unless it is asked to.</summary>
public sealed class FloatingMenu
{
    const float RowHeight = 30, LineHeight = 9, Edge = 6, Shadow = 10;

    readonly Window _window;
    readonly MenuView _view;
    /// <summary>The place on the screen in pixels.</summary>
    public PixelRect Bounds { get; }
    public bool IsOpen => !_window.IsClosed;

    /// <param name="anchor">What the menu belongs to. It opens below, or above when there is no room.</param>
    public FloatingMenu(IReadOnlyList<MenuEntry> entries, PixelRect anchor, Action<bool>? hovered = null, Action? closed = null)
    {
        var d = Displays.At(anchor.X, anchor.Y);
        float text = entries.OfType<MenuEntry.Command>().Max(c => TextRendering.Layout(c.Text + (c.Key.Length > 0 ? "    " + c.Key : ""), 12.5f, Color.Black).Width);
        float w = Math.Clamp(text + 62, 230, 420) + Shadow * 2, h = entries.Sum(e => e switch { MenuEntry.Command => RowHeight, MenuEntry.Line => LineHeight }) + Edge * 2 + Shadow * 2;
        int pw = (int)(w * d.Scale), ph = (int)(h * d.Scale), shadow = (int)(Shadow * d.Scale);
        int x = Math.Clamp(anchor.X - shadow, d.WorkArea.X, Math.Max(d.WorkArea.X, d.WorkArea.X + d.WorkArea.Width - pw)), y = anchor.Y + anchor.Height - shadow / 2;
        if (y + ph > d.WorkArea.Y + d.WorkArea.Height) y = anchor.Y - ph + shadow / 2;
        Bounds = new PixelRect(x, y, pw, ph);
        _view = new MenuView(entries, hovered, Close);
        _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Menu", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, Size = new Size(w, h), Position = new Point(x / d.Scale, y / d.Scale),
        }) { Content = _view };
        _window.Closed += _ => closed?.Invoke();
        _window.Show();
        _window.SetPhysicalBounds(Bounds);
    }

    public void Close() { if (IsOpen) _window.Close(); }

    /// <summary>Lets the arrow keys, Enter and Esc work in the menu.</summary>
    public void Focus() { _window.ForceForeground(); _view.Focus(); }

    sealed class MenuView(IReadOnlyList<MenuEntry> entries, Action<bool>? hovered, Action close) : Component
    {
        readonly Ref<Element> _root = new();
        readonly MenuEntry.Command[] _commands = [.. entries.OfType<MenuEntry.Command>()];
        int _current = -1;

        public void Focus() { _current = 0; Invalidate(); Ui.FocusWhenReady(_root); }

        protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + ".float { padding: 10px; } .menu-item.on { background-color: var(--tb-on); }";

        void Choose(MenuEntry.Command c) { close(); Ui.Guard("menu", c.Run); }

        void KeyDown(KeyEvent e)
        {
            switch (e.PhysicalKey)
            {
                case PhysicalKey.ArrowDown or PhysicalKey.Tab: _current = (_current + 1) % _commands.Length; break;
                case PhysicalKey.ArrowUp: _current = (_current + _commands.Length - 1) % _commands.Length; break;
                case PhysicalKey.Enter or PhysicalKey.NumpadEnter or PhysicalKey.Space when _current >= 0: Choose(_commands[_current]); break;
                case PhysicalKey.Escape: close(); break;
                default: return;
            }
            e.StopPropagation();
            Invalidate();
        }

        protected override Node Build() => new Div
        {
            Ref = _root, TabIndex = 0, Class = $"root float {AnnotationToolbar.Tone}", OnKeyDown = KeyDown, OnPointerEnter = _ => hovered?.Invoke(true), OnPointerLeave = _ => hovered?.Invoke(false),
            Children = [new Div { Class = "menu", Role = Role.Menu, Children = [.. entries.Select((entry, i) => entry switch
            {
                MenuEntry.Line => (Node)new Div { Key = i.ToString(), Class = "menu-line" },
                MenuEntry.Command c => new Div
                {
                    Key = i.ToString(), Class = ClassValue.Cx("menu-item", ("on", _current >= 0 && _commands[_current] == c)), Role = Role.MenuItem, AriaLabel = c.Text, OnClick = _ => Choose(c),
                    Children = [Icons.Get(c.Icon, 15), new Text(c.Text) { Class = "menu-text" }, new Text(c.Key) { Class = "menu-key" }],
                },
            })] }],
        };
    }
}
