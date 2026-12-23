using System.Diagnostics;
using OpenMSnip.Core;

namespace OpenMSnip.Services;

/// <summary>
/// A program that is opened straight from the browser or from a zip file lies in a temporary folder, which is emptied sooner or
/// later. It then copies itself to where the programs of one user belong, and goes on from there.
/// </summary>
public static class ProgramPlace
{
    // Replaced by tests.
    internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "OpenMSnip");
    internal static string Program = Environment.ProcessPath!;
    internal static Action<string, string[]> Launch = Start;

    static string Home => Path.Combine(Folder, UpdateInstaller.Executable);

    /// <summary>The variable for the temporary folder can hold a short name such as "SOMEON~1", so the usual place counts as well.</summary>
    public static bool IsTemporary(string program) => ((string[])[Path.GetTempPath(), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Temp\")])
        .Any(folder => program.StartsWith(folder, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the copy in the right place was started instead of this one, which then has nothing left to do.</summary>
    public static bool MoveIn(string[] args)
    {
        bool test = false;
#if DEBUG
        // Lets a debug build move into a folder for tests. Not part of release builds.
        if (Environment.GetEnvironmentVariable("OPENMSNIP_PROGRAMS") is { Length: > 0 } folder) (Folder, Shortcut.StartMenu.Folder, Shortcut.Desktop.Folder, test) = (Path.Combine(folder, "OpenMSnip"), folder, Path.Combine(folder, "Desktop"), true);
#endif
        if (!IsTemporary(Program) || Program.Equals(Home, StringComparison.OrdinalIgnoreCase)) return false;
        // A copy beside another one or with settings of its own is there on purpose.
        if (!test && (args.Contains("--data") || args.Contains("--allow-second"))) return false;
        try
        {
            bool isNew = !File.Exists(Home);
            if (isNew || IsOlder(Home)) Copy(isNew);
            if (isNew) Shortcut.WriteAll(Home);
            Autostart.Move(Program, Home);
            LinkScheme.Move(Program, Home);
            Launch(Home, args);
            Log.Info("start", "Goes on from the folder for programs");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("start", "Stays in the temporary folder", e);
            return false;
        }
    }

    static bool IsOlder(string program) => FileVersionInfo.GetVersionInfo(program) is var there && new Version(there.FileMajorPart, there.FileMinorPart, there.FileBuildPart) < Version.Parse(App.Version);

    /// <summary>Writes the content only, as an installer does: the mark of a download belongs to the file that Windows has already asked about.</summary>
    static void Copy(bool isNew)
    {
        Directory.CreateDirectory(Folder);
        var part = Path.Combine(Folder, $"{Guid.NewGuid():N}.part");
        try
        {
            using (var from = File.OpenRead(Program))
            using (var to = File.Create(part)) from.CopyTo(to);
            File.Move(part, Home, overwrite: true);
        }
        // The older copy is running. It gets the command and updates itself later.
        catch (Exception e) when (!isNew && e is IOException or UnauthorizedAccessException) { Log.Info("start", "The copy in the folder for programs is in use"); }
        finally { File.Delete(part); }
    }

    static void Start(string program, string[] args)
    {
        using var started = Process.Start(new ProcessStartInfo(program, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(program)! });
    }
}
