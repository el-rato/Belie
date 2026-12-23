using System.Drawing;
using System.Security.Cryptography;
using System.Text;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Persistence;

namespace WallpaperProfiles.Engine;

/// <summary>
/// Tells the top bar when a wallpaper transition reaches it, so its colors change as the new picture arrives
/// at each part of the bar rather than as soon as the transition starts.
/// </summary>
/// <param name="Wallpaper">The picture the transition changes to.</param>
/// <param name="StartUtc">When the transition started playing.</param>
internal sealed record BarColorHandoff(string Wallpaper, DateTime StartUtc, BarColorHandoff.Display[] Displays)
{
    /// <param name="Top">When the new picture reaches each slice of the top edge, left to right, in milliseconds after the start.</param>
    /// <param name="Bottom">The same along the bottom edge.</param>
    /// <param name="Soft">How long each slice takes to change, in milliseconds.</param>
    internal sealed record Display(int X, int Y, int Width, int Height, double[] Top, double[] Bottom, double Soft)
    {
        public Rectangle Bounds => new(X, Y, Width, Height);
        /// <summary>When the last slice along either edge has finished changing.</summary>
        public double End => Math.Max(Top.DefaultIfEmpty().Max(), Bottom.DefaultIfEmpty().Max()) + Soft;
    }

    /// <summary>How many slices each edge is cut into.</summary>
    public const int Slices = 48;
    /// <summary>How far in from each edge the bar is taken to reach, in pixels.</summary>
    public const int Strip = 64;

    private static string Id => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppPaths.BaseDir.ToUpperInvariant())))[..16];
    public static string FilePath => System.IO.Path.Combine(AppPaths.BaseDir, "bar-colors.json");
    public static string EventName => @"Local\Belie.BarColors." + Id;

    /// <summary>Hands the transition over. It never holds the transition up.</summary>
    public static void Publish(BarColorHandoff handoff) => Task.Run(() =>
    {
        try
        {
            AtomicJsonFile.Write(FilePath, handoff);
            using var signal = LocalIpc.Event(EventResetMode.AutoReset, EventName);
            signal.Set();
        }
        catch (Exception ex) { Logger.Warn("The top bar could not be told about the wallpaper transition: " + ex.Message); }
    });

    public static BarColorHandoff? Read()
    {
        try { return File.Exists(FilePath) ? AtomicJsonFile.Read<BarColorHandoff>(FilePath) : null; }
        catch (Exception ex) { Logger.Warn("The wallpaper transition's handoff could not be read: " + ex.Message); return null; }
    }

    /// <summary>How long each slice of a <see cref="Wave"/> takes to change, as a share of the transition.</summary>
    public const float WaveSoft = .22f;

    /// <summary>
    /// A wave across the bar, left to right, for a transition with no cells of its own: it sets off a little after the start and
    /// is over well before the end, as the new picture settles.
    /// </summary>
    internal static float[] Wave() => Enumerable.Range(0, Slices).Select(slice => .08f + .55f * slice / (Slices - 1)).ToArray();

    /// <summary>When the cells along one edge change, slice by slice, as their average arrival.</summary>
    /// <param name="cell">The cell size in pixels.</param>
    internal static float[] Edge(TransitionField field, int cell, bool bottom)
    {
        var rows = Math.Clamp((Strip + cell - 1) / Math.Max(1, cell), 1, field.Rows);
        var result = new float[Slices];
        for (var slice = 0; slice < Slices; slice++)
        {
            var from = slice * field.Columns / Slices;
            var to = Math.Max(from + 1, (slice + 1) * field.Columns / Slices);
            double sum = 0; var count = 0;
            for (var row = 0; row < rows; row++)
            {
                var y = bottom ? field.Rows - 1 - row : row;
                for (var x = from; x < Math.Min(to, field.Columns); x++) { sum += field.Arrival[y * field.Columns + x]; count++; }
            }
            result[slice] = count == 0 ? 0 : (float)(sum / count);
        }
        return result;
    }
}
