using System.Diagnostics;
using AwAUI.Platform;
using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;

namespace OpenMSnip.Services;

/// <summary>Hands links, files and folders to Windows. A program or script is never started, only shown in its folder.</summary>
public static class Opener
{
    public enum Way { Link, File, Folder, Editor, Reveal }

    /// <summary>Set by tests, which then only learn what would have been opened.</summary>
    internal static Action<Way, string>? Opened;

    static PlatformServices Platform => Application.Current!.Platform;

    static void Hand(Way way, string target, Func<Task> open)
    {
        if (Opened is { } opened) opened(way, target);
        else Ui.Run("open", open);
    }

    static Task Shell(string program, params string[] arguments) => Task.Run(() => Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = true })?.Dispose());

    /// <summary>Web, mail and phone links only; anything else could start a program.</summary>
    public static void Link(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri is { Scheme: "http" or "https" or "mailto" or "tel" }) Hand(Way.Link, url, () => Platform.Launcher.LaunchUriAsync(uri));
    }

    public static void Reveal(string path) => Hand(Way.Reveal, path, () => Platform.Launcher.RevealAsync(path));

    /// <summary>The name says explicitly that Explorer opens it: a program with the same name in front of an extension must not win.</summary>
    public static void Folder(string path) => Hand(Way.Folder, path, () => Shell("explorer.exe", Path.TrimEndingDirectorySeparator(path)));

    /// <summary>Whether Windows opens the file in a program instead of running it.</summary>
    public static bool MayOpen(string path) => Path.GetExtension(path) is { Length: > 1 } extension && !SelectedText.RunnableExtensions.Contains(extension) && !OtherPrograms.Current.MayRun(extension);

    /// <summary>Opens a file with its own program.</summary>
    public static void File(string path)
    {
        if (!MayOpen(path)) { Reveal(path); return; }
        Hand(Way.File, path, async () => { if (await Platform.Files.TryGetFileFromPathAsync(path) is { } file) await Platform.Launcher.LaunchFileAsync(file); });
    }

    /// <summary>The address that opens the file at a line. Null when the program for this kind of file cannot do that.</summary>
    public static string? EditorAddress(string path, SourcePlace place) => OtherPrograms.Current.DefaultProgram(Path.GetExtension(path)) is { } program ? EditorLinks.For(program, path, place) : null;

    /// <summary>An editor shows the text of a script and does not run it.</summary>
    public static void Editor(string address) { if (EditorLinks.IsEditorAddress(address)) Hand(Way.Editor, address, () => Shell(address)); }
}
