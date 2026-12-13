using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;
using WallpaperProfiles.Infrastructure;

namespace WallpaperProfiles.Engine;

/// <summary>
/// Once the screen has been locked for a while, puts the person's apps into Windows' efficiency mode, the same one Task
/// Manager sets: the lowest priority, and Windows asked to run them slowly to save power. Nobody is there, so the laptop
/// can stay cool. Everything is put back as it was on unlock. Windows' own processes, Belie, and apps already in
/// efficiency mode are left alone. What was changed is written down, so a crash cannot leave apps slowed for good.
/// </summary>
internal static class AppEfficiency
{
    public static readonly TimeSpan After = TimeSpan.FromMinutes(10);

    internal sealed record Slowed(int Id, long Started, int Priority);

    private static readonly object Gate = new();
    private static List<Slowed> _slowed = new();
    private static bool _locked;
    private static string Record => Path.Combine(AppPaths.BaseDir, "efficiency-mode.json");

    /// <summary>Watches the lock and slows the apps after <see cref="After"/> while <paramref name="wanted"/> says so.</summary>
    public static void Start(Func<bool> wanted)
    {
        _ = Task.Run(RestoreLeftovers);
        var timer = new DispatcherTimer { Interval = After };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (wanted()) _ = Task.Run(SlowAll);
        };
        MemoryTrim.LockedChanged += locked =>
        {
            lock (Gate) _locked = locked;
            timer.Stop();
            if (locked) timer.Start();
            else _ = Task.Run(RestoreAll);
        };
    }

    /// <summary>Puts every app that may be slowed into efficiency mode.</summary>
    public static void SlowAll()
    {
        var session = Process.GetCurrentProcess().SessionId;
        var self = Environment.ProcessId;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var slowed = new List<Slowed>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (!Volatile.Read(ref _locked)) break; // Unlocked partway: no use slowing the rest.
                    if (process.SessionId != session || process.Id == self) continue;
                    if (Slow(process.Id, windows) is { } done) slowed.Add(done);
                }
                catch { } // It ended, or it is not ours to change.
            }
        }
        bool stillLocked;
        lock (Gate)
        {
            // An unlock that came while this ran found nothing to put back, so these are handed over only while
            // still locked; otherwise they are put back here and now.
            stillLocked = _locked;
            if (stillLocked)
            {
                _slowed.AddRange(slowed);
                Save(_slowed);
            }
        }
        if (stillLocked)
            Logger.Info($"Locked for {After.TotalMinutes:0} minutes: put {slowed.Count} apps into efficiency mode.");
        else
            Logger.Info($"Unlocked while slowing apps: put {slowed.Count(Restore)} of {slowed.Count} straight back.");
    }

    /// <summary>Takes every app this put into efficiency mode out again.</summary>
    public static void RestoreAll()
    {
        List<Slowed> slowed;
        lock (Gate) { slowed = _slowed; _slowed = new(); }
        if (slowed.Count == 0) return;
        var back = slowed.Count(Restore);
        lock (Gate) Save(_slowed);
        Logger.Info($"Unlocked: took {back} apps out of efficiency mode.");
    }

    private static void RestoreLeftovers()
    {
        try
        {
            if (!File.Exists(Record)) return;
            var left = JsonSerializer.Deserialize<List<Slowed>>(File.ReadAllText(Record)) ?? new();
            lock (Gate) _slowed.AddRange(left);
            // Left over from a Belie that ended without putting them back.
            RestoreAll();
        }
        catch (Exception ex) { Logger.Warn("Could not read which apps were left in efficiency mode: " + ex.Message); }
    }

    private static void Save(List<Slowed> slowed)
    {
        try
        {
            if (slowed.Count == 0) { File.Delete(Record); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(Record)!);
            File.WriteAllText(Record, JsonSerializer.Serialize(slowed));
        }
        catch (Exception ex) { Logger.Warn("Could not write down which apps are in efficiency mode: " + ex.Message); }
    }

    /// <summary>Whether an app may be slowed: not part of Windows, not Belie, and not already at the lowest priority.</summary>
    internal static bool MaySlow(string path, int priority, string windowsFolder)
    {
        if (string.IsNullOrEmpty(path)) return false;
        var folder = windowsFolder.TrimEnd('\\') + "\\";
        if (path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return false;
        if (Path.GetFileNameWithoutExtension(path).StartsWith("Belie", StringComparison.OrdinalIgnoreCase)) return false;
        return priority != IdlePriority;
    }

    /// <summary>Puts one process into efficiency mode. Null when it was left alone.</summary>
    internal static Slowed? Slow(int id, string windowsFolder)
    {
        var handle = OpenProcess(SetInformation | QueryLimited, false, id);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var path = ImagePath(handle);
            var priority = GetPriorityClass(handle);
            if (priority == 0 || !MaySlow(path, priority, windowsFolder)) return null;
            if (!Started(handle, out var started)) return null;
            if (!Throttle(handle, on: true)) return null;
            SetPriorityClass(handle, IdlePriority);
            return new Slowed(id, started, priority);
        }
        finally { CloseHandle(handle); }
    }

    /// <summary>Takes one process out of efficiency mode, if it is still the same process.</summary>
    internal static bool Restore(Slowed slowed)
    {
        var handle = OpenProcess(SetInformation | QueryLimited, false, slowed.Id);
        if (handle == IntPtr.Zero) return false;
        try
        {
            // The number may since belong to another process.
            if (!Started(handle, out var started) || started != slowed.Started) return false;
            Throttle(handle, on: false);
            // Left as it is if someone changed the priority meanwhile.
            if (GetPriorityClass(handle) == IdlePriority) SetPriorityClass(handle, slowed.Priority);
            return true;
        }
        finally { CloseHandle(handle); }
    }

    /// <summary>Whether Windows has been asked to run the process slowly, for tests.</summary>
    internal static bool Throttled(int id)
    {
        var handle = OpenProcess(QueryLimited, false, id);
        if (handle == IntPtr.Zero) return false;
        try
        {
            var state = new PowerThrottlingState { Version = 1 };
            return GetProcessInformation(handle, PowerThrottlingClass, ref state, Marshal.SizeOf<PowerThrottlingState>())
                && (state.ControlMask & ExecutionSpeed) != 0 && (state.StateMask & ExecutionSpeed) != 0;
        }
        finally { CloseHandle(handle); }
    }

    private static bool Throttle(IntPtr handle, bool on)
    {
        // Off hands the choice back to Windows, as it was before.
        var state = new PowerThrottlingState { Version = 1, ControlMask = on ? ExecutionSpeed : 0, StateMask = on ? ExecutionSpeed : 0 };
        return SetProcessInformation(handle, PowerThrottlingClass, ref state, Marshal.SizeOf<PowerThrottlingState>());
    }

    private static string ImagePath(IntPtr handle)
    {
        var buffer = new char[1024];
        var length = buffer.Length;
        return QueryFullProcessImageName(handle, 0, buffer, ref length) ? new string(buffer, 0, length) : "";
    }

    private static bool Started(IntPtr handle, out long started)
    {
        var ok = GetProcessTimes(handle, out started, out _, out _, out _);
        return ok;
    }

    private const uint SetInformation = 0x0200, QueryLimited = 0x1000, ExecutionSpeed = 1;
    private const int IdlePriority = 0x40, PowerThrottlingClass = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState { public uint Version, ControlMask, StateMask; }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern int GetPriorityClass(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern bool SetPriorityClass(IntPtr handle, int priority);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr handle, out long creation, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(IntPtr handle, int flags, char[] name, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessInformation(IntPtr handle, int infoClass, ref PowerThrottlingState info, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessInformation(IntPtr handle, int infoClass, ref PowerThrottlingState info, int size);
}
