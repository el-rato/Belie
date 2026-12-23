using System.Windows.Threading;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using WallpaperProfiles.Resolution;
using WallpaperProfiles.Triggers;

namespace WallpaperProfiles.Coordination;

internal sealed class WallpaperCoordinator : IDisposable
{
    public sealed record Snapshot(IReadOnlyList<WallpaperProfile> Profiles, Guid? ActiveProfileId, bool Paused, string Summary);

    public sealed record ActivityEntry(DateTime AtLocal, string ProfileName, string Reason);

    public sealed record ActivitySnapshot(WallpaperProfile? ActiveProfile, string Reason, bool Paused,
        DateTime? NextScheduleAtLocal, string? NextScheduledProfile, ManualOverrideStatus? ManualOverride,
        IReadOnlyList<ActivityEntry> Recent);

    private sealed record ActiveEvent(Guid ProfileId, EventTrigger Trigger, DateTime SinceUtc);

    private readonly ProfileStore _store;
    private readonly SettingsStore _settingsStore;
    private readonly AppSettings _settings;
    private readonly ProfileResolver _resolver;
    private readonly TimeProvider _timeProvider;
    private readonly List<ActivityEntry> _recent = new();
    private readonly Action<WallpaperProfile> _applyWallpaper;
    private readonly SlideshowController _slideshow;
    private string _currentMediaPath = "";
    private bool _stepping;
    /// <summary>The next wallpaper was asked for by hand, so it shows at once even behind the windows.</summary>
    private bool _byHand;
    private readonly WallpaperTransition _transition = new() { TellsBar = true };
    private readonly LiveWallpaperController _live = new();
    private readonly IconSafeLiveController _iconSafeLive = new();
    private readonly TriggerManager _triggers;
    private readonly DispatcherTimer _tickTimer;
    private List<WallpaperProfile> _profiles = new();
    private Guid? _currentId;
    private Guid? _fallbackProfileId;
    private ResolutionSource _source = ResolutionSource.Schedule;
    private readonly Dictionary<Guid, ActiveEvent> _activeEvents = new();
    private string _summary = "Starting…";

    public event Action? StateChanged;
    public event Action<Guid, string>? WallpaperChanged;

    public WallpaperCoordinator(ProfileStore store, SettingsStore settingsStore, AppSettings settings,
        TimeProvider? timeProvider = null, Action<WallpaperProfile>? applyWallpaper = null)
    {
        _store = store;
        _settingsStore = settingsStore;
        _settings = settings;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _resolver = new ProfileResolver(_timeProvider);
        _applyWallpaper = applyWallpaper ?? ApplyWallpaper;
        _slideshow = new SlideshowController(ApplyMedia);
        _triggers = new TriggerManager();
        _triggers.TriggerStateChanged += OnTriggerStateChanged;
        _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _tickTimer.Tick += (_, _) => CheckNow();
    }

    public IReadOnlyList<WallpaperProfile> Profiles => _profiles;
    internal AppSettings Settings => _settings;

    public Guid? ActiveProfileId => _currentId;
    public string CurrentMediaPath => _currentMediaPath;
    public WallpaperProfile? ActiveProfile => _profiles.FirstOrDefault(profile => profile.Id == _currentId);

    public bool Paused { get; private set; }

    public string Summary => _summary;
    public DateTime LocalNow => _timeProvider.GetLocalNow().DateTime;
    public void CheckNow() => Evaluate("periodic check");

    public void Init()
    {
        _profiles = _store.LoadAll();
        RestoreLastActive();
        _triggers.Reload(_profiles);
        Evaluate("startup");
        _tickTimer.Start();
        UpdateSummary();
    }

    private void RestoreLastActive()
    {
        var preferredProfile = Guid.TryParse(_settings.PreferredProfileId, out var preferredId)
            ? _profiles.FirstOrDefault(p => p.Id == preferredId)
            : null;
        if (preferredProfile == null && Guid.TryParse(_settings.LastActiveProfileId, out var lastActiveId))
        {
            preferredProfile = _profiles.FirstOrDefault(p => p.Id == lastActiveId);
            if (preferredProfile != null)
            {
                _settings.PreferredProfileId = preferredProfile.Id.ToString();
                SaveSettingsSafe();
            }
        }
        _fallbackProfileId = preferredProfile?.Id;

        if (!Guid.TryParse(_settings.LastActiveProfileId, out var id))
        {
            return;
        }
        var profile = _profiles.FirstOrDefault(p => p.Id == id);
        if (profile != null)
        {
            Activate(profile, ResolutionSource.Restored);
        }
    }

