using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;

namespace OpenMSnip.Tests;

/// <summary>
/// A generated page and the screen on which it scrolls, with everything that makes joining hard. All of it is drawn
/// pixel by pixel from numbers, so a result can be compared exactly with the page it came from.
/// </summary>
sealed class ScrollScene(int width, int view, int length)
{
    /// <summary>Fixed parts, in pixels: bars above and below the page, columns beside it, a scroll bar.</summary>
    public int Header, Footer, Left, Right, Bar;
    /// <summary>The bar at the top lets the page shine through.</summary>
    public bool Frosted;
    /// <summary>Lines of a table that repeat, except for one number in each of them.</summary>
    public bool Table;
    /// <summary>A round button at a fixed place of the screen.</summary>
    public PixelRect? Button;
    /// <summary>A part of the page that looks different in every frame.</summary>
    public PixelRect? Video;
    /// <summary>A part of the page that is empty until the given frame.</summary>
    public (PixelRect Place, int Until)? Loading;

    public int Width => width;
    public int View => view;
    public int Length => length;
    public int Offset { get; private set; }
    public int Frame { get; set; }
    public const uint Paper = 0xFFFFFFFF, Ground = 0xFFF1F3F6, Track = 0xFFE9E9E9;

    static uint Hash(int a, int b, int c)
    {
        uint h = (uint)a * 0x9E3779B1 ^ (uint)b * 0x85EBCA77 ^ (uint)c * 0xC2B2AE3D;
        h = (h ^ h >> 15) * 0x2C1B3C6D;
        h = (h ^ h >> 12) * 0x297A2D39;
        return h ^ h >> 15;
    }

    /// <summary>Lines of marks as large as letters, with words, margins and empty lines.</summary>
    static uint Text(int seed, int line, int x, int y, int pitch, uint paper)
    {
        int inside = y % pitch, top = pitch / 4;
        if (inside < top || inside >= top + pitch / 2 || Hash(seed, line, x / 34) % 5 == 0) return paper;
        return Hash(seed + line * 31, x / 2, (inside - top) / 2) % 5 < 2 ? 0xFF202428 : paper;
    }

    uint[]? _page;
    /// <summary>The page itself. It is drawn once, because the tests look at it very often.</summary>
    public uint Page(int x, int y, int frame = int.MaxValue)
    {
        if (Video is { } v && Inside(v, x, y)) return 0xFF000000 | Hash(frame, x / 6, y / 6) & 0xFFFFFF;
        if (Loading is { } l && frame < l.Until && Inside(l.Place, x, y)) return 0xFFDDDDDD;
        if (_page is null)
        {
            var page = new uint[width * length];
            Parallel.For(0, length, row => { for (int i = 0; i < width; i++) page[row * width + i] = Draw(i, row); });
            _page = page;
        }
        return _page[y * width + x];
    }

    uint Draw(int x, int y)
    {
        if (x < Left + 14 || x >= width - Right - Bar - 14) return Paper;
        if (Loading is { } l && Inside(l.Place, x, y)) return 0xFF000000 | Hash(7, x / 5, y / 5) & 0xFFFFFF;
        int line = y / 24;
        if (Table) return y % 24 == 0 ? 0xFFD0D4DC : x > Left + 40 && x < Left + 90 ? Text(3, line, x, y, 24, Paper) : Text(3, line % 3, x, y, 24, Paper);
        // Now and then a picture with soft colors, and an empty stretch.
        if (line / 9 % 5 == 3) return 0xFF000000 | (uint)(120 + 60 * Math.Sin(x / 47.0 + line / 9)) << 16 | (uint)(120 + 60 * Math.Sin(y / 31.0)) << 8 | (uint)(90 + (x + y) / 9 % 90);
        return line % 11 == 7 ? Paper : Text(3, line, x, y, 24, Paper);
    }

    static bool Inside(PixelRect r, int x, int y) => x >= r.X && y >= r.Y && x < r.X + r.Width && y < r.Y + r.Height;
    static bool OnButton(PixelRect r, int x, int y, float grow = 0) => MathF.Pow(x - r.X - r.Width / 2f, 2) + MathF.Pow(y - r.Y - r.Height / 2f, 2) < MathF.Pow(r.Width / 2f + grow, 2);

    /// <summary>A side column at the row of the screen.</summary>
    public uint Side(int x, int y) => x == Left - 1 || x == width - Right - Bar ? 0xFFC4C9D2 : y < 0 ? Ground : Text(11, y / 30, x < Left ? x : width - x, y, 30, Ground);

