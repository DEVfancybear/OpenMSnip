using AwAUI;
using AwAUI.Themes.Fluent;
using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip.Services;

/// <summary>Colors and shared CSS. Overlay chrome is always dark so it stays readable on any screenshot; windows follow the setting.</summary>
public static class Theme
{
    public static readonly Color Accent = Color.Parse("#3b82f6");

    public static bool IsDark => App.Config.Appearance switch
    {
        AppearanceMode.Light => false, AppearanceMode.Dark => true,
        _ => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0,
    };

    public static void Apply(UIRoot? root)
    {
        if (root is not null) FluentTheme.SetVariant(root, IsDark ? FluentThemeVariant.Dark : FluentThemeVariant.Light);
    }

    /// <summary>The style sheet that every window starts with.</summary>
    public static readonly string Css = StyleSheet("app.css");

    /// <summary>A file of the folder "Styles", which is part of the program.</summary>
    public static string StyleSheet(string file)
    {
        using var reader = new StreamReader(typeof(Theme).Assembly.GetManifestResourceStream("OpenMSnip.Styles." + file)!);
        return reader.ReadToEnd();
    }
}
