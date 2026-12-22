using AwAUI;
using AwAUI.Controls;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Settings;

public sealed partial class SettingsView
{
    readonly Dictionary<string, string> _pendingSecrets = [];
    string? _open, _testResult;
    bool _testing, _adding;

    /// <summary>Keys are encrypted for the Windows account and never written to config.json.</summary>
    Div Secret(string name, string id) => Field(name, L.T("Stored encrypted for your Windows account."), _pendingSecrets.TryGetValue(id, out var typed) ? typed : SecretStore.Get(id), v =>
    {
        _pendingSecrets[id] = v;
        Ui.After(600, () => { if (_pendingSecrets.TryGetValue(id, out var now) && now == v) { SecretStore.Set(id, v); _pendingSecrets.Remove(id); } });
    }, secret: true);

    IEnumerable<Node> Translation()
    {
        IReadOnlyList<(string, string)> targets = [.. Languages.All.Where(l => l.Code != Languages.Auto).Select(l => (l.Code, Languages.DisplayName(l.Code)))];
        IReadOnlyList<(string, string)> enabled = [("", L.T("First enabled service")), .. C.Translators.Where(t => t.Enabled).Select(t => (t.Id, t.DisplayName))];
        var nodes = new List<Node>
        {
            Card(
                Choice(L.T("Translate from"), null, [(Languages.Auto, L.T("Detect language")), .. targets], C.TranslateFrom, v => C.TranslateFrom = v),
                Choice(L.T("Translate into"), null, targets, C.TranslateTo, v => C.TranslateTo = v),
                Choice(L.T("Second language"), L.T("Used when the text is already in the first one."), targets, C.TranslateSecond, v => C.TranslateSecond = v),
                Choice(L.T("Service for pictures and replacing"), null, enabled, C.MainTranslator, v => C.MainTranslator = v),
                Choice(L.T("Window position"), null, [(TranslateWindowPlacement.FollowCursor, L.T("Near the pointer")), (TranslateWindowPlacement.ScreenCenter, L.T("Center of the screen")), (TranslateWindowPlacement.RememberLast, L.T("Last position"))], C.TranslatePlacement, v => C.TranslatePlacement = v)),
            Group(L.T("Services")),
            Card([.. C.Translators.SelectMany(ServiceRows)]),
            new Div { Class = "row", Style = "margin-top:10px", Children = [Action("plus", L.T("Add a service"), () => { _adding = !_adding; Invalidate(); }, primary: true)] },
        };
        if (_adding)
        {
            nodes.Add(Group(L.T("Language models")));
            nodes.Add(new Div { Class = "row", Style = "flex-wrap:wrap", Children = [.. LlmPresets.All.Select(p => Action("plus", p.Name, () => Add(new TranslatorProfile { Kind = p.Kind, Name = p.Name, Endpoint = p.Endpoint, Model = p.Model })))] });
            nodes.Add(Group(L.T("Translation services")));
            nodes.Add(new Div { Class = "row", Style = "flex-wrap:wrap", Children = [.. Enum.GetValues<TranslatorKind>().Where(k => !new TranslatorProfile { Kind = k }.IsLlm).Select(k => Action("plus", TranslatorProfile.DefaultName(k), () => Add(new TranslatorProfile { Kind = k })))] });
        }
        return nodes;
    }

    void Add(TranslatorProfile profile) => Set(() => { C.Translators.Add(profile); (_open, _adding, _testResult) = (profile.Id, false, null); });

    void Change(string id, Func<TranslatorProfile, TranslatorProfile> change) => C.Translators = [.. C.Translators.Select(t => t.Id == id ? change(t) : t)];

