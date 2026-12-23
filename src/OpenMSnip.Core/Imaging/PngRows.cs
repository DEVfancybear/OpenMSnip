using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using AwAUI;

namespace OpenMSnip.Core;

/// <summary>
/// Unpacks a PNG file row by row, so that nobody needs all rows at once: for a screenshot of a full screen they are as large as
/// the picture itself. Knows eight bits for each color, with or without opacity, and the rows in their order, which is what this
/// program and most others write.
/// </summary>
sealed class PngRows : IDisposable
{
    const int Head = 33, LargestSide = 1 << 16, HighestRatio = 1032;
    const uint Header = 0x49484452, Data = 0x49444154, Transparent = 0x74524E53, End = 0x49454E44;

    readonly ZLibStream _rows;
    byte[] _row, _above;

    public PixelSize Size { get; }
    /// <summary>Bytes of a pixel: red, green, blue and maybe the opacity.</summary>
    public int Channels { get; }

    PngRows(PixelSize size, int channels, Stream packed)
    {
        (Size, Channels) = (size, channels);
        _rows = new ZLibStream(packed, CompressionMode.Decompress);
        (_row, _above) = (new byte[size.Width * channels + 1], new byte[size.Width * channels + 1]);
    }

    /// <summary>Null for other formats and for rare kinds of PNG.</summary>
    /// <exception cref="IOException">The file ends too early.</exception>
    public static PngRows? Open(Stream file)
    {
        Span<byte> head = stackalloc byte[Head];
        file.ReadExactly(head);
        if (PngHeader.Size(head) is not { } size || Math.Max(size.Width, size.Height) > LargestSide) return null;
        if (BinaryPrimitives.ReadUInt32BigEndian(head[12..]) != Header || head[24..29] is not [8, 2 or 6, 0, 0, 0]) return null;
        int channels = head[25] == 6 ? 4 : 3;
        // A small damaged file must not ask for memory without limit.
        if (((long)size.Width * channels + 1) * size.Height > file.Length * HighestRatio) return null;
        var packed = new Pieces(file);
        return packed.Begin() ? new PngRows(size, channels, packed) : null;
    }

    /// <summary>The next row, which stays valid until the one after it is read.</summary>
    /// <exception cref="InvalidDataException">The file is damaged.</exception>
    public ReadOnlySpan<byte> Next()
    {
        (_row, _above) = (_above, _row);
        _rows.ReadExactly(_row);
        Restore(_row[0], _row.AsSpan(1), _above.AsSpan(1), Channels);
        return _row.AsSpan(1);
    }

    public void Dispose() => _rows.Dispose();

    /// <summary>A row holds only what differs from its neighbours to the left and above.</summary>
    static void Restore(byte filter, Span<byte> row, ReadOnlySpan<byte> above, int channels)
    {
        above = above[..row.Length];
        switch (filter)
        {
            case 0: return;
            case 1:
                for (int i = channels; i < row.Length; i++) row[i] += row[i - channels];
                return;
            case 2:
                int done = 0;
                for (; done <= row.Length - Vector<byte>.Count; done += Vector<byte>.Count) (new Vector<byte>(row[done..]) + new Vector<byte>(above[done..])).CopyTo(row[done..]);
                for (; done < row.Length; done++) row[done] += above[done];
                return;
            case 3:
                for (int i = 0; i < channels; i++) row[i] += (byte)(above[i] >> 1);
                for (int i = channels; i < row.Length; i++) row[i] += (byte)(row[i - channels] + above[i] >> 1);
                return;
            case 4:
                for (int i = 0; i < channels; i++) row[i] += above[i];
                for (int i = channels; i < row.Length; i++)
                {
                    int a = row[i - channels], b = above[i], c = above[i - channels], fromA = Math.Abs(b - c), fromB = Math.Abs(a - c), fromC = Math.Abs(a + b - c - c);
                    row[i] += (byte)(fromA <= fromB && fromA <= fromC ? a : fromB <= fromC ? b : c);
                }
                return;
            default: throw new InvalidDataException("Unknown filter");
        }
    }

    /// <summary>The packed picture, which a file holds in any number of pieces.</summary>
    sealed class Pieces(Stream file) : Stream
    {
        const int Check = 4;
        int _left;

        /// <summary>Goes to the first piece. False when there is none, or when one color of the picture means transparent.</summary>
        public bool Begin() => Next(skip: true);

        bool Next(bool skip)
        {
            Span<byte> head = stackalloc byte[8];
            while (true)
            {
                file.ReadExactly(head);
                uint length = BinaryPrimitives.ReadUInt32BigEndian(head), kind = BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
                if (length > int.MaxValue) throw new InvalidDataException("A piece is too long");
                if (kind == Data) { _left = (int)length; if (length > 0) return true; }
                else if (!skip || kind is Transparent or End) return false;
                file.Seek(length + Check, SeekOrigin.Current);
            }
        }

        public override int Read(Span<byte> buffer)
        {
            if (_left == 0) return 0;
            int n = file.Read(buffer[..Math.Min(buffer.Length, _left)]);
            if (n == 0) throw new EndOfStreamException();
            if ((_left -= n) == 0) { file.Seek(Check, SeekOrigin.Current); if (!Next(skip: false)) _left = 0; }
            return n;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
