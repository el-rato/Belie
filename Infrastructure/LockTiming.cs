using System.Diagnostics;

namespace WallpaperProfiles.Infrastructure;

/// <summary>
/// Times the way to the lock screen, step by step, and writes it to the log in one line. Each process keeps its own:
/// the app from the key press to the lock screen being started, the screensaver from its own start to its first frame.
/// </summary>
internal static class LockTiming
{
    private static readonly object Gate = new();
    private static readonly List<(string Step, double Ms)> Steps = new();
    private static long _from;
    private static string _label = "";

    /// <summary>Starts over, counting from now.</summary>
    public static void Start(string label)
    {
        lock (Gate) { Steps.Clear(); _from = Stopwatch.GetTimestamp(); _label = label; }
    }

    /// <summary>Starts over, counting from <paramref name="from"/>, a <see cref="Stopwatch.GetTimestamp"/>.</summary>
    public static void StartAt(long from, string label)
    {
        lock (Gate) { Steps.Clear(); _from = from; _label = label; }
    }

    /// <summary>Starts over, counting from when this process started, so the time Windows takes to start it counts too.</summary>
    public static void StartFromProcess(string label)
    {
        var now = Stopwatch.GetTimestamp();
        double sinceStart;
        try { sinceStart = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds; }
        catch { sinceStart = 0; }
        lock (Gate)
        {
            Steps.Clear(); _label = label;
            _from = now - (long)(sinceStart * Stopwatch.Frequency / 1000);
            Steps.Add(("main", sinceStart));
        }
    }

    public static void Mark(string step)
    {
        var ms = Stopwatch.GetElapsedTime(_from).TotalMilliseconds;
        lock (Gate) { if (_label.Length > 0) Steps.Add((step, ms)); }
    }

    /// <summary>Marks the last step and writes the line.</summary>
    public static void Done(string step)
    {
        Mark(step);
        string line;
        lock (Gate)
        {
            if (_label.Length == 0) return;
            line = $"Lock timing ({_label}): " + string.Join(", ", Steps.Select(s => $"{s.Step} {s.Ms:0}ms"));
            _label = "";
        }
        Logger.Info(line);
    }
}
