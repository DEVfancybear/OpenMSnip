using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Recording;

/// <summary>Writes a clip where the user wants it and offers the next step. Used by the recording bar and by the editor.</summary>
public static class ClipDelivery
{
    /// <summary>The sizes that are offered, as the longest side in pixels. 0 keeps the original size. A GIF has all colors in it already.</summary>
    public static int[] Sizes(bool video) => [.. video ? (int[])[0, RecordingOptions.Doubled] : [0], 1920, 1280, 960, 640, 480];
    public static string SizeName(int size) => size switch { 0 => L.T("Original size"), RecordingOptions.Doubled => L.T("Double size"), _ => $"≤ {size} px" };

    /// <summary>The frame rate of a video, which is limited by the size of its pictures.</summary>
    public static int VideoRate(int fps, PixelRect region, float scale) => ScreenRecorder.Rate(fps, new PixelRect(0, 0, (int)(region.Width * scale), (int)(region.Height * scale)));

    /// <summary>The whole recording with the frame rate and size of the settings.</summary>
    public static ClipPlan DefaultPlan(Clip clip, RecordingFormat format) => DefaultPlan(clip.Frames.Width, clip.Frames.Height, clip.Frames.Duration, format);

    static ClipPlan DefaultPlan(int width, int height, long duration, RecordingFormat format)
    {
        var o = App.Config.Recording;
        bool video = format == RecordingFormat.Mp4;
        var whole = new PixelRect(0, 0, width, height);
        float scale = ClipPlan.ScaleFor(whole, video ? o.VideoSize : o.GifSize);
        return new ClipPlan(0, Math.Max(1, duration), 1, video ? VideoRate(o.Fps, whole, scale) : o.GifFps, scale);
    }

    /// <summary>What the file of a region will be, as "GIF 960 × 463, 25 fps". A limited size makes text soft, so it is said before.</summary>
    public static string Outcome(PixelRect region, RecordingFormat format)
    {
        var plan = DefaultPlan(region.Width, region.Height, 1, format);
        var size = plan.Size(region.Width, region.Height, format == RecordingFormat.Mp4);
        return $"{Extension(format).ToUpperInvariant()} {size.Width} × {size.Height}, {plan.Fps} fps";
    }

    static string Extension(RecordingFormat format) => format == RecordingFormat.Gif ? "gif" : "mp4";

    static string FileName(Clip clip, ClipPlan plan, RecordingFormat format)
    {
        var size = plan.Size(clip.Frames.Width, clip.Frames.Height, format == RecordingFormat.Mp4);
        return FilenameTemplate.Render(App.Config.FilenameTemplate, DateTime.Now, size.Width, size.Height, Extension(format));
    }

    /// <summary>Where the file goes. Null when the user closed the dialog.</summary>
    public static async Task<string?> ChooseAsync(Clip clip, ClipPlan plan, RecordingFormat format, RecordingTarget target)
    {
        var name = FileName(clip, plan, format);
        switch (target)
        {
            case RecordingTarget.Save:
                Directory.CreateDirectory(ImageActions.SaveFolder);
                return FilenameTemplate.UniquePath(ImageActions.SaveFolder, name);
            case RecordingTarget.SaveAs:
                var extension = Extension(format);
                var type = new FilePickerFileType(extension.ToUpperInvariant());
                type.Patterns.Add("*." + extension);
                var options = new FilePickerOptions { Title = L.T("Save recording"), SuggestedFileName = name, DefaultExtension = extension };
                options.FileTypes.Add(type);
                var picked = await Application.Current!.Platform.Files.PickSaveFileAsync(options);
                if (picked.Status != PickerStatus.Ok || picked.Value?.Path is not { } path) return null;
                // The format is chosen elsewhere, so a name like "clip.mp4" for a GIF gets the right extension too.
                return Path.GetExtension(path).Equals("." + extension, StringComparison.OrdinalIgnoreCase) ? path : FilenameTemplate.UniquePath(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "." + extension);
            default: return FilenameTemplate.UniquePath(CopyFolder(), name);
        }
    }

    /// <summary>Copied clips live in the temporary folder for some days, because the clipboard and the shelf only know their path.</summary>
    static string CopyFolder()
    {
        var folder = Directory.CreateDirectory(Path.Combine(FrameSpool.Folder, "clips"));
        foreach (var old in folder.EnumerateFiles().Where(f => f.Extension is ".gif" or ".mp4" && f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-3)))
            try { old.Delete(); } catch (IOException) { }
        return folder.FullName;
    }

    /// <summary>
    /// Writes the file and shows what came of it. False when nothing was written; the reason is on the screen then. The notice says why
    /// a recording ended by itself.
    /// </summary>
    public static async Task<bool> RunAsync(Clip clip, ClipPlan plan, RecordingFormat format, bool sound, RecordingTarget target, string path, IProgress<double>? progress, CancellationToken cancel, string? notice = null)
    {
        try { await ClipExporter.ExportAsync(clip, plan, format, sound, path, progress, cancel); }
        catch (OperationCanceledException) { return false; }
        catch (ClipTooLongException e) { Toast.Show(e.Message, ToastKind.Info, seconds: 5); return false; }
        catch (Exception e) { Log.Error("clip", "Export failed", e); Toast.Show(L.T("Could not save: {0}", e.Message), ToastKind.Error); return false; }

        bool copied = target != RecordingTarget.Copy || await ImageActions.CopyFilesAsync([path]);
        if (target == RecordingTarget.SaveAs) ImageActions.Remember(path);
        App.Controller.RecordingSaved(path);
        await PresentAsync(clip, plan, path, target, copied, notice);
        return true;
    }

    static string SizeOf(string path) => new FileInfo(path).Length is var n && n < 1_000_000 ? $"{n / 1000.0:0} KB" : $"{n / 1_000_000.0:0.0} MB";

    static async Task PresentAsync(Clip clip, ClipPlan plan, string path, RecordingTarget target, bool copied, string? notice)
    {
        var show = new ToastAction(L.T("Show in folder"), () => ImageActions.Reveal(path));
        var message = !copied ? L.T("The clipboard is in use by another program") : target == RecordingTarget.Copy ? L.T("Copied the file ({0})", SizeOf(path)) : L.T("Saved: {0}", $"{Path.GetFileName(path)} ({SizeOf(path)})");
        if (notice is null) Toast.Show(message, copied ? ToastKind.Success : ToastKind.Error, actions: show);
        else Toast.Show(notice, ToastKind.Info, seconds: 15, detail: message, actions: show);
        bool saved = target != RecordingTarget.Copy;
        if (App.Config.QuickAccess == QuickAccessMode.SaveAndCapture || App.Config.QuickAccess == QuickAccessMode.SaveOnly && saved)
            Shelf.QuickCard.Show(await Task.Run(() => clip.Picture(plan, plan.SourceTime(0))), 1, path);
    }
}
