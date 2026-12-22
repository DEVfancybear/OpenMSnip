using System.Collections.Frozen;
using AwAUI.Platform;

namespace OpenMSnip.Core;

/// <summary>What taking a shortcut away from all other programs would mean.</summary>
public enum ShortcutRisk { None, UsedByPrograms, Essential, OwnedByWindows }

public static class ShortcutAdvice
{
    const KeyModifiers Ctrl = KeyModifiers.Control, Alt = KeyModifiers.Alt, Shift = KeyModifiers.Shift;

    /// <summary>Copying, pasting, undoing, saving, closing: work in any program suffers without them.</summary>
    static readonly FrozenSet<PhysicalKey> s_essential = [PhysicalKey.KeyC, PhysicalKey.KeyV, PhysicalKey.KeyX, PhysicalKey.KeyZ, PhysicalKey.KeyA, PhysicalKey.KeyS, PhysicalKey.KeyW, PhysicalKey.KeyF, PhysicalKey.KeyY];
    static readonly FrozenSet<PhysicalKey> s_common =
    [
        PhysicalKey.KeyN, PhysicalKey.KeyT, PhysicalKey.KeyO, PhysicalKey.KeyP, PhysicalKey.KeyR, PhysicalKey.KeyL, PhysicalKey.KeyD, PhysicalKey.KeyH, PhysicalKey.KeyB, PhysicalKey.KeyI, PhysicalKey.KeyU, PhysicalKey.KeyK,
        PhysicalKey.Tab, PhysicalKey.Enter, PhysicalKey.Backspace, PhysicalKey.Delete, PhysicalKey.Space, PhysicalKey.Home, PhysicalKey.End, PhysicalKey.ArrowLeft, PhysicalKey.ArrowRight,
        PhysicalKey.Digit1, PhysicalKey.Digit2, PhysicalKey.Digit3,
    ];
    static readonly FrozenSet<PhysicalKey> s_commonWithShift = [PhysicalKey.KeyZ, PhysicalKey.KeyT, PhysicalKey.KeyN, PhysicalKey.KeyP, PhysicalKey.KeyV, PhysicalKey.KeyC, PhysicalKey.KeyS, PhysicalKey.Tab];
    static readonly FrozenSet<KeyCombo> s_windows =
    [
        new(PhysicalKey.Tab, Alt), new(PhysicalKey.Tab, Alt | Shift), new(PhysicalKey.F4, Alt), new(PhysicalKey.Escape, Alt), new(PhysicalKey.Space, Alt), new(PhysicalKey.Escape, Ctrl), new(PhysicalKey.Escape, Ctrl | Shift),
        new(PhysicalKey.Delete, Ctrl | Alt), new(PhysicalKey.KeyL, KeyModifiers.Meta), new(PhysicalKey.F12, KeyModifiers.None),
    ];

    /// <summary>Tried in this order when a shortcut is taken: near the default ones first.</summary>
    static readonly PhysicalKey[] s_near =
    [
        PhysicalKey.KeyA, PhysicalKey.KeyS, PhysicalKey.KeyD, PhysicalKey.KeyT, PhysicalKey.KeyE, PhysicalKey.KeyR, PhysicalKey.KeyQ, PhysicalKey.KeyW, PhysicalKey.KeyF, PhysicalKey.KeyG, PhysicalKey.KeyZ, PhysicalKey.KeyX, PhysicalKey.KeyC, PhysicalKey.KeyV,
        PhysicalKey.Digit1, PhysicalKey.Digit2, PhysicalKey.Digit3, PhysicalKey.Digit4, PhysicalKey.Digit5, PhysicalKey.Digit6,
    ];

    public static ShortcutRisk Of(KeyCombo combo)
    {
        // Twice in a row it reaches the other programs as well.
        if (combo.Twice) return ShortcutRisk.None;
        if (s_windows.Contains(combo)) return ShortcutRisk.OwnedByWindows;
        return combo.Modifiers switch
        {
            Ctrl when s_essential.Contains(combo.Key) => ShortcutRisk.Essential,
            Ctrl when s_common.Contains(combo.Key) => ShortcutRisk.UsedByPrograms,
            Ctrl | Shift when s_commonWithShift.Contains(combo.Key) => ShortcutRisk.UsedByPrograms,
            KeyModifiers.None when combo.Key is PhysicalKey.F1 or PhysicalKey.F2 or PhysicalKey.F5 or PhysicalKey.F11 => ShortcutRisk.UsedByPrograms,
            _ => ShortcutRisk.None,
        };
    }

    /// <summary>The first shortcut that nobody uses. <paramref name="isFree"/> asks Windows.</summary>
    public static KeyCombo? Suggest(AppConfig config, Func<KeyCombo, bool> isFree)
    {
        var taken = Enum.GetValues<GlobalAction>().Select(config.HotKey).OfType<KeyCombo>().ToList();
        foreach (var modifiers in (ReadOnlySpan<KeyModifiers>)[Alt, Ctrl | Alt, Ctrl | Shift])
            foreach (var key in s_near)
                if (new KeyCombo(key, modifiers) is var combo && Of(combo) == ShortcutRisk.None && !taken.Any(combo.SameKeys) && isFree(combo)) return combo;
        return null;
    }
}
