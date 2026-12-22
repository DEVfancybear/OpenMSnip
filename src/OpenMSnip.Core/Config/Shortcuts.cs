using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;
using AwAUI.Platform;

namespace OpenMSnip.Core;

public enum GlobalAction { Capture, Pin, FullScreen, TextTranslate, TranslateReplace, Translate, Ocr, Record, DelayedCapture, LongShot, ToggleShelf, Latex, TogglePins, RepeatCapture, SilentOcr, History, Collage }
public enum HotKeyPreset { AltLetters, CtrlDigits, FunctionKeys, CtrlAlt }

/// <summary>Global shortcut. Stored as text such as "Alt+KeyA". One that has to be pressed twice, quickly, ends with "*2"; it may also be a modifier alone, as in "ControlLeft*2".</summary>
[JsonConverter(typeof(KeyComboConverter))]
public readonly record struct KeyCombo(PhysicalKey Key, KeyModifiers Modifiers, bool Twice = false)
{
    const string TwiceMark = "*2";

    public GlobalHotKeyGesture Gesture => new(Key, Modifiers);

    public string Display => string.Join("+", Parts().Append(KeyName(Key))) + (Twice ? " ×2" : "");

    /// <summary>Two shortcuts that cannot belong to different actions: the first press of a double one is the single one.</summary>
    public bool SameKeys(KeyCombo other) => Key == other.Key && Modifiers == other.Modifiers;

    IEnumerable<string> Parts()
    {
        if (Modifiers.HasFlag(KeyModifiers.Control)) yield return "Ctrl";
        if (Modifiers.HasFlag(KeyModifiers.Alt)) yield return "Alt";
        if (Modifiers.HasFlag(KeyModifiers.Shift)) yield return "Shift";
        if (Modifiers.HasFlag(KeyModifiers.Meta)) yield return "Win";
    }

    public static string KeyName(PhysicalKey key)
    {
        switch (key)
        {
            case PhysicalKey.ControlLeft or PhysicalKey.ControlRight: return "Ctrl";
            case PhysicalKey.AltLeft or PhysicalKey.AltRight: return "Alt";
            case PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight: return "Shift";
            case PhysicalKey.MetaLeft or PhysicalKey.MetaRight: return "Win";
        }
        if (CanvasKeys.CharOf(key) is { } c) return char.ToUpperInvariant(c).ToString();
        var name = key.ToString();
        return name.StartsWith("Digit") ? name[5..] : name;
    }

    public override string ToString() => string.Join("+", Parts().Append(Key.ToString())) + (Twice ? TwiceMark : "");

    public static bool TryParse(string? text, out KeyCombo combo)
    {
        combo = default;
        text ??= "";
        bool twice = text.EndsWith(TwiceMark, StringComparison.Ordinal);
        if (twice) text = text[..^TwiceMark.Length];
        var modifiers = KeyModifiers.None;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            switch (part)
            {
                case "Ctrl": modifiers |= KeyModifiers.Control; break;
                case "Alt": modifiers |= KeyModifiers.Alt; break;
                case "Shift": modifiers |= KeyModifiers.Shift; break;
                case "Win": modifiers |= KeyModifiers.Meta; break;
                default:
                    if (!Enum.TryParse(part, out PhysicalKey key) || key == PhysicalKey.Unknown) return false;
                    combo = new KeyCombo(key, modifiers, twice);
                    return true;
            }
        return false;
    }

    /// <summary>Function keys may stand alone; any other key needs a modifier so that typing keeps working. A modifier alone counts only when it is pressed twice.</summary>
    public bool IsValidGlobal => PhysicalKeys.IsModifier(Key) ? Twice && Modifiers == KeyModifiers.None && Key is PhysicalKey.ControlLeft or PhysicalKey.AltLeft or PhysicalKey.ShiftLeft or PhysicalKey.MetaLeft
        : Key != PhysicalKey.Unknown && (!Twice || DoubleTap.VirtualKey(Key) != 0)
        && ((Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0 || Key is >= PhysicalKey.F1 and <= PhysicalKey.F12 or >= PhysicalKey.F13 and <= PhysicalKey.F24 or PhysicalKey.PrintScreen);
}

sealed class KeyComboConverter : JsonConverter<KeyCombo>
{
    public override KeyCombo Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        KeyCombo.TryParse(reader.GetString(), out var combo) ? combo : throw new JsonException("Invalid shortcut.");
    public override void Write(Utf8JsonWriter writer, KeyCombo value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

public static class HotKeyPresets
{
    /// <summary>The key of an action in each family of presets.</summary>
    static readonly FrozenDictionary<GlobalAction, (PhysicalKey Letter, PhysicalKey Digit, PhysicalKey Function)> s_keys = new Dictionary<GlobalAction, (PhysicalKey, PhysicalKey, PhysicalKey)>
    {
        [GlobalAction.Capture] = (PhysicalKey.KeyA, PhysicalKey.Digit1, PhysicalKey.F1), [GlobalAction.Pin] = (PhysicalKey.KeyT, PhysicalKey.Digit2, PhysicalKey.F2),
        [GlobalAction.FullScreen] = (PhysicalKey.KeyS, PhysicalKey.Digit3, PhysicalKey.F3), [GlobalAction.TextTranslate] = (PhysicalKey.KeyX, PhysicalKey.Digit4, PhysicalKey.F4),
        [GlobalAction.Translate] = (PhysicalKey.KeyD, PhysicalKey.Digit5, PhysicalKey.F5), [GlobalAction.Ocr] = (PhysicalKey.KeyE, PhysicalKey.Digit6, PhysicalKey.F6),
        [GlobalAction.Record] = (PhysicalKey.KeyR, PhysicalKey.Digit7, PhysicalKey.F7), [GlobalAction.DelayedCapture] = (PhysicalKey.KeyW, PhysicalKey.Digit8, PhysicalKey.F8),
        [GlobalAction.LongShot] = (PhysicalKey.KeyF, PhysicalKey.Digit9, PhysicalKey.F9), [GlobalAction.ToggleShelf] = (PhysicalKey.KeyQ, PhysicalKey.Digit0, PhysicalKey.F10),
    }.ToFrozenDictionary();

    public static KeyCombo? Default(HotKeyPreset preset, GlobalAction action)
    {
        // Replacing is the translation of the selected text with Shift.
        bool replace = action == GlobalAction.TranslateReplace;
        if (!s_keys.TryGetValue(replace ? GlobalAction.TextTranslate : action, out var keys)) return null;
        var shift = replace ? KeyModifiers.Shift : KeyModifiers.None;
        return preset switch
        {
            HotKeyPreset.CtrlDigits => new KeyCombo(keys.Digit, KeyModifiers.Control | shift),
            HotKeyPreset.FunctionKeys => new KeyCombo(keys.Function, shift),
            HotKeyPreset.CtrlAlt => new KeyCombo(keys.Letter, KeyModifiers.Control | KeyModifiers.Alt | shift),
            _ => new KeyCombo(keys.Letter, KeyModifiers.Alt | shift),
        };
    }

    public static string Title(this GlobalAction action) => L.T(action switch
    {
        GlobalAction.Capture => "Region Screenshot", GlobalAction.Pin => "Pin to Desktop", GlobalAction.FullScreen => "Capture Full Screen",
        GlobalAction.TextTranslate => "Text Translation", GlobalAction.TranslateReplace => "Translate & Replace", GlobalAction.Translate => "Screenshot Translation",
        GlobalAction.Ocr => "Quick OCR", GlobalAction.Record => "Region Recording", GlobalAction.DelayedCapture => "Delayed Screenshot",
        GlobalAction.LongShot => "Scrolling Screenshot", GlobalAction.ToggleShelf => "Open Top Shelf", GlobalAction.Latex => "Formula to LaTeX",
        GlobalAction.TogglePins => "Show or Hide Pins", GlobalAction.SilentOcr => "Copy Text at Once",
        GlobalAction.History => "Screenshot History", GlobalAction.Collage => "Join Pictures", _ => "Repeat Last Region",
    });
}

/// <summary>Single-key commands inside the capture overlay. Each can be rebound; a taken key swaps.</summary>
public enum CanvasAction
{
    Copy, QuickSave, Pin, Ocr, Translate, LongShot, Record, Cancel, Rect, Arrow, Pen, Text, Step, Mosaic, Eraser, TextCapsule,
    CornerRadius, RelativeCoordinates, Watermark, SnapWindow, Caliper, Eyedropper, CopyCoordinates, ToggleMagnifier, ToggleTips, ToggleAutoSnap,
}

public static class CanvasKeys
{
    const string Defaults = "csptylvqradwnmekbgjfzixohu";
    public static readonly CanvasAction[] All = Enum.GetValues<CanvasAction>();

    /// <summary>The letter or sign on a key that can be used here. Digits choose tools, and the other signs have fixed meanings.</summary>
    public static char? CharOf(PhysicalKey key) => key switch
    {
        >= PhysicalKey.KeyA and <= PhysicalKey.KeyZ => (char)('a' + (key - PhysicalKey.KeyA)),
        PhysicalKey.Semicolon => ';', PhysicalKey.Quote => '\'', PhysicalKey.Comma => ',', PhysicalKey.Period => '.', PhysicalKey.Backslash => '\\', PhysicalKey.Backquote => '`', _ => null,
    };

    public static bool IsUsable(char key) => key is >= 'a' and <= 'z' or ';' or '\'' or ',' or '.' or '\\' or '`';

    public static char DefaultKey(CanvasAction action) => Defaults[(int)action];
    public static char Key(IReadOnlyDictionary<CanvasAction, char> custom, CanvasAction action) => custom.TryGetValue(action, out char c) ? c : DefaultKey(action);

    public static CanvasAction? Find(IReadOnlyDictionary<CanvasAction, char> custom, PhysicalKey key)
    {
        if (CharOf(key) is not { } c) return null;
        foreach (var action in All) if (Key(custom, action) == c) return action;
        return null;
    }

    /// <summary>Binds a key and returns the action that received the old key when the two were swapped.</summary>
    public static CanvasAction? Bind(Dictionary<CanvasAction, char> custom, CanvasAction target, char key)
    {
        key = char.ToLowerInvariant(key);
        char previous = Key(custom, target);
        if (key == previous) return null;
        CanvasAction? swapped = null;
        foreach (var other in All)
            if (other != target && Key(custom, other) == key) { Set(custom, other, previous); swapped = other; break; }
        Set(custom, target, key);
        return swapped;
    }

    static void Set(Dictionary<CanvasAction, char> custom, CanvasAction action, char key)
    {
        if (key == DefaultKey(action)) custom.Remove(action); else custom[action] = key;
    }

    public static string Title(this CanvasAction action) => L.T(action switch
    {
        CanvasAction.Copy => "Copy screenshot or color", CanvasAction.QuickSave => "Quick save (Shift: save as)", CanvasAction.Pin => "Pin to desktop",
        CanvasAction.Ocr => "OCR (Shift: formula)", CanvasAction.Translate => "Translate in place (Alt: side by side)", CanvasAction.LongShot => "Scrolling screenshot",
        CanvasAction.Record => "Record this region", CanvasAction.Cancel => "Quit capture", CanvasAction.Rect => "Rectangle (Shift: ellipse)", CanvasAction.Arrow => "Arrow (Shift: line)",
        CanvasAction.Pen => "Pen (Shift: highlighter)", CanvasAction.Text => "Text", CanvasAction.Step => "Numbered step", CanvasAction.Mosaic => "Mosaic (Shift: blur)",
        CanvasAction.Eraser => "Eraser / last region", CanvasAction.TextCapsule => "Text background", CanvasAction.CornerRadius => "Rounded corners (Alt: reset)",
        CanvasAction.RelativeCoordinates => "Relative coordinates", CanvasAction.Watermark => "Watermark (Alt: off)", CanvasAction.SnapWindow => "Snap to window",
        CanvasAction.Caliper => "Pixel ruler", CanvasAction.Eyedropper => "Pick pen color", CanvasAction.CopyCoordinates => "Copy cursor position",
        CanvasAction.ToggleMagnifier => "Magnifier", CanvasAction.ToggleTips => "Shortcut tips", _ => "Auto-detect on or off",
    });
}
