using System.Runtime.InteropServices;
using System.Windows.Threading;
using WallpaperProfiles.UI;

namespace WallpaperProfiles.Infrastructure;

/// <summary>
/// Says when a game or another full-screen app is in front, so Belie's keys can be handed back to it.
/// Windows gives registered keys to whoever registered them, so a game would never see them otherwise.
/// </summary>
internal sealed class GameGuard : IDisposable
{
    private readonly Func<bool> _enabled;
    private readonly Func<bool> _inGame;
    private readonly Action<bool> _changed;
    private readonly DispatcherTimer? _timer;
    private readonly NativeMethods.WinEventProc? _callback;
    private IntPtr _hook;

    /// <summary>Whether the keys are handed back right now.</summary>
    public bool Paused { get; private set; }

    /// <param name="enabled">Whether to step aside at all.</param>
    /// <param name="inGame">Whether a game or full-screen app is in front. Leave out to ask Windows.</param>
    /// <param name="changed">Told when <see cref="Paused"/> changes.</param>
    /// <param name="watch">Whether to follow the foreground window by itself; tests call <see cref="Check"/> instead.</param>
    public GameGuard(Func<bool> enabled, Action<bool> changed, Func<bool>? inGame = null, bool watch = true)
    {
        _enabled = enabled; _changed = changed; _inGame = inGame ?? GameInFront;
        if (!watch) return;
        // Switching windows is caught at once; a window going full screen in place is caught within a couple of seconds.
        _callback = (_, _, _, _, _, _, _) => Check();
        _hook = NativeMethods.SetWinEventHook(0x3, 0x3, IntPtr.Zero, _callback, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => Check();
        _timer.Start();
        Check();
    }

    /// <summary>
    /// The "Pause in games" setting, read from the app's settings file, for the bar, which runs apart from the app.
    /// The file is read again only when it has changed.
    /// </summary>
    internal static Func<bool> SettingIn(string settingsFile)
    {
        var store = new Persistence.SettingsStore(settingsFile);
        DateTime stamp = default;
        var enabled = true;
        return () =>
        {
            var now = File.Exists(settingsFile) ? File.GetLastWriteTimeUtc(settingsFile) : default;
            if (now != stamp) { stamp = now; enabled = store.Load().PauseKeysInGames; }
            return enabled;
        };
    }

    public void Check()
    {
        bool paused;
        try { paused = _enabled() && _inGame(); }
        catch (Exception ex) { Logger.Error("Checking for a full-screen app failed.", ex); paused = false; }
        if (paused == Paused) return;
        Paused = paused;
        Logger.Info(paused ? "A game or full-screen app is in front; shortcuts are paused." : "Shortcuts are back.");
        _changed(paused);
    }

    /// <summary>Whether the window in front is another app's that fills its monitor, or Windows says a game or presentation is running.</summary>
    internal static bool GameInFront()
    {
        var front = NativeMethods.GetForegroundWindow();
        if (front == IntPtr.Zero) return false;
        NativeMethods.GetWindowThreadProcessId(front, out var process);
        // Belie's own switcher and lock screen cover the screen too, and its keys must keep working there.
        if (TopBarWindow.IsBelie(process)) return false;
        if (SHQueryUserNotificationState(out var state) == 0 && state is Busy or Direct3DFullScreen or Presentation) return true;
        return GameScreen() != null;
    }

    /// <summary>The monitor that another app's window in front fills completely, or null when none does.</summary>
    internal static System.Drawing.Rectangle? GameScreen()
    {
        var front = NativeMethods.GetForegroundWindow();
        if (front == IntPtr.Zero) return null;
        NativeMethods.GetWindowThreadProcessId(front, out var process);
        if (TopBarWindow.IsBelie(process) || NativeMethods.IsIconic(front) || !NativeMethods.GetWindowRect(front, out var rect)) return null;
        var info = new NativeMethods.MONITORINFOEX { Size = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
        var monitor = NativeMethods.MonitorFromWindow(front, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info)) return null;
        var screen = System.Drawing.Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
        return TopBarWindow.IsFullscreenApp(NativeMethods.ClassName(front),
            System.Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom), screen) ? screen : null;
    }

    private const int Busy = 2, Direct3DFullScreen = 3, Presentation = 4;
    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);

    public void Dispose()
    {
        _timer?.Stop();
        if (_hook != IntPtr.Zero) { NativeMethods.UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
        GC.KeepAlive(_callback);
    }
}
