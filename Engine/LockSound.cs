using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using WallpaperProfiles.Infrastructure;

namespace WallpaperProfiles.Engine;

/// <summary>
/// Keeps other apps quiet while the lock screen is up: calls ringing, notifications, anything with sound. Pausing media
/// does not reach a call's ringtone, which is not a media session, so each app's own sound is muted in the Windows mixer
/// instead, including sounds that start while the screen is up. Only what this muted is unmuted again; an app that was
/// already muted stays muted.
/// </summary>
internal sealed class LockSound : IDisposable
{
    private readonly System.Windows.Threading.Dispatcher _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    private readonly MMDeviceEnumerator? _devices;
    private readonly List<MMDevice> _speakers = new();
    private readonly Dictionary<string, AudioSessionControl> _muted = new();
    private readonly System.Windows.Threading.DispatcherTimer _again = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly uint _own = (uint)Environment.ProcessId;
    private readonly HashSet<uint> _allowed = new();
    private bool _done;

    /// <summary>The one in use while the lock screen is up, so its music controls can let the player be heard.</summary>
    public static LockSound? Current { get; private set; }

    private LockSound()
    {
        try
        {
            _devices = new MMDeviceEnumerator();
            foreach (var device in _devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                _speakers.Add(device);
                // A new sound, such as a call starting to ring, is muted the moment it appears.
                device.AudioSessionManager.OnSessionCreated += Created;
            }
        }
        catch (Exception ex) { Logger.Warn("The lock screen could not reach the sound mixer: " + ex.Message); }
        Mute();
        // In case a new sound was missed, the mixer is looked over again every little while.
        _again.Tick += (_, _) => Mute();
        _again.Start();
    }

    /// <summary>Mutes every other app now and any that starts making sound until <see cref="Dispose"/>.</summary>
    public static LockSound Start() => Current = new();

    /// <summary>
    /// The person chose to play music from the lock screen: the app named (as Windows' media controls name it) is
    /// unmuted and left alone from now on. Every other app stays quiet.
    /// </summary>
    public void Allow(string appId)
    {
        if (_done || appId.Length == 0) return;
        var player = WindowsNowPlayingSource.PlayerName(appId);
        foreach (var device in _speakers)
        {
            try
            {
                var sessions = device.AudioSessionManager.Sessions;
                for (var i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    var pid = session.GetProcessID;
                    if (pid == 0 || pid == _own || !IsPlayer(pid, player)) continue;
                    _allowed.Add(pid);
                    var id = device.ID + "|" + session.GetSessionInstanceIdentifier;
                    // Unmuted only if this muted it; one the person had muted stays muted.
                    if (_muted.Remove(id)) session.SimpleAudioVolume.Mute = false;
                }
            }
            catch (Exception ex) { Logger.Warn("The lock screen could not let the music be heard: " + ex.Message); }
        }
    }

    /// <summary>Whether the process is the player: Spotify.exe for "Spotify", and also for "SpotifyAB.SpotifyMusic".</summary>
    private static bool IsPlayer(uint pid, string player)
    {
        try
        {
            var name = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
            return name.Length > 0 && (player.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(player, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    /// <summary>How many sounds this has muted, for tests.</summary>
    internal int Muted => _muted.Count;

    private void Created(object sender, IAudioSessionControl session) => _dispatcher.BeginInvoke(Mute);

    private void Mute()
    {
        if (_done) return;
        foreach (var device in _speakers)
        {
            try
            {
                var manager = device.AudioSessionManager;
                manager.RefreshSessions();
                var sessions = manager.Sessions;
                for (var i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    try
                    {
                        var id = device.ID + "|" + session.GetSessionInstanceIdentifier;
                        if (_muted.ContainsKey(id) || session.GetProcessID == _own || _allowed.Contains(session.GetProcessID) || session.State == AudioSessionState.AudioSessionStateExpired) continue;
                        if (session.SimpleAudioVolume.Mute) continue;
                        session.SimpleAudioVolume.Mute = true;
                        _muted[id] = session;
                    }
                    catch (Exception ex) { Logger.Warn("The lock screen could not mute a sound: " + ex.Message); }
                }
            }
            catch (Exception ex) { Logger.Warn("The lock screen could not look over the sound mixer: " + ex.Message); }
        }
    }

    /// <summary>Unmutes what this muted.</summary>
    public void Dispose()
    {
        if (_done) return;
        _done = true;
        if (ReferenceEquals(Current, this)) Current = null;
        _again.Stop();
        foreach (var device in _speakers)
        {
            try { device.AudioSessionManager.OnSessionCreated -= Created; } catch { }
        }
        foreach (var session in _muted.Values)
        {
            // A sound that ended while the screen was up is gone, and there is nothing to unmute.
            try { session.SimpleAudioVolume.Mute = false; } catch { }
        }
        if (_muted.Count > 0) Logger.Info($"Lock screen unmuted {_muted.Count} {(_muted.Count == 1 ? "sound" : "sounds")}.");
        _muted.Clear();
        foreach (var device in _speakers) device.Dispose();
        _speakers.Clear();
        _devices?.Dispose();
    }
}
