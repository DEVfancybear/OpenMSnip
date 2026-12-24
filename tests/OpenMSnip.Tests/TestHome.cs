using OpenMSnip.Core;

namespace OpenMSnip.Tests;

/// <summary>
/// The folder of one run. Settings, logs, updates and recordings of all tests go there, because the copy that somebody
/// uses on this computer has its own in the usual places. Warnings of tests in its log would even get into its problem reports.
/// </summary>
static class TestHome
{
    public static string Folder { get; private set; } = "";

    /// <summary>Comes before the first test.</summary>
    public static void Open(string name)
    {
        Folder = Directory.CreateTempSubdirectory(name).FullName;
        AppConfig.Directory = Path.Combine(Folder, "config");
        Log.Directory = Path.Combine(Folder, "logs");
        UpdateInstaller.Folder = Path.Combine(Folder, "update");
        FrameSpool.Folder = Path.Combine(Folder, "recordings");
    }
}
