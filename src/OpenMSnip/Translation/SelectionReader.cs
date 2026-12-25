using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>Gets the text that is selected in another program.</summary>
public static class SelectionReader
{
    /// <summary>More than this is shown and translated only up to here.</summary>
    const int ShowLimit = 20_000;

    /// <summary>What was read last for a command, and the window it is in. Its translation may come back much later.</summary>
    static (nint Window, SelectionReading.Selected? Selection) s_last;

    /// <summary>Asks the program first. Only for a direct command, falls back to Ctrl+C and restores the clipboard.</summary>
    public static async Task<SelectionReading.Selected?> ReadAsync(bool allowClipboard)
    {
        nint window = OtherPrograms.Current.Active.Window;
        var selection = await AskAsync(ShowLimit, allowClipboard) as SelectionReading.Selected;
        if (string.IsNullOrWhiteSpace(selection?.Text)) selection = null;
        s_last = (window, selection);
        return selection;
    }

    /// <summary>Opens the translation window with a selection, or empty. Only text that can be changed as a whole can be replaced from there.</summary>
    public static void Show(nint window, SelectionReading.Selected? selection, TextTask task = TextTask.Translate)
    {
        s_last = (window, selection);
        TranslateView.Open(selection?.Text ?? "", task, selection?.Bounds, selection is null or { Complete: true, Parts: 1, Editable: not false } ? window : 0, selected: selection is not null);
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
        if (reading is SelectionReading.Selected told && ProgramKinds.IsTerminal(active.Name, active.WindowClass)) return told with { Text = SelectedText.WithoutLineEnds(told.Text) };
        if (reading is SelectionReading.Selected or SelectionReading.Secret || !copy || !ProgramKinds.MayCopy(active.Name, active.WindowClass)) return reading;
        // Some text boxes are only a small helper of the real text and report nothing although something is selected.
        var empty = reading as SelectionReading.Empty;
        if (await BorrowedClipboard.CopyAsync(empty is null ? 600 : 300) is not { } text) return reading;
        return new SelectionReading.Selected(text.Length <= limit ? text : text[..limit], text.Length <= limit, null, empty?.Control ?? "", empty?.Editable == true ? true : null);
    }

    /// <summary>Puts a text in the place of the selection that was read last, or at the cursor when nothing was selected.</summary>
    public static async Task ReplaceAsync(string text)
    {
        var (window, selection) = s_last;
        var problem = selection is null ? await TextReplacement.InsertAsync(window, text) : await TextReplacement.PutAsync(window, selection, text);
        if (problem is not null) TextReplacement.Refuse(problem, text);
    }
}
