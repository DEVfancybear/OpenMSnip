using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Controls;

public closed record MenuEntry
{
    /// <param name="Icon">Empty when the entry has none.</param>
    public sealed record Command(string Icon, string Text, Action Run, string Key = "", bool Checked = false, bool Enabled = true) : MenuEntry;
    public sealed record Submenu(string Icon, string Text, IReadOnlyList<MenuEntry> Entries) : MenuEntry;
    public sealed record Line : MenuEntry;
}

/// <summary>Where a menu opens: next to a bar with a gap, right at the pointer, or beside the entry of the menu that it belongs to.</summary>
public enum MenuPlace { Bar, Pointer, Beside }

/// <summary>A menu in a window of its own that never takes the keyboard from the program below, unless it is asked to.</summary>
public sealed class FloatingMenu
{
    const float RowHeight = 30, TightRow = 24, LineHeight = 9, Edge = 6, Shadow = 10;

    readonly Window _window;
    readonly MenuView _view;
    readonly FloatingMenu? _parent;
    /// <summary>The rows move together before a menu that is higher than the display begins to scroll.</summary>
    readonly bool _tight;
    float Row => _tight ? TightRow : RowHeight;
    /// <summary>The place on the screen in pixels, with the room for the shadow.</summary>
    public PixelRect Bounds { get; }
    public bool IsOpen => !_window.IsClosed;
    public bool IsActive => IsOpen && _window.IsActive;
    /// <summary>False in tests, whose windows are only in memory.</summary>
    internal bool IsReal => _window.Hwnd() != 0;

    /// <param name="anchor">What the menu belongs to. It opens below, or above when there is no room.</param>
    public FloatingMenu(IReadOnlyList<MenuEntry> entries, PixelRect anchor, Action<bool>? hovered = null, Action? closed = null, MenuPlace place = MenuPlace.Bar) : this(entries, anchor, hovered, closed, place, null) { }

    FloatingMenu(IReadOnlyList<MenuEntry> entries, PixelRect anchor, Action<bool>? hovered, Action? closed, MenuPlace place, FloatingMenu? parent)
    {
        _parent = parent;
        var d = Displays.At(anchor.X, anchor.Y);
        _tight = Height(entries, RowHeight) > d.WorkArea.Height / d.Scale;
        var size = Measure(entries, place, d, Row);
        Bounds = Place(anchor, place, new PixelSize((int)MathF.Ceiling(size.Width * d.Scale), (int)MathF.Ceiling(size.Height * d.Scale)), (int)(Shadow * d.Scale), d);
        _view = new MenuView(this, entries, hovered);
        _window = new Window(new WindowOptions
        {
            Title = parent is null ? "OpenMSnip Menu" : "OpenMSnip Submenu", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, CornerPreference = WindowCornerPreference.None, Size = size, Position = new Point(Bounds.X / d.Scale, Bounds.Y / d.Scale),
        }) { Content = _view };
        _window.Closed += _ => { _view.CloseChild(); closed?.Invoke(); };
        _window.Show();
        _window.SetPhysicalBounds(Bounds);
    }

    static float Height(IReadOnlyList<MenuEntry> entries, float row) => entries.Sum(e => e switch { MenuEntry.Command or MenuEntry.Submenu => row, MenuEntry.Line => LineHeight }) + (Edge + Shadow) * 2;

    static Size Measure(IReadOnlyList<MenuEntry> entries, MenuPlace place, Display d, float row)
    {
        static float Width(string text, float size) => text.Length == 0 ? 0 : TextRendering.Layout(text, size, Color.Black).Width;
        float text = entries.Max(e => e switch { MenuEntry.Command c => Width(c.Text, 12.5f) + (c.Key.Length > 0 ? Width(c.Key, 11) + 28 : 0), MenuEntry.Submenu s => Width(s.Text, 12.5f) + 28, MenuEntry.Line => 0 });
        float frame = (HasIcons(entries) ? 24 : 0) + 18 + Edge * 2 + 6;
        return new Size(MathF.Ceiling(Math.Clamp(text + frame, place == MenuPlace.Bar ? 200 : 150, 460)) + Shadow * 2, MathF.Min(Height(entries, row), d.WorkArea.Height / d.Scale));
    }

