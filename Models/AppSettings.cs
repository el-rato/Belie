namespace WallpaperProfiles.Models;

/// <summary>How one wallpaper picture gives way to the next.</summary>
public enum WallpaperTransitionStyle
{
    /// <summary>Draws the subject's outline when the picture has a clear one, otherwise spreads in colonies.</summary>
    Automatic,
    Colonies,
    None,
    Grow,
    Shrink,
    Wipe,
    Wave,
    Blinds,
    Spiral,
    Dissolve,
    Fade,
    /// <summary>A different one each time.</summary>
    Random,
    // Added after Random so that settings saved as numbers keep their meaning.
    /// <summary>Dots on a grid grow until they touch.</summary>
    PolkaDots,
    /// <summary>Cloudy noise; the thin parts clear first.</summary>
    Clouds,
    /// <summary>The screen breaks into shards that change one by one.</summary>
    Shatter,
    /// <summary>Spiky splashes and droplets of the new picture.</summary>
    InkSplash,
    /// <summary>Diagonal strokes one way, then the other, that thicken.</summary>
    Crosshatch,
    /// <summary>Where the two pictures already look alike changes first.</summary>
    ColorMatch,
    /// <summary>Breaks into blocks, swaps, and sharpens again.</summary>
    Pixelate,
    /// <summary>Fades to a color, then to the new picture.</summary>
    FadeThrough,
    // Drawn by the graphics card. Without one they give way to a fade.
    Crosswarp, Morph, ZoomBlur, HeatMelt, Smoke, SoftWarp, Plasma, Ripple, Push,
    Glitch, ChromaticBloom, MosaicTumble, FlyingShards, PixelWave,
    SandBloom, SandMaelstrom, SandMurmuration, SandDonut, SandGlobe, SandHelix, SandGalaxy, SandMobius, SandTornado,
    PhotoCutout, CropRelay, PaperHeart, SpinningSlats, SunlitArcade, Layers, Sketchbook, SandDrift, InkAndTilt, GrainSweep, Blueprint
    // Shrink, Wave, Dissolve, PolkaDots, Clouds, Shatter, Crosshatch, Sketchbook and the Sand shapes other than SandDrift are retired:
    // they stay only so older settings still read, and Retired.Kept turns them into the nearest that is left.
}

/// <summary>Layouts no longer offered are Slanted, Hand, Collection, Geometric and Wall; they stay only so older settings still read.</summary>
public enum SwitcherLayout { Slanted, Carousel, Filmstrip, Grid, Depth, Hand, Collection, Geometric, Wall, Sandy, Fan, Slices }

/// <summary>What the transitions and layouts that were taken out became.</summary>
internal static class Retired
{
    public static WallpaperTransitionStyle Kept(WallpaperTransitionStyle style) => style switch
    {
        WallpaperTransitionStyle.Shrink or WallpaperTransitionStyle.PolkaDots => WallpaperTransitionStyle.Grow,
        WallpaperTransitionStyle.Wave or WallpaperTransitionStyle.Crosshatch => WallpaperTransitionStyle.Wipe,
        WallpaperTransitionStyle.Dissolve => WallpaperTransitionStyle.Colonies,
        WallpaperTransitionStyle.Clouds => WallpaperTransitionStyle.Smoke,
        WallpaperTransitionStyle.Shatter => WallpaperTransitionStyle.FlyingShards,
        WallpaperTransitionStyle.Sketchbook => WallpaperTransitionStyle.Layers,
        WallpaperTransitionStyle.SandBloom or WallpaperTransitionStyle.SandMaelstrom or WallpaperTransitionStyle.SandMurmuration or WallpaperTransitionStyle.SandDonut
            or WallpaperTransitionStyle.SandGlobe or WallpaperTransitionStyle.SandHelix or WallpaperTransitionStyle.SandGalaxy or WallpaperTransitionStyle.SandMobius
            or WallpaperTransitionStyle.SandTornado => WallpaperTransitionStyle.SandDrift,
        _ => style
    };

    public static SwitcherLayout Kept(SwitcherLayout layout) => layout switch
    {
        SwitcherLayout.Slanted => SwitcherLayout.Slices,
        SwitcherLayout.Hand => SwitcherLayout.Fan,
        SwitcherLayout.Collection => SwitcherLayout.Depth,
        SwitcherLayout.Geometric or SwitcherLayout.Wall => SwitcherLayout.Grid,
        _ => layout
    };
}
/// <summary>What is behind the cards.</summary>
public enum SwitcherBackdrop { None, Dimmed, Preview, Blurred }

/// <summary>Everything about how a transition looks.</summary>
internal sealed record TransitionOptions(WallpaperTransitionStyle Style, double Seconds = 1.8, int Cell = 4, bool Glow = true, string GlowColor = "", double GlowLength = .05, double Angle = 30, double Dim = .45)
{
    public static implicit operator TransitionOptions(WallpaperTransitionStyle style) => new(style);
}