    /// <summary>
    /// What automatic rules wanted when a workspace's profile was shown. The workspace's profile stays until they
    /// want something else, so a schedule or trigger still takes over when it changes.
    /// </summary>
    private ProfileDecision? _workspaceHeld;

    /// <summary>Shows a workspace's profile without stopping schedules and triggers or changing the default profile.</summary>
    public void ShowForWorkspace(Guid profileId)
    {
        var profile = _profiles.FirstOrDefault(p => p.Id == profileId);
        if (profile == null) return;
        _workspaceHeld = _resolver.Resolve(_timeProvider.GetLocalNow().DateTime, _profiles, SnapshotActiveEvents(), _fallbackProfileId);
        if (profile.Id == _currentId) { _source = ResolutionSource.Workspace; UpdateSummary(); return; }
        Logger.Info($"Workspace opened -> {DescribeProfile(profileId)}.");
        Activate(profile, ResolutionSource.Workspace);
    }

    public void SwitchManually(Guid profileId, TimeSpan? duration = null)
    {
        if (!_profiles.Any(p => p.Id == profileId)) return;
        _workspaceHeld = null;
        _resolver.SetManual(profileId, duration);
        _byHand = true;
        if (duration.HasValue)
        {
            // A temporary choice must return to the existing default when no rule matches.
            _fallbackProfileId ??= _currentId;
        }
        else
        {
            _fallbackProfileId = profileId;
            _settings.PreferredProfileId = profileId.ToString();
            SaveSettingsSafe();
        }
        Logger.Info($"Manual switch requested -> {DescribeProfile(profileId)}.");
        Evaluate("manual switch", forceReapply: true);
    }

    /// <summary>Shows one of a profile's wallpapers now. A slideshow carries on from it, and the profile opens with it from now on.</summary>
    /// <param name="inView">Picked where it was seen, with nothing in the way: its transition plays above the windows.</param>
    public void ChooseWallpaper(Guid profileId, string path, bool inView = false)
    {
        if (!_profiles.Any(profile => profile.Id == profileId)) return;
        RememberWallpaper(profileId, path);
        _pickedInView = inView ? path : null;
        _byHand = true;
        if (profileId == _currentId) _ = _slideshow.ShowAsync(path);
        else SwitchManually(profileId);
    }

    /// <summary>Gets the transition to a wallpaper ready while it is looked at in the switcher, so a pick plays at once.</summary>
    public void ReadyWallpaper(Guid profileId, string path)
    {
        if (_profiles.FirstOrDefault(profile => profile.Id == profileId) is not { } profile || _live.IsActive || _iconSafeLive.IsActive
            || WallpaperEngine.IsVideoFile(path)) return;
        _transition.Ready(path, profile.FitMode, _settings.TransitionFor(profile.Id, Random.Shared), holdCard: true);
    }

    /// <summary>The switcher closed without a pick.</summary>
    public void ForgetReadyWallpaper() => _transition.Unready();

    /// <summary>Shows the next wallpaper of the active profile, or the one before.</summary>
    public void StepWallpaper(int by)
    {
        if (_currentId == null) return;
        _stepping = true;
        _ = _slideshow.StepAsync(by);
    }

    private void RememberWallpaper(Guid profileId, string path)
    {
        if (string.Equals(_settings.ChosenWallpapers.GetValueOrDefault(profileId), path, StringComparison.OrdinalIgnoreCase)) return;
        _settings.ChosenWallpapers[profileId] = path;
        SaveSettingsSafe();
    }

    public void TogglePaused()
    {
        Paused = !Paused;
        Logger.Info(Paused ? "Scheduling paused by user." : "Scheduling resumed by user.");
        if (!Paused)
        {
            RecordActivity(DescribeProfile(_currentId), "Automation resumed");
            Evaluate("resumed");
        }
        else
        {
            RecordActivity(DescribeProfile(_currentId), "Automation paused");
            UpdateSummary();
        }
    }

    public void ResumeAutomatic()
    {
        _resolver.ClearManual();
        _workspaceHeld = null;
        Paused = false;
        RecordActivity(DescribeProfile(_currentId), "Returned to automatic rules");
        Evaluate("returned to automation");
    }

