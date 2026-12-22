using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Ocr;
using OpenMSnip.Services;

namespace OpenMSnip.Translation;

/// <summary>Translates, improves, corrects or explains typed or selected text, with one service or several side by side.</summary>
public sealed partial class TranslateView : Component
{
    /// <summary>What a card shows. Only a finished answer can be copied or pasted.</summary>
    closed record Reply
    {
        public sealed record Waiting(string Partial) : Reply;
        public sealed record Ready(string Text, string Badge) : Reply;
        public sealed record Failed(string Error) : Reply;
    }

    /// <summary>The answer of one service.</summary>
    sealed class Card(TranslatorProfile service, string? note = null)
    {
        public TranslatorProfile Service { get; private set; } = service;
        public string? Note => note;
        public Reply Reply = new Reply.Waiting("");
        public bool Collapsed;

        public string? Text => (Reply as Reply.Ready)?.Text;
        public bool Busy => Reply is Reply.Waiting;

        public void Finish(TextAnswer answer, string? origin = null)
        {
            Service = answer.Service;
            Reply = new Reply.Ready(answer.Text, string.Join(" · ", ((string?[])["✓", answer.Backup ? L.T("backup service") : null, origin, answer.Seconds < 1 ? $"{answer.Seconds * 1000:0} ms" : $"{answer.Seconds:0.00} s"]).OfType<string>()));
        }
    }

    sealed class DictionaryEntry(string word) { public string Word => word; public string Sound = "", Meaning = ""; }

    const string PlaceName = "translate";
    const float MinHeight = 240, MaxHeight = 580;

    static Window? s_window;
    static TranslateView? s_view;

    Window? _window;
    /// <summary>The picture that the text comes from, in a window of its own kind: it stays open and keeps its size.</summary>
    readonly LiveTextView? _picture;

    readonly List<Card> _cards = [];
    readonly AnswerCache _cache = new();
    readonly Ref<Element> _input = new(), _frame = new();
    nint _origin;
    bool _selected;
    string _program = "";
    TextTask _task;
    PolishTone _tone = App.Config.PolishTone;
    string _source = "", _from = App.Config.TranslateFrom, _to = App.Config.TranslateTo;
    /// <summary>The text as it was before its lines were joined.</summary>
    string? _raw;
    /// <summary>What the cards answer. Text that was only typed is not sent to anybody.</summary>
    TextRequest? _asked;
    string? _problem;
    DictionaryEntry? _entry;
    Card? _touched;
    int _typing;
    CancellationTokenSource _cancel = new();

    TranslateView(LiveTextView? picture = null) => _picture = picture;

    /// <summary>Shows the window, or gives the open one a new text.</summary>
    public static void Show(string text, PixelRect? near = null, nint origin = 0) => Open(text, near: near, origin: origin);

    /// <param name="origin">The window that the text comes from, or 0. The answer can be pasted there.</param>
    /// <param name="selected">The text is selected there, so the answer replaces it. Otherwise it is inserted at the cursor.</param>
    public static void Open(string text, TextTask task = TextTask.Translate, PixelRect? near = null, nint origin = 0, bool selected = true)
    {
        if (s_window is { IsClosed: false } open && s_view is { } view)
        {
            if (text.Length > 0) view.Take(text, task, origin, selected);
            open.ForceForeground();
            return;
        }
        s_view = view = new TranslateView();
        view.Take(text, task, origin, selected);
        var known = ToolWindow.Remembered(PlaceName);
        var size = new Size(known?.Width ?? 460, 300);
        var cursor = Win32.CursorPosition;
        var window = view._window = s_window = ToolWindow.Show(L.T("Translate"), view, size,
            App.Config.TranslatePlacement == TranslateWindowPlacement.FollowCursor ? near ?? new PixelRect(cursor.X, cursor.Y, 1, 1) : null, topmost: true, min: new Size(410, MinHeight),
            place: App.Config.TranslatePlacement == TranslateWindowPlacement.RememberLast && known is not null ? known with { Height = size.Height } : null);
        window.Remember(PlaceName);
        window.Deactivated += w => Ui.After(80, () => { if (view.Leaves && !w.IsClosed && !w.IsActive) w.Close(); });
        window.Closed += w =>
        {
            view._cancel.Cancel();
            Speech.Stop();
            if (s_window == w) (s_window, s_view) = (null, null);
        };
        Ui.FocusWhenReady(view._input);
    }

