using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallpaperProfiles.Infrastructure;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace WallpaperProfiles.Engine;

/// <summary>A notification for the island: which app, who or what it is about, and what it says.</summary>
internal sealed record IslandNotice(string App, string Title, string Body, ImageSource? Logo, int More = 0);

/// <summary>
/// Notices new Windows notifications, such as a WhatsApp message, for the island. Windows only tells packaged apps when
/// one arrives, so Belie looks at the list each second instead. Notifications already there when it starts are not news.
/// Windows decides whether apps may read notifications, in Settings &gt; Privacy &amp; security &gt; Notifications.
/// </summary>
internal sealed class NotificationWatcher
{
    private HashSet<uint>? _seen;
    private bool _busy, _warned;
    private DateTime _quietUntil;

    /// <summary>Why notifications cannot be read, in words for the settings page; empty when they can.</summary>
    public static string Problem { get; private set; } = "";

    /// <summary>The newest notification since the last look, or null when there is none.</summary>
    /// <param name="ignore">Apps whose notifications stay off the island, by name.</param>
    public async Task<IslandNotice?> CheckAsync(IReadOnlyCollection<string> ignore)
    {
        if (_busy || DateTime.UtcNow < _quietUntil) return null;
        _busy = true;
        try
        {
            var listener = UserNotificationListener.Current;
            var access = listener.GetAccessStatus();
            if (access == UserNotificationListenerAccessStatus.Unspecified) access = await listener.RequestAccessAsync();
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                Problem = "Windows does not let apps read notifications. Turn on Notification access in Windows Settings > Privacy & security > Notifications.";
                Warn(Problem);
                _quietUntil = DateTime.UtcNow.AddSeconds(30);
                return null;
            }
            Problem = "";
            var all = await listener.GetNotificationsAsync(NotificationKinds.Toast);
            var first = _seen == null;
            _seen ??= new HashSet<uint>();
            var fresh = all.Where(item => _seen.Add(item.Id)).ToList();
            // Forget the ones that were cleared, so the list does not grow forever.
            _seen.IntersectWith(all.Select(item => item.Id));
            if (first) return null;
            var shown = fresh.Where(item => !Ignored(item, ignore)).OrderBy(item => item.CreationTime).ToList();
            if (shown.Count == 0) return null;
            var newest = shown[^1];
            var notice = await Read(newest);
            return notice == null ? null : notice with { More = shown.Count - 1 };
        }
        catch (Exception ex)
        {
            Problem = "Windows notifications could not be read.";
            Warn(Problem + " " + ex.Message);
            _quietUntil = DateTime.UtcNow.AddSeconds(30);
            return null;
        }
        finally { _busy = false; }
    }

    private void Warn(string message)
    {
        if (_warned) return;
        _warned = true;
        Logger.Warn(message);
    }

    private static string AppName(UserNotification item)
    {
        try { return item.AppInfo?.DisplayInfo?.DisplayName ?? ""; }
        catch (Exception) { return ""; }
    }

    internal static bool Ignores(string app, IReadOnlyCollection<string> ignore) =>
        app.Length > 0 && ignore.Any(name => name.Length > 0 && (app.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(app, StringComparison.OrdinalIgnoreCase)));

    private static bool Ignored(UserNotification item, IReadOnlyCollection<string> ignore) => Ignores(AppName(item), ignore);

    private static async Task<IslandNotice?> Read(UserNotification item)
    {
        var texts = item.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements()
            .Select(text => text.Text?.Trim() ?? "").Where(text => text.Length > 0).ToList() ?? new List<string>();
        var app = AppName(item);
        if (texts.Count == 0 && app.Length == 0) return null;
        var title = texts.Count > 0 ? texts[0] : app;
        var body = string.Join("  ", texts.Skip(1)).Replace('\n', ' ').Replace('\r', ' ');
        ImageSource? logo = null;
        try
        {
            var reference = item.AppInfo?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(64, 64));
            if (reference != null)
            {
                using var stream = (await reference.OpenReadAsync()).AsStream();
                var memory = new MemoryStream();
                await stream.CopyToAsync(memory);
                memory.Position = 0;
                var image = new BitmapImage();
                image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = memory; image.DecodePixelHeight = 64; image.EndInit();
                image.Freeze();
                logo = image;
            }
        }
        catch (Exception) { logo = null; }
        return new IslandNotice(app, title, body, logo);
    }
}
