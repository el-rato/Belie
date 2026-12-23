using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;

namespace WallpaperProfiles.Engine;

/// <summary>
/// The live wallpaper window's picture: a flip-model swap chain that DirectComposition shows
/// above the window's own (unused) GDI content. Works the same in every desktop attach mode,
/// including the layered child of Progman on Windows 11 24H2, where plain GDI painting is slow.
/// Use from one thread at a time.
/// </summary>
internal sealed class LiveSwapChain : IDisposable
{
    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    private readonly IDXGISwapChain1 _chain;
    private readonly IDCompositionDevice _composition;
    private readonly IDCompositionTarget _target;
    private readonly IDCompositionVisual _visual;
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <param name="video">Make the device usable by Media Foundation's hardware decoder.</param>
    public LiveSwapChain(IntPtr hwnd, int width, int height, bool video)
    {
        Width = width;
        Height = height;
        // The default adapter is the one driving the desktop, so frames never cross between graphics chips.
        var flags = DeviceCreationFlags.BgraSupport | (video ? DeviceCreationFlags.VideoSupport : DeviceCreationFlags.None);
        D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, flags,
            new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 },
            out var device, out var context).CheckError();
        Device = device!;
        Context = context!;
        try
        {
            if (video)
            {
                // Media Foundation uses the device from its own threads.
                using var multithread = Device.QueryInterface<ID3D11Multithread>();
                multithread.SetMultithreadProtected(true);
            }
            using var dxgiDevice = Device.QueryInterface<IDXGIDevice>();
            using var adapter = dxgiDevice.GetAdapter();
            using var factory = adapter.GetParent<IDXGIFactory2>();
            _chain = factory.CreateSwapChainForComposition(Device, new SwapChainDescription1
            {
                Width = (uint)width, Height = (uint)height, Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                // The media engine writes frames into the back buffer as a render target.
                BufferUsage = Usage.RenderTargetOutput,
                BufferCount = 2, SwapEffect = SwapEffect.FlipSequential,
                AlphaMode = AlphaMode.Ignore, Scaling = Scaling.Stretch,
            });
            _composition = DComp.DCompositionCreateDevice<IDCompositionDevice>(dxgiDevice);
            // Topmost: above the window's GDI content, which is never painted.
            _composition.CreateTargetForHwnd(hwnd, true, out _target).CheckError();
            _composition.CreateVisual(out _visual).CheckError();
            _visual.SetContent(_chain);
            _target.SetRoot(_visual);
            _composition.Commit().CheckError();
            // Black until the first frame arrives, never whatever the buffer held.
            Clear();
            _ = Present();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>The current back buffer; dispose it before presenting.</summary>
    public ID3D11Texture2D BackBuffer() => _chain.GetBuffer<ID3D11Texture2D>(0);

    public void Clear()
    {
        using var back = BackBuffer();
        using var view = Device.CreateRenderTargetView(back);
        Context.ClearRenderTargetView(view, new Vortice.Mathematics.Color4(0, 0, 0, 1));
    }

    /// <summary>Copies a window-sized 32-bit BGRA picture from memory into the back buffer.</summary>
    public void Upload(IntPtr pixels, int stride)
    {
        using var back = BackBuffer();
        Context.UpdateSubresource(back, 0, null, pixels, (uint)stride, 0);
    }

    public SharpGen.Runtime.Result Present() => _chain.Present(0, PresentFlags.None);

    /// <summary>Follows the window to a new size. The back buffer's content is lost.</summary>
    public void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0 || width == Width && height == Height) return;
        Context.ClearState();
        Context.Flush();
        _chain.ResizeBuffers(2, (uint)width, (uint)height, Format.B8G8R8A8_UNorm, SwapChainFlags.None).CheckError();
        Width = width;
        Height = height;
    }

    public void Dispose()
    {
        _visual?.Dispose();
        _target?.Dispose();
        _composition?.Dispose();
        _chain?.Dispose();
        try { Context?.ClearState(); Context?.Flush(); } catch { }
        Context?.Dispose();
        Device?.Dispose();
    }
}
