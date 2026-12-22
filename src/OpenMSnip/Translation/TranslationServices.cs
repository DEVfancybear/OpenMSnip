using System.Diagnostics;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Settings;

namespace OpenMSnip.Translation;

/// <summary>The services of the user and what the windows of the translation share.</summary>
public static class TranslationServices
{
    /// <summary>Always reads the current settings, which can be replaced as a whole.</summary>
    public static Dispatcher Dispatcher => new(App.Config, Translator.Shared, SecretStore.Get);

    public static void OpenSettings() => SettingsView.Show(SettingsPage.Translation);

    /// <summary>The name of the program that owns a window, for example "notepad". Empty when Windows does not tell it.</summary>
    public static string ProgramOf(nint window)
    {
        if (Win32.GetWindowThreadProcessId(window, out uint id) == 0) return "";
        try { using var process = Process.GetProcessById((int)id); return process.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return ""; }
    }

    /// <summary>Errors that a service or the network can cause. Everything else is a mistake in this program.</summary>
    public static bool IsServiceError(Exception e) => e is ServiceException or HttpRequestException or OperationCanceledException;
}
