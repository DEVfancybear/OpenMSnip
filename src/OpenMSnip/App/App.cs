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

    /// <summary>Uses other settings from now on, in every part of the program.</summary>
    public static void Replace(AppConfig config)
    {
        Config = config;
        SaveConfig();
        L.SetLanguage(config.Language);
        Controller.RegisterHotKeys();
        Controller.RebuildMenu();
        Controller.ApplySettings();
        Services.ToolWindow.Retheme();
    }

    /// <summary>Saves shortly after the last change, so that dragging a slider writes once. Only the writing happens on another thread, because the lists may change here meanwhile.</summary>
    public static void SaveConfig()
    {
        int version = ++s_saveVersion;
        Ui.After(400, () => { if (version == s_saveVersion) { var json = Config.ToJson(); Task.Run(() => AppConfig.Write(json)); } });
    }
}
