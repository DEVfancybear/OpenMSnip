using AwAUI;
using AwAUI.Graphics;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of everything that works on recognized text.</summary>
static class RecognitionTests
{
    /// <summary>A line whose words are ten units wide per character, with one empty character between them.</summary>
    static OcrLine Line(string text, float x, float y, float height = 16)
    {
        var words = new List<OcrWord>();
        for (int i = 0; i < text.Length;)
        {
            if (text[i] == ' ') { i++; continue; }
            int from = i;
            while (i < text.Length && text[i] != ' ') i++;
            words.Add(new OcrWord(text[from..i], new Rect(x + from * 10, y, (i - from) * 10, height)));
        }
        return new OcrLine(words, words.Select(w => w.Bounds).Aggregate(OcrText.Union));
    }

    static OcrPage Page(params OcrLine[] lines) => new([.. lines], 600, 400);

    public static void Run() { LiveTextTests(); TableTests(); }

    static void TableTests()
    {
        static string Table(params OcrLine[] lines) => OcrTable.Find(Page(lines)) is { } t ? string.Join('/', t.Rows.Select(r => string.Join('|', r))) : "none";
        // Three columns like in a price list: names on the left, numbers that end at the same place.
        static IEnumerable<OcrLine> Row(float y, string name, string count, string price)
        {
            yield return Line(name, 10, y);
            if (count.Length > 0) yield return Line(count, 200 - count.Length * 10, y);
            yield return Line(price, 330 - price.Length * 10, y);
        }
        Test("table: found between other text, also with numbers that stand on the right", () =>
        {
            OcrLine[] list = [.. Row(80, "Name", "Count", "Price"), .. Row(110, "Apple", "5", "1.20"), .. Row(140, "Pear tree", "12000", "13.75"), .. Row(170, "Fig", "77", "9.99")];
            const string expected = "Name|Count|Price/Apple|5|1.20/Pear tree|12000|13.75/Fig|77|9.99";
            Equal(expected, Table(list)); Equal(expected, Table([Line("A title above the table", 10, 0), Line("and one more line of text", 10, 30), .. list, Line("Some words that follow the table", 10, 220)]));
            Equal(expected, Table([Line("Far above", 10, -400), Line("other", 300, -400), .. list]), "a row far away does not belong to it");
        });
        Test("table: one line for a whole row, wide titles and rows with one cell", () =>
        {
            Equal("ab cd|ef|gh/i|jk l|m", Table(Line("ab cd      ef      gh", 0, 0), Line("i          jk l    m", 0, 30)));
            // The title over two columns does not join them.
            Equal("Fruit|Both numbers|/Apple|5|1.20/Pear|7|2.40/Fig|8|3.10", Table([Line("Fruit", 10, 0), Line("Both numbers", 180, 0), .. Row(30, "Apple", "5", "1.20"), .. Row(60, "Pear", "7", "2.40"), .. Row(90, "Fig", "8", "3.10")]));
            Equal("Apple|5|1.20/Fruit||/Pear|7|2.40", Table([.. Row(0, "Apple", "5", "1.20"), Line("Fruit", 10, 30), .. Row(60, "Pear", "7", "2.40")]));
        });
        Test("table: ordinary text is no table", () =>
        {
            Equal("none", Table(Line("just some words", 0, 0), Line("and more words here", 0, 30), Line("end", 0, 60))); Equal("none", Table(Line("one      row", 0, 0))); Equal("none", Table());
            // Two columns of a newspaper.
            Equal("none", Table([.. Enumerable.Range(0, 8).SelectMany(i => (OcrLine[])[Line("words of the left column " + i, 0, i * 24), Line("words of the right column", 310, i * 24)])]));
            Equal("none", Table(Line("a     b", 0, 0), Line("c", 0, 200), Line("d     e", 0, 400)), "rows that are far apart");
        });
        Test("table: empty cells are named, so that single characters can be read again", () =>
        {
            var table = OcrTable.Find(Page([.. Row(0, "Apple", "15", "1.20"), .. Row(30, "Pear", "", "2.40"), .. Row(60, "Fig", "18", "3.10")]))!;
            var cell = table.Empty.Single(); True(cell.X < 180 && cell.X > 60 && cell.Right > 200 && cell.Right < 290 && cell.Y < 30 && cell.Bottom > 46, cell.ToString());
            using var image = Pixels.Render(new PixelSize(100, 40), 1, dc => TextRendering.Layout("7", 16, Color.Black).Paint(dc, new Point(60, 8)), Color.White);
            True(OcrTable.HasInk(image, new PixelRect(50, 0, 50, 40))); True(!OcrTable.HasInk(image, new PixelRect(0, 0, 50, 40)));
        });
    }

