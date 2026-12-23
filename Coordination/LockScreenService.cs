using System.Globalization;
using System.Windows.Threading;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using WinForms = System.Windows.Forms;

namespace WallpaperProfiles.Coordination;

/// <summary>
/// Keeps Belie's lock screen in step with the app: what the screensaver shows (the wallpaper, its colors, the weather),
/// the Windows screensaver settings, the keys that show it, and the matching picture on the Windows lock screen.
/// </summary>
internal sealed class LockScreenService : IDisposable
{
    private const int HotkeyId = 1;
    private readonly LockScreenStore _store;
    private readonly Func<string> _wallpaper;
    private readonly DispatcherTimer _soon = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _weather = new() { Interval = TimeSpan.FromMinutes(15) };
    private IProfileHotkeys? _hotkeys;
    private string _keys = "";
    private string _windowsImageFor = "";
    private bool _updating;
    private string _describedFor = "";
    private LockScreenState? _described;
    private string _weatherFor = "";
    private string _weatherLine = "";
    private DateTime _weatherAt;
    // A lock screen kept ready, so the keys show it at once (see LockScreenStandby). Started a while after it is
    // needed, at low priority, so it never slows the app's own start or the return to the desktop.
    private static readonly TimeSpan StandbyAfterStart = TimeSpan.FromSeconds(20), StandbyAfterUse = TimeSpan.FromSeconds(5);
    private readonly DispatcherTimer _standbySoon = new() { Interval = StandbyAfterStart };
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private System.Diagnostics.Process? _standby;
    private int _standbyFailures;

    public LockScreenService(LockScreenStore store, Func<string> wallpaper)
    {
        _store = store; _wallpaper = wallpaper;
        _soon.Tick += (_, _) => { _soon.Stop(); _ = UpdateAsync(); };
        _weather.Tick += (_, _) => { _weatherAt = default; _ = UpdateAsync(); };
        _standbySoon.Tick += (_, _) => { _standbySoon.Stop(); StartStandby(); };
    }

    /// <summary>Why the keys do not work, or empty.</summary>
    public string KeysProblem { get; private set; } = "";

    /// <summary>Takes the saved settings into use: the screensaver, the keys, and what it shows.</summary>
    public void Apply()
    {
        var settings = _store.Load();
        try
        {
            if (settings.Enabled && settings.Mode is LockMode.Automatic or LockMode.BeliePassword && settings.HasPassword == null)
                settings.HasPassword = CheckPassword();
            var before = settings.Previous;
            settings.Previous = LockScreenSystem.Apply(settings, Secure(settings));
            if (settings.Previous != before || settings.Enabled) _store.Save(settings);
        }
        catch (Exception ex) { Logger.Error("Setting up the lock screen failed.", ex); }
        ApplyKeys(settings);
        if (WantsStandby(settings)) { if (_standby == null) StartStandbySoon(StandbyAfterStart); }
        else StopStandby();
        if (settings.Enabled) _weather.Start(); else _weather.Stop();
        // Settings are saved while sliders move; the picture and the weather wait until they settle.
        WallpaperChanged();
    }

    /// <summary>Checks the account for a password now. On an account with one, this counts as a failed sign-in.</summary>
    public static bool? CheckPassword() => LockScreenSystem.Password(fresh: true) switch
    {
        PasswordState.None => false,
        PasswordState.Set => true,
        _ => null
    };

    public static bool Secure(LockScreenSettings settings) => LockScreenSystem.IsSecure(settings.Mode,
        settings.HasPassword switch { false => PasswordState.None, true => PasswordState.Set, null => PasswordState.Unknown });

    /// <summary>Whether Belie's own screen asks for the password. Without one there is nothing to ask, and it is a privacy screen.</summary>
    public static bool AsksPassword(LockScreenSettings settings) => settings.Mode == LockMode.BeliePassword && (settings.OwnPassword != null || settings.HasPassword != false);

    /// <summary>
    /// Whether giving up to Windows still guards anything. Without a Windows password, Windows would let anyone straight in,
    /// so then a wrong Belie password means waiting instead, and there is no "Use Windows sign-in".
    /// </summary>
    public static bool CanHandOver(LockScreenSettings settings) => settings.OwnPassword == null || settings.HasPassword == true;

    /// <summary>Call when the wallpaper changes. Waits a moment, since a slideshow or profile change may bring several at once.</summary>
    public void WallpaperChanged() { _soon.Stop(); _soon.Start(); }

