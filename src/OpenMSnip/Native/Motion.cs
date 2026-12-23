using System.Runtime.InteropServices;

namespace OpenMSnip.Native;

/// <summary>Whether the user has turned animations off in Windows.</summary>
public static partial class Motion
{
    [LibraryImport("user32.dll")] private static unsafe partial int SystemParametersInfoW(uint action, uint param, void* value, uint flags);

    public static unsafe bool IsReduced
    {
        get
        {
            int animated = 1;
            return SystemParametersInfoW(0x1042, 0, &animated, 0) != 0 && animated == 0; // SPI_GETCLIENTAREAANIMATION
        }
    }
}
