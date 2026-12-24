using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using WallpaperProfiles.Workspaces;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MenuItem = System.Windows.Controls.MenuItem;
using Orientation = System.Windows.Controls.Orientation;

namespace WallpaperProfiles.UI;

/// <summary>Lays modules out in a row. Modules with long text give way first, and any that still do not fit are left out.</summary>
internal sealed class BarRow : System.Windows.Controls.Panel
{
    private const double Shortest = 70;
    private readonly HashSet<UIElement> _omitted = new();
    public double Spacing { get; set; }
    /// <summary>The width below which something has to be left out.</summary>
    public double Firm { get; private set; }
    public IReadOnlyCollection<UIElement> Omitted => _omitted;
    public static readonly DependencyProperty ShrinksProperty = DependencyProperty.RegisterAttached("Shrinks", typeof(bool), typeof(BarRow), new PropertyMetadata(false));

    private UIElement[] Shown => InternalChildren.Cast<UIElement>().Where(child => child.Visibility != Visibility.Collapsed).ToArray();

    protected override System.Windows.Size MeasureOverride(System.Windows.Size available)
    {
        var shown = Shown;
        double used = 0, height = 0;
        Firm = Spacing * Math.Max(0, shown.Length - 1);
        _omitted.Clear();
        foreach (var child in InternalChildren.Cast<UIElement>().Where(child => !shown.Contains(child))) child.Measure(available);
        foreach (var child in shown) child.Measure(new System.Windows.Size(double.PositiveInfinity, available.Height));
        double Least(UIElement child) => (bool)child.GetValue(ShrinksProperty) ? Math.Min(child.DesiredSize.Width, Shortest) : child.DesiredSize.Width;
        var order = shown.OrderBy(child => (bool)child.GetValue(ShrinksProperty)).ToArray();
        // One long text leaves the other texts what they need.
        var reserved = order.Where(child => (bool)child.GetValue(ShrinksProperty)).Sum(child => Least(child) + Spacing);
        foreach (var child in order)
        {
            var shrinks = (bool)child.GetValue(ShrinksProperty);
            var spacing = used > 0 ? Spacing : 0;
            var room = Math.Max(0, available.Width - used - spacing);
            var wanted = child.DesiredSize.Width;
            var least = Least(child);
            Firm += least;
            if (shrinks) { reserved -= least + Spacing; room = Math.Max(Math.Min(room, least), room - reserved); }
            // Rounding to whole pixels may take a little off what was asked for.
            if (least > room + 1.5)
            {
                child.Measure(new System.Windows.Size(0, 0));
                _omitted.Add(child);
                continue;
            }
            if (wanted > room + 1.5) child.Measure(new System.Windows.Size(Math.Max(room, Math.Min(wanted, least)), available.Height));
            used += spacing + child.DesiredSize.Width; height = Math.Max(height, child.DesiredSize.Height);
        }
        return new System.Windows.Size(Math.Min(used, available.Width), height);
    }

    // The row may be able to have more room than it was given, even when its own width stays as it is.
    protected override void OnChildDesiredSizeChanged(UIElement child)
    {
        base.OnChildDesiredSizeChanged(child);
        (Parent as UIElement)?.InvalidateMeasure();
        ((Parent as FrameworkElement)?.Parent as UIElement)?.InvalidateMeasure();
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size final)
    {
        double x = 0;
        foreach (var child in Shown)
        {
            if (_omitted.Contains(child)) { child.Arrange(new Rect(0, 0, 0, 0)); continue; }
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, final.Height));
            x += child.DesiredSize.Width + Spacing;
        }
        return final;
    }
}

/// <summary>
/// The three parts of the bar. The middle one is centered, and moves aside only when a side would otherwise have to
/// leave something out. Long text alone does not move it.
/// </summary>
internal sealed class BarSections : System.Windows.Controls.Panel
{
    private readonly (Border Frame, BarRow Row) _start, _middle, _end;
    private double _startWidth, _endWidth;

    public BarSections((Border, BarRow) start, (Border, BarRow) middle, (Border, BarRow) end)
    {
        (_start, _middle, _end) = (start, middle, end);
        foreach (var part in new[] { _start, _middle, _end }) Children.Add(part.Frame);
    }

    protected override System.Windows.Size MeasureOverride(System.Windows.Size available)
    {
        double Wanted((Border Frame, BarRow Row) part, out double firm)
        {
            part.Frame.Measure(new System.Windows.Size(double.PositiveInfinity, available.Height));
            firm = part.Frame.DesiredSize.Width - part.Row.DesiredSize.Width + part.Row.Firm;
            return part.Frame.DesiredSize.Width;
        }
        var middle = Math.Min(Wanted(_middle, out _), available.Width);
        var rest = available.Width - middle;
        var half = rest / 2;
        var start = Math.Min(Wanted(_start, out var startFirm), Math.Max(half, startFirm));
        var end = Math.Min(Wanted(_end, out var endFirm), Math.Max(half, endFirm));
        if (start + end > rest)
        {
            if (start <= half) end = rest - start;
            else if (end <= half) start = rest - end;
            else start = end = half;
        }
        (_startWidth, _endWidth) = (start, end);
        _middle.Frame.Measure(new System.Windows.Size(middle, available.Height));
        _start.Frame.Measure(new System.Windows.Size(start, available.Height));
        _end.Frame.Measure(new System.Windows.Size(end, available.Height));
        return new System.Windows.Size(start + middle + end, Children.Cast<UIElement>().Max(child => child.DesiredSize.Height));
    }

    protected override System.Windows.Size ArrangeOverride(System.Windows.Size final)
    {
        var middle = _middle.Frame.DesiredSize.Width;
        var x = Math.Max(_startWidth, Math.Min((final.Width - middle) / 2, final.Width - _endWidth - middle));
        _start.Frame.Arrange(new Rect(0, 0, _start.Frame.DesiredSize.Width, final.Height));
        _middle.Frame.Arrange(new Rect(x, 0, middle, final.Height));
        _end.Frame.Arrange(new Rect(Math.Max(0, final.Width - _end.Frame.DesiredSize.Width), 0, _end.Frame.DesiredSize.Width, final.Height));
        return final;
    }
}

/// <summary>The docked bar on one monitor. It only displays state; <see cref="TopBarHost"/> decides what happens.</summary>
internal sealed partial class TopBarWindow : Window
{
    private sealed record View(BarModule Module, BarElement Element, BarFrame Frame, FrameworkElement Content, TextBlock? Icon, TextBlock? Text);

