using System.Text.RegularExpressions;

namespace OpenMSnip.Core;

/// <summary>
/// Local diagnostics in %LOCALAPPDATA%\OpenMSnip\logs: two rolling files, about 1 MB in total.
/// Never pass screenshots, recognized or selected text here; keys and e-mail addresses are masked as a second line of defense.
/// </summary>
public static partial class Log
{
    const long MaxBytes = 512 * 1024;
    static readonly Lock s_lock = new();
    public static string Directory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenMSnip", "logs");
    public static string FilePath => Path.Combine(Directory, "openmsnip.log");

    public static void Info(string area, string message) => Write("INFO", area, message, null);
    public static void Warn(string area, string message, Exception? e = null) => Write("WARN", area, message, e);
    public static void Error(string area, string message, Exception? e = null) => Write("ERROR", area, message, e);

    /// <summary>The last lines of the log.</summary>
    public static IReadOnlyList<string> Tail(int lines = 120)
    {
        try { lock (s_lock) return File.Exists(FilePath) ? [.. File.ReadLines(FilePath).TakeLast(lines)] : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    static void Write(string level, string area, string message, Exception? e)
    {
        var line = Mask($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} [{area}] {message}{(e is null ? "" : $" | {e.GetType().Name}: {e.Message}")}") + Environment.NewLine;
        try
        {
            lock (s_lock)
            {
                System.IO.Directory.CreateDirectory(Directory);
                if (new FileInfo(FilePath) is { Exists: true, Length: > MaxBytes }) File.Move(FilePath, FilePath + ".1", overwrite: true);
                File.AppendAllText(FilePath, line);
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }

    public static string Mask(string text) => Email().Replace(Secret().Replace(text, "$1***"), "***@***");

    [GeneratedRegex(@"(?i)\b(sk-|key-|bearer\s+|api[_-]?key[=:]\s*|token[=:]\s*)[A-Za-z0-9_\-\.]{6,}")] private static partial Regex Secret();
    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")] private static partial Regex Email();
}
