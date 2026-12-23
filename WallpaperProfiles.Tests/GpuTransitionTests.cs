using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Engine.Gpu;
using WallpaperProfiles.Models;
using Xunit;

namespace WallpaperProfiles.Tests;

public sealed class GpuTransitionTests
{
    private const int Width = 160, Height = 90;

    private static Bitmap Picture(Color from, Color to)
    {
        var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppRgb);
        using var graphics = Graphics.FromImage(bitmap);
        using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, Width, Height), from, to, 30);
        graphics.FillRectangle(brush, 0, 0, Width, Height);
        return bitmap;
    }

    [Fact]
    public void EveryStyleIsInOneFamilyAndTheSandOnesTakeLonger()
    {
        Assert.Equal(GpuStyles.All.Count(), GpuStyles.All.Distinct().Count());
        Assert.All(GpuStyles.All, style => Assert.True(TransitionField.IsWhole(style)));
        Assert.Equal(new[] { WallpaperTransitionStyle.SandDrift }, GpuStyles.All.Where(style => GpuStyles.Of(style) == GpuStyles.Family.Sand));
        // The page shows every transition once, all but the retired ones, which are never played.
        Assert.Equal(Enum.GetValues<WallpaperTransitionStyle>().Where(style => Retired.Kept(style) == style).OrderBy(style => style), UI.TransitionsPage.Styles.Select(item => item.Style).OrderBy(style => style));
        var quick = new TransitionOptions(WallpaperTransitionStyle.SandDrift, Seconds: 1);
        Assert.Equal(3.6, TransitionField.Timed(quick).Seconds);
        Assert.Equal(6, TransitionField.Timed(quick with { Seconds = 6 }).Seconds); // A longer setting is kept.
        Assert.Equal(1, TransitionField.Timed(quick with { Style = WallpaperTransitionStyle.Crosswarp }).Seconds);
    }

    [Fact]
    public void TheCardsWindowShowsJustAboveTheDesktop()
    {
        // Slideshow changes play just above the desktop; the window was once left hidden there and drew to nobody.
        if (!GpuDevice.Available) return;
        Assert.True(WallpaperTransition.ComposedShowsAboveTheDesktop());
    }

    [Fact]
    public void WithoutAGraphicsCardTheyFadeAndAreNeverPicked()
    {
        if (GpuDevice.Available)
        {
            Assert.Equal(WallpaperTransitionStyle.Crosswarp, TransitionField.Resolve(WallpaperTransitionStyle.Crosswarp, new Random(1)));
            return;
        }
        Assert.Equal(WallpaperTransitionStyle.Fade, TransitionField.Resolve(WallpaperTransitionStyle.PaperHeart, new Random(1)));
        var random = new Random(3);
        Assert.DoesNotContain(Enumerable.Range(0, 300).Select(_ => TransitionField.Resolve(WallpaperTransitionStyle.Random, random)), GpuStyles.Uses);
    }

    [Fact]
    public void EveryStyleCompilesMovesAndEndsOnTheNewPicture()
    {
        var gpu = GpuDevice.Shared;
        if (gpu == null) return; // Nothing to draw with; the styles fade instead, as tested above.
        using var old = Picture(Color.FromArgb(20, 40, 80), Color.FromArgb(40, 160, 180));
        using var next = Picture(Color.FromArgb(220, 90, 60), Color.FromArgb(250, 210, 120));
        var shown = new int[Width * Height];
        var held = GCHandle.Alloc(shown, GCHandleType.Pinned);
        try
        {
            using var canvas = new GpuCanvas(gpu, Width, Height);
            foreach (var style in GpuStyles.All)
            {
                using var scene = GpuScene.From(gpu, style, old, next, Color.HotPink, Color.White, .37f);
                using var frame = new Bitmap(Width, Height, Width * 4, PixelFormat.Format32bppRgb, held.AddrOfPinnedObject());
                canvas.Draw(scene, 0, held.AddrOfPinnedObject());
                Assert.True(Same(frame, old), style + " starts on the old picture");
                canvas.Draw(scene, .5f, held.AddrOfPinnedObject());
                Assert.False(Same(frame, old) || Same(frame, next), style + " shows something in between");
                canvas.Draw(scene, 1, held.AddrOfPinnedObject());
                Assert.True(Same(frame, next), style + " ends on the new picture");
            }
        }
        finally { held.Free(); }
    }

    private static bool Same(Bitmap a, Bitmap b)
    {
        for (var y = 0; y < Height; y += 7)
            for (var x = 0; x < Width; x += 7)
                if ((a.GetPixel(x, y).ToArgb() & 0xFFFFFF) != (b.GetPixel(x, y).ToArgb() & 0xFFFFFF)) return false;
        return true;
    }

    [Fact]
    public void InkAndTiltIsGivenTheSubject()
    {
        var mask = new bool[16 * 9];
        for (var y = 3; y < 7; y++) for (var x = 6; x < 10; x++) mask[y * 16 + x] = true;
        var options = new TransitionOptions(WallpaperTransitionStyle.InkAndTilt);
        Assert.Same(mask, TransitionField.For(options, 16, 9, () => mask, new Random(1))!.Mask);
        // Without a subject it works without one, and the bar takes its colors as for any whole-picture style.
        Assert.Null(TransitionField.For(options, 16, 9, () => null, new Random(1)));
        Assert.Null(TransitionField.For(new TransitionOptions(WallpaperTransitionStyle.Layers), 16, 9, () => mask, new Random(1)));
        Assert.True(Engine.Gpu.GpuStyles.Traces(WallpaperTransitionStyle.InkAndTilt));
    }

}