    static void LiveTextTests()
    {
        var page = Page(Line("aaaa bbbb, cccc", 0, 0), Line("dddd", 200, 1), Line("(see www.example.com/a?b=1).", 0, 40), Line("mail to me@example.com", 0, 80), Line("ratio 1:2 a@b https://nodot", 0, 120));
        var text = new LiveText(page, [new QrCode("https://awaui.dev/", new Rect(400, 200, 80, 80)), new QrCode("plain", new Rect(500, 200, 80, 80))]);
        Test("live text: a point finds the character, near text counts, empty places do not", () =>
        {
            Equal(new LivePosition(0, 0), text.At(new Point(2, 8))); Equal(new LivePosition(0, 1), text.At(new Point(12, 8))); Equal(new LivePosition(0, 1), text.At(new Point(8, 8)));
            Equal(null, text.At(new Point(170, 8))); Equal(new LivePosition(0, 15), text.At(new Point(153, 8), 4)); Equal(null, text.At(new Point(100, 300)));
            Equal(text.Start, text.Nearest(new Point(300, -30))); Equal(text.End, text.Nearest(new Point(0, 390))); Equal(new LivePosition(1, 0), text.Nearest(new Point(190, 8)));
            Equal(new LiveText(Page(), []).Nearest(new Point(5, 5)), default);
        });
        Test("live text: words, rows and the text between two places", () =>
        {
            var (from, to) = text.Word(new(0, 6)); Equal("bbbb", text.Text(from, to));
            (from, to) = text.Word(new(0, 9)); Equal(",", text.Text(from, to), "a comma stands alone");
            (from, to) = text.Row(new(1, 2)); Equal("aaaa bbbb, cccc dddd", text.Text(from, to), "the pieces of one row");
            Equal("a bb", text.Text(new(0, 3), new(0, 7))); Equal("a bb", text.Text(new(0, 7), new(0, 3)), "backwards"); Equal("cccc dddd\n(see", text.Text(new(0, 11), new(2, 4)));
            var boxes = text.Boxes(new(0, 5), new(0, 9)).Single(); Near(50, boxes.X, 0.5); Near(94.4, boxes.Right, 0.5);
            Equal(3, text.Boxes(new(0, 5), new(2, 4)).Count());
        });
        Test("live text: Vietnamese, Japanese and Emoji are cut between characters", () =>
        {
            var t = new LiveText(Page(Line("Tiếng Việt 日本語です 😀x", 0, 0)), []);
            var (from, to) = t.Word(new(0, 1)); Equal("Tiếng", t.Text(from, to)); (from, to) = t.Word(new(0, 12)); Equal("日本語です", t.Text(from, to));
            (from, to) = t.Word(new(0, 16)); Equal("😀", t.Text(from, to)); for (int x = 160; x < 200; x++) True(t.At(new Point(x, 5)) is not { Char: 17 }, "between the halves of a character");
        });
        Test("live text: web and mail addresses and codes are links, other text is not", () =>
        {
            Equal("Code https://awaui.dev/ > https://awaui.dev/; Code plain > ; Web www.example.com/a?b=1 > https://www.example.com/a?b=1; Mail me@example.com > mailto:me@example.com", string.Join("; ", text.Links.Select(l => $"{l.Kind} {l.Text} > {l.Target}")));
            Equal("www.example.com/a?b=1", text.LinkAt(new Point(100, 48))?.Text); Equal(null, text.LinkAt(new Point(20, 48))); Equal("plain", text.LinkAt(new Point(540, 240))?.Text);
        });
    }
}
