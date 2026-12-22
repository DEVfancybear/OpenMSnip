using System.Text;

namespace OpenMSnip.Core;

/// <summary>Turns the bytes in a code into text.</summary>
static class CodeText
{
    static readonly UTF8Encoding s_strict = new(false, true);

    /// <summary>The encoding for an ECI number, which a code can name. Null when it is not known.</summary>
    public static Encoding? ForEci(int number) => number switch
    {
        1 or 3 => Encoding.Latin1, 20 => Page(932), 21 => Page(1250), 22 => Page(1251), 23 => Page(1252), 26 => Encoding.UTF8, 27 => Encoding.ASCII, 28 => Page(950), 29 => Page(936), 30 => Page(949),
        // ISO 8859-2 to 8859-16.
        >= 4 and <= 18 and not 14 => Page(28590 + number - 2),
        _ => null,
    };

    public static Encoding Page(int id)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(id);
    }

    /// <summary>Without a named encoding the bytes are UTF-8 when they can be, else the encoding that is usual for this kind of code.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes, Encoding? named, Encoding? usual = null)
    {
        if (named is not null) return named.GetString(bytes);
        try { return s_strict.GetString(bytes); }
        catch (DecoderFallbackException) { return (usual ?? Encoding.Latin1).GetString(bytes); }
    }
}
