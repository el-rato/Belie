using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace WallpaperProfiles.Infrastructure;

/// <summary>
/// Lets go of the graphics card while none of this process's windows shows. Once WPF has drawn one window on the card it
/// keeps the card open for good, through hiding and closing, and a laptop cannot change its graphics mode (Lenovo
/// Vantage's GPU Working Mode, for one) while an app holds the built-in chip. Drawing on the processor lets it go.
/// A window has to be put back on the card before it shows: one that shows while drawing on the processor stays there,
/// and a see-through window drawn without the card stutters.
/// </summary>
internal static class GraphicsRelease
{
    /// <summary>Long enough that closing one window to open another does not drop and take the card again.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);
    private static readonly ConditionalWeakTable<Window, object> Watched = new();
    private static DispatcherTimer? _timer;
    private static bool _released;

    internal static bool IsReleased => _released;

    /// <summary>Starts watching the windows of the calling thread's app. Call once, after the process's render mode is set.</summary>
    public static void Start()
    {
        if (_timer != null) return;
        _timer = new DispatcherTimer { Interval = Quiet };
        _timer.Tick += (_, _) => { _timer.Stop(); ReleaseIfNothingShows(); };
        // Loaded comes before a new window is first drawn; IsVisibleChanged before a hidden one is drawn again.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnWindowLoaded));
        _timer.Start(); // Started in the tray, nothing may show for a long time.
    }

    private static void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window) return;
        Acquire();
        if (Watched.TryGetValue(window, out _)) return;
        Watched.Add(window, window);
        window.IsVisibleChanged += (_, args) => { if ((bool)args.NewValue) Acquire(); else Later(); };
        window.Closed += (_, _) => Later();
    }

    private static void Acquire()
    {
        _timer?.Stop();
        if (!_released) return;
        _released = false;
        RenderOptions.ProcessRenderMode = RenderMode.Default;
        Logger.Info("A window is showing; drawing on the graphics card again.");
    }

    private static void Later()
    {
        if (_released || _timer == null) return;
        _timer.Stop();
        _timer.Start();
    }

    private static void ReleaseIfNothingShows()
    {
        if (_released || System.Windows.Application.Current is not { } app) return;
        if (app.Windows.Cast<Window>().Any(window => window.IsVisible)) return; // Its hiding or closing asks again.
        _released = true;
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        Logger.Info("No window is showing; the graphics card is let go so the laptop can change graphics mode.");
    }
}
