using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Native;
using OpenMSnip.Services;

namespace OpenMSnip.Recording;

/// <summary>Ends a recording in time when the disk gets full or the computer goes to sleep.</summary>
sealed class RecordingGuard : IDisposable
{
    /// <summary>Windows itself gets into trouble below this.</summary>
    public const long LeastFree = 512L << 20;

    internal static Func<string, long> FreeBytes = static folder => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
    internal static int Interval = 5000;

    readonly ScreenRecorder _recorder;
    readonly Action<string> _interrupt;
    readonly CancellationTokenSource _stop = new();

    /// <summary>The action gets the reason for the user, on the UI thread.</summary>
    public RecordingGuard(ScreenRecorder recorder, Action<string> interrupt)
    {
        (_recorder, _interrupt) = (recorder, interrupt);
        PowerEvents.Suspending += OnSuspending;
        Ui.Run("record", WatchDisks);
    }

    void OnSuspending()
    {
        // The frames are on the disk already. The file is written before the computer sleeps, or right after it wakes up.
        _recorder.Pause();
        Ui.Post(() => Interrupt(L.T("The computer is going to sleep, so the recording was saved")));
    }

    async Task WatchDisks()
    {
        string[] folders = [FrameSpool.Folder, ImageActions.SaveFolder];
        while (!_stop.IsCancellationRequested)
        {
            if (await Task.Run(() => folders.Any(IsFull))) { Interrupt(L.T("The disk is almost full, so the recording was saved")); return; }
            await Task.Delay(Interval, _stop.Token);
        }
    }

    static bool IsFull(string folder)
    {
        // A network folder has no drive letter to ask.
        try { return FreeBytes(folder) < LeastFree; } catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return false; }
    }

    void Interrupt(string reason) { if (!_stop.IsCancellationRequested) _interrupt(reason); }

    public void Dispose()
    {
        PowerEvents.Suspending -= OnSuspending;
        _stop.Cancel();
    }
}
