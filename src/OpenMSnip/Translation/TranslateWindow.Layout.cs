using System.Globalization;
using AwAUI;
using AwAUI.Controls;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>What the translation window looks like.</summary>
public sealed partial class TranslateView
{
    enum Panel { None, Source, Target, Services, History }

    readonly Ref<Element> _picks = new(), _viewport = new(), _results = new();
    Panel _panel;
    SearchList? _picker;
    string? _tip;

    protected override string GlobalStyleSheet => """
        .tr { outline: none; position: relative; width: 100%; height: 100%; display: flex; flex-direction: column; gap: 8px; padding: 10px 12px 8px; }
        .tr-split { width: 100%; height: 100%; display: flex; flex-direction: row; }
        .tr-picture { position: relative; flex: 1; min-width: 0; margin: 10px 0 10px 12px; border: 1px solid var(--aw-border); border-radius: 9px; background-color: var(--aw-surface); }
        .tr-beside { width: 440px; flex-shrink: 0; }
        .tr-beside .tr-input { max-height: 210px; }
        .tr-row { display: flex; flex-direction: row; align-items: center; gap: 4px; flex-shrink: 0; min-width: 0; }
        .tr-tab { height: 28px; padding: 0 10px; border-radius: 7px; display: flex; align-items: center; font-size: 12.500px; font-weight: 600; white-space: nowrap; flex-shrink: 0; color: var(--aw-text-muted); cursor: pointer; }
        .tr-tab:hover { background-color: #8080802e; }
        .tr-tab.on { background-color: #3b82f633; color: #3b82f6; }
        .tr-source { flex-shrink: 0; display: flex; flex-direction: column; border: 1px solid var(--aw-border); border-radius: 9px; background-color: var(--aw-control); }
        .tr-source:focus-within { border-color: var(--aw-accent); }
        .tr-input { width: 100%; min-width: 0; min-height: 48px; max-height: 140px; padding: 9px 11px 4px; overflow: auto; line-height: 1.5; color: var(--aw-text); background-color: transparent; border: none; outline: none; resize: none; field-sizing: content; }
        .tr-edit { width: 100%; min-width: 0; padding: 2px 5px 0 0; overflow: hidden; line-height: 1.5; color: var(--aw-text); background-color: transparent; border: none; outline: none; resize: none; field-sizing: content; }
        .tr-tools { padding: 0 5px 5px 7px; }
        .tr-foot { padding: 6px 4px 2px; }
        .tr-pick { flex: 1; height: 28px; padding: 0 8px 0 10px; border: 1px solid var(--aw-border); border-radius: 7px; background-color: var(--aw-control); display: flex; flex-direction: row; align-items: center; gap: 6px; min-width: 0; cursor: pointer; }
        .tr-pick:hover { border-color: var(--aw-accent); }
        .tr-pick-services { flex: 0 0 128px; }
        .tr-pick-text { flex: 1; min-width: 0; font-size: 12.500px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tr-results { flex: 1; min-height: 0; }
        .tr-scroll { height: 100%; }
        .tr-list { display: flex; flex-direction: column; gap: 8px; }
        .tr-card { border: 1px solid var(--aw-border); background-color: var(--aw-surface); border-radius: 9px; padding: 5px 6px 7px 11px; display: flex; flex-direction: column; gap: 2px; }
        .tr-name { font-size: 12px; font-weight: 600; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tr-badge { flex: 1; min-width: 0; margin-left: 4px; font-size: 11.500px; color: var(--aw-text-muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tr-answer { padding: 2px 5px 0 0; }
        .tr-text { line-height: 1.5; white-space: pre-wrap; user-select: text; }
        .tr-line { line-height: 1.5; user-select: text; white-space: pre-wrap; }
        .tr-head { font-weight: 700; margin-top: 4px; }
        .tr-gap { height: 7px; }
        .tr-bold { font-weight: 700; }
        .tr-code { font-family: Consolas, "Cascadia Mono", monospace; background-color: #8080802e; border-radius: 4px; padding: 0 4px; }
        .tr-block { font-family: Consolas, "Cascadia Mono", monospace; white-space: pre-wrap; background-color: #80808022; padding: 1px 8px; user-select: text; }
        .tr-bullet { display: flex; flex-direction: row; gap: 7px; padding-left: 2px; }
        .tr-bullet.in { padding-left: 16px; }
        .tr-bullet.in2 { padding-left: 30px; }
        .tr-error { color: var(--aw-danger); font-size: 13px; line-height: 1.45; user-select: text; }
        .tr-status { flex-shrink: 0; font-size: 11.500px; color: var(--aw-text-muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        .tr-behind { position: absolute; left: 0; top: 0; width: 100%; height: 100%; }
        .tr-panel { position: absolute; right: 12px; width: 330px; display: flex; flex-direction: column; background-color: var(--aw-bg); border: 1px solid var(--aw-border); border-radius: 10px; box-shadow: 0 8px 26px #00000047; }
        .tr-panel.source { left: 12px; right: auto; width: 290px; }
        .tr-panel.history { left: 60px; width: auto; }
        .tr-panel-list { padding: 6px; }
        .tr-hint { padding: 6px 8px; font-size: 12px; color: var(--aw-text-muted); }
        .tr-item { min-height: 32px; padding: 2px 8px; border-radius: 6px; display: flex; flex-direction: row; align-items: center; gap: 6px; cursor: pointer; }
        .tr-item:hover { background-color: #8080802e; }
        .tr-item-text { flex: 1; min-width: 0; font-size: 13px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
        """;

