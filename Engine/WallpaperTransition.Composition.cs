using System.Drawing;
using System.Drawing.Imaging;
using Vortice.Direct3D11;
using Vortice.DirectComposition;
using Vortice.DXGI;
using WallpaperProfiles.Engine.Gpu;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using WallpaperProfiles.UI;

namespace WallpaperProfiles.Engine;

internal sealed partial class WallpaperTransition
{
    /// <summary>What shows a transition on one screen.</summary>
    private interface ISurface : IDisposable
    {
        Rectangle Bounds { get; }
        /// <summary>Whether the graphics card puts its frames straight on screen.</summary>
        bool Composed { get; }
        /// <summary>Above every window, rather than just above the desktop.</summary>
        bool OnTop { get; }
        void SetAlpha(byte alpha);
        void Begin(Scene scene);
        void Detach();
        void Draw(float progress);
    }

    /// <summary>Transitions drawn by the graphics card get a window whose frames never leave the card.</summary>
    private static bool WantsComposition(Scene scene) => GpuStyles.Uses(scene.Options.Style) && GpuDevice.Available;

    private const int WS_EX_TOPMOST = 0x00000008;
    private const uint SWP_NOZORDER = 0x0004;

    /// <summary>The window a transition window goes after: the topmost ones, or the one just above the desktop.</summary>
    private static IntPtr Under(bool onTop)
    {
        if (onTop) return NativeMethods.HwndTopmost;
        var desktop = DesktopWidgetWindow.FindDesktop();
        return desktop == IntPtr.Zero ? IntPtr.Zero : NativeMethods.GetWindow(desktop, 3);
    }

    /// <summary>Puts a transition window in its place in the stack of windows.</summary>
    private static void Stack(IntPtr window, Rectangle bounds, bool onTop, bool show)
    {
        // Once in place just above the desktop, the window to go after is this one itself: Windows then reports success but
        // neither moves nor shows it, so it keeps its place and is only shown.
        var after = Under(onTop);
        var flags = NativeMethods.SWP_NOACTIVATE | (show ? NativeMethods.SWP_SHOWWINDOW : 0) | (after == window ? SWP_NOZORDER : 0);
        // A window covering the whole screen makes Windows treat it as a fullscreen app.
        if (!NativeMethods.SetWindowPos(window, after, bounds.X, bounds.Y, bounds.Width, bounds.Height - 1, flags))
            Logger.Warn($"The transition window could not be put {(onTop ? "above the windows" : "above the desktop")}: error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}.");
    }

    /// <summary>For tests: whether the graphics card's window is on screen once open, just above the desktop.</summary>
    internal static bool ComposedShowsAboveTheDesktop()
    {
        using var picture = new Bitmap(64, 64, PixelFormat.Format32bppRgb);
        using var surface = new ComposedSurface(new Rectangle(0, 0, 64, 64), picture, GpuDevice.Shared!, onTop: false);
        return NativeMethods.IsWindowVisible(surface.Handle);
    }

    private static ISurface Open(Scene scene, bool onTop)
    {
        if (WantsComposition(scene))
            try { return new ComposedSurface(scene.Bounds, scene.Old, GpuDevice.Shared!, onTop); }
            // The plain window can still show it: the frames are copied back from the card.
            catch (Exception ex) { Logger.Warn("DirectComposition is not available for the transition: " + ex.Message); }
        return new Surface(scene.Bounds, scene.Old, onTop);
    }

    /// <summary>A window above the desktop whose content is a swap chain that DirectComposition shows.</summary>
    private sealed class ComposedSurface : System.Windows.Forms.NativeWindow, ISurface
    {
        private const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
        private readonly GpuDevice _gpu;
        private readonly IDXGISwapChain1 _chain;
        private readonly ID3D11RenderTargetView _back;
        private readonly IDCompositionDevice _composition;
        private readonly IDCompositionTarget _target;
        private readonly IDCompositionVisual _visual;
        // The frame as it was last drawn, before fading: the next transition carries on from it.
        private readonly ID3D11Texture2D _frame;
        private readonly ID3D11RenderTargetView _frameTarget;
        private readonly ID3D11ShaderResourceView _frameView;
        private GpuScene? _scene;
        private float _alpha;
        private bool _disposed;

        public Rectangle Bounds { get; }
        public bool Composed => true;
        public bool OnTop { get; }

