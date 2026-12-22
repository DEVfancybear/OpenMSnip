using System.Runtime.InteropServices;
using AwAUI.UI;

namespace OpenMSnip.Native;

/// <summary>A native context menu. Unlike an in-window popup it is not clipped by small windows such as pins.</summary>
public sealed partial class PopupMenu
{
    readonly List<(string? Text, Action? Click, bool Checked, bool Enabled, PopupMenu? Submenu)> _items = [];

    /// <summary>What the menu offers, in its order. A separator has no text.</summary>
    public IEnumerable<(string? Text, Action? Click)> Items => _items.Select(i => (i.Text, i.Click));
    /// <summary>Tests receive the menu here instead of seeing it on the screen.</summary>
    internal static Action<PopupMenu>? Shown;
    internal PopupMenu? Below(string text) => _items.Find(i => i.Text == text).Submenu;

    public PopupMenu Add(string text, Action click, bool isChecked = false, bool enabled = true) { _items.Add((text, click, isChecked, enabled, null)); return this; }
    public PopupMenu Separator() { _items.Add((null, null, false, true, null)); return this; }
    public PopupMenu Submenu(string text, PopupMenu menu) { _items.Add((text, null, false, true, menu)); return this; }

    [LibraryImport("user32.dll")] private static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll")] private static partial int DestroyMenu(nint menu);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int AppendMenuW(nint menu, uint flags, nint id, string? text);
    [LibraryImport("user32.dll")] private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint parameters);

    nint Build(List<Action> commands)
    {
        nint menu = CreatePopupMenu();
        foreach (var (text, click, isChecked, enabled, submenu) in _items)
        {
            if (submenu is not null) { AppendMenuW(menu, 0x10, submenu.Build(commands), Escape(text)); continue; }
            if (text is null) { AppendMenuW(menu, 0x800, 0, null); continue; }
            commands.Add(click!);
            AppendMenuW(menu, (isChecked ? 8u : 0) | (enabled ? 0 : 1u), commands.Count, Escape(text));
        }
        return menu;
    }

    static string? Escape(string? text) => text?.Replace("&", "&&");

    public void Show(Window owner)
    {
        if (Shown is { } shown) { shown(this); return; }
        var commands = new List<Action>();
        nint menu = Build(commands);
        var p = Win32.CursorPosition;
        nint hwnd = owner.Hwnd();
        Win32.SetForegroundWindow(hwnd);
        int command = TrackPopupMenuEx(menu, 0x100 | 0x2, p.X, p.Y, hwnd, 0);
        DestroyMenu(menu);
        if (command > 0) Controls.Ui.Post(commands[command - 1]);
    }
}