    public void ProfilesEdited()
    {
        _profiles = _store.LoadAll();
        _activeEvents.Clear();
        _triggers.Reload(_profiles);
        var settingsChanged = false;
        if (_fallbackProfileId.HasValue && !_profiles.Any(p => p.Id == _fallbackProfileId.Value))
        {
            _fallbackProfileId = null;
            _settings.PreferredProfileId = "";
            settingsChanged = true;
        }
        if (_currentId.HasValue && !_profiles.Any(p => p.Id == _currentId.Value))
        {
            Logger.Warn("Active profile was deleted; leaving wallpaper unchanged until the next automatic choice.");
            _currentId = null;
            _settings.LastActiveProfileId = "";
            settingsChanged = true;
        }
        if (settingsChanged)
        {
            SaveSettingsSafe();
        }
        Evaluate("profiles changed", forceReapply: true);
    }

    public Snapshot GetSnapshot() => new(_profiles, _currentId, Paused, _summary);

    public ActivitySnapshot GetActivitySnapshot()
    {
        var next = ProfileResolver.NextBoundary(_timeProvider.GetLocalNow().DateTime, _profiles);
        return new ActivitySnapshot(_profiles.FirstOrDefault(p => p.Id == _currentId), ActivationReason(), Paused,
            next, next.HasValue ? ProfileResolver.ScheduledProfileAt(next.Value, _profiles)?.Name : null,
            _resolver.GetManualOverride(_profiles), _recent.ToArray());
    }

    /// <summary>What the smooth live overlay is currently playing, for the exit handoff.</summary>
    public sealed record LiveHandoff(string MediaPath, FitMode FitMode, bool Muted);

    public LiveHandoff? CaptureLiveHandoff()
    {
        var current = _profiles.FirstOrDefault(p => p.Id == _currentId);
        if (current == null || current.IconFriendlyLive || !WallpaperEngine.IsLiveFile(_currentMediaPath))
        {
            return null;
        }
        // The icons-friendly mode pushes frames into the real wallpaper, which naturally
        // persists after exit — only the smooth overlay needs the detached host.
        return _live.CaptureInfo() is { } info ? new LiveHandoff(info.MediaPath, info.Fit, info.Muted) : null;
    }

    private void OnTriggerStateChanged(Guid profileId, EventTrigger trigger, bool active)
    {
        if (active)
        {
            _activeEvents[trigger.Id] = new ActiveEvent(profileId, trigger, DateTime.UtcNow);
        }
        else
        {
            _activeEvents.Remove(trigger.Id);
        }
        Logger.Info($"Event trigger {(active ? "ACTIVATED" : "cleared")}: {trigger.Describe()} (profile '{DescribeProfile(profileId)}').");
        Evaluate("event trigger change");
    }

    private void Evaluate(string reason, bool forceReapply = false)
    {
        var now = _timeProvider.GetLocalNow().DateTime;
        var manualBefore = _resolver.GetManualOverride(_profiles);
        var decision = _resolver.Resolve(now, _profiles, SnapshotActiveEvents(), _fallbackProfileId);
        if (manualBefore != null && _resolver.GetManualOverride(_profiles) == null)
            RecordActivity(DescribeProfile(manualBefore.ProfileId), "Manual override ended");
        if (_workspaceHeld is { } wanted)
        {
            // Nothing changed for the rules: the workspace's profile stays.
            if (wanted == decision && !forceReapply) { UpdateSummary(); return; }
            _workspaceHeld = null;
        }
        // Pausing freezes automatic changes; an explicit manual switch still works.
        if (Paused && decision.Source != ResolutionSource.Manual)
        {
            var held = _profiles.FirstOrDefault(p => p.Id == _currentId);
            if (forceReapply && held != null) Activate(held, _source == ResolutionSource.Manual ? ResolutionSource.Retained : _source);
            else UpdateSummary();
            return;
        }
        if (decision.ProfileId is Guid id)
        {
            var profile = _profiles.FirstOrDefault(p => p.Id == id);
            if (profile == null)
            {
                Logger.Warn($"Resolved to a missing profile {id}; clearing manual override for this round.");
                _resolver.ClearManual();
            }
            else if (id != _currentId || forceReapply)
            {
                Activate(profile, decision.Source);
                return;
            }
            else
            {
                if (_source != decision.Source)
                {
                    _source = decision.Source;
                    RecordActivity(profile.Name, ActivationReason());
                }
                _source = decision.Source;
            }
        }
        else if (_currentId != null)
        {
            _source = ResolutionSource.Retained;
        }
        UpdateSummary();
    }

