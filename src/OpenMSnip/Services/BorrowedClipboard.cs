using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using OpenMSnip.Native;

namespace OpenMSnip.Services;

/// <summary>Uses the clipboard for a moment and puts back everything that was on it, in every format.</summary>
public static class BorrowedClipboard
{
    /// <summary>Pictures lie there uncompressed, once for each format.</summary>
    const long Limit = 128L << 20;
    public const uint UnicodeText = 13;
    /// <summary>Says that the content was put there by the app and only for a moment, or put back by it.</summary>
    const string Mark = "OpenMSnip Restored";
    const string Hidden = "ExcludeClipboardContentFromMonitorProcessing", History = "CanIncludeInClipboardHistory", Cloud = "CanUploadToCloudClipboard";

    static readonly SemaphoreSlim s_gate = new(1, 1);
    static int s_loan;

    public static ClipboardItem TextItem(string text) => new(UnicodeText, Encoding.Unicode.GetBytes(text.ReplaceLineEndings("\r\n") + "\0"));

    /// <summary>Formats that ask Windows not to put the content into its clipboard history or on other devices.</summary>
    public static ClipboardItem[] Unrecorded(IRawClipboard raw) => [.. ((string[])[Hidden, History, Cloud]).Select(name => new ClipboardItem(raw.Format(name), new byte[4]))];

    static ClipboardItem[] Marks(IRawClipboard raw) => [.. Unrecorded(raw), new ClipboardItem(raw.Format(Mark), new byte[4])];

    public static string? TextIn(IClipboardContent content)
    {
        if (!content.TryRead(UnicodeText, Limit, out var data) || data is null) return null;
        var text = Encoding.Unicode.GetString(data);
        return text.IndexOf('\0') is >= 0 and var end ? text[..end] : text;
    }

    /// <summary>Everything on the clipboard. Null when it could not be put back completely, or when a password manager watches over it.</summary>
    static List<ClipboardItem>? Snapshot(IRawClipboard raw, IClipboardContent content)
    {
        var formats = content.Formats;
        // Files that exist only inside another program, such as attachments, are handed out one by one and only by that program.
        if (formats.Contains(raw.Format("FileContents"))) return null;
        bool own = formats.Contains(raw.Format(Mark));
        if (!own && (formats.Contains(raw.Format(Hidden)) || formats.Contains(raw.Format("Clipboard Viewer Ignore"))
            || content.TryRead(raw.Format(History), 64, out var allowed) && allowed is { Length: >= 4 } && BinaryPrimitives.ReadInt32LittleEndian(allowed) == 0)) return null;
        // The last one names a window of the program that copied, which no longer answers for the content.
        uint[] skipped = [.. Marks(raw).Select(m => m.Format), raw.Format("DataObject")];
        var items = new List<ClipboardItem>();
        long left = Limit;
        var clock = Stopwatch.StartNew();
        foreach (var format in formats)
        {
            if (skipped.Contains(format)) continue;
            // Some programs calculate each format only now.
            if (clock.ElapsedMilliseconds > 1000 || !content.TryRead(format, left, out var data)) return null;
            if (data is null) continue;
            left -= data.Length;
            items.Add(new(format, data));
        }
        return items;
    }

    static void Restore(IRawClipboard raw, IClipboardContent content, List<ClipboardItem> kept) => content.Replace(kept.Count == 0 ? [] : [.. kept, .. Marks(raw)]);

    static async Task<List<ClipboardItem>?> SnapshotAsync(IRawClipboard raw)
    {
        List<ClipboardItem>? kept = null;
        await Task.Run(() => raw.Use(c => kept = Snapshot(raw, c)));
        return kept;
    }

    /// <summary>Lets the active program copy its selection and takes the text away again. Null when it copied nothing.</summary>
    public static async Task<string?> CopyAsync(int patience)
    {
        var programs = OtherPrograms.Current;
        if (programs.Clipboard is not { } raw || !await s_gate.WaitAsync(0)) return null;
        int loan = Interlocked.Increment(ref s_loan);
        try
        {
            var from = programs.Active;
            if (await SnapshotAsync(raw) is not { } kept) return null;
            uint before = raw.Version;
            await programs.PressAsync('C');
            string? text = null;
            bool restored = false;
            var clock = Stopwatch.StartNew();
            while (!restored && clock.ElapsedMilliseconds < patience)
            {
                await Task.Delay(8);
                if (raw.Version == before) continue;
                bool last = clock.ElapsedMilliseconds > patience - 40;
                // Reading and putting back in one go: nothing can come between, and the history of Windows has hardly time to notice.
                await Task.Run(() => raw.Use(c =>
                {
                    if (!Wrote(c, from)) { restored = true; return; }
                    text = CopiedWithoutSelection(raw, c) ? "" : TextIn(c);
                    if (text is null && !last) return;
                    Restore(raw, c, kept);
                    restored = true;
                }));
            }
            _ = WatchLateCopy(programs, raw, from, kept, restored ? raw.Version : before, loan);
            return string.IsNullOrEmpty(text) ? null : text;
        }
        finally { s_gate.Release(); }
    }

    /// <summary>Apps from the store show their window through another process, and some programs do not leave a name.</summary>
    static bool Wrote(IClipboardContent content, ActiveProgram program) => content.Owner == program.Process || content.Owner == 0 || program.WindowClass == "ApplicationFrameWindow";

    /// <summary>Visual Studio Code and its relatives copy the whole line when nothing is selected, and say so.</summary>
    static bool CopiedWithoutSelection(IRawClipboard raw, IClipboardContent content) =>
        content.TryRead(raw.Format("Chromium Web Custom MIME Data Format"), 1 << 20, out var data) && data is not null && data.AsSpan().IndexOf(Encoding.Unicode.GetBytes("\"isFromEmptySelection\":true")) >= 0;

    /// <summary>A slow program may copy after the wait, which would leave its text on the clipboard. What the user does counts more.</summary>
    static async Task WatchLateCopy(IOtherPrograms programs, IRawClipboard raw, ActiveProgram from, List<ClipboardItem> kept, uint version, int loan)
    {
        bool used = false;
        using var watch = programs.Watch(m => used |= m.Kind == MouseKind.Down, (_, down) => used |= down);
        for (int i = 0; i < 30 && !used && loan == s_loan; i++)
        {
            await Task.Delay(50);
            if (raw.Version == version || used || loan != s_loan) continue;
            if (await Task.Run(() => raw.Use(c => { if (c.Owner == from.Process) Restore(raw, c, kept); }))) version = raw.Version;
        }
    }

    /// <summary>Pastes a text into the active program. False when the clipboard could not be borrowed, and then nothing was pressed.</summary>
    public static async Task<bool> PasteAsync(string text)
    {
        var programs = OtherPrograms.Current;
        if (programs.Clipboard is not { } raw) return false;
        await s_gate.WaitAsync();
        Interlocked.Increment(ref s_loan);
        try
        {
            if (await SnapshotAsync(raw) is not { } kept || !await Task.Run(() => raw.Use(c => c.Replace([TextItem(text), .. Marks(raw)])))) return false;
            uint version = raw.Version;
            await Task.Delay(40);
            await programs.PressAsync('V');
            // The program reads the clipboard only after it handled the key.
            await Task.Delay(350);
            // Something that was copied in the meantime is newer and stays.
            if (raw.Version == version) await Task.Run(() => raw.Use(c => Restore(raw, c, kept)));
            return true;
        }
        finally { s_gate.Release(); }
    }
}
