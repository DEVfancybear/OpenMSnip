using OpenMSnip.Controls;
using OpenMSnip.Core;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace OpenMSnip.Services;

/// <summary>Reads text aloud with the offline voices of Windows.</summary>
public static class Speech
{
    static MediaPlayer? s_player;

    /// <summary>The text that is being read, or null.</summary>
    public static string? Current { get; private set; }
    public static event Action? Changed;

    /// <summary>Reads the text, or stops when it is the one that is being read.</summary>
    public static void Toggle(string text)
    {
        bool stop = Current == text;
        Stop();
        if (stop || text.Trim().Length == 0) return;
        Current = text;
        Changed?.Invoke();
        Ui.Run("speech", async () =>
        {
            var language = Languages.Detect(text);
            using var synthesizer = new SpeechSynthesizer();
            var voice = SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language.StartsWith(language[..2], StringComparison.OrdinalIgnoreCase) && (language != "zh-Hant" || v.Language.EndsWith("TW")))
                ?? SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language.StartsWith(language[..2], StringComparison.OrdinalIgnoreCase));
            if (voice is null) { Stop(); Toast.Show(L.T("Windows has no voice for this language: {0}", Languages.DisplayName(language)), ToastKind.Info); return; }
            synthesizer.Voice = voice;
            var stream = await synthesizer.SynthesizeTextToStreamAsync(text.Length > 5000 ? text[..5000] : text);
            if (Current != text) return;
            var player = s_player = new MediaPlayer { Source = MediaSource.CreateFromStream(stream, stream.ContentType) };
            player.MediaEnded += (_, _) => Ui.Post(() => { if (s_player == player) Stop(); });
            player.Play();
        });
    }

    public static void Stop()
    {
        s_player?.Dispose();
        (s_player, bool spoke, Current) = (null, Current is not null, null);
        if (spoke) Changed?.Invoke();
    }
}