    private readonly Border _bar = new();
    private readonly BarFrame _left = new(), _center = new(), _right = new();
    private readonly BarRow _leftRow = new(), _centerRow = new(), _rightRow = new();
    private readonly StackPanel _buttonRow = new() { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
    private readonly Border _pill = new() { HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
    private readonly Grid _workspaces = new() { Background = Brushes.Transparent };
    private readonly System.Diagnostics.Stopwatch _pillClock = new();
    private double _pillFromLeft, _pillFromRight, _pillLeft, _pillRight, _pillToLeft = double.NaN, _pillToRight;
    private readonly List<(Button Button, TextBlock Text)> _buttons = new();
    private readonly List<View> _views = new();
    private readonly Border _cover = new() { CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private Button? _previous, _toggle, _next;
    private readonly Popup _popup = new() { AllowsTransparency = true, StaysOpen = true, PopupAnimation = PopupAnimation.None };
    private readonly DispatcherTimer _popupClose = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private TopBarSettings _settings = new TopBarSettings().Normalize();
    private IReadOnlyList<WorkspaceState> _states = Array.Empty<WorkspaceState>();
    private string _titleText = "";
    private NowPlayingState? _playing;
    private SystemSnapshot? _reading;
    private WeatherReport? _weather;
    private bool _rebuilt;
    private AppBar? _dock;
    private IntPtr _handle;
    private System.Drawing.Rectangle _screen;
    private Brush _accent = Brushes.White, _ink = Brushes.Black, _text = Brushes.White, _fill = Brushes.Black, _border = Brushes.Gray;
    private BarStylesheet _sheet = BarStylesheet.Parse("");
    private string _css = "";
    private BarPalette _palette = new(Colors.Black, Colors.White, Colors.White, Colors.Gray);
    private BarElement _barElement = new("bar");
    private BarLook _barLook = new();
    private readonly Dictionary<BarModule, (string Text, string Tip)> _scripts = new();
    private readonly List<(Border Dot, double Width)> _dots = new();

    public string Monitor { get; }
    public event Action<int>? WorkspaceChosen;
    public event Action<int>? WorkspaceScrolled;
    public event Action<int>? WindowSent;
    public event Action<PlaybackCommand>? MediaCommand;
    public event Action<string>? LauncherClicked;
    public event Action? MuteClicked, SettingsClicked, HideClicked, BluetoothClicked, ConnectionsChanged;
    private bool _holdPopup;
    private int _awayTicks;
    public event Action<int>? VolumeScrolled;
    internal bool PopupOpen => _popup.IsOpen;
    internal Func<INowPlayingSource>? PlayerSource { get; set; }
    /// <summary>Shows made-up sound, for pictures of the bar that are not the bar.</summary>
    internal bool IsPreview { get; init; }
    /// <summary>What the stylesheet says that could not be understood.</summary>
    internal IReadOnlyList<string> StyleProblems => _sheet.Problems;

    /// <summary>What a workspace's button shows when hovered: how it looked when it was left, and its windows.</summary>
    internal Func<int, WorkspacePreview?>? Preview { get; set; }

    public TopBarWindow(string monitor)
    {
        Monitor = monitor;
        Title = "Belie top bar";
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Topmost = true; UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _workspaces.Children.Add(_pill); _workspaces.Children.Add(_buttonRow);
        _buttonRow.SizeChanged += (_, _) => MovePill(animate: false);
        _workspaces.MouseWheel += (_, e) => { if (Module(BarModuleKind.Workspaces)?.Option("scrolls", true) == false) return; WorkspaceScrolled?.Invoke(e.Delta > 0 ? -1 : 1); e.Handled = true; };
        _left.Child = _leftRow; _left.HorizontalAlignment = HorizontalAlignment.Left;
        _center.Child = _centerRow; _center.HorizontalAlignment = HorizontalAlignment.Center;
        _right.Child = _rightRow; _right.HorizontalAlignment = HorizontalAlignment.Right;
        _bar.Child = new BarSections((_left, _leftRow), (_center, _centerRow), (_right, _rightRow)); Content = _bar;
        _bar.VerticalAlignment = VerticalAlignment.Top;
        _bar.RenderTransform = _slide;
        _autoHide.Tick += (_, _) => { if (_settings.AutoHide && !_covered) CheckAutoHide(); else CheckFullscreen(); };

        _popupClose.Tick += (_, _) =>
        {
            if (_holdPopup || _popup.Child is { IsMouseOver: true } || _popup.PlacementTarget is { IsMouseOver: true } || _popup.Child is { IsMouseCaptureWithin: true }
                || MouseOnTheWayToPopup()) { _awayTicks = 0; return; }
            // Away for two looks in a row, so slipping off the edge for a moment does not close it.
            if (++_awayTicks < 2) return;
            _awayTicks = 0;
            FadePopup();
        };

        var menu = new ContextMenu();
        var settings = new MenuItem { Header = "Top bar settings" };
        settings.Click += (_, _) => SettingsClicked?.Invoke();
        var hide = new MenuItem { Header = "Turn off top bar" };
        hide.Click += (_, _) => HideClicked?.Invoke();
        menu.Items.Add(settings); menu.Items.Add(hide);
        ContextMenu = menu;

        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            var style = NativeMethods.GetWindowLong(_handle, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLong(_handle, NativeMethods.GWL_EXSTYLE,
                (style | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE) & ~NativeMethods.WS_EX_APPWINDOW);
            _dock = new AppBar(HwndSource.FromHwnd(_handle));
            // The shell's notice comes late or not at all for some apps, so it only prompts a look of the bar's own.
            _dock.FullscreenChanged += _ => CheckFullscreen();
            Place(_screen);
        };
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => Place(_screen));
        AwakeChanged += ShowAwake; FocusChanged += ShowFocus;
        Closed += (_, _) => { _autoHide.Stop(); _osdHide.Stop(); _osd.IsOpen = false; ClosePopup(); EndSweep(); CompositionTarget.Rendering -= DrawPill; _dock?.Dispose(); AwakeChanged -= ShowAwake; FocusChanged -= ShowFocus; };
    }

    private bool _covered;
    /// <summary>Whether a full-screen app hides this bar, so nothing on it needs to be kept up to date.</summary>
    internal bool Covered => _covered;
    internal event Action? Uncovered;

    // Auto-hide: the bar draws over windows and slides out of their way.
    private readonly DispatcherTimer _autoHide = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly System.Windows.Media.TranslateTransform _slide = new();
    private bool _tucked;
    private long? _atEdgeSince;
    private System.Drawing.Point _restingAt;
    private long _lastWanted, _lastFree;
    /// <summary>Whether someone brought the bar back on purpose. Only then does the pointer over it keep it there.</summary>
    private bool _called;
    /// <summary>
    /// How long the pointer must rest, still, at the edge before the bar comes back. Browser tabs live at that edge, so
    /// moving along them or clicking one never calls the bar; only stopping there does.
    /// </summary>
    private const int RevealDelay = 650;
    /// <summary>How far the pointer may drift while resting, in pixels.</summary>
    private const int RestSlack = 3;
    /// <summary>How long the bar stays after the pointer leaves it.</summary>
    private const int HideDelay = 250;
    /// <summary>How long it waits once a window comes under it: just enough that dragging a window past does not make it flicker.</summary>
    private const int MakeWayDelay = 120;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint point);
    private struct CursorPoint { public int X, Y; }

    private void CheckAutoHide()
    {
        if (_screen.IsEmpty || _handle == IntPtr.Zero || !GetCursorPos(out var cursor)) return;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        var strip = (int)Math.Round(FullHeight * scale);
        var bottom = _settings.Edge == TopBarEdge.Bottom;
        var bar = bottom ? System.Drawing.Rectangle.FromLTRB(_screen.Left, _screen.Bottom - strip, _screen.Right, _screen.Bottom)
            : new System.Drawing.Rectangle(_screen.X, _screen.Y, _screen.Width, strip);
        var point = new System.Drawing.Point(cursor.X, cursor.Y);
        var now = Environment.TickCount64;
        var atEdge = point.X >= _screen.Left && point.X < _screen.Right && (bottom ? point.Y >= _screen.Bottom - 2 : point.Y <= _screen.Top + 1);
        var pressed = (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;
        _atEdgeSince = Resting(_atEdgeSince, _restingAt, point, atEdge, pressed, now);
        if (_atEdgeSince == now) _restingAt = point;
        if (_tucked && _atEdgeSince is { } since && now - since >= RevealDelay) _called = true;
        // Over the bar it stays, but only when it was called: a bar that came back because the edge was clear steps
        // aside as soon as a window takes that space, even with the pointer there, so the app's tabs can be reached.
        var busy = bar.Contains(point) && !_tucked && _called || _popup.IsOpen || ContextMenu?.IsOpen == true;
        if (busy || _called && _tucked) _lastWanted = now;
        var (fullscreen, underneath) = Look(bar);
        ShowCovered(fullscreen);
        if (!underneath) _lastFree = now;
        // Back at once when wanted or when nothing is under it; away soon after a window comes under it, and a little
        // later after the pointer leaves it.
        var stay = _tucked ? now == _lastWanted || now == _lastFree : now - _lastWanted <= HideDelay || now - _lastFree <= MakeWayDelay;
        Tuck(!stay);
        if (_tucked) _called = false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    /// <summary>
    /// Since when the pointer has rested at the edge, or null. Moving more than a few pixels or pressing a button starts
    /// the wait again, so working along the top of an app never counts as resting.
    /// </summary>
    internal static long? Resting(long? since, System.Drawing.Point restingAt, System.Drawing.Point point, bool atEdge, bool pressed, long now)
    {
        if (!atEdge || pressed) return null;
        if (since == null || Math.Abs(point.X - restingAt.X) > RestSlack || Math.Abs(point.Y - restingAt.Y) > RestSlack) return now;
        return since;
    }

    /// <summary>One window as seen from the bar: what it is, where it is, and whether it floats over the rest.</summary>
    internal readonly record struct ScreenWindow(string ClassName, System.Drawing.Rectangle Bounds, bool Topmost, bool Foreground);

    /// <summary>
    /// What is on the bar's monitor, from the top window down. Full screen when the first app there covers the monitor;
    /// small windows that float over everything (a picture-in-picture video, a mini player) are looked past. Underneath
    /// when any app reaches into the bar's strip, not only the one in front: a dialog in front of a maximized window
    /// leaves the window still under the bar.
    /// </summary>
    internal static (bool Fullscreen, bool Underneath) Read(IEnumerable<ScreenWindow> fromTop, System.Drawing.Rectangle monitor, System.Drawing.Rectangle strip)
    {
        bool? fullscreen = null;
        var underneath = false;
        foreach (var window in fromTop)
        {
            if (window.ClassName.Length == 0 || ShellClasses.Contains(window.ClassName) || !window.Bounds.IntersectsWith(monitor)) continue;
            var covers = IsFullscreenApp(window.ClassName, window.Bounds, monitor);
            if (fullscreen == null && (covers || !window.Topmost)) fullscreen = covers;
            if (window.Bounds.IntersectsWith(strip) && (!window.Topmost || window.Foreground)) underneath = true;
        }
        return (fullscreen ?? false, underneath);
    }

    /// <summary>Reads the windows on this monitor, top first. Belie's own windows, its live wallpaper among them, do not count.</summary>
    private (bool Fullscreen, bool Underneath) Look(System.Drawing.Rectangle strip)
    {
        if (_handle == IntPtr.Zero || MonitorBounds(_handle) is not { } monitor) return (false, false);
        var front = NativeMethods.GetForegroundWindow();
        var windows = new List<ScreenWindow>();
        NativeMethods.EnumWindows((window, _) =>
        {
            if (!NativeMethods.IsWindowVisible(window) || NativeMethods.IsIconic(window)) return true;
            var style = NativeMethods.GetWindowLong(window, NativeMethods.GWL_EXSTYLE);
            if ((style & NativeMethods.WS_EX_TOOLWINDOW) != 0 && window != front) return true;
            if (NativeMethods.DwmGetWindowAttribute(window, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            NativeMethods.GetWindowThreadProcessId(window, out var process);
            if (IsBelie(process)) return true;
            // The frame as drawn, without the invisible borders Windows adds for resizing.
            System.Drawing.Rectangle bounds;
            if (NativeMethods.DwmGetWindowAttribute(window, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out NativeMethods.RECT frame, System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RECT>()) == 0)
                bounds = System.Drawing.Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom);
            else if (NativeMethods.GetWindowRect(window, out var rect)) bounds = System.Drawing.Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            else return true;
            if (bounds.Width <= 1 || bounds.Height <= 1 || !bounds.IntersectsWith(monitor)) return true;
            windows.Add(new ScreenWindow(NativeMethods.ClassName(window), bounds, (style & TopmostStyle) != 0, window == front));
            return true;
        }, IntPtr.Zero);
        return Read(windows, monitor, strip);
    }

    private const int TopmostStyle = 0x8; // WS_EX_TOPMOST
    private static readonly Dictionary<uint, bool> BelieProcesses = new();
    private static readonly string OwnName = System.Diagnostics.Process.GetCurrentProcess().ProcessName;

    internal static bool IsBelie(uint process)
    {
        if (process == Environment.ProcessId) return true;
        if (BelieProcesses.TryGetValue(process, out var known)) return known;
        bool belie;
        try { using var found = System.Diagnostics.Process.GetProcessById((int)process); belie = string.Equals(found.ProcessName, OwnName, StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { belie = false; }
        if (BelieProcesses.Count > 512) BelieProcesses.Clear();
        BelieProcesses[process] = belie;
        return belie;
    }

    /// <summary>Slides the bar out of view, or back. Out of view, its window is see-through, so clicks reach what is under it.</summary>
    private void Tuck(bool tucked)
    {
        if (tucked == _tucked) return;
        _tucked = tucked;
        if (tucked) ClosePopup();
        var away = (FullHeight + 4) * (_settings.Edge == TopBarEdge.Bottom ? 1 : -1);
        var to = tucked ? away : 0;
        _bar.IsHitTestVisible = !tucked;
        if (_settings.AnimationsEnabled && SystemParameters.ClientAreaAnimation)
            _slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromMilliseconds(160))
                { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
        else { _slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null); _slide.Y = to; }
    }

    /// <summary>How often the bar looks around. Behind a full-screen app it only waits for that to end, which a change of focus also tells it.</summary>
    private TimeSpan LookEvery => TimeSpan.FromMilliseconds(_covered ? 1000 : _settings.AutoHide ? 100 : 250);

    private void UpdateAutoHide()
    {
        if (IsPreview) { _autoHide.Stop(); return; }
        // The same look serves both: sliding out of the way, and stepping aside for a full-screen app. A bar that keeps
        // its own strip only needs the second, so it looks less often.
        _autoHide.Interval = LookEvery;
        _autoHide.Start();
        if (_settings.AutoHide) return;
        _lastWanted = Environment.TickCount64;
        Tuck(false);
    }

    /// <summary>
    /// Steps aside for a full-screen app on this monitor: the first app there, from the top, covers all of it. The bar
    /// looks for itself a few times a second, and also when the shell says "full screen" or the window in front changes;
    /// the shell's word alone came late, missed apps, and counted the desktop.
    /// </summary>
    internal void CheckFullscreen()
    {
        if (_handle == IntPtr.Zero || IsPreview) return;
        ShowCovered(Look(System.Drawing.Rectangle.Empty).Fullscreen);
    }

    private void ShowCovered(bool covered)
    {
        if (covered == _covered) return;
        _covered = covered;
        _autoHide.Interval = LookEvery;
        Topmost = !covered;
        // Nothing of the bar is seen, so a game gets its share of the machine too.
        _bar.Visibility = covered ? Visibility.Hidden : Visibility.Visible;
        if (covered)
        {
            ClosePopup();
            NativeMethods.SetWindowPos(_handle, NativeMethods.HwndBottom, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
        else Uncovered?.Invoke();
    }

    private static System.Drawing.Rectangle? MonitorBounds(IntPtr window)
    {
        var info = new NativeMethods.MONITORINFOEX { Size = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
        var monitor = NativeMethods.MonitorFromWindow(window, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info)) return null;
        return System.Drawing.Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
    }

    private static readonly HashSet<string> ShellClasses = new(StringComparer.OrdinalIgnoreCase)
        { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd" };

    /// <summary>Whether a window is a real app filling its whole monitor, rather than the desktop or the taskbar.</summary>
    internal static bool IsFullscreenApp(string className, System.Drawing.Rectangle window, System.Drawing.Rectangle monitor)
        => className.Length > 0 && !ShellClasses.Contains(className) && !monitor.IsEmpty && window.Contains(monitor);

    private double FullHeight => _settings.Height + _settings.BarMargin;
    /// <summary>Room past the bar for what reaches over other windows. It is see-through, and clicks go through it.</summary>
    private double Overhang => _settings.Shows(BarModuleKind.Island) ? Math.Ceiling(_settings.Height * _settings.IslandGrowth + 8) : 0;

    /// <summary>Docks to a monitor, given its bounds in physical pixels.</summary>
    public void Place(System.Drawing.Rectangle screen)
    {
        _screen = screen;
        if (_dock == null || screen.IsEmpty) return;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        _dock.Dock(screen, (int)Math.Round(FullHeight * scale), _settings.Edge == TopBarEdge.Bottom, (int)Math.Ceiling(Overhang * scale), !_settings.AutoHide);
    }

    internal System.Drawing.Rectangle ScreenBounds => _screen;

    private DispatcherTimer? _sweepWait;
    private SweepAdorner? _sweep;

    /// <summary>
    /// Changes to new colors as a wallpaper transition reaches each part of the bar: the old look stays until the
    /// new picture arrives under it, then wears away slice by slice.
    /// </summary>
    /// <param name="starts">When each slice of the screen's width changes, left to right, in milliseconds after <paramref name="startUtc"/>.</param>
    /// <param name="soft">How long each slice takes to change.</param>
    public void Sweep(TopBarSettings settings, WallpaperColors colors, DateTime startUtc, double[] starts, double soft)
    {
        EndSweep();
        double Elapsed() => (DateTime.UtcNow - startUtc).TotalMilliseconds;
        void Begin()
        {
            _sweepWait?.Stop(); _sweepWait = null;
            var layer = IsVisible && _bar.ActualWidth > 0 && starts.Length > 0 ? System.Windows.Documents.AdornerLayer.GetAdornerLayer(_bar) : null;
            var picture = layer == null ? null : Snapshot();
            Apply(settings, colors);
            if (layer == null || picture == null) return;
            var left = _bar.TranslatePoint(default, this).X;
            _sweep = new SweepAdorner(_bar, picture, starts, Math.Max(1, soft), Elapsed, -left, ActualWidth - left);
            _sweep.Finished += EndSweep;
            layer.Add(_sweep);
        }
        var wait = starts.DefaultIfEmpty().Min() - Elapsed();
        if (wait < 16) { Begin(); return; }
        _sweepWait = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(wait) };
        _sweepWait.Tick += (_, _) => Begin();
        _sweepWait.Start();
    }

    private void EndSweep()
    {
        _sweepWait?.Stop(); _sweepWait = null;
        if (_sweep == null) return;
        _sweep.Stop();
        System.Windows.Documents.AdornerLayer.GetAdornerLayer(_bar)?.Remove(_sweep);
        _sweep = null;
    }

    /// <summary>The bar as it looks now.</summary>
    private System.Windows.Media.Imaging.BitmapSource Snapshot()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double width = _bar.ActualWidth, height = _bar.ActualHeight;
        var area = new Rect(0, 0, width, height);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
            context.DrawRectangle(new VisualBrush(_bar) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area,
                AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, area);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(width * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(height * dpi.DpiScaleY)),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>The bar's old look over its new one, worn away slice by slice.</summary>
    private sealed class SweepAdorner : System.Windows.Documents.Adorner
    {
        private readonly ImageSource _picture;
        private readonly Rect _area;
        private readonly double[] _starts;
        private readonly double _soft;
        private readonly Func<double> _elapsed;
        private readonly LinearGradientBrush _mask;
        public event Action? Finished;

        /// <param name="from">Where the screen's left edge is, in the bar's own units.</param>
        /// <param name="to">Where its right edge is.</param>
        public SweepAdorner(UIElement bar, ImageSource picture, double[] starts, double soft, Func<double> elapsed, double from, double to) : base(bar)
        {
            (_picture, _starts, _soft, _elapsed) = (picture, starts, soft, elapsed);
            _area = new Rect(0, 0, bar.RenderSize.Width, bar.RenderSize.Height);
            IsHitTestVisible = false;
            _mask = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new System.Windows.Point(from, 0), EndPoint = new System.Windows.Point(to, 0) };
            for (var i = 0; i < starts.Length; i++) _mask.GradientStops.Add(new GradientStop(Colors.Black, (i + .5) / starts.Length));
            Update();
            CompositionTarget.Rendering += Step;
        }

        public void Stop() => CompositionTarget.Rendering -= Step;

        private void Step(object? sender, EventArgs e)
        {
            if (!Update()) return;
            Stop();
            Finished?.Invoke();
        }

        /// <returns>Whether the old look is all gone.</returns>
        private bool Update()
        {
            var now = _elapsed();
            var gone = true;
            for (var i = 0; i < _starts.Length; i++)
            {
                var time = Math.Clamp((now - _starts[i]) / _soft, 0, 1);
                var left = 1 - time * time * (3 - 2 * time);
                if (left > 0) gone = false;
                _mask.GradientStops[i].Color = Color.FromArgb((byte)Math.Round(255 * left), 0, 0, 0);
            }
            return gone;
        }

        protected override void OnRender(DrawingContext context)
        {
            context.PushOpacityMask(_mask);
            context.DrawImage(_picture, _area);
            context.Pop();
        }
    }

    /// <summary>Follows resolution and arrangement changes without redocking every second.</summary>
    public void PlaceIfMoved(System.Drawing.Rectangle screen) { if (screen != _screen) Place(screen); }

    /// <param name="colors">Colors taken from the wallpaper, used when the settings ask for them.</param>
    public void Apply(TopBarSettings settings, WallpaperColors? colors = null)
    {
        if (settings.Left == null || settings.Center == null || settings.Right == null) settings.Normalize();
        var before = (FullHeight, Overhang, _settings.Edge, _settings.AutoHide);
        _settings = settings;
        var moved = before != (FullHeight, Overhang, _settings.Edge, _settings.AutoHide);
        if (_css != settings.Css) { _css = settings.Css; _sheet = BarStylesheet.Parse(_css); }
        // A new wallpaper's colors re-apply the bar every few minutes; an open panel stays open through that, on its module's new frame.
        var openOn = _popup.IsOpen ? _views.FirstOrDefault(view => view.Frame == _popup.PlacementTarget)?.Module : null;
        if (openOn == null) ClosePopup();
        TakeFocusLength();
        var matched = settings.Colors == TopBarColors.Wallpaper ? colors : null;
        var background = matched?.Background ?? Parse(settings.BackgroundColor, "#111613");
        var accent = matched?.Accent ?? Parse(settings.AccentColor, "#DDF79D");
        var textColor = matched?.Text ?? Parse(settings.TextColor, "#F3F5EC");
        var borderColor = matched?.Accent ?? Parse(settings.BorderColor, "#364239");
        _palette = new BarPalette(background, textColor, accent, borderColor);
        _palette.Define(_sheet.Colors);
        // A stylesheet may redefine these too.
        (background, textColor, accent, borderColor) = (_palette["background"], _palette["text"], _palette["accent"], _palette["border"]);
        _accent = Frozen(accent); _text = Frozen(textColor); _ink = InkFor(accent);
        // Screen time wears the wallpaper's own accent even on a bar with colors of its own.
        _wallpaperAccent = colors != null ? Frozen(colors.Accent) : _accent;
        background.A = (byte)Math.Round(background.A * settings.Opacity);
        _fill = Frozen(background);
        var border = _border = Frozen(borderColor);
        _barElement = new BarElement("bar", "", settings.Edge == TopBarEdge.Bottom ? "bottom" : "top");
        _barLook = Look(settings.BarStyle, _barElement);
        Height = FullHeight + Overhang;
        FontFamily = BarFonts.Find(_barLook.Font ?? settings.FontFamily); FontSize = _barLook.Size ?? settings.FontSize; Foreground = _barLook.Color ?? _text;
        FontWeight = _barLook.Weight ?? (settings.Bold ? FontWeights.SemiBold : FontWeights.Normal);
        // Also on the bar itself, which can be shown without its window.
        _bar.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, FontFamily); _bar.SetValue(System.Windows.Documents.TextElement.FontSizeProperty, FontSize);
        _bar.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Foreground); _bar.SetValue(System.Windows.Documents.TextElement.FontWeightProperty, FontWeight);
        _bar.Height = settings.Height; _bar.Opacity = _barLook.Opacity ?? 1;
        var solid = settings.Style == TopBarStyle.Solid;
        var floating = settings.BarMargin > 0;
        var margin = settings.BarMargin;
        var bottom = settings.Edge == TopBarEdge.Bottom;
        _bar.Margin = floating ? new Thickness(margin, bottom ? 0 : margin, margin, bottom ? margin : 0) : new Thickness(0);
        _bar.Background = _barLook.Background ?? (solid ? _fill : Brushes.Transparent);
        _bar.CornerRadius = _barLook.Radius ?? new CornerRadius(solid && floating ? settings.CornerRadius : 0);
        _bar.BorderBrush = _barLook.BorderColor ?? border;
        _bar.BorderThickness = _barLook.Border ?? (!solid ? new Thickness(0) : floating ? new Thickness(settings.BorderWidth)
            : bottom ? new Thickness(0, settings.BorderWidth, 0, 0) : new Thickness(0, 0, 0, settings.BorderWidth));
        _bar.Padding = _barLook.Padding ?? (solid ? new Thickness(4, 0, 4, 0) : floating ? new Thickness(0)
            : bottom ? new Thickness(8, 2, 8, 4) : new Thickness(8, 4, 8, 2));
        _bar.VerticalAlignment = bottom ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        foreach (var (section, row, name, style) in new[] { (_left, _leftRow, "left", settings.LeftStyle), (_center, _centerRow, "center", settings.CenterStyle), (_right, _rightRow, "right", settings.RightStyle) })
        {
            var element = new BarElement("part", "", name, _barElement);
            var look = Look(style, element);
            var shape = look.Shape ?? (settings.Style == TopBarStyle.Islands ? BarShape.Island : BarShape.None);
            Frame(section, shape != BarShape.None, border);
            section.Padding = new Thickness(settings.Style == TopBarStyle.Pills ? 0 : 10, 0, settings.Style == TopBarStyle.Pills ? 0 : 10, 0);
            section.Margin = section == _center ? new Thickness(8, 0, 8, 0) : new Thickness(0);
            Dress(section, look);
            section.Shape(shape == BarShape.Notch, bottom);
            if (shape == BarShape.Notch)
            {
                // Joined to the screen edge, with room at the sides for the corners that curve out.
                var reach = section.CornerRadius.BottomLeft > 0 ? section.CornerRadius.BottomLeft : section.CornerRadius.TopLeft;
                var edge = bottom ? _bar.Padding.Bottom + _bar.Margin.Bottom + _bar.BorderThickness.Bottom : _bar.Padding.Top + _bar.Margin.Top + _bar.BorderThickness.Top;
                section.Margin = new Thickness(Math.Max(reach, section.Margin.Left), bottom ? section.Margin.Top : -edge, Math.Max(reach, section.Margin.Right), bottom ? -edge : section.Margin.Bottom);
            }
            row.Spacing = look.Spacing ?? (settings.Style == TopBarStyle.Pills ? Math.Max(4, settings.ModuleSpacing / 2) : settings.ModuleSpacing);
        }
        BuildModules(border);
        if (openOn != null)
        {
            var again = _views.FirstOrDefault(view => ReferenceEquals(view.Module, openOn))
                ?? _views.FirstOrDefault(view => view.Module.Kind == openOn.Kind && view.Module.Name == openOn.Name);
            if (again != null) _popup.PlacementTarget = again.Frame; else ClosePopup();
        }
        if (moved) Place(_screen);
        UpdateAutoHide();
    }

    private BarLook Look(IEnumerable<KeyValuePair<string, string>> own, BarElement element)
        => BarLook.From(own.Concat(_sheet.For(element)), _palette, _settings.FontSize);

    private void Frame(BarFrame frame, bool visible, Brush border)
    {
        frame.Background = visible ? _fill : Brushes.Transparent;
        frame.CornerRadius = new CornerRadius(visible ? _settings.CornerRadius : 0);
        frame.BorderBrush = border;
        frame.BorderThickness = new Thickness(visible ? _settings.BorderWidth : 0);
        frame.Opacity = 1;
    }

    /// <summary>Puts what the styles say over what the frame has.</summary>
    private static void Dress(BarFrame frame, BarLook look)
    {
        if (look.Background != null) frame.Background = look.Background;
        if (look.BorderColor != null) frame.BorderBrush = look.BorderColor;
        if (look.Border is { } border) frame.BorderThickness = border;
        if (look.Radius is { } radius) frame.CornerRadius = radius;
        if (look.Padding is { } padding) frame.Padding = padding;
        if (look.Margin is { } margin) frame.Margin = margin;
        if (look.Opacity is { } opacity) frame.Opacity = opacity;
        frame.MinWidth = look.MinWidth ?? 0;
        frame.Width = look.Width ?? double.NaN;
        frame.Height = look.Height ?? double.NaN;
        frame.VerticalAlignment = look.Height != null ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        void Inherit(DependencyProperty property, object? value) { if (value != null) frame.SetValue(property, value); else frame.ClearValue(property); }
        Inherit(System.Windows.Documents.TextElement.ForegroundProperty, look.Color);
        Inherit(System.Windows.Documents.TextElement.FontSizeProperty, look.Size);
        Inherit(System.Windows.Documents.TextElement.FontFamilyProperty, look.Font is { Length: > 0 } font ? BarFonts.Find(font) : null);
        Inherit(System.Windows.Documents.TextElement.FontWeightProperty, look.Weight);
        Inherit(System.Windows.Documents.TextElement.FontStyleProperty, look.Italic == true ? FontStyles.Italic : null);
    }

    private void DressModule(View view, bool hovered)
    {
        var element = hovered ? view.Element with { Classes = view.Element.Classes + " hover" } : view.Element;
        var island = view.Content as BarIsland;
        // The island's own settings come first, so its style and the stylesheet still have the last word.
        var look = Look(island != null ? BarIsland.Declarations(_settings).Concat(view.Module.Style) : view.Module.Style, element);
        var pills = _settings.Style == TopBarStyle.Pills && view.Module.Kind is not (BarModuleKind.Island or BarModuleKind.Separator);
        // The island draws its own shape.
        Frame(view.Frame, island == null && (pills || look.Shape is BarShape.Island), _border);
        var side = !pills ? 0 : view.Module.Kind == BarModuleKind.Workspaces ? 6 : 12;
        view.Frame.Padding = new Thickness(side, 0, side, 0);
        view.Frame.Margin = new Thickness(0);
        if (island != null)
        {
            island.Apply(_settings, look, _fill, Foreground, _accent, Math.Max(10, _settings.Height - _bar.Padding.Top - _bar.Padding.Bottom), IsPreview, _bar);
            return;
        }
        Dress(view.Frame, look);
        if (JoinIsland(view)) return;
        // The leader's level stands out in the accent, as it does in the team panel.
        if (view.Module.Kind == BarModuleKind.Team && view.Text != null) view.Text.Foreground = look.Color ?? _accent;
        if (Pilled(view.Module.Kind) && look.Background == null)
        {
            if (!_pillHover.Contains(view.Frame))
            {
                _pillHover.Add(view.Frame);
                view.Frame.MouseEnter += (_, _) => DressPill(view, true);
                view.Frame.MouseLeave += (_, _) => DressPill(view, false);
            }
            _pilled.Add(view.Frame);
            DressPill(view, hovered);
            return;
        }
        if (view.Icon == null) return;
        view.Icon.Foreground = look.IconColor ?? look.Color ?? (view.Module.Kind == BarModuleKind.ScreenTime ? _wallpaperAccent : _accent);
        view.Icon.FontSize = look.Size ?? FontSize;
        var icon = Look(new Dictionary<string, string>(), new BarElement("icon", "", hovered ? "hover" : "", element));
        if (icon.Color != null) view.Icon.Foreground = icon.Color;
        if (icon.Size != null) view.Icon.FontSize = icon.Size.Value;
        if (icon.Margin != null) view.Icon.Margin = icon.Margin.Value;
    }

    /// <summary>The island right beside a module in its part of the bar, and whether the module comes after it.</summary>
    private (View Island, bool After)? IslandBeside(View view)
    {
        foreach (var list in new[] { _settings.Left, _settings.Center, _settings.Right })
        {
            var at = list?.IndexOf(view.Module) ?? -1;
            if (at < 0) continue;
            foreach (var near in new[] { at - 1, at + 1 })
                if (near >= 0 && near < list!.Count && list[near].Kind == BarModuleKind.Island
                    && _views.FirstOrDefault(other => ReferenceEquals(other.Module, list[near])) is { } island)
                    return (island, near < at);
        }
        return null;
    }

    /// <summary>
    /// A system module beside the island becomes a round bubble in the island's own colors and height, close up against it,
    /// so the two read as one. A module with a style of its own keeps it.
    /// </summary>
    private bool JoinIsland(View view)
    {
        if (view.Module.Kind != BarModuleKind.System || view.Module.Style.Count > 0 || view.Module.Text.Length > 0 || !view.Module.Option("joins", true) || IslandBeside(view) is not { } beside) return false;
        var own = Look(BarIsland.Declarations(_settings).Concat(Module(BarModuleKind.Island)?.Style ?? new()), beside.Island.Element);
        var size = Math.Max(10, own.Height ?? _settings.Height - _bar.Padding.Top - _bar.Padding.Bottom);
        var frame = view.Frame;
        frame.Background = own.Background ?? _fill;
        frame.BorderBrush = own.BorderColor ?? _accent;
        frame.BorderThickness = own.Border ?? new Thickness(0);
        frame.Opacity = own.Opacity ?? 1;
        // It reaches under the island's round end with square corners there, so the two fill in as one shape with no gap
        // or pinch between them. The island's own padding is wider than that end, so nothing of it is hidden.
        var reach = size / 2;
        frame.Width = size + reach;
        frame.Height = size;
        frame.CornerRadius = beside.After ? new CornerRadius(0, reach, reach, 0) : new CornerRadius(reach, 0, 0, reach);
        frame.Padding = beside.After ? new Thickness(reach, 0, 0, 0) : new Thickness(0, 0, reach, 0);
        frame.VerticalAlignment = VerticalAlignment.Center;
        var tuck = -(((frame.Parent as BarRow)?.Spacing ?? _settings.ModuleSpacing) + reach);
        frame.Margin = beside.After ? new Thickness(tuck, 0, 0, 0) : new Thickness(0, 0, tuck, 0);
        // The island stays on top: as it grows for a song or a notice it covers the bubble, rather than the other way round.
        System.Windows.Controls.Panel.SetZIndex(beside.Island.Frame, 1);
        view.Content.HorizontalAlignment = HorizontalAlignment.Center;
        view.Content.VerticalAlignment = VerticalAlignment.Center;
        if (view.Icon != null)
        {
            view.Icon.Margin = new Thickness(0);
            view.Icon.HorizontalAlignment = HorizontalAlignment.Center;
            view.Icon.FontSize = (own.Size ?? FontSize) * 1.05;
            // Colored like the island's clock.
            view.Icon.Foreground = own.Color ?? (_settings.Colors == TopBarColors.Wallpaper ? _accent : _text);
        }
        return true;
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void BuildModules(Brush border)
    {
        foreach (var view in _views) { view.Frame.Child = null; }
        _dots.Clear();
        if (_cover.Parent is System.Windows.Controls.Panel old) old.Children.Remove(_cover);
        _views.Clear(); _buttons.Clear(); _buttonRow.Children.Clear();
        _previous = _toggle = _next = null;
        foreach (var gone in _scripts.Keys.Except(_settings.Modules).ToArray()) _scripts.Remove(gone);
        foreach (var (row, modules, part) in new[] { (_leftRow, _settings.Left!, "left"), (_centerRow, _settings.Center!, "center"), (_rightRow, _settings.Right!, "right") })
        {
            row.Children.Clear();
            var parent = new BarElement("part", "", part, _barElement);
            foreach (var module in modules)
            {
                var kind = module.Kind.ToString().ToLowerInvariant();
                var view = Build(module, module.Name.Length > 0 ? new BarElement("module", "custom-" + module.Name, $"module {kind} {module.Name}", parent)
                    : new BarElement("module", kind, "module " + kind, parent));
                DressModule(view, hovered: false);
                AddCommands(view);
                if (view.Frame.Cursor == Cursors.Hand && module.Kind is not (BarModuleKind.Island or BarModuleKind.Workspaces)) Spring(view.Frame);
                if (_sheet.Styles(view.Element with { Classes = view.Element.Classes + " hover" }))
                {
                    view.Frame.MouseEnter += (_, _) => DressModule(view, hovered: true);
                    view.Frame.MouseLeave += (_, _) => DressModule(view, hovered: false);
                }
                LimitWidth(view);
                view.Frame.SetValue(BarRow.ShrinksProperty, module.Kind is BarModuleKind.Title or BarModuleKind.Media or BarModuleKind.Text);
                _views.Add(view); row.Children.Add(view.Frame);
            }
        }
        // Dressed again now that every island is built and every module sits in its row, so one can join the island beside it.
        foreach (var view in _views.Where(view => view.Module.Kind == BarModuleKind.System)) DressModule(view, hovered: false);
        UpdateClock(DateTime.Now);
        ShowMedia(); ShowSystem(); ShowWeather(); ShowTitle(); ShowScripts(); ShowAwake(); ShowLayout(); ShowFocus(); ShowConnections();
        if (_screenTime != null) UpdateScreenTime(_screenTime);
        else Set(BarModuleKind.ScreenTime, true, "0m");
        BuildWorkspaces();
    }

    /// <summary>Commands of a module's own come before what the module does by itself.</summary>
    private void AddCommands(View view)
    {
        var (module, frame) = (view.Module, view.Frame);
        void Run(string command, RoutedEventArgs e) { e.Handled = true; LauncherClicked?.Invoke(command); }
        if (module.OnClick.Length > 0 && module.Kind != BarModuleKind.Workspaces)
        {
            frame.Cursor = Cursors.Hand;
            frame.PreviewMouseLeftButtonUp += (_, e) => Run(module.OnClick, e);
        }
        if (module.OnRightClick.Length > 0) frame.PreviewMouseRightButtonUp += (_, e) => Run(module.OnRightClick, e);
        if (module.OnMiddleClick.Length > 0) frame.PreviewMouseUp += (_, e) => { if (e.ChangedButton == System.Windows.Input.MouseButton.Middle) Run(module.OnMiddleClick, e); };
        if (module.OnScrollUp.Length + module.OnScrollDown.Length > 0)
            frame.PreviewMouseWheel += (_, e) => { var command = e.Delta > 0 ? module.OnScrollUp : module.OnScrollDown; if (command.Length > 0) Run(command, e); };
    }

    private View Build(BarModule module, BarElement element)
    {
        var name = "TopBar" + module.Kind;
        var text = new TextBlock { Name = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        var frame = new BarFrame { Background = Brushes.Transparent };
        TextBlock? icon = null;
        FrameworkElement content = text;
        if (IconFor(module) is { Length: > 0 } glyph)
        {
            icon = new TextBlock { Text = glyph, FontFamily = module.Icon.Length > 0 ? BarFonts.Find(_settings.FontFamily) : new FontFamily(module.Kind == BarModuleKind.Weather ? "Segoe UI Symbol" : "Segoe MDL2 Assets"),
                FontSize = _settings.FontSize, FontWeight = FontWeights.Normal, Foreground = _accent, VerticalAlignment = VerticalAlignment.Center,
                // An icon with nothing beside it needs no space there.
                Margin = new Thickness(0, 0, module.Kind is BarModuleKind.Wallpaper && module.Text.Length == 0 || module.Kind is BarModuleKind.Launcher or BarModuleKind.System && module.Text.Length == 0 || module.Format == "{icon}" || IconAlone(module) ? 0 : 7, 0) };
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(icon, Dock.Left); row.Children.Add(icon); row.Children.Add(text);
            content = row;
        }
        switch (module.Kind)
        {
            case BarModuleKind.Workspaces:
                if (_workspaces.Parent is Border previous) previous.Child = null;
                content = _workspaces;
                break;
            case BarModuleKind.Media:
                content = BuildMedia(text);
                frame.MaxWidth = _settings.MediaWidth;
                break;
            case BarModuleKind.Visualizer:
                var look = Look(module.Style, element);
                var spectrum = new AudioSpectrumView { Bars = _settings.VisualizerBars, PreviewMode = IsPreview, Width = _settings.VisualizerWidth, Height = Math.Max(8, _settings.Height - 18), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
                spectrum.UpdateAppearance(true, look.Color ?? _accent, new DesktopWidget { SpectrumSkin = _settings.VisualizerSkin });
                content = spectrum;
                break;
            case BarModuleKind.Island:
                var island = new BarIsland();
                island.Command += command => MediaCommand?.Invoke(command);
                island.MouseLeftButtonUp += (_, _) =>
                {
                    // A click puts a notification away.
                    if (island.Face == IslandFace.Notification) { island.Dismiss(); return; }
                    if (_playing is { HasSession: true } && _settings.IslandShowsMusic) OpenPlayer(island.Frame);
                    else OpenCalendar(island.Frame);
                };
                content = island;
                break;
            case BarModuleKind.Separator:
                if (module.Text.Length > 0) text.Text = module.Text;
                else content = BuildSeparator(module, Look(module.Style, element).Color ?? _text);
                break;
            case BarModuleKind.Wallpaper:
                text.Text = module.Text;
                text.Visibility = Show(module.Text.Length > 0);
                frame.Cursor = Cursors.Hand;
                var next = module.Option("click") == "next";
                var scrolls = module.Option("scrolls", true);
                frame.ToolTip = (next ? "Next wallpaper" : "Choose a wallpaper") + (scrolls ? ", or scroll through them" : "");
                frame.MouseLeftButtonUp += (_, _) => LauncherClicked?.Invoke(next ? "belie:next-wallpaper" : "belie:wallpapers");
                if (scrolls) frame.MouseWheel += (_, e) => { LauncherClicked?.Invoke(e.Delta > 0 ? "belie:previous-wallpaper" : "belie:next-wallpaper"); e.Handled = true; };
                break;
            case BarModuleKind.Script:
                text.Text = "…";
                break;
            case BarModuleKind.Text:
                text.Text = module.Text;
                break;
            case BarModuleKind.Launcher:
                text.Text = module.Text.Length > 0 || icon != null ? module.Text : "Open";
                text.Visibility = Show(text.Text.Length > 0);
                frame.Cursor = Cursors.Hand;
                frame.ToolTip = module.Command;
                frame.MouseLeftButtonUp += (_, _) => { if (module.Command.Length > 0) LauncherClicked?.Invoke(module.Command); };
                break;
            case BarModuleKind.Volume:
                frame.Cursor = Cursors.Hand;
                var mutes = module.Option("click") == "mute";
                var step = (int)module.Option("step", 2, 1, 20);
                frame.ToolTip = mutes ? "Click to mute, scroll to change the volume" : "Click for the volume mixer, right-click to mute, scroll to change the volume";
                frame.MouseWheel += (_, e) => { ExpectOsd(); VolumeScrolled?.Invoke(e.Delta > 0 ? step : -step); e.Handled = true; };
                if (mutes) frame.MouseLeftButtonUp += (_, _) => { ExpectOsd(); MuteClicked?.Invoke(); };
                else frame.MouseLeftButtonUp += (_, _) => TogglePopup(frame, () => CreateMixer(), VolumePanel.PanelWidth, VolumePanel.PanelHeight);
                frame.MouseRightButtonUp += (_, e) => { ExpectOsd(); MuteClicked?.Invoke(); e.Handled = true; };
                break;
            case BarModuleKind.Clock or BarModuleKind.Date:
                frame.Cursor = Cursors.Hand;
                frame.ToolTip = "Show the calendar";
                frame.MouseLeftButtonUp += (_, _) => OpenCalendar(frame);
                break;
            case BarModuleKind.Team:
                frame.Cursor = Cursors.Hand;
                frame.ToolTip = "Your team";
                content = BuildTeam(text);
                frame.MouseLeftButtonUp += (_, _) => TogglePopup(frame, () => new TeamPanel(_text, _accent), TeamPanel.PanelWidth, TeamPanel.PanelHeight);
                break;
            case BarModuleKind.ScreenTime:
                frame.Cursor = Cursors.Hand;
                frame.ToolTip = "Screen time today; click for the week, your apps and when you use the computer";
                content = BuildGauge(module, _settings.ScreenTimeStyle, icon, text, iconStays: false);
                frame.MouseLeftButtonUp += (_, _) => TogglePopup(frame, () => new WellbeingPanel(ScreenTimeLog.Load(), _text, _wallpaperAccent, _settings.ScreenTimeLimit),
                    WellbeingPanel.PanelWidth, WellbeingPanel.PanelHeight);
                break;
            case BarModuleKind.Cpu or BarModuleKind.Memory or BarModuleKind.Disk:
                content = BuildGauge(module, GaugeOf(module), icon, text, iconStays: true);
                break;
            case BarModuleKind.KeepAwake:
                frame.Cursor = Cursors.Hand;
                frame.MouseLeftButtonUp += (_, _) => KeepAwake(!_awake);
                break;
            case BarModuleKind.System:
                text.Text = module.Text;
                text.Visibility = Show(module.Text.Length > 0);
                frame.Cursor = Cursors.Hand;
                frame.MouseLeftButtonUp += (_, _) => TogglePopup(frame, CreateSystemPanel, SystemPanel.PanelWidth, SystemPanel.PanelHeight);
                // What the volume module did, so the panel's module can stand in for it.
                var loudness = (int)module.Option("step", 2, 1, 20);
                frame.MouseWheel += (_, e) => { ExpectOsd(); VolumeScrolled?.Invoke(e.Delta > 0 ? loudness : -loudness); e.Handled = true; };
                frame.MouseRightButtonUp += (_, e) => { ExpectOsd(); MuteClicked?.Invoke(); e.Handled = true; };
                frame.ToolTip = "System: volume, brightness, Wi-Fi, Bluetooth and power. Scroll to change the volume, right-click to mute";
                break;
            case BarModuleKind.Focus:
                frame.Cursor = Cursors.Hand;
                frame.MouseLeftButtonUp += (_, _) => StartFocus(_focusEnds == null);
                var minutes = (int)module.Option("step", 5, 1, 30);
                frame.MouseWheel += (_, e) => { ChangeFocus(e.Delta > 0 ? minutes : -minutes); e.Handled = true; };
                break;
            case BarModuleKind.Keyboard:
                frame.Cursor = Cursors.Hand;
                frame.ToolTip = "Keyboard layout; click for the next one";
                frame.MouseLeftButtonUp += (_, _) => NextLayout();
                break;
            case BarModuleKind.Weather:
                frame.Cursor = Cursors.Hand;
                frame.MouseLeftButtonUp += (_, _) =>
                {
                    if (_weather == null) return;
                    var widget = PopupWidget(DesktopWidgetKind.Weather, 320, 210);
                    widget.Content = _settings.WeatherPlace; widget.WeatherFahrenheit = _settings.WeatherFahrenheit; widget.WeatherSkin = WeatherSkin.Forecast;
                    TogglePopup(frame, () => new WeatherWidgetView(widget), 320, 210);
                };
                break;
        }
        frame.Child = content;
        return new View(module, element, frame, content, icon, text);
    }

    private string IconFor(BarModule module) => module.Icon switch
    {
        "-" => "",
        { Length: > 0 } own => own,
        _ when module.Kind is BarModuleKind.Island or BarModuleKind.Workspaces or BarModuleKind.Separator or BarModuleKind.Visualizer or BarModuleKind.Team => "",
        _ => _settings.ShowIcons || module.Kind == BarModuleKind.Wallpaper ? Glyph(module.Kind) : ""
    };

    private readonly System.Windows.Controls.Image _teamSprite = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
    private FileSystemWatcher? _teamWatch;

    /// <summary>The leader's sprite and level. It follows the team file, which the panel and the app both change.</summary>
    private FrameworkElement BuildTeam(TextBlock text)
    {
        RenderOptions.SetBitmapScalingMode(_teamSprite, BitmapScalingMode.NearestNeighbor);
        _teamSprite.Width = _teamSprite.Height = Math.Max(16, _settings.Height - 10);
        if (_teamSprite.Parent is System.Windows.Controls.Panel before) before.Children.Remove(_teamSprite);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_teamSprite); row.Children.Add(text);
        if (_teamWatch == null && !IsPreview)
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CreaturePack.StateFile)!);
                _teamWatch = new FileSystemWatcher(Path.GetDirectoryName(CreaturePack.StateFile)!, Path.GetFileName(CreaturePack.StateFile))
                    { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName, EnableRaisingEvents = true };
                FileSystemEventHandler changed = (_, _) => Dispatcher.BeginInvoke(ShowTeam);
                _teamWatch.Changed += changed; _teamWatch.Created += changed; _teamWatch.Renamed += (_, _) => Dispatcher.BeginInvoke(ShowTeam);
                Closed += (_, _) => _teamWatch?.Dispose();
            }
            catch (Exception ex) { Logger.Warn("The team file cannot be watched: " + ex.Message); }
        Dispatcher.BeginInvoke(ShowTeam);
        return row;
    }

    /// <summary>How wide the widest module is drawn, for a picture that fits it.</summary>
    internal double WidestModule => _views.Select(view => view.Frame.ActualWidth).DefaultIfEmpty().Max();

    internal void ShowTeam()
    {
        var view = _views.FirstOrDefault(item => item.Module.Kind == BarModuleKind.Team);
        if (view == null) return;
        var state = CreaturePack.LoadState();
        var creatures = CreaturePack.Installed();
        var leader = state.Members.ElementAtOrDefault(state.Leader) is { } member ? creatures.FirstOrDefault(creature => creature.Id == member.Id) : null;
        // On the bar it only swaps frames, slowly, so the bar stays calm.
        var moves = !IsPreview && view.Module.Option("moves", true);
        CreatureSprite.Animate(_teamSprite, moves ? leader : null, lively: false);
        if (!moves && leader != null) _teamSprite.Source = CreatureSprite.Frames(leader).FirstOrDefault();
        _teamSprite.Visibility = Show(leader != null);
        if (view.Text != null)
        {
            var level = leader == null ? "" : "Lv " + TeamProgress.Level(state.Members[state.Leader].Xp);
            view.Text.Text = leader == null ? "Team" : view.Module.Option("show") switch { "creature" => "", "name" => $"{leader.Name}  {level}", _ => level };
            view.Text.Visibility = Show(view.Text.Text.Length > 0);
            _teamSprite.Margin = new Thickness(0, 0, view.Text.Text.Length > 0 ? 6 : 0, 0);
        }
        AutomationProperties.SetName(view.Frame, leader == null ? "Team" : $"Team, {leader.Name} level {TeamProgress.Level(state.Members[state.Leader].Xp)}");
    }

    private readonly Dictionary<BarModule, BarGauge> _gauges = new();
    private Brush _wallpaperAccent = Brushes.White;

    /// <summary>The value with a line under it, a ring before it, or the value alone.</summary>
    /// <param name="iconStays">Whether a ring joins the icon, which says what is measured, or takes its place.</param>
    private FrameworkElement BuildGauge(BarModule module, ScreenTimeStyle style, TextBlock? icon, TextBlock text, bool iconStays)
    {
        if (style == ScreenTimeStyle.Text) { _gauges.Remove(module); return (FrameworkElement?)icon?.Parent ?? text; }
        var gauge = new BarGauge { Ring = style == ScreenTimeStyle.Ring, VerticalAlignment = VerticalAlignment.Center };
        _gauges[module] = gauge;
        // The icon and the value leave the row they were put in.
        if (icon?.Parent is DockPanel row) row.Children.Clear();
        if (gauge.Ring)
        {
            gauge.Width = gauge.Height = Math.Max(12, _settings.FontSize * 1.25);
            gauge.Margin = new Thickness(0, 0, 7, 0);
            var ring = new StackPanel { Orientation = Orientation.Horizontal };
            if (iconStays && icon != null) ring.Children.Add(icon);
            ring.Children.Add(gauge); ring.Children.Add(text);
            return ring;
        }
        gauge.Height = 3; gauge.Margin = new Thickness(0, 3, 0, 0);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        if (icon != null) top.Children.Add(icon);
        top.Children.Add(text);
        stack.Children.Add(top); stack.Children.Add(gauge);
        return stack;
    }

    /// <summary>Today against the limit, or against the usual day when there is none.</summary>
    private ScreenTimeLog? _screenTime;

    private static bool _warmed;

    public void UpdateScreenTime(ScreenTimeLog log)
    {
        _screenTime = log;
        // The first panel takes a second to make while .NET compiles it, so one is made unseen while the bar is idle.
        if (!_warmed && !IsPreview)
        {
            _warmed = true;
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var panel = new WellbeingPanel(log, _text, _wallpaperAccent, _settings.ScreenTimeLimit) { Width = WellbeingPanel.PanelWidth - 32, Height = WellbeingPanel.PanelHeight - 32 };
                panel.Measure(new System.Windows.Size(panel.Width, panel.Height)); panel.Arrange(new Rect(0, 0, panel.Width, panel.Height));
            });
        }
        var today = log.TotalOn(DateTime.Today);
        var average = log.Average(DateTime.Today);
        var limit = _settings.ScreenTimeLimit * 60;
        // Without a limit, against half again the usual day, or a working day before there is one.
        var ratio = limit > 0 ? today / (double)limit : today / (average > 0 ? average * 1.5 : 8 * 3600.0);
        var accent = _wallpaperAccent is SolidColorBrush { Color: var color } ? color : Colors.Teal;
        var tone = BarGauge.Tone(ratio, limit > 0, accent);
        // What is left needs a limit to count down to.
        var left = limit > 0 && Module(BarModuleKind.ScreenTime)?.Option("show") == "left";
        Set(BarModuleKind.ScreenTime, true, !left ? ScreenTimeLog.Duration(today) : today >= limit ? "Over by " + ScreenTimeLog.Duration(today - limit) : ScreenTimeLog.Duration(limit - today) + " left");
        var track = Frozen(Color.FromArgb(60, ((SolidColorBrush)_text).Color.R, ((SolidColorBrush)_text).Color.G, ((SolidColorBrush)_text).Color.B));
        foreach (var view in Of(BarModuleKind.ScreenTime))
        {
            if (_gauges.TryGetValue(view.Module, out var gauge)) gauge.Show(ratio, Frozen(tone), track);
            if (limit > 0 && ratio >= .85) view.Text!.Foreground = Frozen(tone); else view.Text!.ClearValue(TextBlock.ForegroundProperty);
            AutomationProperties.SetName(view.Frame, $"Screen time today {ScreenTimeLog.Duration(today)}");
        }
        UpdateSections();
    }

    private static bool _awake;
    private static event Action? AwakeChanged;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);

