using System.Drawing;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine.Gpu;

/// <summary>
/// The one Direct3D device the transitions share, and the shaders compiled for it.
/// Its immediate context is not thread-safe: draw only while holding <see cref="Gate"/>.
/// </summary>
internal sealed class GpuDevice
{
    private static readonly Lazy<GpuDevice?> Instance = new(Create, LazyThreadSafetyMode.ExecutionAndPublication);
    /// <summary>Null when there is no Direct3D 11 at all, not even the software one.</summary>
    public static GpuDevice? Shared => Instance.Value;
    public static bool Available => Shared != null;

    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    /// <summary>Windows' software renderer: it works everywhere, slowly.</summary>
    public bool Software { get; }
    public object Gate { get; } = new();

    internal ID3D11SamplerState Sampler { get; }
    internal ID3D11RasterizerState Raster { get; }
    internal ID3D11BlendState Mixing { get; }
    internal ID3D11Buffer Constants { get; }
    private readonly Dictionary<string, ID3D11PixelShader> _pixel = new();
    private readonly Dictionary<string, ID3D11VertexShader> _vertex = new();

    private static GpuDevice? Create()
    {
        if (Environment.GetEnvironmentVariable("BELIE_NO_GPU") == "1") return null;
        foreach (var type in new[] { DriverType.Hardware, DriverType.Warp })
            try { return new GpuDevice(type); }
            catch (Exception ex) { Logger.Warn($"Direct3D 11 ({type}) is not available for transitions: {ex.Message}"); }
        return null;
    }

