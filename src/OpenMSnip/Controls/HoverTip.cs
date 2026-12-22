using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Controls;

/// <summary>The name of a button next to a small bar that has no room for it. The mouse goes through it.</summary>
/// <param name="bar">The bar in pixels of the screen.</param>
/// <param name="below">The side of the bar with more room, or away from what the bar belongs to.</param>
public sealed class HoverTip(PixelRect bar, bool below)
{
    const int Delay = 220, Height = 26, Gap = 4;
    Window? _window;
    int _version;

    /// <summary>Shows the name when the pointer stays on the button. <paramref name="center"/> is its middle in the bar, in points.</summary>
    public void Show(string text, float center)
    {
        Hide();
        int version = _version;
        Ui.After(Delay, () => { if (version == _version) Open(text, center); });
    }

    public void Hide() { _version++; _window?.Close(); _window = null; }

    void Open(string text, float center)
    {
        var d = Displays.At(bar.X, bar.Y);
        float w = MathF.Min(MathF.Ceiling(TextRendering.Layout(text, 12, Color.White).Width) + 20, 520);
        int pw = (int)(w * d.Scale), ph = (int)(Height * d.Scale), gap = (int)(Gap * d.Scale);
        int x = Math.Clamp(bar.X + (int)(center * d.Scale) - pw / 2, d.WorkArea.X, Math.Max(d.WorkArea.X, d.WorkArea.X + d.WorkArea.Width - pw)), above = bar.Y - gap - ph, under = bar.Y + bar.Height + gap;
        int y = below ? under + ph <= d.WorkArea.Y + d.WorkArea.Height ? under : above : above >= d.WorkArea.Y ? above : under;
        var window = _window = new Window(new WindowOptions
        {
            Title = "OpenMSnip Tip", Decorations = WindowDecorations.None, TransparentBackground = true, Topmost = true, ShowInTaskbar = false, ShowActivated = false, CanActivate = false,
            Resizable = false, Size = new Size(w, Height), Position = new Point(x / d.Scale, y / d.Scale), InputRegion = WindowInputRegion.Empty,
        }) { Content = new TipView(text) };
        window.Show();
        window.SetPhysicalBounds(new PixelRect(x, y, pw, ph));
        window.SetClickThrough();
    }

    sealed class TipView(string text) : Component
    {
        protected override string GlobalStyleSheet => Theme.Css + ".tip { width: 100%; height: 100%; display: flex; align-items: center; justify-content: center; border-radius: 6px; background-color: #1d2027f2; color: #ffffff; } .tip-text { font-size: 12px; white-space: nowrap; }";
        protected override Node Build() => new Div { Class = "root tip", Children = [new Text(text) { Class = "tip-text" }] };
    }
}