    /// <summary>Keeps the computer and the screen from sleeping while on, for every bar; the bar's thread holds it.</summary>
    private void KeepAwake(bool on)
    {
        const uint continuous = 0x80000000, system = 0x1, display = 0x2;
        if (!IsPreview) _ = SetThreadExecutionState(on ? continuous | system | display : continuous);
        _awake = on;
        var minutes = Module(BarModuleKind.KeepAwake)?.Option("minutes", 0, 0, 24 * 60) ?? 0;
        _awakeUntil = on && minutes > 0 ? DateTime.Now.AddMinutes(minutes) : null;
        AwakeChanged?.Invoke();
    }

    private ConnectionSnapshot? _connections;
    private static int? _brightness;
    private static bool _brightnessAsked;

    private FrameworkElement CreateSystemPanel()
    {
        // Asked of Windows away from the bar, which would otherwise wait for it; the slider shows from the next opening.
        if (!_brightnessAsked) { _brightnessAsked = true; _ = Task.Run(() => _brightness = SystemControls.Brightness()); }
        else if (_brightness != null) _ = Task.Run(() => _brightness = SystemControls.Brightness());
        var summary = string.Join("  ·  ", new[]
        {
            _reading is { } reading ? "Up " + SystemSnapshot.Duration(reading.Uptime) : null,
            _reading?.Battery is { } battery ? $"Battery {battery}%{(_reading.Charging ? ", charging" : "")}" : null
        }.Where(part => part != null));
        void Changed() => ConnectionsChanged?.Invoke();
        var toggles = new[]
        {
            new QuickToggle("Wi-Fi", "\uE701", () => _connections?.WifiOn ?? _connections?.Wireless == true, async () => { await Task.Run(WifiNetworks.TogglePowerAsync); Changed(); },
                () => FromSystemPanel(CreateWifiPanel, OrbitPanel.PanelWidth, OrbitPanel.PanelHeight, padded: false)),
            new QuickToggle("Bluetooth", "\uE702", () => _connections?.Bluetooth == true, async () => { await Task.Run(Connections.ToggleBluetoothAsync); Changed(); },
                () => FromSystemPanel(CreateBluetoothPanel, BluetoothPanel.PanelWidth, BluetoothPanel.PanelHeight, padded: false)),
            new QuickToggle("Microphone", "\uE720", () => _connections?.MicMuted == false, async () => { await Task.Run(Connections.ToggleMic); Changed(); },
                () => FromSystemPanel(() => CreateMixer("Inputs"), VolumePanel.PanelWidth, VolumePanel.PanelHeight)),
            new QuickToggle("Sound", "\uE767", () => _reading is { Muted: false }, () => { MuteClicked?.Invoke(); return Task.CompletedTask; },
                () => FromSystemPanel(() => CreateMixer(), VolumePanel.PanelWidth, VolumePanel.PanelHeight)),
            new QuickToggle("Keep awake", "\uE706", () => _awake, () => { KeepAwake(!_awake); return Task.CompletedTask; }),
            new QuickToggle("Focus", "\uE7C1", () => _focusEnds != null, () => { StartFocus(_focusEnds == null); return Task.CompletedTask; })
        };
        return new SystemPanel(summary, AudioMixer.ReadOutput, _brightness, toggles, _text, _accent, _ink, _ => { },
            action => { if (!IsPreview) { ClosePopup(); _ = Task.Run(() => DoPower(action)); } });
    }

