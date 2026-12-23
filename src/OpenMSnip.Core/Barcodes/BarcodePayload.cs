using System.Text;

namespace OpenMSnip.Core;

/// <summary>What the text of a code stands for, so that the right thing can be offered: open, copy a password, write a mail.</summary>
public closed record BarcodePayload(string Raw)
{
    public sealed record Link(string Raw, Uri Address) : BarcodePayload(Raw);
    public sealed record Wifi(string Raw, string Name, string? Password, string? Security) : BarcodePayload(Raw);
    public sealed record Mail(string Raw, string Address) : BarcodePayload(Raw);
    public sealed record Phone(string Raw, string Number) : BarcodePayload(Raw);
    public sealed record Plain(string Raw) : BarcodePayload(Raw);

    public static BarcodePayload Parse(string text)
    {
        var raw = text.Trim();
        bool Starts(string scheme) => raw.StartsWith(scheme, StringComparison.OrdinalIgnoreCase);
        if ((Starts("http://") || Starts("https://")) && Uri.TryCreate(raw, UriKind.Absolute, out var uri) && uri.Host.Length > 0) return new Link(raw, uri);
        if (Starts("wifi:") && Fields(raw.AsSpan(5)) is var f && f.GetValueOrDefault("S") is { Length: > 0 } name)
            return new Wifi(raw, name, f.GetValueOrDefault("P") is { Length: > 0 } password ? password : null,
                f.GetValueOrDefault("T") is { Length: > 0 } kind && !kind.Equals("nopass", StringComparison.OrdinalIgnoreCase) ? kind.ToUpperInvariant() : null);
        if (Starts("mailto:") && raw[7..].Split('?')[0] is var address && address.Contains('@')) return new Mail(raw, Uri.UnescapeDataString(address));
        if (Starts("tel:") && raw[4..].Trim() is { Length: > 0 } number) return new Phone(raw, number);
        return new Plain(raw);
    }

    /// <summary>What "copy" puts on the clipboard: the useful part, not the wrapping of the code.</summary>
    public string Value => this switch { Wifi w => w.Password ?? w.Name, Mail m => m.Address, Phone p => p.Number, Link or Plain => Raw };

    /// <summary>One short line for a label.</summary>
    public string Title => this switch
    {
        Link l => l.Address.Host + Cut(l.Address.AbsolutePath == "/" ? "" : l.Address.AbsolutePath, 22),
        Wifi w => w.Name, Mail m => m.Address, Phone p => p.Number, Plain => Cut(Raw.ReplaceLineEndings(" "), 42),
    };

    static string Cut(string s, int length) => s.Length > length ? s[..length] + "…" : s;

    /// <summary>The fields of "T:WPA;S:My\;Net;P:secret;;", where a backslash protects the next character.</summary>
    static Dictionary<string, string> Fields(ReadOnlySpan<char> body)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var (key, part) = ((string?)null, new StringBuilder());
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '\\' && i + 1 < body.Length) part.Append(body[++i]);
            else if (c == ':' && key is null) { key = part.ToString(); part.Clear(); }
            else if (c == ';') { if (key is not null) fields[key] = part.ToString(); key = null; part.Clear(); }
            else part.Append(c);
        }
        if (key is not null) fields[key] = part.ToString();
        return fields;
    }
}
