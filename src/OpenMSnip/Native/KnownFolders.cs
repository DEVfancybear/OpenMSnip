using System.Runtime.InteropServices;

namespace OpenMSnip.Native;

/// <summary>Folders of the user that .NET has no name for.</summary>
public static partial class KnownFolders
{
    [LibraryImport("shell32.dll")] private static unsafe partial int SHGetKnownFolderPath(Guid* id, uint flags, nint token, out nint path);

    /// <summary>The folder for downloads, also when the user has moved it.</summary>
    public static unsafe string? Downloads
    {
        get
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            int result = SHGetKnownFolderPath(&id, 0, 0, out nint path);
            // Windows wants the text released in both cases.
            try { return result == 0 ? Marshal.PtrToStringUni(path) : null; }
            finally { Marshal.FreeCoTaskMem(path); }
        }
    }
}
