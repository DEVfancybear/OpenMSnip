using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using OpenMSnip.Core;

namespace OpenMSnip.Native;

/// <summary>Plays 16-bit stereo sound at 48 kHz on the default device until it is disposed.</summary>
public sealed partial class AudioPlayback : IDisposable
{
    const uint AutoConvert = 0x80000000, DefaultQuality = 0x08000000;
    readonly Thread _thread;
    volatile bool _stop;

    /// <summary>Fills the buffer with the next samples, on a background thread.</summary>
    public delegate void Source(Span<short> stereo);

    public AudioPlayback(Source source)
    {
        // Opening the device can take a while, and the window has to stay usable.
        _thread = new Thread(() => Run(source)) { IsBackground = true, Name = "Sound of the preview" };
        _thread.Start();
    }

    void Run(Source source)
    {
        try
        {
            Marshal.ThrowExceptionForHR(CoCreateInstance(s_devices, 0, 23, typeof(AudioCapture.IMMDeviceEnumerator).GUID, out var devices));
            Marshal.ThrowExceptionForHR(devices.GetDefaultAudioEndpoint(0, 0, out var device));
            Marshal.ThrowExceptionForHR(device.Activate(typeof(AudioCapture.IAudioClient).GUID, 23, 0, out var client));
            var format = new AudioCapture.WaveFormat { Tag = 1, Channels = 2, Rate = AudioTrack.Rate, BytesPerSecond = AudioTrack.Rate * 4, BlockAlign = 4, Bits = 16 };
            Marshal.ThrowExceptionForHR(client.Initialize(0, AutoConvert | DefaultQuality, 1_000_000, 0, ref format, 0));
            Marshal.ThrowExceptionForHR(client.GetBufferSize(out uint size));
            var render = AudioCapture.Service<IAudioRenderClient>(client);
            bool started = false;
            while (!_stop)
            {
                Marshal.ThrowExceptionForHR(client.GetCurrentPadding(out uint waiting));
                if (size - waiting >= ClipSound.Chunk)
                {
                    Marshal.ThrowExceptionForHR(render.GetBuffer(ClipSound.Chunk, out nint data));
                    // SAFETY: GetBuffer gave room for this many stereo samples until ReleaseBuffer.
                    source(unsafe(new Span<short>((void*)data, ClipSound.Chunk * 2)));
                    Marshal.ThrowExceptionForHR(render.ReleaseBuffer(ClipSound.Chunk, 0));
                    continue;
                }
                if (!started) { Marshal.ThrowExceptionForHR(client.Start()); started = true; }
                Thread.Sleep(8);
            }
            client.Stop();
        }
        // Without a sound device the preview stays silent.
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { Log.Warn("audio", "The preview has no sound", e); }
    }

    public void Dispose() => _stop = true;

    static readonly Guid s_devices = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out AudioCapture.IMMDeviceEnumerator result);

    [GeneratedComInterface, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2")]
    internal partial interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out nint data);
        [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
    }
}
