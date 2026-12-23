using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using AwAUI.Graphics;
using AwAUI.Graphics.Interop;
using AwAUI.Rhi.D3D11;

namespace OpenMSnip.Desktop;

/// <summary>
/// The driver of the graphics card keeps the memory of pictures for the next ones, also after the renderer has let them go. For a
/// program that waits next to the clock that is a lot: 40 MB after some screenshots of a full screen. It gives it back when it is asked.
/// The renderer does not ask by itself: https://github.com/AwAUI/AwAUI/issues/192
/// </summary>
static partial class GraphicsMemory
{
    /// <summary>To be called on the thread of the windows, after the renderer has let its pictures go.</summary>
    public static unsafe void Trim(RenderBackend renderer)
    {
        // Without a graphics card, or after its driver was started again, windows are drawn by the processor.
        if (renderer is not D3D11RenderBackend || renderer.GetFeature<GpuInteropFeature>() is not { NativeDeviceHandle: not 0 and var device }) return;
        // SAFETY: the renderer keeps its device as long as it lives; the wrapper takes a reference of its own.
        ComInterfaceMarshaller<IDxgiDevice3>.ConvertToManaged((void*)device)?.Trim();
    }

    /// <summary>Only the last method is used. The others hold its place in the table and are never called.</summary>
    [GeneratedComInterface, Guid("6007896C-3244-4AFD-BF18-A6D3BEDA5023")]
    internal partial interface IDxgiDevice3
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void GetAdapter(); void CreateSurface(); void QueryResourceResidency(); void SetGpuThreadPriority(); void GetGpuThreadPriority();
        void SetMaximumFrameLatency(); void GetMaximumFrameLatency();
        void OfferResources(); void ReclaimResources(); void EnqueueSetEvent();
        [PreserveSig] void Trim();
    }
}
