using System.Text.Json;
using System.Text.Json.Serialization;
using AwAUI.Platform;

namespace OpenMSnip.Core;

public enum GlobalAction { Capture, Pin, FullScreen, TextTranslate, TranslateReplace, Translate, Ocr, Record, DelayedCapture, LongShot, ToggleShelf, Latex, TogglePins, RepeatCapture, SilentOcr, History, Collage }
public enum HotKeyPreset { AltLetters, CtrlDigits, FunctionKeys, CtrlAlt }

/// <summary>Global shortcut. Stored as text such as "Alt+KeyA".</summary>
[JsonConverter(typeof(KeyComboConverter))]
public readonly record struct KeyCombo(PhysicalKey Key, KeyModifiers Modifiers)
{
    public GlobalHotKeyGesture Gesture => new(Key, Modifiers);

    public string Display => string.Join("+", Parts().Append(KeyName(Key)));

    IEnumerable<string> Parts()
    {
        if (Modifiers.HasFlag(KeyModifiers.Control)) yield return "Ctrl";
        if (Modifiers.HasFlag(KeyModifiers.Alt)) yield return "Alt";
        if (Modifiers.HasFlag(KeyModifiers.Shift)) yield return "Shift";
        if (Modifiers.HasFlag(KeyModifiers.Meta)) yield return "Win";
    }

    public static string KeyName(PhysicalKey key)
    {
        var name = key.ToString();
        return name.StartsWith("Key") && name.Length == 4 ? name[3..] : name.StartsWith("Digit") ? name[5..] : name;
    }

    public override string ToString() => string.Join("+", Parts().Append(Key.ToString()));

    public static bool TryParse(string? text, out KeyCombo combo)
    {
        combo = default;
        var modifiers = KeyModifiers.None;
        foreach (var part in (text ?? "").Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            switch (part)
            {
                case "Ctrl": modifiers |= KeyModifiers.Control; break;
                case "Alt": modifiers |= KeyModifiers.Alt; break;
                case "Shift": modifiers |= KeyModifiers.Shift; break;
                case "Win": modifiers |= KeyModifiers.Meta; break;
                default:
                    if (!Enum.TryParse(part, out PhysicalKey key) || key == PhysicalKey.Unknown) return false;
                    combo = new KeyCombo(key, modifiers);
                    return true;
            }
        return false;
    }

    /// <summary>Function keys may stand alone; any other key needs a modifier so that typing keeps working.</summary>
    public bool IsValidGlobal => Key != PhysicalKey.Unknown && !PhysicalKeys.IsModifier(Key)
        && ((Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0 || Key is >= PhysicalKey.F1 and <= PhysicalKey.F12 or PhysicalKey.PrintScreen);
}

sealed class KeyComboConverter : JsonConverter<KeyCombo>
{
    public override KeyCombo Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        KeyCombo.TryParse(reader.GetString(), out var combo) ? combo : throw new JsonException("Invalid shortcut.");
    public override void Write(Utf8JsonWriter writer, KeyCombo value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

public static class HotKeyPresets
{
    static readonly GlobalAction[] s_order = [GlobalAction.Capture, GlobalAction.Pin, GlobalAction.FullScreen, GlobalAction.TextTranslate, GlobalAction.Translate,
        GlobalAction.Ocr, GlobalAction.Record, GlobalAction.DelayedCapture, GlobalAction.LongShot, GlobalAction.ToggleShelf];
    static readonly PhysicalKey[] s_letters = [PhysicalKey.KeyA, PhysicalKey.KeyT, PhysicalKey.KeyS, PhysicalKey.KeyX, PhysicalKey.KeyD,
        PhysicalKey.KeyE, PhysicalKey.KeyR, PhysicalKey.KeyW, PhysicalKey.KeyF, PhysicalKey.KeyQ];
    static readonly PhysicalKey[] s_digits = [PhysicalKey.Digit1, PhysicalKey.Digit2, PhysicalKey.Digit3, PhysicalKey.Digit4, PhysicalKey.Digit5,
        PhysicalKey.Digit6, PhysicalKey.Digit7, PhysicalKey.Digit8, PhysicalKey.Digit9, PhysicalKey.Digit0];

    public static KeyCombo? Default(HotKeyPreset preset, GlobalAction action)
    {
        bool replace = action == GlobalAction.TranslateReplace;
        int i = Array.IndexOf(s_order, replace ? GlobalAction.TextTranslate : action);
        if (i < 0) return null;
        var shift = replace ? KeyModifiers.Shift : KeyModifiers.None;
        return preset switch
        {
            HotKeyPreset.CtrlDigits => new KeyCombo(s_digits[i], KeyModifiers.Control | shift),
            HotKeyPreset.FunctionKeys => new KeyCombo(PhysicalKey.F1 + (ushort)i, shift),
            HotKeyPreset.CtrlAlt => new KeyCombo(s_letters[i], KeyModifiers.Control | KeyModifiers.Alt | shift),
            _ => new KeyCombo(s_letters[i], KeyModifiers.Alt | shift),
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

    public static char DefaultKey(CanvasAction action) => Defaults[(int)action];
    public static char Key(IReadOnlyDictionary<CanvasAction, char> custom, CanvasAction action) => custom.TryGetValue(action, out char c) ? c : DefaultKey(action);

    public static CanvasAction? Find(IReadOnlyDictionary<CanvasAction, char> custom, PhysicalKey key)
    {
        if (key is < PhysicalKey.KeyA or > PhysicalKey.KeyZ) return null;
        char c = (char)('a' + (key - PhysicalKey.KeyA));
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