    /// <summary>The volume mixer. The device in use shows at once; the rest of the devices and the apps follow a moment later.</summary>
    private VolumePanel CreateMixer(string tab = "Outputs")
    {
        var mixer = new VolumePanel(AudioMixer.Read, _text, _accent, _ink, _ => { }, AudioMixer.ReadOutput());
        if (tab != "Outputs") mixer.Tab = tab;
        return mixer;
    }

    private FrameworkElement CreateWifiPanel() => new WifiPanel(_text, _accent, _ink, Moves, new WifiActions(
        scan => Task.Run(() => WifiNetworks.ReadAsync(scan)), (name, password) => Task.Run(() => WifiNetworks.ConnectAsync(name, password)),
        () => Task.Run(WifiNetworks.DisconnectAsync), () => Task.Run(WifiNetworks.TogglePowerAsync),
        () => Open("ms-settings:network-wifi"), () => Open("ms-settings:privacy-location"), AskWifiPassword, () => ConnectionsChanged?.Invoke()));

    private FrameworkElement CreateBluetoothPanel() => new BluetoothPanel(_connections, _text, _accent, _ink, Moves,
        () => BluetoothClicked?.Invoke(), () => { if (!IsPreview) Open("ms-settings:bluetooth"); }, () => Task.Run(Connections.PairedAsync),
        async (device, connect) => { var problem = await Task.Run(() => Connections.SetConnectedAsync(device, connect)); ConnectionsChanged?.Invoke(); return problem; });

