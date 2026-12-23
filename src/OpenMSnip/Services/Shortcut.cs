using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using OpenMSnip.Core;

namespace OpenMSnip.Services;

/// <summary>
/// A shortcut that leads to the program: the entry in the Start menu, which Windows Search finds, and the icon on the desktop,
/// which the search of File Explorer finds. The program is one file without an installation, so it writes them itself at the first start.
/// </summary>
public sealed partial class Shortcut
{
    public static readonly Shortcut StartMenu = new(Environment.SpecialFolder.Programs, c => c.StartMenuFor, (c, program) => c.StartMenuFor = program);
    public static readonly Shortcut Desktop = new(Environment.SpecialFolder.DesktopDirectory, c => c.DesktopFor, (c, program) => c.DesktopFor = program);
    static readonly Shortcut[] s_all = [StartMenu, Desktop];

    // Replaced by tests.
    internal static string Program = Environment.ProcessPath!;
    internal string Folder;

    readonly Func<AppConfig, string> _writtenFor;
    readonly Action<AppConfig, string> _remember;

    Shortcut(Environment.SpecialFolder folder, Func<AppConfig, string> writtenFor, Action<AppConfig, string> remember) => (Folder, _writtenFor, _remember) = (Environment.GetFolderPath(folder), writtenFor, remember);

    string File => Path.Combine(Folder, "OpenMSnip.lnk");

    public bool IsThere => System.IO.File.Exists(File);

    /// <summary>Writes the shortcuts at the first start and after the program was moved. One that somebody has removed stays away.</summary>
    public static void Refresh()
    {
        // Such a program could not move to a better place, and will be gone soon.
        if (ProgramPlace.IsTemporary(Program)) return;
        foreach (var shortcut in s_all)
        {
            var writtenFor = shortcut._writtenFor(App.Config);
            bool removed = writtenFor.Length > 0 && !shortcut.IsThere;
            if (!removed && !string.Equals(writtenFor, Program, StringComparison.OrdinalIgnoreCase)) shortcut.Set(true);
        }
    }

    public void Set(bool on)
    {
        try
        {
            if (on) Write(Program); else System.IO.File.Delete(File);
            _remember(App.Config, Program);
            App.SaveConfig();
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { Log.Warn("start", $"The shortcut in {Folder} could not be changed", e); }
    }

    /// <summary>For a program that was just put into its place and has not run there yet.</summary>
    internal static void WriteAll(string program)
    {
        foreach (var shortcut in s_all)
        {
            try { shortcut.Write(program); }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { Log.Warn("start", $"The shortcut in {shortcut.Folder} could not be written", e); }
        }
    }

    void Write(string program)
    {
        Directory.CreateDirectory(Folder);
        Marshal.ThrowExceptionForHR(CoCreateInstance(s_shellLink, 0, 1, typeof(IShellLink).GUID, out var link));
        Marshal.ThrowExceptionForHR(link.SetPath(program));
        Marshal.ThrowExceptionForHR(link.SetWorkingDirectory(Path.GetDirectoryName(program)!));
        Marshal.ThrowExceptionForHR(link.SetDescription(L.T("Screenshots, recording, text recognition and translation")));
        Marshal.ThrowExceptionForHR(((IPersistFile)link).Save(File, 1));
    }

    static readonly Guid s_shellLink = new("00021401-0000-0000-C000-000000000046");
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out IShellLink result);

    /// <summary>The order is the one of the methods in shobjidl_core.h. Those that are not used have no arguments here.</summary>
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("000214F9-0000-0000-C000-000000000046")]
    internal partial interface IShellLink
    {
        [PreserveSig] int GetPath();
        [PreserveSig] int GetIDList();
        [PreserveSig] int SetIDList();
        [PreserveSig] int GetDescription();
        [PreserveSig] int SetDescription(string text);
        [PreserveSig] int GetWorkingDirectory();
        [PreserveSig] int SetWorkingDirectory(string folder);
        [PreserveSig] int GetArguments();
        [PreserveSig] int SetArguments();
        [PreserveSig] int GetHotkey();
        [PreserveSig] int SetHotkey();
        [PreserveSig] int GetShowCmd();
        [PreserveSig] int SetShowCmd();
        [PreserveSig] int GetIconLocation();
        [PreserveSig] int SetIconLocation();
        [PreserveSig] int SetRelativePath();
        [PreserveSig] int Resolve();
        [PreserveSig] int SetPath(string file);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("0000010B-0000-0000-C000-000000000046")]
    internal partial interface IPersistFile
    {
        [PreserveSig] int GetClassID();
        [PreserveSig] int IsDirty();
        [PreserveSig] int Load();
        [PreserveSig] int Save(string file, int remember);
    }
}
