using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Settings;

public sealed partial class SettingsView
{
    /// <summary>What a key box stands for: a shortcut in all of Windows, or a key inside the capture screen.</summary>
    closed record KeyTarget
    {
        public sealed record Global(GlobalAction Action) : KeyTarget;
        public sealed record Canvas(CanvasAction Action) : KeyTarget;
    }

    static readonly KeyCombo[] s_modifiersTwice = [new(PhysicalKey.ControlLeft, KeyModifiers.None, true), new(PhysicalKey.AltLeft, KeyModifiers.None, true), new(PhysicalKey.ShiftLeft, KeyModifiers.None, true), new(PhysicalKey.MetaLeft, KeyModifiers.None, true)];

    KeyTarget? _recording;
    /// <summary>What there is to say about the last keys, shown in the row they belong to.</summary>
    (KeyTarget Row, string Text)? _keyNote;
    /// <summary>A shortcut that most programs need. It is taken only when it is pressed once more.</summary>
    KeyCombo? _asked;
    // A little more patient than the real thing.
    DoubleTap _taps = new(s_modifiersTwice, 350, 440);
    readonly Ref<Element> _keyBox = new();

    Div KeyBox(string name, string text, KeyTarget target, bool bad = false)
    {
        bool recording = _recording == target;
        return new()
        {
            Class = ClassValue.Cx("st-key", ("on", recording), ("bad", bad && !recording)), TabIndex = 0, Role = Role.Button, AriaLabel = $"{name}: {text}", Ref = recording ? _keyBox : null,
            Children = [new Text(recording ? L.T("Press keys…") : text)],
            OnClick = _ => { Record(target); _keyBox.Current?.Focus(); Ui.FocusWhenReady(_keyBox); },
            OnKeyDown = e => { if (recording) { e.PreventDefault(); e.StopPropagation(); KeyPressed(target, e); } },
            OnKeyUp = e => { if (recording) KeyReleased(target, e); },
        };
    }

    void Record(KeyTarget target)
    {
        StopRecordingKey();
        (_recording, _keyNote) = (target, null);
        if (target is KeyTarget.Global) App.Controller.UnregisterHotKeys();
        Invalidate();
    }

    void StopRecordingKey()
    {
        if (_recording is KeyTarget.Global) App.Controller.RegisterHotKeys();
        (_recording, _asked, _taps) = (null, null, new(s_modifiersTwice, 350, 440));
    }

    // ---- shortcuts in all of Windows ----

    static readonly (HotKeyPreset Preset, Func<string> Name)[] s_presets =
        [(HotKeyPreset.AltLetters, () => L.T("Alt + letter")), (HotKeyPreset.CtrlAlt, () => L.T("Ctrl + Alt + letter")), (HotKeyPreset.CtrlDigits, () => L.T("Ctrl + digit")), (HotKeyPreset.FunctionKeys, () => L.T("Function keys"))];

    IEnumerable<Node> Shortcuts()
    {
        int failed = App.Controller.FailedHotKeys.Count;
        return
        [
            Card(
                Switch(L.T("Global shortcuts"), null, C.HotKeysEnabled, v => { C.HotKeysEnabled = v; ApplyHotKeys(); }),
                Choice(L.T("Default set"), C.HotKeys.Count > 0 ? L.T("You changed {0} of them. Choosing a set replaces your changes.", C.HotKeys.Count) : L.T("Choosing a set replaces your own shortcuts."), [.. s_presets.Select(p => (p.Preset, p.Name()))], C.HotKeyPreset, p => { (_keyNote, _status) = (null, null); ChoosePreset(p); })),
            new Div { Class = "row st-tools", Children =
            [
                Action("check", L.T("Check for conflicts"), CheckHotKeys), .. failed > 0 ? [Action("swap", L.T("Replace all that are taken"), () => Set(App.Controller.ReplaceTakenHotKeys), primary: true)] : Array.Empty<Node>(),
                Action("retry", L.T("Restore the default shortcuts"), () => Set(() => { _keyNote = null; C.HotKeys.Clear(); ApplyHotKeys(); })), Status(),
            ] },
            Group(L.T("Shortcuts")),
            Card([.. Enum.GetValues<GlobalAction>().Select(ShortcutRow)]),
            Group(L.T("Start from other programs")),
            Card(
                Row(L.T("Command line"), L.T("\"{0}\" starts a function, also while OpenMSnip is running. The words are {1}.", "OpenMSnip.exe --capture", "capture, fullscreen, delay, repeat, longshot, record, ocr, silent-ocr, translate, text-translate, translate-replace, latex, pin, pins, shelf, history, collage, settings"),
                    Action("copy", L.T("Copy"), () => ImageActions.CopyText($"\"{Environment.ProcessPath}\" --capture"))),
                Switch(L.T("Links"), L.T("Web pages and other programs can then open the capture screen with a link such as {0}. Nothing is captured or sent before you choose a region.", StartCommands.Scheme + "://capture"), LinkScheme.IsEnabled, LinkScheme.Set)),
        ];
    }

