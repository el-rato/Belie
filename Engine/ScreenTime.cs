using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Serialization;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Persistence;

namespace WallpaperProfiles.Engine;

/// <summary>One day of screen time: seconds in each hour, and in each app.</summary>
internal sealed class ScreenDay
{
    public int[] Hours { get; set; } = new int[24];
    /// <summary>Seconds by program name, such as "firefox".</summary>
    public Dictionary<string, int> Apps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [JsonIgnore] public int Total => Hours.Sum();
}

/// <summary>The screen time Belie has counted, day by day. Kept as a small file the bar reads too.</summary>
internal sealed class ScreenTimeLog
{
    /// <summary>A year and a little, enough for the calendar.</summary>
    public const int KeptDays = 400;

    public Dictionary<string, ScreenDay> Days { get; set; } = new();
    /// <summary>What each program calls itself, such as "Firefox" for "firefox".</summary>
    public Dictionary<string, string> Names { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static string DefaultFile => Path.Combine(AppPaths.BaseDir, "wellbeing", "screentime.json");

    public static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public ScreenDay? On(DateTime day) => Days.TryGetValue(Key(day), out var found) ? found : null;
    public int TotalOn(DateTime day) => On(day)?.Total ?? 0;
    public string NameOf(string app) => Names.TryGetValue(app, out var name) && name.Length > 0 ? name : app;

    /// <summary>The daily average over the week before <paramref name="today"/>, counting only days the computer was used.</summary>
    public double Average(DateTime today)
    {
        var totals = Enumerable.Range(1, 7).Select(back => TotalOn(today.Date.AddDays(-back))).Where(total => total > 0).ToArray();
        return totals.Length == 0 ? 0 : totals.Average();
    }

    public ScreenDay Day(DateTime day)
    {
        var key = Key(day);
        if (!Days.TryGetValue(key, out var found)) Days[key] = found = new ScreenDay();
        return found;
    }

    public static ScreenTimeLog Load(string? file = null)
    {
        file ??= DefaultFile;
        try
        {
            if (File.Exists(file) && AtomicJsonFile.Read<ScreenTimeLog>(file) is { } log) return log.Normalize(DateTime.Today);
        }
        catch (Exception ex) { Logger.Warn("Screen time could not be read: " + ex.Message); }
        return new ScreenTimeLog();
    }

    public void Save(string? file = null)
    {
        file ??= DefaultFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        AtomicJsonFile.Write(file, this);
    }

    internal ScreenTimeLog Normalize(DateTime today)
    {
        Days ??= new(); Names ??= new(StringComparer.OrdinalIgnoreCase);
        Names = new Dictionary<string, string>(Names, StringComparer.OrdinalIgnoreCase);
        var oldest = Key(today.AddDays(-KeptDays));
        foreach (var key in Days.Keys.ToList())
        {
            var day = Days[key];
            if (day == null || string.CompareOrdinal(key, oldest) < 0) { Days.Remove(key); continue; }
            if (day.Hours is not { Length: 24 }) day.Hours = (day.Hours ?? Array.Empty<int>()).Concat(new int[24]).Take(24).ToArray();
            day.Apps = new Dictionary<string, int>(day.Apps ?? new(), StringComparer.OrdinalIgnoreCase);
        }
        return this;
    }

    /// <summary>"3h 12m", or "12m" under an hour.</summary>
    public static string Duration(double seconds)
    {
        var minutes = (int)Math.Round(seconds / 60);
        return minutes < 60 ? $"{minutes}m" : minutes % 60 == 0 ? $"{minutes / 60}h" : $"{minutes / 60}h {minutes % 60}m";
    }
}

/// <summary>
/// Counts, once a second, which program is in front while someone is using the computer, as screen time.
/// It counts only while the bar shows screen time. Nothing leaves the computer: only program names and seconds are kept, never window titles.
/// </summary>
internal sealed class ScreenTimeTracker : IDisposable
{
    /// <summary>No keys or mouse for this long, and the time stops counting.</summary>
    internal static readonly TimeSpan Away = TimeSpan.FromMinutes(3);
    private const int SaveEvery = 15;

    private readonly string _file;
    private readonly Func<(bool On, int LimitMinutes)> _wanted;
    private (bool On, int LimitMinutes) _now;
    private readonly Action<int>? _limitReached;
    private readonly ScreenTimeLog _log;
    private readonly object _gate = new();
    private readonly System.Threading.Timer _timer;
    private (int Id, string Name) _last;
    private int _ticks, _unsaved;
    private string _warnedOn = "";
    private bool _disposed;