    static readonly TextTask[] s_tasks = [TextTask.Translate, TextTask.Polish, TextTask.Grammar, TextTask.Explain];
    static readonly PolishTone[] s_tones = [PolishTone.Natural, PolishTone.Concise, PolishTone.Professional];

    void Tip(string? tip) { if (_tip == tip) return; _tip = tip; Invalidate(); }

    Node Tab(string label, string tip, bool on, Action click) => new Div
    {
        Class = on ? "tr-tab on" : "tr-tab", Role = Role.Button, AriaLabel = label, Children = [new Text(label)],
        OnClick = _ => click(), OnPointerEnter = _ => Tip(tip), OnPointerLeave = _ => Tip(null),
    };

    Div Button(string icon, string tip, Action click, bool active = false, bool enabled = true, string css = "", string? label = null) => Ui.IconButton(icon, tip, _ => click(), active, enabled, Tip, css, label);

    Node Speaker(string? text) => text is { Length: > 0 } && Speech.Current == text
        ? Button("stop", L.T("Stop reading"), Speech.Stop, active: true) : Button("speaker", L.T("Read aloud"), () => Speech.Toggle(text!), enabled: !string.IsNullOrWhiteSpace(text));

    Node Pick(string text, string tip, Panel panel) => new Div
    {
        Class = panel == Panel.Services ? "tr-pick tr-pick-services" : "tr-pick", Role = Role.Button, AriaLabel = tip, Children = [new Text(text) { Class = "tr-pick-text" }, Icons.Get("chevron-down", 12)],
        OnClick = _ => OpenPanel(panel), OnPointerEnter = _ => Tip(tip), OnPointerLeave = _ => Tip(null),
    };

