using OpenMSnip.Controls;
using OpenMSnip.Core;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace OpenMSnip.Services;

/// <summary>Reads text aloud with the offline voices of Windows.</summary>
public static class Speech
{
    const int Longest = 5000;
    static CancellationTokenSource? s_reading;

    /// <summary>Speaks until the text ends or it is cancelled. Tests put something silent here.</summary>
    internal static Func<string, CancellationToken, Task> Speak = SpeakAsync;

    /// <summary>The text that is being read, or null.</summary>
    public static string? Current { get; private set; }
    public static event Action? Changed;

    /// <summary>Reads the text, or stops when it is the one that is being read. An announcement has a button to stop and stays until the end.</summary>
    public static void Toggle(string text, bool announce = false)
    {
        bool stop = Current == text;
        Stop();
        if (stop || text.Trim().Length == 0) return;
        Ui.Run("speech", async () =>
        {
            using var reading = s_reading = new CancellationTokenSource();
            Current = text;
            Changed?.Invoke();
            if (announce) Toast.Show(L.T("Reading the selected text aloud"), ToastKind.Busy, actions: new ToastAction(L.T("Stop"), Stop));
            int message = Toast.Current;
            try { await Speak(text.Length > Longest ? text[..Longest] : text, reading.Token); }
            finally
            {
                if (s_reading == reading) Stop();
                if (announce && Toast.Current == message) Toast.Close();
            }
        });
    }

    public static void Stop()
    {
        if (s_reading is not { } reading) return;
        (s_reading, Current) = (null, null);
        reading.Cancel();
        Changed?.Invoke();
    }

    static VoiceInformation? VoiceFor(string language)
    {
        // The two kinds of Chinese are told apart by the region of the voice.
        var voices = SpeechSynthesizer.AllVoices.Where(v => v.Language.StartsWith(language[..2], StringComparison.OrdinalIgnoreCase)).ToList();
        return voices.Find(v => language != "zh-Hant" || v.Language.EndsWith("TW", StringComparison.Ordinal)) ?? voices.FirstOrDefault();
    }

    static async Task SpeakAsync(string text, CancellationToken cancel)
    {
        var language = Languages.Detect(text);
        if (VoiceFor(language) is not { } voice) { Toast.Show(L.T("Windows has no voice for this language: {0}", Languages.DisplayName(language)), ToastKind.Info); return; }
        using var synthesizer = new SpeechSynthesizer { Voice = voice };
        using var stream = await synthesizer.SynthesizeTextToStreamAsync(text);
        if (cancel.IsCancellationRequested) return;
        using var player = new MediaPlayer { Source = MediaSource.CreateFromStream(stream, stream.ContentType) };
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.MediaEnded += (_, _) => done.TrySetResult();
        player.MediaFailed += (_, _) => done.TrySetResult();
        using var stop = cancel.Register(() => done.TrySetResult());
        player.Play();
        await done.Task;
    }
}
