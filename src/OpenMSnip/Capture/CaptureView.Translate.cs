using System.Globalization;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;
using OpenMSnip.Translation;

namespace OpenMSnip.Capture;

/// <summary>Translates the region inside the open capture. The translation covers the original until the user goes back.</summary>
public sealed partial class CaptureView
{
    closed record TranslationPhase
    {
        public sealed record Reading : TranslationPhase;
        public sealed record Waiting(string Service, string Target, int Done) : TranslationPhase;
        public sealed record Finished(PictureTranslator.Result Result) : TranslationPhase;
    }

    /// <summary>One translation. While it exists, nothing can be drawn or moved.</summary>
    sealed class RegionTranslation(PictureTranslator translator)
    {
        public PictureTranslator Translator => translator;
        public TranslationPhase Phase = new TranslationPhase.Reading();
        public CancellationTokenSource Cancel = new();
        /// <summary>The finished translation, or the part that has arrived.</summary>
        public Bitmap? Picture;
        /// <summary>The original is visible: while the mouse button is held, or until the button with the eye is pressed again.</summary>
        public bool Held, Original;
        public Point? Menu;
        public SearchList? Languages;

        public PictureTranslator.Result? Result => (Phase as TranslationPhase.Finished)?.Result;
    }

    /// <summary>Languages of the short menu. The complete list is behind "More languages".</summary>
    static readonly string[] s_menuLanguages = ["vi", "en", "zh-Hans", "zh-Hant", "ja", "ko", "fr", "de", "es"];

    RegionTranslation? _translation;

    /// <summary>False when the settings or the Alt key ask for the window beside the picture.</summary>
    bool TranslateInPlace(bool alternate)
    {
        if (_translation is not null) { EndTranslation(); return true; }
        if (Config.PictureTranslation == PictureTranslationView.InPlace == alternate || _selection is not { } selection) return false;
        if (selection.Width < 12 || selection.Height < 12) { Toast.Show(L.T("This region is too small"), ToastKind.Info); Refresh(); return true; }
        while (_ink.StepBack()) { }
        (_panel, _saveMenu, _eyedropper, _caliper, _hint) = (Panel.None, false, false, false, null);
        // With its marks: what the user has covered must not be read, and must not go to a service.
        var translation = _translation = new RegionTranslation(new PictureTranslator(AnnotationRenderer.Export(_shot, _display.Scale, selection, [.. _ink.Items], new ExportOptions())));
        UpdateCursor();
        Refresh();
        Ui.Run("translate", async () =>
        {
            bool found;
            try { found = await translation.Translator.ReadAsync(); }
            catch { if (_translation == translation) EndTranslation(); throw; }
            if (_translation != translation || _closing.IsCancellationRequested) return;
            if (!found) { EndTranslation(); Toast.Show(L.T("No text was found"), ToastKind.Info); return; }
            var middle = _display.ToPhysical(new Rect(selection.Center.X, selection.Center.Y, 1, 1));
            if (WindowFinder.At(_session.Windows, middle.X, middle.Y) is { } window) ReplaceTargets.Remember(TranslationServices.ProgramOf(window.Handle), translation.Translator.SourceText, DateTime.UtcNow);
            Translate(translation, translation.Translator.DefaultTarget);
        });
        return true;
    }