    protected override Node Build()
    {
        // The height follows the content once the new layout is known.
        Root?.RequestAfterLayout(() => Ui.Post(Fit));
        bool text = _source.Trim().Length > 0;
        string size = string.Create(CultureInfo.InvariantCulture, $"font-size:{App.Config.TranslateTextSize}px");
        var results = new NodeList();
        if (_problem is { } problem)
            results.Add(new Div { Class = "tr-card", Key = "problem", Children = [new Text(problem) { Class = "tr-error" }, Ui.Box("tr-row", Button("settings", L.T("Set up services"), TranslationServices.OpenSettings, css: "primary", label: L.T("Set up services")))] });
        if (_entry is { } entry) results.Add(Dictionary(entry, size));
        foreach (var card in _cards) results.Add(Answer(card, size));
        var children = new NodeList
        {
            new Div { Class = "tr-row", Children =
            [
                .. s_tasks.Select(t => Tab(t.Title(), t.Tip(), t == _task, () => Choose(t))),
                new Div { Class = "grow" },
                Button("history", L.T("Last translations"), () => OpenPanel(Panel.History), active: _panel == Panel.History),
                Button("settings", L.T("Settings…"), TranslationServices.OpenSettings),
                .. _picture is null ? [Button("pin", App.Config.KeepTranslateWindow ? L.T("Stays open. Click to close it when you go to another window") : L.T("Keep this window open"),
                    () => { App.Config.KeepTranslateWindow = !App.Config.KeepTranslateWindow; App.SaveConfig(); Invalidate(); }, active: App.Config.KeepTranslateWindow)] : Array.Empty<Node>(),
            ] },
            new Div { Class = "tr-source", Children =
            [
                new TextArea { Ref = _input, Class = "tr-input", Style = size, Value = _source, Placeholder = L.T("Type or paste a text, then press Enter"), AriaLabel = L.T("Text"), OnInput = e => Edited(e.Value) },
                Ui.Box("tr-row tr-tools",
                    Speaker(_source),
                    Button("join", _raw is null ? L.T("Join broken lines") : L.T("Bring the line breaks back"), ToggleJoined, active: _raw is not null, enabled: _raw is not null || _source.Trim().Contains('\n')),
                    TextTasks.HasNames(_source) ? Button("split", L.T("Take names such as maxRetryCount apart into words"), SplitNames) : null,
                    Button("close", L.T("Clear the text"), Clear, enabled: _source.Length > 0),
                    new Text(text ? L.T("{0} characters", TextTasks.Count(_source)) : "") { Class = "muted grow" },
                    Button("translate", L.T("{0} (Enter)", _task.Title()), () => Start(force: _asked?.Text == _source), enabled: text, css: "primary", label: _task.Title())),
            ] },
            new Div { Class = "tr-row", Ref = _picks, Children = Picks() },
            new Div { Class = "tr-results", Ref = _viewport, Children = [new ScrollViewer { Class = "tr-scroll", Content = new Div { Class = "tr-list", Ref = _results, Children = results } }] },
            new Text(_tip ?? Status()) { Class = "tr-status" },
        };
        if (_panel != Panel.None) { children.Add(new Div { Class = "tr-behind", OnPointerDown = _ => ClosePanel() }); children.Add(PanelNode()); }
        // It takes the focus after a click on a button, so that the keys keep working.
        var frame = new Div { Class = _picture is null ? "tr" : "tr tr-beside", Ref = _frame, TabIndex = -1, OnKeyDownCapture = KeyDown, Children = children };
        return _picture is null ? frame : new Div { Class = "tr-split", Children = [new Div { Class = "tr-picture", Children = [_picture] }, frame] };
    }

    void SplitNames() { bool asked = _asked?.Text == _source; (_source, _raw) = (TextTasks.SplitNames(_source), null); if (asked) Start(); else Invalidate(); }

    NodeList Picks()
    {
        var picks = new NodeList();
        if (_task == TextTask.Translate)
        {
            bool swap = NewSource is not null;
            picks.Add(Pick(Languages.DisplayName(_from), L.T("Language of the text"), Panel.Source));
            picks.Add(Button("swap", swap ? L.T("Swap languages") : L.T("A described language cannot be swapped"), Swap, enabled: swap));
            picks.Add(Pick(Languages.DisplayName(_to), L.T("Translate into"), Panel.Target));
        }
        else if (_task == TextTask.Polish) { foreach (var tone in s_tones) picks.Add(Tab(tone.Title(), L.T("Style of the new text"), tone == _tone, () => Choose(tone))); picks.Add(new Div { Class = "grow" }); }
        else picks.Add(new Text(_task.Tip()) { Class = "tr-status grow" });
        var chosen = App.Config.WindowTranslators.Select(Find).OfType<TranslatorProfile>().Where(Usable).ToList();
        picks.Add(Pick(chosen.Count > 1 ? L.T("{0} services", chosen.Count) : (chosen.FirstOrDefault() ?? _cards.FirstOrDefault()?.Service ?? App.Config.DefaultTranslator)?.DisplayName ?? L.T("No service"), L.T("Services to use and compare"), Panel.Services));
        return picks;
    }

