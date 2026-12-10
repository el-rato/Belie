using Color = System.Windows.Media.Color;

namespace WallpaperProfiles.Engine;

/// <summary>
/// The lock screen's accent: the hue the wallpaper has most of, made bright enough to glow. A dark or muted wallpaper
/// still has a color somewhere, and that is the one that is wanted, not its grey average.
/// </summary>
internal static class LockAccent
{
    /// <summary>For a picture with no color at all, such as a black and white photo: silver, not a color it does not have.</summary>
    public static readonly Color Fallback = Color.FromRgb(0xC9, 0xCE, 0xD8);

    /// <param name="pixels">0xRRGGBB samples of the picture.</param>
    public static Color From(int[] pixels)
    {
        const int Buckets = 24;
        var weight = new double[Buckets];
        var red = new double[Buckets]; var green = new double[Buckets]; var blue = new double[Buckets];
        foreach (var pixel in pixels)
        {
            var color = Color.FromRgb((byte)(pixel >> 16 & 255), (byte)(pixel >> 8 & 255), (byte)(pixel & 255));
            var (h, s, l) = ToHsl(color);
            // Near black, near white and grey pixels say nothing about the picture's color.
            if (s < .18 || l < .08 || l > .92) continue;
            var bucket = (int)(h / 360 * Buckets) % Buckets;
            var count = s * (1 - Math.Abs(l - .5) * 1.4);
            weight[bucket] += count;
            red[bucket] += color.R * count; green[bucket] += color.G * count; blue[bucket] += color.B * count;
        }
        // Neighbouring buckets count together, so one hue split across two still wins.
        var best = -1; var bestWeight = 0d;
        for (var i = 0; i < Buckets; i++)
        {
            var around = weight[i] + .5 * (weight[(i + 1) % Buckets] + weight[(i + Buckets - 1) % Buckets]);
            if (around > bestWeight) { bestWeight = around; best = i; }
        }
        // A few stray colored pixels on a grey picture are not enough.
        if (best < 0 || bestWeight < pixels.Length * .004) return Fallback;
        var found = Color.FromRgb((byte)(red[best] / weight[best]), (byte)(green[best] / weight[best]), (byte)(blue[best] / weight[best]));
        var (hue, saturation, _) = ToHsl(found);
        return FromHsl(hue, Math.Clamp(saturation * 1.4, .5, .85), .68);
    }

    internal static (double H, double S, double L) ToHsl(Color c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2;
        if (max == min) return (0, 0, l);
        var d = max - min;
        var s = l > .5 ? d / (2 - max - min) : d / (max + min);
        var h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60, s, l);
    }

    internal static Color FromHsl(double h, double s, double l)
    {
        double Channel(double t)
        {
            var q = l < .5 ? l * (1 + s) : l + s - l * s; var p = 2 * l - q;
            t = (t + 1) % 1;
            return t < 1 / 6d ? p + (q - p) * 6 * t : t < .5 ? q : t < 2 / 3d ? p + (q - p) * (2 / 3d - t) * 6 : p;
        }
        var hue = h / 360;
        return Color.FromRgb((byte)Math.Round(Channel(hue + 1 / 3d) * 255), (byte)Math.Round(Channel(hue) * 255), (byte)Math.Round(Channel(hue - 1 / 3d) * 255));
    }
}
