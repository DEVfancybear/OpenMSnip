using AwAUI;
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

    public static void Run() => LiveTextTests();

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