    IEnumerable<Node> ServiceRows(TranslatorProfile t)
    {
        bool open = _open == t.Id;
        yield return Row(t.DisplayName, t.IsLlm ? t.Model : t.Kind == TranslatorKind.Google ? L.T("Works without a key") : null,
            new AwAUI.Controls.ToggleSwitch { IsChecked = t.Enabled, IsCheckedChanged = v => Set(() => Change(t.Id, x => x with { Enabled = v })) },
            Ui.IconButton("settings", L.T("Edit"), _ => { _open = open ? null : t.Id; _testResult = null; Invalidate(); }, open),
            Ui.IconButton("trash", L.T("Remove"), _ => Remove(t), css: "danger"));
        if (!open) yield break;
        yield return Field(L.T("Name"), null, t.Name, v => Change(t.Id, x => x with { Name = v }), TranslatorProfile.DefaultName(t.Kind));
        if (t.IsLlm || t.Kind is TranslatorKind.DeepL or TranslatorKind.Microsoft or TranslatorKind.Webhook)
            yield return Field(L.T("Address"), t.Endpoint.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !t.Endpoint.Contains("127.0.0.1") && !t.Endpoint.Contains("localhost") ? L.T("This address is not encrypted.") : null,
                t.Endpoint, v => Change(t.Id, x => x with { Endpoint = v.Trim() }), "https://");
        if (t.IsLlm) yield return Field(L.T("Model"), null, t.Model, v => Change(t.Id, x => x with { Model = v.Trim() }));
        if (TranslatorProfile.AccountLabel(t.Kind) is { } account) yield return Field(account, null, t.Account, v => Change(t.Id, x => x with { Account = v.Trim() }));
        if (t.Kind != TranslatorKind.Google)
            yield return Secret(t.Kind is TranslatorKind.Tencent or TranslatorKind.Baidu or TranslatorKind.Youdao ? L.T("Secret key") : L.T("API key"), t.Id);
        if (t.IsLlm) yield return Field(L.T("Instructions"), L.T("Optional. Replaces the built-in instructions for the model."), t.Prompt, v => Change(t.Id, x => x with { Prompt = v }));
        if (t.Kind == TranslatorKind.Webhook)
        {
            yield return Field(L.T("Request body"), L.T("JSON with {{text}}, {{from}} and {{to}}."), t.BodyTemplate, v => Change(t.Id, x => x with { BodyTemplate = v }));
            yield return Field(L.T("Path of the result"), L.T("For example data.text"), t.ResponsePath, v => Change(t.Id, x => x with { ResponsePath = v.Trim() }));
        }
        var page = LlmPresets.All.FirstOrDefault(p => p.Kind == t.Kind && p.Endpoint == t.Endpoint)?.KeyPage;
        yield return Row("", _testResult, page is null ? null : Action("external", L.T("Get a key"), () => ImageActions.OpenLink(page)), Action("play", _testing ? L.T("Testing…") : L.T("Test"), () => Test(t.Id), enabled: !_testing));
    }