    private GpuDevice(DriverType type)
    {
        // Feature level 11 is what the shaders are written for. BGRA is what DirectComposition shows.
        D3D11.D3D11CreateDevice(IntPtr.Zero, type, DeviceCreationFlags.BgraSupport, new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 },
            out var device, out var context).CheckError();
        Device = device!; Context = context!;
        Software = type == DriverType.Warp;
        Sampler = Device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
        Raster = Device.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid));
        var blend = new BlendDescription();
        blend.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = true,
            SourceBlend = Blend.SourceAlpha, DestinationBlend = Blend.InverseSourceAlpha, BlendOperation = BlendOperation.Add,
            SourceBlendAlpha = Blend.One, DestinationBlendAlpha = Blend.InverseSourceAlpha, BlendOperationAlpha = BlendOperation.Add,
            RenderTargetWriteMask = ColorWriteEnable.All
        };
        Mixing = Device.CreateBlendState(blend);
        Constants = Device.CreateBuffer(new BufferDescription((uint)Marshal.SizeOf<FrameConstants>(), BindFlags.ConstantBuffer, ResourceUsage.Default));
        Logger.Info($"Transitions draw with Direct3D 11 ({type}, feature level {Device.FeatureLevel}).");
    }

    /// <summary>
    /// Gets the shaders of these styles ready on a quiet thread, so that none of them waits on compiling when it first plays.
    /// </summary>
    public static void Warm(IEnumerable<WallpaperTransitionStyle> styles)
    {
        var wanted = styles.Distinct().ToArray();
        // Belie picks among all of them for these.
        if (wanted.Any(style => style is WallpaperTransitionStyle.Random or WallpaperTransitionStyle.Automatic)) wanted = GpuStyles.All.ToArray();
        wanted = wanted.Where(GpuStyles.Uses).ToArray();
        if (wanted.Length == 0) return;
        new Thread(() =>
        {
            try { if (Shared is { } gpu) foreach (var style in wanted) gpu.Prepare(style); }
            catch (Exception ex) { Logger.Warn("The transition shaders could not be made ready: " + ex.Message); }
        }) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "Transition shaders" }.Start();
    }

    /// <summary>Compiles what a style needs ahead of time, so that the first frame is not late.</summary>
    public void Prepare(WallpaperTransitionStyle style)
    {
        if (!GpuStyles.Uses(style)) return;
        var family = GpuStyles.Of(style);
        lock (Gate)
        {
            Vertex("Common.hlsl", "Full");
            Pixel("Common.hlsl", "KeepOld"); Pixel("Common.hlsl", "KeepNew"); Pixel("Common.hlsl", "Show");
            Pixel(GpuStyles.Source(family), GpuStyles.Shader(style));
            if (family == GpuStyles.Family.Sand) { Vertex("Sand.hlsl", "Grains"); Pixel("Sand.hlsl", "GrainColor"); }
        }
    }

    internal ID3D11PixelShader Pixel(string file, string entry)
    {
        var key = file + ":" + entry;
        if (!_pixel.TryGetValue(key, out var shader)) _pixel[key] = shader = Device.CreatePixelShader(Compile(file, entry, "ps_5_0"));
        return shader;
    }

    internal ID3D11VertexShader Vertex(string file, string entry)
    {
        var key = file + ":" + entry;
        if (!_vertex.TryGetValue(key, out var shader)) _vertex[key] = shader = Device.CreateVertexShader(Compile(file, entry, "vs_5_0"));
        return shader;
    }

    /// <summary>
    /// Compiled shaders are kept on disk, named by what they were compiled from, since compiling one takes a good part
    /// of a second and would hold up the transition that first needs it.
    /// </summary>
    private static byte[] Compile(string file, string entry, string profile)
    {
        var source = Read("Common.hlsl") + (file == "Common.hlsl" ? "" : "\n" + Read(file));
        var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{entry}|{profile}|{source}")))[..32];
        var kept = Path.Combine(AppPaths.CacheDir, "shaders", name + ".cso");
        try { if (File.Exists(kept)) return File.ReadAllBytes(kept); }
        catch (IOException) { }
        var bytes = CompileNow(source, file, entry, profile);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
            var part = kept + "." + Environment.ProcessId + ".part";
            File.WriteAllBytes(part, bytes);
            File.Move(part, kept, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Warn("A compiled transition shader could not be kept: " + ex.Message); }
        return bytes;
    }

    private static byte[] CompileNow(string source, string file, string entry, string profile)
    {
        var result = Compiler.Compile(source, null!, null!, entry, file, profile, ShaderFlags.OptimizationLevel3, out var code, out var errors);
        try
        {
            if (result.Failure || code == null)
                throw new InvalidOperationException($"The transition shader {file}:{entry} did not compile: " + (errors == null ? result.ToString() : Marshal.PtrToStringAnsi(errors.BufferPointer)));
            var bytes = new byte[code.BufferSize];
            Marshal.Copy(code.BufferPointer, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { code?.Dispose(); errors?.Dispose(); }
    }

    private static string Read(string file)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Belie.Shaders." + file)
            ?? throw new FileNotFoundException("The transition shader is missing.", file);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>A mask as a texture of one channel, 1 inside.</summary>
    internal unsafe (ID3D11Texture2D Texture, ID3D11ShaderResourceView View) Mask(bool[] mask, int width, int height)
    {
        var bytes = mask.Select(inside => inside ? (byte)255 : (byte)0).ToArray();
        var texture = Device.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm, (uint)width, (uint)height, 1, 1));
        fixed (byte* start = bytes) Context.UpdateSubresource(texture, 0, null, (IntPtr)start, (uint)width, 0);
        return (texture, Device.CreateShaderResourceView(texture));
    }

    /// <summary>A picture the shaders can read. The pixels are 32-bit rows; the fourth byte is ignored.</summary>
    internal (ID3D11Texture2D Texture, ID3D11ShaderResourceView View) Picture(IntPtr pixels, int stride, int width, int height)
    {
        var texture = Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1));
        Context.UpdateSubresource(texture, 0, null, pixels, (uint)stride, 0);
        return (texture, Device.CreateShaderResourceView(texture));
    }
}

/// <summary>Matches the Frame constant buffer in Common.hlsl.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FrameConstants
{
    public Vector2 Res;
    public float Progress;
    public float Alpha;
    public Vector4 Accent;
    public Vector4 Light;
    public Vector2 Grid;
    public int Style;
    public int PidBase;
    public float Seed;
    /// <summary>The middle of the subject as fractions of the picture, and 1 when there is a subject.</summary>
    public Vector3 Subject;
    /// <summary>The box round the subject as fractions: left, top, right, bottom.</summary>
    public Vector4 Bounds;

    public static Vector4 Color(Color color) => new(color.R / 255f, color.G / 255f, color.B / 255f, 1);
}
