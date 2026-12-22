using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip;

/// <summary>Process-wide state. Everything here is used from the UI thread only.</summary>
public static class App
{
    static int s_saveVersion;

    public static AppConfig Config { get; private set; } = new();
    public static AppController Controller { get; internal set; } = null!;
    public static string Version => typeof(App).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    public static void LoadConfig()
    {
        Config = AppConfig.Load();
        L.SetLanguage(Config.Language);
    }

    /// <summary>Saves shortly after the last change, so that dragging a slider writes once.</summary>
    public static void SaveConfig()
    {
        int version = ++s_saveVersion;
        Ui.After(400, () => { if (version == s_saveVersion) { var json = Config; Task.Run(json.Save); } });
    }
}
