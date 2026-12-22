using System.Globalization;
using AwAUI;
using AwAUI.Controls;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Ocr;

/// <summary>What the windows for recognized text and for formulas share.</summary>
static class TextWindow
{
    public const string Css = """
        .bar { display: flex; flex-direction: row; align-items: center; gap: 4px; flex-wrap: wrap; flex-shrink: 0; }
        .tw-engine { width: 178px; flex-shrink: 0; }
        .tw-note { padding: 7px 10px; border-radius: 8px; font-size: 12px; line-height: 1.4; background-color: #f59e0b2b; border: 1px solid #f59e0b66; flex-shrink: 0; }
        .tw-error { color: var(--aw-danger); font-size: 12px; line-height: 1.4; flex-shrink: 0; }
        """;

    public static string LetterSize => string.Create(CultureInfo.InvariantCulture, $"font-size:{App.Config.TextWindowFontSize}px");

    public static Node Engines<T>(IReadOnlyList<T> all, Func<T, string> name, T current, Action<T> choose) => new ComboBox
    {
        Key = "engine", Class = "tw-engine", AriaLabel = L.T("Recognition engine"), ItemsSource = all.Select(name).ToList(), SelectedIndex = Math.Max(0, all.ToList().IndexOf(current)),
        SelectedIndexChanged = i => { if (i >= 0 && i < all.Count && !EqualityComparer<T>.Default.Equals(all[i], current)) choose(all[i]); },
    };

    /// <summary>Letter size, light or dark, and the settings.</summary>
    public static Node[] Tools(Action rebuild) =>
    [
        new Div { Class = "grow" },
        Ui.IconButton("minus", L.T("Smaller text") + "  (Ctrl+−)", _ => Resize(-1, rebuild), enabled: App.Config.TextWindowFontSize > 11),
        Ui.IconButton("plus", L.T("Larger text") + "  (Ctrl++)", _ => Resize(1, rebuild), enabled: App.Config.TextWindowFontSize < 24),
        Ui.IconButton("contrast", L.T("Light or dark windows"), _ => { App.Config.Appearance = Theme.IsDark ? AppearanceMode.Light : AppearanceMode.Dark; App.SaveConfig(); ToolWindow.Retheme(); rebuild(); }),
        Ui.IconButton("settings", L.T("Settings for text and formulas"), _ => Settings.SettingsView.Show(Settings.SettingsPage.Text)),
    ];

    static void Resize(float? step, Action rebuild)
    {
        App.Config.TextWindowFontSize = step is { } s ? Math.Clamp(App.Config.TextWindowFontSize + s, 11, 24) : AppConfig.DefaultTextWindowFontSize;
        App.SaveConfig();
        rebuild();
    }

    /// <summary>Ctrl with plus, minus and zero changes the letters, also while the text box has the focus.</summary>
    public static bool SizeKey(KeyEvent e, Action rebuild)
    {
        if (!e.Modifiers.Has(KeyModifiers.Control) || e.Modifiers.Has(KeyModifiers.Alt)) return false;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.Equal or PhysicalKey.NumpadAdd: Resize(1, rebuild); break;
            case PhysicalKey.Minus or PhysicalKey.NumpadSubtract: Resize(-1, rebuild); break;
            case PhysicalKey.Digit0 or PhysicalKey.Numpad0: Resize(null, rebuild); break;
            default: return false;
        }
        e.PreventDefault();
        e.StopPropagation();
        return true;
    }

    public static bool IsEnter(KeyEvent e) => e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumpadEnter && e.Modifiers.Has(KeyModifiers.Control);
}
