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

    public const string Css = """
        .root { width: 100%; height: 100%; scrollbar-color: #8080809e transparent; color: var(--aw-text); font-family: "Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", sans-serif; font-size: 13px; }
        .window { background-color: var(--aw-bg); }
        .row { display: flex; flex-direction: row; align-items: center; gap: 8px; }
        .col { display: flex; flex-direction: column; gap: 8px; }
        .grow { flex: 1; min-width: 0; }
        .muted { color: var(--aw-text-muted); font-size: 12px; }
        .panel { background-color: #1d2027f2; color: #e8eaf0; border: 1px solid #ffffff1f; border-radius: 10px; box-shadow: 0 6px 20px #00000059; }
        .ib { display: flex; flex-direction: row; align-items: center; justify-content: center; gap: 5px; min-width: 28px; height: 28px; padding: 0 5px; border-radius: 7px; color: #dfe3ec; cursor: pointer; flex-shrink: 0; }
        .ib:hover { background-color: #ffffff1c; }
        .ib:active { background-color: #ffffff2e; }
        .ib.on { background-color: #3b82f640; color: #8fbcff; }
        .ib.off { opacity: 0.35; cursor: default; }
        .ib.primary { background-color: #3b82f6; color: #ffffff; padding: 0 10px; }
        .ib.primary:hover { background-color: #5494f8; }
        .ib.danger:hover { background-color: #ef444459; }
        .ib-label { font-size: 12px; font-weight: 600; white-space: nowrap; }
        .sep { width: 1px; height: 16px; background-color: #ffffff26; margin: 0 3px; flex-shrink: 0; }
        .light .ib, .themed .ib { color: var(--aw-text); }
        .themed .ib:hover { background-color: #8080802e; }
        .themed .ib.on { background-color: #3b82f633; color: #3b82f6; }
        .themed .ib.primary { color: #ffffff; }
        .area { width: 100%; min-width: 0; min-height: 0; padding: 9px 11px; font-size: 14px; line-height: 1.5; color: var(--aw-text); background-color: var(--aw-control); border: 1px solid var(--aw-border); border-radius: 8px; resize: none; overflow: auto; }
        .area:focus { border-color: var(--aw-accent); outline: none; }
        """;
}