    private IReadOnlyCollection<ActiveEventSnapshot> SnapshotActiveEvents()
        => _activeEvents.Values
            .Select(e => new ActiveEventSnapshot(e.ProfileId, e.Trigger, e.Trigger.Priority, e.SinceUtc))
            .ToList();

    private void Activate(WallpaperProfile profile, ResolutionSource source)
    {
        _currentId = profile.Id;
        _source = source;
        _applyWallpaper(profile);
        // A workspace's profile is not where Belie should start next time.
        var temporary = source == ResolutionSource.Workspace || source == ResolutionSource.Manual && _resolver.GetManualOverride(_profiles)?.IsTimed == true;
        if (!temporary) _settings.LastActiveProfileId = profile.Id.ToString();
        if (source == ResolutionSource.Manual && !temporary)
        {
            _fallbackProfileId = profile.Id;
            _settings.PreferredProfileId = profile.Id.ToString();
        }
        SaveSettingsSafe();
        Logger.Info($"Active profile is now '{profile.Name}' (via {source}).");
        RecordActivity(profile.Name, ActivationReason());
        UpdateSummary();
    }

    private void ApplyWallpaper(WallpaperProfile profile)
    {
        // A detached live host (started when the app last exited) must never outlive an
        // activation: this profile is taking over the desktop now.
        LiveHostProcess.StopRunning();
        _slideshow.Stop();
        _currentMediaPath = "";
        _live.Stop();
        _iconSafeLive.Stop();
        // Invalidate any wallpaper apply still queued for the previous profile.
        WallpaperEngine.NextApplyGeneration();
        _stepping = false;
        _slideshow.Start(profile, _settings.ChosenWallpapers.GetValueOrDefault(profile.Id));
    }

    /// <summary>A wallpaper just picked in the switcher, whose transition is shown above the windows.</summary>
    private string? _pickedInView;

    private async void ApplyMedia(string path, WallpaperProfile profile)
    {
        var inView = string.Equals(_pickedInView, path, StringComparison.OrdinalIgnoreCase);
        _pickedInView = null;
        var byHand = _byHand || _stepping;
        _byHand = false;
        if (_stepping) { _stepping = false; RememberWallpaper(profile.Id, path); }
        // GIFs discovered in a folder retain their existing static slideshow behavior.
        var live = WallpaperEngine.IsLiveFile(path) && (!Directory.Exists(profile.FolderPath)
            || profile.AdditionalWallpaperPaths.Contains(path, StringComparer.OrdinalIgnoreCase));
        var generation = WallpaperEngine.NextApplyGeneration();
        bool Wanted() => generation == WallpaperEngine.ApplyGeneration && _currentId == profile.Id && !_disposed;
        // Changing the wallpaper makes Explorer redraw and a transition uses the graphics card, both of which a game would feel.
        // A change of its own accord waits until the game is left, and nothing is prepared for it before then.
        if (!byHand && !inView && GameGuard.GameInFront())
        {
            Logger.Info($"Waiting for the game or full-screen app to be left before changing to {Path.GetFileName(path)}: {DesktopLayer.CoveringApp() ?? "it"} is in front.");
            if (!await WallpaperTransition.WaitForDesktopAsync(GameGuard.GameInFront, Wanted, TimeSpan.FromSeconds(1), looks: 3)) return;
        }
        if (live)
        {
            var media = new WallpaperProfile { FolderPath = path, FitMode = profile.FitMode,
                VideoMuted = profile.VideoMuted, IconFriendlyLive = profile.IconFriendlyLive };
            // Live wallpaper: either the smooth overlay (covers the desktop icons) or the
            // icons-friendly mode that updates the real wallpaper itself.
            if (profile.IconFriendlyLive)
            {
                _live.Stop();
                _iconSafeLive.Start(media);
            }
            else
            {
                _iconSafeLive.Stop();
                _live.Start(media);
            }
        }
        else
        {
            // A video's last frame is not a wallpaper, so there is no picture to change from.
            var style = _live.IsActive || _iconSafeLive.IsActive ? WallpaperTransitionStyle.None : _settings.TransitionFor(profile.Id, Random.Shared);
            // A change of its own accord waits for the desktop to show, so its transition is seen rather than missed behind an app.
            if (!byHand && !inView && WallpaperTransition.Shows(style) && DesktopLayer.IsDesktopHidden())
            {
                Logger.Info($"Waiting for the desktop to show before changing to {Path.GetFileName(path)}: {DesktopLayer.CoveringApp() ?? "windows"} covered it.");
                _transition.Ready(path, profile.FitMode, style); // Prepared while it waits, so it starts the moment the desktop shows.
                if (!await WallpaperTransition.WaitForDesktopAsync(() => DesktopLayer.IsDesktopHidden() || GameGuard.GameInFront(), Wanted,
                    TimeSpan.FromMilliseconds(400), looks: 2)) return;
            }
            // Belie's own window in front would hide a transition played just above the desktop, so it plays above the windows, as a pick does.
            if (!inView && WallpaperTransition.Shows(style) && DesktopLayer.IsHiddenOnlyByUs()) inView = true;
            _live.Stop();
            _iconSafeLive.Stop();
            if (!await _transition.ChangeAsync(path, profile.FitMode, style,
                () => WallpaperEngine.SetWallpaperAsync(path, profile.FitMode, generation), inView)) return;
        }
        if (generation != WallpaperEngine.ApplyGeneration || _currentId != profile.Id) return;
        _currentMediaPath = path;
        WallpaperChanged?.Invoke(profile.Id, path);
        UpdateSummary();
    }

