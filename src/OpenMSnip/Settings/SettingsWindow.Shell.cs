using AwAUI.UI;
using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip.Settings;

public sealed partial class SettingsView
{
    /// <summary>What is new in the release that is offered.</summary>
    static IEnumerable<Node> ReleaseText()
    {
        if (Updater.Release is not { } release || Updater.Notes.Length == 0) yield break;
        yield return Group(L.T("New in version {0}", release.Version.ToString(3)));
        yield return new Div { Class = "st-card st-notes", AriaLabel = L.T("New in version {0}", release.Version.ToString(3)), Children = [new Text(Updater.Notes)] };
    }

    /// <summary>The other delays, one click each.</summary>
    static IEnumerable<Node> DelayChips() => AppConfig.Delays.Where(s => s != C.DelaySeconds).Select(s => new Div
    {
        Key = "delay" + s, Class = "home-chip", Role = Role.Button, AriaLabel = L.T("Capture in {0} seconds", s), Children = [new Text(L.T("{0} s", s))],
        OnClick = e => { e.StopPropagation(); Leave(() => App.Controller.StartDelayed(s)); },
    });

    const string ShellCss = """
        .st-dot { width: 8px; height: 8px; flex-shrink: 0; border-radius: 4px; background-color: #3b82f6; }
        .st-progress { width: 180px; flex-shrink: 0; }
        .st-notes { padding: 12px 14px; max-height: 220px; overflow-y: auto; line-height: 1.45; white-space: pre-wrap; }
        .home-chip { height: 24px; padding: 0 8px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; font-size: 12px; border-radius: 12px; border: 1px solid var(--aw-border); background-color: var(--aw-control); cursor: pointer; }
        .home-chip:hover { border-color: #3b82f6; color: #3b82f6; }

        """;
}
