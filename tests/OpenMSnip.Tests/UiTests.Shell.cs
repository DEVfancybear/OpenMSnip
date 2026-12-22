using AwAUI;
using OpenMSnip.Core;
using OpenMSnip.Settings;
using static OpenMSnip.Tests.T;

namespace OpenMSnip.Tests;

/// <summary>Tests of settings, shortcuts, the tray and the command line.</summary>
public static partial class UiTests
{
    static async Task ShellScenarios()
    {
        await TestAsync("ui shell: a window opens again in the size it was closed with", async () =>
        {
            App.Config.WindowSizes.Clear();
            var w = await Opened(() => SettingsView.Show(SettingsPage.General)); var first = w.ClientSize; CloseAll();
            Equal(0, App.Config.WindowSizes.Count, "a size that nobody changed is not kept");
            w = await Opened(() => SettingsView.Show(SettingsPage.General)); w.Resize(new Size(first.Width + 90, first.Height - 60), 1); await Frames(); CloseAll();
            w = await Opened(() => SettingsView.Show(SettingsPage.General)); Equal(new Size(first.Width + 90, first.Height - 60), w.ClientSize); CloseAll();
            // A damaged or foreign file cannot make a window unusable.
            App.Config.WindowSizes["settings"] = AppConfig.Parse("""{"windowSizes":{"settings":{"width":-5,"height":1e9}}}""").WindowSizes["settings"];
            w = await Opened(() => SettingsView.Show(SettingsPage.General)); True(w.ClientSize is { Width: >= 720, Height: >= 460 and < 2000 }, w.ClientSize.ToString()); CloseAll();
            App.Config.WindowSizes.Clear();
        });
    }
}