    /// <summary>Shows a picture and the translation of its text next to each other.</summary>
    /// <param name="known">The text when it was already recognized.</param>
    /// <param name="result">A translation that needs no new request.</param>
    public static Window OpenPicture(Bitmap image, OcrOutput? known = null, PictureTranslator.Result? result = null)
    {
        const string name = "translate-picture";
        var picture = new LiveTextView(image);
        var view = new TranslateView(picture) { _source = result?.Request.Text ?? "", _to = result?.Request.Target ?? App.Config.TranslateTo, _reading = result is null };
        var place = ToolWindow.Remembered(name);
        var size = place is null ? new Size(Math.Clamp(image.Width, 360, 700) + 470, Math.Clamp(image.Height + 40, 460, 760)) : new Size(place.Width, place.Height);
        var window = view._window = ToolWindow.Show(L.T("Picture and translation"), view, size, min: new Size(760, 380));
        window.Remember(name);
        window.Closed += _ => { view._cancel.Cancel(); Speech.Stop(); };
        picture.CodeClicked += code => ImageActions.CopyText(code, L.T("Copied the content of the code"));
        if (result is not null) { view._cache.Add(result.Request, result.Answer); view.Start(); }
        Ui.Run("ocr", async () =>
        {
            var output = known ?? await OcrService.RecognizeAsync(image);
            if (window.IsClosed) return;
            picture.SetResult(output);
            if (!view._reading) return;
            view._reading = false;
            if (view._source.Length == 0) view._source = OcrText.MergeParagraphs(output.Page);
            view.Start();
        });
        return window;
    }

    bool _reading;

    protected override void OnMount() => Speech.Changed += Invalidate;
    protected override void OnUnmount() => Speech.Changed -= Invalidate;

    void Take(string text, TextTask task, nint origin, bool selected)
    {
        (_task, _origin, _selected, _program, _raw, _source) = (task, origin, selected, TranslationServices.ProgramOf(origin), null, text);
        if (App.Config.MergeLinesOfSelection && origin != 0) Join();
        Start();
    }

    // ---- requests ----

    void Edited(string text)
    {
        (_source, _raw) = (text, null);
        int version = ++_typing;
        if (App.Config.TranslateWhileTyping) Ui.After(650, () => { if (version == _typing && _window is { IsClosed: false }) Start(); });
        Invalidate();
    }

    /// <summary>Sends the text to the chosen services.</summary>
    /// <param name="force">Asks again even when the answer is known.</param>
    void Start(bool force = false)
    {
        _typing++;
        _cancel.Cancel();
        _cancel = new CancellationTokenSource();
        _cards.Clear();
        (_problem, _touched, _asked) = (null, null, null);
        ClosePanel();
        if (_source.Trim().Length > 0)
        {
            var target = Languages.ResolveTarget(_source, _from, _to, App.Config.TranslateSecond);
            _asked = new TextRequest(_task, _source, _from, target, _tone);
            try
            {
                var (services, note) = TranslationServices.Dispatcher.Chosen(_task);
                _cards.AddRange(services.Select(s => new Card(s, note)));
                foreach (var card in _cards) Ask(card, force);
            }
            catch (ServiceException e) { _problem = e.Message; }
            // The user has read a text of that program, so an answer to it is probably meant in the same language.
            if (_task == TextTask.Translate && _selected) ReplaceTargets.Remember(_program, _source, DateTime.UtcNow);
        }
        LookUp();
        Invalidate();
    }