    static bool HasIcons(IReadOnlyList<MenuEntry> entries) => entries.Any(e => e switch { MenuEntry.Command c => c.Checked || c.Icon.Length > 0, MenuEntry.Submenu s => s.Icon.Length > 0, MenuEntry.Line => false });

    internal static PixelRect Place(PixelRect anchor, MenuPlace place, PixelSize size, int shadow, Display d)
    {
        var area = d.WorkArea;
        int edge = (int)(Edge * d.Scale), gap = place == MenuPlace.Bar ? shadow / 2 : 0;
        int x = anchor.X - shadow, y = anchor.Bottom + gap - shadow;
        if (place == MenuPlace.Beside)
        {
            (x, y) = (anchor.Right - shadow + edge / 2, anchor.Y - shadow - edge);
            if (x + size.Width - shadow > area.Right) x = anchor.X - size.Width + shadow - edge / 2;
        }
        else
        {
            if (place == MenuPlace.Pointer && x + size.Width - shadow > area.Right) x = anchor.X - size.Width + shadow;
            if (y + size.Height - shadow > area.Bottom && anchor.Y - gap - size.Height + shadow * 2 >= area.Y) y = anchor.Y - gap - size.Height + shadow;
        }
        // Only the shadow may reach over the edge of the display.
        return new PixelRect(Within(x, size.Width, area.X, area.Right), Within(y, size.Height, area.Y, area.Bottom), size.Width, size.Height);

        int Within(int at, int length, int from, int to) => Math.Max(from - shadow, Math.Min(at, to - length + shadow));
    }

    /// <summary>
    /// Is called before an active menu closes, with true when an entry was chosen. Afterwards Windows would already have given the
    /// keyboard to any other window.
    /// </summary>
    internal Action<bool>? GiveBack { get; set; }
    bool _closing;

    public void Close() => Close(chosen: false);

    void Close(bool chosen)
    {
        if (!IsOpen || _closing) return;
        _closing = true;
        if (IsActive) GiveBack?.Invoke(chosen);
        _window.Close();
    }

    /// <summary>Lets the arrow keys, Enter and Esc work in the menu.</summary>
    /// <param name="first">Marks the first entry. Without it, that waits for the first key.</param>
    public void Focus(bool first = true) { _window.ForceForeground(); _view.Focus(first); }

    /// <summary>Calls back when the person goes on in another window.</summary>
    internal void WhenLeft(Action left) => _window.Deactivated += _ => { if (IsOpen && !_closing) left(); };

    internal void HideFromCaptures() => _view.Hidden = _window.ExcludeFromCapture();

    /// <summary>The menu or one of its submenus is at this place of the screen.</summary>
    internal bool Covers(int x, int y) => IsOpen && (WindowFinder.Contains(Bounds, x, y) || _view.Child?.Covers(x, y) == true);

    FloatingMenu Root => _parent?.Root ?? this;

    sealed class MenuView(FloatingMenu menu, IReadOnlyList<MenuEntry> entries, Action<bool>? hovered) : Component
    {
        const int Patience = 180;
        readonly Ref<Element> _root = new();
        readonly ScrollController _scroll = new();
        /// <summary>The entries that can be chosen, without the lines.</summary>
        readonly MenuEntry[] _rows = [.. entries.Where(e => e is not MenuEntry.Line)];
        readonly bool _icons = HasIcons(entries);
        int _current = -1, _childRow = -1, _version;

        public FloatingMenu? Child { get; private set; }
        /// <summary>The menu is no part of captures, and neither are its submenus.</summary>
        public bool Hidden { get; set; }

        public void Focus(bool first)
        {
            if (first) _current = Next(-1, 1);
            Invalidate();
            // At once if possible: a key that comes between the opening and the focus would be lost.
            if (_root.Current is not { IsAttached: true } root || !root.Focus()) Ui.FocusWhenReady(_root);
        }

