using AwAUI.Platform;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>
/// Translates the selected text of another program and puts the translation in its place. The text of the user comes first:
/// when anything is not as it was when the text was read, nothing is changed and the translation can be copied instead.
/// </summary>
public static class TextReplacement
{
    /// <summary>A longer text is refused as a whole, because replacing it by a part would lose the rest.</summary>
    public const int Limit = 12_000;

    static CancellationTokenSource? s_running;
    internal static bool IsRunning => s_running is not null;

    /// <summary>A second command while a translation is under way cancels it.</summary>
    public static void Start()
    {
        if (s_running is { } running) { running.Cancel(); return; }
        Ui.Run("replace", async () =>
        {
            using var cancel = s_running = new CancellationTokenSource();
            try { await RunAsync(cancel); } finally { s_running = null; }
        });
    }

    static async Task RunAsync(CancellationTokenSource cancel)
    {
        var desk = TranslationServices.Dispatcher;
        TranslatorProfile service;
        string? note;
        try { (service, note) = desk.Default(); }
        catch (ServiceException e) { Toast.Show(e.Message, ToastKind.Error, actions: new ToastAction(L.T("Settings"), TranslationServices.OpenSettings)); return; }
        var programs = OtherPrograms.Current;
        var origin = programs.Active;
        var reading = await SelectionReader.AskAsync(Limit, copy: true);
        // Without a selection, a message or a form field is translated as a whole.
        if (reading is SelectionReading.Empty { Editable: true } && ProgramKinds.MayReplaceAll(origin.Name, origin.WindowClass))
        {
            await programs.PressAsync('A');
            await Task.Delay(55);
            reading = await SelectionReader.AskAsync(Limit, copy: true);
        }
        if (Problem(reading) is { } problem) { Refuse(problem); return; }
        var selection = (SelectionReading.Selected)reading;
        if (selection.Editable == false)
        {
            Toast.Show(L.T("This text cannot be changed"), ToastKind.Error, actions: new ToastAction(L.T("Show translation"), () => TranslateView.Show(selection.Text, selection.Bounds)));
            return;
        }

        var (target, reversed) = ReplaceTargets.Resolve(App.Config, selection.Text, origin.Name, DateTime.UtcNow);
        Toast.Show(L.T("Translating and replacing…"), ToastKind.Busy, detail: note ?? $"{service.DisplayName} → {Languages.DisplayName(target)}{(reversed ? $" ({L.T("the language that you read there before")})" : "")}",
            actions: new ToastAction(L.T("Cancel"), cancel.Cancel));
        string translated;
        bool used = false;
        try
        {
            var translation = desk.AskAsync(TextTask.Translate, service, selection.Text.Trim(), Languages.Auto, target, backup: true, cancel: cancel.Token);
            // The keys of the shortcut itself are still down.
            for (int i = 0; i < 100 && programs.Modifiers != KeyModifiers.None; i++) await Task.Delay(15);
            using var watch = programs.Watch(m => used |= m.Kind == MouseKind.Down, (_, down) => used |= down);
            translated = SelectedText.WithSpacesOf(selection.Text, (await translation).Text);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { Toast.Close(); return; }
        catch (Exception e) when (TranslationServices.IsServiceError(e)) { TranslationServices.Failed(e); return; }
        if (translated.Trim().Length == 0) { Refuse(L.T("The service returned no text")); return; }
        Toast.Close();
        if (used) { Refuse(L.T("You typed or clicked meanwhile, so nothing was replaced"), translated); return; }
        if (await PutAsync(origin.Window, selection, translated) is { } reason) { Refuse(reason, translated); return; }
        Toast.Show(L.T("Replaced with the translation"));
    }

    static string? Problem(SelectionReading reading) => reading switch
    {
        SelectionReading.Secret => L.T("Passwords are never read or changed"),
        SelectionReading.Empty or SelectionReading.Unknown => L.T("Select some text first"),
        SelectionReading.Selected { Complete: false } or SelectionReading.Selected { Text.Length: > Limit } => L.T("At most {0} characters can be replaced at once. Select less text", Limit.ToString("N0")),
        SelectionReading.Selected { Parts: > 1 } => L.T("Text is selected in several places. Select only one"),
        SelectionReading.Selected s => string.IsNullOrWhiteSpace(s.Text) ? L.T("Select some text first") : null,
    };

    /// <summary>Replaces the selection if it is still the same one. Returns the reason when it was left alone.</summary>
    internal static async Task<string?> PutAsync(nint window, SelectionReading.Selected selection, string text)
    {
        var programs = OtherPrograms.Current;
        if (Problem(selection) is { } problem) return problem;
        if (selection.Editable == false) return L.T("This text cannot be changed");
        if (programs.Active.Window != window) return L.T("Another window is active now, so nothing was replaced");
        if (!Same(await SelectionReader.AskAsync(Limit, copy: true))) return L.T("The selection changed, so nothing was replaced");
        if (programs.Active.Window != window) return L.T("Another window is active now, so nothing was replaced");
        if (!await BorrowedClipboard.PasteAsync(text)) return L.T("The clipboard is in use by another program");
        // A program that did not say that its text is fixed still has the old selection then.
        return selection.Editable is null && Same(await SelectionReader.AskAsync(Limit, copy: false)) ? L.T("This text cannot be changed") : null;

        // Browsers begin to answer only after the first question. What was copied until then names no control, and its lines may end in another way.
        bool Same(SelectionReading now) => now is SelectionReading.Selected { Complete: true, Parts: 1 } s && s.Text.ReplaceLineEndings("\n") == selection.Text.ReplaceLineEndings("\n")
            && (s.Control == selection.Control || s.Control.Length == 0 || selection.Control.Length == 0);
    }

    /// <summary>Writes at the cursor. Text that was selected since would be lost, so then nothing happens.</summary>
    internal static async Task<string?> InsertAsync(nint window, string text)
    {
        var programs = OtherPrograms.Current;
        var now = await SelectionReader.AskAsync(Limit, copy: false);
        if (now is SelectionReading.Secret) return Problem(now);
        if (now is SelectionReading.Selected) return L.T("The selection changed, so nothing was replaced");
        if (programs.Active.Window != window) return L.T("Another window is active now, so nothing was replaced");
        return await BorrowedClipboard.PasteAsync(text) ? null : L.T("The clipboard is in use by another program");
    }

    /// <summary>Says why nothing was changed. A finished translation is not lost.</summary>
    internal static void Refuse(string reason, string? translated = null) =>
        Toast.Show(reason, ToastKind.Error, actions: translated is null ? [] : [new ToastAction(L.T("Copy translation"), () => ImageActions.CopyText(translated, L.T("Translation copied")))]);
}
