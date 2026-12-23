using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using WallpaperProfiles.Infrastructure;

namespace WallpaperProfiles.Engine;

/// <summary>
/// A lock screen started ahead of time and kept waiting, so the keys bring it up at once. Started cold, the lock screen
/// is a new process that takes two to five seconds to load .NET, the app and the screen's code before it draws anything.
/// The waiting one has done all that already and only needs a signal. It is the same screensaver process as ever, so the
/// app goes on seeing the lock screen as another process, and it ends once it has been shown, or when the app ends.
/// </summary>
internal static class LockScreenStandby
{
    /// <summary>The switch after /s that starts the screensaver waiting, followed by the app's process id.</summary>
    public const string Argument = "--standby";

    /// <summary>Each data folder has its own, so a dev build never shows the installed app's lock screen.</summary>
    private static string Id => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppPaths.BaseDir.ToUpperInvariant())))[..16];

    /// <summary>Exists only while a warmed lock screen is waiting; setting it shows that one.</summary>
    public static string ShowEventName => @"Local\Belie.LockScreen.Show." + Id;

    /// <summary>Held by a waiting lock screen from its start, so there is never more than one.</summary>
    public static string MutexName => @"Local\Belie.LockScreen.Standby." + Id;

    /// <summary>Shows the waiting lock screen. False when none is ready, and the lock screen must be started cold.</summary>
    public static bool TryShow()
    {
        if (!EventWaitHandle.TryOpenExisting(ShowEventName, out var show)) return false;
        using (show) return show.Set();
    }

    /// <summary>Whether a lock screen is up right now, in any of Belie's processes.</summary>
    public static bool LockScreenUp()
    {
        if (!EventWaitHandle.TryOpenExisting(MemoryTrim.LockScreenSignal, out var signal)) return false;
        signal.Dispose();
        return true;
    }

    /// <summary>Reads "/s --standby 1234": the app's process id, which the waiting lock screen ends with.</summary>
    internal static bool TryReadParent(IReadOnlyList<string> args, out int parent)
    {
        parent = 0;
        var at = args.ToList().FindIndex(a => a.Equals(Argument, StringComparison.OrdinalIgnoreCase));
        return at >= 0 && at + 1 < args.Count && int.TryParse(args[at + 1], out parent) && parent > 0;
    }

    /// <summary>Starts a waiting lock screen for this process. Null when the screensaver copy of the app is missing.</summary>
    public static Process? Start()
    {
        var path = LockScreenSystem.ScreenSaverPath;
        if (!File.Exists(path)) return null;
        return Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, ArgumentList = { "/s", Argument, Environment.ProcessId.ToString() } });
    }
}
