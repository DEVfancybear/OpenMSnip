using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Services;

/// <summary>Opens normal, themed windows on the display under the cursor.</summary>
public static class ToolWindow
{
    static readonly List<Shell> s_shells = [];

    /// <summary>Applies the current appearance and gives the content the window background.</summary>
    sealed class Shell(Node content) : Component
    {
        protected override string GlobalStyleSheet => Theme.Css;
        protected override void OnMount() { s_shells.Add(this); Retheme(); }
        protected override void OnUnmount() => s_shells.Remove(this);
        public void Retheme() => Theme.Apply(Root);
        protected override Node Build() => new Div { Class = "root window themed", Children = [content] };
    }

    /// <param name="place">Position on the desktop and size from <see cref="Remembered"/>. It wins over the other arguments.</param>
    public static Window Show(string title, Node content, Size size, PixelRect? near = null, bool topmost = false, Size? min = null, WindowPlace? place = null)
    {
        var d = place is { } p ? Displays.At(p.X, p.Y) : near is { } r ? Displays.At(r.X + r.Width / 2, r.Y + r.Height / 2) : Displays.UnderCursor();
        if (place is not null) size = new Size(place.Width, place.Height);
        float w = MathF.Min(size.Width, d.WorkArea.Width / d.Scale - 24), h = MathF.Min(size.Height, d.WorkArea.Height / d.Scale - 60);
        int pw = (int)(w * d.Scale), ph = (int)(h * d.Scale);
        int x = d.WorkArea.X + (d.WorkArea.Width - pw) / 2, y = d.WorkArea.Y + (d.WorkArea.Height - ph) / 2;
        if (place is not null) (x, y) = (Math.Clamp(place.X, d.WorkArea.X, Math.Max(d.WorkArea.X, d.WorkArea.X + d.WorkArea.Width - pw)), Math.Clamp(place.Y, d.WorkArea.Y, Math.Max(d.WorkArea.Y, d.WorkArea.Y + d.WorkArea.Height - ph)));
        else if (near is { } n)
        {
            // The size is that of the content; the border of the window comes on top.
            int border = (int)(18 * d.Scale);
            x = Math.Clamp(n.X, d.WorkArea.X + 8, Math.Max(d.WorkArea.X + 8, d.WorkArea.X + d.WorkArea.Width - pw - border));
            y = n.Y + n.Height + 8 + ph <= d.WorkArea.Y + d.WorkArea.Height ? n.Y + n.Height + 8 : Math.Max(d.WorkArea.Y + 40, n.Y - ph - 48);
        }
        var window = new Window(new WindowOptions
        {
            Title = title, Size = new Size(w, h), Position = new Point(x / d.Scale, y / d.Scale), Topmost = topmost,
            MinWidth = min?.Width ?? 360, MinHeight = min?.Height ?? 240, Theme = Theme.IsDark ? WindowTheme.Dark : WindowTheme.Light, Icon = AppIcon.Bitmap(32),
        }) { Content = new Shell(content) };
        window.Show();
        window.MovePhysical(x, y);
        window.ForceForeground();
        return window;
    }

    /// <summary>Where the window with this name was when it was closed.</summary>
    public static WindowPlace? Remembered(string name) => App.Config.WindowPlaces.GetValueOrDefault(name);

    /// <summary>Stores place and size of the window under a name when it closes.</summary>
    public static void Remember(this Window window, string name) => window.Closing += () =>
    {
        var (at, size) = (window.PhysicalBounds(), window.ClientSize);
        if (at.Width == 0) at = new PixelRect((int)window.Position.X, (int)window.Position.Y, 1, 1);
        // A minimized window is far outside of every display.
        if (window.WindowState == WindowState.Normal) App.Config.WindowPlaces[name] = new WindowPlace(at.X, at.Y, size.Width, size.Height);
        App.SaveConfig();
        return true;
    };

    /// <summary>Applies a changed appearance to every open window.</summary>
    public static void Retheme() { foreach (var s in s_shells) s.Retheme(); }
}