public class AppSettings
{
    public string UiTheme { get; set; } = "Sage";

    public WallpaperTransitionStyle WallpaperTransition { get; set; }
    public double TransitionSeconds { get; set; } = 1.8;
    /// <summary>The size of the squares, in pixels.</summary>
    public int TransitionCell { get; set; } = 4;
    public bool TransitionGlow { get; set; } = true;
    /// <summary>Empty takes the color from the picture.</summary>
    public string TransitionGlowColor { get; set; } = "";
    /// <summary>How long each square glows, as a share of the transition.</summary>
    public double TransitionGlowLength { get; set; } = .05;
    /// <summary>The direction wipes and waves travel, in degrees.</summary>
    public double TransitionAngle { get; set; } = 30;
    /// <summary>How much the old wallpaper darkens while the outline is drawn.</summary>
    public double TransitionDim { get; set; } = .45;
    /// <summary>
    /// Whether the downloaded subject model cuts out new wallpapers. It wakes the graphics card while it works, which a
    /// laptop switching graphics modes on its own may not want. Pictures cut out already keep their cut-outs.
    /// </summary>
    public bool SubjectModelOn { get; set; } = true;

    internal TransitionOptions Transition => new(WallpaperTransition, TransitionSeconds, TransitionCell, TransitionGlow, TransitionGlowColor, TransitionGlowLength, TransitionAngle, TransitionDim);

    /// <summary>Several transitions, one picked at random each time; empty plays <see cref="WallpaperTransition"/> alone.</summary>
    public List<WallpaperTransitionStyle> TransitionSet { get; set; } = new();
    /// <summary>The transitions a profile keeps to itself; a profile not here plays the ones above.</summary>
    public Dictionary<Guid, List<WallpaperTransitionStyle>> ProfileTransitions { get; set; } = new();

    /// <summary>Every transition that may play, for any profile.</summary>
    internal IEnumerable<WallpaperTransitionStyle> AllTransitions() =>
        new[] { WallpaperTransition }.Concat(TransitionSet).Concat(ProfileTransitions.Values.SelectMany(set => set)).Distinct();

    /// <summary>The transitions a profile picks from: its own, or else everyone's.</summary>
    internal IReadOnlyList<WallpaperTransitionStyle> TransitionsFor(Guid profile) =>
        ProfileTransitions.TryGetValue(profile, out var own) && own.Count > 0 ? own
        : TransitionSet.Count > 0 ? TransitionSet : new[] { WallpaperTransition };

    /// <summary>The next transition for a profile, one of its set at random.</summary>
    internal TransitionOptions TransitionFor(Guid profile, Random random)
    {
        var styles = TransitionsFor(profile);
        return Transition with { Style = styles[random.Next(styles.Count)] };
    }

    /// <summary>The wallpaper last picked by hand in each profile, which it opens with.</summary>
    public Dictionary<Guid, string> ChosenWallpapers { get; set; } = new();
    public SwitcherLayout SwitcherLayout { get; set; } = SwitcherLayout.Fan;
    public SwitcherBackdrop SwitcherBackdrop { get; set; }
    /// <summary>The height of the wallpapers, as a share of the screen's.</summary>
    public double SwitcherSize { get; set; } = .37;
    /// <summary>How far the cards lean, in degrees.</summary>
    public double SwitcherSlant { get; set; } = 18;
    public double SwitcherSpacing { get; set; }
    public double SwitcherRadius { get; set; }
    public double SwitcherOutline { get; set; } = 1.5;
    public string SwitcherOutlineColor { get; set; } = "";
    /// <summary>How many cards are seen on each side.</summary>
    public int SwitcherSides { get; set; } = 2;
    /// <summary>0 at the top of the screen, 1 at the bottom.</summary>
    public double SwitcherPosition { get; set; } = .5;
    public double SwitcherSpeed { get; set; } = 1;
    public bool SwitcherNames { get; set; }
    public bool SwitcherColors { get; set; }
    public bool SwitcherStaysOpen { get; set; }
    /// <summary>Empty turns the keys off.</summary>
    public string SwitcherKeys { get; set; } = "Ctrl+Alt+W";
    public string NextWallpaperKeys { get; set; } = "Ctrl+Alt+PageDown";
    public string PreviousWallpaperKeys { get; set; } = "Ctrl+Alt+PageUp";
    /// <summary>Lets go of profile and wallpaper shortcuts while a game or another full-screen app is in front, so it gets the keys.</summary>
    public bool PauseKeysInGames { get; set; } = true;

    public bool StartWithWindows { get; set; }

    public bool StartMinimizedToTray { get; set; }

    public string LastActiveProfileId { get; set; } = "";

    public string PreferredProfileId { get; set; } = "";
}