    /// <summary>A changed language, tone or service matters only for a text that was already sent.</summary>
    void Again() { if (_asked is { } asked && asked.Text == _source) Start(); else Invalidate(); }

    void Ask(Card card, bool force) => Ui.Run("translate", async () =>
    {
        var (cancel, request, backup) = (_cancel.Token, _asked!, _cards.Count == 1);
        if (!force && _cache.Find(request, card.Service) is { } known) { card.Finish(known); Invalidate(); return; }
        card.Reply = new Reply.Waiting("");
        try
        {
            var answer = await TranslationServices.Dispatcher.AskAsync(request.Task, card.Service, request.Text, request.Source, request.Target, request.Tone, backup,
                partial => Ui.Post(() => { if (!cancel.IsCancellationRequested && card.Busy) { card.Reply = new Reply.Waiting(partial); Invalidate(); } }), cancel);
            if (cancel.IsCancellationRequested) return;
            _cache.Add(request, answer);
            TranslationHistory.Add(request, request.Target, answer);
            card.Finish(answer);
        }
        catch (Exception) when (cancel.IsCancellationRequested) { return; }
        catch (Exception e) { Translator.LogFailure(card.Service.Kind + " failed", e); card.Reply = new Reply.Failed(Translator.Explain(e)); }
        Invalidate();
    });

    /// <summary>A single word also gets a dictionary entry, when the user has set up a language model.</summary>
    void LookUp()
    {
        var word = _source.Trim();
        if (_entry?.Word == word && _entry.Meaning.Length > 0 && _task == TextTask.Translate) return;
        _entry = null;
        if (_asked is null || _task != TextTask.Translate || !App.Config.ShowDictionary || !TextTasks.IsWord(word)) return;
        var desk = TranslationServices.Dispatcher;
        if ((_cards.Select(c => c.Service).FirstOrDefault(s => s.IsLlm && desk.Missing(s) is null) ?? desk.FirstReady(TextTask.Explain)) is not { } model) return;
        var (entry, cancel) = (_entry = new DictionaryEntry(word), _cancel.Token);
        Ui.Run("dictionary", async () =>
        {
            (string Sound, string Meaning)? found = null;
            try { found = await desk.LookUpAsync(model, word, cancel); }
            // The translation is what the user asked for. A missing entry is not worth a message.
            catch (Exception e) when (TranslationServices.IsServiceError(e)) { Log.Info("dictionary", "No entry: " + e.GetType().Name); }
            if (_entry != entry) return;
            if (found is { } f) (entry.Sound, entry.Meaning) = f; else _entry = null;
            Invalidate();
        });
    }

    // ---- commands ----

    void KeyDown(KeyEvent e)
    {
        if (e.IsComposing) return;
        if (_panel != Panel.None) { if (e.PhysicalKey == PhysicalKey.Escape) { ClosePanel(); Handled(); } return; }
        bool control = e.Modifiers.Has(KeyModifiers.Control), typing = ReferenceEquals(e.Target, _input.Current) || ReferenceEquals(e.Target, _frame.Current);
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Escape: _window?.Close(); break;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter when control: if (Preferred?.Text is { } copy) Copy(copy); break;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter when e.Modifiers.Has(KeyModifiers.Alt): if (CanPaste && Preferred?.Text is { } paste) PasteBack(paste); break;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter when typing && !e.Modifiers.Has(KeyModifiers.Shift): Start(force: _asked?.Text == _source); break;
            case PhysicalKey.Equal or PhysicalKey.NumpadAdd when control: TextSize(App.Config.TranslateTextSize + 1.5f); break;
            case PhysicalKey.Minus or PhysicalKey.NumpadSubtract when control: TextSize(App.Config.TranslateTextSize - 1.5f); break;
            case PhysicalKey.Digit0 or PhysicalKey.Numpad0 when control: TextSize(new AppConfig().TranslateTextSize); break;
            default: return;
        }
        Handled();