        protected override string GlobalStyleSheet => Theme.Css + AnnotationToolbar.StyleSheet + """
            .float { padding: 10px; }
            .float .menu { width: 100%; height: 100%; min-width: 0; max-width: none; overflow-x: hidden; overflow-y: auto; }
            .float .menu-item { flex-shrink: 0; }
            .float.tight .menu-item { height: 24px; }
            .float .menu-item:hover { background-color: transparent; }
            .float .menu-item.on { color: var(--tb-ink); background-color: var(--tb-on); }
            .float .menu-item.off { color: var(--tb-off); cursor: default; }
            .float .menu-line { flex-shrink: 0; }
            .menu-icon { width: 15px; height: 15px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; color: var(--tb-soft); }
            .menu-item.on .menu-icon, .menu-icon.checked { color: var(--tb-accent); }
            .menu-item.off .menu-icon { color: var(--tb-off); }
            """;

        static bool IsEnabled(MenuEntry entry) => entry is MenuEntry.Command { Enabled: true } or MenuEntry.Submenu;

        /// <summary>The next entry that can be chosen, in a circle. -1 stands before the first and behind the last one.</summary>
        int Next(int from, int by)
        {
            int at = from < 0 && by < 0 ? 0 : from;
            for (int i = 0; i < _rows.Length; i++)
            {
                at = (at + by + _rows.Length) % _rows.Length;
                if (IsEnabled(_rows[at])) return at;
            }
            return -1;
        }

        void Choose(int row, bool byKey)
        {
            switch (_rows[row])
            {
                case MenuEntry.Command { Enabled: true } c: menu.Root.Close(chosen: true); Ui.Guard("menu", c.Run); break;
                case MenuEntry.Submenu: OpenChild(row, byKey); break;
                case MenuEntry.Command or MenuEntry.Line: break;
            }
        }

        // ---- submenus ----

        /// <summary>From the top of the menu to the top of a row.</summary>
        float Top(int row)
        {
            float top = 0;
            foreach (var entry in entries)
            {
                if (ReferenceEquals(entry, _rows[row])) break;
                top += entry is MenuEntry.Line ? LineHeight : menu.Row;
            }
            return top;
        }

        void OpenChild(int row, bool byKey)
        {
            _version++;
            if (_rows[row] is not MenuEntry.Submenu { Entries.Count: > 0 } sub) return;
            if (_childRow != row || Child is not { IsOpen: true })
            {
                CloseChild();
                float s = Displays.At(menu.Bounds.X + menu.Bounds.Width / 2, menu.Bounds.Y + menu.Bounds.Height / 2).Scale;
                int shadow = (int)(Shadow * s), top = menu.Bounds.Y + (int)((Shadow + Edge + Top(row) - (float)_scroll.OffsetY) * s);
                _childRow = row;
                Child = new FloatingMenu(sub.Entries, new PixelRect(menu.Bounds.X + shadow, top, menu.Bounds.Width - shadow * 2, (int)(menu.Row * s)), on => { if (on) Keep(row); }, null, MenuPlace.Beside, menu);
                if (Hidden) Child.HideFromCaptures();
            }
            if (byKey) Child._view.Enter();
        }

        /// <summary>The pointer went on into the submenu, maybe across other entries.</summary>
        void Keep(int row) { _version++; if (_current != row) { _current = row; Invalidate(); } }

        void Enter() { _current = Next(-1, 1); Invalidate(); }

        public void CloseChild()
        {
            _childRow = -1;
            if (Child is not { } child) return;
            Child = null;
            child.Close();
        }

        // ---- pointer and keyboard ----

        void Point(int row)
        {
            if (_current != row) { _current = row; Invalidate(); }
            int version = ++_version;
            Ui.After(Patience, () =>
            {
                if (version != _version || !menu.IsOpen) return;
                if (_rows[row] is MenuEntry.Submenu) OpenChild(row, byKey: false); else CloseChild();
            });
        }

