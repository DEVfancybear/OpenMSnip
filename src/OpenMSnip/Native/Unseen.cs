using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip.Native;

/// <summary>
/// Windows of the program that are no part of its own pictures, such as the toolbar, menus and messages. Windows can leave a
/// window out of captures, but then it is also missing for everybody who sees this screen through a program for remote control
/// or screen sharing. So they are left out only while the program itself reads the screen.
/// </summary>
/// <remarks>Only for the thread of the windows.</remarks>
static class Unseen
{
    sealed class Entry(Window window)
    {
        public Window Window { get; } = window;
        public bool Always { get; set; }
        public bool IsOut { get; set; }
    }

    /// <summary>One picture, or a recording that goes on for a while.</summary>
    enum Reason { Picture, Recording }

    sealed class Hold(Reason reason) : IDisposable
    {
        bool _ended;
        public void Dispose()
        {
            if (_ended) return;
            _ended = true;
            if (reason == Reason.Picture) s_pictures--; else s_recordings--;
            Apply();
        }
    }

    static readonly List<Entry> s_entries = [];
    static int s_pictures, s_recordings;

    /// <summary>Leaves a window out of captures, or stops that. Tests have no real windows and put their own function here.</summary>
    internal static Action<Window, bool> Set { get; set; } = static (window, on) => window.ExcludeFromCapture(on);

    /// <summary>
    /// The window is no part of pictures from now on. To be called after the window was shown, and again whenever it was hidden:
    /// Windows 10 forgets half of the setting then, and the window would be a black area.
    /// </summary>
    /// <param name="recordings">False for a window that is outside of what is recorded, so that it can be seen from afar.</param>
    public static void LeaveOut(this Window window, bool recordings = true)
    {
        var entry = s_entries.Find(e => e.Window == window);
        if (entry is null)
        {
            s_entries.Add(entry = new Entry(window));
            window.Closed += _ => s_entries.Remove(entry);
        }
        entry.Always = recordings;
        Set(window, entry.IsOut = IsOutNow(entry));
    }

    /// <summary>The window belongs to pictures again.</summary>
    public static void LetIn(this Window window)
    {
        if (s_entries.RemoveAll(e => e.Window == window) > 0) Set(window, false);
    }

    /// <summary>For one picture. When this returns, the windows are gone from what a capture sees.</summary>
    public static IDisposable ForPicture()
    {
        s_pictures++;
        // The desktop is put together once for each picture of the display, and the second one is certain to know of the change.
        if (Apply()) for (int i = 0; i < 2; i++) if (Win32.DwmFlush() != 0) break;
        return new Hold(Reason.Picture);
    }

    /// <summary>For as long as the screen is recorded.</summary>
    public static IDisposable ForRecording()
    {
        s_recordings++;
        Apply();
        return new Hold(Reason.Recording);
    }

    static bool IsOutNow(Entry entry) => s_pictures > 0 || s_recordings > 0 && entry.Always;

    /// <summary>True when a window that is on the screen has just been left out.</summary>
    static bool Apply()
    {
        bool left = false;
        foreach (var entry in s_entries)
        {
            if (IsOutNow(entry) is var wanted && wanted == entry.IsOut) continue;
            Set(entry.Window, entry.IsOut = wanted);
            left |= wanted && entry.Window.Hwnd() is var hwnd and not 0 && Win32.IsWindowVisible(hwnd) != 0;
        }
        return left;
    }
}
