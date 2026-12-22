using System.Runtime.InteropServices;
using OpenMSnip.Core;

namespace OpenMSnip.Native;

/// <summary>Records what the computer plays, or the default microphone, through WASAPI in shared mode.</summary>
public sealed unsafe class AudioCapture : IDisposable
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
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        Marshal.ThrowExceptionForHR(devices.GetDefaultAudioEndpoint(microphone ? 1 : 0, 0, out var device));
        var id = typeof(IAudioClient).GUID;
        Marshal.ThrowExceptionForHR(device.Activate(ref id, 23, 0, out var client));
        _client = (IAudioClient)client;
        var format = new WaveFormat { Tag = 3, Channels = 2, Rate = AudioTrack.Rate, BytesPerSecond = AudioTrack.Rate * 8, BlockAlign = 8, Bits = 32 };
        Marshal.ThrowExceptionForHR(_client.Initialize(0, AutoConvert | DefaultQuality | (microphone ? 0 : Loopback), 2_000_000, 0, ref format, 0));
        id = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(_client.GetService(ref id, out var capture));
        _capture = (IAudioCaptureClient)capture;
        Marshal.ThrowExceptionForHR(_client.Start());
        _thread = new Thread(() => Loop(handler)) { IsBackground = true, Name = microphone ? "Microphone" : "System audio" };
        _thread.Start();
    }

    void Loop(PacketHandler handler)
    {
        try
        {
            while (!_stop)
            {
                while (_capture.GetNextPacketSize(out uint size) == 0 && size > 0)
                {
                    if (_capture.GetBuffer(out nint data, out uint frames, out uint flags, out _, out _) != 0) break;
                    int count = (int)frames * 2;
                    if ((flags & 2) != 0) handler(new float[count]); else handler(new ReadOnlySpan<float>((void*)data, count));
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
    struct WaveFormat { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort BlockAlign, Bits, Extra; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out nint devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { [PreserveSig] int Activate(ref Guid id, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result); }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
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
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out ulong position, out ulong counter);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
