using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Windows.Media.Editing;
using Windows.Storage;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using Xunit;

namespace WallpaperProfiles.Tests;

/// <summary>
/// Plays a real video through the graphics card, in a small window of its own and behind the desktop icons. It needs a
/// screen and a graphics card, so it runs only when BELIE_DESKTOP_TESTS is set to 1. The clip is made on the spot, and
/// the wallpaper setting is not touched.
/// </summary>
public sealed class LiveVideoDesktopTests
{
    [Fact]
    [Trait("Category", "Desktop")]
    public async Task AVideoPlaysPausesAndFollowsItsWindow()
    {
        if (Environment.GetEnvironmentVariable("BELIE_DESKTOP_TESTS") != "1") return;
        var directory = Path.Combine(Path.GetTempPath(), "belie-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var clip = await MakeClip(directory);
            Exception? failure = null;
            var thread = new Thread(() => { try { Play(clip); } catch (Exception ex) { failure = ex; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            await Task.Run(thread.Join);
            if (failure != null) throw new Xunit.Sdk.XunitException(failure.ToString());
        }
        finally { try { Directory.Delete(directory, true); } catch (IOException) { } }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr FindWindow(string? type, string? name);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? type, string? name);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);

    /// <summary>The windows inside Progman from the top down, and whether each belongs to this process.</summary>
    private static List<(IntPtr Window, bool Ours)> OnTheDesktop()
    {
        var progman = FindWindow("Progman", null);
        var found = new List<(IntPtr, bool)>();
        for (var child = FindWindowEx(progman, IntPtr.Zero, null, null); child != IntPtr.Zero; child = FindWindowEx(progman, child, null, null))
        {
            GetWindowThreadProcessId(child, out var process);
            found.Add((child, process == Environment.ProcessId));
        }
        return found;
    }

    /// <summary>On Windows 11 24H2 and later the video goes between the icons and Windows' own wallpaper, and leaves nothing behind.</summary>
    [Fact]
    [Trait("Category", "Desktop")]
    public async Task AVideoSitsBehindTheDesktopIcons()
    {
        if (Environment.GetEnvironmentVariable("BELIE_DESKTOP_TESTS") != "1") return;
        var progman = FindWindow("Progman", null);
        var icons = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (icons == IntPtr.Zero || (GetWindowLong(progman, -20) & 0x00200000) == 0) return; // An older desktop, attached another way.
        var directory = Path.Combine(Path.GetTempPath(), "belie-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using (var surface = new LiveWallpaperSurface(await MakeClip(directory), FitMode.Fill, muted: true, onClosed: null))
            {
                Assert.True(surface.Show(), "The video did not attach to the desktop.");
                await Task.Delay(1000);
                Assert.False(surface.ExitedHandle.WaitOne(0), "The video closed by itself.");
                var stack = OnTheDesktop();
                var ours = stack.FindIndex(entry => entry.Ours);
                Assert.True(ours > stack.FindIndex(entry => entry.Window == icons), "The video is not below the icons.");
                var wallpaper = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
                if (wallpaper != IntPtr.Zero) Assert.True(ours < stack.FindIndex(entry => entry.Window == wallpaper), "Windows' own wallpaper hides the video.");
                surface.Dispose();
                Assert.True(surface.ExitedHandle.WaitOne(5000), "The video did not close.");
            }
            Assert.DoesNotContain(OnTheDesktop(), entry => entry.Ours);
        }
        finally { try { Directory.Delete(directory, true); } catch (IOException) { } }
    }

    private static async Task<string> MakeClip(string directory)
    {
        var composition = new MediaComposition();
        composition.Clips.Add(MediaClip.CreateFromColor(Windows.UI.Color.FromArgb(255, 220, 30, 30), TimeSpan.FromSeconds(2)));
        var folder = await StorageFolder.GetFolderFromPathAsync(directory);
        var file = await folder.CreateFileAsync("clip.mp4");
        var profile = Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp4(Windows.Media.MediaProperties.VideoEncodingQuality.Vga);
        var reason = await composition.RenderToFileAsync(file, MediaTrimmingPreference.Precise, profile);
        Assert.Equal(Windows.Media.Transcoding.TranscodeFailureReason.None, reason);
        return file.Path;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    private static void Play(string clip)
    {
        SetThreadDpiAwarenessContext(new IntPtr(-4)); // Per monitor, as the app is: otherwise a scaled screen shifts the pictures taken.
        using var form = new Form
        {
            FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, TopMost = true,
            StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(40, 120, 320, 240)
        };
        form.Show();
        string? failed = null;
        using var renderer = GpuVideoRenderer.Start(form.Handle, 320, 240, clip, FitMode.Fill, muted: true, (reason, _) => failed = reason);
        Assert.NotNull(renderer);
        long Frames() => Interlocked.Read(ref renderer.FramesPresented);
        void Wait(Func<bool> until, string what)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!until())
            {
                Assert.True(failed == null, failed);
                Assert.True(clock.Elapsed.TotalSeconds < 10, what);
                Application.DoEvents(); Thread.Sleep(5);
            }
        }
        void Rest(int milliseconds) { var clock = System.Diagnostics.Stopwatch.StartNew(); while (clock.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); Thread.Sleep(5); } }

        // Longer than the clip, so it has started over at least once.
        Wait(() => Frames() > 80, "The video did not keep playing past its end.");
        AssertRed(form, new Size(320, 240));

        renderer.Pause(); Rest(300);
        var paused = Frames(); Rest(500);
        Assert.Equal(paused, Frames());

        // A display change while nobody sees it: it carries on at the new size.
        form.Size = new Size(480, 360); renderer.Resize(480, 360);
        renderer.Resume();
        Wait(() => Frames() > paused + 10, "The video did not carry on after a pause.");
        AssertRed(form, new Size(480, 360));
        Assert.Null(failed);
    }

    /// <summary>
    /// The clip's color in the middle and near each corner, so it fills the window. The picture is read off a screen someone
    /// may be using, where another window can be in front for a moment, so it gets a few looks.
    /// </summary>
    private static void AssertRed(Form form, Size size)
    {
        var wrong = "";
        for (var look = 0; look < 4; look++)
        {
            if (look > 0) Thread.Sleep(250);
            using var picture = WindowCapture.Take(form.Handle);
            Assert.Equal(size, picture.Size);
            wrong = string.Join("; ", new[] { (.5, .5), (.04, .04), (.96, .04), (.04, .96), (.96, .96) }
                .Select(at => (At: at, Color: picture.GetPixel((int)(size.Width * at.Item1), (int)(size.Height * at.Item2))))
                .Where(seen => seen.Color.R <= 150 || seen.Color.G >= 90 || seen.Color.B >= 90)
                .Select(seen => $"{seen.Color} at {seen.At}"));
            if (wrong.Length == 0) return;
        }
        Assert.Fail("Not the clip's color: " + wrong);
    }
}
