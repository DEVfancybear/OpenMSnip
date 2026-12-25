using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Capture;

/// <summary>
/// Dictionaries and similar programs press Ctrl+C by themselves after every drag, to get the text that was selected. During a
/// capture that would finish it with a copy. Such a key comes from a program, right after the drag, and together with its Ctrl
/// key. People who control this computer from afar send keys through a program as well, but not both at the same moment.
/// </summary>
sealed class StrayCopy
{
    /// <summary>Milliseconds after a drag in which other programs react to it, and between two keys that no person presses so quickly.</summary>
    const int Reaction = 250, Together = 40;

    /// <summary>Whether the input that is being handled was made by a program. Tests put their own answer here.</summary>
    internal static Func<bool> FromProgram { get; set; } = Win32.IsInputInjected;
    /// <summary>The time of the input itself: the first picture with the bars takes a while, and keys wait meanwhile.</summary>
    internal static Func<long> Clock { get; set; } = () => Win32.GetMessageTime();

    Point _start;
    bool _dragged;
    long _dragEnd = long.MinValue / 2, _control = long.MinValue / 2;

    public void PointerDown(Point p) => (_start, _dragged) = (p, false);
    public void PointerMove(PointerEvent e) => _dragged |= e.Buttons.HasFlag(PointerButtons.Left) && Geometry.Distance(_start, e.Position) > 4;
    public void PointerUp() { if (_dragged) (_dragged, _dragEnd) = (false, Clock()); }

    /// <summary>Has to see every key. True for one that has to be ignored.</summary>
    public bool Ignores(KeyEvent e)
    {
        long now = Clock();
        if (e.PhysicalKey is PhysicalKey.ControlLeft or PhysicalKey.ControlRight) { if (!e.IsRepeat) _control = FromProgram() ? now : long.MinValue / 2; return false; }
        if (e.PhysicalKey != PhysicalKey.KeyC || e.Modifiers != KeyModifiers.Control || now - _dragEnd > Reaction || now - _control > Together || !FromProgram()) return false;
        Log.Info("capture", "Ignored a Ctrl+C that another program sent after a drag");
        return true;
    }
}
