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

    /// <summary>Formats that need a codec appear once it is there. The chosen one stays visible, also when its codec was removed.</summary>
    Node PictureFormat()
    {
        ExportFormat[] formats = [.. Enum.GetValues<ExportFormat>().Where(f => PictureCodecs.IsWritable(f) || f == C.ExportFormat)];
        var note = !PictureCodecs.IsWritable(C.ExportFormat) ? L.T("Windows has no codec for {0} at the moment, so PNG is used.", C.ExportFormat.Info().Name)
            : formats.Length < Enum.GetValues<ExportFormat>().Length ? L.T("HEIC and AVIF appear here when their extensions from the Microsoft Store are installed.") : null;
        return Choice(L.T("Picture format"), note, [.. formats.Select(f => (f, f.Info().Name))], C.ExportFormat, v => C.ExportFormat = v);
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
        .st-tools { margin-top: 10px; flex-wrap: wrap; row-gap: 6px; }
        .st-twice { width: 30px; height: 24px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; font-size: 12px; border-radius: 6px; color: var(--aw-text-muted); cursor: pointer; }
        .st-twice:hover { background-color: #8080802a; }
        .st-twice.on { color: #ffffff; background-color: #3b82f6; }
        .home-chip { height: 24px; padding: 0 8px; flex-shrink: 0; display: flex; align-items: center; justify-content: center; font-size: 12px; border-radius: 12px; border: 1px solid var(--aw-border); background-color: var(--aw-control); cursor: pointer; }
        .home-chip:hover { border-color: #3b82f6; color: #3b82f6; }

        """;
}
