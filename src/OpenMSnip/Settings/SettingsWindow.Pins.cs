using AwAUI.Controls;
using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip.Settings;

public sealed partial class SettingsView
{
    /// <summary>The wheel over a pin changes the same value.</summary>
    internal static void PinGlowChanged() { if (s_window is { IsClosed: false }) s_view!.Invalidate(); }

    Node PinGlow() => Card(Row(L.T("Glow around pins"), L.T("Also changed with Alt and the mouse wheel on a pin. 0 shows only the picture."),
        new Slider { Class = "st-field", Minimum = 0, Maximum = 100, SmallChange = 5, Value = C.PinGlow, AriaLabel = L.T("Glow around pins"), ValueText = $"{C.PinGlow}%", ValueChanged = v => App.Controller.Pins.SetGlow((int)Math.Round(v)) },
        new Text($"{C.PinGlow}%") { Class = "st-note" }));
}