    static TranslatorProfile? Find(string id) => App.Config.Translators.FirstOrDefault(t => t.Id == id);
    bool Usable(TranslatorProfile p) => p.Enabled && (p.IsLlm || !_task.NeedsModel());

    string Status() => _reading ? L.T("Recognizing…")
        : _source.Trim().Length == 0 && _picture is not null ? L.T("No text was found")
        : _source.Trim().Length == 0 ? L.T("The text is sent only when you press Enter or the button")
        : _asked?.Text != _source ? L.T("Press Enter to send the text")
        : _problem is not null ? ""
        : _task == TextTask.Translate ? L.T("Translated into {0}", Languages.DisplayName(_asked.Target))
        : _task.Tip();

    // ---- answers ----

    Node Answer(Card card, string size)
    {
        var (badge, body) = card.Reply switch
        {
            Reply.Waiting w => (L.T("Waiting for the answer…"), Shown(w.Partial.Length > 0 ? w.Partial : "…")),
            Reply.Failed f => ("", new Text(f.Error) { Class = "tr-error" }),
            Reply.Ready r when _task.IsFormatted() => (r.Badge, Shown(r.Text)),
            Reply.Ready r => (r.Badge, new TextArea { Class = "tr-edit", Style = size, Value = r.Text, AriaLabel = L.T("Answer of {0}", card.Service.DisplayName), OnFocusIn = _ => _touched = card, OnInput = e => { (card.Reply, _touched) = (r with { Text = e.Value }, card); Invalidate(); } }),
        };
        return new Div
        {
            Class = "tr-card", Key = "card-" + card.Service.Id, Children =
            [
                Ui.Box("tr-row",
                    new Text(card.Service.DisplayName) { Class = "tr-name" }, new Text(badge) { Class = "tr-badge" },
                    Speaker(card.Text),
                    CanPaste ? Button("swap", PasteTip, () => PasteBack(card.Text!), enabled: card.Text is not null) : null,
                    Button("copy", L.T("Copy (Ctrl+Enter)"), () => Copy(card.Text!), enabled: card.Text is not null),
                    Button("retry", L.T("Ask again"), () => { Ask(card, force: true); Invalidate(); }, enabled: !card.Busy && _asked?.Text == _source),
                    Button("chevron-down", card.Collapsed ? L.T("Show the answer") : L.T("Hide the answer"), () => { card.Collapsed = !card.Collapsed; Invalidate(); }, css: card.Collapsed ? "" : "turned")),
                .. card.Collapsed ? Array.Empty<Node>() : [body],
                .. card.Note is { } note ? [new Text(note) { Class = "muted" }] : Array.Empty<Node>(),
            ],
        };

        Node Shown(string text) => _task.IsFormatted() ? new Div { Class = "tr-answer", Style = size, Children = Formatted(text) } : new Text(text) { Class = "tr-text tr-answer", Style = size };
    }

    string PasteTip => (_selected, _program) switch
    {
        (true, "") => L.T("Replace the selected text (Alt+Enter)"), (true, _) => L.T("Replace the selected text in {0} (Alt+Enter)", _program),
        (false, "") => L.T("Insert at the cursor (Alt+Enter)"), _ => L.T("Insert at the cursor in {0} (Alt+Enter)", _program),
    };

    Node Dictionary(DictionaryEntry entry, string size) => new Div
    {
        Class = "tr-card", Key = "dictionary", Children =
        [
            Ui.Box("tr-row",
                new Text(entry.Word) { Class = "tr-name" }, new Text(entry.Meaning.Length > 0 ? entry.Sound : L.T("Looking the word up…")) { Class = "tr-badge" },
                Speaker(entry.Word),
                Button("close", L.T("Hide this entry"), () => { _entry = null; Invalidate(); })),
            .. entry.Meaning.Length > 0 ? [new Text(entry.Meaning) { Class = "tr-text tr-answer", Style = size }] : Array.Empty<Node>(),
        ],
    };

