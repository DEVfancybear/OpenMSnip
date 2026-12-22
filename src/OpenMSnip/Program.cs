using AwAUI.Desktop;
using AwAUI.UI;
using OpenMSnip.Core;

namespace OpenMSnip;

public static class Program
{
    /// <summary>Drag and drop and the file dialogs of Windows work only on a single-threaded apartment.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        // "--data <folder>" keeps settings, history and logs somewhere else.
        if (Array.IndexOf(args, "--data") is >= 0 and var at && at + 1 < args.Length)
        {
            AppConfig.Directory = Path.GetFullPath(args[at + 1]);
            Log.Directory = Path.Combine(AppConfig.Directory, "logs");
            UpdateInstaller.Folder = Path.Combine(AppConfig.Directory, "update");
        }

        // The unpacked new version replaces the files of the old one, and starts it again.
        if (args is ["--apply-update", ..]) { L.SetLanguage(AppConfig.Load().Language); return UpdateInstaller.Run(args); }

        // One instance only: a second start asks the running one to show its settings.
        using var instance = new Mutex(true, @"Local\OpenMSnip.Instance", out bool first);
        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\OpenMSnip.Wake");
        AppHost.Wake = wake;
        if (!first && !args.Contains("--allow-second")) { wake.Set(); return 0; }

        AppHost.OpenSettings = args.Contains("--settings");

        // The platform is created here because its dispatcher drives the UI thread context.
        var platform = DesktopPlatform.Create();
        try
        {
            Controls.Ui.Initialize(platform);
            return AwAppBuilder.Create().UsePlatform(platform).UseGpuRenderer().UseShutdownMode(ShutdownMode.OnExplicitShutdown).Run<AppHost>(args);
        }
        finally { (platform as IDisposable)?.Dispose(); }
    }
}
