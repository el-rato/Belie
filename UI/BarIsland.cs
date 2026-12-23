using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Models;
using WallpaperProfiles.Workspaces;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace WallpaperProfiles.UI;

internal enum IslandFace { Idle, Track, Volume, Workspace, Battery, LockKey, Wallpaper, Notification }

/// <summary>
/// A pill with the clock and the music that grows past the edge of the bar for a moment, to show a new track, the
/// volume, the workspace, a new wallpaper, the charger or the lock keys. Grown on the music, it has buttons for it.
/// Like a phone's island it is always one shape that springs to fit what it shows, gives a little when pressed, and
/// while an alert takes the pill the music waits in a small bubble beside it.
/// </summary>
internal sealed class BarIsland : Canvas
{
    private readonly BarFrame _frame = new() { ClipToBounds = true };
    // The faces keep the size they finish at while the shape around them moves, so nothing inside is laid out
    // again on every frame; the moving shape only changes the rounded window they are seen through.
    private readonly Grid _faces = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly RectangleGeometry _window = new();
    private readonly StackPanel _idle = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly DockPanel _track = new() { Opacity = 0, IsHitTestVisible = false };
    private readonly StackPanel _short = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0, IsHitTestVisible = false };
    private readonly TextBlock _clock = new() { Name = "TopBarIsland", VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _music = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Border _smallCover = new() { CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _largeCover = new() { CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _artist = new() { TextTrimming = TextTrimming.CharacterEllipsis, Opacity = .65 };
    private readonly TextBlock _shortText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _meter = new() { Width = 120, Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly Border _meterFill = new() { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _shortIcon = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0), Visibility = Visibility.Collapsed };
    private readonly Border _thumb = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Visibility = Visibility.Collapsed };
    private readonly StackPanel _controls = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
    private readonly Border _progress = new() { Height = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 5, 0, 0) };
    private readonly Border _progressFill = new() { CornerRadius = new CornerRadius(1.5) };
    private readonly Grid _progressTrack = new();
    private readonly TextBlock _toggleGlyph = new() { Text = "" };
    private readonly DispatcherTimer _ticking = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _keys = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private (bool Caps, bool Num)? _lockKeys;
    private (int? Level, bool Charging)? _battery;
    private string _wallpaper = "";
    private readonly DispatcherTimer _back = new();
    private readonly DispatcherTimer _rest = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly Stopwatch _time = new();
    private TopBarSettings _settings = new();
    private BarLook _look = new();
    private double _idleHeight, _idleWidth, _width, _height, _toWidth, _toHeight;
    private Spring _slot, _springWidth, _springHeight, _press = new() { At = 1, To = 1 }, _bubbleSize;
    private TimeSpan _lastFrame;
    private readonly ScaleTransform _squish = new(1, 1);
    private readonly ScaleTransform _bubbleScale = new(0, 0);
    private readonly Border _bubble = new() { IsHitTestVisible = false, Opacity = 0, RenderTransformOrigin = new System.Windows.Point(.5, .5) };
    private readonly Border _bubbleCover = new() { Margin = new Thickness(4) };
    private readonly StackPanel _notice = new() { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly TextBlock _noticeTitle = new() { TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _noticeBody = new() { TextTrimming = TextTrimming.CharacterEllipsis, Opacity = .7 };

    /// <summary>A spring that can be given a new rest point while it moves and keeps its speed.</summary>
    private struct Spring
    {
        public double At, Speed, To;
        public bool Settled => Math.Abs(At - To) < .3 && Math.Abs(Speed) < 4;

        /// <param name="response">Seconds for one swing; smaller is snappier.</param>
        /// <param name="damping">1 settles without overshoot; less bounces.</param>
        public void Step(double seconds, double response, double damping)
        {
            var stiffness = Math.Pow(2 * Math.PI / response, 2);
            var friction = 4 * Math.PI * damping / response;
            // Small steps keep a stiff spring steady when a frame comes late.
            for (var left = Math.Min(seconds, .1); left > 0; left -= .004)
            {
                var dt = Math.Min(.004, left);
                Speed += (-stiffness * (At - To) - friction * Speed) * dt;
                At += Speed * dt;
            }
        }

        public void Jump(double to) { At = To = to; Speed = 0; }
    }
    private bool _atBottom, _moving, _hovered;
    private NowPlayingState? _playing;
    private string _heard = "";
    private (int? Volume, bool Muted)? _volume;
    private int _workspace;

    /// <summary>A music button was pressed on the island.</summary>
    public event Action<PlaybackCommand>? Command;

    public IslandFace Face { get; private set; }
    internal System.Windows.Size Goal => new(_toWidth, _toHeight);
    internal bool IsMoving => _moving;
    internal bool ShowsBubble => _bubbleSize.To > 0;
    /// <summary>How much of the song's bar is filled, 0 to 1.</summary>
    internal double Progress => _progress.Visibility == Visibility.Visible ? _progressTrack.ColumnDefinitions[0].Width.Value : 0;
    internal BarFrame Frame => _frame;

    public BarIsland()
    {
        VerticalAlignment = VerticalAlignment.Stretch;
        _smallCover.Margin = new Thickness(16, 0, 8, 0);
        _largeCover.Margin = new Thickness(0, 0, 12, 0);
        _idle.Children.Add(_clock); _idle.Children.Add(_music);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        words.Children.Add(_title); words.Children.Add(_artist);
        DockPanel.SetDock(_largeCover, Dock.Left);
        _track.Children.Add(_largeCover); _track.Children.Add(words);
        _meter.Child = _meterFill;
        _short.Children.Add(_thumb); _short.Children.Add(_shortIcon); _short.Children.Add(_shortText); _short.Children.Add(_meter);
        _notice.Children.Add(_noticeTitle); _notice.Children.Add(_noticeBody);
        _short.Children.Add(_notice);
        _progressTrack.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) });
        _progressTrack.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _progressTrack.Children.Add(_progressFill);
        _progress.Child = _progressTrack;
        words.Children.Add(_progress);
        _controls.Children.Add(Control("", "Previous track", PlaybackCommand.Previous));
        _controls.Children.Add(Control(_toggleGlyph, "Play or pause", PlaybackCommand.Toggle));
        _controls.Children.Add(Control("", "Next track", PlaybackCommand.Next));
        DockPanel.SetDock(_controls, Dock.Right);
        _track.Children.Insert(1, _controls);
        _ticking.Tick += (_, _) => ShowProgress();
        _keys.Tick += (_, _) => ReadLockKeys();
        _faces.Children.Add(_idle); _faces.Children.Add(_track); _faces.Children.Add(_short);
        foreach (var face in new FrameworkElement[] { _idle, _track, _short }) { face.RenderTransform = new ScaleTransform(1, 1); face.RenderTransformOrigin = new System.Windows.Point(.5, .5); }
        _frame.Child = _faces;
        _frame.RenderTransform = _squish;
        _frame.RenderTransformOrigin = new System.Windows.Point(.5, .5);
        _bubble.Child = _bubbleCover;
        _bubble.RenderTransform = _bubbleScale;
        Children.Add(_frame);
        Children.Add(_bubble);
        // Pressed, it gives a little, and springs back when let go.
        _frame.PreviewMouseLeftButtonDown += (_, e) => { if (!OnButton(e.OriginalSource as DependencyObject)) Squeeze(.95); };
        _frame.PreviewMouseLeftButtonUp += (_, _) => Squeeze(1);
        _frame.MouseLeave += (_, _) => Squeeze(1);
        _back.Tick += (_, _) => { _back.Stop(); Turn(_hovered && _settings.IslandOnHover && HasMusic ? IslandFace.Track : IslandFace.Idle); };
        _rest.Tick += (_, _) => { _rest.Stop(); if (_hovered && _settings.IslandOnHover && HasMusic && Face == IslandFace.Idle) Turn(IslandFace.Track); };
        _frame.MouseEnter += (_, _) =>
        {
            _hovered = true;
            if (Face == IslandFace.Track && _back.IsEnabled && _back.Interval < TimeSpan.FromSeconds(1)) _back.Stop();
            else if (_settings.IslandOnHover && HasMusic && Face == IslandFace.Idle) { _rest.Stop(); _rest.Start(); }
        };
        _frame.MouseLeave += (_, _) =>
        {
            _hovered = false;
            _rest.Stop();
            if (Face == IslandFace.Track && !_back.IsEnabled) { _back.Interval = TimeSpan.FromMilliseconds(550); _back.Start(); }
        };
        SizeChanged += (_, _) => Place();
        Unloaded += (_, _) => { _back.Stop(); _rest.Stop(); _ticking.Stop(); _keys.Stop(); StopMoving(); };
        Loaded += (_, _) => { if (_settings.IslandOnLockKeys && IsVisible) _keys.Start(); };
        // Behind a full-screen app nobody sees it. A key pressed meanwhile is not news afterwards.
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) { _keys.Stop(); _ticking.Stop(); _lockKeys = null; }
            else if (IsLoaded && _settings.IslandOnLockKeys) _keys.Start();
        };
    }

    private bool HasMusic => _settings.IslandShowsMusic && _playing is { HasSession: true };

    /// <summary>
    /// The island's own settings, written as style declarations. They go under the module's style and the stylesheet,
    /// as every bar setting does, so a rule for #island still has the last word.
    /// </summary>
    internal static IEnumerable<KeyValuePair<string, string>> Declarations(TopBarSettings settings)
    {
        static KeyValuePair<string, string> Pair(string name, string value) => new(name, value);
        static string Px(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "px";
        yield return Pair("shape", settings.IslandShape == IslandShape.Notch ? "notch" : "island");
        if (settings.IslandBackground.Length > 0) yield return Pair("background", settings.IslandBackground);
        if (settings.IslandTextColor.Length > 0) yield return Pair("color", settings.IslandTextColor);
        if (settings.IslandAccentColor.Length > 0) yield return Pair("icon-color", settings.IslandAccentColor);
        if (settings.IslandHeight > 0) yield return Pair("height", Px(settings.IslandHeight));
        if (settings.IslandFont.Length > 0) yield return Pair("font-family", settings.IslandFont);
        if (settings.IslandBold) yield return Pair("font-weight", "bold");
    }

    private FrameworkElement? _edge;
    private bool Notch => _look.Shape == BarShape.Notch;

    /// <summary>How far the island's slot is from the screen edge it is docked to, which a notch reaches across.</summary>
    private double EdgeGap()
    {
        if (!Notch || _edge == null || !_edge.IsAncestorOf(this)) return 0;
        var top = TranslatePoint(default, _edge).Y + _edge.Margin.Top;
        var bottom = _edge.ActualHeight - TranslatePoint(new System.Windows.Point(0, ActualHeight), _edge).Y + _edge.Margin.Bottom;
        return Math.Max(0, _atBottom ? bottom : top);
    }

    /// <param name="height">The height of the bar.</param>
    /// <param name="edge">The bar, whose outer edge meets the screen's; a notch reaches up to it.</param>
    public void Apply(TopBarSettings settings, BarLook look, Brush background, Brush text, Brush accent, double height, bool preview, FrameworkElement? edge = null)
    {
        (_settings, _look, _atBottom, _edge) = (settings, look, settings.Edge == TopBarEdge.Bottom, edge);
        _idleHeight = Math.Max(10, look.Height ?? height);
        Height = height;
        _frame.Background = look.Background ?? background;
        _frame.BorderBrush = look.BorderColor ?? accent;
        _frame.BorderThickness = look.Border ?? new Thickness(0);
        _frame.Opacity = look.Opacity ?? 1;
        _frame.Shape(Notch, _atBottom);
        _frame.Cursor = System.Windows.Input.Cursors.Hand;
        // A clipped frame would lose the notch's shoulders.
        _frame.ClipToBounds = !Notch;
        // Pressed, a notch gives from the free end and stays joined to the screen.
        _frame.RenderTransformOrigin = new System.Windows.Point(.5, !Notch ? .5 : _atBottom ? 1 : 0);
        var size = look.Size ?? settings.FontSize;
        _clock.FontSize = size * 1.1; _title.FontSize = size; _artist.FontSize = size * .85; _shortText.FontSize = size;
        _shortIcon.FontSize = size * 1.15;
        _shortText.Foreground = _noticeTitle.Foreground = _noticeBody.Foreground = look.Color ?? text;
        // The song and its artist are in the accent, like the progress bar and visualizer beside them.
        _title.Foreground = _artist.Foreground = look.Color ?? accent;
        _noticeTitle.FontSize = size; _noticeBody.FontSize = size * .88;
        _noticeTitle.MaxWidth = _noticeBody.MaxWidth = Math.Max(120, settings.IslandWidth - Grown * 2.2);
        foreach (var button in _controls.Children.OfType<Button>()) { button.Foreground = look.Color ?? text; button.FontSize = size * 1.05; }
        // Following the wallpaper, the clock takes its accent, so it changes with the rest; the text color barely does.
        _clock.Foreground = look.Color ?? (settings.Colors == TopBarColors.Wallpaper ? accent : text);
        if (look.Font is { Length: > 0 } font) SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, BarFonts.Find(font)); else ClearValue(System.Windows.Documents.TextElement.FontFamilyProperty);
        _clock.FontWeight = look.Weight ?? FontWeights.Normal;
        _clock.Visibility = settings.IslandShowsClock ? Visibility.Visible : Visibility.Collapsed;
        _smallCover.Width = _smallCover.Height = Math.Max(10, _idleHeight * .62);
        _bubble.Background = _frame.Background;
        var tall = Grown;
        _largeCover.Width = _largeCover.Height = Math.Max(12, tall * .68);
        // The cover sits evenly inside the round end, its corners following the pill's.
        _largeCover.CornerRadius = new CornerRadius(_largeCover.Width * (.08 + .2 * Round));
        _track.Margin = new Thickness(Math.Max(4, (tall - _largeCover.Width) / 2), 0, tall * .36, 0);
        var color = look.IconColor ?? accent;
        foreach (var old in _music.Children.OfType<AudioSpectrumView>().ToArray()) _music.Children.Remove(old);
        foreach (var old in _track.Children.OfType<AudioSpectrumView>().ToArray()) _track.Children.Remove(old);
        if (_smallCover.Parent == null) _music.Children.Add(_smallCover);
        _music.Children.Add(Visualizer(color, settings.VisualizerWidth * .62, _idleHeight * .56, preview));
        var large = Visualizer(color, settings.VisualizerWidth * .62, tall * .5, preview);
        DockPanel.SetDock(large, Dock.Right);
        _track.Children.Insert(1, large);
        _meterFill.Background = _progressFill.Background = color;
        _shortIcon.Foreground = color;
        _shortIcon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        _progress.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(46, 255, 255, 255));
        _thumb.Height = Math.Max(12, tall * .62); _thumb.Width = _thumb.Height * 16 / 9; _thumb.CornerRadius = new CornerRadius(Math.Max(3, tall * .12));
        _controls.Visibility = settings.IslandMusicControls ? Visibility.Visible : Visibility.Collapsed;
        if (settings.IslandOnLockKeys && IsLoaded) _keys.Start(); else if (!settings.IslandOnLockKeys) { _keys.Stop(); _lockKeys = null; }
        _meter.Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(50, 255, 255, 255));
        _heard = Key(_playing);
        ShowMusic();
        Turn(Face, animate: false);
    }

    private AudioSpectrumView Visualizer(Brush color, double width, double height, bool preview)
    {
        var skin = _settings.VisualizerSkin is SpectrumSkin.Ring or SpectrumSkin.Arc or SpectrumSkin.Radial ? SpectrumSkin.Mirrored : _settings.VisualizerSkin;
        var view = new AudioSpectrumView { Bars = Math.Max(3, (int)Math.Round(_settings.VisualizerBars * .62)), PreviewMode = preview, Width = Math.Max(12, width), Height = Math.Max(6, height), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        view.UpdateAppearance(true, color, new DesktopWidget { SpectrumSkin = skin });
        view.ToolTip = null;
        return view;
    }

    private double Grown => Math.Max(_idleHeight, _idleHeight * _settings.IslandGrowth);
    /// <summary>How round its ends are, 0 for square and 1 for a full pill.</summary>
    private double Round => Math.Clamp(_settings.IslandRoundness / 100, 0, 1);

    public void UpdateClock(string text) { if (_clock.Text == text) return; _clock.Text = text; if (Face == IslandFace.Idle) Turn(IslandFace.Idle); }

    private static string Key(NowPlayingState? state) => state is { HasSession: true } ? state.Title + "\n" + state.Artist : "";

    private DateTime _musicSeen;
    private readonly Dictionary<string, DateTime> _announced = new();

    public void UpdateMusic(NowPlayingState? state)
    {
        var now = DateTime.UtcNow;
        var real = state is { HasSession: true } && state.Title != "Unknown track";
        if (real) _musicSeen = now;
        // A player that vanishes for a second, or has no title yet between songs, keeps what was shown.
        else if (_playing is { HasSession: true } && now - _musicSeen < TimeSpan.FromSeconds(3)) return;
        var first = _playing == null;
        _playing = state;
        var key = Key(state);
        // Coming back to a song shown a moment ago, as when two players take turns, is not a new song.
        var changed = key.Length > 0 && key != _heard && !(_announced.TryGetValue(key, out var shown) && now - shown < TimeSpan.FromMinutes(1));
        if (key.Length > 0 && key != _heard)
        {
            foreach (var old in _announced.Where(item => now - item.Value > TimeSpan.FromMinutes(1)).Select(item => item.Key).ToList()) _announced.Remove(old);
            _announced[key] = now;
        }
        _heard = key;
        ShowMusic();
        // Music that was already on when the bar started is not news.
        if (changed && !first && state!.IsPlaying && _settings.IslandOnTrack && _settings.IslandShowsMusic) Announce(IslandFace.Track);
        else if (!HasMusic && Face == IslandFace.Track) Turn(IslandFace.Idle);
        else Turn(Face);
    }

    private void ShowMusic()
    {
        _music.Visibility = HasMusic ? Visibility.Visible : Visibility.Collapsed;
        if (!HasMusic) return;
        if (_playing!.Artwork == null) _smallCover.Background = _largeCover.Background = _meterFill.Background;
        else if ((_smallCover.Background as ImageBrush)?.ImageSource != _playing.Artwork)
            _smallCover.Background = _largeCover.Background = new ImageBrush(_playing.Artwork) { Stretch = Stretch.UniformToFill };
        _smallCover.Opacity = _playing.IsPlaying ? 1 : .55;
        _bubbleCover.Background = _smallCover.Background;
        _title.Text = _playing.Title; _artist.Text = _playing.Artist;
        _toggleGlyph.Text = _playing.IsPlaying ? "" : "";
        foreach (var button in _controls.Children.OfType<Button>())
            button.IsEnabled = (PlaybackCommand)button.Tag switch { PlaybackCommand.Previous => _playing.CanPrevious, PlaybackCommand.Next => _playing.CanNext, _ => _playing.CanToggle };
        ShowProgress();
        AutomationProperties.SetName(this, $"{_clock.Text}, {_playing.Title}, {_playing.Artist}");
    }

    public void UpdateVolume(int? volume, bool muted)
    {
        var changed = _volume is { } before && before != (volume, muted);
        _volume = (volume, muted);
        if (!changed || volume == null || !_settings.IslandOnVolume) return;
        Say(muted ? "" : "", muted ? "Muted" : $"Volume {volume}%");
        _meter.Visibility = Visibility.Visible;
        _meterFill.Width = _meter.Width * (muted ? 0 : volume.Value) / 100;
        Announce(IslandFace.Volume);
    }

    public void UpdateWorkspace(int index, string name)
    {
        var changed = _workspace != 0 && index != _workspace;
        _workspace = index;
        if (!changed || index == 0 || !_settings.IslandOnWorkspace) return;
        Say(null, name);
        Announce(IslandFace.Workspace);
    }

    /// <summary>A short message: an icon and words, until something adds a meter or a picture.</summary>
    private void Say(string? icon, string text)
    {
        _shortIcon.Text = icon ?? "";
        _shortIcon.Visibility = icon == null ? Visibility.Collapsed : Visibility.Visible;
        _shortText.Text = text;
        _meter.Visibility = _thumb.Visibility = _notice.Visibility = Visibility.Collapsed;
        _shortText.Visibility = Visibility.Visible;
    }

    /// <summary>A new notification, such as a message: the app's picture, who it is from and what it says.</summary>
    public void Notify(IslandNotice notice)
    {
        if (!_settings.IslandOnNotifications) return;
        Say(notice.Logo == null ? "\uEA8F" : null, "");
        _shortText.Visibility = Visibility.Collapsed;
        _noticeTitle.Text = notice.More > 0 ? $"{notice.Title}  ·  +{notice.More} more" : notice.Title;
        var body = _settings.IslandNotificationText ? notice.Body : "";
        if (body.Length == 0) body = notice.App.Length > 0 && notice.App != notice.Title ? notice.App : "New notification";
        _noticeBody.Text = body;
        _notice.Visibility = Visibility.Visible;
        if (notice.Logo != null)
        {
            _thumb.Background = new ImageBrush(notice.Logo) { Stretch = Stretch.Uniform };
            _thumb.Width = _thumb.Height;
            _thumb.Visibility = Visibility.Visible;
        }
        AutomationProperties.SetName(this, $"{notice.App}: {notice.Title}");
        Announce(IslandFace.Notification);
    }

    /// <summary>Puts away whatever the island grew to show.</summary>
    public void Dismiss()
    {
        _back.Stop();
        Turn(_hovered && _settings.IslandOnHover && HasMusic ? IslandFace.Track : IslandFace.Idle);
    }

    /// <summary>Says when the charger goes in or out, and when the battery runs low.</summary>
    public void UpdateBattery(int? level, bool charging)
    {
        var before = _battery;
        _battery = (level, charging);
        if (before is not { } was || level is not { } now || !_settings.IslandOnBattery) return;
        if (charging != was.Charging) Say(charging ? "" : "", charging ? $"Charging  {now}%" : $"On battery  {now}%");
        else if (!charging && was.Level is { } old && (old > 20 && now <= 20 || old > 10 && now <= 10)) Say("", $"Battery low  {now}%");
        else return;
        _meter.Visibility = Visibility.Visible;
        _meterFill.Width = _meter.Width * now / 100;
        Announce(IslandFace.Battery);
    }

    [DllImport("user32.dll")] private static extern short GetKeyState(int key);

    private void ReadLockKeys()
    {
        var now = (Caps: (GetKeyState(0x14) & 1) != 0, Num: (GetKeyState(0x90) & 1) != 0);
        var before = _lockKeys;
        _lockKeys = now;
        if (before is not { } was || was == now) return;
        Say("", now.Caps != was.Caps ? $"Caps Lock {(now.Caps ? "on" : "off")}" : $"Num Lock {(now.Num ? "on" : "off")}");
        Announce(IslandFace.LockKey);
    }

    /// <summary>Shows a new wallpaper with a small picture of it.</summary>
    public async void UpdateWallpaper(string path)
    {
        var before = _wallpaper;
        _wallpaper = path;
        if (before.Length == 0 || path.Length == 0 || string.Equals(before, path, StringComparison.OrdinalIgnoreCase) || !_settings.IslandOnWallpaper) return;
        var height = (int)Math.Max(16, Math.Ceiling(_thumb.Height * 2));
        var picture = await Task.Run(() =>
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelHeight = height;
                image.UriSource = new Uri(path); image.EndInit(); image.Freeze();
                return (ImageSource?)image;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or ArgumentException or InvalidOperationException or COMException) { return null; }
        });
        if (_wallpaper != path) return;
        Say(picture == null ? "" : null, WallpaperName(path));
        if (picture != null) { _thumb.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill }; _thumb.Width = _thumb.Height * 16 / 9; _thumb.Visibility = Visibility.Visible; }
        Announce(IslandFace.Wallpaper);
    }

    /// <summary>"wallhaven-zpvqyj_1920x1080.png" reads as "wallhaven zpvqyj".</summary>
    internal static string WallpaperName(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        name = System.Text.RegularExpressions.Regex.Replace(name, @"[_\-\s]*\d{3,5}x\d{3,5}$", "");
        name = System.Text.RegularExpressions.Regex.Replace(name, @"[_\-.]+", " ").Trim();
        if (name.Length == 0) name = "New wallpaper";
        return name.Length > 32 ? name[..31].TrimEnd() + "…" : name;
    }

    private Button Control(object glyph, string label, PlaybackCommand command)
    {
        var button = new Button
        {
            Content = glyph, Tag = command, Padding = new Thickness(7, 2, 7, 2), Margin = new Thickness(1, 0, 1, 0), Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand, Focusable = false, ToolTip = label
        };
        button.SetResourceReference(System.Windows.Controls.Control.FontFamilyProperty, "IconFont");
        AutomationProperties.SetName(button, label);
        // The island stays grown while the buttons are used.
        button.Click += (_, e) => { e.Handled = true; Command?.Invoke(command); if (!_hovered) Announce(IslandFace.Track); };
        return button;
    }

    /// <summary>How far along the song is, moving while it plays.</summary>
    private void ShowProgress()
    {
        if (_playing is not { HasSession: true } playing || playing.Duration <= TimeSpan.Zero || !_settings.IslandMusicControls)
        { _progress.Visibility = Visibility.Collapsed; _ticking.Stop(); return; }
        _progress.Visibility = Visibility.Visible;
        var done = Math.Clamp(playing.Elapsed(DateTimeOffset.UtcNow).TotalSeconds / playing.Duration.TotalSeconds, 0, 1);
        _progressTrack.ColumnDefinitions[0].Width = new GridLength(done, GridUnitType.Star);
        _progressTrack.ColumnDefinitions[1].Width = new GridLength(1 - done, GridUnitType.Star);
        if (Face == IslandFace.Track && playing.IsPlaying) { if (!_ticking.IsEnabled) _ticking.Start(); }
        else _ticking.Stop();
    }

    internal void Announce(IslandFace face)
    {
        _back.Stop();
        _back.Interval = TimeSpan.FromSeconds(face switch
        {
            IslandFace.Track => _settings.IslandSeconds,
            // A message needs time to be read.
            IslandFace.Notification => Math.Max(4, _settings.IslandSeconds + 1),
            _ => Math.Min(1.6, _settings.IslandSeconds)
        });
        Turn(face);
        _back.Start();
    }

    private void Turn(IslandFace face, bool animate = true)
    {
        var turned = face != Face;
        Face = face;
        if (turned) ShowProgress();
        var limit = new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity);
        var padding = _look.Padding ?? new Thickness(_idleHeight * .6, 0, _idleHeight * .6, 0);
        _idle.Margin = new Thickness(padding.Left, 0, padding.Right, 0);
        _idle.Measure(limit);
        _idleWidth = Math.Max(_look.MinWidth ?? 0, Math.Max(_idleHeight, _idle.DesiredSize.Width));
        switch (face)
        {
            case IslandFace.Track:
                // As wide as the song needs, up to the grown width set for it.
                _track.Measure(limit);
                var widest = Math.Max(_idleWidth, _settings.IslandWidth);
                (_toWidth, _toHeight) = (Math.Clamp(_track.DesiredSize.Width, Math.Min(widest, Math.Max(_idleWidth + Grown, Grown * 5)), widest), Grown); break;
            case IslandFace.Notification:
                _short.Measure(limit);
                (_toWidth, _toHeight) = (Math.Max(_idleWidth, _short.DesiredSize.Width + Grown * .9), Grown); break;
            case IslandFace.Volume or IslandFace.Workspace or IslandFace.Battery or IslandFace.LockKey or IslandFace.Wallpaper:
                _short.Measure(limit);
                (_toWidth, _toHeight) = (_short.DesiredSize.Width + _idleHeight * 1.4, Math.Max(_idleHeight, Grown * .8)); break;
            default:
                (_toWidth, _toHeight) = (_idleWidth, _idleHeight); break;
        }
        // The music steps aside into a bubble while something else has the pill.
        var bubble = HasMusic && face is not (IslandFace.Idle or IslandFace.Track) ? _toHeight : 0;
        _springWidth.To = _toWidth; _springHeight.To = _toHeight; _bubbleSize.To = bubble; _slot.To = _idleWidth;
        // Big enough for the face leaving and the one arriving; it shrinks to fit once the change is over.
        Room(Math.Max(_toWidth, _width), Math.Max(_toHeight, _height));
        // A change already under way keeps moving toward the new size instead of jumping to it.
        animate = (animate || _moving) && Animated && _width > 0;
        if (!animate)
        {
            StopMoving();
            _springWidth.Jump(_toWidth); _springHeight.Jump(_toHeight); _bubbleSize.Jump(bubble); _press.Jump(_press.To); _slot.Jump(_idleWidth);
            (_width, _height) = (_toWidth, _toHeight);
            Room(_toWidth, _toHeight);
            Fade(double.MaxValue); Place(); return;
        }
        if (Math.Abs(_width - _toWidth) < .5 && Math.Abs(_height - _toHeight) < .5 && _bubbleSize.Settled && _slot.Settled && !_moving) { if (turned) Fade(double.MaxValue); return; }
        // Only a new face fades in again; the same one just changes size.
        if (turned || !_moving) _time.Restart();
        Start();
    }

    private void Room(double width, double height)
    {
        var border = _frame.BorderThickness;
        _faces.Width = Math.Max(1, width - border.Left - border.Right);
        _faces.Height = Math.Max(1, height - border.Top - border.Bottom);
    }

    private bool Animated => _settings.AnimationsEnabled && SystemParameters.ClientAreaAnimation && IsLoaded;

    private bool OnButton(DependencyObject? item)
    {
        for (; item != null && item != _frame; item = item is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item))
            if (item is Button) return true;
        return false;
    }

    private void Squeeze(double to)
    {
        if (Math.Abs(_press.To - to) < .001) return;
        _press.To = to;
        if (!Animated) { _press.Jump(to); Place(); return; }
        Start();
    }

    private void Start()
    {
        if (_moving) return;
        _moving = true;
        _lastFrame = TimeSpan.Zero;
        if (!_time.IsRunning) _time.Restart();
        CompositionTarget.Rendering += Move;
    }

    private void StopMoving() { if (!_moving) return; _moving = false; CompositionTarget.Rendering -= Move; }

    private void Move(object? sender, EventArgs e)
    {
        var now = (e as RenderingEventArgs)?.RenderingTime ?? _time.Elapsed;
        var seconds = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Max(0, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;
        if (seconds <= 0) return;
        var speed = Math.Max(.1, _settings.AnimationSpeed);
        seconds *= speed;
        // Growing it overshoots a little and settles; shrinking back is calmer.
        var growing = _springWidth.To >= _springWidth.At;
        var (response, damping) = growing ? (.4, .84) : (.34, .95);
        _springWidth.Step(seconds, response, damping);
        _springHeight.Step(seconds, response, damping);
        _bubbleSize.Step(seconds, .36, .86);
        _slot.Step(seconds, .4, 1);
        _press.Step(seconds, .22, .8);
        (_width, _height) = (Math.Max(1, _springWidth.At), Math.Max(1, _springHeight.At));
        var time = _time.Elapsed.TotalMilliseconds * speed;
        Fade(time);
        if (_springWidth.Settled && _springHeight.Settled && _bubbleSize.Settled && _press.Settled && _slot.Settled && time >= FadeIn + Motion.FadeTime)
        {
            Room(_toWidth, _toHeight);
            StopMoving();
            _springWidth.Jump(_toWidth); _springHeight.Jump(_toHeight); _bubbleSize.Jump(_bubbleSize.To); _press.Jump(_press.To); _slot.Jump(_idleWidth);
            (_width, _height) = (_toWidth, _toHeight);
            Fade(double.MaxValue);
        }
        Place();
    }

    /// <summary>Milliseconds the new face waits, so the old one is gone and the shape has begun to make room.</summary>
    private const double FadeIn = 90, FadeOut = 110;

    /// <param name="time">Milliseconds since the island began to change; double.MaxValue to finish.</param>
    private void Fade(double time)
    {
        void Toward(UIElement face, bool shown)
        {
            var progress = shown ? Math.Clamp((time - FadeIn) / Motion.FadeTime, 0, 1) : Math.Clamp(time / FadeOut, 0, 1);
            var eased = Motion.Fade(progress);
            face.Opacity = progress >= 1 ? shown ? 1 : 0 : face.Opacity + ((shown ? 1 : 0) - face.Opacity) * eased;
            // What comes in settles into place from a touch smaller; what leaves shrinks a touch.
            if (face.RenderTransform is ScaleTransform scale) scale.ScaleX = scale.ScaleY = .94 + .06 * face.Opacity;
            // A hidden visualizer does not listen or draw.
            face.Visibility = shown || face.Opacity > 0 ? Visibility.Visible : Visibility.Hidden;
        }
        Toward(_idle, Face == IslandFace.Idle); Toward(_track, Face == IslandFace.Track); Toward(_short, Face is not (IslandFace.Idle or IslandFace.Track));
        // Only the grown music face has buttons to press.
        _track.IsHitTestVisible = Face == IslandFace.Track;
    }

    private void Place()
    {
        Width = Math.Max(1, _slot.At > 0 ? _slot.At : _idleWidth);
        var slot = ActualHeight > 0 ? ActualHeight : Height;
        // The grown island keeps its near edge. A notch reaches across to the screen's, and grows away from it.
        var inset = Math.Max(0, (slot - _idleHeight) / 2);
        var reach = Notch ? inset + EdgeGap() : 0;
        _frame.Width = _width; _frame.Height = _height + reach;
        _frame.Padding = new Thickness(0, _atBottom ? 0 : reach, 0, _atBottom ? reach : 0);
        var round = Round;
        // A notch's corners are those at its free end, and the shoulders that join it to the screen.
        var radius = _look.Radius ?? new CornerRadius((Notch ? Math.Min(_idleHeight, _height) : _height) / 2 * round);
        _frame.CornerRadius = radius;
        if (Notch) _faces.Clip = null;
        else
        {
            var edge = _frame.BorderThickness;
            double inner = Math.Max(0, _width - edge.Left - edge.Right), tall = Math.Max(0, _height - edge.Top - edge.Bottom);
            double across = double.IsNaN(_faces.Width) ? inner : _faces.Width, down = double.IsNaN(_faces.Height) ? tall : _faces.Height;
            _window.Rect = new Rect((across - inner) / 2, (down - tall) / 2, inner, tall);
            _window.RadiusX = _window.RadiusY = Math.Max(0, Math.Min(radius.TopLeft, tall / 2) - edge.Left);
            _faces.Clip = _window;
        }
        var size = Math.Max(0, _bubbleSize.At);
        var full = Math.Max(1, _bubbleSize.To > 0 ? _bubbleSize.To : _toHeight);
        var shift = (size + 6 * Math.Clamp(size / full, 0, 1)) / 2;
        SetLeft(_frame, (Width - _width) / 2 - shift);
        SetTop(_frame, _atBottom ? slot - inset - _height : inset - reach);
        _squish.ScaleX = _squish.ScaleY = _press.At;
        _bubble.Visibility = size > .5 ? Visibility.Visible : Visibility.Collapsed;
        _bubble.Width = _bubble.Height = full;
        _bubble.CornerRadius = new CornerRadius(full / 2 * round);
        _bubbleCover.CornerRadius = new CornerRadius(Math.Max(0, (full / 2 - 4) * round));
        _bubbleScale.ScaleX = _bubbleScale.ScaleY = Math.Clamp(size / full, 0, 1.2);
        _bubble.Opacity = Math.Clamp(size / full, 0, 1) * (_look.Opacity ?? 1);
        // It rides beside the pill, and slides out from under it as the two part.
        SetLeft(_bubble, (Width + _width) / 2 - shift + 6 * Math.Clamp(size / full, 0, 1) - full * (1 - Math.Clamp(size / full, 0, 1)) / 2);
        SetTop(_bubble, _atBottom ? slot - inset - full : inset);
    }
}