    /// <summary>Swaps the system panel for one of its switches' own panels, in the same popup under the system module.</summary>
    private void FromSystemPanel(Func<FrameworkElement> create, double width, double height, bool padded = true) =>
        // After the click has finished with the panel being replaced.
        Dispatcher.BeginInvoke(() => SwapPopup(create, width, height, padded, back: false));

    /// <summary>Lock goes to Belie's own lock screen when it is on, as its lock keys and "Lock now" do; otherwise Windows locks.</summary>
    private static async Task DoPower(SystemControls.Power action)
    {
        if (action == SystemControls.Power.Lock && Persistence.LockScreenStore.Default.Load().Enabled)
        {
            try { await LockScreenSystem.StartScreenSaver(); return; }
            catch (Exception ex) { Logger.Error("Starting the lock screen from the bar failed; Windows locks instead.", ex); }
        }
        SystemControls.Do(action);
    }

    // The volume shown for a moment under the bar, as serpantinum's does, after a change made from the bar.
    private readonly Popup _osd = new() { AllowsTransparency = true, StaysOpen = true, PopupAnimation = PopupAnimation.None, Placement = PlacementMode.Bottom };
    private readonly DispatcherTimer _osdHide = new() { Interval = TimeSpan.FromMilliseconds(1400) };
    private DateTime _osdUntil;
    private PillSlider? _osdLevel;
    private TextBlock? _osdIcon, _osdText;

    /// <summary>Shows the volume once the change that is under way has been read.</summary>
    public void ExpectOsd() => _osdUntil = DateTime.UtcNow.AddSeconds(1.5);