        void Handled() { e.PreventDefault(); e.StopPropagation(); }
    }

    void TextSize(float size) { App.Config.TranslateTextSize = Math.Clamp(size, 11, 22); App.SaveConfig(); Invalidate(); }

    /// <summary>The finished answer that the user touched last, otherwise the first one.</summary>
    Card? Preferred => _touched is { Text: not null } ? _touched : _cards.Find(c => c.Text is not null);

    /// <summary>Explanations and lists of corrections are for reading, not for the text of the user.</summary>
    bool CanPaste => _origin != 0 && !_task.IsFormatted();

    void Copy(string answer)
    {
        ImageActions.CopyText(_task.IsFormatted() ? LightMarkdown.Plain(answer) : answer);
        if (Leaves) _window?.Close();
    }

    /// <summary>The window closes when it has done its work or loses the focus.</summary>
    bool Leaves => _picture is null && !App.Config.KeepTranslateWindow;

    void PasteBack(string text) => Ui.Run("replace", async () =>
    {
        var origin = _origin;
        if (Leaves) _window?.Close();
        Win32.SetForegroundWindow(origin);
        await Task.Delay(120);
        if (Win32.GetForegroundWindow() == origin) await SelectionReader.ReplaceAsync(text);
        else ImageActions.CopyText(text, L.T("The window changed, so the translation was copied instead"));
    });

    void Choose(TextTask task) { if (task == _task) return; _task = task; Again(); }
    void Choose(PolishTone tone) { _tone = App.Config.PolishTone = tone; App.SaveConfig(); Again(); }
    void ChooseSource(string code) { _from = code; ClosePanel(); Again(); }
    void ChooseTarget(string code) { _to = App.Config.TranslateTo = code; App.SaveConfig(); ClosePanel(); Again(); }

    /// <summary>The services of this window. An empty list follows the main service of the settings.</summary>
    static void ChooseServices(List<string> ids) { App.Config.WindowTranslators = ids is [var only] && only == App.Config.DefaultTranslator?.Id ? [] : ids; App.SaveConfig(); }

    string? NewSource => Languages.Concrete(_asked?.Target ?? _to);

    /// <summary>Turns the direction round. A finished answer becomes the new text.</summary>
    void Swap()
    {
        if (NewSource is not { } from) return;
        var to = _from != Languages.Auto ? _from : Languages.Detect(_source);
        (_from, _to) = (from, to == Languages.Auto || to == from ? App.Config.TranslateSecond : to);
        if (_task == TextTask.Translate && Preferred?.Text is { } answer) { (_source, _raw) = (answer, null); Start(); }
        else Again();
    }

    void Join()
    {
        var joined = TextTasks.MergeLines(_source);
        if (joined != _source) (_raw, _source) = (_source, joined);
    }

    void ToggleJoined()
    {
        bool asked = _asked?.Text == _source;
        if (_raw is { } raw) (_source, _raw) = (raw, null); else Join();
        if (asked) Start(); else Invalidate();
    }

    void Clear() { (_source, _raw) = ("", null); Start(); _input.Current?.Focus(); }

    void Restore(TranslationHistory.Entry entry)
    {
        _typing++;
        _cancel.Cancel();
        _cancel = new CancellationTokenSource();
        (_task, _tone, _from, _source, _raw, _entry, _problem, _touched) = (entry.Request.Task, entry.Request.Tone, entry.Request.Source, entry.Request.Text, null, null, null, null);
        // The second language may have taken the place of the target.
        if (_task == TextTask.Translate && entry.Target != App.Config.TranslateSecond) _to = entry.Target;
        _asked = entry.Request with { Target = entry.Target };
        _cards.Clear();
        foreach (var answer in entry.Answers) { var card = new Card(answer.Service); card.Finish(answer, L.T("History")); _cards.Add(card); }
        ClosePanel();
        Invalidate();
    }
}
