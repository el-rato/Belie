using System.Drawing;
using System.Numerics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Color = System.Drawing.Color;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine.Gpu;

/// <summary>One transition between two pictures, drawn by the graphics card into any target of the same size.</summary>
internal sealed class GpuScene : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly WallpaperTransitionStyle _style;
    private readonly ID3D11Texture2D _old, _new;
    private readonly ID3D11ShaderResourceView _oldView, _newView;
    private readonly ID3D11Texture2D? _mask;
    private readonly ID3D11ShaderResourceView? _maskView;
    private FrameConstants _constants;

    public int Width { get; }
    public int Height { get; }

    /// <param name="old">32-bit rows of what the screen shows now.</param>
    /// <param name="seed">0 to 1; varies the effects that have chance in them.</param>
    /// <param name="field">Where the subject is, for the styles that trace it.</param>
    public GpuScene(GpuDevice gpu, WallpaperTransitionStyle style, int width, int height, IntPtr old, int oldStride, IntPtr next, int nextStride,
        Color accent, Color light, float seed, TransitionField? field = null)
        : this(gpu, style, width, height, () => gpu.Picture(old, oldStride, width, height), next, nextStride, accent, light, seed, field) { }

    /// <param name="old">A texture on the card of what the screen shows now; it is copied, so it may change afterwards.</param>
    public GpuScene(GpuDevice gpu, WallpaperTransitionStyle style, ID3D11Texture2D old, IntPtr next, int nextStride, Color accent, Color light, float seed,
        TransitionField? field = null)
        : this(gpu, style, (int)old.Description.Width, (int)old.Description.Height, () =>
        {
            var copy = gpu.Device.CreateTexture2D(old.Description with { BindFlags = BindFlags.ShaderResource, CPUAccessFlags = CpuAccessFlags.None, Usage = ResourceUsage.Default });
            gpu.Context.CopyResource(copy, old);
            return (copy, gpu.Device.CreateShaderResourceView(copy));
        }, next, nextStride, accent, light, seed, field) { }

    private GpuScene(GpuDevice gpu, WallpaperTransitionStyle style, int width, int height, Func<(ID3D11Texture2D, ID3D11ShaderResourceView)> old,
        IntPtr next, int nextStride, Color accent, Color light, float seed, TransitionField? field)
    {
        _gpu = gpu; _style = style; Width = width; Height = height;
        gpu.Hold();
        try
        {
            gpu.Prepare(style);
            lock (gpu.Gate)
            {
                (_old, _oldView) = old();
                (_new, _newView) = gpu.Picture(next, nextStride, width, height);
                if (field?.Mask is { } mask) (_mask, _maskView) = gpu.Mask(mask, field.Columns, field.Rows);
            }
        }
        catch { gpu.LetGo(); throw; }
        // Sand is drawn as one grain per few pixels; the software renderer gets fewer, larger grains.
        var across = Math.Max(16, Math.Min(gpu.Software ? 320 : 1280, width / 2));
        _constants = new FrameConstants
        {
            Res = new Vector2(width, height), Accent = FrameConstants.Color(accent), Light = FrameConstants.Color(light),
            Grid = new Vector2(across, Math.Max(9, (int)Math.Round(across * (double)height / width))), Style = GpuStyles.Sand(style), Seed = seed, Alpha = 1,
            Subject = field?.Mask is { } subject ? Middle(subject, field.Columns, field.Rows) : Vector3.Zero,
            Bounds = field?.Mask is { } boxed ? Box(boxed, field.Columns, field.Rows) : new Vector4(.1f, .1f, .9f, .9f)
        };
    }

    /// <summary>The box round a mask, as fractions.</summary>
    private static Vector4 Box(bool[] mask, int columns, int rows)
    {
        int left = columns, top = rows, right = -1, bottom = -1;
        for (var i = 0; i < mask.Length; i++)
            if (mask[i]) { int x = i % columns, y = i / columns; left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
        return right < 0 ? new Vector4(.1f, .1f, .9f, .9f) : new Vector4(left / (float)columns, top / (float)rows, (right + 1) / (float)columns, (bottom + 1) / (float)rows);
    }

    /// <summary>The middle of a mask, as fractions, with 1 to say there is one.</summary>
    private static Vector3 Middle(bool[] mask, int columns, int rows)
    {
        double x = 0, y = 0; var count = 0;
        for (var i = 0; i < mask.Length; i++) if (mask[i]) { x += i % columns + .5; y += i / columns + .5; count++; }
        return count == 0 ? Vector3.Zero : new Vector3((float)(x / count / columns), (float)(y / count / rows), 1);
    }

    public static GpuScene From(GpuDevice gpu, WallpaperTransitionStyle style, Bitmap old, Bitmap next, Color accent, Color light, float seed, TransitionField? field = null)
    {
        var area = new Rectangle(0, 0, next.Width, next.Height);
        var oldData = old.LockBits(area, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            var nextData = next.LockBits(area, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            try { return new GpuScene(gpu, style, next.Width, next.Height, oldData.Scan0, oldData.Stride, nextData.Scan0, nextData.Stride, accent, light, seed, field); }
            finally { next.UnlockBits(nextData); }
        }
        finally { old.UnlockBits(oldData); }
    }

    /// <summary>Draws the frame at <paramref name="progress"/>. Call while holding the device's gate.</summary>
    public void Render(ID3D11RenderTargetView target, float progress)
    {
        var context = _gpu.Context;
        _constants.Progress = Math.Clamp(progress, 0, 1);
        context.UpdateSubresource(_constants, _gpu.Constants);
        context.OMSetRenderTargets(target);
        context.RSSetViewport(0, 0, Width, Height);
        context.RSSetState(_gpu.Raster);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.VSSetConstantBuffer(0, _gpu.Constants);
        context.PSSetConstantBuffer(0, _gpu.Constants);
        context.PSSetSampler(0, _gpu.Sampler);
        context.PSSetShaderResources(0, new[] { _oldView, _newView, _maskView! });
        context.OMSetBlendState(null);
        context.VSSetShader(_gpu.Vertex("Common.hlsl", "Full"));
        var family = GpuStyles.Of(_style);
        var shader = progress <= 0 ? _gpu.Pixel("Common.hlsl", "KeepOld") : progress >= 1 ? _gpu.Pixel("Common.hlsl", "KeepNew")
            : _gpu.Pixel(GpuStyles.Source(family), GpuStyles.Shader(_style));
        context.PSSetShader(shader);
        context.Draw(3, 0);
        if (family != GpuStyles.Family.Sand || progress <= 0 || progress >= 1) return;

        // The grains fly over what stays in place.
        var count = (int)(_constants.Grid.X * _constants.Grid.Y);
        context.OMSetBlendState(_gpu.Mixing);
        context.VSSetShader(_gpu.Vertex("Sand.hlsl", "Grains"));
        context.PSSetShader(_gpu.Pixel("Sand.hlsl", "GrainColor"));
        context.Draw((uint)count * 6, 0);
        context.OMSetBlendState(null);
    }

    /// <summary>
    /// Copies <paramref name="frame"/> to <paramref name="target"/>, faded by <paramref name="alpha"/> and premultiplied, as a window with
    /// see-through parts needs it. Call while holding the device's gate.
    /// </summary>
    public static void Show(GpuDevice gpu, ID3D11ShaderResourceView frame, ID3D11RenderTargetView target, int width, int height, float alpha)
    {
        var context = gpu.Context;
        var constants = new FrameConstants { Res = new Vector2(width, height), Alpha = alpha };
        context.UpdateSubresource(constants, gpu.Constants);
        context.OMSetRenderTargets(target);
        context.RSSetViewport(0, 0, width, height);
        context.RSSetState(gpu.Raster);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.OMSetBlendState(null);
        context.PSSetConstantBuffer(0, gpu.Constants);
        context.PSSetSampler(0, gpu.Sampler);
        context.PSSetShaderResources(0, new[] { frame });
        context.VSSetShader(gpu.Vertex("Common.hlsl", "Full"));
        context.PSSetShader(gpu.Pixel("Common.hlsl", "Show"));
        context.Draw(3, 0);
        // The frame is drawn into next time, which it cannot be while it is also being read.
        context.PSSetShaderResources(0, new ID3D11ShaderResourceView[] { null!, null! });
    }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gpu.Gate) { _oldView.Dispose(); _old.Dispose(); _newView.Dispose(); _new.Dispose(); _maskView?.Dispose(); _mask?.Dispose(); }
        _gpu.LetGo();
    }
}

