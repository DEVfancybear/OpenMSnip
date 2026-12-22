using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>Changes a selected text in place, without a window.</summary>
public static class ReplaceSelection
{
    static CancellationTokenSource? s_running;

    /// <summary>Asks the main service and pastes the answer over the selection.</summary>
    /// <param name="origin">The window with the selection.</param>
    /// <param name="task">Only tasks whose answer is a text of the same kind: translating and improving.</param>
    /// <param name="paste">Replaces the way of pasting in tests.</param>
    public static async Task RunAsync(string text, nint origin, TextTask task = TextTask.Translate, PolishTone tone = PolishTone.Natural, Func<string, Task>? paste = null)
    {
        // The last command counts when the user presses the key twice.
        s_running?.Cancel();
        var (running, desk) = (s_running = new CancellationTokenSource(), TranslationServices.Dispatcher);
        try
        {
            var (service, note) = desk.Default(task);
            var (target, reversed) = ReplaceTargets.Resolve(App.Config, text, TranslationServices.ProgramOf(origin), DateTime.UtcNow);
            Toast.Show(task != TextTask.Translate ? L.T("{0} with {1}…", task.Title(), service.DisplayName) : L.T("Translating with {0} into {1}…", service.DisplayName, Languages.DisplayName(target)), ToastKind.Busy,
                detail: note ?? (reversed ? L.T("The language that you read there before") : null), actions: new ToastAction(L.T("Cancel"), running.Cancel));
            var answer = await desk.AskAsync(task, service, text, Languages.Auto, target, tone, backup: true, cancel: running.Token);
            Toast.Close();
            // Never paste into a window that the user switched to in the meantime.
            if (paste is not null) await paste(answer.Text);
            else if (Win32.GetForegroundWindow() == origin) await SelectionReader.ReplaceAsync(answer.Text);
            else ImageActions.CopyText(answer.Text, L.T("The window changed, so the translation was copied instead"));
        }
        catch (Exception) when (running.IsCancellationRequested) { if (s_running == running) Toast.Close(); }
        catch (Exception e) when (TranslationServices.IsServiceError(e)) { Failed(e); }
    }

    /// <summary>Says what went wrong, with a way to the settings of the services.</summary>
    /// <param name="settings">Opens the settings in another way.</param>
    public static void Failed(Exception e, Action? settings = null)
    {
        Translator.LogFailure("A service failed", e);
        Toast.Show(L.T("Translation failed: {0}", Translator.Explain(e)), ToastKind.Error, seconds: 6, actions: new ToastAction(L.T("Set up services"), settings ?? TranslationServices.OpenSettings));
    }
}
