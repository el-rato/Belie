using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine;

/// <summary>
/// The pictures behind the lock screen: the wallpaper blurred, darkened and tinted, drawn once. Belie's own lock screen
/// shows it, and Windows gets the same one for its lock screen so that one gives way to the other without a jump.
/// </summary>
internal static class LockImage
{
    /// <summary>Draws the background at the given size. Blur 0 leaves the picture sharp.</summary>
    public static Bitmap Render(Image source, Size size, double blur, double dim, System.Windows.Media.Color? accent)
    {
        var result = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
        using var graphics = Graphics.FromImage(result);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var whole = new Rectangle(Point.Empty, size);
        var place = WallpaperTransition.Place(source.Size, FitMode.Fill, whole, whole);
        blur = Math.Clamp(blur, 0, 1);
        if (blur <= .01) graphics.DrawImage(source, place);
        else
        {
            // Shrinking and growing again, twice, is a smooth blur that costs almost nothing.
            var factor = 1 + blur * 47;
            var small = new Size(Math.Max(2, (int)(size.Width / factor)), Math.Max(2, (int)(size.Height / factor)));
            using var tiny = new Bitmap(small.Width, small.Height, PixelFormat.Format32bppRgb);
            using (var down = Graphics.FromImage(tiny))
            {
                down.InterpolationMode = InterpolationMode.HighQualityBilinear;
                var inner = new Rectangle(Point.Empty, small);
                down.DrawImage(source, WallpaperTransition.Place(source.Size, FitMode.Fill, inner, inner));
            }
            using var middle = new Bitmap(Math.Max(4, small.Width * 3), Math.Max(4, small.Height * 3), PixelFormat.Format32bppRgb);
            using (var up = Graphics.FromImage(middle))
            {
                up.InterpolationMode = InterpolationMode.HighQualityBilinear;
                up.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // Drawing a little larger hides the soft rim that scaling leaves at the edges.
                up.DrawImage(tiny, new Rectangle(-2, -2, middle.Width + 4, middle.Height + 4));
            }
            graphics.DrawImage(middle, new Rectangle(-4, -4, size.Width + 8, size.Height + 8));
        }
        if (accent is { } tint)
        {
            // A wash of the accent from below, the way hyprlock themes color the whole screen.
            using var wash = new LinearGradientBrush(whole, Color.FromArgb(0, tint.R, tint.G, tint.B), Color.FromArgb(46, tint.R, tint.G, tint.B), 90f);
            graphics.FillRectangle(wash, whole);
        }
        if (dim > 0)
        {
            using var shade = new SolidBrush(Color.FromArgb((int)(Math.Clamp(dim, 0, .95) * 255), 6, 7, 10));
            graphics.FillRectangle(shade, whole);
        }
        return result;
    }

    /// <summary>Reads a picture, or the first frame of a video or GIF. Null when it cannot be read.</summary>
    public static Image? Open(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            if (WallpaperEngine.IsVideoFile(path))
            {
                if (UI.VideoFrameGrabber.GrabFrame(path, 1920) is not System.Windows.Media.Imaging.BitmapSource frame) return null;
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
                var memory = new MemoryStream();
                encoder.Save(memory);
                memory.Position = 0;
                return Image.FromStream(memory);
            }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var image = Image.FromStream(stream, false, false);
            // A copy, so the file is not held open.
            return new Bitmap(image);
        }
        catch (Exception ex)
        {
            Logger.Warn($"The lock screen could not read '{Path.GetFileName(path)}': {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Draws the background for a wallpaper and saves it. Two names take turns, because Windows keeps a copy of its lock
    /// screen picture by name and might not notice a new one under the old name.
    /// </summary>
    public static string? Save(string wallpaper, LockScreenSettings settings, System.Windows.Media.Color? accent, Size size, string folder)
    {
        using var source = Open(wallpaper);
        if (source == null) return null;
        using var picture = Render(source, size, settings.Background == LockBackground.Blurred ? settings.Blur : 0, settings.Dim, accent);
        Directory.CreateDirectory(folder);
        var names = new[] { "lockscreen-a.jpg", "lockscreen-b.jpg" };
        var older = names.Select(name => Path.Combine(folder, name)).OrderBy(path => File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue).First();
        var jpeg = ImageCodecInfo.GetImageEncoders().First(codec => codec.FormatID == ImageFormat.Jpeg.Guid);
        using var quality = new EncoderParameters(1) { Param = { [0] = new EncoderParameter(Encoder.Quality, 92L) } };
        picture.Save(older, jpeg, quality);
        return older;
    }

    /// <summary>Gives Windows the picture for its lock screen. This replaces Windows Spotlight there.</summary>
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>
    /// Gives Windows its lock screen picture. Windows turns a call away while it is still taking the last one,
    /// often with no message, so calls wait their turn and a refused one is tried again a little later.
    /// </summary>
    public static async Task<bool> SetWindowsLockScreenAsync(string path)
    {
        await OneAtATime.WaitAsync();
        try
        {
            Exception? last = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0) await Task.Delay(TimeSpan.FromSeconds(2 * attempt));
                try
                {
                    var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
                    if (Windows.System.UserProfile.UserProfilePersonalizationSettings.IsSupported()
                        && await Windows.System.UserProfile.UserProfilePersonalizationSettings.Current.TrySetLockScreenImageAsync(file))
                        return true;
                    await Windows.System.UserProfile.LockScreen.SetImageFileAsync(file);
                    return true;
                }
                catch (Exception ex) { last = ex; }
            }
            var why = last!.Message.Trim().Length > 0 ? last.Message.Trim() : last.GetType().Name;
            Logger.Warn($"Windows did not take the lock screen picture: {why} (0x{last.HResult:X8})");
            return false;
        }
        finally { OneAtATime.Release(); }
    }
}
