using AwAUI;
using AwAUI.Controls;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;
using OpenMSnip.Translation;

namespace OpenMSnip.Settings;

/// <summary>The rows of one translation service, and the fields for its key, address and model.</summary>
public sealed partial class SettingsView
{
    /// <summary>What the test of a service shows.</summary>
    closed record ServiceTest
    {
        public sealed record Running : ServiceTest;
        public sealed record Answered(string Text) : ServiceTest;
        public sealed record Failed(string Error) : ServiceTest;
    }

    /// <summary>The list of models that a service offers.</summary>
    closed record Models
    {
        public sealed record Loading : Models;
        public sealed record Loaded(IReadOnlyList<string> Names) : Models;
        public sealed record Failed(string Error) : Models;
    }

    /// <summary>Typed keys that are stored after a short pause.</summary>
    readonly Dictionary<string, string> _pendingSecrets = [];
    readonly HashSet<string> _shownSecrets = [];
    /// <summary>The service whose fields are visible.</summary>
    string? _open;
    ServiceTest? _trial;
    Models? _models;

    string KnownSecret(string id) => _pendingSecrets.TryGetValue(id, out var typed) ? typed : SecretStore.Get(id);
    Dispatcher Desk => new(C, Translator.Shared, KnownSecret);

    void TypeSecret(string id, string value)
    {
        if (value == KnownSecret(id)) return;
        _pendingSecrets[id] = value;
        Ui.After(600, () => { if (_pendingSecrets.TryGetValue(id, out var now) && now == value) { SecretStore.Set(id, value); _pendingSecrets.Remove(id); } });
        Invalidate();
    }

    /// <summary>Keys are encrypted for the Windows account and never written to config.json.</summary>
    Div Secret(string name, string id, string? note = null, string watermark = "")
    {
        bool shown = _shownSecrets.Contains(id);
        return Row(name, note ?? L.T("Stored encrypted for your Windows account."),
            new TextBox { Class = "st-field", Text = KnownSecret(id), Watermark = watermark, IsPassword = !shown, TextChanged = v => TypeSecret(id, v) },
            Ui.IconButton("eye", shown ? L.T("Hide the key") : L.T("Show the key"), _ => { if (!_shownSecrets.Remove(id)) _shownSecrets.Add(id); Invalidate(); }, shown),
            Ui.IconButton("paste", L.T("Paste from the clipboard"), _ => Ui.Run("settings", async () => { if (await Application.Current!.Platform.Clipboard.GetTextAsync() is { } text) TypeSecret(id, text.Trim()); })));
    }

    void Add(TranslatorProfile profile) => Set(() => { C.Translators.Add(profile); (_adding, _open, _trial, _models) = (false, profile.Id, null, null); });

    void Change(string id, Func<TranslatorProfile, TranslatorProfile> change) => C.Translators = [.. C.Translators.Select(t => t.Id == id ? change(t) : t)];

    void MoveService(TranslatorProfile t, int by) => Set(() =>
    {
        int at = C.Translators.IndexOf(t);
        (C.Translators[at], C.Translators[at + by]) = (C.Translators[at + by], C.Translators[at]);
    });

    void Edit(string? id) { (_open, _trial, _models, _search) = (id, null, null, null); Invalidate(); }

