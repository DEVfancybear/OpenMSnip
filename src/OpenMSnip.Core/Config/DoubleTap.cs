using AwAUI.Platform;

namespace OpenMSnip.Core;

/// <summary>Finds shortcuts that are pressed twice in a stream of key events. It keeps the last press only, never what is typed.</summary>
public sealed class DoubleTap(IReadOnlyList<KeyCombo> watched, int hold = DoubleTap.Hold, int interval = DoubleTap.Interval)
{
    /// <summary>A key that is held longer is not a tap, and a second one that comes later is a new beginning. In milliseconds.</summary>
    public const int Hold = 300, Interval = 380;

    KeyModifiers _held;
    int _down, _tapped;
    KeyModifiers _tappedWith;
    long _downAt, _tappedAt = long.MinValue / 2;

    static KeyModifiers Modifier(int vk) => vk switch
    {
        0x10 or 0xA0 or 0xA1 => KeyModifiers.Shift, 0x11 or 0xA2 or 0xA3 => KeyModifiers.Control, 0x12 or 0xA4 or 0xA5 => KeyModifiers.Alt, 0x5B or 0x5C => KeyModifiers.Meta, _ => KeyModifiers.None,
    };

    /// <summary>The Windows code of a key that can be tapped twice, 0 for the others. Signs move with the keyboard layout and are left out.</summary>
    public static int VirtualKey(PhysicalKey key) => key switch
    {
        >= PhysicalKey.KeyA and <= PhysicalKey.KeyZ => 0x41 + (key - PhysicalKey.KeyA), >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 => 0x30 + (key - PhysicalKey.Digit0),
        >= PhysicalKey.F1 and <= PhysicalKey.F12 => 0x70 + (key - PhysicalKey.F1), >= PhysicalKey.F13 and <= PhysicalKey.F24 => 0x7C + (key - PhysicalKey.F13),
        PhysicalKey.Space => 0x20, PhysicalKey.PrintScreen => 0x2C, _ => 0,
    };

    /// <summary>A click between two taps means that they do not belong together.</summary>
    public void Interrupt() => (_down, _tapped) = (0, 0);

    /// <summary>Reports one key event with its time in milliseconds and returns the shortcut that it completes.</summary>
    public KeyCombo? Key(int vk, bool down, long now)
    {
        var modifier = Modifier(vk);
        if (modifier == KeyModifiers.None) return down ? Pressed(vk, now) : Released(vk);
        if (down)
        {
            // Held keys repeat.
            if ((_held & modifier) != 0) return null;
            _held |= modifier;
            (_down, _downAt) = _held == modifier ? ((int)modifier | Alone, now) : (0, now);
            return null;
        }
        _held &= ~modifier;
        int alone = (int)modifier | Alone;
        if (_down != alone) return null;
        if (now - _downAt > hold) { Interrupt(); return null; }
        _down = 0;
        return Tapped(alone, KeyModifiers.None, now, c => PhysicalKeys.IsModifier(c.Key) && ModifierOf(c.Key) == modifier);
    }

    /// <summary>Marks a modifier that is held without any other key, and keeps its code apart from those of keys.</summary>
    const int Alone = 0x10000;

    static KeyModifiers ModifierOf(PhysicalKey key) => key switch { PhysicalKey.ShiftLeft => KeyModifiers.Shift, PhysicalKey.ControlLeft => KeyModifiers.Control, PhysicalKey.AltLeft => KeyModifiers.Alt, _ => KeyModifiers.Meta };

    KeyCombo? Pressed(int vk, long now)
    {
        if (_down == vk) return null;
        _down = vk;
        return Tapped(vk, _held, now, c => c.Modifiers == _held && VirtualKey(c.Key) == vk);
    }

    KeyCombo? Released(int vk) { if (_down == vk) _down = 0; return null; }

    KeyCombo? Tapped(int code, KeyModifiers with, long now, Func<KeyCombo, bool> isIt)
    {
        bool second = _tapped == code && _tappedWith == with && now - _tappedAt <= interval;
        // A third tap starts anew.
        (_tapped, _tappedWith, _tappedAt) = second ? (0, KeyModifiers.None, now) : (code, with, now);
        if (!second) return null;
        foreach (var combo in watched) if (combo.Twice && isIt(combo)) return combo;
        return null;
    }
}