    private void ShowOsd(SystemSnapshot reading)
    {
        if (DateTime.UtcNow > _osdUntil || reading.Volume is not { } volume || IsPreview) return;
        _osdUntil = default;
        if (_osd.Child == null)
        {
            _osdIcon = new TextBlock { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            _osdLevel = new PillSlider { Width = 170, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
            _osdText = new TextBlock { FontSize = 13, FontWeight = FontWeights.Bold, Width = 46, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(_osdIcon); row.Children.Add(_osdLevel); row.Children.Add(_osdText);
            _osd.Child = new Border { CornerRadius = new CornerRadius(24), Padding = new Thickness(18, 10, 18, 10), Margin = new Thickness(8), Child = row, RenderTransform = new TranslateTransform() };
            _osdHide.Tick += (_, _) => HideOsd();
        }
        var shown = (Border)_osd.Child;
        var fill = ((SolidColorBrush)_fill).Color;
        shown.Background = Frozen(Color.FromArgb(246, fill.R, fill.G, fill.B));
        shown.BorderBrush = _accent; shown.BorderThickness = new Thickness(Math.Max(1, _settings.BorderWidth));
        _osdIcon!.Foreground = _accent; _osdText!.Foreground = _text;
        _osdLevel!.Fill = _accent; _osdLevel.Knob = _text;
        var text = ((SolidColorBrush)_text).Color;
        _osdLevel.Track = Frozen(Color.FromArgb(50, text.R, text.G, text.B));
        _osdIcon.Text = reading.Muted ? "\uE74F" : volume < 34 ? "\uE993" : volume < 67 ? "\uE994" : "\uE995";
        _osdText.Text = reading.Muted ? "Muted" : $"{volume}%";
        _osdLevel.Value = reading.Muted ? 0 : volume / 100.0;
        if (!_osd.IsOpen)
        {
            shown.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            _osd.PlacementTarget = _bar;
            _osd.Placement = _settings.Edge == TopBarEdge.Bottom ? PlacementMode.Top : PlacementMode.Bottom;
            _osd.HorizontalOffset = (_bar.ActualWidth - shown.DesiredSize.Width) / 2;
            _osd.IsOpen = true;
            if (Moves)
            {
                var ease = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
                shown.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
                ((TranslateTransform)shown.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(_settings.Edge == TopBarEdge.Bottom ? 12 : -12, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            }
        }
        _osdHide.Stop(); _osdHide.Start();
    }

    private void HideOsd()
    {
        _osdHide.Stop();
        if (_osd.Child is not Border shown || !_osd.IsOpen) return;
        if (!Moves) { _osd.IsOpen = false; return; }
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) => { if (!_osdHide.IsEnabled) _osd.IsOpen = false; };
        shown.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Asks for a password over the Wi-Fi panel, keeping the panel open meanwhile.</summary>
    private async Task<string?> AskWifiPassword(string network)
    {
        if (_popup.Child is not Border { Child: FrameworkElement panel } || PresentationSource.FromVisual(panel) is not { CompositionTarget: { } target }) return null;
        var center = target.TransformFromDevice.Transform(panel.PointToScreen(new System.Windows.Point(panel.ActualWidth / 2, panel.ActualHeight / 2)));
        var fill = ((SolidColorBrush)_fill).Color;
        _holdPopup = true;
        try { return await WifiPasswordCard.AskAsync(network, center, _text, _accent, _ink, Color.FromRgb(fill.R, fill.G, fill.B)); }
        finally { _holdPopup = false; }
    }
    private readonly HashSet<BarFrame> _pillHover = new(), _pilled = new();

    /// <summary>The modules serpantinum draws as buttons of their own.</summary>
    private static bool Pilled(BarModuleKind kind) => kind is BarModuleKind.Bluetooth or BarModuleKind.Wifi or BarModuleKind.Volume or BarModuleKind.Microphone
        or BarModuleKind.Battery or BarModuleKind.Keyboard or BarModuleKind.KeepAwake or BarModuleKind.Focus;

    /// <summary>Whether a pill is lit: filled with the accent and written in dark, bold letters.</summary>
    private bool Active(BarModuleKind kind) => kind switch
    {
        BarModuleKind.Bluetooth => _connections?.Bluetooth == true,
        BarModuleKind.Wifi => _connections?.Network != null,
        BarModuleKind.Microphone => _connections?.MicMuted == false,
        BarModuleKind.Volume => _reading is { Volume: > 0, Muted: false },
        BarModuleKind.KeepAwake => _awake,
        BarModuleKind.Focus => _focusEnds != null || _focusDone,
        _ => false
    };

    /// <summary>Dresses each pill of a kind again, after what it shows has changed.</summary>
    private void DressPills(BarModuleKind kind)
    {
        foreach (var view in Of(kind)) if (_pilled.Contains(view.Frame)) DressPill(view, view.Frame.IsMouseOver);
    }

    /// <summary>
    /// Bluetooth is a button of its own, as in serpantinum: filled with the accent and dark, bold words while on,
    /// a quiet one while off, and a little lighter under the pointer. The color eases between them.
    /// </summary>
    private void DressPill(View view, bool hovered)
    {
        var kind = view.Module.Kind;
        var on = Active(kind);
        var accent = ((SolidColorBrush)_accent).Color;
        var text = ((SolidColorBrush)_text).Color;
        var fill = on ? accent : Color.FromArgb(46, text.R, text.G, text.B);
        if (hovered) fill = Lighter(fill, on ? 1.15 : 1.6);
        var frame = view.Frame;
        if (kind == BarModuleKind.Battery) FillBattery(frame, fill);
        else if (frame.Background is not SolidColorBrush { IsFrozen: false } brush) frame.Background = new SolidColorBrush(fill);
        else if (brush.Color != fill)
        {
            if (Moves) brush.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(fill, TimeSpan.FromMilliseconds(150)));
            else { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = fill; }
        }
        frame.CornerRadius = new CornerRadius(Math.Max(6, Math.Min(_settings.CornerRadius - 2, 14)));
        frame.BorderThickness = new Thickness(0);
        frame.Padding = new Thickness(11, 0, 12, 0);
        // Inside the bar's own height, so it reads as a button on the bar.
        var inset = Math.Max(2, Math.Round((FullHeight - _bar.Padding.Top - _bar.Padding.Bottom) * .12));
        frame.Margin = new Thickness(2, inset, 2, inset);
        var ink = on ? _ink : _text;
        if (view.Text != null) { view.Text.Foreground = ink; view.Text.FontWeight = FontWeights.Bold; }
        if (view.Icon != null) { view.Icon.Foreground = ink; view.Icon.Opacity = on || kind is BarModuleKind.Battery or BarModuleKind.Keyboard ? 1 : .7; }
    }

    /// <summary>
    /// The battery pill fills from the left as far as the charge, in the accent, or yellow and then red when it runs low,
    /// easing to a new level as serpantinum's does.
    /// </summary>
    private void FillBattery(BarFrame frame, Color empty)
    {
        var level = Math.Clamp((_reading?.Battery ?? 0) / 100.0, 0, 1);
        var low = (Module(BarModuleKind.Battery)?.Option("low", 15, 5, 50) ?? 15) / 100;
        var accent = ((SolidColorBrush)_accent).Color;
        var tone = _reading is { Charging: true } ? accent : level <= low ? Color.FromRgb(232, 106, 98) : level <= low * 2 ? Color.FromRgb(236, 190, 90) : accent;
        var full = Color.FromArgb(150, tone.R, tone.G, tone.B);
        if (frame.Background is not LinearGradientBrush { IsFrozen: false, GradientStops.Count: 4 } brush)
        {
            frame.Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(full, 0), new(full, level), new(empty, level), new(empty, 1)
            }, new System.Windows.Point(0, .5), new System.Windows.Point(1, .5));
            return;
        }
        var stops = brush.GradientStops;
        stops[0].Color = stops[1].Color = full; stops[2].Color = stops[3].Color = empty;
        foreach (var stop in new[] { stops[1], stops[2] })
        {
            if (Math.Abs(stop.Offset - level) < .001) continue;
            if (Moves) stop.BeginAnimation(GradientStop.OffsetProperty, new System.Windows.Media.Animation.DoubleAnimation(level, TimeSpan.FromMilliseconds(600))
                { EasingFunction = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
            else { stop.BeginAnimation(GradientStop.OffsetProperty, null); stop.Offset = level; }
        }
    }

    private static Color Lighter(Color color, double by) => Color.FromArgb(color.A,
        (byte)Math.Min(255, color.R + (255 - color.R) * (by - 1)), (byte)Math.Min(255, color.G + (255 - color.G) * (by - 1)), (byte)Math.Min(255, color.B + (255 - color.B) * (by - 1)));

    private static void Open(string link)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Logger.Warn($"{link} could not be opened: {ex.Message}"); }
    }

    public void UpdateConnections(ConnectionSnapshot reading)
    {
        _connections = reading;
        ShowConnections();
        // An open system panel shows a switch's new state as soon as Windows reports it.
        OpenPanel<SystemPanel>()?.ShowToggles();
    }

    private void ShowConnections()
    {
        if (_connections is not { } reading) return;
        Set(BarModuleKind.Wifi, true, reading.Network ?? "Offline");
        foreach (var view in Of(BarModuleKind.Wifi))
        {
            // Segoe's Wi-Fi glyphs go from one bar to full; a wire for a cable.
            if (view.Icon != null && view.Module.Icon.Length == 0)
                view.Icon.Text = reading.Network == null ? "\uF384" : !reading.Wireless ? "\uE839" : reading.Bars switch { <= 1 => "\uE872", 2 => "\uE873", 3 => "\uE874", _ => "\uE701" };
            view.Frame.ToolTip = reading.Network == null ? "Not connected; click for networks" : reading.Wireless ? $"{reading.Network}, signal {reading.Bars} of 5; click for networks" : "Connected by cable";
        }
        Set(BarModuleKind.Microphone, reading.MicMuted.HasValue, reading.MicMuted == true ? "Muted" : "On");
        foreach (var view in Of(BarModuleKind.Microphone))
        {
            if (view.Icon != null && view.Module.Icon.Length == 0) view.Icon.Text = reading.MicMuted == true ? "\uF781" : "\uE720";
            view.Frame.ToolTip = reading.MicMuted == true ? "The microphone is muted; click to unmute" : "Click to mute the microphone";
        }
        var device = reading.Device is { Length: > 18 } named ? named[..17].TrimEnd() + "…" : reading.Device;
        Set(BarModuleKind.Bluetooth, reading.Bluetooth.HasValue, reading.Bluetooth != true ? "Off" : device ?? "On");
        foreach (var view in Of(BarModuleKind.Bluetooth))
        {
            if (view.Icon != null && view.Module.Icon.Length == 0)
                view.Icon.Text = reading.Bluetooth != true || reading.Device == null ? "\uE702" : BluetoothPanel.Glyph(reading.Kind);
            view.Frame.ToolTip = reading.Bluetooth != true ? "Bluetooth is off; click for your devices, right-click for settings"
                : reading.Devices == 0 ? "Bluetooth is on, nothing connected; click for your devices, right-click for settings"
                : $"{reading.Device}{(reading.Devices > 1 ? $" and {reading.Devices - 1} more" : "")} connected; click for your devices, right-click for settings";
            if (_pilled.Contains(view.Frame)) DressPill(view, view.Frame.IsMouseOver);
        }
        DressPills(BarModuleKind.Wifi); DressPills(BarModuleKind.Microphone);
        OpenPanel<BluetoothPanel>()?.Update(reading);
        UpdateSections();
    }

    // Shared by every screen's bar, like keep awake.
    private static DateTime? _focusEnds;
    private static int _focusMinutes = 25;
    private static bool _focusDone;
    private static event Action? FocusChanged;

    private void StartFocus(bool on)
    {
        _focusEnds = on ? DateTime.Now.AddMinutes(_focusMinutes) : null;
        _focusDone = false;
        FocusChanged?.Invoke();
    }

    private void ChangeFocus(int minutes)
    {
        _focusMinutes = Math.Clamp(_focusMinutes + minutes, 5, 180);
        if (_focusEnds != null) _focusEnds = _focusEnds.Value.AddMinutes(minutes);
        FocusChanged?.Invoke();
    }

    /// <summary>Keeps a running focus timer on time while the rest of the bar rests, so it still says when it is over.</summary>
    internal void TickFocus() { if (_focusEnds != null) ShowFocus(); EndAwake(); }

    private void ShowFocus()
    {
        var now = DateTime.Now;
        if (_focusEnds is { } ends && now >= ends)
        {
            _focusEnds = null; _focusDone = true;
            if (!IsPreview && Module(BarModuleKind.Focus)?.Option("sound", true) != false) System.Media.SystemSounds.Asterisk.Play();
        }
        var left = _focusEnds is { } end ? end - now : TimeSpan.Zero;
        var text = _focusEnds != null ? $"{(int)left.TotalMinutes}:{left.Seconds:00}" : _focusDone ? "Done" : $"{_focusMinutes}m";
        Set(BarModuleKind.Focus, true, text);
        foreach (var view in Of(BarModuleKind.Focus))
        {
            if (view.Text != null)
            {
                if (_pilled.Contains(view.Frame)) DressPill(view, view.Frame.IsMouseOver);
                else if (_focusEnds != null || _focusDone) view.Text.Foreground = _wallpaperAccent; else view.Text.ClearValue(TextBlock.ForegroundProperty);
            }
            view.Frame.ToolTip = _focusEnds != null ? "Focusing; click to stop, scroll to add or take time"
                : $"Click to focus for {_focusMinutes} minutes; scroll to change it";
            AutomationProperties.SetItemStatus(view.Frame, _focusEnds != null ? "On" : "Off");
        }
    }

    private void ShowAwake()
    {
        Set(BarModuleKind.KeepAwake, true, Module(BarModuleKind.KeepAwake) is { } own && IconAlone(own) ? "" : _awake ? "Awake" : "Off");
        foreach (var view in Of(BarModuleKind.KeepAwake))
        {
            if (view.Icon != null) view.Icon.Opacity = _awake ? 1 : .55;
            view.Frame.ToolTip = _awake ? $"Keeping the computer awake{(_awakeUntil is { } until ? $" until {until:t}" : "")}; click to let it sleep again" : "Click to keep the computer and screen awake";
            AutomationProperties.SetItemStatus(view.Frame, _awake ? "On" : "Off");
            if (_pilled.Contains(view.Frame)) DressPill(view, view.Frame.IsMouseOver);
        }
        UpdateSections();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    private IntPtr _typingIn;

    /// <summary>The layout of the window being typed in; the bar itself never is.</summary>
    private void ShowLayout()
    {
        if (!_settings.Shows(BarModuleKind.Keyboard)) return;
        var window = NativeMethods.GetForegroundWindow();
        var thread = NativeMethods.GetWindowThreadProcessId(window, out var process);
        if (window != IntPtr.Zero && process != Environment.ProcessId) _typingIn = window;
        else thread = _typingIn == IntPtr.Zero ? 0 : NativeMethods.GetWindowThreadProcessId(_typingIn, out _);
        var language = (int)((long)GetKeyboardLayout(thread) & 0xFFFF);
        string name;
        try { name = language == 0 ? "" : LayoutName(new CultureInfo(language), Module(BarModuleKind.Keyboard)?.Option("show") ?? ""); }
        catch (CultureNotFoundException) { name = $"{language:X4}"; }
        Set(BarModuleKind.Keyboard, name.Length > 0, name);
    }

    private void NextLayout()
    {
        const uint languageChangeRequest = 0x0050;
        if (_typingIn != IntPtr.Zero) _ = PostMessage(_typingIn, languageChangeRequest, IntPtr.Zero, (IntPtr)1); // HKL_NEXT
        Dispatcher.BeginInvoke(ShowLayout, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OpenCalendar(FrameworkElement target) => TogglePopup(target, () => new CalendarWidgetView(PopupWidget(DesktopWidgetKind.Calendar, 260, 270)), 260, 270);

    private void OpenPlayer(FrameworkElement target)
    {
        var (width, height) = PlayerSize(_settings.PlayerLayout);
        TogglePopup(target, () => new NowPlayingView(PopupWidget(DesktopWidgetKind.NowPlaying, width, height), PlayerSource), width, height,
            padded: !NowPlayingView.FillsCard(_settings.PlayerLayout));
    }

    private FrameworkElement BuildMedia(TextBlock text)
    {
        var row = new DockPanel { LastChildFill = true };
        if (_settings.MediaStyle != BarMediaStyle.Text)
        {
            _cover.Width = _cover.Height = Math.Max(14, _settings.Height - 14);
            DockPanel.SetDock(_cover, Dock.Left); row.Children.Add(_cover);
        }
        if (_settings.MediaStyle == BarMediaStyle.Controls)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            buttons.Children.Add(_previous = MediaButton("\uE892", "Previous track", PlaybackCommand.Previous));
            buttons.Children.Add(_toggle = MediaButton("\uE768", "Play or pause", PlaybackCommand.Toggle));
            buttons.Children.Add(_next = MediaButton("\uE893", "Next track", PlaybackCommand.Next));
            DockPanel.SetDock(buttons, Dock.Right); row.Children.Add(buttons);
        }
        var label = new Border { Background = Brushes.Transparent, Child = text, Cursor = Cursors.Hand };
        if (_settings.MediaStyle == BarMediaStyle.CoverOnly) { label.Visibility = Visibility.Collapsed; _cover.Margin = new Thickness(0); }
        else _cover.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(label);
        foreach (var target in new[] { label, _cover })
        {
            target.MouseLeftButtonUp -= MediaClicked;
            target.MouseLeftButtonUp += MediaClicked;
        }
        _cover.Cursor = Cursors.Hand;
        label.ToolTip = _settings.MediaClick == BarMediaClick.PlayPause ? "Play or pause" : "Open the player";
        if (Module(BarModuleKind.Media)?.Option("scrolls", true) != false) row.MouseWheel += (_, e) => { MediaCommand?.Invoke(e.Delta > 0 ? PlaybackCommand.Previous : PlaybackCommand.Next); e.Handled = true; };
        return row;
    }

    private void MediaClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_settings.MediaClick == BarMediaClick.PlayPause) { MediaCommand?.Invoke(PlaybackCommand.Toggle); return; }
        var view = _views.FirstOrDefault(item => item.Module.Kind == BarModuleKind.Media);
        if (view != null) OpenPlayer(view.Frame);
    }

    internal static (double Width, double Height) PlayerSize(NowPlayingLayout layout) => layout switch
    {
        NowPlayingLayout.Cover => (320, 320), NowPlayingLayout.Ring => (280, 340), NowPlayingLayout.Stacked => (300, 380),
        NowPlayingLayout.Vinyl => (380, 210), NowPlayingLayout.Pill => (420, 76), _ => (360, 200)
    };

    private Button MediaButton(string glyph, string label, PlaybackCommand command)
    {
        var button = new Button
        {
            Style = new Style(typeof(Button)), MinHeight = 0, Padding = new Thickness(0), Width = _settings.FontSize * 2, Template = PillTemplate(),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Focusable = false, Cursor = Cursors.Hand, ToolTip = label,
            Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontWeight = FontWeights.Normal, FontSize = _settings.FontSize * .85,
                Foreground = _text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, e) => { MediaCommand?.Invoke(command); e.Handled = true; };
        return button;
    }

    private DesktopWidget PopupWidget(DesktopWidgetKind kind, double width, double height) => new()
    {
        Kind = kind, Width = width, Height = height, Locked = true, ShowHeader = false, MusicLayout = _settings.PlayerLayout, MusicColorsFromArt = true, MusicArtBackdrop = true,
        FontFamily = _settings.FontFamily, FontSize = kind == DesktopWidgetKind.NowPlaying ? 18 : 14, Alignment = WidgetTextAlignment.Left,
        TextColor = Hex(_text), MusicAccentColor = Hex(_accent)
    };

    private static string Hex(Brush brush) => brush is SolidColorBrush { Color: var color } ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : "#FFFFFF";

    private void TogglePopup(FrameworkElement target, Func<FrameworkElement> create, double width, double height, bool padded = true)
    {
        var open = _popup.IsOpen && _popup.PlacementTarget == target;
        if (open) { FadePopup(); return; }
        ClosePopup();
        var content = create();
        content.Width = padded ? width - 32 : width; content.Height = padded ? height - 32 : height;
        var look = Look(new Dictionary<string, string>(), new BarElement("popup"));
        _popup.Child = new Border
        {
            Background = look.Background ?? Frozen(Color.FromArgb(248, ((SolidColorBrush)_fill).Color.R, ((SolidColorBrush)_fill).Color.G, ((SolidColorBrush)_fill).Color.B)),
            CornerRadius = look.Radius ?? new CornerRadius(16), BorderBrush = look.BorderColor ?? _accent, BorderThickness = look.Border ?? new Thickness(Math.Max(0, _settings.BorderWidth)),
            Padding = new Thickness(padded ? 16 : 0), Child = content, Margin = look.Margin ?? new Thickness(8)
        };
        foreach (var (property, value) in new (DependencyProperty, object)[] { (System.Windows.Documents.TextElement.ForegroundProperty, _text),
            (System.Windows.Documents.TextElement.FontFamilyProperty, FontFamily) }) ((Border)_popup.Child).SetValue(property, value);
        _popup.PlacementTarget = target;
        _popup.Placement = _settings.Edge == TopBarEdge.Bottom ? PlacementMode.Top : PlacementMode.Bottom;
        _popup.IsOpen = true;
        _popupClose.Start();
        GrowPopup((Border)_popup.Child);
    }

    /// <summary>
    /// Shows another panel in the open popup without closing it: the new one slides in from the side it comes from while the
    /// popup eases to its size, so the system panel and a switch's own panel feel like two pages of one place.
    /// </summary>
    /// <param name="back">Going back to the system panel; otherwise on to a switch's panel, which gets a way back.</param>
    private void SwapPopup(Func<FrameworkElement> create, double width, double height, bool padded, bool back)
    {
        if (!_popup.IsOpen || _popup.Child is not Border shown) return;
        _awayTicks = 0;
        var content = create();
        content.Width = padded ? width - 32 : width; content.Height = padded ? height - 32 : height;
        var page = back ? content : WithWayBack(content, padded);
        var from = new System.Windows.Size(shown.ActualWidth, shown.ActualHeight);
        shown.BeginAnimation(WidthProperty, null); shown.BeginAnimation(HeightProperty, null);
        shown.Width = shown.Height = double.NaN;
        shown.Padding = new Thickness(padded ? 16 : 0);
        shown.Child = page;
        if (!Moves) return;
        shown.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var to = new System.Windows.Size(shown.DesiredSize.Width - shown.Margin.Left - shown.Margin.Right, shown.DesiredSize.Height - shown.Margin.Top - shown.Margin.Bottom);
        var speed = Math.Max(.25, _settings.AnimationSpeed);
        var time = TimeSpan.FromMilliseconds(300 / speed);
        var ease = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        // Clipped while it changes size, so the new page never shows outside it.
        shown.ClipToBounds = true;
        var grow = new System.Windows.Media.Animation.DoubleAnimation(from.Width, to.Width, time) { EasingFunction = ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop };
        grow.Completed += (_, _) => { if (_popup.Child == shown) shown.ClipToBounds = false; };
        shown.BeginAnimation(WidthProperty, grow);
        shown.BeginAnimation(HeightProperty, new System.Windows.Media.Animation.DoubleAnimation(from.Height, to.Height, time) { EasingFunction = ease, FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
        var slide = new TranslateTransform(back ? -36 : 36, 0);
        page.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty, new System.Windows.Media.Animation.DoubleAnimation(0, time) { EasingFunction = ease });
        page.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220 / speed)) { EasingFunction = ease });
    }

