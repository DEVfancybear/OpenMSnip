using System.Collections.Frozen;

namespace OpenMSnip.Core;

/// <summary>What the command line, a second start of the program or a link can ask for. There is no way to pass anything else, such as a path or a text.</summary>
public closed record StartCommand
{
    /// <summary>The toolbar with all functions, as after a double click on the program. When quiet, it does not take the keyboard. When hidden, only its button in the taskbar appears.</summary>
    public sealed record Home(bool Quiet = false, bool Hidden = false) : StartCommand;
    public sealed record Settings : StartCommand;
    /// <summary>Only the icon next to the clock.</summary>
    public sealed record Idle : StartCommand;
    public sealed record Run(GlobalAction Action) : StartCommand;
}

public static class StartCommands
{
    public const string Scheme = "openmsnip";
    /// <summary>In front of a link. Whatever follows the link is ignored, because a link can come from anywhere.</summary>
    public const string Link = "--link";
    const int MaxLength = 64;

    // The names of the original, whose scripts keep working.
    static readonly FrozenDictionary<string, StartCommand> s_names = new Dictionary<string, StartCommand>
    {
        ["home"] = new StartCommand.Home(), ["toolbar"] = new StartCommand.Home(Quiet: true), ["toolbar-hidden"] = new StartCommand.Home(Quiet: true, Hidden: true), ["settings"] = new StartCommand.Settings(), ["prefs"] = new StartCommand.Settings(), ["preferences"] = new StartCommand.Settings(),
        ["tray"] = new StartCommand.Idle(), ["idle"] = new StartCommand.Idle(), ["background"] = new StartCommand.Idle(),
        ["capture"] = Run(GlobalAction.Capture), ["snip"] = Run(GlobalAction.Capture), ["shot"] = Run(GlobalAction.Capture), ["area"] = Run(GlobalAction.Capture),
        ["fullscreen"] = Run(GlobalAction.FullScreen), ["full"] = Run(GlobalAction.FullScreen), ["screen"] = Run(GlobalAction.FullScreen),
        ["delay"] = Run(GlobalAction.DelayedCapture), ["delayed"] = Run(GlobalAction.DelayedCapture), ["timer"] = Run(GlobalAction.DelayedCapture),
        ["repeat"] = Run(GlobalAction.RepeatCapture), ["long"] = Run(GlobalAction.LongShot), ["longshot"] = Run(GlobalAction.LongShot), ["scroll"] = Run(GlobalAction.LongShot),
        ["record"] = Run(GlobalAction.Record), ["video"] = Run(GlobalAction.Record), ["gif"] = Run(GlobalAction.Record), ["mp4"] = Run(GlobalAction.Record),
        ["ocr"] = Run(GlobalAction.Ocr), ["text"] = Run(GlobalAction.Ocr), ["silent-ocr"] = Run(GlobalAction.SilentOcr), ["silentocr"] = Run(GlobalAction.SilentOcr), ["ocr-copy"] = Run(GlobalAction.SilentOcr),
        ["translate"] = Run(GlobalAction.Translate), ["trans"] = Run(GlobalAction.Translate), ["text-translate"] = Run(GlobalAction.TextTranslate), ["lookup"] = Run(GlobalAction.TextTranslate), ["select-trans"] = Run(GlobalAction.TextTranslate),
        ["translate-replace"] = Run(GlobalAction.TranslateReplace), ["replace"] = Run(GlobalAction.TranslateReplace), ["replace-trans"] = Run(GlobalAction.TranslateReplace),
        ["latex"] = Run(GlobalAction.Latex), ["formula"] = Run(GlobalAction.Latex), ["math"] = Run(GlobalAction.Latex),
        ["pin"] = Run(GlobalAction.Pin), ["pins"] = Run(GlobalAction.TogglePins), ["shelf"] = Run(GlobalAction.ToggleShelf), ["rack"] = Run(GlobalAction.ToggleShelf), ["tray-shelf"] = Run(GlobalAction.ToggleShelf), ["hanger"] = Run(GlobalAction.ToggleShelf),
        ["history"] = Run(GlobalAction.History), ["collage"] = Run(GlobalAction.Collage),
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    static StartCommand Run(GlobalAction action) => new StartCommand.Run(action);

    /// <summary>Actions that change nothing and send nothing before the user has chosen a region.</summary>
    static readonly FrozenSet<GlobalAction> s_interactive = [GlobalAction.Capture, GlobalAction.DelayedCapture, GlobalAction.LongShot, GlobalAction.Record, GlobalAction.Ocr, GlobalAction.SilentOcr, GlobalAction.Translate, GlobalAction.Latex, GlobalAction.ToggleShelf, GlobalAction.History, GlobalAction.Collage];

    static StartCommand? Named(ReadOnlySpan<char> name)
    {
        if (name.Length is 0 or > MaxLength) return null;
        Span<char> spelled = stackalloc char[name.Length];
        name.Replace(spelled, '_', '-');
        return s_names.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(spelled, out var command) ? command : null;
    }

    /// <summary>"--capture" or "--enter=capture".</summary>
    public static StartCommand? FromArgument(string argument)
    {
        var name = argument.AsSpan();
        if (!name.StartsWith("--")) return null;
        name = name[2..];
        const string enter = "enter=";
        return Named(name.StartsWith(enter, StringComparison.OrdinalIgnoreCase) ? name[enter.Length..] : name);
    }

    /// <summary>"openmsnip://capture". A web page can open such a link, so it reaches only what the user then has to finish by hand.</summary>
    public static StartCommand? FromLink(string link)
    {
        if (link.Length > MaxLength || !Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Scheme) return null;
        if (uri.AbsolutePath is not ("" or "/") || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.UserInfo.Length > 0 || !uri.IsDefaultPort) return null;
        return Named(uri.Host) switch
        {
            StartCommand.Run run when !s_interactive.Contains(run.Action) => null,
            StartCommand.Idle => null,
            var command => command,
        };
    }

    /// <summary>The words that the running copy receives from a second start, at least one. The running copy reads them again and trusts nothing.</summary>
    public static string[] Message(string[] args) => args is [Link, var link, ..] ? [Link, link] : args.FirstOrDefault(a => FromArgument(a) is not null) is { } found ? [found] : ["--home"];

    /// <summary>Null when a message is not one of the known commands.</summary>
    public static StartCommand? Read(string[] message, bool linksAllowed) => message switch
    {
        [] => new StartCommand.Home(),
        [Link, var link] => linksAllowed ? FromLink(link) : null,
        [var argument] => FromArgument(argument),
        _ => null,
    };
}