    static void ApplyHotKeys() { App.Controller.RegisterHotKeys(); App.Controller.RebuildMenu(); }

    Div ShortcutRow(GlobalAction action)
    {
        var target = new KeyTarget.Global(action);
        var combo = C.HotKey(action);
        bool failed = App.Controller.FailedHotKeys.Contains(action), own = C.HotKeys.ContainsKey(action);
        string? note = _keyNote is { } last && last.Row == target ? last.Text : failed ? L.T("Used by another program") : null;
        return Row(action.Title(), note,
            own ? Changed() : null,
            failed && App.Controller.Suggestion(action) is { } free ? Action("swap", L.T("Use {0}", free.Display), () => Bind(action, free)) : null,
            combo is { } k && DoubleTap.VirtualKey(k.Key) != 0 ? new Div { Class = ClassValue.Cx("st-twice", ("on", k.Twice)), Role = Role.Button, AriaLabel = L.T("Press it twice"), Children = [new Text("×2")], OnClick = _ => Bind(action, k with { Twice = !k.Twice }) } : null,
            KeyBox(action.Title(), combo?.Display ?? L.T("None"), target, failed),
            Ui.IconButton("retry", L.T("Back to {0}", HotKeyPresets.Default(C.HotKeyPreset, action)?.Display ?? L.T("None")), _ => Bind(action, HotKeyPresets.Default(C.HotKeyPreset, action)), enabled: own),
            Ui.IconButton("close", L.T("Remove"), _ => Bind(action, null), enabled: combo is not null));
    }

    static Div Changed() => new() { Class = "st-dot", AriaLabel = L.T("Changed by you") };

    void CheckHotKeys() => Set(() =>
    {
        _keyNote = null;
        ApplyHotKeys();
        int failed = App.Controller.FailedHotKeys.Count;
        _status = !C.HotKeysEnabled ? L.T("The shortcuts are turned off") : failed == 0 ? L.T("No other program uses them") : L.T("Used by other programs: {0}", failed);
    });

    internal static void ChoosePreset(HotKeyPreset preset)
    {
        var (before, own, enabled) = (C.HotKeyPreset, C.HotKeys, C.HotKeysEnabled);
        (C.HotKeyPreset, C.HotKeys, C.HotKeysEnabled) = (preset, [], true);
        ApplyHotKeys();
        if (own.Count == 0) return;
        Toast.Show(L.T("Your own shortcuts were replaced"), ToastKind.Info, actions: new ToastAction(L.T("Undo"), () =>
        {
            (C.HotKeyPreset, C.HotKeys, C.HotKeysEnabled) = (before, own, enabled);
            App.SaveConfig();
            ApplyHotKeys();
            s_view?.Invalidate();
        }));
    }

    // ---- keys inside the capture screen ----

    Div CanvasRow(CanvasAction action)
    {
        var target = new KeyTarget.Canvas(action);
        bool own = C.CanvasKeyOverrides.ContainsKey(action);
        return Row(action.Title(), _keyNote is { } last && last.Row == target ? last.Text : null,
            own ? Changed() : null,
            KeyBox(action.Title(), char.ToUpperInvariant(CanvasKeys.Key(C.CanvasKeyOverrides, action)).ToString(), target),
            Ui.IconButton("retry", L.T("Back to {0}", char.ToUpperInvariant(CanvasKeys.DefaultKey(action))), _ => BindCanvas(action, CanvasKeys.DefaultKey(action)), enabled: own));
    }

    // ---- recording ----