    /// <summary>Shows the lock screen now, as the screensaver, so that Windows asks for the password afterwards when it should.</summary>
    public async void ShowNow()
    {
        var settings = _store.Load();
        LockTiming.Mark("settings");
        if (!settings.Enabled) { Preview(); return; }
        await CatchUpAsync();
        LockTiming.Mark("caught up");
        try { await LockScreenSystem.StartScreenSaver(); LockTiming.Done("started"); }
        catch (Exception ex) { Logger.Error("Starting the lock screen failed.", ex); }
    }

    /// <summary>Shows the lock screen full size in this process, without locking anything.</summary>
    public async void Preview()
    {
        try
        {
            await CatchUpAsync();
            UI.LockScreenWindow.ShowAll(_store.Load(), _store.LoadState(), secure: false, _ => { });
        }
        catch (Exception ex) { Logger.Error("Previewing the lock screen failed.", ex); }
    }

    /// <summary>
    /// A wallpaper change still waiting to be written down for the lock screen is written now, so it opens on the
    /// wallpaper there is rather than the one before. Only the picture and its colors: the weather keeps what it has.
    /// </summary>
    internal async Task CatchUpAsync()
    {
        var wallpaper = _wallpaper();
        var described = wallpaper + "|" + (File.Exists(wallpaper) ? File.GetLastWriteTimeUtc(wallpaper).Ticks : 0);
        if (!_soon.IsEnabled && !_updating && described == _describedFor) return;
        try
        {
            // An update already under way finishes first; it may be for an older wallpaper, which is then written over.
            for (var waited = 0; _updating && waited < 3000; waited += 50) await Task.Delay(50);
            _soon.Stop();
            await UpdateAsync(quick: true);
            // The rest (the weather, Windows' own lock picture) follows a moment later, as it would have.
            WallpaperChanged();
        }
        catch (Exception ex) { Logger.Warn("The lock screen could not catch up with the wallpaper: " + ex.Message); }
    }

    /// <summary>
    /// Only with "Keys only": with an idle time, Windows starts the lock screen as its screensaver, and the keys ask
    /// Windows for it too, so a waiting one would never be used.
    /// </summary>
    private static bool WantsStandby(LockScreenSettings settings) => settings.Enabled && settings.IdleMinutes <= 0;

    private void StartStandbySoon(TimeSpan after) { _standbySoon.Stop(); _standbySoon.Interval = after; _standbySoon.Start(); }

    private void StartStandby()
    {
        if (_standby != null || _standbyFailures >= 3 || !WantsStandby(_store.Load())) return;
        try
        {
            var process = LockScreenStandby.Start();
            if (process == null) return;
            _standby = process;
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => _dispatcher.BeginInvoke(() =>
            {
                if (_standby != process) return;
                _standby = null;
                // Shown and put away, it ends well, and the next one gets ready. One that fails is not started forever.
                var failed = process.ExitCode != 0;
                process.Dispose();
                if (failed && ++_standbyFailures >= 3) Logger.Warn("The waiting lock screen keeps failing; the keys start it the slow way.");
                else if (!failed) _standbyFailures = 0;
                // Soon after: locking again shortly after coming back should be just as quick.
                if (!App.IsExiting) StartStandbySoon(StandbyAfterUse);
            });
            if (process.HasExited) { _standby = null; process.Dispose(); }
        }
        catch (Exception ex) { _standbyFailures++; Logger.Warn("Starting the waiting lock screen failed: " + ex.Message); }
    }

    /// <summary>Ends the waiting lock screen, unless it is showing: a lock screen in use is never taken away.</summary>
    private void StopStandby()
    {
        _standbySoon.Stop();
        if (_standby is not { } process) return;
        _standby = null;
        try { if (!process.HasExited && !LockScreenStandby.LockScreenUp()) process.Kill(); }
        catch (Exception ex) { Logger.Warn("Ending the waiting lock screen failed: " + ex.Message); }
        process.Dispose();
    }

    private void ApplyKeys(LockScreenSettings settings)
    {
        var wanted = settings.Enabled ? settings.Keys.Trim() : "";
        if (wanted == _keys && KeysProblem.Length == 0) return;
        _hotkeys?.Dispose(); _hotkeys = null;
        _keys = wanted; KeysProblem = "";
        if (wanted.Length == 0) return;
        if (!ProfileShortcutManager.TryParse(wanted, out var gesture, out var error)) { KeysProblem = $"{wanted}: {error}"; return; }
        _hotkeys = new NativeProfileHotkeys();
        _hotkeys.Pressed += _ => { LockTiming.Start("keys"); Logger.Info("Lock screen keys pressed."); ShowNow(); };
        if (!_hotkeys.Register(HotkeyId, gesture!)) KeysProblem = $"{wanted} is used by something else.";
        if (KeysProblem.Length > 0) Logger.Warn("Lock screen keys: " + KeysProblem);
    }

