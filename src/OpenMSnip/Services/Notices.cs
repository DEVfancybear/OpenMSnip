using System.Diagnostics;
using OpenMSnip.Controls;
using OpenMSnip.Core;

namespace OpenMSnip.Services;

/// <summary>The license of the program and of everything in it. They are inside of the program, which is a single file.</summary>
public static class Notices
{
    static readonly string[] s_files = ["LICENSE", "THIRD-PARTY-NOTICES.md", "dotnet-LICENSE.txt", "dotnet-ThirdPartyNotices.txt"];

    public static string Text => string.Join($"\n\n{new string('=', 80)}\n\n", s_files.Select(Read)).ReplaceLineEndings();

    static string Read(string file)
    {
        using var reader = new StreamReader(typeof(Notices).Assembly.GetManifestResourceStream("OpenMSnip.Notices." + file)!);
        return reader.ReadToEnd().Trim();
    }

    /// <summary>Shows them in the text editor of this user.</summary>
    public static void Open() => Ui.Guard("notices", () =>
    {
        var folder = Directory.CreateDirectory(Path.GetDirectoryName(Log.Directory)!).FullName;
        var path = Path.Combine(folder, "licenses.txt");
        File.WriteAllText(path, Text);
        using var editor = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    });
}
