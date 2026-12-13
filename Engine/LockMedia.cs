using Windows.Media.Control;
using WallpaperProfiles.Infrastructure;

namespace WallpaperProfiles.Engine;

/// <summary>
/// Pauses whatever is playing (music, videos, anything Windows' media controls know of) while the lock screen is up, and
/// plays again only what it paused, so something that was already paused stays paused.
/// </summary>
internal static class LockMedia
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    /// <summary>Whether something was paused for the lock screen in this process, so the card still shows it.</summary>
    public static bool PausedSomething { get; private set; }

    /// <summary>
    /// The music was played, paused or skipped from the lock screen's own controls. Then what happens to it is the
    /// person's choice, and unlocking does not play again what was paused at the start.
    /// </summary>
    public static bool TakenOver { get; set; }

    /// <summary>Pauses every session that is playing. Returns the apps that were paused.</summary>
    public static async Task<IReadOnlyList<string>> PauseAsync()
    {
        var paused = new List<string>();
        TakenOver = false;
        try
        {
            using var cancel = new CancellationTokenSource(Patience);
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancel.Token);
            foreach (var session in manager.GetSessions())
            {
                var playback = session.GetPlaybackInfo();
                if (playback.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) continue;
                var done = playback.Controls.IsPauseEnabled ? await session.TryPauseAsync().AsTask(cancel.Token)
                    : playback.Controls.IsPlayPauseToggleEnabled && await session.TryTogglePlayPauseAsync().AsTask(cancel.Token);
                if (done) paused.Add(session.SourceAppUserModelId);
            }
        }
        catch (Exception ex) { Logger.Warn("The lock screen could not pause what was playing: " + ex.Message); }
        PausedSomething = paused.Count > 0;
        if (paused.Count > 0) Logger.Info($"Lock screen paused {paused.Count} playing {(paused.Count == 1 ? "app" : "apps")}.");
        return paused;
    }

    /// <summary>Plays again what <see cref="PauseAsync"/> paused, if it is still there and still paused.</summary>
    public static async Task ResumeAsync(IReadOnlyList<string> apps)
    {
        PausedSomething = false;
        if (apps.Count == 0 || TakenOver) return;
        try
        {
            using var cancel = new CancellationTokenSource(Patience);
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancel.Token);
            foreach (var session in manager.GetSessions())
            {
                if (!apps.Contains(session.SourceAppUserModelId)) continue;
                var playback = session.GetPlaybackInfo();
                if (playback.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused) continue;
                if (playback.Controls.IsPlayEnabled) await session.TryPlayAsync().AsTask(cancel.Token);
                else if (playback.Controls.IsPlayPauseToggleEnabled) await session.TryTogglePlayPauseAsync().AsTask(cancel.Token);
            }
        }
        catch (Exception ex) { Logger.Warn("The lock screen could not play again what it paused: " + ex.Message); }
    }
}
