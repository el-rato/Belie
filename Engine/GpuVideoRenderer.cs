using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.MediaFoundation;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine;

/// <summary>
/// Plays a live wallpaper video entirely on the GPU. Media Foundation's media engine decodes
/// with the graphics hardware and copies each new frame, already scaled to the fit mode, into
/// the back buffer of a swap chain that DirectComposition shows in the wallpaper window. No
/// frame ever comes back to the CPU, and a frame is presented only when the video has a new
/// one, so a 60 fps clip costs 60 presents a second whatever the screen's refresh rate.
/// All public members are safe to call from any thread.
/// </summary>
internal sealed class GpuVideoRenderer : IDisposable
{
    private static readonly Lazy<bool> MediaFoundationStarted = new(() =>
    {
        try { MediaFactory.MFStartup(true).CheckError(); return true; }
        catch (Exception ex) { Logger.Warn("Media Foundation could not start: " + ex.Message); return false; }
    });

    private readonly IntPtr _hwnd;
    private readonly string _path;
    private readonly FitMode _fit;
    private readonly bool _muted;
    private readonly Action<string, bool> _onFailed;
    private readonly ManualResetEventSlim _awake = new(true);
    private volatile bool _started;
    private readonly Thread _thread;
    private volatile bool _stopping;
    private volatile bool _paused;
    private long _pendingSize; // width << 32 | height, 0 when there is no change waiting

    // ===== touched only on the render thread =====
    private LiveSwapChain? _chain;
    private IMFDXGIDeviceManager? _manager;
    private IMFMediaEngine? _engine;
    private int _width;
    private int _height;
    private volatile int _videoWidth;
    private volatile int _videoHeight;
    private bool _redraw;
    private long _lastTimestamp = long.MinValue;
    private volatile bool _engineReady;

    /// <summary>Frames presented since the video started; for diagnostics.</summary>
    public long FramesPresented;

    private GpuVideoRenderer(IntPtr hwnd, int width, int height, string path, FitMode fit, bool muted, Action<string, bool> onFailed)
    {
        _hwnd = hwnd; _width = width; _height = height; _path = path; _fit = fit; _muted = muted; _onFailed = onFailed;
        _thread = new Thread(Run) { IsBackground = true, Name = "Live wallpaper (GPU)", Priority = ThreadPriority.AboveNormal };
    }

    /// <summary>
    /// Starts playing <paramref name="path"/> into <paramref name="hwnd"/> on its own thread and
    /// returns at once: setting up the composition target needs the window's thread free to
    /// answer messages, so the caller must not wait for it. Returns null when the GPU path is
    /// turned off. <paramref name="onFailed"/> runs on the render thread with the reason and
    /// whether the first frame had been shown; before that the caller can still fall back to
    /// its CPU renderer.
    /// </summary>
    public static GpuVideoRenderer? Start(IntPtr hwnd, int width, int height, string path, FitMode fit, bool muted, Action<string, bool> onFailed)
    {
        if (Environment.GetEnvironmentVariable("BELIE_LIVE_RENDERER") == "cpu" || Environment.GetEnvironmentVariable("BELIE_NO_GPU") == "1") return null;
        if (width <= 0 || height <= 0) return null;
        var renderer = new GpuVideoRenderer(hwnd, width, height, path, fit, muted, onFailed);
        renderer._thread.Start();
        return renderer;
    }

    /// <summary>Stops decoding and presenting while nobody can see the wallpaper.</summary>
    public void Pause()
    {
        if (_paused) return;
        _paused = true;
        _awake.Reset();
    }

    public void Resume()
    {
        if (!_paused) return;
        _paused = false;
        _awake.Set();
    }

    /// <summary>The window changed size (a display change): the swap chain follows on the next frame.</summary>
    public void Resize(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        Interlocked.Exchange(ref _pendingSize, ((long)width << 32) | (uint)height);
    }

