using System.Runtime.InteropServices;

namespace OpenMSnip.Native;

public static partial class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_MEMORY_COUNTERS_EX
    {
        public uint cb, PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage;
    }

    [LibraryImport("kernel32.dll")] private static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] private static unsafe partial int K32GetProcessMemoryInfo(nint process, PROCESS_MEMORY_COUNTERS_EX* counters, uint size);

    /// <summary>The memory that only this program uses, whoever in it asked for it.</summary>
    public static unsafe long PrivateBytes()
    {
        var counters = new PROCESS_MEMORY_COUNTERS_EX { cb = (uint)sizeof(PROCESS_MEMORY_COUNTERS_EX) };
        return K32GetProcessMemoryInfo(GetCurrentProcess(), &counters, counters.cb) != 0 ? (long)counters.PrivateUsage : 0;
    }
}