    void Translate(RegionTranslation t, string target) => Ui.Run("translate", async () =>
    {
        t.Cancel.Cancel();
        var cancel = (t.Cancel = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token)).Token;
        try
        {
            var service = TranslationServices.Dispatcher.Default().Service;
            (t.Phase, t.Picture) = (new TranslationPhase.Waiting(service.DisplayName, target, 0), null);
            Refresh();
            var result = await t.Translator.TranslateAsync(service, target, part => Show(part.Picture, new TranslationPhase.Waiting(service.DisplayName, target, part.Done)), cancel);
            Show(result.Picture, new TranslationPhase.Finished(result));
        }
        catch (Exception) when (cancel.IsCancellationRequested) { }
        catch (Exception e) when (TranslationServices.IsServiceError(e))
        {
            EndTranslation();
            // The settings would open behind the frozen screen.
            ReplaceSelection.Failed(e, () => { _session.Cancel(); TranslationServices.OpenSettings(); });
        }

        void Show(Bitmap picture, TranslationPhase phase)
        {
            // The one before may still be part of the frame that is being drawn.
            if (t.Picture is { } old) Ui.After(1000, old.Dispose);
            (t.Picture, t.Phase) = (picture, phase);
            Refresh();
        }
    });

    /// <summary>Back to the region with its marks.</summary>
    void EndTranslation()
    {
        if (_translation is not { } t) return;
        t.Cancel.Cancel();
        _translation = null;
        // This capture was opened only to translate, so the next step is another region.
        if (_session.Immediate is not null) { SetSelection(null); UpdateSnap(); }
        UpdateCursor();
        FocusCanvas();
        Refresh();
    }

    void ChangeLanguage(string code)
    {
        if (_translation is not { Phase: not TranslationPhase.Reading } t) return;
        Config.TranslateTo = code;
        App.SaveConfig();
        (t.Menu, t.Languages, t.Original) = (null, null, false);
        FocusCanvas();
        Translate(t, code);
    }

    /// <summary>Finishes with the translated picture. True when there is nothing else to do for the capture.</summary>
    bool FinishTranslated(CaptureAction action, string? folder)
    {
        if (_translation is not { } t || _selection is not { } selection) return false;
        if (action is CaptureAction.Ocr or CaptureAction.Latex or CaptureAction.LongShot or CaptureAction.Record) { t.Cancel.Cancel(); return false; }
        // An unfinished picture is never copied or saved.
        if (t.Result is not { } result) return true;
        if (action == CaptureAction.Pin && Options.IsPlain)
        {
            var place = _display.ToPhysical(selection);
            _session.Cancel();
            App.Controller.Pins.Pin(result.Picture, _display.Scale, place, result.Text, original: t.Translator.Original);
            return true;
        }
        var at = AnnotationRenderer.ToPixels(selection, _display.Scale);
        var shot = Pixels.Render(new PixelSize(_shot.Width, _shot.Height), 1, dc =>
        {
            dc.DrawImage(_shot, new Rect(0, 0, _shot.Width, _shot.Height), ImageSampling.Nearest);
            dc.DrawImage(result.Picture, new Rect(at.X, at.Y, at.Width, at.Height), ImageSampling.Nearest);
        });
        _session.Complete(new CaptureResult(action, _display, shot, selection, [], Options, Folder: folder));
        return true;
    }

    void CopyTranslation()
    {
        if (_translation?.Result is not { } result) return;
        _session.Cancel();
        ImageActions.CopyText(result.Text, L.T("Copied the translation, {0} characters", result.Text.Count(c => !char.IsWhiteSpace(c))));
    }

    void ShowBeside()
    {
        if (_translation is not { Translator: { } translator } t) return;
        var result = t.Result;
        _session.Cancel();
        TranslateView.OpenPicture(translator.Original, translator.Output, result);
    }

    // ---- input ----

    /// <summary>Takes every key while a translation is visible.</summary>
    bool TranslationKey(KeyEvent e)
    {
        if (_translation is not { } t) return false;
        // The list of languages has a text box of its own.
        if (t.Languages is not null || e.IsRepeat) return true;
        bool ctrl = e.Modifiers.Has(KeyModifiers.Control), shift = e.Modifiers.Has(KeyModifiers.Shift);
        var action = ctrl || e.Modifiers.Has(KeyModifiers.Alt) ? null : CanvasKeys.Find(Config.CanvasKeyOverrides, e.PhysicalKey);
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Escape when t.Menu is not null: t.Menu = null; Refresh(); break;
            case PhysicalKey.Escape: EndTranslation(); break;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter when shift: CopyTranslation(); break;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter: Finish(CaptureAction.Copy); break;
            case PhysicalKey.KeyC when ctrl: Finish(shift ? CaptureAction.CopyPath : CaptureAction.Copy); break;
            case PhysicalKey.KeyS when ctrl: Finish(shift ? CaptureAction.SaveAs : CaptureAction.QuickSave); break;
            case var _ when action == CanvasAction.Translate: EndTranslation(); break;
            case var _ when action == CanvasAction.Pin || Config.HotKey(GlobalAction.Pin) is { } pin && pin.Key == e.PhysicalKey && pin.Modifiers == e.Modifiers: Finish(CaptureAction.Pin); break;
            case var _ when action == CanvasAction.QuickSave: Finish(shift ? CaptureAction.SaveAs : CaptureAction.QuickSave); break;
            case var _ when action == CanvasAction.Copy: Finish(CaptureAction.Copy); break;
            case var _ when action == CanvasAction.Cancel: _session.Cancel(); break;
        }
        return true;
    }

    /// <summary>Holding the left button shows the original, the right one opens the menu.</summary>
    bool TranslationPointer(PointerEvent e, bool down)
    {
        if (_translation is not { } t) return false;
        _mouse = e.Position;
        if (!down) { if (t.Held) { t.Held = false; _root.Current?.ReleasePointerCapture(e.PointerId); Refresh(); } return true; }
        if (t.Menu is not null || t.Languages is not null) { (t.Menu, t.Languages) = (null, null); FocusCanvas(); }
        else if (e.Button == PointerButtons.Right) t.Menu = e.Position;
        else if (e.Button == PointerButtons.Middle) { Finish(CaptureAction.Pin); return true; }
        else if (e.Button == PointerButtons.Left) { t.Held = true; _root.Current?.SetPointerCapture(e.PointerId); }
        Refresh();
        return true;
    }

    // ---- appearance ----

    void PaintTranslation(DrawingContext dc, Rect selection, float radius)
    {
        if (_translation is not { Held: false, Original: false, Picture: { } picture }) return;
        dc.Save();
        dc.ClipRoundRect(new RoundRect(selection, radius));
        dc.DrawImage(picture, selection, ImageSampling.Nearest);
        dc.Restore();
    }

    IEnumerable<Node> BuildTranslation(RegionTranslation t, Rect selection)
    {
        const float height = 74, width = 600, margin = 8;
        var bar = new NodeList
        {
            new Text(t.Held || t.Original ? L.T("Original") : t.Phase switch
            {
                TranslationPhase.Reading => L.T("Recognizing…"),
                TranslationPhase.Waiting w => L.T("Translating with {0} into {1}…", w.Service, Languages.DisplayName(w.Target)),
                TranslationPhase.Finished f => f.Result.Answer.Note ?? L.T("Translated into {0}", Languages.DisplayName(f.Result.Request.Target)) + " · " + f.Result.Answer.Service.DisplayName,
            }) { Class = "in-status" },
        };
        if (t.Phase is TranslationPhase.Waiting { Done: > 0 } waiting && t.Translator.Count > 1) bar.Add(new Text($"{waiting.Done}/{t.Translator.Count}") { Class = "in-count" });
        bool done = t.Result is not null;
        void Add(string icon, string tip, Action click, bool active = false, bool enabled = true, string css = "", string? label = null) => bar.Add(Ui.IconButton(icon, tip, _ => click(), active, enabled, SetHint, css, label));
        Add("eye", L.T("Show the original (or hold the mouse button)"), () => { t.Original = !t.Original; Refresh(); }, t.Original, t.Picture is not null);
        bar.Add(AnnotationToolbar.Separator());
        Add("translate", L.T("Another language (right click)"), () => { t.Menu = t.Menu is null ? new Point(selection.X + 40, selection.Y + 20) : null; Refresh(); }, t.Menu is not null, t.Phase is not TranslationPhase.Reading, label: L.T("Language"));
        Add("collage", L.T("Picture and translation side by side"), ShowBeside, enabled: t.Phase is not TranslationPhase.Reading);
        Add("text", L.T("Copy only the text (Shift+Enter)"), CopyTranslation, enabled: done);
        bar.Add(AnnotationToolbar.Separator());
        Add("pin", Tip("Pin to desktop", CanvasAction.Pin), () => Finish(CaptureAction.Pin), enabled: done);
        Add("save", Tip("Save", CanvasAction.QuickSave), () => Finish(CaptureAction.QuickSave), enabled: done);
        Add("undo", L.T("Back to the screenshot ({0}, Esc)", char.ToUpperInvariant(CanvasKeys.Key(Config.CanvasKeyOverrides, CanvasAction.Translate))), EndTranslation);
        Add("check", L.T("Copy the translated picture (Enter)"), () => Finish(CaptureAction.Copy), enabled: done, css: "primary", label: L.T("Copy"));
        var rows = new NodeList { new Div { Class = "tb", Children = bar } };
        if (_hint is not null) rows.Add(new Div { Class = "panel hint", Children = [new Text(_hint)] });
        bool below = selection.Bottom + margin + height <= Bounds.Height, above = !below && selection.Y >= height + margin;
        string x = selection.Right < width + margin ? Px($"left:{Math.Clamp(selection.X, margin, MathF.Max(margin, Bounds.Width - width))}px") : Px($"right:{MathF.Max(margin, Bounds.Width - selection.Right)}px");
        string y = above ? Px($"bottom:{Bounds.Height - selection.Y + margin}px") : Px($"top:{(below ? selection.Bottom + margin : MathF.Max(margin, MathF.Min(selection.Bottom, Bounds.Height) - height - margin))}px");
        yield return new Div { Class = selection.Right < width + margin ? "bars start" : "bars", Style = $"{x};{y}", Children = rows, OnPointerDown = e => e.StopPropagation() };
        if (t.Languages is { } languages)
            yield return new Div { Class = "in-languages", Style = Px($"left:{Math.Clamp(selection.X + 40, margin, Bounds.Width - 320)}px;top:{Math.Clamp(selection.Y + 20, margin, MathF.Max(margin, Bounds.Height - 390))}px"), Children = [languages], OnPointerDown = e => e.StopPropagation() };
        else if (t.Menu is { } at) yield return LanguageMenu(t, at);

        static string Px(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }

    Node LanguageMenu(RegionTranslation t, Point at)
    {
        const float width = 270, row = 30;
        var current = t.Phase switch { TranslationPhase.Waiting w => w.Target, TranslationPhase.Finished f => f.Result.Request.Target, TranslationPhase.Reading => "" };
        var items = new NodeList();
        void Item(string text, Action click, bool on = false) => items.Add(new Div { Class = "menu-item", Key = text, Role = Role.MenuItem, AriaLabel = text, OnClick = _ => click(), Children = [on ? Icons.Get("check", 15) : new Div { Class = "in-nothing" }, new Text(text) { Class = "menu-text" }] });
        if (current.Length > 0 && !s_menuLanguages.Contains(current)) Item(Languages.DisplayName(current), () => ChangeLanguage(current), on: true);
        foreach (var code in s_menuLanguages) Item(Languages.DisplayName(code), () => ChangeLanguage(code), code == current);
        Item(L.T("More languages…"), () => { (t.Languages, t.Menu) = (LanguagePicker.Create(current, detect: false, ownWords: true, ChangeLanguage, () => { t.Languages = null; FocusCanvas(); Refresh(); }), null); Refresh(); });
        items.Add(new Div { Class = "menu-line" });
        Item(L.T("Picture and translation side by side"), ShowBeside);
        Item(L.T("Back to the screenshot"), EndTranslation);
        float height = (items.Count - 1) * row + 20;
        return new Div
        {
            Class = "menu in-menu", OnPointerDown = e => e.StopPropagation(), Children = items,
            Style = string.Create(CultureInfo.InvariantCulture, $"left:{Math.Clamp(at.X, 8, MathF.Max(8, Bounds.Width - width - 8))}px;top:{Math.Clamp(at.Y, 8, MathF.Max(8, Bounds.Height - height - 8))}px"),
        };
    }

    const string TranslationCss = """
        .in-status { padding: 0 8px; max-width: 300px; font-size: 12.500px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; color: var(--tb-ink); }
        .in-count { padding-right: 8px; font-size: 12.500px; white-space: nowrap; color: var(--tb-ink); }
        .in-menu { position: absolute; width: 270px; }
        .in-nothing { width: 15px; }
        .in-languages { position: absolute; width: 310px; height: 380px; border: 1px solid var(--aw-border); border-radius: 10px; background-color: var(--aw-bg); color: var(--aw-text); box-shadow: 0 6px 18px #0a14294d; }
        """;
}