    /// <summary>The panel of this kind open in the popup, on its own or as a page with a way back.</summary>
    private T? OpenPanel<T>() where T : FrameworkElement => _popup.Child switch
    {
        Border { Child: T panel } => panel,
        Border { Child: DockPanel page } => page.Children.OfType<T>().FirstOrDefault(),
        _ => null
    };

    /// <summary>A switch's own panel, with a way back to the system panel above it.</summary>
    private FrameworkElement WithWayBack(FrameworkElement content, bool padded)
    {
        var words = new StackPanel { Orientation = Orientation.Horizontal };
        words.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) });
        words.Children.Add(new TextBlock { Text = "System", FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var color = ((SolidColorBrush)_text).Color;
        var faint = Frozen(Color.FromArgb(34, color.R, color.G, color.B));
        var button = new Border
        {
            Child = words, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 5, 14, 5), Cursor = Cursors.Hand, Background = faint,
            HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Back to the system panel",
            Margin = padded ? new Thickness(0, 0, 0, 10) : new Thickness(14, 14, 0, 0)
        };
        System.Windows.Automation.AutomationProperties.SetName(button, "Back");
        button.MouseEnter += (_, _) => button.Background = Frozen(Color.FromArgb(64, color.R, color.G, color.B));
        button.MouseLeave += (_, _) => button.Background = faint;
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Dispatcher.BeginInvoke(() => SwapPopup(CreateSystemPanel, SystemPanel.PanelWidth, SystemPanel.PanelHeight, padded: true, back: true));
        };
        var page = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(button, Dock.Top);
        page.Children.Add(button); page.Children.Add(content);
        return page;
    }

    /// <summary>
    /// Whether the pointer is between the module and its popup: the gap below the bar, the popup's own see-through edge, or
    /// the neighbouring modules a popup wider than its module hangs under. Crossing those must not close it.
    /// </summary>
    private bool MouseOnTheWayToPopup()
    {
        if (_popup.Child is not FrameworkElement shown || _popup.PlacementTarget is not FrameworkElement target) return false;
        var area = OnScreen(shown, shown.Margin);
        if (area == null || OnScreen(target, default) is not { } module) return false;
        var mouse = System.Windows.Forms.Control.MousePosition;
        // The popup and its module as one rectangle, so the strip that joins them counts too.
        return Rect.Union(area.Value, module).Contains(new System.Windows.Point(mouse.X, mouse.Y));
    }

    /// <summary>Where an element is in screen pixels, grown by its margin; null when it is not on screen.</summary>
    private static Rect? OnScreen(FrameworkElement element, Thickness margin)
    {
        if (PresentationSource.FromVisual(element) is not { CompositionTarget: { } target }) return null;
        var scale = target.TransformToDevice;
        var corner = element.PointToScreen(new System.Windows.Point(0, 0));
        var far = element.PointToScreen(new System.Windows.Point(element.ActualWidth, element.ActualHeight));
        var area = new Rect(corner, far);
        area = new Rect(area.X - margin.Left * scale.M11, area.Y - margin.Top * scale.M22,
            area.Width + (margin.Left + margin.Right) * scale.M11, area.Height + (margin.Top + margin.Bottom) * scale.M22);
        return area;
    }

    private bool Moves => _settings.AnimationsEnabled && SystemParameters.ClientAreaAnimation && !IsPreview;

    /// <summary>Grows a popup out of the bar with a little overshoot, and fades it in faster still, as serpantinum's do.</summary>
    private void GrowPopup(Border shown)
    {
        if (!Moves) return;
        var speed = Math.Max(.25, _settings.AnimationSpeed);
        var scale = new ScaleTransform(.9, .82);
        shown.RenderTransformOrigin = new System.Windows.Point(.5, _settings.Edge == TopBarEdge.Bottom ? 1 : 0);
        shown.RenderTransform = scale;
        var grow = new System.Windows.Media.Animation.BackEase { Amplitude = .28, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(380 / speed);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(1, time) { EasingFunction = grow });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(1, time) { EasingFunction = grow });
        shown.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150 / speed)));
    }

    /// <summary>Closes the popup quickly, shrinking it back toward the bar.</summary>
    private void FadePopup()
    {
        if (_popup.Child is not Border shown || !Moves || shown.RenderTransform is not ScaleTransform scale) { ClosePopup(); return; }
        _popupClose.Stop();
        shown.IsHitTestVisible = false;
        var time = TimeSpan.FromMilliseconds(170 / Math.Max(.25, _settings.AnimationSpeed));
        var shrink = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(.94, time) { EasingFunction = shrink });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(.9, time) { EasingFunction = shrink });
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, time) { EasingFunction = shrink };
        fade.Completed += (_, _) => { if (_popup.Child == shown) ClosePopup(); };
        shown.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>A module leans toward the pointer and dips when pressed, easing every way.</summary>
    private void Spring(FrameworkElement frame)
    {
        var scale = new ScaleTransform();
        frame.RenderTransformOrigin = new System.Windows.Point(.5, .5);
        frame.RenderTransform = scale;
        void To(double size, double ms)
        {
            if (!Moves) { scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); return; }
            var ease = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            var time = TimeSpan.FromMilliseconds(ms / Math.Max(.25, _settings.AnimationSpeed));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new System.Windows.Media.Animation.DoubleAnimation(size, time) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(size, time) { EasingFunction = ease });
        }
        frame.MouseEnter += (_, _) => To(1.05, 260);
        frame.MouseLeave += (_, _) => To(1, 320);
        // Held while pressed, so letting go just past the dipped edge still counts as a click on it.
        frame.PreviewMouseLeftButtonDown += (_, _) => { To(.96, 110); frame.CaptureMouse(); };
        frame.PreviewMouseLeftButtonUp += (_, e) =>
        {
            var at = e.GetPosition(frame);
            var inside = at.X >= -4 && at.Y >= -4 && at.X <= frame.ActualWidth + 4 && at.Y <= frame.ActualHeight + 4;
            if (frame.IsMouseCaptured) frame.ReleaseMouseCapture();
            // Let go well away from it, a press is taken back, as with any button.
            if (!inside) e.Handled = true;
            To(inside ? 1.05 : 1, 420);
        };
    }

    internal void ClosePopup()
    {
        _popupClose.Stop();
        _popup.IsOpen = false;
        _popup.Child = null; // Stops players and timers inside it.
        _popup.PlacementTarget = null;
    }

    private static string Glyph(BarModuleKind kind) => kind switch
    {
        BarModuleKind.Cpu => "\uE950", BarModuleKind.Memory => "\uE964", BarModuleKind.Disk => "\uEDA2", BarModuleKind.Network => "\uE968",
        BarModuleKind.Volume => "\uE767", BarModuleKind.Battery => "\uE83F", BarModuleKind.Uptime => "\uE823", BarModuleKind.Weather => "☀",
        BarModuleKind.Wallpaper => "\uE8B9", BarModuleKind.ScreenTime => "\uE916", BarModuleKind.KeepAwake => "\uE706", BarModuleKind.Keyboard => "\uE765",
        BarModuleKind.Wifi => "\uE701", BarModuleKind.Microphone => "\uE720", BarModuleKind.Bluetooth => "\uE702", BarModuleKind.Focus => "\uE7C1", BarModuleKind.System => "\uE713", _ => ""
    };

    private void BuildWorkspaces()
    {
        _buttons.Clear(); _buttonRow.Children.Clear();
        var show = _settings.WorkspacesEnabled && _views.Any(view => view.Module.Kind == BarModuleKind.Workspaces);
        for (var index = 1; index <= (show ? _settings.WorkspaceCount : 0); index++)
        {
            var target = index;
            var text = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var dot = _settings.WorkspaceLabels == WorkspaceLabelStyle.Pills ? new Border { Width = _settings.WorkspaceDot, Height = _settings.WorkspaceDot, VerticalAlignment = VerticalAlignment.Center } : null;
            if (dot != null) _dots.Add((dot, _settings.WorkspaceDot));
            var button = new Button
            {
                // Belie's own button style is sized for dialogs and would overflow the bar.
                Style = new Style(typeof(Button)), MinHeight = 0, Padding = new Thickness(0),
                Content = (FrameworkElement?)dot ?? text, Focusable = false, Cursor = Cursors.Hand, Template = PillTemplate(dot == null ? 6 : _settings.WorkspaceSpacing / 2), MinWidth = dot == null ? _settings.FontSize * 2 : 0,
                Margin = dot == null ? new Thickness(1, 4, 1, 4) : new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0)
            };
            AutomationProperties.SetAutomationId(button, "Workspace" + index);
            button.Click += (_, _) => WorkspaceChosen?.Invoke(target);
            button.ToolTip = new System.Windows.Controls.ToolTip();
            button.ToolTipOpening += (_, _) => FillPreview(button, target);
            ToolTipService.SetInitialShowDelay(button, 250);
            var menu = new ContextMenu();
            var send = new MenuItem { Header = $"Send current window to workspace {index}" };
            send.Click += (_, _) => WindowSent?.Invoke(target);
            menu.Items.Add(send);
            button.ContextMenu = menu;
            _buttonRow.Children.Add(button); _buttons.Add((button, text));
        }
        _pill.CornerRadius = new CornerRadius(Math.Min(7, Math.Max(2, _settings.CornerRadius)));
        _pill.Visibility = Show(_dots.Count == 0);
        _rebuilt = true;
        UpdateWorkspaces(_states);
        UpdateSections();
    }

    private void FillPreview(Button button, int index)
    {
        if (button.ToolTip is not System.Windows.Controls.ToolTip tip) return;
        var state = _states.FirstOrDefault(item => item.Index == index);
        var name = _settings.WorkspaceName(index) is { Length: > 0 } given ? $"Workspace {index}, {given}" : $"Workspace {index}";
        var preview = Preview?.Invoke(index);
        var panel = new StackPanel { MaxWidth = 320 };
        if (preview?.Picture is { } picture && state.WindowCount > 0)
            panel.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 6),
                Child = new System.Windows.Controls.Image { Source = picture, Width = 320, Stretch = Stretch.Uniform }
            });
        panel.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold });
        var titles = preview?.Titles ?? Array.Empty<string>();
        if (titles.Count == 0) panel.Children.Add(new TextBlock { Text = state.IsActive ? "You are here" : "Empty", Opacity = .7 });
        foreach (var title in titles.Take(6))
            panel.Children.Add(new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = .85 });
        if (titles.Count > 6) panel.Children.Add(new TextBlock { Text = $"and {titles.Count - 6} more", Opacity = .7 });
        tip.Content = panel;
    }

    private static ControlTemplate PillTemplate(double side = 6)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Background))
        { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        border.SetValue(Border.PaddingProperty, new Thickness(side, 0, side, 0));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    internal static string WorkspaceLabel(TopBarSettings settings, WorkspaceState state) => settings.WorkspaceLabels switch
    {
        WorkspaceLabelStyle.Dots => state.IsActive || state.WindowCount > 0 ? "●" : "○",
        WorkspaceLabelStyle.Roman => new[] { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX" }[Math.Clamp(state.Index, 1, 9) - 1],
        WorkspaceLabelStyle.Names when settings.WorkspaceName(state.Index) is { Length: > 0 } name => name,
        _ => state.Index.ToString(CultureInfo.InvariantCulture)
    };

    public void UpdateWorkspaces(IReadOnlyList<WorkspaceState> states)
    {
        if (!_rebuilt && _states.SequenceEqual(states)) return;
        _states = states; _rebuilt = false;
        foreach (var state in states)
        {
            if (state.Index > _buttons.Count) continue;
            var (button, text) = _buttons[state.Index - 1];
            text.Text = WorkspaceLabel(_settings, state);
            var look = WorkspaceLook(state);
            text.Foreground = look.Color ?? (state.IsActive ? _ink : Foreground);
            text.FontWeight = look.Weight ?? (state.IsActive ? FontWeights.SemiBold : FontWeights.Normal);
            text.Opacity = look.Opacity ?? (state.IsActive || state.WindowCount > 0 ? 1 : .45);
            if (look.Size is { } size) text.FontSize = size;
            if (_dots.Count >= state.Index) ShowDot(state, look);
            else if (!state.IsActive && look.Background != null) button.Background = look.Background;
            else button.Background = Brushes.Transparent;
            if (state.IsActive) _pill.Background = look.Background ?? _accent;
            if (look.Margin is { } margin) button.Margin = margin;
            button.Visibility = Show(!_settings.HideEmptyWorkspaces || state.IsActive || state.WindowCount > 0);
            var windows = state.WindowCount == 1 ? "1 window" : $"{state.WindowCount} windows";
            var name = _settings.WorkspaceName(state.Index) is { Length: > 0 } given ? $"Workspace {state.Index}, {given}" : $"Workspace {state.Index}";
            AutomationProperties.SetName(button, $"{name}, {windows}" + (state.IsActive ? ", open" : ""));
        }
        if (_settings.HideEmptyWorkspaces && _buttonRow.IsLoaded) _buttonRow.UpdateLayout(); // Otherwise the pill would aim at where a button used to be.
        MovePill(animate: true);
        var open = states.FirstOrDefault(state => state.IsActive).Index;
        foreach (var view in Of(BarModuleKind.Island))
            ((BarIsland)view.Content).UpdateWorkspace(open, _settings.WorkspaceName(open) is { Length: > 0 } label ? label : $"Workspace {open}");
    }

    private BarLook WorkspaceLook(WorkspaceState state)
    {
        var parent = _views.FirstOrDefault(view => view.Module.Kind == BarModuleKind.Workspaces)?.Element;
        return Look(new Dictionary<string, string>(), new BarElement("button", "", state.IsActive ? "active" : state.WindowCount > 0 ? "occupied" : "empty", parent));
    }

    /// <summary>A dot that stretches while its workspace is open.</summary>
    private void ShowDot(WorkspaceState state, BarLook look)
    {
        var (dot, before) = _dots[state.Index - 1];
        var width = look.Width ?? look.MinWidth ?? (state.IsActive ? Math.Max(_settings.WorkspaceDot, _settings.WorkspaceDotOpen) : _settings.WorkspaceDot);
        dot.Height = look.Height ?? _settings.WorkspaceDot;
        dot.CornerRadius = look.Radius ?? new CornerRadius(Math.Min(width, dot.Height) / 2);
        dot.Background = look.Background ?? (state.IsActive ? _accent : Foreground);
        dot.Opacity = look.Opacity ?? (state.IsActive ? 1 : state.WindowCount > 0 ? .8 : .35);
        if (before == width) { if (!dot.HasAnimatedProperties) dot.Width = width; return; }
        _dots[state.Index - 1] = (dot, width);
        if (!_settings.AnimationsEnabled || !SystemParameters.ClientAreaAnimation || !dot.IsLoaded) { dot.BeginAnimation(WidthProperty, null); dot.Width = width; return; }
        dot.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(width, TimeSpan.FromMilliseconds(Motion.OpenTime / _settings.AnimationSpeed))
        { EasingFunction = new System.Windows.Media.Animation.BackEase { Amplitude = .35, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
    }

    private void MovePill(bool animate)
    {
        _pill.Margin = new Thickness(_pillLeft, 4, 0, 4);
        var active = _states.FirstOrDefault(state => state.IsActive).Index;
        if (active < 1 || active > _buttons.Count || _buttons[active - 1].Button is not { ActualWidth: > 0 } button) return;
        var left = button.TranslatePoint(new System.Windows.Point(), _buttonRow).X;
        var right = left + button.ActualWidth;
        if (left == _pillToLeft && right == _pillToRight) return;
        var first = double.IsNaN(_pillToLeft);
        _pillFromLeft = _pillLeft; _pillFromRight = _pillRight; _pillToLeft = left; _pillToRight = right;
        CompositionTarget.Rendering -= DrawPill;
        if (first || !animate || !_settings.AnimationsEnabled || !SystemParameters.ClientAreaAnimation)
        { _pillLeft = left; _pillRight = right; PlacePill(); return; }
        _pillClock.Restart();
        CompositionTarget.Rendering += DrawPill;
    }

    private void DrawPill(object? sender, EventArgs e)
    {
        var time = _pillClock.Elapsed.TotalMilliseconds * _settings.AnimationSpeed;
        // The leading edge arrives first and the other whips after it.
        var lead = Motion.Open(time / (Motion.OpenTime * .6)); var trail = Motion.Open(time / Motion.OpenTime);
        var forward = _pillToLeft > _pillFromLeft;
        _pillLeft = _pillFromLeft + (_pillToLeft - _pillFromLeft) * (forward ? trail : lead);
        _pillRight = _pillFromRight + (_pillToRight - _pillFromRight) * (forward ? lead : trail);
        if (time >= Motion.OpenTime) CompositionTarget.Rendering -= DrawPill;
        PlacePill();
    }

    private void PlacePill()
    {
        _pill.Margin = new Thickness(_pillLeft, 4, 0, 4);
        _pill.Width = Math.Max(0, _pillRight - _pillLeft);
    }

    private IEnumerable<View> Of(BarModuleKind kind) => _views.Where(view => view.Module.Kind == kind);

    private void Set(BarModuleKind kind, bool visible, string text, string label = "")
    {
        foreach (var view in Of(kind))
        {
            view.Frame.Visibility = Show(visible);
            var value = view.Icon != null || label.Length == 0 || view.Module.Format.Length > 0 ? text : label + " " + text;
            view.Text!.Text = view.Module.Format.Length == 0 ? value : view.Module.Format.Replace("{icon}", "").Replace("{value}", value).Trim();
            if (view.Icon != null && view.Module.Format.Length > 0) view.Icon.Visibility = Show(view.Module.Format.Contains("{icon}"));
            view.Text.Visibility = Show(view.Text.Text.Length > 0);
            Hide(view);
        }
    }

    public void UpdateTitle(string title)
    {
        if (_titleText == title) return;
        _titleText = title;
        ShowTitle();
    }

    private void ShowTitle() { Set(BarModuleKind.Title, _titleText.Length > 0, TitlePart(_titleText, Module(BarModuleKind.Title)?.Option("show") ?? "")); UpdateSections(); }

    public void UpdateClock(DateTime now)
    {
        var usual = _settings.Use24Hour ? "HH:mm" : "h:mm tt";
        // Unless told otherwise, the clock shows the date too while there is no date module.
        if (Module(BarModuleKind.Clock)?.Option("date") switch { "yes" => true, "no" => false, _ => !_settings.Shows(BarModuleKind.Date) }) usual = "ddd d MMM   " + usual;
        Set(BarModuleKind.Clock, true, Format(now, _settings.ClockFormat, usual));
        Set(BarModuleKind.Date, true, Format(now, _settings.DateFormat, "ddd d MMM") + (Module(BarModuleKind.Date)?.Option("week", false) == true ? $"  W{ISOWeek.GetWeekOfYear(now)}" : ""));
        foreach (var view in Of(BarModuleKind.Island)) ((BarIsland)view.Content).UpdateClock(Format(now, _settings.ClockFormat, _settings.Use24Hour ? "HH:mm" : "h:mm tt"));
        ShowLayout(); ShowFocus(); EndAwake();
    }

    /// <summary>A module that its style hides stays hidden.</summary>
    private void Hide(View view) { if (Look(view.Module.Style, view.Element).Hidden == true) view.Frame.Visibility = Visibility.Collapsed; }

    public void UpdateScript(BarModule module, string text, string tip)
    {
        _scripts[module] = (text, tip);
        ShowScripts();
    }

    private void ShowScripts()
    {
        foreach (var view in Of(BarModuleKind.Script))
        {
            if (!_scripts.TryGetValue(view.Module, out var output)) continue;
            view.Frame.Visibility = Show(output.Text.Length > 0);
            view.Text!.Text = view.Module.Format.Length == 0 ? output.Text : view.Module.Format.Replace("{icon}", "").Replace("{value}", output.Text).Trim();
            view.Frame.ToolTip = output.Tip.Length > 0 ? output.Tip : null;
            Hide(view);
        }
        UpdateSections();
    }

    internal static string Format(DateTime now, string format, string usual)
    {
        // A single letter means something else to .NET unless it is marked as a custom format.
        try { if (format.Length > 0) return now.ToString(format.Length == 1 ? "%" + format : format, CultureInfo.CurrentCulture); }
        catch (FormatException) { }
        return now.ToString(usual, CultureInfo.CurrentCulture);
    }

    public void UpdateMedia(NowPlayingState? state) { _playing = state; ShowMedia(); }

    private void ShowMedia()
    {
        var playing = _playing is { HasSession: true } ? _playing : null;
        foreach (var view in Of(BarModuleKind.Island)) ((BarIsland)view.Content).UpdateMusic(_playing);
        foreach (var view in Of(BarModuleKind.Media))
        {
            view.Frame.Visibility = Show(playing != null && (playing.IsPlaying || !view.Module.Option("hides", false)));
            if (playing == null) continue;
            var mark = _settings.MediaStyle == BarMediaStyle.Controls || !view.Module.Option("mark", true) ? "" : playing.IsPlaying ? "♪ " : "⏸ ";
            view.Text!.Text = mark + playing.Title + (string.IsNullOrWhiteSpace(playing.Artist) || !view.Module.Option("artist", true) ? "" : " – " + playing.Artist);
            if (playing.Artwork == null) _cover.Background = _accent;
            else if ((_cover.Background as ImageBrush)?.ImageSource != playing.Artwork) _cover.Background = new ImageBrush(playing.Artwork) { Stretch = Stretch.UniformToFill };
            _cover.Opacity = playing.IsPlaying ? 1 : .6;
            Hide(view);
            if (_toggle != null) ((TextBlock)_toggle.Content).Text = playing.IsPlaying ? "\uE769" : "\uE768";
            foreach (var (button, enabled) in new[] { (_previous, playing.CanPrevious), (_toggle, playing.CanToggle), (_next, playing.CanNext) })
                if (button != null) { button.IsEnabled = enabled; button.Opacity = enabled ? 1 : .35; }
        }
        UpdateSections();
    }

    /// <summary>The wallpaper on the screen now, for the island to show when it changes.</summary>
    public void UpdateWallpaper(string path) { foreach (var view in Of(BarModuleKind.Island)) ((BarIsland)view.Content).UpdateWallpaper(path); }

    public void Notify(IslandNotice notice) { foreach (var view in Of(BarModuleKind.Island)) ((BarIsland)view.Content).Notify(notice); }

    public void UpdateSystem(SystemSnapshot reading) { _reading = reading; ShowSystem(); }

    private void ShowSystem()
    {
        if (_reading is not { } reading) return;
        foreach (var view in Of(BarModuleKind.Island))
        {
            ((BarIsland)view.Content).UpdateVolume(reading.Volume, reading.Muted);
            ((BarIsland)view.Content).UpdateBattery(reading.Battery, reading.Charging);
        }
        ShowReadings(reading);
        Set(BarModuleKind.Volume, reading.Volume.HasValue, Module(BarModuleKind.Volume) is { } volume && IconAlone(volume) ? "" : reading.Muted ? "Muted" : $"{reading.Volume}%", reading.Muted ? "" : "Vol");
        foreach (var view in Of(BarModuleKind.Volume)) if (view.Icon != null && view.Module.Icon.Length == 0) view.Icon.Text = reading.Muted ? "\uE74F" : "\uE767";
        DressPills(BarModuleKind.Volume);
        ShowOsd(reading);
        var battery = Module(BarModuleKind.Battery);
        Set(BarModuleKind.Battery, reading.Battery.HasValue && !(reading.Charging && battery?.Option("hides", false) == true), BatteryText(reading, battery?.Option("show") ?? ""), reading.Charging ? "⚡" : "Bat");
        foreach (var view in Of(BarModuleKind.Battery))
        {
            if (view.Icon != null && view.Module.Icon.Length == 0) view.Icon.Text = reading.Charging ? "\uE83E" : "\uE83F";
            if (_pilled.Contains(view.Frame)) DressPill(view, view.Frame.IsMouseOver);
            else if (!reading.Charging && reading.Battery <= 20) view.Text!.Foreground = Frozen(Color.FromRgb(208, 138, 134)); else view.Text!.ClearValue(TextBlock.ForegroundProperty);
        }
        UpdateSections();
    }

    public void UpdateWeather(WeatherReport? report) { _weather = report; ShowWeather(); }

    private void ShowWeather()
    {
        Set(BarModuleKind.Weather, _weather != null, _weather == null ? "" : WeatherText(_weather, Module(BarModuleKind.Weather)?.Option("show") ?? ""));
        foreach (var view in Of(BarModuleKind.Weather))
        {
            if (_weather == null) continue;
            if (view.Icon != null && view.Module.Icon.Length == 0) view.Icon.Text = WeatherSource.Symbol(_weather.Code, _weather.IsDay);
            view.Frame.ToolTip = $"{_weather.Place}: {WeatherSource.Describe(_weather.Code)}";
        }
        UpdateSections();
    }

    private void UpdateSections()
    {
        foreach (var view in Of(BarModuleKind.Workspaces)) view.Frame.Visibility = Show(_settings.WorkspacesEnabled);
        foreach (var (section, row) in new[] { (_left, _leftRow), (_center, _centerRow), (_right, _rightRow) })
            section.Visibility = Show(row.Children.Cast<UIElement>().Any(child => child.Visibility == Visibility.Visible));
    }

    internal static Brush InkFor(Color color)
        => .299 * color.R + .587 * color.G + .114 * color.B > 140 ? Brushes.Black : Brushes.White;

    private static Color Parse(string text, string fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(text); }
        catch (Exception ex) when (ex is FormatException or NullReferenceException) { return (Color)ColorConverter.ConvertFromString(fallback); }
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <param name="Picture">How the workspace looked when it was last left, or null.</param>
internal sealed record WorkspacePreview(ImageSource? Picture, IReadOnlyList<string> Titles);
