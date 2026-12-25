using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Services;

/// <summary>
/// Offers a copied picture in the form that the active program can paste: as a picture in chats and documents, also as a file in
/// Explorer, and also as the path of a file in terminals. The form changes when the user goes to another program, for as long as
/// nothing else is copied. The file is written only when such a program is really used.
/// </summary>
public static class SmartClipboard
{
    enum Form { Picture, File, Path }

    const uint Picture = 8, Files = 15;
    const string Png = "PNG";
    /// <summary>Marks the content as this very copy, also after it was put back by <see cref="BorrowedClipboard"/>.</summary>
    const string Token = "OpenMSnip Picture";
    /// <summary>A program that got a path may read the file much later.</summary>
    static readonly TimeSpan s_keep = TimeSpan.FromHours(2);

    /// <param name="Path">Set when the user asked for the path as well.</param>
    sealed record Copied(byte[] Id, string? Path)
    {
        public Form Form { get; set; } = Form.Picture;
        public uint Version { get; set; }
        public string? File { get; set; } = Path;
        public bool Is(IRawClipboard raw, IClipboardContent content) => content.TryRead(raw.Format(Token), 64, out var id) && id is not null && id.AsSpan().StartsWith(Id);
    }

    static Copied? s_copied;
    static IDisposable? s_watch;
    static bool s_busy, s_again;

    /// <summary>Copies a picture, and with a path also the path as text.</summary>
    public static async Task<bool> CopyAsync(Bitmap image, string? path = null)
    {
        if (OtherPrograms.Current.Clipboard is not { } raw) return await Application.Current!.Platform.Clipboard.SetImageAsync(image);

        var copied = new Copied(Guid.NewGuid().ToByteArray(), path);
        bool reached = await Task.Run(() =>
        {
            var pixels = ClipboardBytes.Picture(image, out bool transparent);
            var items = new List<ClipboardItem>();
            if (transparent) items.Add(new(raw.Format(Png), PngWriter.Encode(image)));
            items.AddRange([new(Picture, pixels), new(raw.Format(Token), copied.Id)]);
            if (path is not null) items.Add(BorrowedClipboard.TextItem(path));
            return raw.Use(c => { c.Replace(items); copied.Version = raw.Version; });
        });
        if (!reached) return false;
        Forget();
        if (!App.Config.SmartPaste) return true;
        s_copied = copied;
        s_watch = OtherPrograms.Current.Watch(focus: _ => Ui.Post(Adapt));
        Adapt();
        return true;
    }

    /// <summary>Stops following the active program. What is on the clipboard stays there.</summary>
    public static void Forget()
    {
        s_copied = null;
        s_watch?.Dispose();
        s_watch = null;
    }

    static void Adapt()
    {
        // The focus moves several times when a window opens.
        if (s_busy) { s_again = true; return; }
        s_busy = true;
        Ui.Run("clipboard", async () =>
        {
            try { do { s_again = false; await AdaptOnce(); } while (s_again); } finally { s_busy = false; }
        });
    }

    static async Task AdaptOnce()
    {
        var programs = OtherPrograms.Current;
        if (s_copied is not { } copied || programs.Clipboard is not { } raw || await FormFor(programs) is not { } form || form == copied.Form && raw.Version == copied.Version) return;
        bool mine = true;
        if (form != Form.Picture && copied.File is null)
        {
            byte[]? png = null, pixels = null;
            bool read = await Task.Run(() => raw.Use(c => mine = copied.Is(raw, c) && c.TryRead(raw.Format(Png), long.MaxValue, out png) && c.TryRead(Picture, long.MaxValue, out pixels)));
            if (read && mine && (png ?? pixels) is not null) copied.File = await Task.Run(() => WriteFile(png, pixels!));
            if (mine && copied.File is null) return;
        }
        if (mine && !await Task.Run(() => raw.Use(c =>
        {
            mine = copied.Is(raw, c);
            if (mine && form != copied.Form) { Change(raw, c, copied, form); copied.Form = form; }
            copied.Version = raw.Version;
        }))) return;
        if (!mine && s_copied == copied) Forget();
    }

    /// <summary>Null for the windows of the app itself: they do not change what the next program gets.</summary>
    static async Task<Form?> FormFor(IOtherPrograms programs)
    {
        var active = programs.Active;
        if (active.Process == Environment.ProcessId || active.Window == 0) return null;
        if (active.WindowClass is "CabinetWClass" or "ExploreWClass" or "Progman" or "WorkerW") return Form.File;
        if (ProgramKinds.IsTerminal(active.Name, active.WindowClass)) return Form.Path;
        return ProgramKinds.IsEditor(active.Name) && await Task.Run(programs.FocusIsTerminal) ? Form.Path : Form.Picture;
    }

    static void Change(IRawClipboard raw, IClipboardContent content, Copied copied, Form form)
    {
        var items = new List<ClipboardItem>();
        foreach (var format in (uint[])[raw.Format(Png), Picture, raw.Format(Token)])
            if (content.TryRead(format, long.MaxValue, out var data) && data is not null) items.Add(new(format, data));
        if (form == Form.Path) items.Add(BorrowedClipboard.TextItem(ShellPath.Quote(copied.File!, OtherPrograms.Current.Active.Name.Equals("cmd", StringComparison.OrdinalIgnoreCase))));
        else if (copied.Path is { } path) items.Add(BorrowedClipboard.TextItem(path));
        // Without the second format Explorer could move the file instead of copying it.
        if (form != Form.Picture) items.AddRange([new(Files, ClipboardBytes.Files(copied.File!)), new(raw.Format("Preferred DropEffect"), [1, 0, 0, 0])]);
        // The history of Windows has the picture already.
        content.Replace([.. items, .. BorrowedClipboard.Marks(raw)]);
    }

    static string? WriteFile(byte[]? png, byte[] pixels)
    {
        try
        {
            using var image = ClipboardBytes.ToBitmap(pixels);
            var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "OpenMSnip", "clipboard"));
            foreach (var old in folder.EnumerateFiles("*.png")) if (DateTime.UtcNow - old.LastWriteTimeUtc > s_keep) Delete(old);
            var path = FilenameTemplate.UniquePath(folder.FullName, FilenameTemplate.Render(App.Config.FilenameTemplate, DateTime.Now, image.Width, image.Height, "png"));
            File.WriteAllBytes(path, png ?? PngWriter.Encode(image));
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("clipboard", "Writing the picture for pasting failed", e); return null; }
    }

    /// <summary>A file that another program still has open is left for the next time.</summary>
    static void Delete(FileInfo old) { try { old.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