    public uint HeaderAt(int x, int y, uint behind = Paper)
    {
        uint mark = y == Header - 1 ? 0xFF9099A8 : Text(17, y / 40, x, y, 40, 0xFFE4ECF8);
        if (!Frosted || mark is 0xFF202428 or 0xFF9099A8) return mark;
        uint Mix(int shift) => (((mark >> shift) & 255) * 7 + ((behind >> shift) & 255)) / 8 << shift;
        return 0xFF000000 | Mix(16) | Mix(8) | Mix(0);
    }

    public uint FooterAt(int x, int y) => y == 0 ? 0xFF9099A8 : Text(19, y / 32, x, y, 32, 0xFFFAF3E2);

    /// <summary>What the screen shows. Row y of the page is at the top.</summary>
    public Bitmap Show(int offset)
    {
        Offset = offset;
        var image = new Bitmap(new PixelSize(width, view), PixelFormat.Bgra8888);
        int track = view - Header - Footer, thumb = Math.Max(20, track * view / length), at = Header + (int)((long)offset * (track - thumb) / Math.Max(1, length - view)), frame = Frame++;
        Parallel.For(0, view, y =>
        {
            var row = MemoryMarshal.Cast<byte, uint>(image.GetRow(y));
            for (int x = 0; x < width; x++)
                row[x] = y < Header ? HeaderAt(x, y, Page(x, offset + y, frame)) : y >= view - Footer ? FooterAt(x, y - view + Footer)
                    : x < Left || x >= width - Right - Bar && x < width - Bar ? Side(x, y)
                    : x >= width - Bar ? y >= at && y < at + thumb && x > width - Bar + 2 && x < width - 3 ? 0xFF8A8A8A : Track
                    : Button is { } b && OnButton(b, x, y) ? OnButton(b, x, y, -8) && (x + y) % 9 < 3 ? 0xFFFFFFFF : 0xFF1E6FE0
                    : Button is { } s && OnButton(s, x, y, 5) ? Dim(Page(x, offset + y, frame)) : Page(x, offset + y, frame);
        });
        return image;
    }

    /// <summary>Swaps rows and columns: a page that scrolls sideways.</summary>
    public static Bitmap Turn(Bitmap b)
    {
        var turned = new Bitmap(new PixelSize(b.Height, b.Width), b.Format);
        for (int y = 0; y < b.Height; y++) { var row = MemoryMarshal.Cast<byte, uint>(b.GetRow(y)); for (int x = 0; x < b.Width; x++) MemoryMarshal.Cast<byte, uint>(turned.GetRow(x))[y] = row[x]; }
        return turned;
    }

    static uint Dim(uint c) => 0xFF000000 | ((c >> 16 & 255) * 3 / 4) << 16 | ((c >> 8 & 255) * 3 / 4) << 8 | (c & 255) * 3 / 4;

    /// <summary>What the result has to look like after the view went from "from" to "to": every fixed part once.</summary>
    public string? Compare(Bitmap result, int from, int to, bool turned = false)
    {
        if (turned) result = Turn(result);
        if ((result.Width, result.Height) != (width, to - from + view)) return $"size {result.Width} × {result.Height} instead of {width} × {to - from + view}";
        int wrong = 0, left = int.MaxValue, right = 0, bottom = 0;
        string first = "";
        for (int y = 0; y < result.Height; y++)
        {
            var row = MemoryMarshal.Cast<byte, uint>(result.GetRow(y));
            for (int x = 0; x < width; x++)
            {
                if (Video is { } v && Inside(v, x, from + y) || y < Header && Frosted) continue;
                // The button stays where the last view showed it, or is gone.
                if (Button is { } b && y >= result.Height - view && OnButton(b, x, y - result.Height + view, 6)) continue;
                uint expected = y < Header ? HeaderAt(x, y) : y >= result.Height - Footer ? FooterAt(x, y - result.Height + Footer)
                    : x < Left || x >= width - Right - Bar && x < width - Bar ? Side(x, y < view - Footer ? y : -1)
                    : x >= width - Bar ? 0 : Page(x, from + y);
                if (x >= width - Bar && y >= Header && y < result.Height - Footer) { if (y < view - Footer || row[x] == Track) continue; }
                // The shadow of the button on dark letters is too weak to be told from the page.
                if (ScrollFrame.Close(row[x], expected, Button is null ? 2 : 10)) continue;
                if (wrong++ == 0) first = $"first at {x}, {y}: {row[x]:X8} instead of {expected:X8}";
                (left, right, bottom) = (Math.Min(left, x), Math.Max(right, x), y);
            }
        }
        return wrong == 0 ? null : $"{wrong} wrong pixels, {first}; columns {left} to {right}, last row {bottom} of {result.Height}";
    }
}
