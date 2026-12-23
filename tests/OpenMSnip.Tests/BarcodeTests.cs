using System.Diagnostics;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of the bar codes and square codes, with pictures that <see cref="BarcodeEncoder"/> draws.</summary>
static class BarcodeTests
{
    static string Read(Bitmap image) => string.Join('|', BarcodeReader.Decode(image).Select(c => c.Text).Order(StringComparer.Ordinal));

    /// <summary>Reads a code small, large, turned, blurred, with noise and with weak colors.</summary>
    static void Sturdy(string text, bool[,] m, float module, float tall)
    {
        var wrong = new List<string>();
        void Try(string what, Bitmap image)
        {
            var read = Read(image);
            if (read == text) return;
            wrong.Add($"{what}: {read}");
            if (Output is not null) { Directory.CreateDirectory(Output); PngCodec.Save(image, Path.Combine(Output, $"code-{text.Length}-{what}.png")); }
        }
        Try("upright", BarcodeEncoder.Draw(m, module, tall));
        Try("large", BarcodeEncoder.Draw(m, module * 2.5f, tall * 2.5f));
        Try("between the pixels", BarcodeEncoder.Draw(m, module * 1.27f, tall * 1.27f));
        foreach (float degrees in (float[])[90, 180, 270]) Try($"turned by {degrees}", BarcodeEncoder.Draw(m, module, tall, degrees));
        foreach (float degrees in (float[])[4, 17, 45, 68, 101, 200, 293, 340]) Try($"turned by {degrees}", BarcodeEncoder.Draw(m, module * 1.4f, tall * 1.4f, degrees));
        Try("blurred", BarcodeEncoder.Draw(m, module * 1.6f, tall * 1.6f, blur: 1));
        Try("noise", BarcodeEncoder.Draw(m, module * 1.6f, tall * 1.6f, noise: 45));
        Try("blurred, turned, weak and with noise", BarcodeEncoder.Draw(m, module * 2, tall * 2, 11, blur: 1, noise: 20, light: 210, dark: 60));
        Equal("", string.Join(" | ", wrong), text);
    }