    IEnumerable<Node> ServiceRows(TranslatorProfile t)
    {
        bool open = _open == t.Id;
        int at = C.Translators.IndexOf(t);
        yield return Row(t.DisplayName, t.IsLlm ? t.Model : t.Kind == TranslatorKind.Google ? L.T("Works without a key") : null,
            t.Enabled && Desk.Missing(t) is { } missing ? new Text(missing) { Class = "st-note st-warn" } : null,
            C.Translators.Count > 1 ? Ui.IconButton("chevron-down", L.T("Move {0} up", t.DisplayName), _ => MoveService(t, -1), enabled: at > 0, css: "turned") : null,
            C.Translators.Count > 1 ? Ui.IconButton("chevron-down", L.T("Move {0} down", t.DisplayName), _ => MoveService(t, 1), enabled: at < C.Translators.Count - 1) : null,
            new ToggleSwitch { IsChecked = t.Enabled, IsCheckedChanged = v => Set(() => Change(t.Id, x => x with { Enabled = v })) },
            Ui.IconButton("settings", L.T("Edit"), _ => Edit(open ? null : t.Id), open),
            Ui.IconButton("trash", L.T("Remove"), _ => Remove(t), css: "danger"));
        if (!open) yield break;
        void Save(Func<TranslatorProfile, TranslatorProfile> change) => Change(t.Id, change);
        yield return Field(L.T("Name"), null, t.Name, v => Save(x => x with { Name = v }), TranslatorProfile.DefaultName(t.Kind));
        if (t.IsLlm)
            yield return Choice(L.T("Protocol"), L.T("How the server wants to be asked. Most use that of OpenAI."),
                [(TranslatorKind.OpenAiChat, "OpenAI Chat"), (TranslatorKind.OpenAiResponses, "OpenAI Responses"), (TranslatorKind.Anthropic, "Anthropic"), (TranslatorKind.Gemini, "Gemini")], t.Kind, v => Save(x => x with { Kind = v }));
        yield return Field(L.T("Address"), t.Endpoint.Trim().StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !TranslatorProfile.IsLocal(t.Endpoint) ? L.T("This address is not encrypted.") : t.IsLlm || t.Kind == TranslatorKind.Webhook ? null : L.T("Only for a mirror or a server of your own."),
            t.Endpoint, v => Save(x => x with { Endpoint = v.Trim() }), TranslatorProfile.OfficialAddress(t.Kind));
        if (t.IsLlm) foreach (var row in ServiceModelRows(t)) yield return row;
        if (TranslatorProfile.AccountLabel(t.Kind) is { } account) yield return Field(account, null, t.Account, v => Save(x => x with { Account = v.Trim() }));
        if (t.Kind == TranslatorKind.Tencent) yield return Field(L.T("Region of the data center"), null, t.Region, v => Save(x => x with { Region = v.Trim() }), TranslatorProfile.DefaultRegion);
        if (t.Kind != TranslatorKind.Google) yield return Secret(t.Kind is TranslatorKind.Tencent or TranslatorKind.Baidu or TranslatorKind.Youdao ? L.T("Secret key") : L.T("API key"), t.Id);
        if (t.HasHeaders) yield return Secret(L.T("Extra headers"), TranslatorProfile.HeadersSecret(t.Id), L.T("Optional, as JSON. Stored encrypted like the key."), """{"X-Name": "value"}""");
        if (t.IsLlm) yield return Area(L.T("Instructions"), L.T("Optional. Replaces the built-in instructions for translating. {from} and {to} stand for the languages."), t.Prompt, v => Save(x => x with { Prompt = v }));
        if (t.Kind == TranslatorKind.Webhook)
        {
            yield return Area(L.T("Request body"), L.T("JSON with {{text}}, {{from}} and {{to}}."), t.BodyTemplate, v => Save(x => x with { BodyTemplate = v }));
            yield return Field(L.T("Path of the result"), L.T("For example data.text"), t.ResponsePath, v => Save(x => x with { ResponsePath = v.Trim() }));
        }
        var page = LlmPresets.All.FirstOrDefault(p => p.Kind == t.Kind && p.Endpoint == t.Endpoint)?.KeyPage ?? TranslatorProfile.KeyPage(t.Kind);
        yield return Row("", _trial switch { null or ServiceTest.Running => null, ServiceTest.Answered a => a.Text, ServiceTest.Failed f => f.Error },
            page is null ? null : Action("external", L.T("Get a key"), () => ImageActions.OpenLink(page)),
            Action("play", _trial is ServiceTest.Running ? L.T("Testing…") : L.T("Test"), () => TestService(t.Id), enabled: _trial is not ServiceTest.Running));
    }

    /// <summary>A text of several lines below its name.</summary>
    Div Area(string name, string? note, string value, Action<string> set)
    {
        var row = Row(name, note);
        row.Class = "st-row st-tall";
        row.Children!.Add(Ui.TextArea(value, v => Set(() => set(v)), "height:74px"));
        return row;
    }

