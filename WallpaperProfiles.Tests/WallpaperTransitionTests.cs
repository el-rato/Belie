using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using Xunit;
using Xunit.Abstractions;

namespace WallpaperProfiles.Tests;

public sealed class WallpaperTransitionTests
{
    private readonly ITestOutputHelper _output;
    public WallpaperTransitionTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void ColoniesCoverEveryCellOnceAndAreRepeatable()
    {
        var field = TransitionField.Colonies(160, 90, 7);
        Assert.Equal(Enumerable.Range(0, 160 * 90), field.Order.OrderBy(cell => cell));
        Assert.All(field.Arrival, time => Assert.InRange(time, 0, 1.0001f));
        for (var i = 1; i < field.Order.Length; i++) Assert.True(field.Arrival[field.Order[i - 1]] <= field.Arrival[field.Order[i]]);
        Assert.Equal(field.Arrival, TransitionField.Colonies(160, 90, 7).Arrival);
        Assert.NotEqual(field.Arrival, TransitionField.Colonies(160, 90, 8).Arrival);
        // It spreads steadily instead of finishing in a rush.
        var half = field.Arrival.Count(time => time <= .5f) / (float)field.Arrival.Length;
        Assert.InRange(half, .25f, .75f);
    }

    [Fact]
    public void TheBarIsToldWhenTheTransitionReachesEachPartOfIt()
    {
        // A wipe heading down and to the right reaches the top edge before the bottom, and its left before its right.
        var field = TransitionField.Wipe(160, 90, 30);
        var top = BarColorHandoff.Edge(field, 4, bottom: false);
        var bottom = BarColorHandoff.Edge(field, 4, bottom: true);
        Assert.Equal(BarColorHandoff.Slices, top.Length);
        Assert.True(top.Average() < bottom.Average());
        for (var i = 1; i < top.Length; i++) Assert.True(top[i - 1] <= top[i]);
        Assert.All(top.Concat(bottom), time => Assert.InRange(time, 0, 1.0001f));
    }

    [Fact]
    public void NewTransitionsHaveTheirOwnShape()
    {
        const int columns = 160, rows = 90;
        // Color match: cells that already look alike come first.
        var difference = new float[columns * rows];
        for (var cell = 0; cell < difference.Length; cell++) difference[cell] = cell % columns < columns / 2 ? 0 : 1;
        var match = TransitionField.ColorMatch(columns, rows, difference, 1);
        Assert.True(Enumerable.Range(0, difference.Length).Where(cell => difference[cell] == 0).Max(cell => match.Arrival[cell])
            < Enumerable.Range(0, difference.Length).Where(cell => difference[cell] == 1).Min(cell => match.Arrival[cell]));
    }