    private string ActivationReason() => _currentId == null ? "Choose a profile to get started." : _source switch
    {
        ResolutionSource.Manual => _resolver.GetManualOverride(_profiles)?.IsTimed == true ? "Temporary manual override" : "Manual choice",
        ResolutionSource.Event => "Event trigger: " + (_activeEvents.Values.Where(e => e.ProfileId == _currentId)
            .OrderByDescending(e => e.Trigger.Priority).ThenByDescending(e => e.SinceUtc).FirstOrDefault()?.Trigger.Describe() ?? "active condition"),
        ResolutionSource.Fallback => "Your default profile — no schedule or event is active",
        ResolutionSource.Retained => "No automatic rule matched — keeping the current wallpaper",
        ResolutionSource.Restored => "Restored your previous profile",
        ResolutionSource.Workspace => "Opened with its workspace — schedules and triggers still run",
        _ => "Active schedule rule"
    };

    private void RecordActivity(string profileName, string reason)
    {
        _recent.Insert(0, new ActivityEntry(_timeProvider.GetLocalNow().DateTime, profileName, reason));
        if (_recent.Count > 20) _recent.RemoveAt(_recent.Count - 1);
    }

    private void SaveSettingsSafe()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            Logger.Error("Saving settings.json failed.", ex);
        }
    }

    private void UpdateSummary()
    {
        var state = Paused ? "PAUSED" : "auto";
        var sourceText = _source switch
        {
            ResolutionSource.Manual => "manual",
            ResolutionSource.Event => "event",
            ResolutionSource.Fallback => "default",
            ResolutionSource.Retained => "unchanged",
            ResolutionSource.Restored => "restored",
            ResolutionSource.Workspace => "workspace",
            _ => "schedule",
        };
        var next = ProfileResolver.NextBoundary(_timeProvider.GetLocalNow().DateTime, _profiles);
        var boundaryText = next.HasValue ? $" | next boundary {next.Value:g}" : "";
        var liveText = (_live.IsActive || _iconSafeLive.IsActive) ? " | live" : "";
        _summary = $"Active: {DescribeProfile(_currentId)} ({sourceText}) | Mode: {state}{liveText}{boundaryText}";
        _tickTimer.Interval = _resolver.GetManualOverride(_profiles)?.IsTimed == true ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(20);
        StateChanged?.Invoke();
    }

    private string DescribeProfile(Guid? id)
    {
        if (id == null)
        {
            return "(none)";
        }
        var profile = _profiles.FirstOrDefault(x => x.Id == id.Value);
        return profile?.Name ?? "(deleted)";
    }

    private bool _disposed;

    public void Dispose()
    {
        _disposed = true;
        _tickTimer.Stop();
        _triggers.Dispose();
        _slideshow.Dispose();
        _transition.Dispose();
        _live.Dispose();
        _iconSafeLive.Dispose();
    }
}