    // ---- models ----

    IEnumerable<Node> ServiceModelRows(TranslatorProfile t)
    {
        var name = L.T("Model");
        bool open = _search?.Row == name;
        yield return Row(name, _models switch { null or Models.Loaded => null, Models.Loading => L.T("Loading the list…"), Models.Failed f => f.Error },
            new TextBox { Class = "st-field", Text = t.Model, TextChanged = v => { if (v != t.Model) Set(() => Change(t.Id, x => x with { Model = v.Trim() })); } },
            Ui.IconButton("search", L.T("Choose from the list of the service"), _ => { if (open) CloseSearch(); else LoadModels(t); }, open));
        if (open) yield return new Div { Class = "st-search", Key = "list of models", Children = [_search!.Value.List] };
    }

    void LoadModels(TranslatorProfile t)
    {
        var list = new SearchList(Find, t.Model, L.T("Search for a model"), L.T("The service has not sent a list. Type the name of the model."), v => { _search = null; Set(() => Change(t.Id, x => x with { Model = v })); }, CloseSearch);
        (_search, _models) = ((L.T("Model"), list), new Models.Loading());
        Invalidate();
        Ui.Run("settings", async () =>
        {
            Models result;
            try { result = new Models.Loaded(await Desk.ModelsAsync(t, KnownSecret(t.Id), KnownSecret(TranslatorProfile.HeadersSecret(t.Id)))); }
            catch (Exception e) when (IsServiceTestError(e)) { result = new Models.Failed(Translator.Explain(e)); }
            if (_open != t.Id) return;
            _models = result;
            list.Refresh();
            Invalidate();
        });

        // The usual models are there at once and stay when the service has no list.
        IReadOnlyList<SearchList.Item> Find(string query)
        {
            var names = LlmClient.KnownModels(t).Concat(_models is Models.Loaded loaded ? loaded.Names : []).Distinct().Where(m => m.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));
            return [.. names.Select(m => new SearchList.Item(m, m))];
        }
    }

    // ---- commands ----

    static bool IsServiceTestError(Exception e) => TranslationServices.IsServiceError(e) || e is UriFormatException or InvalidOperationException;

    void Remove(TranslatorProfile t) => Ui.Run("settings", async () =>
    {
        string[] secrets = [t.Id, TranslatorProfile.HeadersSecret(t.Id)];
        if (secrets.Any(id => KnownSecret(id).Length > 0) && !await Application.Current!.Platform.Dialogs.ConfirmAsync(L.T("Remove {0}?", t.DisplayName), L.T("Its key is deleted from this computer."), L.T("Remove"), L.T("Cancel"), destructive: true)) return;
        foreach (var id in secrets) { _pendingSecrets.Remove(id); SecretStore.Set(id, ""); }
        Set(() =>
        {
            C.Translators.RemoveAll(x => x.Id == t.Id);
            C.WindowTranslators = [.. C.WindowTranslators.Where(id => id != t.Id)];
            if (C.MainTranslator == t.Id) C.MainTranslator = "";
            if (C.BackupTranslator == t.Id) C.BackupTranslator = "";
        });
    });

    void TestService(string id) => Ui.Run("settings", async () =>
    {
        if (C.Translators.FirstOrDefault(t => t.Id == id) is not { } profile) return;
        _trial = new ServiceTest.Running();
        Invalidate();
        ServiceTest result;
        try
        {
            var answer = await Desk.AskAsync(TextTask.Translate, profile, "Hello, world", "en", C.TranslateTo == "en" ? C.TranslateSecond : C.TranslateTo);
            result = new ServiceTest.Answered($"Hello, world → {answer.Text} ({answer.Seconds:0.0} s)");
        }
        catch (Exception e) when (IsServiceTestError(e)) { result = new ServiceTest.Failed(Translator.Explain(e)); }
        if (_open == id) { _trial = result; Invalidate(); }
    });
}
