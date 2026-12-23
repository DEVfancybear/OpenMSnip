using AwAUI.Graphics;
using OpenMSnip.Capture;
using OpenMSnip.Controls;
using OpenMSnip.LongShot;
using OpenMSnip.Native;
using OpenMSnip.Recording;

namespace OpenMSnip.Services;

/// <summary>
/// Gives the memory of finished work back to Windows. Reading, joining and writing pictures leaves arrays behind that are as large as
/// the screen. The collector looks for them only when the program needs new memory, which can take hours for a program that waits next to
/// the clock, and an ordinary collection keeps the emptied memory for later.
/// </summary>
public static class Housekeeping
{
    /// <summary>Milliseconds without other work before anything happens, and how much there has to be to gain.</summary>
    internal const int Rest = 1500;
    const long Enough = 16 << 20, TooMuch = 32 << 20;
    static readonly Timer s_timer = new(static _ => Tidy());
    static long s_released, s_level;

    /// <summary>
    /// Draws all windows. It keeps the pictures that it has drawn, in the memory of the graphics card and in that of the program, until a
    /// few hundred more frames were drawn. In a window that stands still or is closed that never happens.
    /// </summary>
    public static RenderBackend? Renderer { get; set; }

    /// <summary>What the desktop does after the renderer has let its pictures go.</summary>
    public static Action<RenderBackend>? TrimGraphics { get; set; }

    /// <summary>How often memory was given back.</summary>
    internal static int Rounds { get; private set; }

    /// <summary>To be called after everything that may have needed much memory. Costs nothing when it did not.</summary>
    public static void WorkEnded() => s_timer.Change(Rest, Timeout.Infinite);

    /// <summary>Pictures of this size are not used any more, but nobody can free them, because a frame with them may be on its way to the display.</summary>
    public static void Released(long bytes)
    {
        // Somebody pages through many pictures and leaves no time to rest.
        if (Interlocked.Add(ref s_released, bytes) >= TooMuch) { Interlocked.Exchange(ref s_released, Enough); Clean(thorough: false); }
        WorkEnded();
    }

    /// <summary>Whatever a window held can go.</summary>
    public static void WindowClosed() => Released(Enough);

    static void Tidy()
    {
        // The program stands still for some milliseconds, which would be a gap in a recording.
        if (CaptureSession.IsActive || LongShotSession.IsActive || RecordingSession.IsActive) { WorkEnded(); return; }
        long now = Win32.PrivateBytes();
        s_level = Math.Min(s_level, now);
        if (now - s_level + Interlocked.Read(ref s_released) < Enough) return;
        Interlocked.Exchange(ref s_released, 0);
        Clean(thorough: true);
    }

    static void Clean(bool thorough)
    {
        // Only the thread of the windows may touch the renderer.
        if (Renderer is not { } renderer) { Task.Run(Collect); return; }
        Ui.Post(() =>
        {
            try { renderer.TrimMemory(thorough); if (thorough) TrimGraphics?.Invoke(renderer); }
            finally { Task.Run(Collect); }
        });

        void Collect()
        {
            if (!thorough) { GC.Collect(); return; }
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            // Bitmaps have their pixels outside of the memory that is collected. Until its finalizer has run, an object can also hold
            // memory in its place, and what is free around it does not go back to Windows. So a second time.
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            s_level = Win32.PrivateBytes();
            Rounds++;
        }
    }
}
