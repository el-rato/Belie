using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine.Gpu;

/// <summary>The transitions drawn by the graphics card, and what each one needs.</summary>
internal static class GpuStyles
{
    public enum Family { Warp, BreakUp, Sand, Studio, Layers }

    /// <param name="Traces">Starts from the subject of the new picture, which it is given as a mask.</param>
    private sealed record Entry(Family Family, string Shader, int Sand = -1, double Seconds = 0, bool Traces = false);

    private static readonly Dictionary<WallpaperTransitionStyle, Entry> Entries = new()
    {
        [WallpaperTransitionStyle.Crosswarp] = new(Family.Warp, "Crosswarp"),
        [WallpaperTransitionStyle.Morph] = new(Family.Warp, "Morph"),
        [WallpaperTransitionStyle.ZoomBlur] = new(Family.Warp, "ZoomBlur"),
        [WallpaperTransitionStyle.HeatMelt] = new(Family.Warp, "HeatMelt"),
        [WallpaperTransitionStyle.Smoke] = new(Family.Warp, "Smoke"),
        [WallpaperTransitionStyle.SoftWarp] = new(Family.Warp, "SoftWarp"),
        [WallpaperTransitionStyle.Plasma] = new(Family.Warp, "Plasma"),
        [WallpaperTransitionStyle.Ripple] = new(Family.Warp, "Ripple"),
        [WallpaperTransitionStyle.Push] = new(Family.Warp, "Push"),
        [WallpaperTransitionStyle.Glitch] = new(Family.BreakUp, "Glitch"),
        [WallpaperTransitionStyle.ChromaticBloom] = new(Family.BreakUp, "ChromaticBloom"),
        [WallpaperTransitionStyle.MosaicTumble] = new(Family.BreakUp, "MosaicTumble"),
        [WallpaperTransitionStyle.FlyingShards] = new(Family.BreakUp, "FlyingShards"),
        [WallpaperTransitionStyle.PixelWave] = new(Family.BreakUp, "PixelWave"),
        // Staged scenes are timed for a few seconds; shorter, they turn into a blur.
        [WallpaperTransitionStyle.PhotoCutout] = new(Family.Studio, "PhotoCutout", Seconds: 3.2),
        [WallpaperTransitionStyle.CropRelay] = new(Family.Studio, "CropRelay", Seconds: 3.4),
        [WallpaperTransitionStyle.PaperHeart] = new(Family.Studio, "PaperHeart", Seconds: 3.6),
        [WallpaperTransitionStyle.SpinningSlats] = new(Family.Studio, "SpinningSlats", Seconds: 3),
        [WallpaperTransitionStyle.SunlitArcade] = new(Family.Studio, "SunlitArcade", Seconds: 3),
        // Each layer needs a moment to be seen before the next covers it.
        [WallpaperTransitionStyle.Layers] = new(Family.Layers, "Layers", Seconds: 2.8),
        // The rest of skwd-wall's previews, each several effects in a row.
        // Sand needs time for the grains' flight to be seen.
        [WallpaperTransitionStyle.SandDrift] = new(Family.Sand, "SandBase", 20, 3.6),
        [WallpaperTransitionStyle.InkAndTilt] = new(Family.Layers, "InkAndTilt", Seconds: 3.2, Traces: true),
        [WallpaperTransitionStyle.GrainSweep] = new(Family.Layers, "GrainSweep", Seconds: 2.8),
        [WallpaperTransitionStyle.Blueprint] = new(Family.Layers, "Blueprint", Seconds: 3, Traces: true),
    };

    public static IEnumerable<WallpaperTransitionStyle> All => Entries.Keys;
    public static bool Uses(WallpaperTransitionStyle style) => Entries.ContainsKey(style);
    /// <summary>Whether a style starts from the subject of the new picture.</summary>
    public static bool Traces(WallpaperTransitionStyle style) => Entries.TryGetValue(style, out var entry) && entry.Traces;
    public static Family Of(WallpaperTransitionStyle style) => Entries[style].Family;
    public static string Shader(WallpaperTransitionStyle style) => Entries[style].Shader;
    /// <summary>The shape of a sand transition, or -1.</summary>
    public static int Sand(WallpaperTransitionStyle style) => Entries.TryGetValue(style, out var entry) ? entry.Sand : -1;
    /// <summary>The shortest a transition can be and still be seen; 0 when any length works.</summary>
    public static double ShortestSeconds(WallpaperTransitionStyle style) => Entries.TryGetValue(style, out var entry) ? entry.Seconds : 0;

    public static string Source(Family family) => family switch
    {
        Family.Sand => "Sand.hlsl",
        Family.Studio => "Studio.hlsl",
        Family.Layers => "Layers.hlsl",
        _ => "Warp.hlsl"
    };
}