        void Leave()
        {
            _version++;
            int row = Child is { IsOpen: true } ? _childRow : -1;
            if (_current != row) { _current = row; Invalidate(); }
        }

        void Go(int row)
        {
            CloseChild();
            _version++;
            _current = row;
            if (row >= 0 && _scroll.ViewportSize.Height is > 0 and var height && (Top(row) < _scroll.OffsetY || Top(row) + menu.Row > _scroll.OffsetY + height)) _scroll.JumpTo(0, Math.Max(0, Top(row) - height / 2));
            Invalidate();
        }

        /// <summary>The keys come to the first menu. Whoever holds the chosen entry answers.</summary>
        bool Handle(PhysicalKey key)
        {
            if (Child is { IsOpen: true, _view: { _current: >= 0 } child })
            {
                if (child.Handle(key)) return true;
                if (key is PhysicalKey.ArrowLeft or PhysicalKey.Escape) { int row = _childRow; CloseChild(); _current = row; Invalidate(); }
                return true;
            }
            switch (key)
            {
                case PhysicalKey.ArrowDown or PhysicalKey.Tab: Go(Next(_current, 1)); break;
                case PhysicalKey.ArrowUp: Go(Next(_current, -1)); break;
                case PhysicalKey.Home or PhysicalKey.PageUp: Go(Next(-1, 1)); break;
                case PhysicalKey.End or PhysicalKey.PageDown: Go(Next(-1, -1)); break;
                case PhysicalKey.ArrowRight when _current >= 0 && _rows[_current] is MenuEntry.Submenu: OpenChild(_current, byKey: true); break;
                case PhysicalKey.Enter or PhysicalKey.NumpadEnter or PhysicalKey.Space when _current >= 0: Choose(_current, byKey: true); break;
                case PhysicalKey.Escape when menu._parent is null: menu.Close(); break;
                default: return false;
            }
            return true;
        }

        void KeyDown(KeyEvent e) { if (Handle(e.PhysicalKey)) e.StopPropagation(); }

        // ---- view ----

        Node Row(MenuEntry entry, string icon, string text, string key, bool isChecked = false)
        {
            int row = Array.FindIndex(_rows, r => ReferenceEquals(r, entry));
            var children = new NodeList();
            if (_icons) children.Add(new Div { Class = ClassValue.Cx("menu-icon", ("checked", isChecked)), Children = isChecked ? [Icons.Get("check", 14)] : icon.Length > 0 ? [Icons.Get(icon, 15)] : [] });
            children.Add(new Text(text) { Class = "menu-text" });
            if (entry is MenuEntry.Submenu) children.Add(new Div { Class = "menu-icon", Children = [Icons.Get("chevron-right", 10)] }); else if (key.Length > 0) children.Add(new Text(key) { Class = "menu-key" });
            return new Div
            {
                Key = row.ToString(), Class = ClassValue.Cx("menu-item", ("on", _current == row && IsEnabled(entry)), ("off", !IsEnabled(entry))), Role = Role.MenuItem, AriaLabel = isChecked ? L.T("{0}, chosen", text) : text,
                OnClick = _ => Choose(row, byKey: false), OnPointerEnter = _ => Point(row), Children = children,
            };
        }

        protected override Node Build() => new Div
        {
            Ref = _root, TabIndex = 0, Class = ClassValue.Cx($"root float {AnnotationToolbar.Tone}", ("tight", menu._tight)), OnKeyDown = KeyDown, OnPointerEnter = _ => hovered?.Invoke(true), OnPointerLeave = _ => { Leave(); hovered?.Invoke(false); },
            Children = [new Div { Class = "menu", Role = Role.Menu, ScrollController = _scroll, Children = [.. entries.Select((entry, i) => entry switch
            {
                MenuEntry.Line => new Div { Key = "line " + i, Class = "menu-line" },
                MenuEntry.Command c => Row(c, c.Icon, c.Text, c.Key, c.Checked),
                MenuEntry.Submenu s => Row(s, s.Icon, s.Text, ""),
            })] }],
        };
    }
}
