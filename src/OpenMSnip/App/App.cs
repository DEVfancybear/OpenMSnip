using AwAUI.UI;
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

public sealed class AppHost : Application
{
    /// <summary>Set by a second start of the program, which then exits.</summary>
    public static EventWaitHandle? Wake { get; set; }
    public static bool OpenSettings { get; set; }

    public override void OnFrameworkInitializationCompleted()
    {
        Ui.Attach();
        App.LoadConfig();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("app", "Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("app", "Unobserved task exception", e.Exception); e.SetObserved(); };
        Log.Info("app", $"OpenMSnip {App.Version} started");
        App.Controller = new AppController(() => Lifetime!.Shutdown());
        App.Controller.Start();
        Services.Updater.ReportResult();
        Ui.After(600, () => Ui.Run("capture", Capture.CaptureSession.WarmUpAsync));
        if (OpenSettings) Ui.Post(AppController.ShowSettings);
        if (Wake is { } wake) new Thread(() => { while (wake.WaitOne()) Ui.Post(AppController.ShowSettings); }) { IsBackground = true, Name = "Wake" }.Start();
    }
}