    private void Run()
    {
        try
        {
            if (!MediaFoundationStarted.Value) throw new InvalidOperationException("Media Foundation is not available");
            _chain = new LiveSwapChain(_hwnd, _width, _height, video: true);
            CreateEngine();
        }
        catch (Exception ex)
        {
            Release();
            if (!_stopping) Fail("The GPU live wallpaper could not start: " + ex.Message);
            return;
        }

        var playing = true;
        try
        {
            while (!_stopping)
            {
                if (_paused)
                {
                    if (playing) { _engine!.Pause(); playing = false; }
                    _awake.Wait();
                    continue;
                }
                if (!playing) { _engine!.Play(); playing = true; _redraw = true; }

                ApplyPendingResize();
                // One wake-up per screen refresh, in step with the compositor; cheap, and a new
                // video frame is shown at the very next refresh after it is due.
                _ = NativeMethods.DwmFlush();
                if (_stopping) break;
                // S_OK with a new time stamp means a new frame; anything else, nothing to show yet.
                var tick = _engine!.OnVideoStreamTick_(out var timestamp);
                var fresh = tick.Code == 0 && timestamp != _lastTimestamp;
                if (fresh || _redraw)
                {
                    _redraw = false;
                    _lastTimestamp = timestamp;
                    if (!DrawFrame()) continue;
                    var result = _chain!.Present();
                    if (result.Failure)
                    {
                        Fail($"Presenting the live wallpaper failed (0x{result.Code:X8}).");
                        return;
                    }
                    if (Interlocked.Increment(ref FramesPresented) == 1)
                    {
                        _started = true;
                        Logger.Info("GPU live wallpaper is playing.");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            if (!_stopping) Fail("The GPU live wallpaper stopped: " + ex.Message);
        }
        finally
        {
            Release();
        }
    }

    private void CreateEngine()
    {
        _manager = MediaFactory.MFCreateDXGIDeviceManager();
        _manager.ResetDevice(_chain!.Device).CheckError();
        using var attributes = MediaFactory.MFCreateAttributes(2);
        attributes.Set(MediaEngineAttributeKeys.DxgiManager.Guid, _manager).CheckError();
        attributes.Set(MediaEngineAttributeKeys.VideoOutputFormat.Guid, (uint)Format.B8G8R8A8_UNorm).CheckError();
        using var factory = new IMFMediaEngineClassFactory();
        var opened = new ManualResetEventSlim(false);
        string? error = null;
        _engine = factory.CreateInstance(MediaEngineCreateFlags.None, attributes, (ev, param1, param2) =>
        {
            switch (ev)
            {
                case MediaEngineEvent.LoadedMetadata:
                    var size = _engine?.NativeVideoSize ?? default;
                    _videoWidth = size.Width; _videoHeight = size.Height;
                    opened.Set();
                    break;
                case MediaEngineEvent.Error:
                    error = $"{(MediaEngineErr)(int)param1} (0x{param2:X8})";
                    opened.Set();
                    if (_engineReady && !_stopping) Fail("The live wallpaper video failed: " + error);
                    break;
            }
        });
        _engine.Muted = _muted;
        _engine.Volume = _muted ? 0 : 1;
        _engine.Loop = true;
        _engine.AutoPlay = true;
        _engine.SetSource(_path).CheckError();
        if (!opened.Wait(TimeSpan.FromSeconds(8))) throw new TimeoutException("the video did not open in time");
        if (error != null) throw new InvalidOperationException("the video could not be decoded: " + error);
        if (_videoWidth <= 0 || _videoHeight <= 0) throw new InvalidOperationException("the file has no video stream");
        _engineReady = true;
        Logger.Info($"GPU live wallpaper: {_videoWidth}x{_videoHeight} video into a {_width}x{_height} swap chain ({_fit}{(_muted ? ", muted" : "")}).");
    }

    private void ApplyPendingResize()
    {
        var pending = Interlocked.Exchange(ref _pendingSize, 0);
        if (pending == 0) return;
        var width = (int)(pending >> 32);
        var height = (int)(pending & 0xFFFFFFFF);
        if (width == _width && height == _height) return;
        _chain!.Resize(width, height);
        _width = width; _height = height;
        _redraw = true;
        Logger.Info($"GPU live wallpaper resized to {width}x{height}.");
    }

    private bool DrawFrame()
    {
        var (source, target) = LiveFit.Place(_fit, _videoWidth, _videoHeight, _width, _height);
        using var back = _chain!.BackBuffer();
        // Bars around a fitted video are painted by the transfer itself, in the border colour.
        _engine!.TransferVideoFrame(back, source, target, new Vortice.Mathematics.ColorBgra(0, 0, 0, 255));
        return true;
    }

    private void Fail(string message)
    {
        Logger.Error(message);
        _stopping = true;
        try { _onFailed(message, _started); } catch { }
    }

    private void Release()
    {
        try { _engine?.Shutdown(); } catch { }
        _engine?.Dispose(); _engine = null;
        _manager?.Dispose(); _manager = null;
        _chain?.Dispose(); _chain = null;
    }

    public void Dispose()
    {
        _stopping = true;
        _awake.Set();
        if (_thread.IsAlive && Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(3));
    }
}

/// <summary>Where a video goes in the wallpaper window for each fit mode.</summary>
internal static class LiveFit
{
    /// <summary>
    /// The part of the video to show (0–1 on each axis) and the rectangle it fills in the window.
    /// </summary>
    public static (VideoNormalizedRect Source, Vortice.RawRect Target) Place(FitMode fit, int videoWidth, int videoHeight, int width, int height)
    {
        var whole = Rect(0, 0, 1, 1);
        var all = new Vortice.RawRect(0, 0, width, height);
        if (videoWidth <= 0 || videoHeight <= 0 || width <= 0 || height <= 0) return (whole, all);
        switch (fit)
        {
            case FitMode.Stretch:
                return (whole, all);
            case FitMode.Fit:
            {
                var scale = Math.Min((double)width / videoWidth, (double)height / videoHeight);
                var w = (int)Math.Round(videoWidth * scale);
                var h = (int)Math.Round(videoHeight * scale);
                var x = (width - w) / 2;
                var y = (height - h) / 2;
                return (whole, new Vortice.RawRect(x, y, x + w, y + h));
            }
            default:
            {
                // Fill, and every mode a video cannot honour literally: cover the window, cropping
                // the middle of the video to the window's shape instead of scaling past it.
                var windowAspect = (double)width / height;
                var videoAspect = (double)videoWidth / videoHeight;
                if (Math.Abs(windowAspect - videoAspect) < 1e-6) return (whole, all);
                if (videoAspect > windowAspect)
                {
                    var keep = windowAspect / videoAspect;
                    var left = (1 - keep) / 2;
                    return (Rect((float)left, 0, (float)(left + keep), 1), all);
                }
                else
                {
                    var keep = videoAspect / windowAspect;
                    var top = (1 - keep) / 2;
                    return (Rect(0, (float)top, 1, (float)(top + keep)), all);
                }
            }
        }
    }

    private static VideoNormalizedRect Rect(float left, float top, float right, float bottom)
        => new() { Left = left, Top = top, Right = right, Bottom = bottom };
}
