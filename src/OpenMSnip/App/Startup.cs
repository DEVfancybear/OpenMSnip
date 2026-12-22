using OpenMSnip.Core;

namespace OpenMSnip;

/// <summary>Reads the command line and makes sure that the program runs once. Used before any window exists.</summary>
public sealed class Startup : IDisposable
{
    readonly Mutex? _instance;

    /// <summary>Set when there is nothing to start; the process ends with this code.</summary>
    public int? ExitCode { get; private init; }
    public bool OpenSettings { get; }
    /// <summary>Started together with Windows: no window opens by itself.</summary>
    public bool InBackground { get; }
    /// <summary>Set by a second start of the program, which then exits.</summary>
    public EventWaitHandle? Wake { get; }

    public const string Background = "--background";

    Startup(string[] args)
    {
        // One instance only: a second start asks the running one to show its window.
        _instance = new Mutex(true, @"Local\OpenMSnip.Instance", out bool first);
        Wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\OpenMSnip.Wake");
        OpenSettings = args.Contains("--settings");
        InBackground = args.Contains(Background);
        if (first || args.Contains("--allow-second")) return;
        Wake.Set();
        ExitCode = 0;
    }

    Startup(int exitCode) => ExitCode = exitCode;

    public static Startup Begin(string[] args)
    {
        // "--data <folder>" keeps settings, history and logs somewhere else.
        if (Array.IndexOf(args, "--data") is >= 0 and var at && at + 1 < args.Length)
        {
            AppConfig.Directory = Path.GetFullPath(args[at + 1]);
            Log.Directory = Path.Combine(AppConfig.Directory, "logs");
            UpdateInstaller.Folder = Path.Combine(AppConfig.Directory, "update");
        }

        // The unpacked new version replaces the files of the old one, and starts it again.
        if (args is ["--apply-update", ..]) { L.SetLanguage(AppConfig.Load().Language); return new(UpdateInstaller.Run(args)); }
        return new(args);
    }

    public void Dispose() { _instance?.Dispose(); Wake?.Dispose(); }
}
