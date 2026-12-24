using System.Runtime.InteropServices;
using OpenMSnip.Core;
using OpenMSnip.Native;
using Windows.Networking.Connectivity;

namespace OpenMSnip.Services;

/// <summary>
/// Installs a newer release without a question. It is downloaded in the background and installed while nobody uses the computer and
/// nothing would be lost: no picture is open or pinned, and nothing is captured or recorded. Somebody who works without a break
/// is told once that it is ready, and can install it at once. Used from the UI thread only.
/// </summary>
public static class AutoUpdate
{
    static readonly TimeSpan s_step = TimeSpan.FromSeconds(30), s_between = TimeSpan.FromHours(6), s_retry = TimeSpan.FromMinutes(30), s_pause = TimeSpan.FromMinutes(1);
    static DateTime s_nextDownload;
    /// <summary>The release that a message has told about. Nobody wants to read it twice.</summary>
    static string s_told = "";

    // Replaced by tests.
    internal static Func<TimeSpan> SinceInput = Win32.SinceInput;
    internal static Func<bool> Alone = OnlyToolbar;
    internal static Func<bool> Metered = IsMetered;
    /// <summary>A film, a game or a presentation covers a whole display.</summary>
    internal static Func<bool> FullScreen = static () => Displays.All().Any(WindowFinder.IsFullScreen);

    public static bool IsOn => App.Config is { LookForUpdates: true, InstallUpdates: true };

    public static void Start() => Controls.Ui.Run("update", async () => { while (true) { await Task.Delay(s_step); await StepAsync(); } });

    /// <summary>Does the next thing that is due, if there is one.</summary>
    internal static async Task StepAsync()
    {
        if (!IsOn) return;
        switch (Updater.State)
        {
            case UpdateState.Checking or UpdateState.Downloading: return;
            case UpdateState.Ready ready:
                if (IsWanted(ready.Offer) && IsFree()) Install(ready.Offer); else Announce(ready.Offer);
                return;
            case UpdateState.Idle or UpdateState.Current or UpdateState.NoRelease or UpdateState.Failed or UpdateState.Available:
                if (Updater.IsOlderThan(s_between)) { Updater.LookQuietly(s_retry); return; }
                break;
        }
        if (Updater.State is not UpdateState.Available { Offer: var offer } || !IsWanted(offer) || DateTime.UtcNow < s_nextDownload) return;
        s_nextDownload = DateTime.UtcNow + s_between;
        if (Metered() || !Updater.CanInstall) return;
        await Updater.DownloadAsync(quietly: true);
        if (Updater.State is UpdateState.Ready { Offer: var fresh }) Announce(fresh);
    }

    /// <summary>One attempt for each release. A program folder that refuses the new files would otherwise restart the program again and again.</summary>
    static bool IsWanted(Offer offer) => App.Config.UpdateTried != offer.Version;

    static bool IsFree() => !Updater.Busy() && !DelayedCapture.IsRunning && App.Controller is not { Pins.Count: > 0 } && SinceInput() >= s_pause && Alone();

    static void Install(Offer offer)
    {
        App.Config.UpdateTried = offer.Version;
        App.SaveConfig();
        Restart();
    }

    /// <summary>The toolbar comes back as it was, but does not take the keyboard from a program that is in use.</summary>
    static void Restart() => Updater.Restart(MainBar.IsHidden ? "--toolbar-hidden" : MainBar.IsOpen ? "--toolbar" : Startup.Background);

    /// <summary>Tells whoever works at the computer that the release is ready. While that would disturb, it waits for the next step.</summary>
    static void Announce(Offer offer)
    {
        if (s_told == offer.Version || SinceInput() >= s_pause || Updater.Busy() || DelayedCapture.IsRunning || Toast.Current != 0 || FullScreen()) return;
        s_told = offer.Version;
        Toast.Show(L.T("Version {0} is ready", offer.Version), ToastKind.Info, seconds: 15, detail: L.T("OpenMSnip installs it when you take a break and no picture is open or pinned."),
            actions: new ToastAction(L.T("Restart and install"), Restart));
    }

    /// <summary>Shows a message as soon as somebody is there to read it.</summary>
    internal static void Tell(Action message)
    {
        if (SinceInput() < TimeSpan.FromSeconds(5)) message(); else Controls.Ui.After(2000, () => Tell(message));
    }

    /// <summary>No window of the program is open, not even a minimized one, and no film or presentation would be disturbed.</summary>
    static bool OnlyToolbar() => WindowFinder.OwnVisible().All(w => Win32.WindowText(w) == MainBar.Title) && !FullScreen();

    static bool IsMetered()
    {
        try { return NetworkInformation.GetInternetConnectionProfile()?.GetConnectionCost().NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable; }
        catch (COMException e) { Log.Warn("update", "Windows does not tell the kind of the connection", e); return false; }
    }

    internal static void Reset() => (s_nextDownload, s_told) = (default, "");
}
