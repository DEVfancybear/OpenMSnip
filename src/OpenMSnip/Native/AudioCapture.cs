using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using OpenMSnip.Core;

namespace OpenMSnip.Native;

/// <summary>Records what the computer plays, or the default microphone, through WASAPI in shared mode.</summary>
public sealed partial class AudioCapture : IDisposable
{
    const uint Loopback = 0x20000, AutoConvert = 0x80000000, DefaultQuality = 0x08000000;
    readonly IAudioClient _client;
    readonly IAudioCaptureClient _capture;
    readonly Thread _thread;
    volatile bool _stop;

    /// <summary>The handler gets interleaved stereo samples at 48 kHz on a background thread.</summary>
    public delegate void PacketHandler(ReadOnlySpan<float> samples);

    public AudioCapture(bool microphone, PacketHandler handler)
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(s_devices, 0, 23, typeof(IMMDeviceEnumerator).GUID, out var devices));
        Marshal.ThrowExceptionForHR(devices.GetDefaultAudioEndpoint(microphone ? 1 : 0, 0, out var device));
        Marshal.ThrowExceptionForHR(device.Activate(typeof(IAudioClient).GUID, 23, 0, out var client));
        _client = client;
        var format = new WaveFormat { Tag = 3, Channels = 2, Rate = AudioTrack.Rate, BytesPerSecond = AudioTrack.Rate * 8, BlockAlign = 8, Bits = 32 };
        Marshal.ThrowExceptionForHR(_client.Initialize(0, AutoConvert | DefaultQuality | (microphone ? 0 : Loopback), 2_000_000, 0, ref format, 0));
        _capture = Service<IAudioCaptureClient>(_client);
        Marshal.ThrowExceptionForHR(_client.Start());
        _thread = new Thread(() => Loop(handler)) { IsBackground = true, Name = microphone ? "Microphone" : "System audio" };
        _thread.Start();
    }

    /// <summary>The recording or the playing side of an opened device.</summary>
    internal static T Service<T>(IAudioClient client) where T : class
    {
        Marshal.ThrowExceptionForHR(client.GetService(typeof(T).GUID, out nint service));
        // SAFETY: GetService succeeded, so this is an interface pointer that we own until Release; the wrapper takes its own reference.
        try { return unsafe(ComInterfaceMarshaller<T>.ConvertToManaged((void*)service)!); }
        finally { Marshal.Release(service); }
    }

    void Loop(PacketHandler handler)
    {
        float[] silence = [];
        try
        {
            while (!_stop)
            {
                while (_capture.GetNextPacketSize(out uint size) == 0 && size > 0)
                {
                    if (_capture.GetBuffer(out nint data, out uint frames, out uint flags, out _, out _) != 0) break;
                    int count = (int)frames * 2;
                    if ((flags & 2) != 0)
                    {
                        if (silence.Length < count) silence = new float[count];
                        handler(silence.AsSpan(0, count));
                    }
                    // SAFETY: the packet has this many stereo samples of the format above and stays valid until ReleaseBuffer.
                    else handler(unsafe(new ReadOnlySpan<float>((void*)data, count)));
                    _capture.ReleaseBuffer(frames);
                }
                Thread.Sleep(10);
            }
        }
        catch (Exception e) { Log.Error("audio", "Recording sound stopped", e); }
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(500);
        _client.Stop();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct WaveFormat { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort BlockAlign, Bits, Extra; }

    static readonly Guid s_devices = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out IMMDeviceEnumerator result);

    [GeneratedComInterface, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    internal partial interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [GeneratedComInterface, Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    internal partial interface IMMDevice { [PreserveSig] int Activate(in Guid id, int context, nint parameters, out IAudioClient result); }

    [GeneratedComInterface, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
    internal partial interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, ref WaveFormat format, nint session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int mode, ref WaveFormat format, out nint closest);
        [PreserveSig] int GetMixFormat(out nint format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(nint handle);
        [PreserveSig] int GetService(in Guid id, out nint service);
    }

    [GeneratedComInterface, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
    internal partial interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong position, out ulong counter);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