    void Remove(TranslatorProfile t) => Ui.Run("settings", async () =>
    {
        bool hasKey = SecretStore.Get(t.Id).Length > 0;
        if (hasKey && !await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Remove {0}?", t.DisplayName), L.T("Its key is deleted from this computer."), L.T("Remove"), L.T("Cancel"), destructive: true)) return;
        _pendingSecrets.Remove(t.Id);
        SecretStore.Set(t.Id, "");
        Set(() => C.Translators.RemoveAll(x => x.Id == t.Id));
    });

    void Test(string id) => Ui.Run("settings", async () =>
    {
        if (C.Translators.FirstOrDefault(t => t.Id == id) is not { } profile) return;
        (_testing, _testResult) = (true, null);
        Invalidate();
        var secret = _pendingSecrets.TryGetValue(id, out var typed) ? typed : SecretStore.Get(id);
        try { _testResult = "Hello, world → " + await Translator.Shared.TranslateAsync(profile, secret, "Hello, world", "en", C.TranslateTo == "en" ? C.TranslateSecond : C.TranslateTo); }
        catch (Exception e) when (e is ServiceException or HttpRequestException or OperationCanceledException or UriFormatException or InvalidOperationException) { _testResult = Translator.Explain(e); }
        _testing = false;
        Invalidate();
    });

    // ---- about ----

    IEnumerable<Node> About() =>
    [
        Card(
            Row($"OpenMSnip {App.Version}", L.T("An unofficial Windows port of MSnip by xy-tuoren, built with AwAUI.")),
            UpdateRow(),
            Switch(L.T("Tell me about new versions"), L.T("Asks GitHub when this window or the tray menu opens, at most every ten minutes. Nothing is installed without you."), C.LookForUpdates, v => C.LookForUpdates = v),
            Row(L.T("License"), "PolyForm Noncommercial 1.0.0", Action("external", L.T("Read"), Notices.Open)),
            Row(L.T("Source code"), UpdateFeed.Repository, Action("external", L.T("Open"), () => ImageActions.OpenLink(UpdateFeed.Repository))),
            Row(L.T("Original project"), "https://github.com/xy-tuoren/MSnip", Action("external", L.T("Open"), () => ImageActions.OpenLink("https://github.com/xy-tuoren/MSnip"))),
            Row(L.T("Log files"), Log.Directory, Action("folder", L.T("Open"), () => ImageActions.Reveal(Log.Directory))),
            Row(L.T("Report a problem"), L.T("Copies the version, the displays, switches and the end of the log. Names, folders, addresses and keys are left out."), Action("copy", L.T("Copy diagnostics"), CopyDiagnostics))),
        .. ReleaseText(),
        new Text("Required Notice: Copyright (c) 2026 xy-tuoren (https://github.com/xy-tuoren/MSnip)") { Class = "st-note", Style = "margin:12px 2px" },
    ];

    static Node UpdateRow()
    {
        var version = Updater.Release?.Version.ToString(3);
        Node Check() => Action("retry", L.T("Check now"), () => Ui.Run("update", Updater.CheckAsync));
        Node Page(string label) => Action("external", label, () => ImageActions.OpenLink(Updater.Release!.Page));
        return Updater.State switch
        {
            UpdateState.Checking => Row(L.T("Updates"), L.T("Checking…")),
            UpdateState.Current => Row(L.T("Updates"), L.T("You have the newest version"), Check()),
            UpdateState.NoRelease => Row(L.T("Updates"), L.T("There is no release yet"), Check()),
            UpdateState.Available when Updater.CanInstall => Row(L.T("Version {0} is available", version), L.T("OpenMSnip downloads it, closes and starts again."), Page(L.T("Details")), Action("save", L.T("Install"), Install, primary: true)),
            UpdateState.Available => Row(L.T("Version {0} is available", version), L.T("This copy cannot replace itself. Download the new version from its page."), Page(L.T("Open"))),
            UpdateState.Downloading => Row(L.T("Version {0} is available", version), L.T("Downloading… {0} %", (int)(Updater.Progress * 100)), new ProgressBar { Class = "st-progress", Value = Updater.Progress * 100 }, Action("close", L.T("Cancel"), Updater.Cancel)),
            UpdateState.Ready => Row(L.T("Version {0} is ready", version), L.T("Finish the screenshot or recording first."), Action("retry", L.T("Restart and install"), Updater.Restart, primary: true)),
            UpdateState.Failed => Row(L.T("Updates"), Updater.Error, Check()),
            _ => Row(L.T("Updates"), L.T("Asks GitHub for the newest release."), Check()),
        };
    }

    static void Install() => Ui.Run("update", async () =>
    {
        await Updater.RefreshAsync();
        if (Updater.State != UpdateState.Available || !Updater.CanInstall || Updater.Release is not { Asset: { } asset } release) return;
        if (!await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Install version {0}?", release.Version.ToString(3)), L.T("Downloads {0} MB from GitHub. OpenMSnip then closes and starts again; pinned pictures are closed.", Math.Max(1, (asset.Size + 500_000) / 1_000_000)), L.T("Install"), L.T("Cancel"), destructive: false)) return;
        await Updater.DownloadAsync();
    });
}