    /// <summary>Headings, lists, bold words and code of an explanation.</summary>
    static NodeList Formatted(string text)
    {
        var lines = new NodeList();
        foreach (var line in LightMarkdown.Parse(text))
            lines.Add(line switch
            {
                MarkdownLine.Heading h => new Div { Class = "tr-line tr-head", Children = Spans(h.Spans) },
                MarkdownLine.Bullet b => new Div { Class = ClassValue.Cx("tr-bullet", ("in", b.Indent == 1), ("in2", b.Indent > 1)), Children = [new Text("•"), new Div { Class = "tr-line grow", Children = Spans(b.Spans) }] },
                MarkdownLine.Code c => new Text(c.Text) { Class = "tr-block" },
                MarkdownLine.Paragraph p => new Div { Class = "tr-line", Children = Spans(p.Spans) },
                MarkdownLine.Blank => new Div { Class = "tr-gap" },
            });
        return lines;

        static NodeList Spans(IReadOnlyList<TextSpan> spans) => [.. spans.Select(s => new Span(s.Text) { Class = s.Kind switch { TextSpanKind.Bold => "tr-bold", TextSpanKind.Code => "tr-code", _ => "" } })];
    }

    // ---- panels ----

    void OpenPanel(Panel panel)
    {
        _panel = panel;
        _picker = panel switch
        {
            Panel.Source => LanguagePicker.Create(_from, detect: true, ownWords: false, ChooseSource, ClosePanel),
            Panel.Target => LanguagePicker.Create(_to, detect: false, ownWords: true, ChooseTarget, ClosePanel),
            _ => null,
        };
        Invalidate();
    }

    void ClosePanel()
    {
        if (_panel == Panel.None) return;
        (_panel, _picker) = (Panel.None, null);
        _input.Current?.Focus();
        Invalidate();
    }

    Node PanelNode()
    {
        // As much room as the window has. The panel covers the row that opened it when there is too little below.
        float window = _window?.ClientSize.Height ?? 300, height = MathF.Min(_picker is null ? 280 : 330, window - 20);
        float top = MathF.Min(_panel == Panel.History ? 44 : (_picks.Current?.GetBoundingClientRect().Bottom ?? 40) + 4, window - height - 10);
        return new Div
        {
            Class = _panel switch { Panel.Source => "tr-panel source", Panel.History => "tr-panel history", _ => "tr-panel" }, Key = _panel,
            Style = string.Create(CultureInfo.InvariantCulture, $"top:{top}px;height:{height}px"),
            Children = [_picker ?? (Node)new ScrollViewer { Class = "tr-scroll", Content = _panel == Panel.Services ? ServiceList() : HistoryList() }],
        };
    }

