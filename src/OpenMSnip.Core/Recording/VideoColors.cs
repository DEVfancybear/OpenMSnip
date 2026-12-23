using System.Buffers.Binary;

namespace OpenMSnip.Core;

/// <summary>
/// Writes into an MP4 file that its H.264 colors are BT.709. The encoders of Windows leave that out, and players then guess:
/// those of Windows take BT.601, which shifts red and green. Only the description at the end of the file is written again.
/// </summary>
public static class VideoColors
{
    /// <summary>The boxes that lead to the description of the video, with the bytes before the boxes in them.</summary>
    static readonly (string Name, int Skip)[] s_path = [("moov", 0), ("trak", 0), ("mdia", 0), ("minf", 0), ("stbl", 0), ("stsd", 8), ("avc1", 78), ("avcC", 0)];

    /// <summary>False when the file is built in another way, has the colors already, or is no H.264 video. It is unchanged then.</summary>
    public static bool Describe(Stream file)
    {
        if (LastBox(file) is not ({ } at, "moov")) return false;
        var moov = new byte[file.Length - at];
        file.Position = at;
        file.ReadExactly(moov);
        if (Describe(moov) is not { } described) return false;
        file.Position = at;
        file.Write(described);
        return true;
    }

    static (long At, string Name)? LastBox(Stream file)
    {
        Span<byte> head = stackalloc byte[16];
        for (long at = 0; at + 8 <= file.Length;)
        {
            file.Position = at;
            int read = file.ReadAtLeast(head, 16, throwOnEndOfStream: false);
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            if (size == 1 && read == 16) size = BinaryPrimitives.ReadInt64BigEndian(head[8..]);
            if (size < 8 || size > file.Length - at) return null;
            if (at + size == file.Length) return size <= int.MaxValue / 2 ? (at, Name(head)) : null;
            at += size;
        }
        return null;
    }

    static string Name(ReadOnlySpan<byte> box) => System.Text.Encoding.Latin1.GetString(box.Slice(4, 4));

    static byte[]? Describe(byte[] moov)
    {
        List<int> open = [];
        if (!Find(0, moov.Length, 0)) return null;
        int start = open[^1] + 8, length = BinaryPrimitives.ReadInt32BigEndian(moov.AsSpan(open[^1])) - 8;
        if (Configuration(moov.AsSpan(start, length)) is not { } changed) return null;
        byte[] result = [.. moov.AsSpan(0, start), .. changed, .. moov.AsSpan(start + length)];
        foreach (int box in open) BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(box), BinaryPrimitives.ReadInt32BigEndian(moov.AsSpan(box)) + changed.Length - length);
        return result;

