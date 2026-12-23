using WallpaperProfiles.Engine;
using WallpaperProfiles.Models;
using Xunit;

namespace WallpaperProfiles.Tests;

public sealed class LiveFitTests
{
    [Fact]
    public void Fill_SameShape_ShowsTheWholeVideoOverTheWholeWindow()
    {
        var (source, target) = LiveFit.Place(FitMode.Fill, 1920, 1080, 3840, 2160);
        Assert.Equal((0f, 0f, 1f, 1f), (source.Left, source.Top, source.Right, source.Bottom));
        Assert.Equal((0, 0, 3840, 2160), (target.Left, target.Top, target.Right, target.Bottom));
    }

    [Fact]
    public void Fill_WiderVideo_CropsBothSidesEqually()
    {
        // A 21:9 video on a 16:9 screen keeps its middle 16:9.
        var (source, target) = LiveFit.Place(FitMode.Fill, 2560, 1080, 1920, 1080);
        var keep = (1920.0 / 1080) / (2560.0 / 1080);
        Assert.Equal((1 - keep) / 2, source.Left, 4);
        Assert.Equal(1 - (1 - keep) / 2, source.Right, 4);
        Assert.Equal((0f, 1f), (source.Top, source.Bottom));
        Assert.Equal((0, 0, 1920, 1080), (target.Left, target.Top, target.Right, target.Bottom));
    }

    [Fact]
    public void Fill_TallerVideo_CropsTopAndBottomEqually()
    {
        var (source, _) = LiveFit.Place(FitMode.Fill, 1080, 1920, 1920, 1080);
        Assert.Equal((0f, 1f), (source.Left, source.Right));
        Assert.Equal(1 - source.Bottom, source.Top, 4);
        Assert.True(source.Top > 0.3f);
    }

    [Fact]
    public void Fit_LeavesCenteredBars()
    {
        var (source, target) = LiveFit.Place(FitMode.Fit, 1080, 1920, 1920, 1080);
        Assert.Equal((0f, 0f, 1f, 1f), (source.Left, source.Top, source.Right, source.Bottom));
        Assert.Equal((0, 1080), (target.Top, target.Bottom));
        var width = target.Right - target.Left;
        Assert.Equal(608, width); // 1080 * 1080 / 1920, rounded
        Assert.Equal(1920 - target.Right, target.Left);
    }

    [Fact]
    public void Stretch_FillsTheWindowWithTheWholeVideo()
    {
        var (source, target) = LiveFit.Place(FitMode.Stretch, 640, 480, 1920, 1080);
        Assert.Equal((0f, 0f, 1f, 1f), (source.Left, source.Top, source.Right, source.Bottom));
        Assert.Equal((0, 0, 1920, 1080), (target.Left, target.Top, target.Right, target.Bottom));
    }

    [Fact]
    public void UnknownSizes_ShowEverythingRatherThanDivideByZero()
    {
        var (source, target) = LiveFit.Place(FitMode.Fill, 0, 0, 1920, 1080);
        Assert.Equal((0f, 0f, 1f, 1f), (source.Left, source.Top, source.Right, source.Bottom));
        Assert.Equal((0, 0, 1920, 1080), (target.Left, target.Top, target.Right, target.Bottom));
    }
}