    public static void Run()
    {
        Test("barcode: EAN-13, EAN-8, UPC-A and UPC-E", () =>
        {
            Equal("4006381333931", BarcodeEncoder.WithCheck("400638133393")); Equal("036000291452", BarcodeEncoder.WithCheck("03600029145")); Equal("96385074", BarcodeEncoder.WithCheck("9638507"));
            Sturdy("4006381333931", BarcodeEncoder.Ean("4006381333931"), 2, 50);
            Sturdy("96385074", BarcodeEncoder.Ean("96385074"), 2, 40);
            Sturdy("01234565", BarcodeEncoder.UpcE("01234565"), 2, 40);
            // Every first digit has its own sets.
            for (int i = 0; i < 10; i++) { var digits = BarcodeEncoder.WithCheck($"{i}9{(i * 7919 + 1234567890) % 10_000_000_000:0000000000}"); Equal(i == 0 ? digits[1..] : digits, Read(BarcodeEncoder.Draw(BarcodeEncoder.Ean(digits), 2, 50))); }
            foreach (var upc in (string[])["00123457", "01234531", "01234543", "01234557", "01278907", "11234562"])
            {
                // The long form tells the check digit.
                var d = upc[1..7];
                var expanded = upc[0] + d[5] switch { '0' or '1' or '2' => d[..2] + d[5] + "0000" + d[2..5], '3' => d[..3] + "00000" + d[3..5], '4' => d[..4] + "00000" + d[4], _ => d[..5] + "0000" + d[5] };
                var right = upc[..7] + BarcodeEncoder.WithCheck(expanded)[^1];
                Equal(right, Read(BarcodeEncoder.Draw(BarcodeEncoder.UpcE(right), 2, 40)), upc);
            }
            Equal("", Read(BarcodeEncoder.Draw(BarcodeEncoder.Ean("4006381333932"), 2, 50)), "a wrong check digit");
            Equal("4006381333931", Read(BarcodeEncoder.Draw(BarcodeEncoder.Ean("4006381333931"), 1, 30)), "one pixel per module");
        });
        Test("barcode: Code 128", () =>
        {
            Equal(107, LineCodes.Values.Length); True(LineCodes.Values.All(v => v.Sum(b => b) == 11 && (v[0] + v[2] + v[4]) % 2 == 0)); Equal(107, LineCodes.Values.Select(v => string.Concat(v)).Distinct().Count());
            Sturdy("OpenMSnip-0.3", BarcodeEncoder.Code128("OpenMSnip-0.3"), 2, 50);
            foreach (var text in (string[])["12345678", "AB12345678cd", "a", "tab\tand\u0001", "Größe 7", "{~}", " !\"#$%&'()*+,-./:;<=>?@[\\]^_`", "00", "x123456"]) Equal(text, Read(BarcodeEncoder.Draw(BarcodeEncoder.Code128(text), 2, 50)), text);
            Equal("OpenMSnip", Read(BarcodeEncoder.Draw(BarcodeEncoder.Code128("OpenMSnip"), 1, 24)), "one pixel per module");
        });
        Test("barcode: Code 39", () =>
        {
            Sturdy("MSNIP-39", BarcodeEncoder.Code39("MSNIP-39"), 2, 60);
            foreach (var text in (string[])["0123456789", "ABCDEFGHIJKLM", "NOPQRSTUVWXYZ", "-. $/+%", "A1"]) { Equal(text, Read(BarcodeEncoder.Draw(BarcodeEncoder.Code39(text), 2, 50)), text); Equal(text, Read(BarcodeEncoder.Draw(BarcodeEncoder.Code39(text, 2), 3, 50)), text + ", wide parts of two modules"); }
        });
        Test("barcode: Data Matrix", () =>
        {
            Sturdy("OpenMSnip 2026", BarcodeEncoder.DataMatrix("OpenMSnip 2026"), 3, 3);
            Equal("Tiếng Việt", Read(BarcodeEncoder.Draw(BarcodeEncoder.DataMatrix("Tiếng Việt"), 4)), "bytes"); Equal("inverted", Read(BarcodeEncoder.Draw(BarcodeEncoder.DataMatrix("inverted"), 4, inverted: true)));
            foreach (var s in DataMatrix.Shapes)
            {
                // Every size of the standard is filled to the end.
                var text = string.Concat(Enumerable.Range(0, s.Data - 1).Select(i => (char)('A' + (i * 7 + s.Rows) % 26)));
                var m = BarcodeEncoder.DataMatrix(text, s.Rows);
                Equal((s.Columns, s.Rows), (m.GetLength(0), m.GetLength(1)));
                Equal(text, Read(BarcodeEncoder.Draw(m, 3)), $"{s.Rows} × {s.Columns}");
                Equal(text, Read(BarcodeEncoder.Draw(m, 4, degrees: 12)), $"{s.Rows} × {s.Columns}, turned");
            }
            static string Bytes(params int[] bytes) => Read(BarcodeEncoder.Draw(BarcodeEncoder.DataMatrix([.. bytes]), 4));
            // C40: "A1b" is A, 1, shift to the third set, b. X12, Text and EDIFACT likewise.
            static int[] Triple(int a, int b, int c) => [(1600 * a + 40 * b + c + 1) / 256, (1600 * a + 40 * b + c + 1) % 256];
            Equal("A1b", Bytes([230, .. Triple(14, 5, 2), .. Triple(2, 0, 0), 254])[..3]); Equal("a!B", Bytes([239, .. Triple(14, 1, 0), .. Triple(2, 2, 0), 254])[..3]); Equal("A*1", Bytes([238, .. Triple(14, 1, 5), 254]));
            Equal("DATAA", Bytes([240, 0b000100_00, 0b0001_0101, 0b00_000001, 0b011111_00, 66])); Equal("01\u001dA", Bytes([232, 131, 232, 66]), "the signs of GS1");
        });
        Test("barcode: Aztec", () =>
        {
            Sturdy("OPENMSNIP AZTEC", BarcodeEncoder.Aztec("OPENMSNIP AZTEC"), 3, 3);
            Equal("Tiếng Việt, 2026!", Read(BarcodeEncoder.Draw(BarcodeEncoder.Aztec("Tiếng Việt, 2026!"), 4)), "bytes"); Equal("1234567890", Read(BarcodeEncoder.Draw(BarcodeEncoder.Aztec("1234567890"), 4, inverted: true)), "inverted digits");
            foreach (var (layers, compact) in (( int, bool)[])[(1, true), (2, true), (3, true), (4, true), (1, false), (2, false), (4, false), (5, false), (8, false), (9, false), (15, false), (22, false), (23, false), (32, false)])
            {
                var m = BarcodeEncoder.Aztec("LAYER", layers, compact);
                Equal(AztecCode.Size(!compact, layers), m.GetLength(0));
                Equal("LAYER", Read(BarcodeEncoder.Draw(m, 3)), $"{layers} layers, compact {compact}");
                Equal("LAYER", Read(BarcodeEncoder.Draw(m, 4, degrees: 23)), $"{layers} layers, compact {compact}, turned");
            }
            var bits = new List<bool>();
            void Put(int count, params int[] values) { foreach (int v in values) for (int i = count - 1; i >= 0; i--) bits.Add((v >> i & 1) != 0); }
            // "Ab" with small letters, a comma from the punctuation, digits, "@" and a capital in between.
            Put(5, 2, 28, 3, 28, 4, 0, 4, 30); Put(4, 3, 14); Put(5, 29, 20, 30, 27, 31, 5);
            Equal("AbC, 1@[D", Read(BarcodeEncoder.Draw(BarcodeEncoder.Aztec(bits), 4)));
        });
        Test("barcode: PDF417", () =>
        {
            // The sums of the pattern lists of the standard, calculated outside of this program.
            Equal("124f28ee9cde 7d572fcb702c 25625c51d785", string.Join(' ', Pdf417.Patterns.Select(p => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(string.Join(',', p))))[..12])));
            Equal("31111136 21514112, 51111125 12621221, 21111155 33611111", string.Join(", ", Pdf417.Patterns.Select(p => $"{p[0]} {p[928]}")));
            Sturdy("OPENMSNIP PDF", BarcodeEncoder.Pdf417("OPENMSNIP PDF"), 2, 2);
            Sturdy("Vé số 12/2026", BarcodeEncoder.Pdf417("Vé số 12/2026", 3, 3), 2, 2);
            foreach (int columns in (int[])[1, 2, 7, 12]) foreach (int level in (int[])[0, 1, 4]) Equal("ROWS AND COLUMNS", Read(BarcodeEncoder.Draw(BarcodeEncoder.Pdf417("ROWS AND COLUMNS", columns, level), 2)), $"{columns} columns, level {level}");
            foreach (var text in (string[])["000123456789012345678901234567890123456789012345678901234567890", "https://openmsnip.example/ticket?id=12345678", "abcdef"]) Equal(text, Read(BarcodeEncoder.Draw(BarcodeEncoder.Pdf417(text), 2)), text);
            // Small letters, digits, punctuation and shifts: "Ab1,(C".
            int[] v = [0, 27, 1, 28, 1, 13, 29, 23, 28, 2];
            Equal("Ab1,(C", Pdf417.Text([.. v.Chunk(2).Select(p => p[0] * 30 + p[1])]));
        });
        Test("barcode: codes that another program has made", () =>
        {
            // Rows of modules as hexadecimal numbers.
            static void Reads(string text, int columns, float tall, string rows)
            {
                var lines = rows.Split(' ');
                var m = new bool[columns, lines.Length];
                for (int y = 0; y < lines.Length; y++) for (int x = 0; x < columns; x++) m[x, y] = (Convert.ToInt32(lines[y][x / 4].ToString(), 16) >> (3 - x % 4) & 1) != 0;
                Equal(text, Read(BarcodeEncoder.Draw(m, 4, 4 * tall)));
                Equal(text, Read(BarcodeEncoder.Draw(m, 4, 4 * tall, degrees: 31)), "turned");
            }
            Reads("Hello", 103, 4, "ff547abc3d4f1ec9cf5787f452 ff547a843d1b164fcfd5c7f452 ff54757e3d3d18f2ca8787f452 ff54579e331991440af3c7f452 ff546b823f7b5e46ceb987f452 ff547af423859b05ef5f67f452");
            Reads("Hello", 12, 1, "aaa b6b c68 ed9 f10 f7f 982 cf7 f06 ae5 d6a fff");
            Reads("12345678901234567890", 32, 1, "aaaaaaaa c941e583 cc76804a c72b89e7 e916ad2c 8d37a3a3 b7d2bb82 ffffffff");
            Reads("Hello", 15, 1, "2576 74e4 304c fff8 d012 17d8 3456 d55a 1454 d7d0 5016 5ffe 8ee2 885e 841e");
            Reads("lower case text only", 37, 1, "f2aa26f6f0 917a5d2398 aaaaaaaaa8 1680575c88 f791b4aff0 4d16520b58 a7fd64e1f0 09ab49f680 6614f98b28 95c599dbc0 2c41ef7af8 00d9007fd8 fc1fffe7e8 4dc800a2d8 29dbfe84a0 ceba02d700 268afad7e8 08ca8a8ad0 "
                + "aaaaaaaaa8 945a8acf10 755afaf530 12aa02fd58 24bbfef5e0 424800c7d0 684ffff370 5962c51d10 317162c5a0 1f8ed07f88 f37bee4860 0cbdd6ee50 2ab5a9bf20 54380530c0 acece06d70 9bcc599718 aaaaaaaaa8 4b935fd150 ba11e9ea30");
        });
        Test("barcode: the bytes in a code become text in the code page that it names", () =>
        {
            foreach (var (page, bytes, text) in ((int, byte[], string)[])[
                (932, [0x93, 0xFA, 0x96, 0x7B], "日本"), (936, [0xC4, 0xE3, 0xBA, 0xC3], "你好"), (950, [0xA7, 0x41, 0xA6, 0x6E], "你好"), (949, [0xC7, 0xD1], "한"), (1250, [0xA3], "Ł"), (1251, [0xCF, 0xF0, 0xE8], "При"),
                (1252, [0x80, 0xE9], "€é"), (28591, [0xE9, 0x41], "éA"), (28592, [0xA3, 0xB1], "Łą"), (28605, [0xA4], "€"), (65001, [0xE1, 0xBA, 0xA1], "ạ"), (20127, [0x41], "A"), (932, [], "")])
                Equal(text, CodeText.Decode(bytes, page), $"code page {page}");
            Equal("é", CodeText.Decode([0xE9], 12345), "one that Windows does not have");
            // Without a name it is UTF-8 when it can be.
            Equal("Việt", CodeText.Decode("Việt"u8, null)); Equal("é!", CodeText.Decode([0xE9, 0x21], null)); Equal("日本", CodeText.Decode([0x93, 0xFA, 0x96, 0x7B], null, 932));
            foreach (var (number, page) in ((int, int?)[])[(3, 28591), (4, 28592), (17, 28605), (20, 932), (22, 1251), (26, 65001), (14, null), (899, null)]) Equal(page, CodeText.ForEci(number), $"number {number}");
        });
        Test("barcode: damaged codes are repaired or refused", () =>
        {
            var random = new Random(3);
            foreach (var (text, m) in ((string, bool[,])[])[("DAMAGED TEXT", BarcodeEncoder.DataMatrix("DAMAGED TEXT")), ("DAMAGED TEXT", BarcodeEncoder.Aztec("DAMAGED TEXT", 3))])
            {
                int n = m.GetLength(0);
                // A spot covers a corner of the data.
                for (int y = n - 5; y < n - 2; y++) for (int x = n - 5; x < n - 2; x++) m[x, y] = false;
                Equal(text, Read(BarcodeEncoder.Draw(m, 4)), "a spot");
                for (int y = 1; y < n - 1; y++) for (int x = 1; x < n - 1; x++) if (Math.Max(Math.Abs(x - n / 2), Math.Abs(y - n / 2)) > 6) m[x, y] = random.Next(2) == 0;
                Equal("", Read(BarcodeEncoder.Draw(m, 4)), "only noise in the data");
            }
            var pdf = BarcodeEncoder.Pdf417("DAMAGED TEXT", 4, 3);
            for (int y = 6; y < 12; y++) for (int x = 40; x < 90; x++) pdf[x, y] = false;
            Equal("DAMAGED TEXT", Read(BarcodeEncoder.Draw(pdf, 3)), "a spot on a PDF417");
        });
        Test("barcode: several codes in one picture, and where they are", () =>
        {
            Bitmap[] parts = [BarcodeEncoder.Draw(BarcodeEncoder.Ean("4006381333931"), 2, 60), QrEncoder.Draw(QrEncoder.Encode("https://example.org/"), 4), BarcodeEncoder.Draw(BarcodeEncoder.DataMatrix("matrix"), 4), BarcodeEncoder.Draw(BarcodeEncoder.Aztec("AZTEC"), 4), BarcodeEncoder.Draw(BarcodeEncoder.Pdf417("PDF"), 2), BarcodeEncoder.Draw(BarcodeEncoder.Code128("bars"), 2, 40)];
            var at = new Point[parts.Length];
            var all = Pixels.Render(new PixelSize(900, 700), 1, dc =>
            {
                float x = 20, y = 20, row = 0;
                foreach (var (i, p) in parts.Index())
                {
                    if (x + p.Width > 880) (x, y, row) = (20, y + row + 20, 0);
                    dc.DrawImage(p, new Rect(x, y, p.Width, p.Height));
                    at[i] = new Point(x + p.Width / 2f, y + p.Height / 2f);
                    (x, row) = (x + p.Width + 20, MathF.Max(row, p.Height));
                }
                TextRendering.Layout("Six codes and a line of text", 18, Color.Black).Paint(dc, new Point(20, 660));
            }, Color.White);
            if (Output is not null) { Directory.CreateDirectory(Output); PngCodec.Save(all, Path.Combine(Output, "codes.png")); }
            var found = BarcodeReader.Decode(all);
            Equal("4006381333931|AZTEC|PDF|bars|https://example.org/|matrix", string.Join('|', found.Select(c => c.Text).Order(StringComparer.Ordinal)));
            foreach (var (text, i) in ((string, int)[])[("4006381333931", 0), ("https://example.org/", 1), ("matrix", 2), ("AZTEC", 3), ("PDF", 4), ("bars", 5)])
            {
                var center = found.First(c => c.Text == text).Bounds.Center;
                True(Geometry.Distance(center, at[i]) < 12, $"{text} is at {center} and not at {at[i]}");
            }
        });
        Test("barcode: a whole screen of noise takes no long time, and a code in it is found", () =>
        {
            using var code = BarcodeEncoder.Draw(BarcodeEncoder.Aztec("IN THE NOISE"), 4);
            foreach (int size in (int[])[1, 3])
            {
                var random = new Random(size);
                var spots = new byte[2560 / size + 1, 1440 / size + 1];
                for (int y = 0; y < spots.GetLength(1); y++) for (int x = 0; x < spots.GetLength(0); x++) spots[x, y] = (byte)(random.Next(2) * 255);
                using var image = Paint(2560, 1440, (x, y) => x >= 900 && y >= 500 && x < 900 + code.Width && y < 500 + code.Height ? code.GetRow(y - 500)[(x - 900) * 4] : spots[x / size, y / size]);
                long start = Stopwatch.GetTimestamp();
                Equal("IN THE NOISE", Read(image));
                True(Stopwatch.GetElapsedTime(start).TotalSeconds < 15, $"{Stopwatch.GetElapsedTime(start).TotalSeconds:0.0} s for spots of {size}");
            }
        });
        Test("barcode: text, patterns and noise give no codes", () =>
        {
            foreach (var (name, image) in Ordinary()) Equal("", Read(image), name);
        });
    }

    /// <summary>Pictures without a code: small text, stripes, grids, frames and noise.</summary>
    static IEnumerable<(string Name, Bitmap Image)> Ordinary()
    {
        const string words = "The new version starts faster and uses less memory. IIII llll |||| 1111 ==== #### 0101010101 HIHIHIH mmmm wwww; for (int i = 0; i < 10; i++) { total += items[i]; } ";
        foreach (float size in (float[])[9, 12, 17]) yield return ($"text of {size}", Pixels.Render(new PixelSize(900, 600), 1, dc => { for (int y = 0; y * (size + 6) < 600; y++) TextRendering.Layout(string.Concat(Enumerable.Repeat(words[(y * 7 % 90)..], 3)), size, Color.Black).Paint(dc, new Point(8, y * (size + 6))); }, Color.White));
        foreach (int step in (int[])[1, 2, 3, 5]) { yield return ($"stripes of {step}", Paint(500, 400, (x, y) => x / step % 2 * 255)); yield return ($"a grid of {step}", Paint(400, 400, (x, y) => (x / step + y / step) % 2 * 255)); yield return ($"waves of {step}", Paint(500, 300, (x, y) => (int)(127 + 127 * Math.Sin(x * x / (900.0 * step))))); }
        yield return ("rings", Paint(400, 400, (x, y) => (int)Math.Sqrt((x - 200) * (x - 200) + (y - 200) * (y - 200)) / 4 % 2 * 255));
        yield return ("square rings", Paint(400, 400, (x, y) => Math.Max(Math.Abs(x - 200), Math.Abs(y - 200)) / 5 % 2 * 255));
        for (int seed = 1; seed <= 6; seed++)
        {
            var random = new Random(seed);
            yield return ("noise", Paint(500, 400, (_, _) => random.Next(256)));
            // Blocks of four pixels look like modules, and bars of random widths like a bar code.
            var blocks = new bool[125, 100];
            for (int i = 0; i < blocks.Length; i++) blocks[i % 125, i / 125] = random.Next(2) == 0;
            yield return ("blocks", Paint(500, 400, (x, y) => blocks[x / 4, y / 4] ? 0 : 255));
            yield return ("bars", Paint(500, 400, (x, y) => blocks[x / 4, y / 80] ? 0 : 255));
        }
        yield return ("frames", Pixels.Render(new PixelSize(900, 600), 1, dc => { for (int i = 0; i < 60; i++) dc.StrokeRoundRect(new RoundRect(new Rect(10 + i % 10 * 88, 10 + i / 10 * 98, 30 + i, 20 + i), i % 7), Color.Black, new Stroke(1 + i % 4)); }, Color.White));
    }

    static Bitmap Paint(int width, int height, Func<int, int, int> gray)
    {
        var image = new Bitmap(new PixelSize(width, height), PixelFormat.Bgra8888);
        for (int y = 0; y < height; y++) { var row = image.GetRow(y); for (int x = 0; x < width; x++) { row[x * 4] = row[x * 4 + 1] = row[x * 4 + 2] = (byte)gray(x, y); row[x * 4 + 3] = 255; } }
        return image;
    }
}
