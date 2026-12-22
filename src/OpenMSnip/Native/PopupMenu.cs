using System.Runtime.InteropServices;
using AwAUI.UI;

namespace OpenMSnip.Native;

/// <summary>A native context menu. Unlike an in-window popup it is not clipped by small windows such as pins.</summary>
public sealed partial class PopupMenu
{
    closed record Entry
    {
        public sealed record Command(string Text, Action Click, bool Checked, bool Enabled) : Entry;
        public sealed record Submenu(string Text, PopupMenu Menu) : Entry;
        public sealed record Line : Entry;
    }

    readonly List<Entry> _entries = [];

    /// <summary>What the menu offers, in its order. A separator has no text.</summary>
    public IEnumerable<(string? Text, Action? Click)> Items => _entries.Select(e => e switch
    {
        Entry.Command c => ((string?)c.Text, (Action?)c.Click), Entry.Submenu s => (s.Text, null), Entry.Line => (null, null),
    });
    /// <summary>Tests receive the menu here instead of seeing it on the screen.</summary>
    internal static Action<PopupMenu>? Shown;
    internal PopupMenu? Below(string text) => _entries.OfType<Entry.Submenu>().FirstOrDefault(s => s.Text == text)?.Menu;

    public PopupMenu Add(string text, Action click, bool isChecked = false, bool enabled = true) { _entries.Add(new Entry.Command(text, click, isChecked, enabled)); return this; }
    public PopupMenu Separator() { _entries.Add(new Entry.Line()); return this; }
    public PopupMenu Submenu(string text, PopupMenu menu) { _entries.Add(new Entry.Submenu(text, menu)); return this; }

    [LibraryImport("user32.dll")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll")] private static partial int DestroyMenu(nint menu);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int AppendMenuW(nint menu, uint flags, nint id, string? text);
    [LibraryImport("user32.dll")] private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint parameters);

    nint Build(List<Action> commands)
    {
        nint menu = CreatePopupMenu();
        foreach (var entry in _entries)
            switch (entry)
            {
                case Entry.Command c:
                    commands.Add(c.Click);
                    AppendMenuW(menu, (c.Checked ? MF_CHECKED : 0) | (c.Enabled ? 0 : MF_GRAYED), commands.Count, Escape(c.Text));
                    break;
                case Entry.Submenu s: AppendMenuW(menu, MF_POPUP, s.Menu.Build(commands), Escape(s.Text)); break;
                case Entry.Line: AppendMenuW(menu, MF_SEPARATOR, 0, null); break;
            }
        return menu;
    }

    const uint MF_GRAYED = 1, MF_CHECKED = 8, MF_POPUP = 0x10, MF_SEPARATOR = 0x800;

    /// <summary>A single "&" would underline the next letter.</summary>
    static string Escape(string text) => text.Replace("&", "&&");

    public void Show(Window owner)
    {
        if (Shown is { } shown) { shown(this); return; }
        List<Action> commands = [with(capacity: _entries.Count)];
        nint menu = Build(commands);
        var p = Win32.CursorPosition;
        nint hwnd = owner.Hwnd();
        Win32.SetForegroundWindow(hwnd);
        int command = TrackPopupMenuEx(menu, 0x100 | 0x2, p.X, p.Y, hwnd, 0);
        DestroyMenu(menu);
        if (command > 0) Controls.Ui.Post(commands[command - 1]);
    }
}