    /// <param name="wanted">Whether to count at all, and the daily limit in minutes (0 for none); asked every half minute.</param>
    /// <param name="limitReached">Told once a day when the limit is reached, with the limit in minutes.</param>
    public ScreenTimeTracker(Func<(bool On, int LimitMinutes)> wanted, Action<int>? limitReached = null, string? file = null)
    {
        _file = file ?? ScreenTimeLog.DefaultFile;
        _wanted = wanted; _limitReached = limitReached;
        _log = ScreenTimeLog.Load(_file);
        _now = Ask();
        // Reaching the limit before Belie started still counts as reached today.
        if (_now.LimitMinutes > 0 && _log.TotalOn(DateTime.Today) >= _now.LimitMinutes * 60) _warnedOn = ScreenTimeLog.Key(DateTime.Today);
        _timer = new System.Threading.Timer(_ => Tick(), null, 1000, 1000);
        Current = this;
    }

    /// <summary>The tracker of this app, if it runs here.</summary>
    internal static ScreenTimeTracker? Current { get; private set; }

    /// <summary>Forgets every day counted so far, in memory and on disk.</summary>
    public static void ForgetAll(string? file = null)
    {
        if (Current is { _disposed: false } tracker && (file == null || file == tracker._file))
            lock (tracker._gate)
            {
                tracker._log.Days.Clear(); tracker._log.Names.Clear(); tracker._unsaved = 0;
                tracker._log.Save(tracker._file);
                return;
            }
        File.Delete(file ?? ScreenTimeLog.DefaultFile);
    }

    private void Tick()
    {
        try
        {
            if (_disposed) return;
            if (_ticks % 30 == 0) _now = Ask();
            var app = _now.On ? InFront() : null;
            lock (_gate)
            {
                if (app != null)
                {
                    var now = DateTime.Now;
                    var day = _log.Day(now);
                    day.Hours[now.Hour]++;
                    day.Apps[app.Value.Key] = day.Apps.GetValueOrDefault(app.Value.Key) + 1;
                    if (!_log.Names.ContainsKey(app.Value.Key)) _log.Names[app.Value.Key] = app.Value.Name;
                    _unsaved++;
                }
                if (++_ticks % SaveEvery == 0 && _unsaved > 0) Flush();
                if (_ticks % 60 == 0) CheckLimit();
            }
        }
        catch (Exception ex) { Logger.Warn("Counting screen time failed: " + ex.Message); }
    }

    /// <summary>The program in front and what it calls itself, or null when nobody is using the computer.</summary>
    private (string Key, string Name)? InFront()
    {
        if (NativeMethods.GetIdleTime() > Away) return null;
        var window = NativeMethods.GetForegroundWindow();
        if (window == IntPtr.Zero) return null;
        _ = NativeMethods.GetWindowThreadProcessId(window, out var id);
        if (id == 0) return null;
        if (_last.Id != (int)id)
        {
            try
            {
                using var process = Process.GetProcessById((int)id);
                _last = ((int)id, process.ProcessName);
            }
            catch { return null; }
        }
        var key = _last.Name;
        // The lock screen and the sign-in screen are not screen time.
        if (key is "LockApp" or "LogonUI") return null;
        if (key == "explorer" && DesktopLayer.IsDesktopWindow(window)) return ("Desktop", "Desktop");
        return (key, _log.Names.TryGetValue(key, out var known) ? known : Describe((int)id, key));
    }

    /// <summary>A program's own name for itself, from its file, or its process name.</summary>
    private static string Describe(int id, string fallback)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            var path = process.MainModule?.FileName;
            var description = path == null ? null : FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            if (!string.IsNullOrEmpty(description) && description.Length <= 40) return description;
        }
        catch { } // Programs running as administrator do not tell.
        return fallback.Length > 0 ? char.ToUpperInvariant(fallback[0]) + fallback[1..] : fallback;
    }

    private void CheckLimit()
    {
        var limit = _now.On ? _now.LimitMinutes : 0;
        var today = ScreenTimeLog.Key(DateTime.Today);
        if (limit <= 0 || _warnedOn == today || _log.TotalOn(DateTime.Today) < limit * 60) return;
        _warnedOn = today;
        try { _limitReached?.Invoke(limit); } catch (Exception ex) { Logger.Warn("Telling of the screen time limit failed: " + ex.Message); }
    }

    private (bool, int) Ask()
    {
        try { return _wanted(); }
        catch (Exception ex) { Logger.Warn("Screen time settings could not be read: " + ex.Message); return (false, 0); }
    }

    private void Flush()
    {
        try
        {
            _log.Normalize(DateTime.Today);
            _log.Save(_file);
            _unsaved = 0;
        }
        catch (Exception ex) { Logger.Warn("Screen time could not be saved: " + ex.Message); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (Current == this) Current = null;
        _timer.Dispose();
        lock (_gate) if (_unsaved > 0) Flush();
    }
}
