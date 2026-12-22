using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip;

/// <summary>Runs shortcuts that are pressed twice. Windows does not offer them, so the keys are watched, but only while such a shortcut is set.</summary>
sealed class DoubleTapWatcher : IDisposable
{
    /// <summary>Replaced by tests.</summary>
    internal static Func<Action<MouseInput>?, Action<int, bool>, IDisposable> Watch = (mouse, keyboard) => new InputHook(mouse, keyboard);

    readonly Lock _lock = new();
    readonly IDisposable _hook;

    public DoubleTapWatcher(IReadOnlyList<KeyCombo> combos, Action<KeyCombo> pressed)
    {
        var taps = new DoubleTap(combos);
        // Ctrl+click in a list, done quickly, must not count as pressing Ctrl twice. For other shortcuts the mouse does not matter.
        bool modifiers = combos.Any(c => DoubleTap.VirtualKey(c.Key) == 0);
        _hook = Watch(modifiers ? m => { if (m.Kind is MouseKind.Down or MouseKind.Wheel) lock (_lock) taps.Interrupt(); } : null, (vk, down) =>
        {
            KeyCombo? hit;
            lock (_lock) hit = taps.Key(vk, down, Environment.TickCount64);
            if (hit is { } combo) Ui.Post(() => pressed(combo));
        });
    }

    public void Dispose() => _hook.Dispose();
}