        // Sound has a "trak" too, so the search goes on after a wrong one.
        bool Find(int from, int to, int depth)
        {
            if (depth == s_path.Length) return true;
            for (int at = from; at + 8 <= to;)
            {
                int size = BinaryPrimitives.ReadInt32BigEndian(moov.AsSpan(at));
                if (size < 8 || size > to - at) return false;
                if (Name(moov.AsSpan(at)) == s_path[depth].Name)
                {
                    open.Add(at);
                    if (Find(at + 8 + s_path[depth].Skip, at + size, depth + 1)) return true;
                    open.RemoveAt(open.Count - 1);
                }
                at += size;
            }
            return false;
        }
    }

    /// <summary>Changes the parameter sets in the configuration of the decoder (ISO 14496-15).</summary>
    static byte[]? Configuration(ReadOnlySpan<byte> old)
    {
        if (old.Length < 7 || old[0] != 1) return null;
        List<byte> result = [.. old[..6]];
        int at = 6;
        bool changed = false;
        for (int left = old[5] & 31; left > 0; left--)
        {
            if (at + 2 > old.Length || BinaryPrimitives.ReadUInt16BigEndian(old[at..]) is var length && at + 2 + length > old.Length) return null;
            var set = old.Slice(at + 2, length);
            var described = ParameterSet(set);
            changed |= described is not null;
            ReadOnlySpan<byte> kept = described ?? set;
            result.AddRange((byte)(kept.Length >> 8), (byte)kept.Length);
            result.AddRange(kept);
            at += 2 + length;
        }
        if (!changed) return null;
        result.AddRange(old[at..]);
        return [.. result];
    }

    /// <summary>A sequence parameter set (ITU-T H.264, 7.3.2.1.1) with its colors. Null when it has them or cannot be read.</summary>
    public static byte[]? ParameterSet(ReadOnlySpan<byte> set)
    {
        if (set.Length < 5 || (set[0] & 31) != 7) return null;
        var bits = new Bits(set);
        bits.Skip(8);
        int profile = bits.Read(8);
        bits.Skip(16);
        bits.Number();
        if (profile is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118 or 128 or 138 or 139 or 134 or 135)
        {
            if (bits.Number() == 3) bits.Skip(1);
            bits.Number(); bits.Number(); bits.Skip(1);
            // Tables of its own: no encoder of Windows writes them.
            if (bits.Read(1) != 0) return null;
        }
        bits.Number();
        switch (bits.Number())
        {
            case 0: bits.Number(); break;
            case 1:
                bits.Skip(1); bits.Number(); bits.Number();
                for (int n = Math.Min(bits.Number(), 255); n > 0; n--) bits.Number();
                break;
        }
        bits.Number(); bits.Skip(1); bits.Number(); bits.Number();
        if (bits.Read(1) == 0) bits.Skip(1);
        bits.Skip(1);
        if (bits.Read(1) != 0) for (int i = 0; i < 4; i++) bits.Number();

        // The video signal has an unspecified format, limited range, and three times 1 for BT.709. "None" are the six parts after it.
        const string colors = "000000010000000100000001", signal = "101" + "0" + "1" + colors, none = "000000";
        int place = bits.At;
        if (bits.Read(1) == 0) return bits.Replace(place, "1" + "00" + "1" + signal + none);
        if (bits.Read(1) != 0 && bits.Read(8) == 255) bits.Skip(32);
        if (bits.Read(1) != 0) bits.Skip(1);
        place = bits.At;
        if (bits.Read(1) == 0) return bits.Replace(place, "1" + signal);
        bits.Skip(4);
        place = bits.At;
        return bits.Read(1) == 0 ? bits.Replace(place, "1" + colors) : null;
    }

    /// <summary>The bits of a parameter set without the bytes that keep start codes apart. Behind the end they are 0.</summary>
    sealed class Bits
    {
        readonly List<bool> _bits = [];
        public int At { get; private set; }

        public Bits(ReadOnlySpan<byte> set)
        {
            for (int i = 0, zeros = 0; i < set.Length; i++)
            {
                if (zeros >= 2 && set[i] == 3) { zeros = 0; continue; }
                zeros = set[i] == 0 ? zeros + 1 : 0;
                for (int b = 7; b >= 0; b--) _bits.Add((set[i] >> b & 1) != 0);
            }
        }

        public void Skip(int count) => At += count;

        public int Read(int count)
        {
            int value = 0;
            for (; count > 0; count--, At++) value = value << 1 | (At < _bits.Count && _bits[At] ? 1 : 0);
            return value;
        }

        /// <summary>An Exp-Golomb number. The sign does not matter here.</summary>
        public int Number()
        {
            int zeros = 0;
            while (zeros < 31 && Read(1) == 0) zeros++;
            return (1 << zeros) - 1 + Read(zeros);
        }

        /// <summary>Puts other bits at the place of one, and packs all again. Null when the end was reached before.</summary>
        public byte[]? Replace(int at, string bits)
        {
            // The last 1 ends the set.
            int end = _bits.LastIndexOf(true);
            if (at >= end) return null;
            List<bool> all = [.. _bits[..at], .. bits.Select(b => b == '1'), .. _bits[(at + 1)..(end + 1)]];
            while (all.Count % 8 != 0) all.Add(false);
            List<byte> result = [];
            for (int i = 0, zeros = 0; i < all.Count; i += 8)
            {
                int value = 0;
                for (int b = 0; b < 8; b++) value = value << 1 | (all[i + b] ? 1 : 0);
                if (zeros >= 2 && value <= 3) { result.Add(3); zeros = 0; }
                zeros = value == 0 ? zeros + 1 : 0;
                result.Add((byte)value);
            }
            return [.. result];
        }
    }
}