    [Fact]
    public void ColorMatchComparesTheOldPictureWithTheNew()
    {
        using var old = new Bitmap(64, 36, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using var next = new Bitmap(64, 36, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(old)) graphics.Clear(Color.Black);
        using (var graphics = Graphics.FromImage(next)) { graphics.Clear(Color.Black); graphics.FillRectangle(Brushes.White, 32, 0, 32, 36); }
        var plan = WallpaperTransition.Plan(next, new TransitionOptions(WallpaperTransitionStyle.ColorMatch, Cell: 4), new Random(1), old: old);
        var field = plan.Field!;
        float Side(bool right) => Enumerable.Range(0, field.Arrival.Length).Where(cell => cell % field.Columns >= field.Columns / 2 == right).Average(cell => field.Arrival[cell]);
        Assert.True(Side(false) < Side(true));
    }

    [Fact]
    public void PixelateIsCoarsestHalfwayAndFadeThroughPassesTheColor()
    {
        const int width = 120, height = 60;
        var shown = new int[width * height];
        using var next = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        for (var y = 0; y < height; y++) for (var x = 0; x < width; x++) next.SetPixel(x, y, Color.FromArgb(x * 2, y * 4, 100));
        var held = GCHandle.Alloc(shown, GCHandleType.Pinned);
        try
        {
            using var painter = new TransitionPainter(held.AddrOfPinnedObject(), width, height);
            Array.Fill(shown, 0x102030);
            painter.Begin(next, null, Color.FromArgb(250, 10, 20), Color.White, new TransitionOptions(WallpaperTransitionStyle.Pixelate));
            painter.Draw(.5f);
            // At the coarsest, a row is made of runs of one color.
            var runs = Enumerable.Range(1, width - 1).Count(x => shown[20 * width + x] != shown[20 * width + x - 1]);
            Assert.InRange(runs, 1, width / 3);

            Array.Fill(shown, 0x102030);
            painter.Begin(next, null, Color.FromArgb(250, 10, 20), Color.White, new TransitionOptions(WallpaperTransitionStyle.FadeThrough));
            painter.Draw(.5f);
            Assert.All(shown, pixel => Assert.Equal(0xFA0A14, pixel & 0xFFFFFF));
            painter.Detach();
        }
        finally { held.Free(); }
    }

    [Fact]
    public void OutlineFillsTheSubjectBeforeSpreading()
    {
        var mask = Blob(160, 90);
        var field = TransitionField.Outline(160, 90, mask, 3);
        Assert.NotEmpty(field.Lines);
        Assert.Equal(Enumerable.Range(0, mask.Length), field.Order.OrderBy(cell => cell));
        Assert.All(field.Arrival, time => Assert.InRange(time, TransitionField.OutlineEnd, 1.0001f));
        var inside = Enumerable.Range(0, mask.Length).Where(cell => mask[cell]).Average(cell => field.Arrival[cell]);
        var outside = Enumerable.Range(0, mask.Length).Where(cell => !mask[cell]).Average(cell => field.Arrival[cell]);
        Assert.True(inside < outside);
        // The line runs along the subject's edge.
        Assert.All(field.Lines.SelectMany(line => line), point =>
            Assert.InRange(Math.Sqrt(Math.Pow(point.X - 80, 2) + Math.Pow(point.Y - 45, 2)), 22, 28));
    }

    [Fact]
    public void FindsAClearSubjectAndNothingInScenery()
    {
        var random = new Random(1);
        var subject = Blob(192, 108);
        var portrait = subject.Select(inside => Pixel(random, inside ? Color.Firebrick : Color.FromArgb(24, 34, 52))).ToArray();
        var found = SubjectFinder.Find(portrait, 192, 108);
        Assert.NotNull(found);
        Assert.True(found!.Zip(subject).Count(pair => pair.First != pair.Second) < subject.Length * .02);
        Assert.Equal(160 * 90, SubjectFinder.Scale(found, 192, 108, 160, 90).Length);

        var landscape = Enumerable.Range(0, 192 * 108).Select(i =>
            Pixel(random, i / 192 < 40 + 14 * Math.Sin(i % 192 / 17.0) ? Color.SkyBlue : i / 192 < 70 ? Color.ForestGreen : Color.SaddleBrown)).ToArray();
        Assert.Null(SubjectFinder.Find(landscape, 192, 108));
        Assert.Null(SubjectFinder.Find(Enumerable.Range(0, 192 * 108).Select(_ => random.Next(0x1000000)).ToArray(), 192, 108));
        Assert.Null(SubjectFinder.Find(new int[192 * 108], 192, 108));
    }

    [Theory]
    [InlineData(FitMode.Fill, 0, -60, 1920, 1200)]
    [InlineData(FitMode.Fit, 96, 0, 1728, 1080)]
    [InlineData(FitMode.Stretch, 0, 0, 1920, 1080)]
    [InlineData(FitMode.Center, 560, 290, 800, 500)]
    [InlineData(FitMode.Span, 0, -660, 3840, 2400)]
    public void PlacesPicturesWhereWindowsDoes(FitMode fit, int x, int y, int width, int height)
        => Assert.Equal(new Rectangle(x, y, width, height), WallpaperTransition.Place(new Size(800, 500), fit,
            new Rectangle(0, 0, 1920, 1080), new Rectangle(0, 0, 3840, 1080)));

    [Fact]
    public void GlowUsesTheStrongestColor()
    {
        var pixels = Enumerable.Range(0, 1000).Select(i => i < 900 ? 0x202428 : 0xB01020).ToArray();
        var glow = WallpaperTransition.Vivid(pixels);
        Assert.True(glow.R > 200 && glow.G < 60 && glow.B < 80, glow.ToString());
        Assert.Equal(0x80, WallpaperTransition.Vivid(Enumerable.Repeat(0x808080, 100).ToArray()).R);
    }

    [Fact]
    public async Task WithoutATransitionTheWallpaperIsSetDirectly()
    {
        using var transition = new WallpaperTransition();
        var applied = 0;
        Assert.True(await transition.ChangeAsync("missing.png", FitMode.Fill, WallpaperTransitionStyle.None, () => { applied++; return Task.FromResult(true); }));
        Assert.False(await transition.ChangeAsync("missing.png", FitMode.Fill, WallpaperTransitionStyle.Colonies, () => { applied++; return Task.FromResult(false); }));
        Assert.Equal(2, applied);
        Assert.False(transition.IsPlaying);
    }

    [Fact]
    public void AWholeScreenTransitionStillSweepsTheBar()
    {
        var wave = BarColorHandoff.Wave();
        Assert.Equal(BarColorHandoff.Slices, wave.Length);
        // Left to right, starting after the transition does and done before it is.
        for (var slice = 1; slice < wave.Length; slice++) Assert.True(wave[slice] > wave[slice - 1]);
        Assert.True(wave[0] > 0);
        Assert.True(wave[^1] + BarColorHandoff.WaveSoft < 1);
    }

    [Fact]
    public async Task AChangeWaitsUntilTheDesktopShows()
    {
        var checks = 0;
        // Covered for three looks, then the desktop shows.
        Assert.True(await WallpaperTransition.WaitForDesktopAsync(() => ++checks <= 3, () => true, TimeSpan.FromMilliseconds(1)));
        Assert.Equal(4, checks);
        // Already in view: no wait at all.
        Assert.True(await WallpaperTransition.WaitForDesktopAsync(() => false, () => true, TimeSpan.FromHours(1)));
    }

    [Fact]
    public async Task AGameThatSeemsGoneForAMomentStillHoldsTheChange()
    {
        // In front, gone for two looks while a map loads, in front again, then really left.
        var game = new Queue<bool>(new[] { true, true, false, false, true, false, false, false });
        Assert.True(await WallpaperTransition.WaitForDesktopAsync(game.Dequeue, () => true, TimeSpan.FromMilliseconds(1), looks: 3));
        Assert.Empty(game);
        // Never in front: no wait at all.
        Assert.True(await WallpaperTransition.WaitForDesktopAsync(() => false, () => true, TimeSpan.FromHours(1), looks: 3));
    }

    [Fact]
    public async Task AWaitingChangeGivesWayToANewerOne()
    {
        var looks = 0;
        // Still covered when something newer is shown, so this one is never made.
        Assert.False(await WallpaperTransition.WaitForDesktopAsync(() => true, () => ++looks < 3, TimeSpan.FromMilliseconds(1)));
        Assert.Equal(3, looks);
    }

    [Fact]
    public void SettingIsRememberedAndRepaired()
    {
        var file = Path.Combine(Path.GetTempPath(), "belie-transition-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new SettingsStore(file);
            Assert.Equal(WallpaperTransitionStyle.Automatic, store.Load().WallpaperTransition);
            store.Save(new AppSettings { WallpaperTransition = WallpaperTransitionStyle.None });
            Assert.Equal(WallpaperTransitionStyle.None, store.Load().WallpaperTransition);
            store.Save(new AppSettings { WallpaperTransition = (WallpaperTransitionStyle)4242 });
            Assert.Equal(WallpaperTransitionStyle.Automatic, store.Load().WallpaperTransition);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void TheOldWallpaperDarkensWhileTheOutlineIsDrawn()
    {
        const int width = 320, height = 180;
        var field = TransitionField.Outline(160, 90, Blob(160, 90), 3);
        using var next = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        using (var graphics = Graphics.FromImage(next)) graphics.Clear(Color.FromArgb(200, 100, 50));
        var pixels = Marshal.AllocHGlobal(width * height * 4);
        try
        {
            int Corner() => Marshal.ReadInt32(pixels) & 0xFFFFFF;
            void Start(TransitionPainter painter, double dim)
            {
                for (var i = 0; i < width * height; i++) Marshal.WriteInt32(pixels, i * 4, 0x80C040);
                painter.Begin(next, field, Color.White, Color.White, new TransitionOptions(WallpaperTransitionStyle.Automatic, Cell: 2, Dim: dim));
            }
            using var painter = new TransitionPainter(pixels, width, height);
            Start(painter, .5);
            Assert.Equal(new Rectangle(0, 0, width, height), painter.Draw(.1f));
            Assert.InRange(Corner() >> 8 & 255, 0x61, 0xBF);
            painter.Draw(.3f);
            Assert.Equal(0x406020, Corner());
            // The line survives the darkening, and all of it is drawn.
            var white = Enumerable.Range(0, width * height).Count(i => (Marshal.ReadInt32(pixels, i * 4) & 0xFFFFFF) == 0xFFFFFF);
            painter.Draw(.4f);
            Assert.True(white > 100, white.ToString());
            Assert.Equal(0x406020, Corner()); // It stays dark until its turn comes.
            painter.Draw(1f);
            Assert.All(Enumerable.Range(0, width * height), i => Assert.Equal(0xC86432, Marshal.ReadInt32(pixels, i * 4) & 0xFFFFFF));

            Start(painter, 0);
            painter.Draw(.3f);
            Assert.Equal(0x80C040, Corner());
            painter.Detach();
        }
        finally { Marshal.FreeHGlobal(pixels); }
    }

    [Fact]
    public void TilesHideTheDesktopTogether()
    {
        var screen = new Rectangle(0, 0, 1920, 1080);
        var hidden = new bool[96 * 54];
        DesktopLayer.Cover(hidden, 96, 54, screen, new Rectangle(6, 44, 951, 982));
        Assert.False(DesktopLayer.Covered(hidden));
        DesktopLayer.Cover(hidden, 96, 54, screen, new Rectangle(963, 44, 951, 488));
        DesktopLayer.Cover(hidden, 96, 54, screen, new Rectangle(963, 538, 951, 488));
        Assert.True(DesktopLayer.Covered(hidden));
        DesktopLayer.Cover(hidden, 96, 54, screen, new Rectangle(-500, -500, 100, 100)); // Off the screen.
    }

    private static bool[] Blob(int width, int height) => Enumerable.Range(0, width * height)
        .Select(i => Math.Pow(i % width - width / 2 + .5, 2) + Math.Pow(i / width - height / 2 + .5, 2) < 25 * 25).ToArray();

    private static int Pixel(Random random, Color color)
    {
        int Near(int value) => Math.Clamp(value + random.Next(-8, 9), 0, 255);
        return Near(color.R) << 16 | Near(color.G) << 8 | Near(color.B);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? type, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfo(uint action, uint size, string value, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);

    private static IntPtr Below(IntPtr window)
    {
        do window = GetWindow(window, 2); while (window != IntPtr.Zero && !IsWindowVisible(window));
        return window;
    }

    /// <summary>
    /// Plays a real transition above the desktop for two seconds without touching the wallpaper setting.
    /// BELIE_TRANSITION_IMAGE picks the picture, BELIE_TRANSITION_FRAMES a folder for screenshots.
    /// </summary>
    [Fact]
    [Trait("Category", "Desktop")]
    public async Task PlaysAboveTheDesktop()
    {
        if (Environment.GetEnvironmentVariable("BELIE_DESKTOP_TESTS") != "1") return;
        var directory = Path.Combine(Path.GetTempPath(), "belie-transition-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        Logger.Init(directory);
        try
        {
            var path = Environment.GetEnvironmentVariable("BELIE_TRANSITION_IMAGE");
            if (path == null)
            {
                path = Path.Combine(directory, "next.png");
                using var picture = new Bitmap(1280, 720);
                using (var graphics = Graphics.FromImage(picture)) { graphics.Clear(Color.Navy); graphics.FillEllipse(Brushes.Orange, 440, 200, 400, 400); }
                picture.Save(path);
            }
            var before = WallpaperTransition.CurrentWallpaper();
            using var transition = new WallpaperTransition { EvenWhenCovered = true };
            var preparing = Stopwatch.StartNew();
            var appliedAfter = 0.0;
            // Any style can be tried on the real desktop, such as one drawn by the graphics card.
            var style = Enum.TryParse<WallpaperTransitionStyle>(Environment.GetEnvironmentVariable("BELIE_TRANSITION_STYLE"), out var chosen) ? chosen : WallpaperTransitionStyle.Automatic;
            var change = transition.ChangeAsync(path, FitMode.Fill, style,
                () =>
                {
                    appliedAfter = preparing.Elapsed.TotalMilliseconds;
                    // Sets the same picture again, so that Explorer repaints; but never a picture that has since been replaced,
                    // as by a running Belie's slideshow, which deletes the file it replaces.
                    if (WallpaperTransition.CurrentWallpaper() == before && File.Exists(before.Path)) SystemParametersInfo(0x14, 0, before.Path, 0);
                    return Task.FromResult(true);
                });
            IntPtr window;
            while ((window = FindWindow(null, WallpaperTransition.WindowTitle)) == IntPtr.Zero && preparing.Elapsed.TotalSeconds < 5) await Task.Delay(10);
            Assert.True(window != IntPtr.Zero, "No transition window. Log: " + string.Join(Environment.NewLine, Directory.GetFiles(directory, "*.log").Select(File.ReadAllText)));
            var shownAfter = preparing.Elapsed.TotalMilliseconds;
            await Task.Delay(30); // It is found before it has been put in its place.
            Assert.Equal(UI.DesktopWidgetWindow.FindDesktop(), Below(window)); // Directly above the desktop.
            Assert.True(await change);
            await Task.Delay(300);
            Assert.Equal(UI.DesktopWidgetWindow.FindDesktop(), Below(window));
            if (Environment.GetEnvironmentVariable("BELIE_TRANSITION_FRAMES") is { } frames)
            {
                foreach (var at in new[] { 300, 600, 900, 1200, 1600 })
                {
                    await Task.Delay(Math.Max(0, (int)(shownAfter + at - preparing.Elapsed.TotalMilliseconds)));
                    var name = Path.Combine(frames, Path.GetFileNameWithoutExtension(path) + "-" + at + ".png");
                    // As Windows composes it, which also shows the windows whose frames never leave the graphics card.
                    using var composed = WindowCapture.Take(window);
                    composed.Save(name);
                }
            }
            while (transition.IsPlaying && preparing.Elapsed.TotalSeconds < 15) await Task.Delay(20);
            Assert.False(transition.IsPlaying);
            Assert.Equal(IntPtr.Zero, FindWindow(null, WallpaperTransition.WindowTitle));
            Assert.Equal(before, WallpaperTransition.CurrentWallpaper());
            var (count, time) = transition.LastRun;
            _output.WriteLine($"Shown after {shownAfter:0} ms, wallpaper set after {appliedAfter:0} ms, {count} frames in {time:0} ms ({count * 1000 / time:0} fps)");

            // A change that arrives halfway carries on in the same window.
            var first = transition.ChangeAsync(path, FitMode.Fill, WallpaperTransitionStyle.Colonies, () => Task.FromResult(true));
            while ((window = FindWindow(null, WallpaperTransition.WindowTitle)) == IntPtr.Zero) await Task.Delay(10);
            await Task.Delay(700);
            var second = transition.ChangeAsync(before.Path, FitMode.Fit, WallpaperTransitionStyle.Colonies, () => Task.FromResult(true));
            Assert.True(await first);
            Assert.True(await second);
            Assert.Equal(window, FindWindow(null, WallpaperTransition.WindowTitle));
            // A wallpaper that could not be set leaves the old one showing.
            while (transition.IsPlaying) await Task.Delay(20);
            Assert.False(await transition.ChangeAsync(path, FitMode.Fill, WallpaperTransitionStyle.Colonies, () => Task.FromResult(false)));
            var stopping = Stopwatch.StartNew();
            while (transition.IsPlaying) await Task.Delay(20);
            Assert.True(stopping.ElapsedMilliseconds < 1000);

            var complaints = Directory.GetFiles(directory, "*.log").SelectMany(File.ReadAllLines).Where(line => line.Contains("transition")).ToArray();
            Assert.True(complaints.Length == 0, string.Join(Environment.NewLine, complaints));
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>A wallpaper picked in the switcher is seen changing, even with windows over the desktop.</summary>
    [Fact]
    [Trait("Category", "Desktop")]
    public async Task APickPlaysAboveTheWindows()
    {
        if (Environment.GetEnvironmentVariable("BELIE_DESKTOP_TESTS") != "1") return;
        var directory = Path.Combine(Path.GetTempPath(), "belie-transition-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "next.png");
            using (var picture = new Bitmap(1280, 720))
            {
                using (var graphics = Graphics.FromImage(picture)) graphics.Clear(Color.Teal);
                picture.Save(path);
            }
            IntPtr window;
            using var picked = new WallpaperTransition();
            var shown = picked.ChangeAsync(path, FitMode.Fill, new TransitionOptions(WallpaperTransitionStyle.Layers, .8), () => Task.FromResult(true), inView: true);
            var looking = Stopwatch.StartNew();
            while ((window = FindWindow(null, WallpaperTransition.WindowTitle)) == IntPtr.Zero && looking.Elapsed.TotalSeconds < 5) await Task.Delay(10);
            Assert.True(window != IntPtr.Zero, "No transition window for a picked wallpaper.");
            var extended = 0;
            for (var tries = 0; tries < 50 && ((extended = GetWindowLong(window, -20)) & 0x8) == 0; tries++) await Task.Delay(10);
            Assert.True((extended & 0x8) != 0, "Not above the windows."); // WS_EX_TOPMOST
            Assert.True((extended & 0x20) != 0 && (extended & 0x08000000) != 0, "Takes clicks or focus."); // WS_EX_TRANSPARENT, WS_EX_NOACTIVATE
            Assert.True(await shown);
            while (picked.IsPlaying && looking.Elapsed.TotalSeconds < 15) await Task.Delay(20);
            Assert.Equal(IntPtr.Zero, FindWindow(null, WallpaperTransition.WindowTitle));
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// The whole pick, as it plays on screen: the switcher prepares the wallpaper being looked at, so its transition
    /// starts at once, and the zoom and the transition both keep up with the screen.
    /// </summary>
    [Fact]
    public void APickZoomsAndPlaysWithoutWaiting()
    {
        if (Environment.GetEnvironmentVariable("BELIE_DESKTOP_TESTS") != "1") return;
        var directory = Path.Combine(Path.GetTempPath(), "belie-pick-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var files = Enumerable.Range(0, 5).Select(index =>
            {
                var path = Path.Combine(directory, $"{index}.png");
                using var picture = new Bitmap(1920, 1080);
                using (var graphics = Graphics.FromImage(picture))
                using (var paint = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 1920, 1080), Color.FromArgb(40 * index, 90, 160), Color.FromArgb(20, 30 * index, 60), 35f))
                    graphics.FillRectangle(paint, 0, 0, 1920, 1080);
                picture.Save(path);
                return path;
            }).ToArray();
            string? failed = null;
            long shownAfter = -1;
            var zoom = (Frames: 0, Milliseconds: 0d, WorstGap: 0d);
            (int Frames, double Milliseconds) run = default;
            var thread = new Thread(() =>
            {
                try
                {
                    SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                    using var transition = new WallpaperTransition();
                    var options = new TransitionOptions(WallpaperTransitionStyle.Layers, 1.5);
                    var picked = Stopwatch.StartNew();
                    Task<bool>? change = null;
                    var profile = new WallpaperProfile { Name = "Pick" };
                    var switcher = new UI.WallpaperSwitcher(new AppSettings { SwitcherLayout = SwitcherLayout.Carousel }, new[] { profile }, profile, (id, path, inView) =>
                    {
                        picked.Restart();
                        change = transition.ChangeAsync(path, FitMode.Fill, options, () => Task.FromResult(true), inView);
                        new Thread(() =>
                        {
                            while (FindWindow(null, WallpaperTransition.WindowTitle) == IntPtr.Zero && picked.Elapsed.TotalSeconds < 5) Thread.Sleep(1);
                            shownAfter = picked.ElapsedMilliseconds;
                        }) { IsBackground = true }.Start();
                    }, System.Windows.Forms.Screen.PrimaryScreen!.Bounds, _ => files) { Ready = (_, path) => transition.Ready(path, FitMode.Fill, options) };
                    var frame = new System.Windows.Threading.DispatcherFrame();
                    switcher.Closed += (_, _) => frame.Continue = false;
                    _ = switcher.OpenAsync(files[0]);
                    // Looked at for a moment, as one is before it is picked.
                    var look = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                    look.Tick += (_, _) => { look.Stop(); switcher.Deck.MoveBy(1); };
                    var pick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.8) };
                    pick.Tick += (_, _) => { pick.Stop(); switcher.Deck.Choose(); };
                    look.Start(); pick.Start();
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                    zoom = UI.WallpaperSwitcher.LastZoom;
                    Assert.NotNull(change);
                    while ((!change.IsCompleted || transition.IsPlaying) && picked.Elapsed.TotalSeconds < 10) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(10); }
                    Assert.True(change.IsCompleted, "The change never finished.");
                    run = transition.LastRun;
                }
                catch (Exception ex) { failed = ex.ToString(); }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The pick did not finish.");
            Assert.Null(failed);
            _output.WriteLine($"transition window after {shownAfter} ms, transition {run.Frames * 1000 / run.Milliseconds:0} fps, zoom {zoom.Frames * 1000 / zoom.Milliseconds:0} fps (worst gap {zoom.WorstGap:0} ms)");
            Assert.InRange(shownAfter, 0, 200); // Prepared while it was looked at.
            Assert.True(zoom.Frames * 1000 / zoom.Milliseconds >= 90, "The zoom fell behind the screen.");
            Assert.True(run.Frames * 1000 / run.Milliseconds >= 90, "The transition fell behind the screen.");
        }
        finally { Directory.Delete(directory, true); }
    }
}
