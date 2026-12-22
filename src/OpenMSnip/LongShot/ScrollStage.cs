using System.Runtime.InteropServices;
using AwAUI;
using OpenMSnip.Native;

namespace OpenMSnip.LongShot;

/// <summary>The desktop as a scrolling screenshot sees it: pixels, the wheel and the pointer. Tests use a generated page instead.</summary>
internal abstract class ScrollStage : IDisposable
{
    /// <summary>Makes the stage for the next session.</summary>
    public static Func<ScrollStage> Create { get; set; } = static () => new DesktopStage();

    /// <summary>Somebody else than this program turned the wheel. Runs on any thread and must return quickly.</summary>
    public event Action<int>? UserWheel;
    protected void OnUserWheel(int delta) => UserWheel?.Invoke(delta);

    /// <summary>The pixels of the area, 4 bytes each, valid until the next call.</summary>
    public abstract ReadOnlySpan<byte> Grab(PixelRect area);
    /// <summary>Turns the wheel where the pointer is. "shifted" holds the Shift key, which many programs take for sideways scrolling.</summary>
    public abstract void Wheel(int delta, bool horizontal, bool shifted);
    public abstract POINT Cursor { get; set; }
    /// <summary>True when the keyboard, a button or the wheel was used within the last second.</summary>
    public abstract bool UserActive { get; }
    /// <summary>The part of a window that shows the region.</summary>
    /// <param name="tools">Windows of the session itself, which lie above it.</param>
    public abstract PixelRect? Surroundings(PixelRect region, ReadOnlySpan<nint> tools);
    public virtual void Dispose() { }
}

/// <summary>The real desktop.</summary>
internal partial class DesktopStage : ScrollStage
{
    readonly InputHook _hook;
    ScreenCapture.Grabber? _grabber;
    int _own;
    long _ownSent, _active;
    uint _lastInput;
    POINT _lastCursor;

    public DesktopStage() => _hook = new InputHook(OnMouse);

    void OnMouse(MouseInput input)
    {
        if (input.Kind != MouseKind.Wheel) return;
        // The hook also sees the turns of the automatic scrolling.
        if (Volatile.Read(ref _own) > 0 && Environment.TickCount64 - Interlocked.Read(ref _ownSent) < 500) { Interlocked.Decrement(ref _own); return; }
        Interlocked.Exchange(ref _own, 0);
        Interlocked.Exchange(ref _active, Environment.TickCount64);
        OnUserWheel(input.Delta);
    }

    public override ReadOnlySpan<byte> Grab(PixelRect area)
    {
        if (_grabber is null || _grabber.Width != area.Width || _grabber.Height != area.Height)
        {
            _grabber?.Dispose();
            _grabber = null;
            _grabber = new ScreenCapture.Grabber(area.Width, area.Height);
        }
        _grabber.Grab(area.X, area.Y, includeCursor: false);
        return _grabber.Pixels;
    }

    public override void Wheel(int delta, bool horizontal, bool shifted)
    {
        if (!horizontal || shifted) { Interlocked.Exchange(ref _ownSent, Environment.TickCount64); Interlocked.Increment(ref _own); }
        if (shifted) InputSimulator.ShiftWheel(delta); else InputSimulator.Wheel(delta, horizontal);
    }

    public override POINT Cursor { get => Win32.CursorPosition; set => Win32.SetCursorPos(value.X, value.Y); }

    public override bool UserActive
    {
        get
        {
            long now = Environment.TickCount64;
            var cursor = Win32.CursorPosition;
            uint input = LastInput();
            // Moving the pointer scrolls nothing, unless a button holds the scroll bar.
            if (input != _lastInput && cursor.X == _lastCursor.X && cursor.Y == _lastCursor.Y || (Win32.GetAsyncKeyState(1) & 0x8000) != 0) Interlocked.Exchange(ref _active, now);
            (_lastInput, _lastCursor) = (input, cursor);
            return now - Interlocked.Read(ref _active) < 1000;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint Size, Time; }
    [LibraryImport("user32.dll")] private static partial int GetLastInputInfo(ref LASTINPUTINFO info);

    static uint LastInput()
    {
        var info = new LASTINPUTINFO { Size = 8 };
        return GetLastInputInfo(ref info) != 0 ? info.Time : 0;
    }

    public override PixelRect? Surroundings(PixelRect region, ReadOnlySpan<nint> tools)
    {
        int x = region.X + region.Width / 2, y = region.Y + region.Height / 2;
        foreach (var window in WindowFinder.Snapshot(includeChildren: true))
        {
            if (tools.Contains(window.Handle) || !WindowFinder.Contains(window.Bounds, x, y)) continue;
            // The smallest part that holds the whole selection: the page without the tool bars of the browser.
            var parts = window.Children.Append(window.Bounds).Where(c => c.X <= region.X + 6 && c.Y <= region.Y + 6 && c.X + c.Width >= region.X + region.Width - 6 && c.Y + c.Height >= region.Y + region.Height - 6);
            var display = Displays.At(x, y).Bounds;
            return parts.MinBy(c => (long)c.Width * c.Height) is { Width: > 0 } best ? WindowFinder.Intersect(best, display) : null;
        }
        return null;
    }

    public override void Dispose()
    {
        _hook.Dispose();
        _grabber?.Dispose();
    }
}
