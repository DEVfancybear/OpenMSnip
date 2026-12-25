using Microsoft.Win32;
using OpenMSnip.Core;

namespace OpenMSnip.Services;

/// <summary>Lets links such as "openmsnip://capture" start a function. Off until the user turns it on; the entry belongs to the current user only.</summary>
public static class LinkScheme
{
    // Replaced by tests.
    internal static string Key = @"Software\Classes\" + StartCommands.Scheme;
    static string Command => CommandOf(Environment.ProcessPath!);

    static string CommandOf(string program) => $"\"{program}\" {StartCommands.Link} \"%1\"";

    /// <summary>False as well when the entry belongs to a copy in another folder.</summary>
    public static bool IsEnabled
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(Key + @"\shell\open\command"); return key?.GetValue(null) is string s && s.Equals(Command, StringComparison.OrdinalIgnoreCase); }
    }

    /// <summary>The program that opens links, which can be another copy than this one.</summary>
    internal static string? Owner
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(Key + @"\shell\open\command"); return ProgramPlace.FirstQuoted(key?.GetValue(null) as string); }
    }

    /// <summary>The program lies somewhere else now.</summary>
    internal static void Move(string from, string to)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key + @"\shell\open\command", writable: true);
        if (key?.GetValue(null) is string s && s.Equals(CommandOf(from), StringComparison.OrdinalIgnoreCase)) key.SetValue(null, CommandOf(to));
    }

    public static void Set(bool on)
    {
        if (!on) { Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false); return; }
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        key.SetValue(null, "URL:OpenMSnip");
        key.SetValue("URL Protocol", "");
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue(null, Command);
    }
}
