using System.Text;
using System.Windows.Input;
using System.Windows.Threading;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using WallpaperProfiles.UI;
using WallpaperProfiles.Workspaces;

namespace WallpaperProfiles.Engine;

/// <param name="ProfileId">The workspace's profile, or empty.</param>
/// <param name="Shortcut">The keys that opened it, when keys did.</param>
/// <param name="OnlyWithShortcut">Nothing is to be applied unless those keys are also a profile's.</param>
internal sealed record WorkspaceProfileRequest(Guid ProfileId, string Shortcut = "", bool OnlyWithShortcut = false);
internal sealed record WorkspaceCommand(int Workspace);

/// <summary>Owns the top bars and workspaces, either of which can be off. Runs outside the tray app, alongside the desktop widgets.</summary>
internal sealed class TopBarHost : IWorkspaceTransition, IDisposable
{
    private readonly TopBarStore _store;
    private readonly Action _exit;
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _stop, _changed, _command, _closed;
    private readonly RegisteredWaitHandle _stopWait, _changeWait, _commandWait;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _syncDelay = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly IWindowSystem _system;
    private readonly NativeWindowFrames _frames = new();
    private readonly Dictionary<string, SceneOverlay> _scenes = new();
    private readonly DispatcherTimer _titleDelay = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private WorkspaceProfileRequest? _waitingProfile;
    private bool _reading;
    private long _lastSync;
    private readonly Dictionary<string, TopBarWindow> _windows = new();
    private readonly SystemReadings _readings = new();
    private readonly WindowsNowPlayingSource _media = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly WindowEvents _events;
    private readonly WorkspaceKeys _keys;
    private readonly GameGuard? _games;
    private readonly BarScripts _scripts = new();
    private readonly FileSystemWatcher? _files;
    private readonly DispatcherTimer _reload = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool _openingByKey;
    private WorkspaceManager? _workspaces;
    private TopBarSettings _settings;
    private NowPlayingState? _playing;
    private WallpaperColors? _colors;
    private string _colorsKey = "", _read = "";
    private readonly EventWaitHandle _handoff;
    private readonly RegisteredWaitHandle _handoffWait;
    private long _handoffStamp;
    private bool _readingMedia;
    private int _ticks;
    private bool _disposed;

    internal WorkspaceManager? Workspaces => _workspaces;
    internal IReadOnlyCollection<TopBarWindow> Windows => _windows.Values;
    internal SceneOverlay? Scene(string monitor) => _scenes.GetValueOrDefault(monitor);

    public TopBarHost(string file, Action exit, Func<DesktopWindow, bool>? only = null, Func<IProfileHotkeys>? hotkeys = null, bool guard = true,
        bool watchGames = true)
    {
        _store = new TopBarStore(file);
        _exit = exit;
        _keys = new WorkspaceKeys(hotkeys ?? (() => new NativeProfileHotkeys()), OpenByKey, SendWindow);
        // Games get Alt and a number while they are in front, as they do the app's own shortcuts.
        if (watchGames) _games = new GameGuard(GameGuard.SettingIn(AppPaths.SettingsFile), _keys.Pause);
        _mutex = LocalIpc.Mutex(true, TopBarProcess.MutexName(file), out var first);
        if (!first) { _mutex.Dispose(); throw new InvalidOperationException("The top bar is already running."); }
        _stop = LocalIpc.Event(EventResetMode.AutoReset, TopBarProcess.MutexName(file) + ".Stop");
        _changed = LocalIpc.Event(EventResetMode.AutoReset, TopBarProcess.MutexName(file) + ".Changed");
        _command = LocalIpc.Event(EventResetMode.AutoReset, TopBarProcess.MutexName(file) + ".Command");
        // Reset in case the guard of an earlier bar still holds it open.
        _closed = LocalIpc.Event(EventResetMode.ManualReset, TopBarProcess.ClosedEventName(file));
        _closed.Reset();
        _settings = _store.Load();
        _system = new NativeWindowSystem(() => _settings.PinnedApps, () => _settings.PrimaryMonitorOnly, only, () => _settings.StickyPopouts);
        // Also covers a crash followed by turning workspaces off.
        new HiddenWindowJournal(HiddenWindowJournal.PathFor(_store.FilePath)).RestoreOrphans(_system);
        // The guard must be watching before the first window can be hidden.
        if (guard) TopBarProcess.StartGuard(file);
        _stopWait = Watch(_stop, _exit);
        _changeWait = Watch(_changed, Reload);
        _commandWait = Watch(_command, RunCommand);
        _handoff = LocalIpc.Event(EventResetMode.AutoReset, BarColorHandoff.EventName);
        _handoffWait = Watch(_handoff, TakeHandoff);
        _titleDelay.Tick += (_, _) => { _titleDelay.Stop(); UpdateTitles(); };
        NativeMethods.KeepThreadFast();
        _syncDelay.Tick += (_, _) => { _syncDelay.Stop(); Sync(); };
        _events = new WindowEvents(WindowChanged);
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        _scripts.Read += (module, text, tip) => { foreach (var window in _windows.Values) window.UpdateScript(module, text, tip); };
        _reload.Tick += (_, _) => { _reload.Stop(); Reload(); };
        _files = WatchFiles();
        _dispatcher.BeginInvoke(Reload);
    }

