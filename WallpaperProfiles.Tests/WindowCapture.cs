using System.Drawing;
using System.Runtime.InteropServices;

namespace WallpaperProfiles.Tests;

/// <summary>
/// Takes a picture of one window as Windows composes it. PrintWindow cannot see windows whose content DirectComposition
/// shows, such as the transitions the graphics card draws, and Windows' capture API refuses tool windows; so the window
/// is lifted above the others for a moment, read off the screen and put back.
/// </summary>
internal static class WindowCapture
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    private const uint NoSize = 0x1, NoMove = 0x2, NoActivate = 0x10;
    private static readonly IntPtr Topmost = new(-1), NotTopmost = new(-2);

    public static Bitmap Take(IntPtr window)
    {
        GetWindowRect(window, out var rect);
        var above = GetWindow(window, 3 /* GW_HWNDPREV */);
        SetWindowPos(window, Topmost, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
        try
        {
            Thread.Sleep(60); // A couple of frames for Windows to compose it on top.
            var picture = new Bitmap(rect.Right - rect.Left, rect.Bottom - rect.Top);
            using var graphics = Graphics.FromImage(picture);
            graphics.CopyFromScreen(rect.Left, rect.Top, 0, 0, picture.Size);
            return picture;
        }
        finally
        {
            SetWindowPos(window, NotTopmost, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
            SetWindowPos(window, above, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
        }
    }
}
