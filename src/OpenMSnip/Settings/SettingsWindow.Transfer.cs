using System.Globalization;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Settings;

public sealed partial class SettingsView
{
    /// <summary>What was in use before the last import, until the program ends.</summary>
    static AppConfig? s_beforeImport;

    static IEnumerable<Node> TransferRows() =>
    [
        Group(L.T("Settings file")),
        Card(
            Row(L.T("Export the settings"), L.T("For another computer. Keys, accounts and your folders are left out."), Action("save", L.T("Export…"), ExportSettings)),
            Row(L.T("Import settings"), L.T("Replaces the settings here. Keys that are stored on this computer stay."), s_beforeImport is null ? null : Action("undo", L.T("Undo the import"), UndoImport), Action("folder", L.T("Import…"), ImportSettings))),
    ];

    static FilePickerFileType JsonFiles() { var type = new FilePickerFileType("JSON"); type.Patterns.Add("*.json"); return type; }

    static void ExportSettings() => Ui.Run("settings", async () =>
    {
        var options = new FilePickerOptions { Title = L.T("Export the settings"), SuggestedFileName = ConfigTransfer.FileName(DateTime.Now), DefaultExtension = "json" };
        options.FileTypes.Add(JsonFiles());
        var picked = await Application.Current!.Platform.Files.PickSaveFileAsync(options);
        if (picked.Status != PickerStatus.Ok || picked.Value?.Path is not { } path) return;
        try { await File.WriteAllTextAsync(path, ConfigTransfer.Export(C)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast.Show(L.T("Could not save: {0}", e.Message), ToastKind.Error); return; }
        Toast.Show(L.T("Saved: {0}", Path.GetFileName(path)), actions: new ToastAction(L.T("Show in folder"), () => ImageActions.Reveal(path)));
    });

    static void ImportSettings() => Ui.Run("settings", async () =>
    {
        var options = new FilePickerOptions { Title = L.T("Import settings") };
        options.FileTypes.Add(JsonFiles());
        var picked = await Application.Current!.Platform.Files.PickFilesAsync(options);
        if (picked.Status != PickerStatus.Ok || picked.Value is not [{ Path: var path }, ..]) return;
        string json;
        try { json = new FileInfo(path).Length > ConfigTransfer.MaxLength ? "" : await File.ReadAllTextAsync(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast.Show(L.T("Could not open: {0}", e.Message), ToastKind.Error); return; }
        switch (ConfigTransfer.Import(json, C))
        {
            case ImportResult.NotSettings: Toast.Show(L.T("This file does not hold settings of OpenMSnip"), ToastKind.Error); break;
            case ImportResult.Read read:
                // Text can be sent to these from now on, so they are named.
                var question = read.NewAddresses.Count == 0 ? L.T("Your present settings are replaced. You can undo this until OpenMSnip closes.")
                    : L.T("Your present settings are replaced. You can undo this until OpenMSnip closes.") + "\n\n" + L.T("The file adds translation services at these addresses: {0}", string.Join(", ", read.NewAddresses));
                if (!await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Import these settings?"), question, L.T("Import"), L.T("Cancel"))) return;
                var before = s_beforeImport = C;
                Use(read.Config);
                Toast.Show(L.T("The settings were imported"), seconds: 8, actions: new ToastAction(L.T("Undo"), () => { if (s_beforeImport == before) UndoImport(); }));
                break;
        }
    });

    static void UndoImport()
    {
        if (s_beforeImport is not { } before) return;
        s_beforeImport = null;
        Use(before);
        Toast.Show(L.T("Your settings are back"));
    }

    static void Use(AppConfig config)
    {
        App.Replace(config);
        s_view?.Invalidate();
    }

    // ---- problem report ----

    static void CopyDiagnostics() => Ui.Run("settings", async () =>
    {
        var displays = Displays.All().Select(d => string.Create(CultureInfo.InvariantCulture, $"{d.Bounds.Width} × {d.Bounds.Height}, {d.Scale * 100:0} %"));
        var text = await Task.Run(() => ProblemReport.Create(App.Version, displays, C, Log.Tail()));
        ImageActions.CopyText(text, L.T("Copied. Read it before you send it to somebody."));
    });
}
