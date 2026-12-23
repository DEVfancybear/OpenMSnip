using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Native;

/// <summary>
/// Reads a region again and again for a recording: from the graphics card where that is possible, otherwise through GDI, which
/// works everywhere but gives only about 30 pictures of a whole screen a second.
/// </summary>
public sealed class RegionFeed : IDisposable
{
    static readonly long s_pause = Stopwatch.Frequency / 2;

    readonly PixelRect _region;
    readonly bool _cursor;
    readonly ScreenCapture.Grabber _grabber;
    DisplayFeed? _feed;
    PointerLook _pointer;
    /// <summary>The feed has given a picture. Until then the screen has not changed since it was opened.</summary>
    bool _filled;
    bool _started;
    long _retry;

    /// <summary>The pictures come from the graphics card.</summary>
    public bool IsFast => _feed is not null;

    public RegionFeed(PixelRect region, bool cursor)
    {
        (_region, _cursor) = (region, cursor);
        _grabber = new ScreenCapture.Grabber(region.Width, region.Height);
        Open();
    }

    void Open()
    {
        _filled = false;
        _feed = DisplayFeed.Open(_region);
        if (_feed is null) _retry = Stopwatch.GetTimestamp() + s_pause;
    }

    void Lose() { _feed?.Dispose(); Open(); }

    /// <summary>
    /// Writes the opaque pixels of the region into the target, which has to be the same every time. False when it already shows
    /// what is on the screen. Waits a little for the next picture of the display.
    /// </summary>
    public bool Read(Span<uint> target, int patience)
    {
        // The display was in another mode, or Windows asked for a password.
        if (_feed is null && Stopwatch.GetTimestamp() >= _retry) Open();
        var update = _feed?.Next(patience) ?? DisplayUpdate.New;
        if (update == DisplayUpdate.Lost) { Lose(); update = DisplayUpdate.New; }
        else if (update == DisplayUpdate.New && _feed is not null) _filled = true;

        var pointer = _cursor ? PointerLook.Now() : default;
        if (update == DisplayUpdate.Same && _started && pointer == _pointer) return false;
        if (_filled && !_feed!.CopyTo(target)) Lose();
        if (!_filled)
        {
            _grabber.Grab(_region.X, _region.Y, _cursor);
            Opaque(MemoryMarshal.Cast<byte, uint>(_grabber.Pixels), target);
        }
        else if (pointer != default) Draw(pointer, target);
        (_pointer, _started) = (pointer, true);
        return true;
    }

    /// <summary>GDI draws the pointer, so the pixels around it make a detour. The largest one that Windows has fits in.</summary>
    void Draw(PointerLook pointer, Span<uint> target)
    {
        const int reach = 256;
        int left = Math.Max(0, pointer.X - _region.X - reach), right = Math.Min(_region.Width, pointer.X - _region.X + reach);
        int top = Math.Max(0, pointer.Y - _region.Y - reach), bottom = Math.Min(_region.Height, pointer.Y - _region.Y + reach);
        if (left >= right || top >= bottom) return;
        var picture = MemoryMarshal.Cast<byte, uint>(_grabber.Target);
        for (int y = top; y < bottom; y++) target.Slice(y * _region.Width + left, right - left).CopyTo(picture[(y * _region.Width + left)..]);
        _grabber.DrawCursor(_region.X, _region.Y);
        for (int y = top; y < bottom; y++) Opaque(picture.Slice(y * _region.Width + left, right - left), target[(y * _region.Width + left)..]);
    }

    internal static void Opaque(ReadOnlySpan<uint> source, Span<uint> target)
    {
        var alpha = new Vector<uint>(0xFF000000);
        int i = 0;
        for (; i <= source.Length - Vector<uint>.Count; i += Vector<uint>.Count) (new Vector<uint>(source[i..]) | alpha).CopyTo(target[i..]);
        for (; i < source.Length; i++) target[i] = source[i] | 0xFF000000;
    }

    public void Dispose()
    {
        _feed?.Dispose();
        _grabber.Dispose();
    }

    /// <summary>Shape and place of the mouse pointer.</summary>
    readonly record struct PointerLook(nint Shape, int X, int Y)
    {
        public static unsafe PointerLook Now()
        {
            Win32.CURSORINFO c;
            c.cbSize = (uint)sizeof(Win32.CURSORINFO);
            return Win32.GetCursorInfo(&c) != 0 && (c.flags & 1) != 0 ? new(c.hCursor, c.ptScreenPos.X, c.ptScreenPos.Y) : default;
        }
    }
}
