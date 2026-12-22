using System.Collections.Frozen;

namespace OpenMSnip.Core;

/// <summary>Programs that need care when their selected text is read, by the name of their process without ".exe".</summary>
public static class ProgramKinds
{
    static readonly FrozenSet<string> s_terminals = [with(StringComparer.OrdinalIgnoreCase),
        "WindowsTerminal", "cmd", "powershell", "pwsh", "conhost", "OpenConsole", "wsl", "bash", "mintty", "alacritty", "wezterm", "wezterm-gui", "Tabby", "Hyper", "Termius", "WindTerm", "MobaXterm", "putty", "kitty",
        "Xshell", "SecureCRT", "ConEmu", "ConEmu64", "FluentTerminal.App", "rio", "ghostty", "warp", "Wave", "electerm", "FinalShell"];

    static readonly FrozenSet<string> s_editors = [with(StringComparer.OrdinalIgnoreCase),
        "Code", "Code - Insiders", "Cursor", "Windsurf", "VSCodium", "Trae", "Trae CN", "Kiro", "Antigravity", "Zed", "sublime_text", "notepad++", "devenv",
        "idea64", "pycharm64", "webstorm64", "phpstorm64", "rubymine64", "clion64", "goland64", "datagrip64", "rider64", "rustrover64", "studio64", "fleet"];

    static readonly FrozenSet<string> s_secret = [with(StringComparer.OrdinalIgnoreCase),
        "1Password", "Bitwarden", "Dashlane", "KeePass", "KeePassXC", "LastPass", "Enpass", "Proton Pass", "ProtonPass", "NordPass", "keeperpasswordmanager", "RoboForm", "identities"];

    static readonly FrozenSet<string> s_remote = [with(StringComparer.OrdinalIgnoreCase),
        "mstsc", "msrdc", "msrdcw", "Windows365", "vmware", "vmplayer", "vmware-view", "VirtualBoxVM", "VirtualBox", "vmconnect", "TeamViewer", "AnyDesk", "RustDesk", "parsecd", "Moonlight", "wfica32", "CDViewer",
        "vncviewer", "tvnviewer", "nxplayer.bin", "ToDesk", "SunloginClient", "AweSun", "strwinclt", "scrcpy", "qemu-system-x86_64"];

    /// <summary>Here a drag moves or marks things, and Ctrl+C copies files, layers or shapes.</summary>
    static readonly FrozenSet<string> s_objects = [with(StringComparer.OrdinalIgnoreCase),
        "explorer", "Photoshop", "Illustrator", "InDesign", "AfterFX", "Adobe Premiere Pro", "Figma", "blender", "Resolve", "krita", "inkscape", "gimp", "mspaint", "PaintDotNet", "Unity", "UnrealEditor", "acad", "SLDWORKS", "3dsmax", "maya"];

    static readonly FrozenSet<string> s_documents = [with(StringComparer.OrdinalIgnoreCase), "WINWORD", "EXCEL", "POWERPNT", "ONENOTE", "soffice.bin", "soffice", "wps", "et", "wpp"];

    /// <summary>A console window belongs to the program that runs in it, so its class counts as well.</summary>
    public static bool IsTerminal(string name, string windowClass = "") => windowClass is "ConsoleWindowClass" or "CASCADIA_HOSTING_WINDOW_CLASS" || s_terminals.Contains(name);
    public static bool IsEditor(string name) => s_editors.Contains(name);
    /// <summary>Password managers: their text is never read.</summary>
    public static bool IsSecret(string name) => s_secret.Contains(name);

    /// <summary>
    /// Whether Ctrl+C can only mean "copy". In a terminal it stops the running command, and a remote computer
    /// would put its answer on the clipboard at some later time.
    /// </summary>
    public static bool MayCopy(string name, string windowClass = "") => !IsTerminal(name, windowClass) && !s_secret.Contains(name) && !s_remote.Contains(name) && !s_objects.Contains(name);

    /// <summary>Whether "everything in the text box" is a message or a form field, and not a whole document or source file.</summary>
    public static bool MayReplaceAll(string name, string windowClass = "") => MayCopy(name, windowClass) && !IsEditor(name) && !s_documents.Contains(name);
}
