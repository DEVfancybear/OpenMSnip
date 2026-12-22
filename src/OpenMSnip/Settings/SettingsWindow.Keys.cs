using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip.Settings;

public sealed partial class SettingsView
{
    GlobalAction? _recordingKey;
    CanvasAction? _recordingCanvas;
    readonly Ref<Element> _keyBox = new();

    Div KeyBox(string text, bool recording, bool bad, Action click) => new()
    {
        Class = recording ? "st-key on" : bad ? "st-key bad" : "st-key", TabIndex = 0, Role = Role.Button, AriaLabel = text, Ref = recording ? _keyBox : null,
        Children = [new Text(recording ? L.T("Press keys…") : text)],
        OnClick = _ => { click(); _keyBox.Current?.Focus(); Controls.Ui.FocusWhenReady(_keyBox); },
        OnKeyDown = e => { if (recording) { e.PreventDefault(); e.StopPropagation(); KeyPressed(e); } },
    };

    IEnumerable<Node> Shortcuts() =>
    [
        Card(
            Switch(L.T("Global shortcuts"), null, C.HotKeysEnabled, v => { C.HotKeysEnabled = v; App.Controller.RegisterHotKeys(); App.Controller.RebuildMenu(); }),
            Choice(L.T("Default set"), L.T("Your own shortcuts are kept."), [(HotKeyPreset.AltLetters, L.T("Alt + letter")), (HotKeyPreset.CtrlAlt, L.T("Ctrl + Alt + letter")), (HotKeyPreset.CtrlDigits, L.T("Ctrl + digit")), (HotKeyPreset.FunctionKeys, L.T("Function keys"))],
                C.HotKeyPreset, v => { C.HotKeyPreset = v; App.Controller.RegisterHotKeys(); App.Controller.RebuildMenu(); })),
        Group(L.T("Shortcuts")),
        Card([.. Enum.GetValues<GlobalAction>().Select(ShortcutRow)]),
        new Div { Class = "row", Style = "margin-top:10px", Children = [Action("retry", L.T("Restore the default shortcuts"), () => Set(() => { C.HotKeys.Clear(); App.Controller.RegisterHotKeys(); App.Controller.RebuildMenu(); })), Status()] },
    ];

    Div ShortcutRow(GlobalAction action)
    {
        var combo = C.HotKey(action);
        bool failed = App.Controller.FailedHotKeys.Contains(action);
        return Row(action.Title(), failed ? L.T("Used by another program") : null,
            KeyBox(combo?.Display ?? L.T("None"), _recordingKey == action, failed, () => { StopRecordingKey(); _recordingKey = action; App.Controller.UnregisterHotKeys(); Invalidate(); }),
            Controls.Ui.IconButton("close", L.T("Remove"), _ => { StopRecordingKey(); Bind(action, null); }, enabled: combo is not null));
    }

    void RecordCanvas(CanvasAction action) { StopRecordingKey(); _recordingCanvas = action; Invalidate(); }

    void StopRecordingKey()
    {
        if (_recordingKey is not null) App.Controller.RegisterHotKeys();
        (_recordingKey, _recordingCanvas) = (null, null);
    }

    void KeyPressed(KeyEvent e)
    {
        if (e.PhysicalKey == PhysicalKey.Escape) { StopRecordingKey(); Invalidate(); return; }
        if (_recordingCanvas is { } canvas)
        {
            if (e.PhysicalKey is < PhysicalKey.KeyA or > PhysicalKey.KeyZ) { _status = L.T("Only the letters A to Z can be used here"); Invalidate(); return; }
            _recordingCanvas = null;
            Set(() =>
            {
                var swapped = CanvasKeys.Bind(C.CanvasKeyOverrides, canvas, (char)('a' + (e.PhysicalKey - PhysicalKey.KeyA)));
                _status = swapped is { } other ? L.T("Swapped with \"{0}\"", other.Title()) : null;
            });
            return;
        }
        if (_recordingKey is not { } action || PhysicalKeys.IsModifier(e.PhysicalKey)) return;
        var combo = new KeyCombo(e.PhysicalKey, e.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Meta));
        if (!combo.IsValidGlobal) { _status = L.T("Add Ctrl, Alt or Win to this key"); Invalidate(); return; }
        _recordingKey = null;
        Bind(action, combo);
    }

    /// <summary>A combination belongs to one action; the previous owner loses it.</summary>
    void Bind(GlobalAction action, KeyCombo? combo) => Set(() =>
    {
        _status = null;
        if (combo is not null)
            foreach (var other in Enum.GetValues<GlobalAction>())
                if (other != action && C.HotKey(other) == combo) { C.SetHotKey(other, null); _status = L.T("Removed from \"{0}\"", other.Title()); }
        C.SetHotKey(action, combo);
        App.Controller.RegisterHotKeys();
        App.Controller.RebuildMenu();
    });
}
