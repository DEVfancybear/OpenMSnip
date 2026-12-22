using AwAUI.Desktop;
using AwAUI.UI;
using OpenMSnip;

// One instance only: a second start asks the running one to show its settings.
using var instance = new Mutex(true, @"Local\OpenMSnip.Instance", out bool first);
using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\OpenMSnip.Wake");
AppHost.Wake = wake;
if (!first && !args.Contains("--allow-second")) { wake.Set(); return 0; }

// The platform is created here because its dispatcher drives the UI thread context.
var platform = DesktopPlatform.Create();
try
{
    OpenMSnip.Controls.Ui.Initialize(platform);
    return AwAppBuilder.Create().UsePlatform(platform).UseGpuRenderer().UseShutdownMode(ShutdownMode.OnExplicitShutdown).Run<AppHost>(args);
}
finally { (platform as IDisposable)?.Dispose(); }