    /// <summary>Writes down what the screensaver shows, and gives Windows its lock screen picture when that changed.</summary>
    /// <param name="quick">Only the picture and its colors, with the weather as last read, and not Windows' own lock picture.</param>
    internal async Task UpdateAsync(bool quick = false)
    {
        if (_updating) { WallpaperChanged(); return; }
        _updating = true;
        try
        {
            var settings = _store.Load();
            var wallpaper = _wallpaper();
            var screen = WinForms.Screen.PrimaryScreen?.Bounds.Size ?? new System.Drawing.Size(1920, 1080);
            var cache = AppPaths.CacheDir;
            // Reading the wallpaper's colors and the weather is slow, so each is done again only when what it depends on changed.
            var described = wallpaper + "|" + (File.Exists(wallpaper) ? File.GetLastWriteTimeUtc(wallpaper).Ticks : 0);
            if (_described == null || described != _describedFor)
            {
                _described = await Task.Run(() => Describe(wallpaper, cache));
                _describedFor = described;
            }
            var state = new LockScreenState { Wallpaper = _described.Wallpaper, Still = _described.Still, Accent = _described.Accent, Secure = Secure(settings) };
            if (settings.ShowWeather)
            {
                if (!quick && (_weatherFor != settings.WeatherPlace || DateTime.UtcNow - _weatherAt > TimeSpan.FromMinutes(15)))
                {
                    _weatherLine = await WeatherLineAsync(settings.WeatherPlace);
                    _weatherFor = settings.WeatherPlace; _weatherAt = DateTime.UtcNow;
                }
                state.Weather = _weatherLine;
            }
            _store.SaveState(state);
            if (quick) return;

            // The file's time is part of it: a wallpaper written over in place is a new picture.
            var wanted = string.Join("|", described, settings.Background, settings.Blur, settings.Dim, settings.AccentColor, state.Accent, screen);
            if (!settings.Enabled || !settings.WindowsLockImage || wallpaper.Length == 0 || wanted == _windowsImageFor) return;
            var accent = HexColor.TryParse(settings.AccentColor, out var chosen) ? chosen : HexColor.TryParse(state.Accent, out var found) ? found : (System.Windows.Media.Color?)null;
            var source = WallpaperEngine.IsVideoFile(wallpaper) && File.Exists(state.Still) ? state.Still : wallpaper;
            var saved = await Task.Run(() => LockImage.Save(source, settings, accent, screen, cache));
            if (saved != null && await LockImage.SetWindowsLockScreenAsync(saved)) _windowsImageFor = wanted;
        }
        catch (Exception ex) { Logger.Error("Updating the lock screen failed.", ex); }
        finally { _updating = false; }
    }

    /// <summary>The wallpaper, a still of it when it moves, and its accent color.</summary>
    private static LockScreenState Describe(string wallpaper, string cache)
    {
        var state = new LockScreenState { Wallpaper = wallpaper };
        if (wallpaper.Length == 0 || !File.Exists(wallpaper)) return state;
        var still = wallpaper;
        if (WallpaperEngine.IsLiveFile(wallpaper))
        {
            using var frame = LockImage.Open(wallpaper);
            if (frame != null)
            {
                still = Path.Combine(cache, "lockscreen-still.png");
                Directory.CreateDirectory(cache);
                frame.Save(still, System.Drawing.Imaging.ImageFormat.Png);
                state.Still = still;
            }
        }
        try
        {
            using var stream = new FileStream(still, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var image = System.Drawing.Image.FromStream(stream, false, false);
            var accent = LockAccent.From(WallpaperColors.Sample(image, 160, 90));
            state.Accent = $"#{accent.R:X2}{accent.G:X2}{accent.B:X2}";
        }
        catch (Exception ex) { Logger.Warn("The lock screen could not read the wallpaper's colors: " + ex.Message); }
        return state;
    }

    private static async Task<string> WeatherLineAsync(string place)
    {
        try
        {
            var fahrenheit = !RegionInfo.CurrentRegion.IsMetric;
            if (await WeatherSource.GetAsync(place, fahrenheit) is not { } report) return "";
            return $"{WeatherSource.Symbol(report.Code, report.IsDay)}  {report.Degrees(report.Temperature)}  {report.Place}";
        }
        catch (Exception ex) { Logger.Warn("The lock screen could not get the weather: " + ex.Message); return ""; }
    }

    public void Dispose()
    {
        _soon.Stop(); _weather.Stop();
        _hotkeys?.Dispose(); _hotkeys = null;
        StopStandby();
    }
}
