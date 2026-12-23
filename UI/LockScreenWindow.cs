using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using Brushes = System.Windows.Media.Brushes;
using WinForms = System.Windows.Forms;

namespace WallpaperProfiles.UI;
/// <summary>
/// One full screen window of the lock screen on each monitor. A key, click or real mouse movement is someone coming back:
/// that ends it, or, when Belie asks for the password, brings out the password field instead.
/// </summary>
internal sealed class LockScreenWindow : Window
{
    private readonly Func<bool> _back;
    private readonly long _opened = Environment.TickCount64;
    private bool _mayClose;

    /// <param name="back">Someone came back. Returns whether the key should go on to the password field.</param>
    public LockScreenWindow(UIElement content, System.Drawing.Rectangle bounds, Func<bool> back)
    {
        _back = back;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true;
        Background = Brushes.Black; Cursor = System.Windows.Input.Cursors.None; Title = "Belie lock screen";
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = bounds.Left; Top = bounds.Top; Width = bounds.Width; Height = bounds.Height;
        // A black cover over everything, for when the screen goes dark.
        var layers = _layers;
        layers.Children.Add(content);
        layers.Children.Add(_dark);
        Content = layers;
        SourceInitialized += (_, _) => SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x0040);
        PreviewKeyDown += (_, e) => { Activity?.Invoke(); if (!Back()) e.Handled = true; };
        // Only a key, or a click on the field, brings the desktop back. Moving the mouse shows the pointer, so it can be
        // used on the screen, and the pointer goes away again once the mouse is still.
        _hidePointer.Tick += (_, _) => { _hidePointer.Stop(); if (!_keepPointer) Cursor = System.Windows.Input.Cursors.None; };
        PreviewMouseMove += (_, e) =>
        {
            var at = e.GetPosition(this);
            var moved = _lastMouse is { } last && Math.Abs(at.X - last.X) + Math.Abs(at.Y - last.Y) > 3;
            _lastMouse = at;
            // Windows sends a mouse move or two as the screensaver opens.
            if (!moved || Environment.TickCount64 - _opened < 700) return;
            Activity?.Invoke();
            Cursor = null;
            _hidePointer.Stop(); _hidePointer.Start();
        };
        // Alt+F4 and the like must not close it while it asks for the password.
        Closing += (_, e) => { if (!_mayClose) e.Cancel = true; };
    }

    private readonly Grid _layers = new();

    /// <summary>
    /// Puts a new screen in place of <paramref name="old"/>: it fades in over it once its background is drawn, and the old
    /// one goes. In the dark, nobody is looking, so it is simply swapped.
    /// </summary>
    public async Task ReplaceAsync(LockScreenView old, LockScreenView fresh, bool dark)
    {
        fresh.Opacity = 0;
        _layers.Children.Insert(_layers.Children.IndexOf(old) + 1, fresh);
        await Task.WhenAny(fresh.Ready, Task.Delay(4000));
        void Gone() { old.Rest(); _layers.Children.Remove(old); }
        if (dark) { fresh.Opacity = 1; Gone(); return; }
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(900)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        fade.Completed += (_, _) => { fresh.BeginAnimation(OpacityProperty, null); fresh.Opacity = 1; Gone(); };
        fresh.BeginAnimation(OpacityProperty, fade);
    }

    private readonly System.Windows.Shapes.Rectangle _dark = new() { Fill = Brushes.Black, Opacity = 0, IsHitTestVisible = false };

    /// <summary>A key or a real mouse movement.</summary>
    public event Action? Activity;

    /// <summary>Fades to black, then calls <paramref name="dark"/> once nothing of the screen shows.</summary>
    public void GoDark(Action dark)
    {
        var fade = new DoubleAnimation(1, TimeSpan.FromMilliseconds(1500));
        fade.Completed += (_, _) =>
        {
            // Holding the end would keep the animation going; the cover is simply left black.
            if (_dark.Opacity < .99 && !ReferenceEquals(_fading, fade)) return;
            _dark.BeginAnimation(OpacityProperty, null);
            _dark.Opacity = 1;
            dark();
        };
        _fading = fade;
        _dark.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Takes the black away again.</summary>
    public void Light()
    {
        _fading = null;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
        fade.Completed += (_, _) => { if (_fading == null) { _dark.BeginAnimation(OpacityProperty, null); _dark.Opacity = 0; } };
        _dark.BeginAnimation(OpacityProperty, fade);
    }

    private DoubleAnimation? _fading;

    private readonly System.Windows.Threading.DispatcherTimer _hidePointer = new() { Interval = TimeSpan.FromSeconds(3) };
    private System.Windows.Point? _lastMouse;
    private bool _keepPointer;

    /// <summary>Shows the pointer for good, for the password field and its button.</summary>
    public void ShowPointer() { _keepPointer = true; Cursor = null; }

    public void CloseNow() { _mayClose = true; _hidePointer.Stop(); Close(); }

    /// <summary>A key the lock screen held back from Windows, which still counts as someone coming back.</summary>
    public void KeyHeld() { Activity?.Invoke(); Back(); }

    /// <summary>The field was clicked, which counts as a key.</summary>
    public void FieldClicked() => Back();

    private bool Back()
    {
        // Windows sends a mouse move or two as the screensaver opens; those are not someone coming back.
        if (Environment.TickCount64 - _opened < 700) return false;
        return _back();
    }

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    /// <summary>
    /// Shows the lock screen on every monitor and calls <paramref name="closed"/> once it fades away.
    /// The clock and its lines go on the main monitor; the others show the background alone.
    /// </summary>
    /// <param name="asksPassword">Belie's screen takes the password itself (the opt-in mode that does not lock Windows).</param>
    /// <param name="closed">Called once it is gone, with whether Windows should lock now and take over.</param>
    /// <summary>How long the lock screen waits, with nobody there, before it goes dark.</summary>
    internal static TimeSpan DarkAfter { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Where <see cref="ForgetOwnPassword"/> writes, so tests can use a folder of their own.</summary>
    internal static Persistence.LockScreenStore Store { get; set; } = Persistence.LockScreenStore.Default;

    /// <summary>
    /// The recovery code was used: the forgotten password and the code are removed, so the next lock asks for the Windows
    /// password, or none, until a new one is set.
    /// </summary>
    internal static void ForgetOwnPassword()
    {
        try
        {
            var saved = Store.Load();
            saved.OwnPassword = null;
            saved.RecoveryCode = null;
            Store.Save(saved);
            Logger.Info("The recovery code was used; Belie's own password was removed.");
        }
        catch (Exception ex) { Logger.Warn("The forgotten password could not be removed: " + ex.Message); }
    }

    /// <summary>
    /// Watches what the app writes down for the lock screen and hands on each new version, once writing has settled.
    /// The app writes it whenever the wallpaper changes. Null when it cannot be watched.
    /// </summary>
    internal static IDisposable? FollowWallpaper(string stateFile, Func<bool> wanted, Action<LockScreenState> changed)
    {
        try
        {
            var folder = Path.GetDirectoryName(stateFile)!;
            Directory.CreateDirectory(folder);
            var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            var settle = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                if (!wanted()) return;
                try { changed(new LockScreenStore(folder).LoadState()); }
                catch (Exception ex) { Logger.Warn("The lock screen could not read the new wallpaper: " + ex.Message); }
            };
            // The file is written by replacing it, which shows up as a rename, a new file or a change depending on the disk.
            var watcher = new FileSystemWatcher(folder, Path.GetFileName(stateFile)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            void Soon() => dispatcher.BeginInvoke(() => { settle.Stop(); settle.Start(); });
            watcher.Changed += (_, _) => Soon();
            watcher.Created += (_, _) => Soon();
            watcher.Renamed += (_, _) => Soon();
            watcher.EnableRaisingEvents = true;
            return new Following(watcher, settle);
        }
        catch (Exception ex)
        {
            Logger.Warn("The lock screen cannot follow wallpaper changes: " + ex.Message);
            return null;
        }
    }

    private sealed class Following(FileSystemWatcher watcher, System.Windows.Threading.DispatcherTimer settle) : IDisposable
    {
        public void Dispose() { watcher.Dispose(); settle.Stop(); }
    }

    public static IReadOnlyList<Window> ShowAll(LockScreenSettings settings, LockScreenState state, bool secure, Action<bool> closed, bool asksPassword = false)
    {
        var windows = new List<LockScreenWindow>();
        LockScreenView? main = null;
        KeyboardGuard? guard = null;
        IDisposable? following = null;
        var leaving = false;
        var idle = new System.Windows.Threading.DispatcherTimer { Interval = DarkAfter };
        // Belie's other processes give back their memory while this is up.
        var up = LocalIpc.Event(EventResetMode.ManualReset, MemoryTrim.LockScreenSignal);
        MemoryTrim.ShowingLockScreen = true;
        // Whatever is playing stops while the screen is up.
        var paused = settings.PauseMedia ? LockMedia.PauseAsync() : Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        // Calls and notifications ring silently; media sessions are paused above, but a ringtone is not one.
        var silenced = settings.MuteSounds ? LockSound.Start() : null;
        async void Finish(bool handOver)
        {
            // Always given back, even when Windows locks next: the mute would otherwise outlive this process.
            silenced?.Dispose();
            // It plays again only when you are back at the desktop, not behind Windows' own lock screen.
            MemoryTrim.ShowingLockScreen = false;
            up.Dispose();
            if (!secure && !handOver) await LockMedia.ResumeAsync(await paused);
            closed(handOver);
        }
        void Dismiss(bool handOver)
        {
            if (leaving) return;
            leaving = true;
            guard?.Dispose(); guard = null;
            following?.Dispose(); following = null;
            idle.Stop();
            var left = windows.Count;
            foreach (var window in windows)
            {
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
                fade.Completed += (_, _) => { window.CloseNow(); if (--left == 0) Finish(handOver); };
                window.BeginAnimation(OpacityProperty, fade);
            }
        }
        bool Back()
        {
            if (!asksPassword || main == null) { Dismiss(false); return false; }
            if (main.AskingPassword) return true;
            foreach (var window in windows) window.ShowPointer();
            windows[0].Activate();
            main.ShowPassword();
            return true;
        }
        var quiet = new LockScreenSettings
        {
            Background = settings.Background, Blur = settings.Blur, Dim = settings.Dim, AccentColor = settings.AccentColor,
            ShowWeather = false, ShowBattery = false, ShowNowPlaying = false, ShowHint = false, ClockSize = 0
        };
        // After a minute with nobody there the screen goes black and stops drawing, so the computer idles and stays cool.
        // A key or the mouse brings it back. Windows' own display and lock are not touched.
        var views = new List<LockScreenView>();
        var dark = false;
        idle.Tick += (_, _) =>
        {
            idle.Stop();
            if (leaving || dark) return;
            dark = true;
            Logger.Info("Lock screen went dark.");
            for (var i = 0; i < windows.Count; i++) { var view = views[i]; windows[i].GoDark(() => { if (dark) view.Rest(); }); }
        };
        void Active()
        {
            if (leaving) return;
            if (dark)
            {
                dark = false;
                foreach (var view in views) view.Wake();
                foreach (var window in windows) window.Light();
            }
            if (settings.GoDark) { idle.Stop(); idle.Start(); }
        }
        var screens = WinForms.Screen.AllScreens.OrderByDescending(screen => screen.Primary).ToList();
        LockScreenView Make(WinForms.Screen screen, LockScreenState now, bool recolor)
        {
            // Each screen keeps its own copy, as each changes its picture on its own when the wallpaper does.
            var own = new LockScreenState { Wallpaper = now.Wallpaper, Still = now.Still, Accent = now.Accent, Weather = now.Weather, Secure = now.Secure };
            var view = new LockScreenView(screen.Primary ? settings : quiet, own, live: true, secure, asksPassword && screen.Primary, backgroundOnly: !screen.Primary) { Recolor = recolor };
            if (screen.Primary)
            {
                main = view;
                view.Unlocked += () => Dismiss(false);
                view.Recovered += ForgetOwnPassword;
                // The other screens come into focus along with the main one.
                view.Unlocking += () => { foreach (var other in views) if (other != view) other.RevealBackground(); };
                view.HandOver += () => Dismiss(true);
            }
            if (dark) view.Rest();
            return view;
        }
        foreach (var screen in screens)
        {
            var view = Make(screen, state, recolor: false);
            var window = new LockScreenWindow(view, screen.Bounds, Back) { AllowsTransparency = false };
            if (screen.Primary) view.FieldClicked += window.FieldClicked;
            window.Activity += Active;
            windows.Add(window);
            views.Add(view);
            window.Show();
        }
        // The Windows key, Alt+Tab and the like would bring up the taskbar or Start over the screen. They are held back
        // always, and count as someone coming back, like any other key.
        guard = KeyboardGuard.Start(() => windows.FirstOrDefault()?.KeyHeld());
        // A slideshow or a profile change goes on while the screen is up; the screen follows it, so you never come back
        // to an older picture than the desktop has. A new wallpaper with another accent brings a new screen in its colors,
        // which fades in over the old one; while someone types the password it waits until they are done.
        var shownAccent = state.Accent;
        LockScreenState? recolorTo = null;
        var waitForField = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        void Recolor()
        {
            if (recolorTo is not { } now || leaving) { waitForField.Stop(); return; }
            if (main?.Busy == true) { waitForField.Start(); return; }
            waitForField.Stop();
            recolorTo = null;
            shownAccent = now.Accent;
            Logger.Info("Lock screen took the new wallpaper's colors.");
            for (var i = 0; i < views.Count; i++)
            {
                var old = views[i];
                var fresh = Make(screens[i], now, recolor: true);
                fresh.TakeOver(old);
                if (screens[i].Primary) fresh.FieldClicked += windows[i].FieldClicked;
                views[i] = fresh;
                _ = windows[i].ReplaceAsync(old, fresh, dark);
            }
        }
        waitForField.Tick += (_, _) => Recolor();
        following = FollowWallpaper(Store.StateFile, () => !leaving, now =>
        {
            // A chosen accent never changes; otherwise a new accent from the wallpaper is a new screen.
            var newColors = !HexColor.TryParse(settings.AccentColor, out _) && now.Accent.Length > 0
                && !string.Equals(now.Accent, recolorTo?.Accent ?? shownAccent, StringComparison.OrdinalIgnoreCase);
            if (newColors || recolorTo != null) { recolorTo = now; Recolor(); }
            // Until then (or with the same colors) the picture alone changes.
            if (recolorTo != null || !newColors) foreach (var view in views) _ = view.ChangeWallpaperAsync(now);
        });
        windows.FirstOrDefault()?.Activate();
        if (settings.GoDark) idle.Start();
        windows.FirstOrDefault()?.Activate();
        if (settings.GoDark) idle.Start();
        return windows;
    }

    /// <summary>
    /// Runs the screensaver: shows the lock screen and ends the process when it goes away. When Windows is to ask for the
    /// password it also locks the computer on the way out, in case Windows had not. In the opt-in mode Belie asks for the
    /// password itself, and Windows locks only when Belie hands over to it.
    /// </summary>
    public static void RunScreenSaver(System.Windows.Application app, IReadOnlyList<string> args)
    {
        if (LockScreenStandby.TryReadParent(args, out var parent)) Wait(app, parent);
        else Show(app);
    }

    private static void Show(System.Windows.Application app)
    {
        var store = LockScreenStore.Default;
        var settings = store.Load();
        var state = store.LoadState();
        // Decided from the settings, which hold the password check's answer; the state may still be from before that check.
        // Settings that are missing or turned off say nothing about locking, so this locks nothing; Windows still does
        // what its own screensaver setting says.
        var secure = settings.Enabled && Coordination.LockScreenService.Secure(settings);
        var asks = settings.Enabled && Coordination.LockScreenService.AsksPassword(settings);
        Logger.Info($"Lock screen shown as the screensaver ({(asks ? "asks for the password" : secure ? "Windows locks after it" : "no lock")}).");
        LockTiming.Mark("settings");
        var windows = ShowAll(settings, state, secure, handOver =>
        {
            if (secure || handOver) LockScreenSystem.Lock();
            app.Shutdown();
        }, asks);
        LockTiming.Mark("shown");
        if (windows.FirstOrDefault() is LockScreenWindow first)
        {
            first.ContentRendered += (_, _) => LockTiming.Mark("first frame");
            if (first.Content is Grid { Children.Count: > 0 } layers && layers.Children[0] is LockScreenView view)
                _ = view.Ready.ContinueWith(_ => LockTiming.Done("background"), TaskScheduler.FromCurrentSynchronizationContext());
        }
    }

    /// <summary>Held for as long as this process is the one waiting lock screen.</summary>
    private static Mutex? _waiting;

    /// <summary>
    /// Started ahead of time by the app (see <see cref="LockScreenStandby"/>): gets everything the lock screen needs
    /// loaded and its code run once, out of sight, then waits for the signal and shows it at once. It ends without showing
    /// anything when the app ends, and once shown it is like any other lock screen.
    /// </summary>
    private static void Wait(System.Windows.Application app, int parent)
    {
        _waiting = LocalIpc.Mutex(true, LockScreenStandby.MutexName, out var first);
        System.Diagnostics.Process? owner = null;
        try { owner = System.Diagnostics.Process.GetProcessById(parent); }
        catch (ArgumentException) { first = false; }
        // Another one is already waiting, or the app is gone: an exit the app counts as a failure, so it does not start this again and again.
        if (!first || owner == null) { _waiting.Dispose(); _waiting = null; app.Shutdown(2); return; }
        var self = System.Diagnostics.Process.GetCurrentProcess();
        // Getting ready is no hurry: whatever the person is doing comes first.
        try { self.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; } catch (Exception) { }
        // It may wait for days, and drawing itself once to get ready would otherwise keep the graphics card all that time.
        GraphicsRelease.Start();
        var dispatcher = app.Dispatcher;
        var shown = false;
        _ = owner.WaitForExitAsync().ContinueWith(_ => dispatcher.BeginInvoke(() => { if (!shown) app.Shutdown(); }), TaskScheduler.Default);
        dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, async () =>
        {
            await WarmAsync();
            LockTiming.Done("warm");
            MemoryTrim.GiveBackNow();
            if (owner.HasExited) { app.Shutdown(); return; }
            // Waiting takes no time at all, so from here it runs as anything else does: held back at low priority, it
            // could wait behind whatever else is busy when the keys are pressed.
            try { self.PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal; } catch (Exception) { }
            var show = LocalIpc.Event(EventResetMode.AutoReset, LockScreenStandby.ShowEventName);
            // A thread of its own does nothing but wait, and is first in line when the signal comes.
            var waiter = new Thread(() =>
            {
                try { show.WaitOne(); } catch (ObjectDisposedException) { return; }
                var woke = System.Diagnostics.Stopwatch.GetTimestamp();
                var wokeAt = DateTime.Now;
                dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, () =>
                {
                    if (shown) return;
                    shown = true;
                    LockTiming.StartAt(woke, $"standby, signal seen {wokeAt:HH:mm:ss.fff}");
                    LockTiming.Mark("ui thread");
                    Show(app);
                    // Only now: a second press in the meantime finds it still there and does nothing, rather than start another.
                    show.Dispose();
                });
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Lock screen signal" };
            waiter.Start();
            Logger.Info("Lock screen ready and waiting for its keys.");
            // What getting ready touched comes back in bit by bit; once it has settled it is given back again.
            var settled = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            settled.Tick += (_, _) => { settled.Stop(); if (!shown) MemoryTrim.GiveBackNow(); };
            settled.Start();
        });
    }

    /// <summary>
    /// Lays out and draws the lock screen once in a window off every screen, so the code that does it is compiled before
    /// it is needed. That is most of the time a lock screen takes to come up the first time in a process.
    /// </summary>
    private static async Task WarmAsync()
    {
        try
        {
            var store = LockScreenStore.Default;
            var settings = store.Load();
            // Moving, as it will be shown, so the code of its animations is ready too; but a video is not started for this.
            if (settings.Background == LockBackground.Live) settings.Background = LockBackground.Blurred;
            var bounds = (WinForms.Screen.PrimaryScreen ?? WinForms.Screen.AllScreens[0]).Bounds;
            var view = new LockScreenView(settings, store.LoadState(), live: true, secure: false, Coordination.LockScreenService.AsksPassword(settings));
            var window = new Window
            {
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -32000, Top = -32000, Width = bounds.Width, Height = bounds.Height,
                Title = "Belie lock screen (getting ready)", Content = view
            };
            window.Show();
            await Task.WhenAny(view.Ready, Task.Delay(5000));
            window.Close();
        }
        catch (Exception ex) { Logger.Warn("Getting the lock screen ready failed: " + ex.Message); }
        // The picture is drawn again when shown, since the wallpaper may change before then; until then it would only take memory.
        LockScreenView.ForgetDrawn();
    }
}

/// <summary>
/// Holds back the keys that would bring up the taskbar, Start or another window over the lock screen: the Windows key,
/// Alt+Tab, Alt+Esc, Ctrl+Esc and Alt+F4. Ctrl+Alt+Del belongs to Windows and cannot be held back, which is why this mode is not a real lock.
/// </summary>
internal sealed class KeyboardGuard : IDisposable
{
    private const int KeyboardLowLevel = 13, KeyDown = 0x0100, SystemKeyDown = 0x0104;
    private const int Tab = 0x09, Escape = 0x1B, F4 = 0x73, LeftWin = 0x5B, RightWin = 0x5C, Control = 0x11;
    private readonly HookProc _proc;
    private readonly Action? _held;
    private IntPtr _hook;

    private KeyboardGuard(Action? held)
    {
        _held = held;
        _proc = Filter;
        _hook = SetWindowsHookEx(KeyboardLowLevel, _proc, GetModuleHandle(null), 0);
    }

    /// <param name="held">Called, a moment later, when a key is held back.</param>
    public static KeyboardGuard? Start(Action? held = null)
    {
        var guard = new KeyboardGuard(held);
        if (guard._hook != IntPtr.Zero) return guard;
        Logger.Warn("The lock screen could not hold back the Windows key.");
        return null;
    }

    internal static bool Blocks(int key, bool alt, bool control) => key switch
    {
        LeftWin or RightWin => true,
        Tab or F4 => alt,
        Escape => alt || control,
        _ => false
    };

    private IntPtr Filter(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && (message == KeyDown || message == SystemKeyDown || message == KeyDown + 1 || message == SystemKeyDown + 1))
        {
            var key = Marshal.ReadInt32(data);
            var flags = Marshal.ReadInt32(data, 8);
            var alt = (flags & 0x20) != 0;
            var control = (GetAsyncKeyState(Control) & 0x8000) != 0;
            if (Blocks(key, alt, control))
            {
                // Not from inside the hook, which must return quickly.
                if (_held != null && (message == KeyDown || message == SystemKeyDown))
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(_held);
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_hook, code, message, data);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int hook, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}

