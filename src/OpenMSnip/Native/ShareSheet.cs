using AwAUI.Graphics;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace OpenMSnip.Native;

/// <summary>The share window of Windows. The user chooses there who gets the picture; nothing leaves the computer before that.</summary>
public static class ShareSheet
{
    public static async Task ShowAsync(Window owner, Bitmap image, string title)
    {
        IStorageItem[] files = [await StorageFile.GetFileFromPathAsync(await WriteAsync(image))];
        nint hwnd = owner.Hwnd();
        var manager = DataTransferManagerInterop.GetForWindow(hwnd);
        void Fill(DataTransferManager sender, DataRequestedEventArgs e)
        {
            manager.DataRequested -= Fill;
            e.Request.Data.Properties.Title = title;
            e.Request.Data.SetStorageItems(files);
        }
        manager.DataRequested += Fill;
        DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
    }

    /// <summary>The receiving app gets a file. Those of earlier days are deleted, because nobody reads them any more.</summary>
    internal static async Task<string> WriteAsync(Bitmap image, string? parent = null)
    {
        var folder = Directory.CreateDirectory(Path.Combine(parent ?? Path.GetTempPath(), "OpenMSnip", "share"));
        foreach (var old in folder.EnumerateFiles().Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)))
            try { old.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn("share", "An old file could not be deleted", e); }
        return await ImageActions.WriteAsync(image, FilenameTemplate.UniquePath(folder.FullName, FilenameTemplate.Render(App.Config.FilenameTemplate, DateTime.Now, image.Width, image.Height, "png")));
    }
}
