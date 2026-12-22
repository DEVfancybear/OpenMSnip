using AwAUI;
using AwAUI.Controls;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>Translates typed or selected text with every enabled service at once.</summary>
public sealed class TranslateView : Component
{
    sealed class Card(TranslatorProfile profile)
    {
        public TranslatorProfile Profile => profile;
        public string Text = "";
        public string? Error;
        public bool Busy;
    }

    static Window? s_window;
    static TranslateView? s_view;

    readonly List<Card> _cards = [];
    readonly nint _origin;
    string _source, _usedTarget = "";
    int _version;
    CancellationTokenSource _cancel = new();

    TranslateView(string text, nint origin) { (_source, _origin) = (text, origin); Start(); }

    /// <summary>Shows the window, or gives the open one a new text.</summary>
    public static void Show(string text, PixelRect? near = null, nint origin = 0)
    {
        if (s_window is { IsClosed: false } open && s_view is { } view && origin == view._origin)
        {
            view.SetSource(text);
            open.ForceForeground();
            return;
        }
        s_window?.Close();
        s_view = new TranslateView(text, origin);
        var cursor = Win32.CursorPosition;
        var place = App.Config.TranslatePlacement == TranslateWindowPlacement.ScreenCenter ? (PixelRect?)null : near ?? new PixelRect(cursor.X, cursor.Y, 1, 1);
        s_window = ToolWindow.Show(L.T("Translate"), s_view, new Size(480, 560), place, topmost: true, min: new Size(380, 320));
        s_window.Closed += w => { if (s_window == w) { s_view?._cancel.Cancel(); (s_window, s_view) = (null, null); Speech.Stop(); } };
    }

    void SetSource(string text) { _source = text; Start(); }

    void Edited(string text)
    {
        _source = text;
        int version = ++_version;
        Ui.After(650, () => { if (version == _version) Start(); });
    }

    void Start()
    {
        _version++;
        _cancel.Cancel();
        _cancel = new CancellationTokenSource();
        _cards.Clear();
        if (_source.Trim().Length > 0)
        {
            _usedTarget = Languages.ResolveTarget(_source, App.Config.TranslateFrom, App.Config.TranslateTo, App.Config.TranslateSecond);
            foreach (var profile in App.Config.Translators.Where(t => t.Enabled)) { var card = new Card(profile); _cards.Add(card); Translate(card); }
        }
        Invalidate();
    }

    void Translate(Card card) => Ui.Run("translate", async () =>
    {
        var cancel = _cancel.Token;
        (card.Busy, card.Error, card.Text) = (true, null, "");
        try
        {
            card.Text = await Translator.Shared.TranslateAsync(card.Profile, SecretStore.Get(card.Profile.Id), _source, App.Config.TranslateFrom, _usedTarget,
                partial => Ui.Post(() => { if (!cancel.IsCancellationRequested && card.Busy) { card.Text = partial; Invalidate(); } }), cancel);
        }
        catch (Exception) when (cancel.IsCancellationRequested) { return; }
        catch (Exception e) { Log.Warn("translate", card.Profile.Kind + " failed", e); card.Error = Translator.Explain(e); }
        card.Busy = false;
        Invalidate();
    });

    protected override string GlobalStyleSheet => """
        .tr { width: 100%; height: 100%; display: flex; flex-direction: column; gap: 10px; padding: 12px; }
        .tr-card { border: 1px solid var(--aw-border); background-color: var(--aw-surface); border-radius: 9px; padding: 9px 11px; display: flex; flex-direction: column; gap: 6px; margin-bottom: 8px; }
        .tr-text { font-size: 14px; line-height: 1.5; white-space: pre-wrap; user-select: text; }
        .tr-name { font-size: 12px; font-weight: 600; color: var(--aw-text-muted); }
        """;

    static Node Picker(IReadOnlyList<string> codes, string current, Action<string> set)
    {
        var box = new ComboBox { SelectedIndex = Math.Max(0, codes.ToList().IndexOf(current)), SelectedIndexChanged = i => { if (i >= 0) set(codes[i]); }, Class = "grow", ItemsSource = codes.Select(Languages.DisplayName).ToList() };
        return box;
    }

    protected override Node Build()
    {
        var all = Languages.All.Select(l => l.Code).ToList();
        void Changed() { App.SaveConfig(); Start(); }
        var results = new NodeList();
        foreach (var card in _cards)
            results.Add(new Div
            {
                Class = "tr-card", Key = card.Profile.Id, Children =
                [
                    new Div { Class = "row", Children = [new Text(card.Profile.DisplayName + (card.Busy ? "  …" : "")) { Class = "tr-name grow" },
                        Ui.IconButton("speaker", L.T("Read aloud"), _ => Speech.Toggle(card.Text), enabled: card.Text.Length > 0),
                        .. _origin != 0 ? [Ui.IconButton("swap", L.T("Replace the selected text"), _ => Replace(card.Text), enabled: card.Text.Length > 0 && !card.Busy)] : Array.Empty<Node>(),
                        Ui.IconButton("copy", L.T("Copy"), _ => ImageActions.CopyText(card.Text), enabled: card.Text.Length > 0),
                        Ui.IconButton("retry", L.T("Try again"), _ => { Translate(card); Invalidate(); }, enabled: !card.Busy)] },
                    card.Error is { } error ? new Text(error) { Style = "color:var(--aw-danger);font-size:13px" } : new Text(card.Text) { Class = "tr-text" },
                ],
            });
        if (App.Config.Translators.All(t => !t.Enabled)) results.Add(new Text(L.T("No translation service is enabled. Add one in the settings")) { Class = "muted" });
        return new Div
        {
            Class = "tr", Children =
            [
                Ui.TextArea(_source, Edited, "height:130px;flex-shrink:0", L.T("Type or paste text to translate")),
                Ui.Row(
                    Picker([Languages.Auto, .. all], App.Config.TranslateFrom, c => { App.Config.TranslateFrom = c; Changed(); }),
                    Ui.IconButton("swap", L.T("Swap languages"), _ => { (App.Config.TranslateTo, App.Config.TranslateSecond) = (App.Config.TranslateSecond, App.Config.TranslateTo); Changed(); }),
                    Picker(all, App.Config.TranslateTo, c => { App.Config.TranslateTo = c; Changed(); }),
                    Ui.IconButton("settings", L.T("Settings…"), _ => Settings.SettingsView.Show(Settings.SettingsPage.Translation))),
                new ScrollViewer { Style = "flex:1;min-height:0", Content = new Div { Children = results } },
                new Text(_cards.Count > 0 ? L.T("Translated into {0}", Languages.DisplayName(_usedTarget)) : L.T("Text is sent to the services that you enabled")) { Class = "muted" },
            ],
        };
    }

    void Replace(string text) => Ui.Run("replace", async () =>
    {
        s_window?.Close();
        Win32.SetForegroundWindow(_origin);
        await Task.Delay(120);
        await SelectionReader.ReplaceAsync(text);
    });
}
