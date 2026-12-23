using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Small pictures are read without the whole ones, and what is left of finished work goes back to Windows.</summary>
public static class MemoryTests
{
    /// <summary>Fine lines, soft colors and, if wanted, places that can be seen through.</summary>
    static byte[] Colors(int width, int height, bool clear)
    {
        var result = new byte[width * height * 4];
        for (int y = 0, i = 0; y < height; y++)
            for (int x = 0; x < width; x++, i += 4)
                (result[i], result[i + 1], result[i + 2], result[i + 3]) = ((byte)(x % 7 == 0 ? 20 : 235), (byte)(y % 9 == 0 ? 0 : x * 255 / width), (byte)(x * 13 + y * 5), (byte)(clear ? Math.Min(255, (x + y) * 300 / (width + height)) : 255));
        return result;
    }

    static void Piece(Stream file, string kind, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length); file.Write(number);
        byte[] all = [.. System.Text.Encoding.ASCII.GetBytes(kind), .. data];
        file.Write(all);
        BinaryPrimitives.WriteUInt32BigEndian(number, Check(all)); file.Write(number);
    }

    static uint Check(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in data) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1; }
        return ~c;
    }

    /// <summary>A PNG file whose rows use all five filters in turn, in pieces of any length.</summary>
    static byte[] Png(byte[] rgba, int width, int height, int channels, int piece = 1000, byte interlace = 0, string? extra = null)
    {
        int stride = width * channels;
        var rows = new MemoryStream();
        byte[] row = new byte[stride], above = new byte[stride];
        using (var zip = new ZLibStream(rows, CompressionLevel.Fastest, leaveOpen: true))
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++) rgba.AsSpan((y * width + x) * 4, channels).CopyTo(row.AsSpan(x * channels));
                int filter = y % 5;
                var packed = new byte[stride + 1];
                packed[0] = (byte)filter;
                for (int i = 0; i < stride; i++)
                {
                    int a = i < channels ? 0 : row[i - channels], b = above[i], c = i < channels ? 0 : above[i - channels], p = a + b - c;
                    int guess = Math.Abs(p - a) <= Math.Abs(p - b) && Math.Abs(p - a) <= Math.Abs(p - c) ? a : Math.Abs(p - b) <= Math.Abs(p - c) ? b : c;
                    packed[i + 1] = (byte)(row[i] - filter switch { 1 => a, 2 => b, 3 => (a + b) / 2, 4 => guess, _ => 0 });
                }
                zip.Write(packed);
                (row, above) = (above, row);
            }
        var file = new MemoryStream();
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width); BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9], head[12]) = (8, (byte)(channels == 4 ? 6 : 2), interlace);
        Piece(file, "IHDR", head); Piece(file, "tEXt", "Title\0A test"u8);
        if (extra is not null) Piece(file, extra, new byte[6]);
        var data = rows.ToArray();
        for (int at = 0; at < data.Length; at += piece) { Piece(file, "IDAT", data.AsSpan(at, Math.Min(piece, data.Length - at))); if (at == 0) Piece(file, "IDAT", []); }
        Piece(file, "IEND", []);
        return file.ToArray();
    }

    static void WithFile(byte[] content, Action<string> action)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, content);
        try { action(path); } finally { File.Delete(path); }
    }

    public static async Task RunAsync()
    {
        Test("memory: a small picture that is read row by row is the same as the whole one made smaller", () =>
        {
            foreach (var (width, height, longest) in ((int, int, int)[])[(640, 400, 320), (613, 407, 96), (321, 200, 320), (1000, 3, 90), (3, 1000, 90), (330, 330, 7)])
                foreach (int channels in (int[])[3, 4])
                    WithFile(Png(Colors(width, height, channels == 4), width, height, channels, piece: width * 3 / 2), path =>
                    {
                        var what = $"{width} × {height} to {longest}, {channels} channels";
                        using var whole = ImageDecoder.Decode(File.ReadAllBytes(path));
                        float scale = (float)longest / Math.Max(width, height);
                        using var expected = whole.Reduce(Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)));
                        var (small, size) = SmallPng.Read(path, longest) ?? throw new AssertException("not read: " + what);
                        using var _ = small;
                        Equal(new PixelSize(width, height), size, what); Equal(expected.Size, small.Size, what);
                        // Reading into the usual bitmap rounds the colors of half transparent pixels once more.
                        int limit = channels == 4 ? 2 : 1, most = 0;
                        byte[] a = expected.StraightBgra(), b = small.StraightBgra();
                        for (int i = 0; i < a.Length; i += 4)
                        {
                            True(Math.Abs(a[i + 3] - b[i + 3]) <= 1, $"opacity of {what}");
                            for (int c = 0; c < 3; c++) most = Math.Max(most, Math.Abs(a[i + c] - b[i + c]) * a[i + 3] / 255);
                        }
                        True(most <= limit, $"{what}: off by {most}");
                    });
        });
        Test("memory: files that need the usual way are left to it", () =>
        {
            var colors = Colors(400, 300, clear: false);
            var good = Png(colors, 400, 300, 3);
            WithFile(good, path => { using var read = SmallPng.Read(path, 100)?.Picture; Equal(new PixelSize(100, 75), read!.Size); True(SmallPng.Read(path, 400) is null, "it is small already"); });
            foreach (var (what, content) in ((string, byte[])[])[("interlaced", Png(colors, 400, 300, 3, interlace: 1)), ("one color is transparent", Png(colors, 400, 300, 3, extra: "tRNS")), ("half of the file", good[..(good.Length / 2)]),
                ("nothing but the head", good[..40]), ("empty", []), ("another format", [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[500]]), ("a filter that does not exist", Spoiled(400, 300))])
                WithFile(content, path => True(SmallPng.Read(path, 100) is null, what));
            True(SmallPng.Read(Path.Combine(Path.GetTempPath(), "missing.png"), 100) is null, "missing"); True(SmallPng.Read("", 100) is null, "no path");
        });
        Test("memory: whole pictures are read and written exactly as AwAUI does it, without its garbage", () =>
        {
            foreach (var (width, height) in ((int, int)[])[(613, 407), (64, 5), (1, 1), (3, 200), (1280, 720)])
                foreach (int channels in (int[])[3, 4])
                {
                    var what = $"{width} × {height}, {channels} channels";
                    var file = Png(Colors(width, height, clear: channels == 4), width, height, channels, piece: 777);
                    using var expected = ImageDecoder.Decode(file);
                    using var read = PngReader.Read(new MemoryStream(file)) ?? throw new AssertException("not read: " + what);
                    Equal(expected.Size, read.Size, what); True(expected.ToRgbaUnpremultiplied().AsSpan().SequenceEqual(read.ToRgbaUnpremultiplied()), "colors of " + what);
                    // Pictures have blue first or red first.
                    foreach (var picture in (Bitmap[])[expected, read])
                    {
                        byte[] ours = PngWriter.Encode(picture), theirs = PngCodec.Encode(picture);
                        using var back = ImageDecoder.Decode(ours);
                        True(picture.ToRgbaUnpremultiplied().AsSpan().SequenceEqual(back.ToRgbaUnpremultiplied()), "written: " + what);
                        True(ours.Length <= theirs.Length + theirs.Length / 100 + 64, $"{what}: {ours.Length} bytes instead of {theirs.Length}");
                    }
                }
            using var screen = new Bitmap(new PixelSize(1920, 1080), PixelFormat.Bgra8888);
            for (int y = 0; y < screen.Height; y++) { var row = screen.GetRow(y); for (int i = 0; i < row.Length; i++) row[i] = (byte)(i % 4 == 3 ? 255 : i / 64 * 7 + y / 30 * 11); }
            var png = PngWriter.Encode(screen);
            long before = GC.GetAllocatedBytesForCurrentThread(); PngWriter.Encode(screen); long written = GC.GetAllocatedBytesForCurrentThread() - before;
            True(written < 1_000_000 + 3 * png.Length, $"{written} bytes to write {png.Length}");
            before = GC.GetAllocatedBytesForCurrentThread(); PngReader.Read(new MemoryStream(png))!.Dispose(); long used = GC.GetAllocatedBytesForCurrentThread() - before;
            True(used < 200_000, $"{used} bytes to read");
        });
        Test("memory: a small damaged file cannot ask for a huge picture", () =>
        {
            var file = Png(Colors(400, 300, clear: false), 400, 300, 3);
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(16), 60_000); BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(20), 60_000);
            True(PngReader.Read(new MemoryStream(file)) is null);
            True(PngReader.Read(new MemoryStream(file[..200])) is null, "cut off"); True(PngReader.Read(new MemoryStream([])) is null, "empty"); True(PngReader.Read("missing.png") is null, "missing");
        });
        Test("memory: a card needs little more memory than its small picture", () => WithFile(Png(Colors(1920, 1080, clear: false), 1920, 1080, 4, piece: 8192), path =>
        {
            SmallPng.Read(path, 320)?.Picture.Dispose();
            long before = GC.GetAllocatedBytesForCurrentThread();
            using var small = SmallPng.Read(path, 320)?.Picture;
            long used = GC.GetAllocatedBytesForCurrentThread() - before;
            True(small is not null && used < 400_000, $"{used} bytes for a picture of {1920 * 1080 * 4}");
        }));
        await TestAsync("memory: pictures of every kind get a card, and the size of the whole one is known", async () =>
        {
            using var picture = Pixels.Render(new PixelSize(800, 500), 1, dc => dc.FillRect(new Rect(0, 0, 400, 500), Color.Parse("#0c6ef3")), Color.White);
            foreach (var format in (ExportFormat[])[ExportFormat.Png, ExportFormat.Jpeg])
            {
                var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + (format == ExportFormat.Png ? ".png" : ".jpg"));
                await File.WriteAllBytesAsync(path, await PictureCodecs.EncodeAsync(picture, format));
                try
                {
                    var (small, whole) = await PictureCodecs.LoadSmallAsync(path, 200) ?? throw new AssertException($"{format} was not read");
                    Equal(new PixelSize(800, 500), whole); Equal(new PixelSize(200, 125), small.Size);
                    var (left, right) = (small.Sample(40, 60), small.Sample(160, 60)); True(left.B > 200 && left.R < 40 && right.R > 240, $"{format}: {left} {right}");
                    small.Dispose();
                    var (same, _) = await PictureCodecs.LoadSmallAsync(path, 800) ?? throw new AssertException("not read"); Equal(new PixelSize(800, 500), same.Size); same.Dispose();
                }
                finally { File.Delete(path); }
            }
            using var thin = new Bitmap(new PixelSize(1500, 3), PixelFormat.Bgra8888);
            var line = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".jpg");
            await File.WriteAllBytesAsync(line, await PictureCodecs.EncodeAsync(thin, ExportFormat.Jpeg));
            try { var (small, _) = await PictureCodecs.LoadSmallAsync(line, 90) ?? throw new AssertException("not read"); Equal(new PixelSize(90, 1), small.Size, "a thin line"); small.Dispose(); }
            finally { File.Delete(line); }
            True(await PictureCodecs.LoadSmallAsync(Path.Combine(Path.GetTempPath(), "missing.png"), 100) is null);
        });
        await TestAsync("memory: what finished work has left goes back to Windows", async () =>
        {
            async Task Settled(int rounds) { for (int i = 0; i < 200 && Housekeeping.Rounds == rounds; i++) await Task.Delay(50); True(Housekeeping.Rounds > rounds, "memory was given back"); }
            int rounds = Housekeeping.Rounds; Housekeeping.WindowClosed(); await Settled(rounds);
            // Not compared with the time before: encoders that earlier tests have used end when they want, and give back tens of megabytes too.
            Leave();
            long full = Win32.PrivateBytes();
            rounds = Housekeeping.Rounds; Housekeeping.WorkEnded(); await Settled(rounds);
            long after = Win32.PrivateBytes(), empty = GC.GetGCMemoryInfo(GCKind.Any).FragmentedBytes;
            True(full - after > 120 << 20, $"{full - after >> 20} of {full >> 20} MB went back"); True(empty < 16 << 20, $"{empty >> 20} MB are empty and still in use");
            // Work that needed little is not worth it.
            rounds = Housekeeping.Rounds; Housekeeping.WorkEnded(); await Task.Delay(Housekeeping.Rest + 700); Equal(rounds, Housekeeping.Rounds, "rounds");
        });
    }

    /// <summary>Stays in its place until the finalizer has run, as the buffers of files and encoders do.</summary>
    sealed class Held
    {
        readonly GCHandle _place = GCHandle.Alloc(new byte[Small], GCHandleType.Pinned);
        ~Held() => _place.Free();
    }

    const int Small = 20_000;

    /// <summary>Some 190 MB that nobody needs any more: arrays as large as the screen, and small ones with a held one in every 4 MB.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Leave()
    {
        // Together until the end, or the collector finds the first ones while the last are made.
        var all = new List<object>();
        for (int i = 0; i < 12; i++) { var screen = new byte[1920 * 1080 * 4]; screen.AsSpan().Fill(1); all.Add(screen); }
        for (int i = 0; i < 24; i++) { all.Add(new Held()); for (int k = 0; k < (4 << 20) / Small; k++) all.Add(new byte[Small]); }
        GC.KeepAlive(all);
    }

    static byte[] Spoiled(int width, int height)
    {
        var rows = new MemoryStream();
        using (var zip = new ZLibStream(rows, CompressionLevel.Fastest, leaveOpen: true)) for (int y = 0; y < height; y++) { zip.WriteByte(9); zip.Write(new byte[width * 3]); }
        var file = new MemoryStream(Png(Colors(width, height, clear: false), width, height, 3)[..33]) { Position = 0 };
        var all = new MemoryStream(); file.CopyTo(all);
        Piece(all, "IDAT", rows.ToArray()); Piece(all, "IEND", []);
        return all.ToArray();
    }
}
