using System.Diagnostics;
using System.Runtime.InteropServices;
using AwAUI;

namespace OpenMSnip.Native;

/// <summary>What happened on a display since the last question.</summary>
public enum DisplayUpdate { Same, New, Lost }

/// <summary>
/// The pictures of a display as Windows hands them over on the graphics card (Desktop Duplication). GDI waits for the display
/// and gives half of its pictures at best; this gives all of them. It works through COM vtable slots, in the order of
/// dxgi1_2.h and d3d11.h.
/// </summary>
public sealed unsafe partial class DisplayFeed : IDisposable
{
    const int NoUpdate = unchecked((int)0x887A0027);
    const uint Bgra = 87, Staging = 3, CpuRead = 0x20000, SdkVersion = 7;
    static readonly Guid s_factory = new("770aae78-f26f-4dba-a829-253c83d1b387"), s_output1 = new("00cddea8-939b-4b83-a340-a685226666cc"),
        s_output6 = new("068346e8-aaec-4b84-add7-137f513f77a1"), s_texture = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    [LibraryImport("dxgi.dll")] private static partial int CreateDXGIFactory1(in Guid iid, out nint factory);
    [LibraryImport("d3d11.dll")] private static partial int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, nint levels, uint count, uint sdk, out nint device, nint level, out nint context);

    [StructLayout(LayoutKind.Sequential)] struct OutputDescription { public fixed char Name[32]; public RECT Bounds; public int Attached, Rotation; public nint Monitor; }
    [StructLayout(LayoutKind.Sequential)] struct OutputDescription1 { public OutputDescription Base; public uint Bits; public int ColorSpace; public fixed float Colors[8]; public fixed float Luminance[3]; }
    [StructLayout(LayoutKind.Sequential)] struct FrameInfo { public long Presented, MouseMoved; public uint Count; public int Coalesced, Protected; public POINT Mouse; public int MouseVisible; public uint MetadataSize, ShapeSize; }
    [StructLayout(LayoutKind.Sequential)] struct TextureDescription { public uint Width, Height, Mips, Slices, Format, Samples, Quality, Usage, Bind, Cpu, Misc; }
    [StructLayout(LayoutKind.Sequential)] struct Mapped { public byte* Data; public uint RowBytes, SliceBytes; }
    [StructLayout(LayoutKind.Sequential)] struct Box { public uint Left, Top, Front, Right, Bottom, Back; }

    nint _device, _context, _duplication, _staging;
    readonly int _width, _height;
    readonly Box _box;

    DisplayFeed(PixelRect region, RECT display)
    {
        (_width, _height) = (region.Width, region.Height);
        uint x = (uint)(region.X - display.Left), y = (uint)(region.Y - display.Top);
        _box = new Box { Left = x, Top = y, Front = 0, Right = x + (uint)region.Width, Bottom = y + (uint)region.Height, Back = 1 };
    }

    // SAFETY: the calls below take only objects that DXGI or Direct3D returned and that are not released yet. The number of the
    // slot decides about the signature, so each call has the one that the header gives for its slot.

    static void** V(nint p) => *(void***)p;
    static void Release(ref nint p) { if (p != 0) Marshal.Release(p); p = 0; }

    /// <summary>
    /// Null when the region is not on one display, or when the display does not offer its pictures: it is turned, shows high
    /// dynamic range, belongs to a remote session, or too many programs already read it.
    /// </summary>
    public static DisplayFeed? Open(PixelRect region)
    {
        if (CreateDXGIFactory1(s_factory, out nint factory) < 0) return null;
        try
        {
            for (uint a = 0; ; a++)
            {
                nint adapter = 0;
                if (((delegate* unmanaged<nint, uint, nint*, int>)V(factory)[12])(factory, a, &adapter) < 0) return null; // EnumAdapters1
                try
                {
                    for (uint o = 0; ; o++)
                    {
                        nint output = 0;
                        if (((delegate* unmanaged<nint, uint, nint*, int>)V(adapter)[7])(adapter, o, &output) < 0) break; // EnumOutputs
                        try
                        {
                            OutputDescription d;
                            if (((delegate* unmanaged<nint, OutputDescription*, int>)V(output)[7])(output, &d) < 0 || d.Attached == 0) continue; // GetDesc
                            if (region.X < d.Bounds.Left || region.Y < d.Bounds.Top || region.X + region.Width > d.Bounds.Right || region.Y + region.Height > d.Bounds.Bottom) continue;
                            if (d.Rotation > 1 || IsHighDynamicRange(output)) return null;
                            var feed = new DisplayFeed(region, d.Bounds);
                            if (feed.Start(adapter, output)) return feed;
                            feed.Dispose();
                            return null;
                        }
                        finally { Release(ref output); }
                    }
                }
                finally { Release(ref adapter); }
            }
        }
        finally { Release(ref factory); }
    }

    /// <summary>GDI converts the colors of such a display, which the duplicated picture leaves to its reader.</summary>
    static bool IsHighDynamicRange(nint output)
    {
        if (Marshal.QueryInterface(output, s_output6, out nint output6) < 0) return false;
        OutputDescription1 d;
        bool high = ((delegate* unmanaged<nint, OutputDescription1*, int>)V(output6)[27])(output6, &d) >= 0 && d.ColorSpace == 12; // GetDesc1, RGB_FULL_G2084_NONE_P2020
        Release(ref output6);
        return high;
    }

    bool Start(nint adapter, nint output)
    {
        // The device has to be on the graphics card that the display is connected to.
        if (D3D11CreateDevice(adapter, 0, 0, 0, 0, 0, SdkVersion, out _device, 0, out _context) < 0) return false;
        var description = new TextureDescription { Width = (uint)_width, Height = (uint)_height, Mips = 1, Slices = 1, Format = Bgra, Samples = 1, Usage = Staging, Cpu = CpuRead };
        fixed (nint* staging = &_staging)
            if (((delegate* unmanaged<nint, TextureDescription*, void*, nint*, int>)V(_device)[5])(_device, &description, null, staging) < 0) return false; // CreateTexture2D
        if (Marshal.QueryInterface(output, s_output1, out nint output1) < 0) return false;
        try { fixed (nint* duplication = &_duplication) return ((delegate* unmanaged<nint, nint, nint*, int>)V(output1)[22])(output1, _device, duplication) >= 0; } // DuplicateOutput
        finally { Release(ref output1); }
    }

    /// <summary>Takes the newest picture and waits a little for one when there is none yet. "Lost" means that the feed has to be opened again.</summary>
    public DisplayUpdate Next(int milliseconds)
    {
        long end = Stopwatch.GetTimestamp() + milliseconds * Stopwatch.Frequency / 1000;
        while (true)
        {
            uint wait = (uint)Math.Max(0, (end - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency);
            FrameInfo info;
            nint resource = 0;
            int result = ((delegate* unmanaged<nint, uint, FrameInfo*, nint*, int>)V(_duplication)[8])(_duplication, wait, &info, &resource); // AcquireNextFrame
            if (result == NoUpdate) return DisplayUpdate.Same;
            if (result < 0) return DisplayUpdate.Lost;
            // Without a time only the pointer moved.
            bool shown = info.Presented != 0, copied = false;
            if (shown && Marshal.QueryInterface(resource, s_texture, out nint texture) >= 0)
            {
                fixed (Box* box = &_box) ((delegate* unmanaged<nint, nint, uint, uint, uint, uint, nint, uint, Box*, void>)V(_context)[46])(_context, _staging, 0, 0, 0, 0, texture, 0, box); // CopySubresourceRegion
                copied = true;
                Release(ref texture);
            }
            Release(ref resource);
            if (((delegate* unmanaged<nint, int>)V(_duplication)[14])(_duplication) < 0 || shown && !copied) return DisplayUpdate.Lost; // ReleaseFrame
            if (shown) return DisplayUpdate.New;
            if (Stopwatch.GetTimestamp() >= end) return DisplayUpdate.Same;
        }
    }

    /// <summary>Copies the pixels of the last new picture and makes them opaque. False when the graphics card does not answer any more.</summary>
    public bool CopyTo(Span<uint> target)
    {
        Mapped m;
        if (((delegate* unmanaged<nint, nint, uint, int, uint, Mapped*, int>)V(_context)[14])(_context, _staging, 0, 1, 0, &m) < 0) return false; // Map for reading
        for (int y = 0; y < _height; y++) RegionFeed.Opaque(new ReadOnlySpan<uint>(m.Data + y * (long)m.RowBytes, _width), target.Slice(y * _width, _width));
        ((delegate* unmanaged<nint, nint, uint, void>)V(_context)[15])(_context, _staging, 0); // Unmap
        return true;
    }

    public void Dispose()
    {
        Release(ref _duplication);
        Release(ref _staging);
        Release(ref _context);
        Release(ref _device);
    }
}
