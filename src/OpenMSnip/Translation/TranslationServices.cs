using OpenMSnip.Core;
using OpenMSnip.Services;
using OpenMSnip.Settings;

namespace OpenMSnip.Translation;

/// <summary>The services of the user and what the windows of the translation share.</summary>
public static class TranslationServices
{
    /// <summary>Always reads the current settings, which can be replaced as a whole.</summary>
    public static Dispatcher Dispatcher => new(App.Config, Translator.Shared, SecretStore.Get);

    public static void OpenSettings() => SettingsView.Show(SettingsPage.Translation);

    /// <summary>Errors that a service or the network can cause. Everything else is a mistake in this program.</summary>
    public static bool IsServiceError(Exception e) => e is ServiceException or HttpRequestException or OperationCanceledException;

    /// <summary>Says what went wrong, with a way to the settings of the services.</summary>
    /// <param name="settings">Opens the settings in another way.</param>
    public static void Failed(Exception e, Action? settings = null)
    {
        Translator.LogFailure("A service failed", e);
        Toast.Show(L.T("Translation failed: {0}", Translator.Explain(e)), ToastKind.Error, seconds: 6, actions: new ToastAction(L.T("Set up services"), settings ?? OpenSettings));
    }
}
