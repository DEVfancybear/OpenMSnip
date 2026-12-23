using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip;

/// <summary>Reads the command line and makes sure that the program runs once. Used before any window exists.</summary>
public sealed class Startup : IDisposable
{
    readonly Mutex? _instance;

    /// <summary>Set when there is nothing to start; the process ends with this code.</summary>
    public int? ExitCode { get; private init; }
    /// <summary>What to do as soon as the program is ready.</summary>
    public StartCommand Command { get; } = new StartCommand.Idle();
    /// <summary>The one copy that other starts hand their commands to.</summary>
    public bool IsFirst { get; }
    /// <summary>False for a copy that runs beside another one or keeps its settings somewhere else, as in tests.</summary>
    public bool IsOrdinary { get; }
    /// <summary>Set by a second start that could not hand over its command.</summary>
    public EventWaitHandle? Wake { get; }

    public const string Background = "--background";

    Startup(string[] args)
    {
        _instance = new Mutex(true, @"Local\OpenMSnip.Instance", out bool first);
        Wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\OpenMSnip.Wake");
        IsFirst = first;
        IsOrdinary = first && !args.Contains("--data");
        var message = StartCommands.Message(args);
        if (first || args is not [StartCommands.Link, ..] && args.Contains("--allow-second"))
        {
            // A link that is not accepted still opens the window, so that the start is not without any effect.
            Command = StartCommands.Read(message, LinkScheme.IsEnabled) ?? new StartCommand.Home();
            return;
        }
        // One instance only: the running one does what this one was started for.
        if (!CommandPipe.Send(CommandPipe.Name, message)) Wake.Set();
        ExitCode = 0;
    }

    Startup(int exitCode) => ExitCode = exitCode;

    public static Startup Begin(string[] args)
    {
        // A link comes from a web page or another program. Nothing behind it is read, so it cannot bring options of its own.
        if (args is [StartCommands.Link, ..]) return new(args);

        // "--data <folder>" keeps settings, history and logs somewhere else.
        if (Array.IndexOf(args, "--data") is >= 0 and var at && at + 1 < args.Length)
        {
            AppConfig.Directory = Path.GetFullPath(args[at + 1]);
            Log.Directory = Path.Combine(AppConfig.Directory, "logs");
            UpdateInstaller.Folder = Path.Combine(AppConfig.Directory, "update");
        }

        // The unpacked new version replaces the files of the old one, and starts it again.
        if (args is ["--apply-update", ..]) { L.SetLanguage(AppConfig.Load().Language); return new(UpdateInstaller.Run(args)); }
        if (Updater.Replaceable && ProgramPlace.MoveIn(args)) return new(0);
        return new(args);
    }

    public void Dispose() { _instance?.Dispose(); Wake?.Dispose(); }
}
