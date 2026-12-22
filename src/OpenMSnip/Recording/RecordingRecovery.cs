using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Recording;

/// <summary>Offers the recordings that an earlier run could not finish.</summary>
public static class RecordingRecovery
{
    static readonly List<FrameSpool> s_found = [];

    /// <summary>The tray menu has an item as long as this is true.</summary>
    public static bool HasAny => s_found.Count > 0;

    /// <summary>Looks for recordings in the background. Changed is called when there are some, and again when they are gone.</summary>
    public static void Search(Action changed) => Ui.Run("record", async () =>
    {
        s_found.AddRange(await Task.Run(FrameSpool.Unfinished));
        if (!HasAny) return;
        changed();
        Toast.Show(L.T("A recording was not finished"), ToastKind.Info, seconds: 20, detail: L.T("From {0}, {1} long", s_found[0].Started.ToString("g"), RecordingBar.Time(s_found[0].Duration)),
            actions: [new ToastAction(L.T("Open"), () => Open(changed)), new ToastAction(L.T("Delete"), () => Delete(changed))]);
    });

    /// <summary>Opens the newest one in the editor.</summary>
    public static void Open(Action changed)
    {
        if (!HasAny) return;
        var spool = s_found[0];
        s_found.RemoveAt(0);
        ClipEditor.Show(Clip.Recover(spool));
        changed();
    }

    public static void Delete(Action changed)
    {
        foreach (var spool in s_found) Clip.Recover(spool).Dispose();
        s_found.Clear();
        changed();
    }

    /// <summary>The program ends; the files stay for the next start.</summary>
    public static void Leave()
    {
        foreach (var spool in s_found) spool.Leave();
        s_found.Clear();
    }
}
