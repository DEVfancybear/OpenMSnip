using AwAUI.Desktop;
using AwAUI.UI;

namespace OpenMSnip.Desktop;

public static class Program
{
    /// <summary>Drag and drop and the file dialogs of Windows work only on a single-threaded apartment.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        using var startup = Startup.Begin(args);
        if (startup.ExitCode is { } code) return code;

        // Created here because its dispatcher drives the UI thread context of the application.
        var platform = DesktopPlatform.Create();
        try
        {
            return AwAppBuilder.Create().UsePlatform(platform).UseGpuRenderer().UseShutdownMode(ShutdownMode.OnExplicitShutdown)
                .ConfigureHost((_, context) => (Services.Housekeeping.Renderer, Services.Housekeeping.TrimGraphics) = (context.Renderer, GraphicsMemory.Trim))
                .RunApplication(new OpenMSnipApplication(platform, startup), args);
        }
        finally { (platform as IDisposable)?.Dispose(); }
    }
}
