using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using OpenMSnip.Core;

namespace OpenMSnip.Services;

/// <summary>
/// The entry in the Start menu, which is also what Windows Search finds. The program is one file without an installation, so it
/// writes the entry itself at the first start.
/// </summary>
public static partial class StartMenu
{
    // Replaced by tests.
    internal static string Folder = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    internal static string Program = Environment.ProcessPath!;

    static string Shortcut => Path.Combine(Folder, "OpenMSnip.lnk");

    public static bool IsListed => File.Exists(Shortcut);

    /// <summary>Lists the program at its first start and after it was moved. An entry that somebody has removed stays away.</summary>
    public static void Refresh()
    {
        // Such a program could not move to a better place, and will be gone soon.
        if (ProgramPlace.IsTemporary(Program)) return;
        bool removed = App.Config.StartMenuFor.Length > 0 && !IsListed;
        if (removed || string.Equals(App.Config.StartMenuFor, Program, StringComparison.OrdinalIgnoreCase)) return;
        Set(true);
    }

    public static void Set(bool on)
    {
        try
        {
            if (on) Write(Program); else File.Delete(Shortcut);
            App.Config.StartMenuFor = Program;
            App.SaveConfig();
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { Log.Warn("start", "The entry in the Start menu could not be changed", e); }
    }

    /// <summary>For a program that was just put into its place and has not run there yet.</summary>
    internal static void List(string program)
    {
        try { Write(program); }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { Log.Warn("start", "The entry in the Start menu could not be written", e); }
    }

    static void Write(string program)
    {
        Directory.CreateDirectory(Folder);
        Marshal.ThrowExceptionForHR(CoCreateInstance(s_shellLink, 0, 1, typeof(IShellLink).GUID, out var link));
        Marshal.ThrowExceptionForHR(link.SetPath(program));
        Marshal.ThrowExceptionForHR(link.SetWorkingDirectory(Path.GetDirectoryName(program)!));
        Marshal.ThrowExceptionForHR(link.SetDescription(L.T("Screenshots, recording, text recognition and translation")));
        Marshal.ThrowExceptionForHR(((IPersistFile)link).Save(Shortcut, 1));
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
