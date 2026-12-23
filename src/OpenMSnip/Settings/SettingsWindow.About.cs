using AwAUI;
using AwAUI.Controls;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Settings;

public sealed partial class SettingsView
{
    const string Original = "https://github.com/xy-tuoren/MSnip";

    IEnumerable<Node> About() =>
    [
        Card(
            Row($"OpenMSnip {App.Version}", L.T("An unofficial Windows port of MSnip by xy-tuoren, built with AwAUI.")),
            UpdateRow(),
            Switch(L.T("Tell me about new versions"), L.T("Asks GitHub when this window or the tray menu opens, at most every ten minutes."), C.LookForUpdates, v => C.LookForUpdates = v),
            C.LookForUpdates ? Switch(L.T("Install new versions automatically"), L.T("Looks every six hours. Installs while you do not use the computer and no picture is open or pinned."), C.InstallUpdates, v => C.InstallUpdates = v) : null,
            Row(L.T("License"), "PolyForm Noncommercial 1.0.0", Action("external", L.T("Read"), Notices.Open)),
            Row(L.T("Source code"), UpdateFeed.Repository, Action("external", L.T("Open"), () => ImageActions.OpenLink(UpdateFeed.Repository))),
            Row(L.T("Original project"), Original, Action("external", L.T("Open"), () => ImageActions.OpenLink(Original))),
            Row(L.T("Log files"), Log.Directory, Action("folder", L.T("Open"), () => ImageActions.Reveal(Log.Directory))),
            Row(L.T("Report a problem"), L.T("Copies the version, the displays, switches and the end of the log. Names, folders, addresses and keys are left out."), Action("copy", L.T("Copy diagnostics"), CopyDiagnostics))),
        .. ReleaseText(),
        new Text($"Required Notice: Copyright (c) 2026 xy-tuoren ({Original})") { Class = "st-note st-legal" },
    ];

    static Node UpdateRow()
    {
        return Updater.State switch
        {
            UpdateState.Idle => Row(L.T("Updates"), L.T("Asks GitHub for the newest release."), Check()),
            UpdateState.Checking => Row(L.T("Updates"), L.T("Checking…")),
            UpdateState.Current => Row(L.T("Updates"), L.T("You have the newest version"), Check()),
            UpdateState.NoRelease => Row(L.T("Updates"), L.T("There is no release yet"), Check()),
            UpdateState.Available a when Updater.CanInstall => Row(Found(a.Offer), L.T("OpenMSnip downloads it, closes and starts again."), Page(L.T("Details"), a.Offer), Action("save", L.T("Install"), Install, primary: true)),
            UpdateState.Available a => Row(Found(a.Offer), L.T("This copy cannot replace itself. Download the new version from its page."), Page(L.T("Open"), a.Offer)),
            UpdateState.Downloading d => Row(Found(d.Offer), L.T("Downloading… {0} %", d.Percent), new ProgressBar { Class = "st-progress", Value = d.Percent }, Action("close", L.T("Cancel"), Updater.Cancel)),
            UpdateState.Ready r => Row(L.T("Version {0} is ready", r.Offer.Version), AutoUpdate.IsOn ? L.T("OpenMSnip installs it when you take a break and no picture is open or pinned.") : L.T("Finish the screenshot or recording first."), Action("retry", L.T("Restart and install"), Updater.Restart, primary: true)),
            UpdateState.Failed f => Row(L.T("Updates"), f.Message, Check()),
        };

        static string Found(Offer offer) => L.T("Version {0} is available", offer.Version);
        static Node Check() => Action("retry", L.T("Check now"), () => Ui.Run("update", Updater.CheckAsync));
        static Node Page(string label, Offer offer) => Action("external", label, () => ImageActions.OpenLink(offer.Release.Page));
    }

    static void Install() => Ui.Run("update", async () =>
    {
        await Updater.RefreshAsync();
        if (!Updater.CanInstall || Updater.State is not UpdateState.Available { Offer: { Release.Asset: { } asset } offer }) return;
        if (!await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Install version {0}?", offer.Version), L.T("Downloads {0} MB from GitHub. OpenMSnip then closes and starts again; pinned pictures are closed.", Math.Max(1, (asset.Size + 500_000) / 1_000_000)), L.T("Install"), L.T("Cancel"), destructive: false)) return;
        await Updater.DownloadAsync();
    });

    /// <summary>What is new in the release that is offered.</summary>
    static IEnumerable<Node> ReleaseText()
    {
        if (Updater.Offer is not { Notes.Length: > 0 } offer) yield break;
        var title = L.T("New in version {0}", offer.Version);
        yield return Group(title);
        yield return new Div { Class = "st-card st-notes", AriaLabel = title, Children = [new Text(offer.Notes)] };
    }
}