/// <summary>A target in memory whose frames are copied back into ordinary pixels, for the preview and for plain windows.</summary>
internal sealed unsafe class GpuCanvas : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly ID3D11Texture2D _target, _staging;
    private readonly ID3D11RenderTargetView _view;
    private readonly int _width, _height;

    public GpuCanvas(GpuDevice gpu, int width, int height)
    {
        _gpu = gpu; _width = width; _height = height;
        gpu.Hold();
        try
        {
            lock (gpu.Gate)
            {
                _target = gpu.Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget));
                _view = gpu.Device.CreateRenderTargetView(_target);
                _staging = gpu.Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1,
                    BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
            }
        }
        catch { gpu.LetGo(); throw; }
    }

    /// <summary>Draws a frame and copies it into <paramref name="pixels"/>: rows of 32 bits, without gaps.</summary>
    public void Draw(GpuScene scene, float progress, IntPtr pixels)
    {
        lock (_gpu.Gate)
        {
            scene.Render(_view, progress);
            _gpu.Context.CopyResource(_staging, _target);
            var mapped = _gpu.Context.Map(_staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                for (var y = 0; y < _height; y++)
                    Buffer.MemoryCopy((byte*)mapped.DataPointer + (long)y * mapped.RowPitch, (byte*)pixels + (long)y * _width * 4, _width * 4L, _width * 4L);
            }
            finally { _gpu.Context.Unmap(_staging, 0); }
        }
    }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gpu.Gate) { _view.Dispose(); _target.Dispose(); _staging.Dispose(); }
        _gpu.LetGo();
    }
}
