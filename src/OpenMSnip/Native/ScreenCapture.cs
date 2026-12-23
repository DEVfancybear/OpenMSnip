using System.Numerics;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;

namespace OpenMSnip.Native;

/// <summary>Reads desktop pixels through GDI. Works on every Windows 10/11 machine without a consent prompt.</summary>
public static class ScreenCapture
{
    public static Bitmap Capture(PixelRect region, bool includeCursor = false)
    {
        var result = new Bitmap(new PixelSize(region.Width, region.Height), PixelFormat.Bgra8888);
        using var grabber = new Grabber(region.Width, region.Height);
        grabber.Grab(region.X, region.Y, includeCursor);
        grabber.CopyTo(result);
        return result;
    }

    /// <summary>Reusable device context for repeated captures of the same size (recording, scrolling capture).</summary>
    public sealed class Grabber : IDisposable
    {
        readonly nint _screen, _memory, _dib, _previous;
        readonly nint _bits;
        public int Width { get; }
        public int Height { get; }
        // SAFETY: the DIB section has 32 bits per pixel without padding and lives until Dispose.
        public unsafe ReadOnlySpan<byte> Pixels => new((void*)_bits, Width * Height * 4);
        /// <summary>For pixels that come from elsewhere. GDI draws on them afterwards.</summary>
        internal unsafe Span<byte> Target => new((void*)_bits, Width * Height * 4);

        public unsafe Grabber(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "The capture area is empty.");
            (Width, Height) = (width, height);
            _screen = Win32.GetDC(0);
            _memory = Win32.CreateCompatibleDC(_screen);
            var info = new Win32.BITMAPINFO { biSize = 40, biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32 };
            _dib = Win32.CreateDIBSection(_memory, &info, 0, out _bits, 0, 0);
            if (_dib == 0) { Dispose(); throw new InvalidOperationException("Not enough memory for the capture."); }
            _previous = Win32.SelectObject(_memory, _dib);
        }

        public void Grab(int x, int y, bool includeCursor)
        {
            if (Win32.BitBlt(_memory, 0, 0, Width, Height, _screen, x, y, Win32.SRCCOPY | Win32.CAPTUREBLT) == 0)
                throw new InvalidOperationException($"Screen capture failed ({Marshal.GetLastPInvokeError()}).");
            if (includeCursor) DrawCursor(x, y);
        }

        /// <summary>Asks a window to draw itself with everything the graphics card adds to it (PW_RENDERFULLCONTENT).</summary>
        public bool GrabWindow(nint hwnd) => WindowPicture.PrintWindow(hwnd, _memory, 2) != 0;

        /// <summary>Draws the mouse pointer. The arguments are the place of the picture on the screen.</summary>
        internal unsafe void DrawCursor(int x, int y)
        {
            Win32.CURSORINFO cursor;
            cursor.cbSize = (uint)sizeof(Win32.CURSORINFO);
            if (Win32.GetCursorInfo(&cursor) == 0 || (cursor.flags & 1) == 0) return;
            if (Win32.GetIconInfo(cursor.hCursor, out var icon) == 0) return;
            Win32.DrawIconEx(_memory, cursor.ptScreenPos.X - x - (int)icon.xHotspot, cursor.ptScreenPos.Y - y - (int)icon.yHotspot, cursor.hCursor, 0, 0, 0, 0, 3);
            if (icon.hbmMask != 0) Win32.DeleteObject(icon.hbmMask);
            if (icon.hbmColor != 0) Win32.DeleteObject(icon.hbmColor);
            // GDI may collect calls, but the pixels are read next.
            Win32.GdiFlush();
        }

        /// <summary>GDI leaves the alpha byte undefined, so every pixel is made opaque.</summary>
        public void CopyTo(Bitmap target)
        {
            const uint opaque = 0xFF000000;
            var source = MemoryMarshal.Cast<byte, uint>(Pixels);
            var alpha = new Vector<uint>(opaque);
            for (int y = 0; y < Height; y++)
            {
                var from = source.Slice(y * Width, Width);
                var to = MemoryMarshal.Cast<byte, uint>(target.GetRow(y))[..Width];
                int x = 0;
                for (; x <= Width - Vector<uint>.Count; x += Vector<uint>.Count) (new Vector<uint>(from[x..]) | alpha).CopyTo(to[x..]);
                for (; x < Width; x++) to[x] = from[x] | opaque;
            }
            target.Invalidate();
        }

        public Bitmap ToBitmap()
        {
            var b = new Bitmap(new PixelSize(Width, Height), PixelFormat.Bgra8888);
            CopyTo(b);
            return b;
        }

        public void Dispose()
        {
            if (_previous != 0) Win32.SelectObject(_memory, _previous);
            if (_dib != 0) Win32.DeleteObject(_dib);
            if (_memory != 0) Win32.DeleteDC(_memory);
            if (_screen != 0) Win32.ReleaseDC(0, _screen);
        }
    }
}
