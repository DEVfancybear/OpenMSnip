using System.Runtime.InteropServices;
using System.Text;

namespace OpenMSnip.Core;

/// <summary>Turns the bytes in a code into text. Windows has the tables for it, which would add 600 KB to the program.</summary>
static partial class CodeText
{
    const int Latin1 = 28591;
    static readonly UTF8Encoding s_strict = new(false, true);

    [LibraryImport("kernel32.dll")] private static unsafe partial int MultiByteToWideChar(uint page, uint flags, byte* bytes, int count, char* text, int room);

    /// <summary>The code page for an ECI number, which a code can name. Null when it is not known.</summary>
    public static int? ForEci(int number) => number switch
    {
        1 or 3 => Latin1, 20 => 932, 21 => 1250, 22 => 1251, 23 => 1252, 26 => 65001, 27 => 20127, 28 => 950, 29 => 936, 30 => 949,
        // ISO 8859-2 to 8859-16.
        >= 4 and <= 18 and not 14 => 28590 + number - 2,
        _ => null,
    };

    /// <summary>Latin 1 takes the place of a code page that Windows does not have.</summary>
    static unsafe string FromPage(ReadOnlySpan<byte> bytes, int page)
    {
        if (bytes.IsEmpty) return "";
        fixed (byte* from = bytes)
        {
            int length = MultiByteToWideChar((uint)page, 0, from, bytes.Length, null, 0);
            if (length <= 0) return Encoding.Latin1.GetString(bytes);
            var text = new char[length];
            fixed (char* to = text) length = MultiByteToWideChar((uint)page, 0, from, bytes.Length, to, length);
            return new string(text, 0, length);
        }
    }

    /// <summary>Without a named code page the bytes are UTF-8 when they can be, else the usual one of this kind of code, which is Latin 1 for most.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes, int? named, int usual = Latin1)
    {
        if (named is { } page) return FromPage(bytes, page);
        try { return s_strict.GetString(bytes); }
        catch (DecoderFallbackException) { return FromPage(bytes, usual); }
    }
}
