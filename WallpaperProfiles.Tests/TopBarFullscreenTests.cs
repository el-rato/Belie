using System.Drawing;
using WallpaperProfiles.UI;
using Xunit;

namespace WallpaperProfiles.Tests;

/// <summary>
/// Windows tells docked bars "full screen" when the desktop gets focus too, so the bar only steps aside for a real
/// app that covers its monitor.
/// </summary>
public sealed class TopBarFullscreenTests
{
    private static readonly Rectangle Screen = new(0, 0, 1920, 1080);

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    [InlineData("Shell_TrayWnd")]
    [InlineData("Shell_SecondaryTrayWnd")]
    [InlineData("")]
    public void TheDesktopIsNeverAFullscreenApp(string className)
        => Assert.False(TopBarWindow.IsFullscreenApp(className, Screen, Screen));

    [Fact]
    public void AGameCoveringTheMonitorIs()
        => Assert.True(TopBarWindow.IsFullscreenApp("UnityWndClass", Screen, Screen));

    [Fact]
    public void ABorderlessWindowSpillingPastTheEdgesIs()
        => Assert.True(TopBarWindow.IsFullscreenApp("Chrome_WidgetWin_1", new Rectangle(-8, -8, 1936, 1096), Screen));

    [Fact]
    public void AMaximizedWindowUnderTheBarIsNot()
        => Assert.False(TopBarWindow.IsFullscreenApp("Notepad", new Rectangle(0, 40, 1920, 1000), Screen));

    [Fact]
    public void TheBarRestsOnlyWhenEveryScreenIsCovered()
    {
        Assert.True(WallpaperProfiles.Engine.TopBarHost.Resting(new[] { true }));
        Assert.True(WallpaperProfiles.Engine.TopBarHost.Resting(new[] { true, true }));
        // A bar on the other monitor can still be read.
        Assert.False(WallpaperProfiles.Engine.TopBarHost.Resting(new[] { true, false }));
        // With no bars there may still be workspaces to look after.
        Assert.False(WallpaperProfiles.Engine.TopBarHost.Resting(Array.Empty<bool>()));
    }

    private static readonly Rectangle Strip = new(0, 0, 1920, 40);
    private static TopBarWindow.ScreenWindow App(string name, Rectangle bounds, bool topmost = false, bool front = false) => new(name, bounds, topmost, front);

    [Fact]
    public void AFullscreenVideoStaysFullscreenWhenFocusMovesToAnotherMonitor()
    {
        // The focus is on a window on the second monitor; this monitor still shows the video.
        var windows = new[] { App("Notepad", new Rectangle(1920, 100, 800, 600), front: true), App("Chrome_WidgetWin_1", Screen) };
        Assert.True(TopBarWindow.Read(windows, Screen, Strip).Fullscreen);
    }

    [Fact]
    public void APictureInPictureOverAGameDoesNotHideTheGame()
    {
        var windows = new[] { App("PiP", new Rectangle(1500, 700, 400, 225), topmost: true), App("UnityWndClass", Screen, front: true) };
        Assert.True(TopBarWindow.Read(windows, Screen, Strip).Fullscreen);
    }

    [Fact]
    public void AWindowInFrontOfTheFullscreenOneEndsIt()
    {
        var windows = new[] { App("Notepad", new Rectangle(300, 200, 800, 600), front: true), App("Chrome_WidgetWin_1", Screen) };
        Assert.False(TopBarWindow.Read(windows, Screen, Strip).Fullscreen);
    }

    [Fact]
    public void ADialogInFrontOfAMaximizedWindowLeavesTheWindowUnderTheBar()
    {
        var windows = new[] { App("#32770", new Rectangle(700, 300, 500, 400), front: true), App("Notepad", new Rectangle(0, 0, 1920, 1040)) };
        var (fullscreen, underneath) = TopBarWindow.Read(windows, Screen, Strip);
        Assert.False(fullscreen);
        Assert.True(underneath);
    }

    [Fact]
    public void TheDesktopAndTheTaskbarAreNeverUnderTheBar()
    {
        var windows = new[] { App("Shell_TrayWnd", new Rectangle(0, 1040, 1920, 40), topmost: true), App("Progman", Screen), App("WorkerW", Screen) };
        Assert.Equal((false, false), TopBarWindow.Read(windows, Screen, Strip));
    }

    [Fact]
    public void WindowsOnAnotherMonitorAreLeftOut()
    {
        var windows = new[] { App("Chrome_WidgetWin_1", new Rectangle(1920, 0, 1920, 1080), front: true) };
        Assert.Equal((false, false), TopBarWindow.Read(windows, Screen, Strip));
    }

    [Fact]
    public void RestingStillAtTheEdgeCountsUp()
    {
        var at = new Point(500, 0);
        var since = TopBarWindow.Resting(null, at, at, atEdge: true, pressed: false, now: 1000);
        Assert.Equal(1000, since);
        Assert.Equal(1000, TopBarWindow.Resting(since, at, new Point(502, 1), atEdge: true, pressed: false, now: 1500));
    }

    [Fact]
    public void MovingAlongTheTabsOrClickingOneStartsAgain()
    {
        var at = new Point(500, 0);
        // Sliding across to the next tab.
        Assert.Equal(1500, TopBarWindow.Resting(1000, at, new Point(640, 0), atEdge: true, pressed: false, now: 1500));
        // Pressing the mouse button on a tab.
        Assert.Null(TopBarWindow.Resting(1000, at, at, atEdge: true, pressed: true, now: 1500));
        // Leaving the edge.
        Assert.Null(TopBarWindow.Resting(1000, at, new Point(500, 60), atEdge: false, pressed: false, now: 1500));
    }

    [Fact]
    public void ItalicTextGetsRoomForItsLean()
    {
        Assert.Equal(0, NowPlayingView.ItalicRoom(false, 24).Right);
        Assert.True(NowPlayingView.ItalicRoom(true, 24).Right >= 6);
    }
}
