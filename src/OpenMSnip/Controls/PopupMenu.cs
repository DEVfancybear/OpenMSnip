using AwAUI;
using AwAUI.UI;
using OpenMSnip.Native;

namespace OpenMSnip.Controls;

/// <summary>
/// The menu of a "more" button or of the right mouse button, in the look of the toolbar. It has a window of its own, so small
/// windows such as pins do not clip it, and it takes the keyboard until something is chosen or the person goes on elsewhere.
/// </summary>
public sealed class PopupMenu
{
    readonly List<MenuEntry> _entries = [];

    /// <summary>What the menu offers, in its order, with the key behind a tab. A separator has no text.</summary>
    public IEnumerable<(string? Text, Action? Click)> Items => _entries.Select(e => e switch
    {
        MenuEntry.Command c => ((string?)(c.Key.Length > 0 ? $"{c.Text}\t{c.Key}" : c.Text), (Action?)c.Run), MenuEntry.Submenu s => (s.Text, null), MenuEntry.Line => (null, null),
    });
    internal IReadOnlyList<MenuEntry> Entries => _entries;
    /// <summary>Tests receive the menu here instead of seeing it on the screen.</summary>
    internal static Action<PopupMenu>? Shown;
    readonly Dictionary<string, PopupMenu> _below = [];
    internal PopupMenu? Below(string text) => _below.GetValueOrDefault(text);

    static FloatingMenu? s_open;
    /// <summary>The place whose menu was closed by a press on it. The click that follows must not open it again.</summary>
    static (PixelRect Anchor, long Time) s_dismissed;
    public static bool IsOpen => s_open is { IsOpen: true };
    /// <summary>A window that nobody sees. It has the keyboard between the end of the menu and the window of the command that was chosen.</summary>
    static readonly Lazy<nint> s_unseen = new(() => Win32.CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, parent: -3, 0, 0, 0));

    /// <param name="text">May end with a tab and the name of a key.</param>
    public PopupMenu Add(string text, Action click, bool isChecked = false, bool enabled = true, string icon = "")
    {
        int tab = text.IndexOf('\t');
        _entries.Add(new MenuEntry.Command(icon, tab < 0 ? text : text[..tab], click, tab < 0 ? "" : text[(tab + 1)..], isChecked, enabled));
        return this;
    }

    public PopupMenu Separator() { _entries.Add(new MenuEntry.Line()); return this; }
    public PopupMenu Submenu(string text, PopupMenu menu, string icon = "") { _entries.Add(new MenuEntry.Submenu(icon, text, menu._entries)); _below[text] = menu; return this; }

    /// <param name="owner">Gets the keyboard back afterwards. Without one, the window has it again that had it before, unless something was chosen.</param>
    /// <param name="anchor">The button in pixels of the screen, or null for a menu at the pointer.</param>
    /// <param name="closed">Is called in every case, also when nothing was chosen.</param>
    public void Show(Window? owner, PixelRect? anchor = null, Action? closed = null)
    {
        if (Shown is { } shown) { shown(this); closed?.Invoke(); return; }
        s_open?.Close();
        var p = Win32.CursorPosition;
        var at = anchor ?? new PixelRect(p.X, p.Y, 1, 1);
        bool again = anchor is not null && s_dismissed.Anchor == at && Environment.TickCount64 - s_dismissed.Time < 1000;
        s_dismissed = default;
        while (_entries is [.., MenuEntry.Line]) _entries.RemoveAt(_entries.Count - 1);
        if (again || _entries.Count == 0) { closed?.Invoke(); return; }

        nint before = Win32.GetForegroundWindow();
        IDisposable? watch = null;
        long pressed = -1000;
        FloatingMenu? menu = null;
        menu = s_open = new FloatingMenu([.. _entries.Select(Posted)], at, closed: () =>
        {
            watch?.Dispose();
            if (s_open == menu) s_open = null;
            closed?.Invoke();
        }, place: anchor is null ? MenuPlace.Pointer : MenuPlace.Bar);
        menu.HideFromCaptures();
        // Tests have no real windows, and those of the person are none of their business.
        if (menu.IsReal) menu.GiveBack = chosen =>
        {
            // The program has to stay in front, or Windows would open the window of the command behind the others.
            if (owner is null && chosen) { Win32.SetForegroundWindow(s_unseen.Value); return; }
            nint back = owner is null ? before : owner.IsClosed ? 0 : owner.Hwnd();
            if (back != 0 && Win32.IsWindowVisible(back) != 0) Win32.SetForegroundWindow(back);
        };
        menu.Focus(first: false);
        menu.WhenLeft(Leave);
        // Some windows never become active, so a press on them would leave the menu open. Tests have no real mouse.
        if (menu.IsReal) watch = OtherPrograms.Current.Watch(m =>
        {
            if (m.Kind is not (MouseKind.Down or MouseKind.Wheel)) return;
            // Known before the window of the button hears of the press and the menu of losing the keyboard.
            if (m.Kind == MouseKind.Down && WindowFinder.Contains(at, m.X, m.Y)) Volatile.Write(ref pressed, Environment.TickCount64);
            Ui.Post(() => { if (!menu.Covers(m.X, m.Y)) Leave(); });
        });

        void Leave()
        {
            if (!menu.IsOpen) return;
            var now = Win32.CursorPosition;
            bool onButton = watch is null ? WindowFinder.Contains(at, now.X, now.Y) : Environment.TickCount64 - Volatile.Read(ref pressed) < 500;
            if (anchor is not null && onButton) s_dismissed = (at, Environment.TickCount64);
            menu.Close();
        }

        // The menu is gone before the command begins.
        static MenuEntry Posted(MenuEntry entry) => entry switch
        {
            MenuEntry.Command c => c with { Run = () => Ui.Post(c.Run) },
            MenuEntry.Submenu s => s with { Entries = [.. s.Entries.Select(Posted)] },
            MenuEntry.Line => entry,
        };
    }
}