    void KeyPressed(KeyTarget target, KeyEvent e)
    {
        if (e.PhysicalKey == PhysicalKey.Escape) { StopRecordingKey(); Invalidate(); return; }
        var modifiers = e.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Meta);
        bool clear = e.PhysicalKey == PhysicalKey.Backspace && modifiers == KeyModifiers.None;
        switch (target)
        {
            case KeyTarget.Canvas canvas:
                if (clear) BindCanvas(canvas.Action, CanvasKeys.DefaultKey(canvas.Action));
                else if (CanvasKeys.CharOf(e.PhysicalKey) is { } c) BindCanvas(canvas.Action, c);
                else if (!PhysicalKeys.IsModifier(e.PhysicalKey)) Note(target, L.T("Only the letters A to Z and ; ' , . \\ ` can be used here"));
                break;
            case KeyTarget.Global global:
                if (PhysicalKeys.IsModifier(e.PhysicalKey)) { if (!e.IsRepeat) _taps.Key(Code(e.PhysicalKey), true, Environment.TickCount64); break; }
                _taps.Interrupt();
                if (e.IsRepeat) break;
                if (clear) { Bind(global.Action, null); break; }
                var combo = new KeyCombo(e.PhysicalKey, modifiers);
                if (!combo.IsValidGlobal) { Note(target, L.T("Add Ctrl, Alt or Win to this key")); break; }
                switch (ShortcutAdvice.Of(combo))
                {
                    case ShortcutRisk.OwnedByWindows: Note(target, L.T("Windows keeps {0} for itself", combo.Display)); break;
                    case ShortcutRisk.Essential when _asked != combo: _asked = combo; Note(target, L.T("{0} would stop working in all other programs. Press it again to take it anyway.", combo.Display)); break;
                    default: Bind(global.Action, combo); break;
                }
                break;
        }
    }

    void KeyReleased(KeyTarget target, KeyEvent e)
    {
        if (target is not KeyTarget.Global global || !PhysicalKeys.IsModifier(e.PhysicalKey)) return;
        if (_taps.Key(Code(e.PhysicalKey), false, Environment.TickCount64) is { } twice) Bind(global.Action, twice);
        else if (e.Modifiers == KeyModifiers.None && _asked is null) Note(target, L.T("Press {0} again quickly to use it alone, or add a key", KeyCombo.KeyName(e.PhysicalKey)));
    }

    static int Code(PhysicalKey key) => key switch { PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight => 0x10, PhysicalKey.ControlLeft or PhysicalKey.ControlRight => 0x11, PhysicalKey.AltLeft or PhysicalKey.AltRight => 0x12, _ => 0x5B };

    void Note(KeyTarget row, string text) { _keyNote = (row, text); Invalidate(); }

    /// <summary>A combination belongs to one action; the previous owner loses it.</summary>
    void Bind(GlobalAction action, KeyCombo? combo)
    {
        StopRecordingKey();
        Set(() =>
        {
            string? note = null;
            if (combo is { } keys)
            {
                if (keys.Twice) note = L.T("OpenMSnip now watches the keyboard for this. What you type is not kept.");
                else if (C.HotKeys.GetValueOrDefault(action) != combo && ShortcutAdvice.Of(keys) is ShortcutRisk.UsedByPrograms or ShortcutRisk.Essential) note = L.T("Other programs do not get {0} any more", keys.Display);
                foreach (var other in Enum.GetValues<GlobalAction>())
                    if (other != action && C.HotKey(other) is { } taken && taken.SameKeys(keys)) { C.SetHotKey(other, null); note = L.T("Removed from \"{0}\"", other.Title()); }
            }
            (_keyNote, _status) = (note is null ? null : (new KeyTarget.Global(action), note), null);
            C.SetHotKey(action, combo);
            ApplyHotKeys();
        });
    }

    /// <summary>A key that another action has is swapped with the previous one.</summary>
    void BindCanvas(CanvasAction action, char key)
    {
        StopRecordingKey();
        Set(() =>
        {
            var swapped = CanvasKeys.Bind(C.CanvasKeyOverrides, action, key);
            _keyNote = swapped is { } other ? (new KeyTarget.Canvas(action), L.T("Swapped with \"{0}\"", other.Title())) : null;
        });
    }
}
