using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

public static class ScrollTests
{
    static readonly Lazy<Bitmap> s_page = new(() => Page(560, 3600));

    /// <summary>A page of numbered lines. Every fourth block is an evenly spaced table, the hard case for matching.</summary>
    static Bitmap Page(int width, int height) => Pixels.Render(new PixelSize(width, height), 1, dc =>
    {
        for (int y = 10, i = 0; y < height - 20; y += 26, i++)
        {
            bool table = i / 12 % 4 == 3;
            if (table) dc.FillRect(new Rect(16, y - 4, width - 60, 1), Color.Parse("#d0d4dc"));
            TextRendering.Layout(table ? $"Item   {i % 7}      ok      {i * 31 % 97}" : $"{i}. The quick brown fox number {i * 7919 % 1000} jumps over {i * 31 % 17} lazy dogs", 14, Color.Parse("#20242c")).Paint(dc, new Point(18, y));
        }
    }, Color.White);

    /// <summary>What the screen shows at a scroll offset, with optional fixed bars.</summary>
    static Bitmap View(int offset, int height, int header = 0, int footer = 0)
    {
        var page = s_page.Value;
        var view = new Bitmap(new PixelSize(page.Width, height), page.Format);
        for (int y = 0; y < height; y++)
        {
            var row = view.GetRow(y);
            if (y < header) Bar(row, y, 40);
            else if (y >= height - footer) Bar(row, y - height + footer, 90);
            else page.GetRow(offset + y - header).CopyTo(row);
        }
        return view;
    }

    static void Bar(Span<byte> row, int y, byte tone)
    {
        for (int x = 0; x < row.Length; x += 4)
        {
            byte v = (byte)(tone + ((x / 4 / 23 + y / 5) % 3) * 40);
            row[x] = v; row[x + 1] = v; row[x + 2] = 200; row[x + 3] = 255;
        }
    }

    static int FirstDifference(Bitmap result, int resultFrom, int pageFrom, int count)
    {
        for (int y = 0; y < count; y++) if (!result.GetRow(resultFrom + y).SequenceEqual(s_page.Value.GetRow(pageFrom + y))) return y;
        return -1;
    }

    public static void Run()
    {
        Test("scroll: down, the result equals the page", () =>
        {
            var s = new ScrollStitcher();
            int at = 0;
            Equal(ScrollStep.Started, s.Add(View(0, 420)));
            foreach (int d in (int[])[37, 120, 5, 260, 330, 90, 1, 300, 210]) { at += d; Equal(ScrollStep.Appended, s.Add(View(at, 420)), $"step to {at}"); }
            Equal(at + 420, s.Length);
            Equal(-1, FirstDifference(s.Compose(), 0, 0, at + 420));
        });
        Test("scroll: up and down again from the middle", () =>
        {
            var s = new ScrollStitcher();
            s.Add(View(1000, 420));
            Equal(ScrollStep.Appended, s.Add(View(820, 420)));
            Equal(ScrollStep.Appended, s.Add(View(610, 420)));
            Equal(ScrollStep.Moved, s.Add(View(900, 420)));
            Equal(ScrollStep.Appended, s.Add(View(1130, 420)));
            Equal(1130 + 420 - 610, s.Length);
            Equal(-1, FirstDifference(s.Compose(), 0, 610, s.Length));
        });
        Test("scroll: fixed header and footer appear once", () =>
        {
            var s = new ScrollStitcher();
            const int header = 48, footer = 36, height = 480, body = height - header - footer;
            int at = 200;
            s.Add(View(at, height, header, footer));
            foreach (int d in (int[])[90, 210, 160, 240]) { at += d; Equal(ScrollStep.Appended, s.Add(View(at, height, header, footer)), $"step to {at}"); }
            Equal(header + body + 700 + footer, s.Length);
            var r = s.Compose();
            Equal(-1, FirstDifference(r, header, 200, body + 700));
            True(r.GetRow(header - 1).SequenceEqual(View(at, height, header, footer).GetRow(header - 1)));
        });
        Test("scroll: an unrelated frame is refused and does no harm", () =>
        {
            var s = new ScrollStitcher();
            s.Add(View(0, 420)); s.Add(View(200, 420));
            Equal(ScrollStep.Lost, s.Add(View(2600, 420)));
            Equal(ScrollStep.Appended, s.Add(View(350, 420)));
            Equal(-1, FirstDifference(s.Compose(), 0, 0, 770));
        });
        Test("scroll: unchanged, undo and limit", () =>
        {
            var s = new ScrollStitcher(maxLength: 700);
            s.Add(View(0, 420));
            Equal(ScrollStep.Unchanged, s.Add(View(0, 420)));
            s.Add(View(200, 420)); Equal(620, s.Length);
            Equal(ScrollStep.LimitReached, s.Add(View(390, 420)));
            True(s.Undo()); Equal(420, s.Length);
            s.Add(View(150, 420)); s.Add(View(180, 420));
            Equal(-1, FirstDifference(s.Compose(), 0, 0, s.Length));
        });
        Test("scroll: several undos without scrolling back lose nothing", () =>
        {
            var s = new ScrollStitcher();
            int at = 0;
            s.Add(View(0, 420));
            for (int i = 0; i < 6; i++) { at += 200; s.Add(View(at, 420)); }
            for (int i = 0; i < 4; i++) True(s.Undo());
            Equal(820, s.Length);
            foreach (int d in (int[])[30, 200, 150]) { at += d; s.Add(View(at, 420)); }
            Equal(-1, FirstDifference(s.Compose(), 0, 0, 820), "what was left is still there");
        });
        Test("scroll: regions of every small size", () =>
        {
            foreach (var (w, h) in ((int, int)[])[(1, 1), (3, 3), (20, 5), (300, 10), (300, 23), (300, 24), (7, 300), (48, 64)])
            {
                var s = new ScrollStitcher();
                foreach (int at in (int[])[0, 1, 4, 30]) s.Add(View(at, h).Crop(new PixelRect(0, 0, w, h)));
                Equal(w, s.Compose().Width, $"{w} × {h}");
            }
        });
        Test("scroll: horizontal", () =>
        {
            var s = new ScrollStitcher(horizontal: true);
            foreach (int at in (int[])[0, 100, 260, 330]) s.Add(View(at, 420).RotateCounterClockwise());
            var r = s.Compose().RotateClockwise();
            Equal(750, s.Length);
            Equal(-1, FirstDifference(r, 0, 0, 750));
        });
        Test("scroll: preview follows the view", () =>
        {
            var s = new ScrollStitcher();
            for (int at = 0; at <= 1800; at += 300) s.Add(View(at, 420));
            var p = s.Preview(140, 270)!;
            Equal(140, p.Image.Width); True(p.ViewStart >= 0 && p.ViewStart + p.ViewLength <= p.Image.Height + 1);
        });
    }
}
