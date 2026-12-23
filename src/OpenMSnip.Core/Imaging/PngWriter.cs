using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using AwAUI.Graphics;

namespace OpenMSnip.Core;

/// <summary>
/// Writes a picture as a PNG file, packing each row at once. The encoder of AwAUI makes the same rows, but holds all of them several
/// times: more than 40 MB for a screenshot of a full screen.
/// </summary>
public static class PngWriter
{
    const int Pixel = 4, Filters = 5, Together = 1 << 16;

    public static byte[] Encode(Bitmap image)
    {
        int length = image.Width * Pixel;
        // An empty pixel in front stands for the neighbour of the first one.
        byte[] row = new byte[Pixel + length], above = new byte[Pixel + length];
        byte[] best = new byte[1 + length], other = new byte[1 + length];
        var file = new PngFile(image.Width, image.Height);
        using (var zip = new ZLibStream(file, CompressionLevel.Optimal, leaveOpen: true))
        // Row by row the packed file would be larger, because each piece is looked through on its own.
        using (var pack = new BufferedStream(zip, Together))
            for (int y = 0; y < image.Height; y++)
            {
                image.StraightRgba(y, MemoryMarshal.Cast<byte, uint>(row.AsSpan(Pixel)));
                long least = long.MaxValue;
                for (int filter = 0; filter < Filters; filter++)
                {
                    long sum = Differences(filter, row, above, other.AsSpan(1));
                    if (sum >= least) continue;
                    (least, other[0]) = (sum, (byte)filter);
                    (best, other) = (other, best);
                }
                pack.Write(best);
                (row, above) = (above, row);
            }
        return file.Finish();
    }

    /// <summary>What is left of a row without what its neighbours tell about it. The row with the smallest sum packs best.</summary>
    static long Differences(int filter, ReadOnlySpan<byte> row, ReadOnlySpan<byte> above, Span<byte> to)
    {
        long sum = 0;
        int i = 0;
        for (; i <= to.Length - Vector<byte>.Count; i += Vector<byte>.Count)
        {
            var left = new Vector<byte>(row[i..]);
            var up = new Vector<byte>(above[(i + Pixel)..]);
            var d = new Vector<byte>(row[(i + Pixel)..]) - filter switch
            {
                0 => Vector<byte>.Zero,
                1 => left,
                2 => up,
                3 => (left & up) + (Vector.ShiftRightLogical(left ^ up, 1) & new Vector<byte>(0x7F)),
                _ => Nearest(left, up, new Vector<byte>(above[i..])),
            };
            d.CopyTo(to[i..]);
            Vector.Widen(Vector.Min(d, Vector<byte>.Zero - d), out var low, out var high);
            sum += Vector.Sum(low + high);
        }
        for (; i < to.Length; i++)
        {
            int left = row[i], up = above[i + Pixel], corner = above[i];
            byte d = (byte)(row[i + Pixel] - filter switch { 0 => 0, 1 => left, 2 => up, 3 => left + up >> 1, _ => Nearest(left, up, corner) });
            to[i] = d;
            sum += Math.Min(d, (byte)-d);
        }
        return sum;
    }

    /// <summary>The neighbour that is closest to left + up - corner.</summary>
    static int Nearest(int left, int up, int corner)
    {
        int fromLeft = Math.Abs(up - corner), fromUp = Math.Abs(left - corner), fromCorner = Math.Abs(left + up - corner - corner);
        return fromLeft <= fromUp && fromLeft <= fromCorner ? left : fromUp <= fromCorner ? up : corner;
    }

    static Vector<byte> Nearest(Vector<byte> left, Vector<byte> up, Vector<byte> corner)
    {
        Vector.Widen(left, out var left0, out var left1);
        Vector.Widen(up, out var up0, out var up1);
        Vector.Widen(corner, out var corner0, out var corner1);
        return Vector.Narrow(Half(left0, up0, corner0), Half(left1, up1, corner1));

        static Vector<ushort> Half(Vector<ushort> a, Vector<ushort> b, Vector<ushort> c)
        {
            Vector<short> l = Vector.AsVectorInt16(a), u = Vector.AsVectorInt16(b), k = Vector.AsVectorInt16(c);
            Vector<short> fromLeft = Vector.Abs(u - k), fromUp = Vector.Abs(l - k), fromCorner = Vector.Abs(l + u - k - k);
            var useLeft = Vector.LessThanOrEqual(fromLeft, fromUp) & Vector.LessThanOrEqual(fromLeft, fromCorner);
            return Vector.AsVectorUInt16(Vector.ConditionalSelect(useLeft, l, Vector.ConditionalSelect(Vector.LessThanOrEqual(fromUp, fromCorner), u, k)));
        }
    }

    /// <summary>Collects the packed rows as pieces of a file. The blocks are small enough for the part of the memory that the collector cleans often.</summary>
    sealed class PngFile : Stream
    {
        const int Block = 1 << 16, Head = 8, Check = 4;
        static readonly uint[] s_table = Table();
        readonly List<ArraySegment<byte>> _pieces = [];
        byte[] _block = new byte[Block];
        int _used = Head;

        public PngFile(int width, int height)
        {
            _pieces.Add(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            BinaryPrimitives.WriteInt32BigEndian(_block.AsSpan(Head), width);
            BinaryPrimitives.WriteInt32BigEndian(_block.AsSpan(Head + 4), height);
            // Eight bits for each color, with opacity.
            (_block[Head + 8], _block[Head + 9], _used) = (8, 6, Head + 13);
            Close("IHDR"u8);
        }

        public byte[] Finish()
        {
            if (_used > Head) Close("IDAT"u8);
            Close("IEND"u8);
            var file = GC.AllocateUninitializedArray<byte>(_pieces.Sum(p => p.Count));
            int at = 0;
            foreach (var piece in _pieces) { piece.AsSpan().CopyTo(file.AsSpan(at)); at += piece.Count; }
            return file;
        }

        void Close(ReadOnlySpan<byte> kind)
        {
            BinaryPrimitives.WriteInt32BigEndian(_block, _used - Head);
            kind.CopyTo(_block.AsSpan(4));
            uint sum = uint.MaxValue;
            foreach (byte b in _block.AsSpan(4, _used - 4)) sum = s_table[(byte)(sum ^ b)] ^ sum >> 8;
            BinaryPrimitives.WriteUInt32BigEndian(_block.AsSpan(_used), ~sum);
            _pieces.Add(new(_block, 0, _used + Check));
            (_block, _used) = (new byte[Block], Head);
        }

        public override void Write(ReadOnlySpan<byte> data)
        {
            while (data.Length > 0)
            {
                int n = Math.Min(data.Length, Block - Check - _used);
                data[..n].CopyTo(_block.AsSpan(_used));
                data = data[n..];
                if ((_used += n) == Block - Check) Close("IDAT"u8);
            }
        }

        static uint[] Table()
        {
            var table = new uint[256];
            for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1; table[i] = c; }
            return table;
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
