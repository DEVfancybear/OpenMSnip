using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip;

/// <summary>The application, for whichever host starts it. It runs until the user quits: the tray icon and shortcuts work without any window.</summary>
public sealed class OpenMSnipApplication : Application
{
    readonly Startup _startup;

    public OpenMSnipApplication(PlatformBackend platform, Startup startup)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA) throw new InvalidOperationException("Main needs [STAThread]: drag and drop does not work without it.");
        _startup = startup;
        Ui.Initialize(platform);
    }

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
        Services.Autostart.Refresh();
        if (_startup.OpenSettings) Ui.Post(AppController.ShowSettings); else if (!_startup.InBackground) Ui.Post(AppController.ShowHome);
        if (_startup.Wake is { } wake) new Thread(() => { while (wake.WaitOne()) Ui.Post(AppController.ShowHome); }) { IsBackground = true, Name = "Wake" }.Start();
    }
}
