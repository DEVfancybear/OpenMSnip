using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Translation;

/// <summary>Gets the text that is selected in another program and puts a replacement there.</summary>
public static class SelectionReader
{
    static Clipboard Clipboard => Application.Current!.Platform.Clipboard;

    /// <summary>Asks UI Automation first. Only for a direct command, falls back to Ctrl+C and restores the clipboard.</summary>
    public static async Task<(string Text, PixelRect? Bounds)?> ReadAsync(bool allowClipboard)
    {
        var (text, bounds, password) = await Task.Run(() =>
        {
            using var uia = Uia.Create();
            if (uia is null) return ((string?)null, (PixelRect?)null, false);
            var t = uia.FocusedSelection(out var b, out bool isPassword);
            return (t, b, isPassword);
        });
        if (password) return null;
        if (!string.IsNullOrWhiteSpace(text)) return (text, bounds);
        if (!allowClipboard) return null;
        return await WithClipboard(async () =>
        {
            uint before = Win32.GetClipboardSequenceNumber();
            await InputSimulator.ControlKeyAsync('C');
            for (int i = 0; i < 40 && Win32.GetClipboardSequenceNumber() == before; i++) await Task.Delay(15);
            if (Win32.GetClipboardSequenceNumber() == before) return ((string, PixelRect?)?)null;
            await Task.Delay(30);
            return await Clipboard.GetTextAsync() is { } copied && copied.Trim().Length > 0 ? (copied, null) : null;
        });
    }

    /// <summary>Pastes over the current selection of the focused program.</summary>
    public static Task ReplaceAsync(string text) => WithClipboard(async () =>
    {
        await Clipboard.SetTextAsync(text);
        await Task.Delay(40);
        await InputSimulator.ControlKeyAsync('V');
        // The target reads the clipboard after it handles the key.
        await Task.Delay(350);
        return true;
    });

    static async Task<T> WithClipboard<T>(Func<Task<T>> action)
    {
        var files = await Clipboard.GetFilesAsync();
        var image = files.Count == 0 ? await Clipboard.GetImageAsync() : null;
        var text = files.Count == 0 && image is null ? await Clipboard.GetTextAsync() : null;
        try { return await action(); }
        finally
        {
            if (files.Count > 0) await Clipboard.SetFilesAsync(files);
            else if (image is not null) await Clipboard.SetImageAsync(image);
            else if (text is not null) await Clipboard.SetTextAsync(text);
        }
    }
}
