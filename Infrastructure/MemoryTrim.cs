using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace WallpaperProfiles.Infrastructure;

internal static class MemoryTrim
{
    /// <summary>Held open by whichever process shows Belie's lock screen, for as long as it shows.</summary>
    public const string LockScreenSignal = @"Local\Belie.LockScreen.Up";

    private static readonly TimeSpan Again = TimeSpan.FromSeconds(30);
    private static bool _watching, _sessionLocked;

    /// <summary>True in the process that is showing the lock screen itself, which keeps what it needs to draw it.</summary>
    public static bool ShowingLockScreen { get; set; }

    /// <summary>Raised when the screen locks (true) or unlocks (false), as seen by <see cref="WhileLocked"/>.</summary>
    public static event Action<bool>? LockedChanged;

    /// <summary>Returns memory that was only needed to start or close something, once things are quiet.</summary>
    public static void Soon()
    {
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(15) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Collect();
        };
        timer.Start();
    }

    /// <summary>
    /// While the lock screen (Belie's or Windows') is up nobody sees this process, so it gives back what it holds: once
    /// as the screen comes up, and again every half minute while it stays, since timers and widgets keep touching memory.
    /// What it gave back comes in again as it is used after unlocking.
    /// </summary>
    public static void WhileLocked()
    {
        if (_watching) return;
        _watching = true;
        try
        {
            SystemEvents.SessionSwitch += (_, args) =>
            {
                if (args.Reason == SessionSwitchReason.SessionLock) _sessionLocked = true;
                else if (args.Reason == SessionSwitchReason.SessionUnlock) _sessionLocked = false;
            };
        }
        catch (Exception ex) { Logger.Warn("Belie cannot tell when Windows locks: " + ex.Message); }
        var was = false;
        var last = DateTime.MinValue;
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            var locked = Locked();
            if (locked && (!was || DateTime.UtcNow - last >= Again))
            {
                if (!was) Logger.Info("Locked: giving back memory until unlocked.");
                GiveBack();
                last = DateTime.UtcNow;
            }
            if (locked != was) LockedChanged?.Invoke(locked);
            was = locked;
        };
        timer.Start();
    }

    private static bool Locked() => _sessionLocked || ScreenSaverRunning() || (!ShowingLockScreen && LockScreenUp());

    private static bool LockScreenUp()
    {
        if (!EventWaitHandle.TryOpenExisting(LockScreenSignal, out var signal)) return false;
        signal.Dispose();
        return true;
    }

    private static bool ScreenSaverRunning() => SystemParametersInfo(GetScreenSaverRunning, 0, out var running, 0) && running;

    private static void Collect() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

    /// <summary>Gives back now what <see cref="WhileLocked"/> gives back while locked.</summary>
    public static void GiveBackNow() => GiveBack();

    /// <summary>Collects, then hands the pages this process is not using back to Windows.</summary>
    private static void GiveBack()
    {
        Collect();
        try { SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, -1, -1); }
        catch (Exception ex) { Logger.Warn("Giving back memory failed: " + ex.Message); }
    }

    private const uint GetScreenSaverRunning = 0x0072;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, out bool value, uint update);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, nint minimum, nint maximum);
}