        public ComposedSurface(Rectangle bounds, Bitmap picture, GpuDevice gpu, bool onTop)
        {
            OnTop = onTop;
            Bounds = bounds;
            _gpu = gpu;
            CreateHandle(new System.Windows.Forms.CreateParams
            {
                Caption = WindowTitle, Style = NativeMethods.WS_POPUP,
                // Layered and transparent so that clicks go through to the desktop, as with the plain window.
                ExStyle = NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED | WS_EX_NOREDIRECTIONBITMAP | (onTop ? WS_EX_TOPMOST : 0),
                X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height
            });
            // Into its place at once, before the slower setup below: unless it is meant to be, it must never be seen above other windows.
            Stack(Handle, bounds, onTop, show: false);
            try { gpu.Hold(); }
            catch { DestroyHandle(); throw; }
            try
            {
                NativeMethods.SetLayeredWindowAttributes(Handle, 0, 255, NativeMethods.LWA_ALPHA);
                var off = 1;
                NativeMethods.DwmSetWindowAttribute(Handle, 3, ref off, sizeof(int)); // Windows' own fade.
                lock (gpu.Gate)
                {
                    using var device = gpu.Device.QueryInterface<IDXGIDevice>();
                    using var adapter = device.GetAdapter();
                    using var factory = adapter.GetParent<IDXGIFactory2>();
                    _chain = factory.CreateSwapChainForComposition(gpu.Device, new SwapChainDescription1
                    {
                        Width = (uint)bounds.Width, Height = (uint)bounds.Height, Format = Format.B8G8R8A8_UNorm,
                        SampleDescription = new SampleDescription(1, 0), BufferUsage = Usage.RenderTargetOutput, BufferCount = 2,
                        SwapEffect = SwapEffect.FlipSequential, AlphaMode = AlphaMode.Premultiplied, Scaling = Scaling.Stretch
                    });
                    using (var buffer = _chain.GetBuffer<ID3D11Texture2D>(0)) _back = gpu.Device.CreateRenderTargetView(buffer);
                    _frame = gpu.Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)bounds.Width, (uint)bounds.Height, 1, 1,
                        BindFlags.RenderTarget | BindFlags.ShaderResource));
                    _frameTarget = gpu.Device.CreateRenderTargetView(_frame);
                    _frameView = gpu.Device.CreateShaderResourceView(_frame);
                    var data = picture.LockBits(new Rectangle(Point.Empty, bounds.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    try { gpu.Context.UpdateSubresource(_frame, 0, null, data.Scan0, (uint)data.Stride, 0); }
                    finally { picture.UnlockBits(data); }

                    _composition = DComp.DCompositionCreateDevice<IDCompositionDevice>(device);
                    _composition.CreateTargetForHwnd(Handle, true, out _target).CheckError();
                    _composition.CreateVisual(out _visual).CheckError();
                    _visual.SetContent(_chain);
                    _target.SetRoot(_visual);
                    _composition.Commit().CheckError();
                }
                Present();
                Stack(Handle, bounds, onTop, show: true);
            }
            catch { Dispose(); throw; }
        }

        public void SetAlpha(byte alpha)
        {
            var next = alpha / 255f;
            if (next == _alpha) return;
            _alpha = next;
            Present();
        }

        public void Begin(Scene scene)
        {
            Detach();
            var data = scene.New.LockBits(new Rectangle(Point.Empty, Bounds.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try
            {
                // It carries on from whatever it shows now.
                lock (_gpu.Gate) _scene = new GpuScene(_gpu, scene.Options.Style, _frame, data.Scan0, data.Stride, scene.Glow, scene.Line, Random.Shared.NextSingle(), scene.Field);
            }
            finally { scene.New.UnlockBits(data); }
        }

        public void Detach() { _scene?.Dispose(); _scene = null; }

        public void Draw(float progress)
        {
            if (_scene == null) return;
            lock (_gpu.Gate) _scene.Render(_frameTarget, progress);
            Present();
        }

        private void Present()
        {
            if (_disposed || _back == null) return;
            lock (_gpu.Gate)
            {
                GpuScene.Show(_gpu, _frameView, _back, Bounds.Width, Bounds.Height, _alpha);
                _chain.Present(0, PresentFlags.None);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Detach();
            lock (_gpu.Gate)
            {
                _visual?.Dispose(); _target?.Dispose(); _composition?.Dispose();
                _back?.Dispose(); _chain?.Dispose();
                _frameView?.Dispose(); _frameTarget?.Dispose(); _frame?.Dispose();
                _gpu.Context.ClearState();
            }
            _gpu.LetGo();
            DestroyHandle();
        }
    }
}
