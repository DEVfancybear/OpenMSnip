using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>Gets the text that is selected in another program.</summary>
public static class SelectionReader
{
    /// <summary>More than this is shown and translated only up to here.</summary>
    const int ShowLimit = 20_000;

    /// <summary>The selection whose translation is offered in the window, and the window it is in.</summary>
    static (nint Window, SelectionReading.Selected Selection)? s_offered;

    /// <summary>Asks the program first. Only for a direct command, falls back to Ctrl+C and restores the clipboard.</summary>
    public static async Task<SelectionReading.Selected?> ReadAsync(bool allowClipboard)
    {
        if (await AskAsync(ShowLimit, allowClipboard) is not SelectionReading.Selected { Text: var text } selection || string.IsNullOrWhiteSpace(text)) return null;
        return selection;
    }

    /// <summary>Opens the translation window with a selection, or empty. Only text that can be changed as a whole can be replaced from there.</summary>
    public static void Show(nint window, SelectionReading.Selected? selection)
    {
        s_offered = selection is null ? null : (window, selection);
        TranslateView.Show(selection?.Text ?? "", selection?.Bounds, selection is { Complete: true, Parts: 1, Editable: not false } ? window : 0);
        if (selection is { Complete: false }) Toast.Show(L.T("Only the first {0} characters were taken", ShowLimit.ToString("N0")), ToastKind.Info);
    }

    public static async Task<SelectionReading> AskAsync(int limit, bool copy)
    {
        var programs = OtherPrograms.Current;
        var active = programs.Active;
        if (ProgramKinds.IsSecret(active.Name)) return new SelectionReading.Secret();
        SelectionReading reading;
        // A program that hangs answers after a long time or never.
        try { reading = await Task.Run(() => programs.Read(limit)).WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (TimeoutException) { return new SelectionReading.Unknown(); }
        if (reading is SelectionReading.Selected or SelectionReading.Secret || !copy || !ProgramKinds.MayCopy(active.Name, active.WindowClass)) return reading;
        // Some text boxes are only a small helper of the real text and report nothing although something is selected.
        var empty = reading as SelectionReading.Empty;
        if (await BorrowedClipboard.CopyAsync(empty is null ? 600 : 300) is not { } text) return reading;
        return new SelectionReading.Selected(text.Length <= limit ? text : text[..limit], text.Length <= limit, null, empty?.Control ?? "", empty?.Editable == true ? true : null);
    }

    /// <summary>Puts a text in the place of the selection that was read last for the translation window.</summary>
    public static async Task ReplaceAsync(string text)
    {
        if (s_offered is not { } offered) return;
        var problem = await TextReplacement.PutAsync(offered.Window, offered.Selection, text);
        if (problem is not null) TextReplacement.Refuse(problem, text);
    }
}