    private RegisteredWaitHandle Watch(EventWaitHandle handle, Action action) =>
        ThreadPool.RegisterWaitForSingleObject(handle, (_, _) =>
        {
            if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(action);
        }, null, Timeout.Infinite, executeOnlyOnce: false);

    /// <summary>Changes made with any editor show at once.</summary>
    private FileSystemWatcher? WatchFiles()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_store.FilePath)!);
            var watcher = new FileSystemWatcher(Path.GetDirectoryName(_store.FilePath)!, Path.GetFileNameWithoutExtension(_store.FilePath) + ".*");
            void Seen(object sender, FileSystemEventArgs e)
            {
                if (e.FullPath.Equals(_store.FilePath, StringComparison.OrdinalIgnoreCase) || e.FullPath.Equals(_store.CssPath, StringComparison.OrdinalIgnoreCase)
                    || e.FullPath.EndsWith(".conf", StringComparison.OrdinalIgnoreCase))
                    if (!_dispatcher.HasShutdownStarted) _dispatcher.BeginInvoke(() => { if (!_disposed) { _reload.Stop(); _reload.Start(); } });
            }
            watcher.Changed += Seen; watcher.Created += Seen; watcher.Renamed += Seen; watcher.Deleted += Seen;
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex) { Logger.Warn("The bar's files cannot be watched: " + ex.Message); return null; }
    }

    private void WindowChanged(uint eventId, nint window)
    {
        if (_disposed) return;
        // Some apps animate their titles; a window that is already known has nothing else to say.
        if (eventId == 0x800C && (_workspaces == null || _workspaces.Knows(window)))
        {
            if (!_titleDelay.IsEnabled) _titleDelay.Start();
            return;
        }
        // A new or closed window is dealt with at once, or it would be seen out of place. Bursts still wait.
        if (eventId is 0x8001 or 0x8002 or 0x8003 && Environment.TickCount64 - _lastSync > 40) { _syncDelay.Stop(); Sync(); return; }
        if (!_syncDelay.IsEnabled) _syncDelay.Start();
    }

    private void RunCommand()
    {
        if (_disposed) return;
        try
        {
            if (AtomicJsonFile.Read<WorkspaceCommand>(TopBarProcess.CommandFile(_store.FilePath)) is { } command)
                _workspaces?.Switch(TargetMonitor(), command.Workspace);
        }
        catch (Exception ex) { Logger.Error("Opening a workspace failed.", ex); }
    }

    private bool Animates => _settings.AnimationsEnabled && System.Windows.SystemParameters.ClientAreaAnimation;

    private SceneOverlay SceneFor(string monitor)
    {
        if (!_scenes.TryGetValue(monitor, out var scene)) {
            _scenes[monitor] = scene = new SceneOverlay(_frames, () => _settings.AnimationSpeed, () => _settings.Motion);
            // Windows may have changed while the animation played.
            scene.Completed += () => { if (!_disposed && !_syncDelay.IsEnabled) _syncDelay.Start(); };
        }
        return scene;
    }

    TimeSpan IWorkspaceTransition.Duration => Animates ? TimeSpan.FromMilliseconds(Motion.SlideTime / _settings.AnimationSpeed + 400) : TimeSpan.Zero;

    void IWorkspaceTransition.Run(string monitor, int direction, IReadOnlyCollection<nint> leaving, IReadOnlyCollection<nint> arriving, Action show, Action hide)
    {
        if (!Animates || leaving.Count + arriving.Count == 0)
        {
            if (_scenes.TryGetValue(monitor, out var scene)) scene.Finish();
            show(); hide();
        }
        else SceneFor(monitor).Slide(monitor, direction, leaving, arriving, show, hide);
    }

    void IWorkspaceTransition.Finish() { foreach (var scene in _scenes.Values) scene.Finish(); }

    private void Reload()
    {
        if (_disposed) return;
        var settings = _store.Load();
        // Saving tells the bar twice, once by name and once by changing the file.
        var read = System.Text.Json.JsonSerializer.Serialize(settings, JsonOptions.Shared) + settings.Css;
        if (read == _read) return;
        _read = read;
        _settings = settings;
        if (!_settings.Runs) { _exit(); return; }
        if (!_settings.WorkspacesEnabled) { _workspaces?.Dispose(); _workspaces = null; _snapshots.Clear(); }
        else if (_workspaces == null)
        {
            _workspaces = new WorkspaceManager(_system, new HiddenWindowJournal(HiddenWindowJournal.PathFor(_store.FilePath)), _settings.WorkspaceCount,
                transition: this, homeFor: window => _settings.AppWorkspaces.TryGetValue(window.App, out var home) ? home : null);
            _workspaces.Changed += UpdateWorkspaces;
            _workspaces.Switched += RequestProfile;
            _workspaces.Leaving += Snapshot;
        }
        else _workspaces.SetCount(_settings.WorkspaceCount);
        _keys.Apply(_settings);
        _colorsKey = "";
        foreach (var window in _windows.Values) window.Apply(_settings, _colors);
        Sync();
        Tick();
    }

    private void Sync()
    {
        if (_disposed) return;
        try
        {
            SendWaitingProfile();
            SyncMonitors();
            _workspaces?.Sync();
            UpdateTitles();
            _lastSync = Environment.TickCount64;
        }
        catch (Exception ex) { Logger.Error("Refreshing the top bar failed.", ex); }
    }

    private void SyncMonitors()
    {
        var screens = System.Windows.Forms.Screen.AllScreens.ToDictionary(screen => screen.DeviceName);
        var wanted = _settings.Enabled ? _system.Monitors().ToArray() : Array.Empty<string>();
        foreach (var gone in _windows.Keys.Where(name => !wanted.Contains(name)).ToArray())
        {
            _windows.Remove(gone, out var window);
            window!.Close();
        }
        foreach (var name in wanted)
        {
            if (!screens.TryGetValue(name, out var screen)) continue;
            if (_windows.TryGetValue(name, out var existing)) { existing.PlaceIfMoved(screen.Bounds); continue; }
            var window = new TopBarWindow(name);
            window.WorkspaceChosen += index => _workspaces?.Switch(name, index);
            window.WorkspaceScrolled += step => _workspaces?.Cycle(name, step);
            window.WindowSent += SendWindow;
            window.Preview = index => Preview(name, index);
            window.VolumeScrolled += step => { _readings.ChangeVolume(step); UpdateReadings(); };
            window.MuteClicked += () => { _readings.ToggleMute(); UpdateReadings(); };
            window.ConnectionsChanged += RefreshConnections;
            window.BluetoothClicked += async () => { await Connections.ToggleBluetoothAsync(); RefreshConnections(); };
            window.MediaCommand += SendMedia;
            window.LauncherClicked += Launch;
            window.SettingsClicked += OpenSettings;
            window.HideClicked += TurnOff;
            // Catches up as soon as it can be seen again. Later, as this can come from within a sync.
            window.Uncovered += () => _dispatcher.BeginInvoke(Tick);
            _windows.Add(name, window);
            window.Apply(_settings, _colors);
            window.Place(screen.Bounds);
            window.Show();
            if (_workspaces != null) window.UpdateWorkspaces(_workspaces.States(name));
        }
    }

    private void UpdateWorkspaces()
    {
        if (_workspaces == null) return;
        foreach (var (monitor, window) in _windows) window.UpdateWorkspaces(_workspaces.States(monitor));
    }

    private void UpdateTitles()
    {
        var foreground = _system.Foreground();
        var title = new StringBuilder(256);
        // The desktop and taskbar have window titles of their own that mean nothing here.
        if (NativeMethods.ClassName(foreground) is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or ""))
            NativeMethods.GetWindowText(foreground, title, title.Capacity);
        var monitor = NativeWindowSystem.MonitorOf(foreground);
        foreach (var window in _windows.Values)
        {
            window.UpdateTitle(window.Monitor == monitor ? title.ToString() : "");
            // The shell's full-screen notice does not repeat when focus moves, so each bar looks again itself.
            window.CheckFullscreen();
        }
    }

    private void Tick()
    {
        if (_disposed) return;
        if (Resting(_windows.Values.Select(window => window.Covered)))
        {
            foreach (var window in _windows.Values) window.TickFocus();
            // Window changes are still told as they happen; this only catches what was missed.
            if (_ticks++ % 5 != 0) return;
            _keys.Retry();
            Sync();
            return;
        }
        _keys.Retry();
        Sync();
        // Without bars there is nothing to read for them, and their scripts must not run.
        if (!_settings.Enabled) { _scripts.Tick(Array.Empty<BarModule>()); return; }
        foreach (var window in _windows.Values) window.UpdateClock(DateTime.Now);
        _scripts.Tick(_settings.Modules);
        TakeHandoff();
        RefreshColors();
        // An island shows changes as they happen, so it is told about them sooner.
        if (_ticks++ % 2 == 0 || _settings.Shows(BarModuleKind.Island)) { UpdateReadings(); RefreshMedia(); }
        if (_ticks % 5 == 1) RefreshWeather();
        if (_ticks % 3 == 2) RefreshConnections();
        if (_ticks % 10 == 3 && _settings.Shows(BarModuleKind.ScreenTime))
        {
            var log = ScreenTimeLog.Load();
            foreach (var window in _windows.Values) window.UpdateScreenTime(log);
        }
        if (_ticks % 2 == 1 && _settings.Shows(BarModuleKind.Island) && _settings.IslandOnWallpaper) TellWallpaper();
        if (_settings.Shows(BarModuleKind.Island) && _settings.IslandOnNotifications) TellNotifications();
    }

    /// <summary>Whether every bar is behind a full-screen app, so a game gets the machine instead of readings nobody sees.</summary>
    internal static bool Resting(IEnumerable<bool> covered)
    {
        var any = false;
        foreach (var bar in covered) { if (!bar) return false; any = true; }
        return any;
    }

    private void Osd() { foreach (var window in _windows.Values) window.ExpectOsd(); }

    private bool _readingConnections;

    /// <summary>Reads Wi-Fi, Bluetooth and the microphone for the system panel's switches.</summary>
    private async void RefreshConnections()
    {
        bool network, bluetooth, mic;
        network = bluetooth = mic = _settings.Shows(BarModuleKind.System);
        if (_disposed || _readingConnections || !network) return;
        _readingConnections = true;
        try
        {
            var reading = await Task.Run(() => Connections.ReadAsync(network, bluetooth, mic));
            if (!_disposed) foreach (var window in _windows.Values) window.UpdateConnections(reading);
        }
        catch (Exception ex) { Logger.Warn("Reading connections for the top bar failed: " + ex.Message); }
        finally { _readingConnections = false; }
    }

    private readonly NotificationWatcher _notifications = new();

    /// <summary>Lets the island show a new notification, such as a message.</summary>
    private async void TellNotifications()
    {
        var notice = await _notifications.CheckAsync(_settings.IslandIgnoredApps);
        if (notice == null || _disposed) return;
        foreach (var window in _windows.Values) window.Notify(notice);
    }

    /// <summary>Lets the island show a new wallpaper. Asking Windows is quick, but it is still kept off every tick.</summary>
    private void TellWallpaper()
    {
        try
        {
            var path = WallpaperTransition.CurrentWallpaper().Path;
            foreach (var window in _windows.Values) window.UpdateWallpaper(path);
        }
        catch (Exception ex) { Logger.Warn("The wallpaper could not be read for the island: " + ex.Message); }
    }

    /// <summary>Asking for the network and the volume can take a while, and animations must not wait for it.</summary>
    private async void UpdateReadings()
    {
        if (_reading || _disposed) return;
        _reading = true;
        try
        {
            bool disk = _settings.Shows(BarModuleKind.Disk), network = _settings.Shows(BarModuleKind.Network);
            var drive = _settings.Modules.FirstOrDefault(module => module.Kind == BarModuleKind.Disk)?.Option("drive") ?? "";
            var reading = await Task.Run(() => _readings.Read(disk, network, drive));
            if (!_disposed) foreach (var window in _windows.Values) window.UpdateSystem(reading);
        }
        catch (Exception ex) { Logger.Error("Reading the system for the top bar failed.", ex); }
        finally { _reading = false; }
    }

    private async void RefreshMedia()
    {
        if (_readingMedia || _disposed) return;
        _readingMedia = true;
        try
        {
            _playing = _settings.Shows(BarModuleKind.Media) || _settings.Shows(BarModuleKind.Island) && _settings.IslandShowsMusic ? await _media.ReadAsync(_cancel.Token) : null;
            if (!_disposed) foreach (var window in _windows.Values) window.UpdateMedia(_playing);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
        catch (Exception ex) { Logger.Error("Reading playback for the top bar failed.", ex); }
        finally { _readingMedia = false; }
    }

    /// <summary>
    /// Picks up a wallpaper transition on its way, so each bar's colors change as the new picture reaches it
    /// rather than as soon as the wallpaper is set underneath.
    /// </summary>
    private async void TakeHandoff()
    {
        if (_disposed || _settings.Colors != TopBarColors.Wallpaper) return;
        var stamp = File.Exists(BarColorHandoff.FilePath) ? File.GetLastWriteTimeUtc(BarColorHandoff.FilePath).Ticks : 0;
        if (stamp == 0 || stamp == _handoffStamp) return;
        _handoffStamp = stamp;
        try
        {
            var handoff = await Task.Run(BarColorHandoff.Read);
            // One that is already over is left to the wallpaper itself.
            if (handoff == null || handoff.Displays.Length == 0 || !File.Exists(handoff.Wallpaper)
                || DateTime.UtcNow > handoff.StartUtc.AddMilliseconds(handoff.Displays.Max(display => display.End))) return;
            var colors = await Task.Run(() => WallpaperColors.Read(handoff.Wallpaper));
            if (_disposed || colors == null || stamp != _handoffStamp || _colors == colors) return;
            _colors = colors;
            foreach (var window in _windows.Values)
            {
                var bounds = window.ScreenBounds;
                var display = handoff.Displays.MaxBy(display => { var both = System.Drawing.Rectangle.Intersect(display.Bounds, bounds); return both.Width * (long)both.Height; })!;
                window.Sweep(_settings, colors, handoff.StartUtc, _settings.Edge == TopBarEdge.Bottom ? display.Bottom : display.Top, display.Soft);
            }
        }
        catch (Exception ex) { Logger.Warn("The wallpaper's colors could not be read: " + ex.Message); }
    }

    /// <summary>Follows the wallpaper's colors when the settings ask for it, or for screen time, which always wears them.</summary>
    private async void RefreshColors()
    {
        if (_disposed || _settings.Colors != TopBarColors.Wallpaper && !_settings.Shows(BarModuleKind.ScreenTime)) return;
        var path = WallpaperTransition.CurrentWallpaper().Path;
        var key = File.Exists(path) ? path + "|" + File.GetLastWriteTimeUtc(path).Ticks : "";
        if (key.Length == 0 || key == _colorsKey) return;
        _colorsKey = key;
        // A transition to this picture is playing: its handoff sweeps the colors across as the picture arrives. Setting them
        // here first would change the whole bar at once, and leave the sweep nothing to do.
        if (_settings.Colors == TopBarColors.Wallpaper && await Task.Run(BarColorHandoff.Read) is { } handoff
            && string.Equals(handoff.Wallpaper, path, StringComparison.OrdinalIgnoreCase) && handoff.Displays.Length > 0
            && DateTime.UtcNow <= handoff.StartUtc.AddMilliseconds(handoff.Displays.Max(display => display.End)))
        {
            TakeHandoff();
            return;
        }
        try
        {
            var colors = await Task.Run(() => WallpaperColors.Read(path));
            if (_disposed || colors == null || key != _colorsKey) return;
            if (_colors == colors) return;
            _colors = colors;
            foreach (var window in _windows.Values) window.Apply(_settings, _colors);
        }
        catch (Exception ex) { Logger.Warn("The wallpaper's colors could not be read: " + ex.Message); }
    }

    private async void RefreshWeather()
    {
        try
        {
            var shows = _settings.Shows(BarModuleKind.Weather);
            if (shows && _settings.WeatherPlace.Trim().Length == 0) WeatherLocation.AskOnce();
            var report = shows ? await WeatherSource.GetAsync(_settings.WeatherPlace, _settings.WeatherFahrenheit) : null;
            if (!_disposed) foreach (var window in _windows.Values) window.UpdateWeather(report);
        }
        catch (Exception ex) { Logger.Error("Showing the weather failed.", ex); }
    }

    private void Launch(string command)
    {
        command = Environment.ExpandEnvironmentVariables(command.Trim());
        try
        {
            switch (command.ToLowerInvariant())
            {
                case "belie:wallpapers": RequestWallpaper(WallpaperAction.Switcher); return;
                case "belie:next-wallpaper": RequestWallpaper(WallpaperAction.Next); return;
                case "belie:previous-wallpaper": RequestWallpaper(WallpaperAction.Previous); return;
                case "belie:settings": OpenSettings(); return;
                case "belie:mute": Osd(); _readings.ToggleMute(); UpdateReadings(); return;
                case "belie:volume-up": Osd(); _readings.ChangeVolume(2); UpdateReadings(); return;
                case "belie:volume-down": Osd(); _readings.ChangeVolume(-2); UpdateReadings(); return;
                case "belie:play": SendMedia(PlaybackCommand.Toggle); return;
                case "belie:next-track": SendMedia(PlaybackCommand.Next); return;
                case "belie:previous-track": SendMedia(PlaybackCommand.Previous); return;
                case "belie:next-workspace": _workspaces?.Cycle(TargetMonitor(), 1); return;
                case "belie:previous-workspace": _workspaces?.Cycle(TargetMonitor(), -1); return;
            }
            // An unrecognized "belie:" string is not a shell command and is never handed to the shell.
            if (BarActions.ClaimsBuiltIn(command)) { Logger.Warn("Ignoring an unknown bar action: " + command); return; }
            var (file, arguments) = SplitCommand(command);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, arguments) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) { Logger.Warn("The bar could not open its launcher: " + ex.Message); }
    }

    /// <summary>The app and what it is given. An address or the path of a file that exists is taken whole.</summary>
    internal static (string File, string Arguments) SplitCommand(string command)
    {
        if (command.StartsWith('"') && command.IndexOf('"', 1) is var end and > 0) return (command[1..end], command[(end + 1)..].Trim());
        var space = command.IndexOf(' ');
        if (space < 0 || command.Contains("://") || File.Exists(command) || Directory.Exists(command)) return (command, "");
        // A path may have spaces in it before its arguments begin.
        for (var next = space; next > 0; next = command.IndexOf(' ', next + 1))
            if (Path.IsPathRooted(command) && File.Exists(command[..next])) return (command[..next], command[(next + 1)..].Trim());
        return (command[..space], command[(space + 1)..].Trim());
    }

    private static void RequestWallpaper(WallpaperAction action)
    {
        if (!EventWaitHandle.TryOpenExisting(TopBarProcess.WallpaperEventName(action), out var request))
        {
            // The switcher belongs to the tray app.
            if (action == WallpaperAction.Switcher) DetachedProcess.Start("--minimized");
            return;
        }
        using (request)
        {
            NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
            request.Set();
        }
    }

    private async void SendMedia(PlaybackCommand command)
    {
        try { await _media.SendAsync(command, TimeSpan.Zero, _cancel.Token); RefreshMedia(); }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
        catch (Exception ex) { Logger.Error("Changing playback from the top bar failed.", ex); }
    }

    /// <summary>A workspace's keys may also be a profile's, so the tray app is told which ones were pressed.</summary>
    private void OpenByKey(int index, KeyGesture keys)
    {
        if (_workspaces == null) return;
        var monitor = TargetMonitor();
        _openingByKey = true;
        bool switched;
        try { switched = _workspaces.Switch(monitor, index); }
        finally { _openingByKey = false; }
        SendProfileWhenStill(new WorkspaceProfileRequest(_settings.WorkspaceProfiles.GetValueOrDefault(index), ProfileShortcutManager.Format(keys),
            OnlyWithShortcut: !switched || _system.Monitors().FirstOrDefault() != monitor));
    }

    /// <summary>Shortcuts act where you are working: the focused window's monitor, or the pointer's.</summary>
    private string TargetMonitor() => _workspaces?.ActiveMonitor
        ?? System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).DeviceName;

    private void SendWindow(int index)
    {
        if (_workspaces is not { ActiveWindow: not 0 } workspaces) return;
        var window = workspaces.Find(workspaces.ActiveWindow);
        if (!workspaces.Move(workspaces.ActiveWindow, index) || !_settings.RememberAppWorkspaces || window is not { App.Length: > 0 }) return;
        RememberApp(window.App, index);
    }

    /// <summary>The app opens on this workspace from now on.</summary>
    private void RememberApp(string app, int index)
    {
        if (_settings.AppWorkspaces.TryGetValue(app, out var known) && known == index) return;
        try
        {
            var settings = _store.Load();
            settings.AppWorkspaces[app] = index;
            _store.Save(settings);
            _settings.AppWorkspaces[app] = index;
        }
        catch (Exception ex) { Logger.Warn("Remembering an app's workspace failed: " + ex.Message); }
    }

    private readonly Dictionary<(string Monitor, int Index), System.Windows.Media.ImageSource> _snapshots = new();
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);

    /// <summary>A small picture of a workspace as it was left, shown when its button on the bar is hovered.</summary>
    private void Snapshot(string monitor, int index)
    {
        try
        {
            if (System.Windows.Forms.Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName == monitor) is not { } screen) return;
            var bounds = screen.Bounds;
            const int width = 320;
            var height = Math.Max(1, bounds.Height * width / Math.Max(1, bounds.Width));
            using var full = new System.Drawing.Bitmap(bounds.Width, bounds.Height);
            using (var graphics = System.Drawing.Graphics.FromImage(full)) graphics.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size);
            using var small = new System.Drawing.Bitmap(width, height);
            using (var graphics = System.Drawing.Graphics.FromImage(small))
            {
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                graphics.DrawImage(full, 0, 0, width, height);
            }
            var handle = small.GetHbitmap();
            try
            {
                var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(handle, IntPtr.Zero, System.Windows.Int32Rect.Empty,
                    System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                _snapshots[(monitor, index)] = source;
            }
            finally { DeleteObject(handle); }
        }
        catch (Exception ex) { Logger.Warn("A workspace preview could not be taken: " + ex.Message); }
    }

    private WorkspacePreview? Preview(string monitor, int index) => _workspaces is not { } workspaces ? null
        : new WorkspacePreview(workspaces.Active(monitor) == index ? null : _snapshots.GetValueOrDefault((monitor, index)), workspaces.Titles(monitor, index));

    private void RequestProfile(string monitor, int index)
    {
        // A profile covers every monitor, so only one monitor may choose it.
        if (_openingByKey || _system.Monitors().FirstOrDefault() != monitor || !_settings.WorkspaceProfiles.TryGetValue(index, out var profile)) return;
        SendProfileWhenStill(new WorkspaceProfileRequest(profile));
    }

    /// <summary>A new wallpaper makes Explorer and many apps redraw, so it waits until the windows have stopped moving.</summary>
    private void SendProfileWhenStill(WorkspaceProfileRequest wanted)
    {
        if (!_scenes.Values.Any(scene => scene.IsRunning)) { _waitingProfile = null; SendProfile(wanted); return; }
        // The same keys pressed again ask for nothing more than what is already waiting.
        if (wanted.OnlyWithShortcut && _waitingProfile is { OnlyWithShortcut: false } waiting && waiting.Shortcut == wanted.Shortcut) return;
        _waitingProfile = wanted;
    }

    private void SendWaitingProfile()
    {
        if (_waitingProfile is not { } wanted || _scenes.Values.Any(scene => scene.IsRunning)) return;
        _waitingProfile = null;
        SendProfile(wanted);
    }

    private void SendProfile(WorkspaceProfileRequest wanted)
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(TopBarProcess.ProfileEventName, out var request)) return;
            using (request)
            {
                AtomicJsonFile.Write(TopBarProcess.ProfileRequestFile(_store.FilePath), wanted);
                request.Set();
            }
        }
        catch (Exception ex) { Logger.Error("Applying a workspace profile failed.", ex); }
    }

    private static void OpenSettings()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(TopBarProcess.SettingsEventName, out var open)) { using (open) open.Set(); }
            else DetachedProcess.Start("--topbar-settings");
        }
        catch (Exception ex) { Logger.Error("Opening top bar settings failed.", ex); }
    }

    private void TurnOff()
    {
        try { var settings = _store.Load(); settings.Enabled = false; _store.Save(settings); }
        catch (Exception ex) { Logger.Error("Turning off the top bar failed.", ex); }
    }

    private void FinishScenes() { foreach (var scene in _scenes.Values) scene.Finish(); }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop(); _syncDelay.Stop(); _titleDelay.Stop();
        // Bring windows back before anything else can fail.
        FinishScenes();
        _workspaces?.Dispose();
        foreach (var scene in _scenes.Values) scene.Dispose();
        _events.Dispose();
        _games?.Dispose();
        _keys.Dispose();
        _scripts.Dispose(); _files?.Dispose(); _reload.Stop();
        _stopWait.Unregister(null); _changeWait.Unregister(null); _commandWait.Unregister(null); _handoffWait.Unregister(null);
        foreach (var window in _windows.Values.ToArray()) window.Close();
        _windows.Clear();
        _cancel.Cancel();
        _media.Dispose(); _readings.Dispose();
        _stop.Dispose(); _changed.Dispose(); _command.Dispose(); _handoff.Dispose();
        _mutex.ReleaseMutex(); _mutex.Dispose();
        _closed.Set(); _closed.Dispose();
    }
}