    Node ServiceList()
    {
        var chosen = App.Config.WindowTranslators.Where(id => Find(id) is { } p && Usable(p)).ToList();
        if (chosen.Count == 0 && App.Config.DefaultTranslator is { } main) chosen = [main.Id];
        var list = new NodeList { new Text(L.T("Click a name to use only this service. Tick several to compare them.")) { Class = "tr-hint" } };
        var desk = TranslationServices.Dispatcher;
        foreach (var p in chosen.Select(Find).OfType<TranslatorProfile>().Concat(App.Config.Translators.Where(t => Usable(t) && !chosen.Contains(t.Id))))
        {
            int at = chosen.IndexOf(p.Id);
            bool several = at >= 0 && chosen.Count > 1, room = at < 0 && chosen.Count < Dispatcher.MaxCompared;
            list.Add(new Div
            {
                Class = "tr-item", Key = p.Id, Role = Role.Button, AriaLabel = L.T("Use only {0}", p.DisplayName), OnClick = _ => { ChooseServices([p.Id]); ClosePanel(); Again(); },
                Children =
                [
                    Button(at >= 0 ? "check" : "plus", at >= 0 ? L.T("Do not ask {0}", p.DisplayName) : L.T("Compare with {0}", p.DisplayName),
                        () => Set(at >= 0 ? [.. chosen.Where(id => id != p.Id)] : [.. chosen, p.Id]), active: at >= 0, enabled: several || room),
                    new Text(p.DisplayName) { Class = "tr-item-text" },
                    .. desk.Missing(p) is { } missing ? [new Text(missing) { Class = "muted" }] : Array.Empty<Node>(),
                    .. several ? [Button("chevron-down", L.T("Move {0} up", p.DisplayName), () => Move(at, -1), enabled: at > 0, css: "turned"),
                        Button("chevron-down", L.T("Move {0} down", p.DisplayName), () => Move(at, 1), enabled: at < chosen.Count - 1)] : Array.Empty<Node>(),
                ],
            });
        }
        list.Add(Ui.Box("tr-row tr-foot", Button("settings", L.T("Set up services"), TranslationServices.OpenSettings, label: L.T("Set up services"))));
        return new Div { Class = "tr-panel-list", Children = list };

        void Set(List<string> ids) { ChooseServices(ids); Again(); OpenPanel(Panel.Services); }
        void Move(int at, int by) { List<string> ids = [.. chosen]; (ids[at], ids[at + by]) = (ids[at + by], ids[at]); Set(ids); }
    }

    Node HistoryList()
    {
        var list = new NodeList();
        foreach (var (i, entry) in TranslationHistory.Entries.Take(TranslationHistory.Shown).Index())
        {
            var first = OcrText.SingleLine(entry.Request.Text);
            list.Add(new Div
            {
                Class = "tr-item", Key = i, Role = Role.Button, AriaLabel = first, OnClick = _ => Restore(entry),
                Children = [new Text(first) { Class = "tr-item-text" }, new Text(entry.Request.Task == TextTask.Translate ? Languages.DisplayName(entry.Target) : entry.Request.Task.Title()) { Class = "muted" }],
            });
        }
        list.Add(list.Count == 0 ? new Text(L.T("There are no translations yet. They are kept until OpenMSnip closes.")) { Class = "tr-hint" }
            : Ui.Box("tr-row tr-foot", Button("trash", L.T("Clear translation history"), () => { TranslationHistory.Clear(); Invalidate(); }, label: L.T("Clear translation history"))));
        return new Div { Class = "tr-panel-list", Children = list };
    }

    // ---- height ----

    float _fitted;
    bool _sizedByUser;

    /// <summary>Makes the window as high as its content. Stops when the user drags the border.</summary>
    void Fit()
    {
        if (_window is not { IsClosed: false } window || _picture is not null || _sizedByUser || _viewport.Current is not { } viewport || _results.Current is not { } results) return;
        float now = window.ClientSize.Height;
        if (_fitted > 0 && MathF.Abs(now - _fitted) > 3) { _sizedByUser = true; return; }
        var display = window.PhysicalBounds() is { Width: > 0 } b ? Displays.At(b.X + b.Width / 2, b.Y + b.Height / 2) : Displays.UnderCursor();
        float wanted = MathF.Round(now - viewport.GetBoundingRect().Height + results.GetBoundingRect().Height);
        wanted = Math.Clamp(wanted, MinHeight, MathF.Max(MinHeight, MathF.Min(MaxHeight, display.LogicalSize.Height * 0.8f)));
        // Shrinking while an answer arrives would make the window jump.
        if (MathF.Abs(wanted - now) < 2 || wanted < now && _cards.Exists(c => c.Busy)) { _fitted = now; return; }
        _fitted = wanted;
        window.Resize(new Size(window.ClientSize.Width, wanted));
        var bounds = window.PhysicalBounds();
        int limit = display.WorkArea.Y + display.WorkArea.Height;
        if (bounds.Width > 0 && bounds.Y + bounds.Height > limit) window.MovePhysical(bounds.X, Math.Max(display.WorkArea.Y, limit - bounds.Height));
    }
}
