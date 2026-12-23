using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;
using WinForms = System.Windows.Forms;

namespace WallpaperProfiles.UI;

/// <summary>
/// Belie's lock screen, in the spirit of hyprlock on Hyprland: the wallpaper sharpening into a blur as it opens, a bold
/// clock, your picture inside a slowly turning two color ring, a round password field, status pills in the corner and
/// what is playing. Four styles arrange the same parts. The same view fills the screen and sits small in the settings.
/// </summary>
internal sealed class LockScreenView : Grid
{
    /// <summary>The foreground is laid out on a screen this many pixels high and scaled to fit.</summary>
    private const double DesignHeight = 1080;
    private static readonly Color Wrong = Color.FromRgb(0xF3, 0x8B, 0xA8), Right = Color.FromRgb(0xA6, 0xE3, 0xA1);

    private readonly LockScreenSettings _settings;
    private readonly LockScreenState _state;
    private readonly bool _live, _asks, _secure, _backgroundOnly;
    private readonly Grid _back = new();
    private readonly Image _sharp = new() { Stretch = Stretch.UniformToFill };
    private readonly Image _background = new() { Stretch = Stretch.UniformToFill };
    private readonly Grid _scene = new();
    private readonly Viewbox _foreground;
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _quiet = new() { Interval = TimeSpan.FromSeconds(30) };
    private Color _accent = Color.FromRgb(0xDD, 0xF7, 0x9D);
    private LinearGradientBrush _ring = new();
    private FontFamily _clockFont = new("Segoe UI"), _textFont = new("Segoe UI");

    // The parts, made once and placed by the style.
    private readonly TextBlock _clock = new(), _hours = new(), _minutes = new(), _date = new(), _greeting = new(), _message = new();
    private readonly TextBlock _weather = new(), _battery = new(), _batteryGlyph = new(), _musicTitle = new(), _musicArtist = new();
    private readonly Image _art = new() { Stretch = Stretch.UniformToFill };
    private FrameworkElement _weatherPill = new Border(), _batteryPill = new Border(), _musicCard = new Border();
    private readonly List<FrameworkElement> _entrances = new();
    private Brush? _clockFill;

    // The password field.
    private readonly PasswordBox _password = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0), PasswordChar = '●', VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0) };
    private readonly GlowBorder _field = new();
    private readonly TextBlock _placeholder = new() { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _verdict = new() { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 17, Margin = new Thickness(0, 14, 0, 0), Opacity = .85, MinHeight = 24, TextAlignment = TextAlignment.Center };
    private readonly DropShadowEffect _glow = new() { ShadowDepth = 0, BlurRadius = 26, Opacity = .35 };
    private System.Windows.Controls.Button? _windowsSignIn;
    private bool _active, _checking;
    private int _wrong, _lockouts;
    private bool _waiting;
    private readonly bool _canHandOver;
    private WindowsNowPlayingSource? _music;
    private int _ticks;

    /// <summary>The right password was typed.</summary>
    public event Action? Unlocked;
    /// <summary>The right password was given and the screen starts to leave, before <see cref="Unlocked"/>.</summary>
    public event Action? Unlocking;

    /// <summary>The field was clicked: the mouse's way of pressing a key.</summary>
    public event Action? FieldClicked;
    /// <summary>Too many wrong passwords, or Windows sign-in was asked for: Windows should lock and take over.</summary>
    public event Action? HandOver;

    /// <param name="live">Full screen: it moves, plays videos and reads what is playing. The preview stays still.</param>
    /// <param name="secure">Whether a password is needed afterwards, which the field says.</param>
    /// <param name="asksPassword">The field takes the password, in the opt-in mode that does not lock Windows.</param>
    /// <param name="backgroundOnly">For the other monitors: the background alone.</param>
    public LockScreenView(LockScreenSettings settings, LockScreenState state, bool live, bool secure, bool asksPassword = false, bool backgroundOnly = false)
    {
        _settings = settings; _state = state; _live = live; _asks = asksPassword; _secure = secure || asksPassword; _backgroundOnly = backgroundOnly;
        _canHandOver = Coordination.LockScreenService.CanHandOver(settings);
        ClipToBounds = true;
        Background = new SolidColorBrush(Color.FromRgb(10, 11, 14));
        if (HexColor.TryParse(settings.AccentColor, out var chosen)) _accent = chosen;
        else if (HexColor.TryParse(state.Accent, out var fromWallpaper)) _accent = fromWallpaper;
        _back.Children.Add(_sharp); _back.Children.Add(_background);
        Children.Add(_back);
        _foreground = new Viewbox { Child = _scene, Stretch = Stretch.Uniform, Visibility = backgroundOnly ? Visibility.Collapsed : Visibility.Visible };
        Children.Add(_foreground);
        Loaded += async (_, _) =>
        {
            Fit();
            if (!_backgroundOnly && _scene.Children.Count == 0) { Build(); Refresh(); _tick.Tick += (_, _) => Refresh(); if (!_resting) _tick.Start(); }
            if (_live && !Recolor) Enter();
            try { await ShowBackgroundAsync(); }
            finally { _ready.TrySetResult(); }
        };
        Unloaded += (_, _) => { _tick.Stop(); _quiet.Stop(); _password.Clear(); _music?.Dispose(); _music = null; };
        SizeChanged += (_, _) => Fit();
    }

    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Done once it is laid out and its background is drawn, so it can be faded in over an older one.</summary>
    internal Task Ready => _ready.Task;

    /// <summary>
    /// Made to take over from a screen already up, in a new accent: it appears in place, without the way in, so it can
    /// fade in over the old one.
    /// </summary>
    internal bool Recolor { get; init; }

    /// <summary>The color everything is drawn in.</summary>
    internal Color AccentShown => _accent;

    /// <summary>Whether someone is using the password field, when the screen must not be swapped for a new one.</summary>
    internal bool Busy => _active || _checking || _waiting || _unlocking;

    /// <summary>Carries the wrong tries over from the screen this replaces, so a new color does not mean more guesses.</summary>
    internal void TakeOver(LockScreenView old) { _wrong = old._wrong; _lockouts = old._lockouts; }

    private void Fit()
    {
        var aspect = ActualWidth > 0 && ActualHeight > 0 ? ActualWidth / ActualHeight : 16 / 9d;
        _scene.Width = DesignHeight * aspect; _scene.Height = DesignHeight;
    }

    private Brush Text => new SolidColorBrush(TextColor);
    /// <summary>The color chosen for the words, or else a pale tint of the wallpaper's accent that reads over the dimmed picture.</summary>
    private Color TextColor => HexColor.TryParse(_settings.TextColor, out var color) ? color : WallpaperInk(_accent);

    /// <summary>The wallpaper's accent, lifted toward white until it reads on a dark screen, then paled a little more.</summary>
    internal static Color WallpaperInk(Color accent, double towardWhite = .22)
    {
        static double Light(Color c) => (c.R * .299 + c.G * .587 + c.B * .114) / 255;
        static Color Mix(Color c, double t) => Color.FromRgb((byte)(c.R + (255 - c.R) * t), (byte)(c.G + (255 - c.G) * t), (byte)(c.B + (255 - c.B) * t));
        var lifted = accent;
        for (var step = 0; step < 20 && Light(lifted) < .62; step++) lifted = Mix(lifted, .1);
        return Mix(lifted, towardWhite);
    }
    private Brush Soft(double opacity) => new SolidColorBrush(Color.FromArgb((byte)(opacity * 255), TextColor.R, TextColor.G, TextColor.B));
    private Brush Accent => new SolidColorBrush(_accent);

    // ---------------------------------------------------------------- building

    private void Build()
    {
        Fonts();
        // Some styles bring their own colors, unless an accent was chosen.
        if (!HexColor.TryParse(_settings.AccentColor, out _))
        {
            if (_settings.Style == LockStyle.Neon) _accent = Turn(_accent, 0);
        }
        _ring = Ring();
        BuildOverlays();
        BuildParts();
        switch (_settings.Style)
        {
            case LockStyle.Stacked: BuildStacked(); break;
            case LockStyle.Glass: BuildGlass(); break;
            case LockStyle.Terminal: BuildTerminal(); break;
            case LockStyle.Wordmark: BuildWordmark(); break;
            case LockStyle.Analog: BuildAnalog(); break;
            case LockStyle.Neon: BuildNeon(); break;
            case LockStyle.Minimal: BuildMinimal(); break;
            case LockStyle.Bento: BuildBento(); break;
            case LockStyle.Anime: BuildAnime(); break;
            case LockStyle.Washi: BuildWashi(); break;
            default: BuildHyprlock(); break;
        }
    }


    /// <summary>The shape of the password field, which each style draws in its own way.</summary>
    private enum FieldKind { Pill, Prompt, Box, Underline, Neon, Bubble }

    private FieldKind Kind => _settings.Style switch
    {
        LockStyle.Terminal => FieldKind.Prompt,
        LockStyle.Wordmark => FieldKind.Box,
        LockStyle.Minimal or LockStyle.Washi => FieldKind.Underline,
        LockStyle.Neon => FieldKind.Neon,
        LockStyle.Anime => FieldKind.Bubble,
        _ => FieldKind.Pill
    };

    private static readonly HashSet<string> Installed = System.Windows.Media.Fonts.SystemFontFamilies.Select(font => font.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
    private static string First(params string[] names) => names.FirstOrDefault(Installed.Contains) ?? "Segoe UI";

    private void Fonts()
    {
        var own = _settings.Style switch
        {
            LockStyle.Stacked or LockStyle.Neon => First("Bahnschrift", "Segoe UI Black", "Segoe UI"),
            LockStyle.Terminal => First("JetBrainsMono Nerd Font", "JetBrains Mono", "Cascadia Mono", "Cascadia Code", "Consolas"),
            LockStyle.Glass or LockStyle.Analog or LockStyle.Minimal or LockStyle.Bento => First("Segoe UI Variable Display", "Segoe UI"),
            LockStyle.Anime => First("Segoe UI Black", "Bahnschrift", "Segoe UI"),
            LockStyle.Washi => "",
            _ => First("JetBrainsMono Nerd Font", "JetBrains Mono", "Segoe UI Variable Display", "Segoe UI")
        };
        var clock = _settings.ClockFont.Trim().Length > 0 ? _settings.ClockFont.Trim() : own;
        _clockFont = clock.Length > 0 ? new FontFamily(clock + ", Segoe UI") : WashiFont("Light");
        _textFont = _settings.Style switch
        {
            LockStyle.Terminal => _clockFont,
            LockStyle.Neon => new FontFamily(First("Bahnschrift", "Segoe UI") + ", Segoe UI"),
            _ => new FontFamily(First("Segoe UI Variable Text", "Segoe UI") + ", Segoe UI")
        };
    }

    /// <summary>Hyprland's border: the accent and a close neighbour of it, turning slowly. The neighbour is near enough on
    /// the color wheel that the ring still reads as the wallpaper's color.</summary>
    private LinearGradientBrush Ring()
    {
        // Washi's one line is the wallpaper's color, plain and still.
        if (_settings.Style == LockStyle.Washi) return new LinearGradientBrush(_accent, _accent, 0);
        var second = Turn(_accent, 24);
        var ring = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        ring.GradientStops.Add(new GradientStop(_accent, 0));
        ring.GradientStops.Add(new GradientStop(second, 1));
        var turn = new RotateTransform(0, .5, .5);
        ring.RelativeTransform = turn;
        if (_live && _settings.AnimatedBorder)
            Endless(turn, RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(7)) { RepeatBehavior = RepeatBehavior.Forever });
        return ring;
    }

    /// <summary>The color with its hue turned by some degrees, made bright enough to glow.</summary>
    internal static Color Turn(Color color, double degrees)
    {
        var (h, s, l) = ToHsl(color);
        // A grey has no hue to turn, and turning it would invent a color; it goes towards white instead.
        if (s < .2) return FromHsl(h, s, Math.Max(l, .93));
        return FromHsl((h + degrees + 360) % 360, Math.Max(s, .55), Math.Clamp(l, .55, .72));
    }

    private static (double H, double S, double L) ToHsl(Color c)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2;
        if (max == min) return (0, 0, l);
        var d = max - min;
        var s = l > .5 ? d / (2 - max - min) : d / (max + min);
        var h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60, s, l);
    }

    private static Color FromHsl(double h, double s, double l)
    {
        double Channel(double t)
        {
            var q = l < .5 ? l * (1 + s) : l + s - l * s; var p = 2 * l - q;
            t = (t + 1) % 1;
            return t < 1 / 6d ? p + (q - p) * 6 * t : t < .5 ? q : t < 2 / 3d ? p + (q - p) * (2 / 3d - t) * 6 : p;
        }
        var hue = h / 360;
        return Color.FromRgb((byte)Math.Round(Channel(hue + 1 / 3d) * 255), (byte)Math.Round(Channel(hue) * 255), (byte)Math.Round(Channel(hue - 1 / 3d) * 255));
    }

    private void BuildOverlays()
    {
        if (!_settings.Grain) return;
        // Darker corners pull the eye to the middle, and fine grain keeps a large blur from looking flat.
        var vignette = new RadialGradientBrush { RadiusX = .78, RadiusY = .78 };
        vignette.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), .5));
        vignette.GradientStops.Add(new GradientStop(Color.FromArgb(150, 0, 0, 0), 1));
        _back.Children.Add(new Rectangle { Fill = vignette, IsHitTestVisible = false });
        _back.Children.Add(new Rectangle { Fill = new ImageBrush(Noise.Value) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 160, 160), ViewportUnits = BrushMappingMode.Absolute }, Opacity = .07, IsHitTestVisible = false });
    }

    private static readonly Lazy<BitmapSource> Noise = new(() =>
    {
        const int size = 160;
        var pixels = new byte[size * size * 4];
        var random = new Random(7);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var light = (byte)(random.Next(2) * 255);
            pixels[i] = pixels[i + 1] = pixels[i + 2] = light;
            pixels[i + 3] = (byte)random.Next(40, 255);
        }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        bitmap.Freeze();
        return bitmap;
    });

    private void BuildParts()
    {
        Dress(_clock, _clockFont, Math.Clamp(_settings.ClockSize, 60, 400), FontWeights.SemiBold, Text);
        // The clock takes the accent: it shades into it towards the bottom and glows in it.
        if (!HexColor.TryParse(_settings.TextColor, out _))
        {
            var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            shade.GradientStops.Add(new GradientStop(TextColor, .3));
            shade.GradientStops.Add(new GradientStop(WallpaperColors.Mix(TextColor, _accent, .6), 1));
            _clock.Foreground = _clockFill = shade;
        }
        _clock.Effect = new DropShadowEffect { BlurRadius = 60, ShadowDepth = 0, Opacity = .55, Color = _accent };
        Dress(_date, _textFont, 26, FontWeights.SemiBold, Accent);
        _date.Typography.Capitals = FontCapitals.AllSmallCaps;
        Dress(_greeting, _textFont, 24, FontWeights.Normal, Soft(.92));
        _greeting.Text = "Hi, " + PersonName();
        Dress(_message, _textFont, 21, FontWeights.Normal, Soft(.78));
        _message.Text = _settings.Message.Trim();
        _message.TextWrapping = TextWrapping.Wrap; _message.MaxWidth = 760; _message.TextAlignment = TextAlignment.Center;
        _message.Visibility = _message.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        Dress(_weather, _textFont, 19, FontWeights.SemiBold, Text);
        Dress(_battery, _textFont, 19, FontWeights.SemiBold, Text);
        Dress(_batteryGlyph, new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), 18, FontWeights.Normal, Accent);
        _batteryGlyph.Margin = new Thickness(0, 0, 10, 0); _batteryGlyph.VerticalAlignment = VerticalAlignment.Center;
        _weatherPill = Pill(_weather);
        _batteryPill = Pill(Row(_batteryGlyph, _battery));
        Dress(_musicTitle, _textFont, 19, FontWeights.SemiBold, Text);
        Dress(_musicArtist, _textFont, 16, FontWeights.Normal, Soft(.7));
        foreach (var text in new[] { _musicTitle, _musicArtist }) { text.TextTrimming = TextTrimming.CharacterEllipsis; text.MaxWidth = 380; }
        _musicCard = MusicCard();

        BuildField();
    }

    private static void Dress(TextBlock text, FontFamily font, double size, FontWeight weight, Brush color)
    {
        text.FontFamily = font; text.FontSize = size; text.FontWeight = weight; text.Foreground = color;
        text.HorizontalAlignment = HorizontalAlignment.Center;
    }

    private string PersonName() => _settings.DisplayName.Trim().Length > 0 ? _settings.DisplayName.Trim() : AccountIdentity.Name();

    private static StackPanel Row(params UIElement[] parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var part in parts) row.Children.Add(part);
        return row;
    }

    private static StackPanel Column(HorizontalAlignment align, params UIElement[] parts)
    {
        var column = new StackPanel { HorizontalAlignment = align };
        foreach (var part in parts) column.Children.Add(part);
        return column;
    }

    /// <summary>A small rounded glass pill, like a status bar module.</summary>
    private Border Pill(UIElement content) => new()
    {
        Child = content, CornerRadius = new CornerRadius(22), Padding = new Thickness(18, 9, 20, 10), Margin = new Thickness(8, 0, 0, 0),
        Background = new SolidColorBrush(Color.FromArgb(105, 14, 15, 20)), BorderBrush = new SolidColorBrush(Color.FromArgb(70, _accent.R, _accent.G, _accent.B)), BorderThickness = new Thickness(1.5)
    };

    private Border MusicCard()
    {
        var art = new Border { Width = 54, Height = 54, CornerRadius = new CornerRadius(12), ClipToBounds = true, Margin = new Thickness(0, 0, 16, 0), Background = new SolidColorBrush(Color.FromArgb(60, _accent.R, _accent.G, _accent.B)) };
        art.Clip = new RectangleGeometry(new Rect(0, 0, 54, 54), 12, 12);
        var note = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 22, Foreground = Accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var artGrid = new Grid(); artGrid.Children.Add(note); artGrid.Children.Add(_art); art.Child = artGrid;
        var icon = MusicControls(art);
        var words = Column(HorizontalAlignment.Left, _musicTitle, _musicArtist);
        _musicTitle.HorizontalAlignment = _musicArtist.HorizontalAlignment = HorizontalAlignment.Left;
        words.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Child = Row(icon, words), CornerRadius = new CornerRadius(20), Padding = new Thickness(12, 12, 26, 12),
            Background = new SolidColorBrush(Color.FromArgb(110, 14, 15, 20)), BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed
        };
    }

    private const string PlayGlyph = "\uE768", PauseGlyph = "\uE769";
    private readonly List<TextBlock> _playPause = new();
    private bool _musicPlaying;

    /// <summary>Whether the music controls show, for tests.</summary>
    internal bool MusicControlsShown => _musicControls.Any(controls => controls.Visibility == Visibility.Visible);
    private readonly List<FrameworkElement> _musicControls = new();

    /// <summary>
    /// The music icon, which grows sideways into controls while the pointer is on it: previous, play or pause, and next,
    /// in a pill in the style's accent. It stays inside the card or tile, over the words next to the icon.
    /// </summary>
    private FrameworkElement MusicControls(Border art)
    {
        var holder = new Grid { HorizontalAlignment = art.HorizontalAlignment, VerticalAlignment = art.VerticalAlignment, Margin = art.Margin, Background = Brushes.Transparent };
        // Over the words beside it, not under them.
        System.Windows.Controls.Panel.SetZIndex(holder, 1);
        art.Margin = new Thickness(0);
        art.HorizontalAlignment = HorizontalAlignment.Stretch; art.VerticalAlignment = VerticalAlignment.Stretch;
        holder.Children.Add(art);
        // The icon dims a little, so the controls read as belonging to it.
        var shade = new Border { CornerRadius = art.CornerRadius, Background = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), Opacity = 0, IsHitTestVisible = false };
        holder.Children.Add(shade);
        TextBlock Glyph(string glyph, double size) => new()
        {
            Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size, Foreground = Text,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        Border Button(TextBlock glyph, double size, string name, PlaybackCommand command, bool main = false)
        {
            var idle = main ? Accent : Brushes.Transparent;
            var button = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = idle, Child = glyph,
                Cursor = System.Windows.Input.Cursors.Hand, Margin = new Thickness(2, 0, 2, 0)
            };
            if (main) glyph.Foreground = new SolidColorBrush(WallpaperColors.Mix(_accent, Colors.Black, .78));
            System.Windows.Automation.AutomationProperties.SetName(button, name);
            button.MouseEnter += (_, _) => button.Background = main ? new SolidColorBrush(WallpaperColors.Mix(_accent, Colors.White, .25)) : new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));
            button.MouseLeave += (_, _) => button.Background = idle;
            button.MouseLeftButtonUp += async (_, e) => { e.Handled = true; await PlaybackAsync(command); };
            return button;
        }
        var toggle = Glyph(_musicPlaying ? PauseGlyph : PlayGlyph, 15);
        _playPause.Add(toggle);
        var pill = new Border
        {
            Child = Row(Button(Glyph("\uE892", 13), 30, "Previous", PlaybackCommand.Previous), Button(toggle, 36, "Play or pause", PlaybackCommand.Toggle, main: true), Button(Glyph("\uE893", 13), 30, "Next", PlaybackCommand.Next)),
            CornerRadius = new CornerRadius(23), Padding = new Thickness(5),
            Background = new SolidColorBrush(Color.FromArgb(240, 18, 19, 24)), BorderBrush = new SolidColorBrush(Color.FromArgb(110, _accent.R, _accent.G, _accent.B)), BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 18, Opacity = .45, Color = Colors.Black },
            // Starts where the icon starts and reaches past it to the right, over the title.
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, -120, 0), Visibility = Visibility.Collapsed, Opacity = 0
        };
        holder.Children.Add(pill);
        _musicControls.Add(pill);
        // It grows out of the icon.
        var grow = new ScaleTransform(1, 1, 0, 0);
        pill.RenderTransform = grow;
        pill.SizeChanged += (_, _) => grow.CenterY = pill.ActualHeight / 2;
        var hide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        void Show(bool show)
        {
            hide.Stop();
            if (show == (pill.Visibility == Visibility.Visible && pill.Opacity > 0)) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var time = TimeSpan.FromMilliseconds(show ? 170 : 140);
            pill.Visibility = Visibility.Visible;
            var fade = new DoubleAnimation(show ? 1 : 0, time) { EasingFunction = ease };
            if (!show) fade.Completed += (_, _) => { if (!holder.IsMouseOver) pill.Visibility = Visibility.Collapsed; };
            pill.BeginAnimation(OpacityProperty, fade);
            shade.BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, time));
            var width = new DoubleAnimation(show ? .45 : 1, show ? 1 : .6, time) { EasingFunction = ease };
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, width);
        }
        hide.Tick += (_, _) => { hide.Stop(); if (!holder.IsMouseOver) Show(false); };
        holder.MouseEnter += (_, _) => Show(true);
        holder.MouseLeave += (_, _) => { hide.Stop(); hide.Start(); };
        _showMusicControls.Add(Show);
        return holder;
    }

    private readonly List<Action<bool>> _showMusicControls = new();

    /// <summary>Brings the music controls up as if the pointer were on the icon, for tests.</summary>
    internal void HoverMusic(bool on) { foreach (var show in _showMusicControls) show(on); }

    /// <summary>Plays, pauses or skips the music from the lock screen, and lets the player be heard over the silence.</summary>
    private async Task PlaybackAsync(PlaybackCommand command)
    {
        if (!_live || _music == null) return;
        try
        {
            LockMedia.TakenOver = true;
            if (_music.AppId is { } app) LockSound.Current?.Allow(app);
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            if (!await _music.SendAsync(command, TimeSpan.Zero, cancel.Token)) return;
            // Shown at once; the player confirms a moment later.
            if (command == PlaybackCommand.Toggle) ShowPlaying(!_musicPlaying);
            await Task.Delay(450);
            await InfoAsync();
        }
        catch (Exception ex) { Logger.Warn("The lock screen could not control the music: " + ex.Message); }
    }

    private void ShowPlaying(bool playing)
    {
        _musicPlaying = playing;
        foreach (var glyph in _playPause) glyph.Text = playing ? PauseGlyph : PlayGlyph;
    }

    /// <summary>The picture inside the turning ring, or the first letter of the name when Windows has no picture.</summary>
    private FrameworkElement Avatar(double size)
    {
        var grid = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center };
        var inner = new Ellipse { Margin = new Thickness(6) };
        var path = AccountIdentity.Picture();
        ImageSource? picture = null;
        if (path != null)
            try
            {
                var image = new BitmapImage();
                image.BeginInit(); image.UriSource = new Uri(path); image.DecodePixelWidth = 256; image.CacheOption = BitmapCacheOption.OnLoad; image.EndInit();
                image.Freeze();
                picture = image;
            }
            catch (Exception ex) { Logger.Warn("The account picture could not be read: " + ex.Message); }
        if (picture != null) inner.Fill = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
        else
        {
            var fill = new LinearGradientBrush(Color.FromArgb(255, _accent.R, _accent.G, _accent.B), Turn(_accent, 24), 45);
            inner.Fill = fill;
        }
        grid.Children.Add(inner);
        if (picture == null)
            grid.Children.Add(new TextBlock { Text = PersonName()[..1].ToUpper(CultureInfo.CurrentCulture), FontFamily = _clockFont, FontSize = size * .38, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(16, 17, 22)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        grid.Children.Add(new Ellipse { Stroke = _ring, StrokeThickness = 3.5 });
        // The ring turns all the time, so its glow is drawn from a picture rather than worked out again every frame.
        return new GlowBox(grid, new DropShadowEffect { ShadowDepth = 0, BlurRadius = 30, Opacity = .45, Color = _accent });
    }

    private void BuildField()
    {
        var terminal = Kind == FieldKind.Prompt;
        // A prompt, and Washi's line under a left-aligned clock, write from the left like the words around them.
        var fromLeft = terminal || _settings.Style == LockStyle.Washi;
        _password.Foreground = Text; _password.CaretBrush = Accent; _password.FontFamily = _textFont; _password.FontSize = terminal ? 24 : 22;
        _password.HorizontalContentAlignment = fromLeft ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        _password.Visibility = _asks ? Visibility.Visible : Visibility.Collapsed;
        _placeholder.FontFamily = _textFont; _placeholder.FontSize = terminal ? 22 : 19; _placeholder.Foreground = Soft(.55);
        if (fromLeft) _placeholder.HorizontalAlignment = HorizontalAlignment.Left;
        _placeholder.Margin = new Thickness(6, 0, 0, 0);
        if (Kind == FieldKind.Neon) { _placeholder.Foreground = new SolidColorBrush(Color.FromArgb(200, _accent.R, _accent.G, _accent.B)); _password.PasswordChar = '■'; }
        System.Windows.Automation.AutomationProperties.SetName(_password, "Password");
        // The box takes the keys but shows nothing itself; the typed characters are drawn over it, so they can move.
        _password.Foreground = Brushes.Transparent; _password.SelectionBrush = Brushes.Transparent; _password.SelectionOpacity = 0;
        _dots.HorizontalAlignment = fromLeft ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        _dots.VerticalAlignment = VerticalAlignment.Center; _dots.IsHitTestVisible = false;
        _caret.Fill = Accent; _caret.Width = 2.5; _caret.Height = terminal ? 26 : 24; _caret.RadiusX = _caret.RadiusY = 1.2;
        _caret.Margin = new Thickness(4, 0, 0, 0); _caret.VerticalAlignment = VerticalAlignment.Center; _caret.Visibility = Visibility.Collapsed;
        _dots.Children.Add(_caret);
        // The words follow the cursor, so an open, empty field reads "| Enter password" as a text box would.
        _dots.Children.Add(_placeholder);
        var inside = new Grid();
        inside.Children.Add(_password); inside.Children.Add(_dots);
        if (terminal)
        {
            // A prompt in front, as a shell asks for a password.
            var prompt = new TextBlock { Text = "❯ ", FontFamily = _clockFont, FontSize = 24, FontWeight = FontWeights.Bold, Foreground = _ring, VerticalAlignment = VerticalAlignment.Center };
            var line = new DockPanel();
            DockPanel.SetDock(prompt, Dock.Left);
            line.Children.Add(prompt); line.Children.Add(inside);
            _field.Child = line;
        }
        else _field.Child = inside;
        _field.RenderTransform = new TranslateTransform();
        _field.BorderBrush = _ring;
        _glow.Color = _accent;
        switch (Kind)
        {
            case FieldKind.Prompt:
                _field.Height = 48; _field.Width = 520; _field.Padding = new Thickness(18, 0, 18, 0);
                _field.Background = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0));
                break;
            case FieldKind.Box:
                // A slim square box, as under a big word.
                _field.Width = 340; _field.Height = 46; _field.Padding = new Thickness(16, 0, 16, 0);
                _field.Background = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0));
                _field.Glow = _glow;
                break;
            case FieldKind.Underline:
                _field.Width = 340; _field.Height = 50; _field.Padding = new Thickness(6, 0, 6, 0);
                _field.Background = Brushes.Transparent;
                break;
            case FieldKind.Neon:
                _field.Width = 410; _field.Height = 60; _field.CornerRadius = new CornerRadius(6); _field.Padding = new Thickness(24, 0, 24, 0);
                _field.Background = new SolidColorBrush(Color.FromArgb(150, 10, 4, 22));
                _glow.BlurRadius = 42;
                _field.Glow = _glow;
                break;
            case FieldKind.Bubble:
                // A white speech bubble with dark writing, as in a manga panel.
                _field.Width = 400; _field.Height = 64; _field.CornerRadius = new CornerRadius(32); _field.Padding = new Thickness(28, 0, 28, 0);
                _field.Background = new SolidColorBrush(Color.FromArgb(245, 252, 251, 255));
                _placeholder.Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x6A, 0x78));
                // The cursor in the accent made dark, so it shows on white.
                _caret.Fill = new SolidColorBrush(WallpaperColors.Mix(_accent, Colors.Black, .35));
                _field.Glow = _glow;
                break;
            default:
                _field.Width = 380; _field.Height = 62; _field.CornerRadius = new CornerRadius(31); _field.Padding = new Thickness(28, 0, 28, 0);
                _field.Background = new SolidColorBrush(Color.FromArgb(120, 12, 13, 18));
                _field.Glow = _glow;
                break;
        }
        Shape(active: false);
        _verdict.Foreground = Text; _verdict.FontFamily = _textFont;
        ShowPlaceholder();
        if (!_asks && !_settings.ShowHint) _field.Visibility = Visibility.Collapsed;
        // The field is the one place a click counts, so a stray click on the background leaves the screen up.
        _field.Cursor = System.Windows.Input.Cursors.Hand;
        _field.AddHandler(MouseUpEvent, new System.Windows.Input.MouseButtonEventHandler((_, e) => { if (e.ChangedButton == System.Windows.Input.MouseButton.Left) FieldClicked?.Invoke(); }), handledEventsToo: true);
        if (!_asks) return;

        _password.PasswordChanged += (_, _) => { ShowTyped(); ShowPlaceholder(); _quiet.Stop(); _quiet.Start(); };
        _password.KeyDown += async (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; await CheckAsync(); }
            else if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; HidePassword(); }
        };
        _quiet.Tick += (_, _) => HidePassword();
        if (_settings.OwnPassword != null)
        {
            _forgot = LinkButton("Forgot password?", "Get back in with the recovery code you saved.");
            _forgot.Click += (_, _) => Forgot();
        }
        // With Belie's own password and none on Windows, Windows would let anyone in, so it is not offered.
        if (!_canHandOver) return;
        _windowsSignIn = LinkButton("Use Windows sign-in", "Locks with Windows, which also takes a PIN, face or fingerprint.");
        _windowsSignIn.Click += (_, _) => HandOver?.Invoke();
    }

    private System.Windows.Controls.Button LinkButton(string text, string tip) => new()
    {
        Content = text, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Text, FontFamily = _textFont,
        FontSize = 15, Opacity = .6, Cursor = System.Windows.Input.Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0), Padding = new Thickness(8, 4, 8, 4),
        ToolTip = tip
    };

    private System.Windows.Controls.Button? _forgot;
    private bool _recovering;

    /// <summary>The recovery code was right: the forgotten password should be removed.</summary>
    public event Action? Recovered;

    /// <summary>Whether the field takes the recovery code rather than the password, for tests.</summary>
    internal bool Recovering => _recovering;

    /// <summary>
    /// "Forgot password?": with a recovery code the field takes that instead. Without one, it says how to get in anyway.
    /// </summary>
    internal void Forgot()
    {
        if (_checking || _waiting) return;
        if (_settings.RecoveryCode == null)
        {
            ShowPassword();
            _verdict.Text = _canHandOver
                ? "Use Windows sign-in, then set a new password in Belie."
                : "No recovery code was made. Press Ctrl+Alt+Del and sign out; once you're back, remove the password in Belie's lock screen settings.";
            return;
        }
        _recovering = !_recovering;
        _password.Clear();
        if (_forgot != null) _forgot.Content = _recovering ? "Use the password instead" : "Forgot password?";
        System.Windows.Automation.AutomationProperties.SetName(_password, _recovering ? "Recovery code" : "Password");
        ShowPassword();
        _verdict.Text = _recovering ? "Type the recovery code you saved." : "";
    }

    /// <summary>The field's line, thicker while it takes the password.</summary>
    private void Shape(bool active)
    {
        _field.BorderThickness = Kind switch
        {
            FieldKind.Prompt => new Thickness(active ? 4 : 3, 0, 0, 0),
            FieldKind.Underline => new Thickness(0, 0, 0, active ? 2.5 : 1.5),
            FieldKind.Box => new Thickness(active ? 2.5 : 1.6),
            FieldKind.Neon => new Thickness(active ? 3 : 2),
            FieldKind.Bubble => new Thickness(active ? 3.6 : 3),
            _ => new Thickness(active ? 3.2 : 2.5)
        };
        var glow = Kind switch { FieldKind.Neon => active ? 1 : .7, FieldKind.Underline or FieldKind.Prompt => 0, _ => active ? .85 : .35 };
        _glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(glow, TimeSpan.FromMilliseconds(active ? 200 : 300)));
    }

    /// <summary>The field, the line under it and the Windows sign-in button, as one piece.</summary>
    private StackPanel FieldBlock(HorizontalAlignment align)
    {
        var block = Column(align, _field, _verdict);
        _field.HorizontalAlignment = _verdict.HorizontalAlignment = align;
        foreach (var link in new[] { _forgot, _windowsSignIn })
            if (link != null) { link.HorizontalAlignment = align; block.Children.Add(link); }
        return block;
    }

    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal };
    private readonly Rectangle _caret = new();
    private const int MostDots = 22;

    /// <summary>Whether the drawn typing cursor shows, for tests.</summary>
    internal bool CaretShown => _caret.Visibility == Visibility.Visible;

    /// <summary>How many characters are drawn in the field, for tests.</summary>
    internal int TypedDots => _dots.Children.Count - 2 - _leaving;
    private int _leaving;

    /// <summary>
    /// Keeps one drawn character per typed one: a new one pops in, a deleted one shrinks away. Only the length is
    /// read, never the characters.
    /// </summary>
    private void ShowTyped()
    {
        if (_unlocking) return;
        int length;
        using (var typed = _password.SecurePassword) length = Math.Min(typed.Length, MostDots);
        var shown = TypedDots;
        if (length != shown) Gust(length > shown ? 1 : -1);
        for (; shown < length; shown++)
        {
            var dot = Dot();
            _dots.Children.Insert(_dots.Children.Count - 2 - _leaving, dot);
            Arrive(dot);
        }
        for (; shown > length; shown--)
        {
            var index = _dots.Children.Count - 3 - _leaving;
            if (index < 0) break;
            var dot = (FrameworkElement)_dots.Children[index];
            if (length == 0 || !_live)
            {
                _dots.Children.RemoveAt(index);
                continue;
            }
            // Deleting shrinks the last one away and closes the gap after it.
            _dots.Children.RemoveAt(index);
            _dots.Children.Insert(_dots.Children.Count - 2 - _leaving, dot);
            _leaving++;
            var shrink = new DoubleAnimation(0, TimeSpan.FromMilliseconds(130)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            shrink.Completed += (_, _) => { if (_dots.Children.Contains(dot)) { _dots.Children.Remove(dot); _leaving--; } };
            (dot.RenderTransform as ScaleTransform)?.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
            (dot.RenderTransform as ScaleTransform)?.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
            dot.BeginAnimation(WidthProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(130)));
        }
        if (length == 0) { _dots.Children.RemoveRange(0, _dots.Children.Count - 2); _leaving = 0; }
    }

    /// <summary>One typed character, in the style's own shape: each style types in its own way.</summary>
    private FrameworkElement Dot()
    {
        const double size = 12;
        TextBlock Glyph(string text, double fontSize, Brush fill, double width, FontFamily font) => new()
        {
            Text = text, FontSize = fontSize, Foreground = fill, FontFamily = font, Width = width, Height = fontSize * 1.3,
            TextAlignment = TextAlignment.Center, FontWeight = FontWeights.Bold
        };
        var margin = new Thickness(4, 0, 4, 0);
        FrameworkElement dot;
        switch (_settings.Style)
        {
            case LockStyle.Stacked:
                // Tall bars, like the stacked digits.
                dot = new Rectangle { Width = 5, Height = 24, RadiusX = 1, RadiusY = 1, Fill = Accent };
                margin = new Thickness(3, 0, 3, 0);
                break;
            case LockStyle.Glass:
                // Frosted beads with a bright rim.
                dot = new Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), Stroke = Text, StrokeThickness = 1.5 };
                break;
            case LockStyle.Terminal:
                // A shell echoes asterisks.
                dot = Glyph("*", 22, Text, 14, _textFont);
                margin = new Thickness(0);
                break;
            case LockStyle.Wordmark:
                dot = new Rectangle { Width = size, Height = size, Fill = Accent };
                break;
            case LockStyle.Analog:
                // The ticks of a clock face.
                dot = new Rectangle { Width = 3, Height = 18, RadiusX = 1.5, RadiusY = 1.5, Fill = Text };
                margin = new Thickness(5, 0, 5, 0);
                break;
            case LockStyle.Neon:
                dot = new Rectangle { Width = size, Height = size, Fill = Accent, Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Color = _accent, Opacity = .9 } };
                break;
            case LockStyle.Minimal:
                // Barely there.
                dot = new Ellipse { Width = 7, Height = 7, Fill = Text };
                margin = new Thickness(5, 0, 5, 0);
                break;
            case LockStyle.Bento:
                // Little tiles, like the grid.
                dot = new Rectangle { Width = size, Height = size, RadiusX = 3.5, RadiusY = 3.5, Fill = Accent };
                margin = new Thickness(3, 0, 3, 0);
                break;
            case LockStyle.Anime:
                // Stars in the speech bubble.
                dot = Glyph("★", 20, new SolidColorBrush(WallpaperColors.Mix(_accent, Colors.Black, .45)), 20, new FontFamily("Segoe UI Symbol, Segoe UI"));
                margin = new Thickness(1, 0, 1, 0);
                break;
            case LockStyle.Washi:
                // A drop of ink from a brush, never quite round and never the same twice.
                dot = InkDrop();
                // A hand never spaces them evenly or keeps them quite on the line.
                var lift = (_brush.NextDouble() - .5) * 4;
                margin = new Thickness(2.5 + _brush.NextDouble() * 3, lift, 2.5 + _brush.NextDouble() * 3, -lift);
                break;
            default:
                dot = new Ellipse { Width = size, Height = size, Fill = Text };
                break;
        }
        dot.Margin = margin;
        dot.VerticalAlignment = VerticalAlignment.Center;
        return dot;
    }

    private readonly Random _brush = new();

    /// <summary>
    /// One part of an ink drop and how it comes onto the paper: grown from <see cref="From"/>, starting
    /// <see cref="After"/> ms in and taking <see cref="Over"/> ms, from <see cref="Start"/> of its size, ending at
    /// <see cref="Settle"/> opacity once dry. A drop pressed <see cref="Twice"/> swells in two goes; a bleed spreads
    /// faster one way than the other, by <see cref="StretchX"/> and <see cref="StretchY"/>.
    /// </summary>
    private sealed record InkPart(string Kind, Point From, int After, int Over, double Start, double Settle, bool Twice = false, double StretchX = 1, double StretchY = 1);

    /// <summary>
    /// A drop of ink as a brush leaves it on washi. Every drop is its own: how big, which way the brush came in and how
    /// long its point is, how heavy the ink, whether it pooled at the rim as it dried, how far the wet edge soaks out
    /// and which way, whether the paper's fibres draw it out in fine threads, and whether a speck flew off.
    /// </summary>
    private Canvas InkDrop()
    {
        const double width = 15, height = 13;
        double Any(double from, double to) => from + _brush.NextDouble() * (to - from);
        var ink = TextColor;
        Color At(double alpha) => Color.FromArgb((byte)Math.Round(255 * Math.Clamp(alpha, 0, 1)), ink.R, ink.G, ink.B);
        Geometry Blot(double across, double down, double rough, Point middle, double tail = 0, double entry = 0, double turn = 0, int points = 14)
        {
            // A closed curve through points at uneven distances around the middle, drawn out to a point at the entry.
            var start = _brush.NextDouble() * Math.PI * 2;
            var around = Enumerable.Range(0, points).Select(i =>
            {
                var angle = start + i * Math.PI * 2 / points;
                var off = Math.IEEERemainder(angle - entry, Math.PI * 2);
                var reach = 1 + (_brush.NextDouble() * 2 - 1) * rough + tail * Math.Exp(-off * off / .12);
                var (x, y) = (Math.Cos(angle) * across * reach, Math.Sin(angle) * down * reach);
                return new Point(middle.X + x * Math.Cos(turn) - y * Math.Sin(turn), middle.Y + x * Math.Sin(turn) + y * Math.Cos(turn));
            }).ToArray();
            var figure = new PathFigure { StartPoint = around[0], IsClosed = true, IsFilled = true };
            for (var i = 0; i < points; i++)
            {
                Point P(int k) => around[(k + points) % points];
                var (before, from, to, after) = (P(i - 1), P(i), P(i + 1), P(i + 2));
                figure.Segments.Add(new BezierSegment(
                    new Point(from.X + (to.X - before.X) / 6, from.Y + (to.Y - before.Y) / 6),
                    new Point(to.X - (after.X - from.X) / 6, to.Y - (after.Y - from.Y) / 6), to, true));
            }
            var blot = new PathGeometry { Figures = { figure } };
            blot.Freeze();
            return blot;
        }
        System.Windows.Shapes.Path Part(Geometry shape, Brush fill, InkPart how) => new() { Data = shape, Fill = fill, Tag = how };

        var size = Any(.68, 1.35);
        var middle = new Point(width / 2 + Any(-1, 1.5), height / 2 + Any(-1, 1.5));
        // Mostly from the upper left, as a hand writes, but the brush wanders.
        var entry = -2.3 + Any(-.8, .8);
        var round = _brush.NextDouble() < .2;
        var tail = round ? Any(.05, .3) : Any(.55, 1.9);
        var squash = Any(.75, 1.15);
        var heavy = Any(.78, 1);
        var radius = 4.4 * size;

        // The wet edge, soaking out further one way than the other, and pale.
        var reach = Any(1.4, 2.5);
        var drift = new Point(middle.X + Any(-2.2, 2.2), middle.Y + Any(-2, 2));
        var wet = Part(Blot(radius * reach, radius * reach * squash, Any(.28, .5), drift, tail * .4, entry, points: 22),
            new RadialGradientBrush { GradientStops = { new GradientStop(At(heavy * Any(.38, .55)), 0), new GradientStop(At(heavy * .3), .5), new GradientStop(At(.08), .85), new GradientStop(At(0), 1) } },
            new InkPart("bleed", drift, (int)Any(30, 160), (int)Any(700, 2200), Any(.3, .55), Any(.4, .75), StretchX: Any(.65, 1.35), StretchY: Any(.65, 1.35)));

        // The body: densest where the brush pressed, or pooled at the rim where the ink dried from the middle out.
        var pooled = _brush.NextDouble() < .3;
        var body = new RadialGradientBrush
        {
            Center = new Point(.5 - Math.Cos(entry) * .1, .5 - Math.Sin(entry) * .1), RadiusX = .6, RadiusY = .6,
            GradientOrigin = new Point(.5 - Math.Cos(entry) * Any(.08, .18), .5 - Math.Sin(entry) * Any(.08, .18))
        };
        if (pooled) { body.GradientStops.Add(new GradientStop(At(heavy * .6), 0)); body.GradientStops.Add(new GradientStop(At(heavy), .78)); body.GradientStops.Add(new GradientStop(At(heavy * .55), 1)); }
        else { body.GradientStops.Add(new GradientStop(At(heavy), 0)); body.GradientStops.Add(new GradientStop(At(heavy * .9), .55)); body.GradientStops.Add(new GradientStop(At(heavy * .42), 1)); }
        var drop = Part(Blot(radius, radius * squash, Any(.05, .2), middle, tail, entry), body,
            new InkPart("drop", middle, 0, (int)Any(130, 420), Any(.15, .45), Any(.8, .97), Twice: _brush.NextDouble() < .25));

        // A canvas, which lets the wet edge and threads run past the drop's own space as ink runs past a line.
        var grid = new Canvas { Width = width, Height = height, RenderTransformOrigin = new Point(.5, .5) };
        grid.Children.Add(wet);
        grid.Children.Add(drop);

        // Sometimes the paper's fibres draw the ink out in fine threads, away from where the brush came in.
        if (_brush.NextDouble() < .45)
            for (var thread = 1 + _brush.Next(3); thread > 0; thread--)
            {
                var way = entry + Math.PI + Any(-1.6, 1.6);
                var length = Any(3, 7) * size;
                var from = new Point(middle.X + Math.Cos(way) * radius * .8, middle.Y + Math.Sin(way) * radius * .8 * squash);
                var along = new Point(from.X + Math.Cos(way) * length / 2, from.Y + Math.Sin(way) * length / 2);
                grid.Children.Add(Part(Blot(length / 2, Any(.35, .8), .25, along, turn: way, points: 10), new SolidColorBrush(At(heavy * Any(.22, .4))),
                    new InkPart("thread", from, (int)Any(180, 600), (int)Any(600, 1500), 0, Any(.6, 1))));
            }
        // And now and then a speck flies off the brush.
        if (_brush.NextDouble() < .35)
            for (var speck = 1 + _brush.Next(2); speck > 0; speck--)
            {
                var way = entry + Math.PI + Any(-1.2, 1.2);
                var away = radius + Any(3, 7);
                var r = Any(.6, 1.5);
                var at = new Point(middle.X + Math.Cos(way) * away, middle.Y + Math.Sin(way) * away * .8);
                grid.Children.Add(Part(Blot(r, r * Any(.7, 1), .2, at), new SolidColorBrush(At(heavy * Any(.6, .9))),
                    new InkPart("speck", at, (int)Any(40, 220), 50, 1, 1)));
            }
        return grid;
    }

    /// <summary>How a typed character comes in, which differs from style to style as much as its shape does.</summary>
    private void Arrive(FrameworkElement dot)
    {
        var (width, height) = (dot.Width, dot.Height);
        var grow = new ScaleTransform(1, 1, width / 2, height / 2);
        dot.RenderTransform = grow;
        void Scale(double from, int ms, IEasingFunction ease, bool x = true, bool y = true)
        {
            var animation = new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
            if (x) grow.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            if (y) grow.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
        void Fade(int ms, double to = 1) => dot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, to, TimeSpan.FromMilliseconds(ms)));
        var outCubic = new CubicEase { EasingMode = EasingMode.EaseOut };
        switch (_settings.Style)
        {
            case LockStyle.Terminal:
                // There at once, as a terminal prints.
                break;
            case LockStyle.Stacked:
                // Rises from the line, like a bar on a meter.
                grow.CenterY = height;
                Scale(0, 170, outCubic, x: false);
                break;
            case LockStyle.Glass:
                // Condenses out of the glass.
                Scale(.55, 320, new SineEase { EasingMode = EasingMode.EaseOut });
                Fade(320);
                break;
            case LockStyle.Wordmark:
                // Stamped in from the left, like a letter being set.
                grow.CenterX = 0;
                Scale(0, 130, outCubic, y: false);
                break;
            case LockStyle.Analog:
                // Ticks over with a little spring, like a second hand.
                Scale(0, 260, new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 4 }, x: false);
                break;
            case LockStyle.Neon:
                // Flickers on like a tube.
                dot.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
                {
                    KeyFrames =
                    {
                        new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                        new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(40))),
                        new DiscreteDoubleKeyFrame(.15, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90))),
                        new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))),
                        new DiscreteDoubleKeyFrame(.45, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))),
                        new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(230)))
                    }
                });
                break;
            case LockStyle.Minimal:
                // Simply appears, softly.
                Fade(280);
                break;
            case LockStyle.Bento:
                // Drops into place with a bounce.
                Scale(0, 260, new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .9 });
                break;
            case LockStyle.Anime:
                // Slams in, as an effect in a manga panel.
                Scale(2.2, 160, outCubic);
                Fade(90);
                break;
            case LockStyle.Washi:
                // Each part of the drop comes onto the paper in its own time, as InkDrop chose: the drop opens out
                // (in two goes if the brush pressed twice), the wet edge creeps on unevenly and dries paler, fibres
                // draw out threads, and specks land.
                foreach (var part in ((System.Windows.Controls.Panel)dot).Children.OfType<FrameworkElement>())
                {
                    if (part.Tag is not InkPart how) continue;
                    var spread = new ScaleTransform(1, 1, how.From.X, how.From.Y);
                    part.RenderTransform = spread;
                    TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);
                    var after = Ms(how.After);
                    switch (how.Kind)
                    {
                        case "drop":
                        {
                            var open = new DoubleAnimationUsingKeyFrames { BeginTime = after };
                            open.KeyFrames.Add(new DiscreteDoubleKeyFrame(how.Start, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                            if (how.Twice)
                            {
                                open.KeyFrames.Add(new EasingDoubleKeyFrame(.7, KeyTime.FromTimeSpan(Ms(how.Over * .45)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
                                open.KeyFrames.Add(new LinearDoubleKeyFrame(.72, KeyTime.FromTimeSpan(Ms(how.Over * .45 + 110))));
                            }
                            open.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(Ms(how.Over + (how.Twice ? 110 : 0))), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
                            spread.BeginAnimation(ScaleTransform.ScaleXProperty, open);
                            spread.BeginAnimation(ScaleTransform.ScaleYProperty, open);
                            // Wet ink is darkest; it dries a little paler.
                            part.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
                            {
                                KeyFrames =
                                {
                                    new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                                    new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(Ms(60))),
                                    new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(Ms(how.Over + 200))),
                                    new EasingDoubleKeyFrame(how.Settle, KeyTime.FromTimeSpan(Ms(how.Over + 2600)), new SineEase())
                                }
                            });
                            break;
                        }
                        case "bleed":
                        {
                            var soak = new CubicEase { EasingMode = EasingMode.EaseOut };
                            spread.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(how.Start, 1, Ms(how.Over * how.StretchX)) { BeginTime = after, EasingFunction = soak });
                            spread.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(how.Start, 1, Ms(how.Over * how.StretchY)) { BeginTime = after, EasingFunction = soak });
                            part.Opacity = 0;
                            part.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
                            {
                                BeginTime = after,
                                KeyFrames =
                                {
                                    new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                                    new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(Ms(160))),
                                    new EasingDoubleKeyFrame(how.Settle, KeyTime.FromTimeSpan(Ms(how.Over + 900)), new SineEase())
                                }
                            });
                            break;
                        }
                        case "thread":
                            spread.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0, 1, Ms(how.Over)) { BeginTime = after, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                            spread.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, 1, Ms(how.Over)) { BeginTime = after, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                            part.Opacity = 0;
                            part.BeginAnimation(OpacityProperty, new DoubleAnimation(0, how.Settle, Ms(how.Over)) { BeginTime = after });
                            break;
                        default:
                            part.Opacity = 0;
                            part.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Ms(how.Over)) { BeginTime = after });
                            break;
                    }
                }
                break;
            default:
                Scale(0, 190, new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .55 });
                Fade(120);
                break;
        }
    }

    /// <summary>The drawn cursor breathes in and out rather than blinking hard.</summary>
    private void ShowCaret(bool show)
    {
        if (show == (_caret.Visibility == Visibility.Visible)) return;
        _caret.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) { Endless(_caret, OpacityProperty, null); return; }
        Endless(_caret, OpacityProperty, _live
            ? new DoubleAnimation(1, .15, TimeSpan.FromMilliseconds(560)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } }
            : null);
    }

    private void ShowPlaceholder()
    {
        if (_unlocking) return;
        var typed = _password.SecurePassword.Length > 0;
        var terminal = Kind == FieldKind.Prompt;
        // The cursor stays hidden until something is typed, so it never sits on top of the words.
        // The box's own cursor never shows; a drawn one follows the characters.
        _password.CaretBrush = Brushes.Transparent;
        ShowCaret(_active);
        _placeholder.Text = typed ? "" : _asks ? _recovering ? (terminal ? "recovery code" : "Recovery code") : (terminal ? "password" : "Enter password")
            : terminal ? (_secure ? "press any key to unlock_" : "press any key_") : _secure ? "Press any key to unlock" : "Press any key";
        _placeholder.Visibility = typed ? Visibility.Collapsed : Visibility.Visible;
    }

    private StackPanel StatusPills()
    {
        var pills = Row(_weatherPill, _batteryPill);
        pills.HorizontalAlignment = HorizontalAlignment.Right; pills.VerticalAlignment = VerticalAlignment.Top; pills.Margin = new Thickness(0, 44, 52, 0);
        return pills;
    }

    private void Place(FrameworkElement element, HorizontalAlignment horizontal, VerticalAlignment vertical, Thickness margin, bool enters = true)
    {
        element.HorizontalAlignment = horizontal; element.VerticalAlignment = vertical; element.Margin = margin;
        _scene.Children.Add(element);
        if (enters) _entrances.Add(element);
    }

    private void BuildHyprlock()
    {
        var clock = Column(HorizontalAlignment.Center, _date, _clock, _message);
        _clock.Margin = new Thickness(0, -14, 0, 0); _message.Margin = new Thickness(0, 6, 0, 0);
        var identity = Column(HorizontalAlignment.Center);
        if (_settings.ShowUser) { identity.Children.Add(Avatar(118)); identity.Children.Add(_greeting); _greeting.Margin = new Thickness(0, 16, 0, 22); }
        identity.Children.Add(FieldBlock(HorizontalAlignment.Center));
        switch (_settings.ClockPlace)
        {
            case LockClockPlace.Top:
                Place(clock, HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 90, 0, 0));
                Place(identity, HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 260, 0, 0));
                break;
            case LockClockPlace.BottomLeft:
                foreach (var text in new[] { _date, _clock, _message }) { text.HorizontalAlignment = HorizontalAlignment.Left; text.TextAlignment = TextAlignment.Left; }
                clock.HorizontalAlignment = HorizontalAlignment.Left;
                Place(clock, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(110, 0, 0, 100));
                Place(identity, HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 80));
                break;
            default:
                var all = Column(HorizontalAlignment.Center, clock, identity);
                identity.Margin = new Thickness(0, 46, 0, 0);
                Place(all, HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 40));
                break;
        }
        Place(StatusPills(), HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 44, 52, 0));
        Place(_musicCard, HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 52));
    }

    private void BuildStacked()
    {
        var size = Math.Clamp(_settings.ClockSize * 1.55, 100, 520);
        foreach (var part in new[] { _hours, _minutes })
        {
            Dress(part, _clockFont, size, FontWeights.Bold, part == _hours ? _clockFill ?? Text : Text);
            part.HorizontalAlignment = HorizontalAlignment.Left;
            part.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; part.LineHeight = size * .86;
            part.Effect = new DropShadowEffect { BlurRadius = 60, ShadowDepth = 0, Opacity = .4, Color = Colors.Black };
        }
        _minutes.Foreground = _ring;
        _minutes.Margin = new Thickness(0, -size * .04, 0, 0);
        // The minutes are in the turning colors, so their shadow is drawn from a picture.
        var shadow = (DropShadowEffect)_minutes.Effect;
        _minutes.Effect = null;
        _date.FontSize = 30; _greeting.FontSize = 26;
        foreach (var text in new[] { _date, _greeting, _message }) { text.HorizontalAlignment = HorizontalAlignment.Left; text.TextAlignment = TextAlignment.Left; }
        var line = new Rectangle { Width = 90, Height = 4, RadiusX = 2, RadiusY = 2, Fill = _ring, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 26, 0, 22) };
        var column = Column(HorizontalAlignment.Left, _hours, new GlowBox(_minutes, shadow), line, _date);
        _date.Margin = new Thickness(4, 0, 0, 0);
        if (_settings.ShowUser)
        {
            var avatar = Avatar(64);
            avatar.Margin = new Thickness(0, 0, 16, 0);
            _greeting.VerticalAlignment = VerticalAlignment.Center;
            var who = Row(avatar, _greeting);
            who.Margin = new Thickness(0, 26, 0, 0);
            column.Children.Add(who);
        }
        _message.Margin = new Thickness(4, 12, 0, 0);
        column.Children.Add(_message);
        var field = FieldBlock(HorizontalAlignment.Left);
        field.Margin = new Thickness(0, 30, 0, 0);
        column.Children.Add(field);
        Place(column, HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(130, 0, 0, 0));
        Place(StatusPills(), HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 44, 52, 0));
        Place(_musicCard, HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 52, 52));
    }

    private void BuildGlass()
    {
        _clock.FontWeight = FontWeights.Light; _clock.FontSize = Math.Clamp(_settings.ClockSize * .72, 60, 260);
        _clock.Margin = new Thickness(0, -6, 0, 0);
        var card = Column(HorizontalAlignment.Center);
        if (_settings.ShowUser) { card.Children.Add(Avatar(96)); card.Children.Add(_greeting); _greeting.Margin = new Thickness(0, 12, 0, 8); }
        card.Children.Add(_clock); card.Children.Add(_date);
        var info = Row(_weatherPill, _batteryPill);
        info.HorizontalAlignment = HorizontalAlignment.Center; info.Margin = new Thickness(-8, 22, 0, 0);
        card.Children.Add(info);
        _message.Margin = new Thickness(0, 18, 0, 0);
        card.Children.Add(_message);
        var field = FieldBlock(HorizontalAlignment.Center);
        field.Margin = new Thickness(0, 30, 0, 0);
        card.Children.Add(field);
        var glass = new GlowBorder
        {
            Child = card, Width = 560, CornerRadius = new CornerRadius(34), Padding = new Thickness(40, 42, 40, 30),
            Background = new LinearGradientBrush(Color.FromArgb(46, 255, 255, 255), Color.FromArgb(18, 255, 255, 255), 90),
            BorderBrush = new LinearGradientBrush(Color.FromArgb(90, 255, 255, 255), Color.FromArgb(20, 255, 255, 255), 90), BorderThickness = new Thickness(1.2),
            // Its shadow is drawn from a picture: the card holds things that move, which would have it worked out every frame.
            Glow = new DropShadowEffect { ShadowDepth = 18, BlurRadius = 70, Opacity = .35, Color = Colors.Black, Direction = 270 }
        };
        Place(glass, HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 30));
        Place(_musicCard, HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 46));
    }

    private void BuildTerminal()
    {
        // A darker screen, as a terminal would be.
        _back.Children.Add(new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), IsHitTestVisible = false });
        var machine = Environment.MachineName.ToLowerInvariant();
        var user = PersonName().ToLowerInvariant().Replace(' ', '-');
        TextBlock Line(string text, Brush color, double size = 22, FontWeight? weight = null)
        {
            var line = new TextBlock { Text = text, FontFamily = _clockFont, FontSize = size, Foreground = color, FontWeight = weight ?? FontWeights.Normal, HorizontalAlignment = HorizontalAlignment.Left };
            return line;
        }
        TextBlock Key(string name) { var key = Line(name.PadRight(10), Accent); key.Width = 150; return key; }
        foreach (var text in new[] { _clock, _date, _weather, _battery, _musicTitle, _message })
        {
            text.FontFamily = _clockFont; text.HorizontalAlignment = HorizontalAlignment.Left; text.TextAlignment = TextAlignment.Left;
        }
        _clock.FontWeight = FontWeights.Bold; _clock.FontSize = Math.Clamp(_settings.ClockSize * .9, 60, 300);
        _clock.Foreground = _ring; _clock.Margin = new Thickness(-4, 4, 0, 0);
        _date.FontSize = 22; _date.Typography.Capitals = FontCapitals.Normal; _date.Foreground = Soft(.6); _date.FontWeight = FontWeights.Normal;
        foreach (var text in new[] { _weather, _battery, _musicTitle }) { text.FontSize = 21; text.FontWeight = FontWeights.Normal; text.Foreground = Text; }
        _message.FontSize = 21; _message.Foreground = Soft(.85);

        var block = Column(HorizontalAlignment.Left,
            Line($"┌─[ {user}@{machine} ]─[ ~ ]", Accent, 22, FontWeights.SemiBold),
            Line("└─❯ date +%H:%M", Soft(.55)), _clock, _date);
        _date.Margin = new Thickness(0, -4, 0, 26);
        // The pills and the card are not used here; their text goes on lines of its own.
        foreach (var part in new FrameworkElement[] { _weather, _battery, _musicTitle }) Detach(part);
        _weatherPill = Row(Key("weather"), _weather);
        _batteryPill = Row(Key("battery"), _battery);
        _musicCard = Row(Key("playing"), _musicTitle);
        _musicCard.Visibility = Visibility.Collapsed;
        foreach (var row in new[] { _weatherPill, _batteryPill, _musicCard }) { row.Margin = new Thickness(0, 4, 0, 4); block.Children.Add(row); }
        if (_message.Text.Length > 0)
        {
            var echo = Row(Key("note"), _message);
            echo.Margin = new Thickness(0, 4, 0, 4);
            block.Children.Add(echo);
        }
        Place(block, HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(120, 110, 0, 0));

        var prompt = Column(HorizontalAlignment.Left, Line($"[{user}@{machine} ~]$ {(_asks ? "sudo unlock" : "unlock")}", Soft(.8)));
        var field = FieldBlock(HorizontalAlignment.Left);
        field.Margin = new Thickness(0, 12, 0, 0);
        _verdict.HorizontalAlignment = HorizontalAlignment.Left; _verdict.TextAlignment = TextAlignment.Left;
        prompt.Children.Add(field);
        Place(prompt, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(120, 0, 0, 110));
        if (_live)
        {
            // The cursor blinks.
            var blink = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(1.1) };
            blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(.55, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(.15, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(.55))));
            Endless(_placeholder, OpacityProperty, blink);
        }
    }

    /// <summary>
    /// The name in big block letters in the accent, a slim box with a lock beneath it, and little else. The letters are
    /// Belie's own, drawn square by square, and sweep in from the left as the screen opens.
    /// </summary>
    private void BuildWordmark()
    {
        var word = PixelWord("BELIE", 26);
        var lockGlyph = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 22, Foreground = Text, Opacity = .85, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        var field = FieldBlock(HorizontalAlignment.Center);
        var box = Row(lockGlyph, field);
        box.HorizontalAlignment = HorizontalAlignment.Center; box.Margin = new Thickness(-38, 56, 0, 0);
        field.VerticalAlignment = VerticalAlignment.Top; lockGlyph.VerticalAlignment = VerticalAlignment.Top; lockGlyph.Margin = new Thickness(0, 10, 16, 0);
        _message.Margin = new Thickness(0, 4, 0, 0);
        Place(Column(HorizontalAlignment.Center, word, box, _message), HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 40));

        // The time and date sit quietly at the bottom.
        _clock.FontSize = 26; _clock.FontWeight = FontWeights.SemiBold; _clock.Effect = null; _clock.Foreground = Text;
        _date.FontSize = 20; _date.FontWeight = FontWeights.Normal; _date.Foreground = Soft(.65); _date.Typography.Capitals = FontCapitals.Normal; _date.Margin = new Thickness(14, 4, 0, 0);
        var when = Row(_clock, _date);
        when.HorizontalAlignment = HorizontalAlignment.Center;
        if (_settings.ShowUser) { _greeting.FontSize = 20; _greeting.Foreground = Soft(.65); _greeting.Margin = new Thickness(0, 0, 0, 10); }
        var bottom = _settings.ShowUser ? Column(HorizontalAlignment.Center, _greeting, when) : Column(HorizontalAlignment.Center, when);
        Place(bottom, HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 64));
        foreach (var pill in new[] { _weatherPill, _batteryPill }.OfType<Border>()) pill.CornerRadius = new CornerRadius(4);
        Place(StatusPills(), HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 44, 52, 0));
        if (_musicCard is Border card) card.CornerRadius = new CornerRadius(4);
        Place(_musicCard, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(52, 0, 0, 52));
    }

    /// <summary>Belie's block letters, five squares wide and seven high. Only the letters it writes are drawn.</summary>
    private static readonly Dictionary<char, string[]> Letters = new()
    {
        ['B'] = new[] { "####.", "#...#", "#...#", "####.", "#...#", "#...#", "####." },
        ['E'] = new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#####" },
        ['L'] = new[] { "#....", "#....", "#....", "#....", "#....", "#....", "#####" },
        ['I'] = new[] { "###", ".#.", ".#.", ".#.", ".#.", ".#.", "###" }
    };

    /// <summary>
    /// A word in block letters in the accent, over a darker copy set down and to the right so the letters stand off the
    /// screen, with a glow around them.
    /// </summary>
    private FrameworkElement PixelWord(string text, double cell)
    {
        // Each layer is one shape made of all its squares, so no seams show where squares meet.
        var squares = new GeometryGroup { FillRule = FillRule.Nonzero };
        var left = 0;
        foreach (var letter in text)
        {
            var rows = Letters[letter];
            for (var y = 0; y < rows.Length; y++)
                for (var x = 0; x < rows[y].Length; x++)
                    if (rows[y][x] == '#') squares.Children.Add(new RectangleGeometry(new Rect((left + x) * cell, y * cell, cell, cell)));
            left += rows[0].Length + 1;
        }
        squares.Freeze();
        var width = (left - 1) * cell;
        // Lighter at the top, the accent at the bottom, over a darker copy set down and to the right.
        var face = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        face.GradientStops.Add(new GradientStop(WallpaperColors.Mix(_accent, Colors.White, .25), 0));
        face.GradientStops.Add(new GradientStop(_accent, 1));
        var depth = cell * .22;
        var grid = new Grid { Width = width + depth, Height = 7 * cell + depth, HorizontalAlignment = HorizontalAlignment.Center };
        grid.Children.Add(new System.Windows.Shapes.Path { Data = squares, Fill = new SolidColorBrush(WallpaperColors.Mix(_accent, Colors.Black, .62)), RenderTransform = new TranslateTransform(depth, depth) });
        grid.Children.Add(new System.Windows.Shapes.Path { Data = squares, Fill = face });
        var glow = new DropShadowEffect { BlurRadius = 46, ShadowDepth = 0, Opacity = .6, Color = _accent };
        // The glow breathes all the time, so it is drawn from a picture rather than worked out again every frame.
        var glowing = new GlowBox(grid, glow);
        if (_live)
        {
            // The word wipes in from the left behind a soft edge, then its glow breathes slowly.
            var edge = new GradientStop(Colors.Black, 0);
            var fade = new GradientStop(Colors.Transparent, .001);
            var mask = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
            mask.GradientStops.Add(edge); mask.GradientStops.Add(fade);
            grid.OpacityMask = mask;
            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            var sweep = TimeSpan.FromMilliseconds(900);
            var begin = TimeSpan.FromMilliseconds(320);
            edge.BeginAnimation(GradientStop.OffsetProperty, new DoubleAnimation(-.15, 1, sweep) { BeginTime = begin, EasingFunction = ease });
            var reveal = new DoubleAnimation(0, 1.15, sweep) { BeginTime = begin, EasingFunction = ease };
            // The picture of the glow is made again once the whole word shows.
            reveal.Completed += (_, _) => { grid.OpacityMask = null; glowing.Remake(); };
            fade.BeginAnimation(GradientStop.OffsetProperty, reveal);
            Endless(glow, DropShadowEffect.OpacityProperty, new DoubleAnimation(.35, .75, TimeSpan.FromSeconds(3.2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase(), BeginTime = TimeSpan.FromSeconds(1.4) });
        }
        return glowing;
    }
    private RotateTransform? _hourHand, _minuteHand, _secondHand;
    private GlowBox? _faceGlow;

    /// <summary>A clock face with hands, the digits small beneath it.</summary>
    private void BuildAnalog()
    {
        const double size = 420, middle = size / 2;
        var face = new Canvas { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center };
        face.Children.Add(new Ellipse { Width = size, Height = size, Fill = new RadialGradientBrush(Color.FromArgb(120, 18, 19, 26), Color.FromArgb(70, 8, 9, 12)), Stroke = _ring, StrokeThickness = 3.5 });
        for (var tick = 0; tick < 60; tick++)
        {
            var hour = tick % 5 == 0;
            var mark = new Rectangle
            {
                Width = hour ? 6 : 2, Height = hour ? 26 : 11, RadiusX = 2, RadiusY = 2, Fill = hour ? Text : Soft(.45),
                RenderTransform = new RotateTransform(tick * 6, hour ? 3 : 1, middle - 14)
            };
            Canvas.SetLeft(mark, middle - (hour ? 3 : 1)); Canvas.SetTop(mark, 14);
            face.Children.Add(mark);
        }
        Rectangle Hand(double length, double width, Brush color, out RotateTransform turn)
        {
            turn = new RotateTransform(0, width / 2, length);
            var hand = new Rectangle { Width = width, Height = length + 18, RadiusX = width / 2, RadiusY = width / 2, Fill = color };
            // The ring around the face turns, which would have a real shadow worked out again every frame: the hand's
            // shadow is a picture, and turns with it.
            var shadowed = new GlowBox(hand, new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = .5, Color = Colors.Black }) { RenderTransform = turn };
            Canvas.SetLeft(shadowed, middle - width / 2); Canvas.SetTop(shadowed, middle - length);
            face.Children.Add(shadowed);
            return hand;
        }
        Hand(112, 10, Text, out var hours); _hourHand = hours;
        Hand(160, 6, Text, out var minutes); _minuteHand = minutes;
        Hand(174, 2.5, Accent, out var seconds); _secondHand = seconds;
        var pin = new Ellipse { Width = 18, Height = 18, Fill = Accent, Stroke = Text, StrokeThickness = 2 };
        Canvas.SetLeft(pin, middle - 9); Canvas.SetTop(pin, middle - 9);
        face.Children.Add(pin);
        // The ring turns and the hands move, so the face's glow is drawn from a picture, made again each minute.
        _faceGlow = new GlowBox(face, new DropShadowEffect { BlurRadius = 50, ShadowDepth = 0, Opacity = .35, Color = _accent });

        _clock.FontSize = 34; _clock.FontWeight = FontWeights.Normal; _clock.Foreground = Soft(.75); _clock.Effect = null;
        _clock.Margin = new Thickness(0, 2, 0, 0); _date.Margin = new Thickness(0, 24, 0, 0);
        var column = Column(HorizontalAlignment.Center, _faceGlow, _date, _clock);
        if (_settings.ShowUser)
        {
            var avatar = Avatar(56);
            avatar.Margin = new Thickness(0, 0, 14, 0);
            _greeting.VerticalAlignment = VerticalAlignment.Center;
            var who = Row(avatar, _greeting);
            who.HorizontalAlignment = HorizontalAlignment.Center; who.Margin = new Thickness(0, 26, 0, 16);
            column.Children.Add(who);
        }
        else _clock.Margin = new Thickness(0, 2, 0, 24);
        column.Children.Add(FieldBlock(HorizontalAlignment.Center));
        _message.Margin = new Thickness(0, 4, 0, 0);
        column.Children.Add(_message);
        Place(column, HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 20));
        Place(StatusPills(), HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 44, 52, 0));
        Place(_musicCard, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(52, 0, 0, 52));
    }

    /// <summary>A glowing clock over a sun and a horizon grid running into the distance.</summary>
    private void BuildNeon()
    {
        var second = Turn(_accent, 150);
        var night = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        night.GradientStops.Add(new GradientStop(Color.FromArgb(120, 8, 2, 24), 0));
        night.GradientStops.Add(new GradientStop(Color.FromArgb(200, 14, 2, 30), 1));
        _back.Children.Add(new Rectangle { Fill = night, IsHitTestVisible = false });

        // The sun sits on the horizon, cut by dark bands, and the grid runs from the horizon to the viewer.
        const double width = 1920, depth = 470;
        var land = new Canvas { Width = width, Height = depth + 240, ClipToBounds = true };
        var sunFill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        sunFill.GradientStops.Add(new GradientStop(Turn(_accent, 40), 0));
        sunFill.GradientStops.Add(new GradientStop(second, 1));
        // The sun and its dark bands are cut to the sun's own round edge, above the horizon.
        var sun = new Canvas { Width = 420, Height = 240, Opacity = .92 };
        sun.Clip = new CombinedGeometry(GeometryCombineMode.Intersect, new EllipseGeometry(new Point(210, 210), 210, 210), new RectangleGeometry(new Rect(0, 0, 420, 240)));
        sun.Children.Add(new Rectangle { Width = 420, Height = 240, Fill = sunFill });
        for (var band = 0; band < 6; band++)
        {
            var bar = new Rectangle { Width = 420, Height = 4 + band * 3, Fill = new SolidColorBrush(Color.FromArgb(255, 14, 2, 30)) };
            Canvas.SetTop(bar, 120 + band * 21);
            sun.Children.Add(bar);
        }
        // The grid breathing below it would have a real glow worked out every frame: the sun glows from a picture.
        var sunGlow = new GlowBox(sun, new DropShadowEffect { BlurRadius = 80, ShadowDepth = 0, Color = second, Opacity = .9 });
        Canvas.SetLeft(sunGlow, width / 2 - 210); Canvas.SetTop(sunGlow, 0);
        land.Children.Add(sunGlow);
        var grid = new Canvas { Width = width, Height = depth };
        Canvas.SetTop(grid, 240);
        var line = new SolidColorBrush(Color.FromArgb(230, _accent.R, _accent.G, _accent.B));
        grid.Children.Add(new Rectangle { Width = width, Height = depth, Fill = new SolidColorBrush(Color.FromArgb(230, 10, 2, 24)) });
        for (var i = -16; i <= 16; i++)
            grid.Children.Add(new Line { X1 = width / 2 + i * 38, Y1 = 0, X2 = width / 2 + i * 420, Y2 = depth, Stroke = line, StrokeThickness = 1.6 });
        for (var k = 0; k <= 12; k++)
        {
            var y = depth * Math.Pow(k / 12d, 2.1);
            grid.Children.Add(new Line { X1 = 0, Y1 = y, X2 = width, Y2 = y, Stroke = line, StrokeThickness = k == 0 ? 3 : 1.6 });
        }
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        fade.GradientStops.Add(new GradientStop(Color.FromArgb(120, 0, 0, 0), 0));
        fade.GradientStops.Add(new GradientStop(Color.FromArgb(255, 0, 0, 0), .5));
        grid.OpacityMask = fade;
        grid.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Color = _accent, Opacity = .9 };
        // The grid breathes all the time and covers the whole width, so its glow is drawn from a picture.
        var glowing = new GlowBox(grid, (DropShadowEffect)grid.Effect);
        grid.Effect = null;
        land.Children.Add(glowing);
        if (_live)
            Endless(glowing, OpacityProperty, new DoubleAnimation(.75, 1, TimeSpan.FromSeconds(2.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
        var horizon = new Viewbox { Child = land, Stretch = Stretch.Fill, Height = DesignHeight * .46, IsHitTestVisible = false };
        Place(horizon, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(0), enters: false);

        _clock.FontWeight = FontWeights.Bold; _clock.FontSize = Math.Clamp(_settings.ClockSize * .95, 70, 300);
        _clock.Foreground = new SolidColorBrush(Color.FromRgb(255, 246, 252));
        _clock.Effect = new DropShadowEffect { BlurRadius = 46, ShadowDepth = 0, Opacity = 1, Color = _accent };
        _date.Foreground = new SolidColorBrush(second); _date.FontSize = 24; _date.Typography.Capitals = FontCapitals.Normal;
        _date.Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 0, Opacity = .9, Color = second };
        _greeting.Margin = new Thickness(0, 0, 0, 14);
        _message.Margin = new Thickness(0, 4, 0, 0);
        var column = Column(HorizontalAlignment.Center, _date, _clock, _message);
        _clock.Margin = new Thickness(0, -10, 0, 0);
        var identity = Column(HorizontalAlignment.Center);
        if (_settings.ShowUser) identity.Children.Add(_greeting);
        identity.Children.Add(FieldBlock(HorizontalAlignment.Center));
        identity.Margin = new Thickness(0, 34, 0, 0);
        column.Children.Add(identity);
        identity.Margin = new Thickness(0, 22, 0, 0);
        Place(column, HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 70, 0, 0));
        foreach (var pill in new[] { _weatherPill, _batteryPill }.OfType<Border>()) { pill.CornerRadius = new CornerRadius(6); pill.BorderBrush = line; }
        Place(StatusPills(), HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 44, 52, 0));
        Place(_musicCard, HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(52, 44, 0, 0));
    }

    /// <summary>A thin clock in the lower left, a line of status on the right and an underline to type on.</summary>
    // ---------------------------------------------------------------- bento

    /// <summary>
    /// Rounded tiles in a grid with even gaps, the way tiling desktops lay out windows: the clock large, a calendar for
    /// the month, the weather, the battery, what is playing, you, and the password across two tiles.
    /// </summary>
    private void BuildBento()
    {
        const double column = 226, row = 176, gap = 16;
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 4; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(column) });
        for (var i = 0; i < 3; i++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(row) });
        var tiles = new List<Border>();
        Border Tile(UIElement child, int top, int left, int rows = 1, int columns = 1)
        {
            var tile = new Border
            {
                Child = child, CornerRadius = new CornerRadius(24), Padding = new Thickness(22, 18, 22, 18), Margin = new Thickness(gap / 2), ClipToBounds = true,
                Background = new SolidColorBrush(Color.FromArgb(140, 14, 15, 20)), BorderThickness = new Thickness(1.5),
                BorderBrush = new LinearGradientBrush(Color.FromArgb(170, _accent.R, _accent.G, _accent.B), Color.FromArgb(36, 255, 255, 255), 45)
            };
            Grid.SetRow(tile, top); Grid.SetColumn(tile, left); Grid.SetRowSpan(tile, rows); Grid.SetColumnSpan(tile, columns);
            grid.Children.Add(tile);
            tiles.Add(tile);
            return tile;
        }
        TextBlock Label(string text) => new()
        {
            Text = text.ToUpper(CultureInfo.CurrentCulture), FontFamily = _textFont, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Accent,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8)
        };
        foreach (var part in new FrameworkElement[] { _weather, _battery, _batteryGlyph, _musicTitle, _musicArtist, _art }) Detach(part);
        // The pills and card are no longer shown; the tiles show the same text, and something in its place when empty.
        _weatherPill = new Border(); _batteryPill = new Border(); _musicCard = new Border();

        // The clock, large, with the date and the message.
        _clock.FontWeight = FontWeights.SemiBold; _clock.FontSize = 150; _clock.HorizontalAlignment = HorizontalAlignment.Left;
        _clock.Margin = new Thickness(-4, -18, 0, -6);
        foreach (var text in new[] { _date, _message }) { text.HorizontalAlignment = HorizontalAlignment.Left; text.TextAlignment = TextAlignment.Left; }
        _message.MaxWidth = 380; _message.Margin = new Thickness(0, 10, 0, 0);
        var clock = Column(HorizontalAlignment.Left, new Viewbox { Child = _clock, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 390 }, _date, _message);
        clock.VerticalAlignment = VerticalAlignment.Center;
        Tile(clock, 0, 0, 2, 2);

        // The month, with today marked.
        var calendarTile = Tile(Calendar(DateTime.Today), 0, 2, 2);
        var calendarDay = DateTime.Today;

        // Weather, or a dash when there is none.
        Dress(_weather, _textFont, 24, FontWeights.SemiBold, Text);
        _weather.HorizontalAlignment = HorizontalAlignment.Left; _weather.TextWrapping = TextWrapping.Wrap;
        var noWeather = new TextBlock { Text = "—", FontFamily = _textFont, FontSize = 30, Foreground = Soft(.5) };
        Tile(Column(HorizontalAlignment.Left, Label("Weather"), _weather, noWeather), 0, 3);

        // The battery, with a bar that fills in the accent.
        Dress(_battery, _textFont, 30, FontWeights.SemiBold, Text);
        _batteryGlyph.FontSize = 26; _batteryGlyph.Margin = new Thickness(0, 0, 10, 0);
        var fill = new Rectangle { Fill = _ring, RadiusX = 4, RadiusY = 4, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = Soft(.14), Margin = new Thickness(0, 14, 0, 0), Child = fill };
        var plugged = new TextBlock { Text = "Plugged in", FontFamily = _textFont, FontSize = 20, Foreground = Soft(.7), HorizontalAlignment = HorizontalAlignment.Left };
        var level = Row(_batteryGlyph, _battery);
        Tile(Column(HorizontalAlignment.Stretch, Label("Battery"), level, track, plugged), 1, 3);

        // You.
        var you = Column(HorizontalAlignment.Center);
        if (_settings.ShowUser) { you.Children.Add(Avatar(76)); _greeting.Margin = new Thickness(0, 8, 0, 0); }
        else you.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 46, Foreground = Accent, HorizontalAlignment = HorizontalAlignment.Center });
        _greeting.FontSize = 17; _greeting.TextTrimming = TextTrimming.CharacterEllipsis; _greeting.MaxWidth = 180;
        you.Children.Add(_greeting);
        you.VerticalAlignment = VerticalAlignment.Center;
        Tile(you, 2, 0);

        // The password, across two tiles.
        _field.Width = 360; _field.Height = 54; _field.CornerRadius = new CornerRadius(27);
        _verdict.Margin = new Thickness(0, 8, 0, 0); _verdict.FontSize = 15;
        var field = FieldBlock(HorizontalAlignment.Center);
        field.VerticalAlignment = VerticalAlignment.Center;
        Tile(field, 2, 1, 1, 2);

        // What is playing.
        var art = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(60, _accent.R, _accent.G, _accent.B)), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) };
        art.Clip = new RectangleGeometry(new Rect(0, 0, 52, 52), 12, 12);
        var artGrid = new Grid();
        artGrid.Children.Add(new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 22, Foreground = Accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        artGrid.Children.Add(_art);
        art.Child = artGrid;
        _musicTitle.FontSize = 17; _musicArtist.FontSize = 14;
        foreach (var text in new[] { _musicTitle, _musicArtist }) { text.MaxWidth = 180; text.HorizontalAlignment = HorizontalAlignment.Left; }
        Tile(Column(HorizontalAlignment.Left, MusicControls(art), _musicTitle, _musicArtist), 2, 3);

        _infoShown = () =>
        {
            var hasWeather = _weatherPill.Visibility == Visibility.Visible;
            _weather.Visibility = hasWeather ? Visibility.Visible : Visibility.Collapsed;
            noWeather.Visibility = hasWeather ? Visibility.Collapsed : Visibility.Visible;
            var battery = _settings.ShowBattery ? Battery() : null;
            level.Visibility = track.Visibility = battery != null ? Visibility.Visible : Visibility.Collapsed;
            plugged.Visibility = battery != null ? Visibility.Collapsed : Visibility.Visible;
            if (battery is { } charge) fill.Width = Math.Max(8, (column - gap - 44) * charge.Percent / 100d);
            if (_musicCard.Visibility != Visibility.Visible) { _musicTitle.Text = "Nothing playing"; _musicArtist.Text = ""; _art.Source = null; }
            if (calendarDay != DateTime.Today) { calendarDay = DateTime.Today; calendarTile.Child = Calendar(calendarDay); }
        };
        Place(grid, HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 10));
        if (!_live) return;
        // The tiles come in one after another.
        for (var i = 0; i < tiles.Count; i++)
        {
            var rise = new TranslateTransform(0, 26);
            tiles[i].RenderTransform = rise;
            tiles[i].Opacity = 0;
            var begin = TimeSpan.FromMilliseconds(250 + i * 60);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(26, 0, TimeSpan.FromMilliseconds(560)) { BeginTime = begin, EasingFunction = ease });
            tiles[i].BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(420)) { BeginTime = begin });
        }
    }

    /// <summary>The month as a small calendar, its weeks starting where the person's culture starts them, today in the accent.</summary>
    private FrameworkElement Calendar(DateTime today)
    {
        var culture = CultureInfo.CurrentCulture;
        var first = culture.DateTimeFormat.FirstDayOfWeek;
        var days = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = new Thickness(-4, 2, -4, 0) };
        TextBlock Cell(string text, Brush color, FontWeight weight) => new() { Text = text, FontFamily = _textFont, FontSize = 14, FontWeight = weight, Foreground = color, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < 7; i++)
        {
            var name = culture.DateTimeFormat.GetShortestDayName((DayOfWeek)(((int)first + i) % 7));
            days.Children.Add(Cell(name[..Math.Min(2, name.Length)], Soft(.5), FontWeights.SemiBold));
        }
        var start = new DateTime(today.Year, today.Month, 1);
        var blank = ((int)start.DayOfWeek - (int)first + 7) % 7;
        for (var i = 0; i < blank; i++) days.Children.Add(new Border());
        for (var day = 1; day <= DateTime.DaysInMonth(today.Year, today.Month); day++)
        {
            var text = Cell(day.ToString(culture), day == today.Day ? new SolidColorBrush(Color.FromRgb(16, 17, 22)) : Soft(.88), day == today.Day ? FontWeights.Bold : FontWeights.Normal);
            if (day != today.Day) { days.Children.Add(new Border { Height = 30, Child = text }); continue; }
            days.Children.Add(new Border
            {
                Height = 30, Width = 30, CornerRadius = new CornerRadius(15), Background = Accent, Child = text,
                Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 16, Color = _accent, Opacity = .7 }
            });
        }
        var month = new TextBlock { Text = today.ToString("MMMM", culture).ToUpper(culture), FontFamily = _textFont, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Accent, Margin = new Thickness(0, 0, 0, 6) };
        return Column(HorizontalAlignment.Stretch, month, days);
    }

    // ---------------------------------------------------------------- anime

    private readonly List<TextBlock> _clockEchoes = new();
    private TextBlock? _jpDate, _jpDay;

    /// <summary>
    /// The wallpaper left sharp, as the art is the point. A slanted clock in heavy letters with offset copies behind it,
    /// like a manga title; the date written down the side in Japanese; a screentone in one corner; petals drifting down;
    /// and the password field as a speech bubble.
    /// </summary>
    private void BuildAnime()
    {
        // A shade from the left keeps the writing readable over any picture.
        var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(185, 6, 6, 12), 0));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(70, 6, 6, 12), .42));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 6, 6, 12), .7));
        _back.Children.Add(new Rectangle { Fill = shade, IsHitTestVisible = false });
        // Screentone dots in the accent, fading out from the bottom left corner.
        var tone = new DrawingBrush(new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 11, 11))),
                new GeometryDrawing(new SolidColorBrush(_accent), null, new EllipseGeometry(new Point(5.5, 5.5), 2.3, 2.3))
            }
        }) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 11, 11), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        var fade = new RadialGradientBrush { Center = new Point(0, 1), GradientOrigin = new Point(0, 1), RadiusX = .75, RadiusY = 1.1 };
        fade.GradientStops.Add(new GradientStop(Colors.Black, 0));
        fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        // Kept as a picture: it never changes, and the petals falling over it would have it drawn again dot by dot.
        _back.Children.Add(new Rectangle { Fill = tone, OpacityMask = fade, Opacity = .32, IsHitTestVisible = false, CacheMode = new BitmapCache() });
        _back.Children.Add(Petals());

        // The clock: heavy, slanted, with a dark copy and an accent copy set behind it.
        var size = Math.Clamp(_settings.ClockSize * 1.3, 140, 340);
        TextBlock Layer(Brush color, double offset) => new()
        {
            FontFamily = _clockFont, FontSize = size, FontWeight = FontWeights.Black, FontStyle = FontStyles.Italic, Foreground = color,
            RenderTransform = new TranslateTransform(offset, offset), HorizontalAlignment = HorizontalAlignment.Left
        };
        var far = Layer(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 16);
        var near = Layer(new SolidColorBrush(WallpaperColors.Mix(_accent, Colors.Black, .18)), 8);
        _clockEchoes.Add(far); _clockEchoes.Add(near);
        _clock.FontWeight = FontWeights.Black; _clock.FontStyle = FontStyles.Italic; _clock.FontSize = size;
        var face = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        face.GradientStops.Add(new GradientStop(TextColor, .2));
        face.GradientStops.Add(new GradientStop(WallpaperColors.Mix(TextColor, _accent, .7), 1));
        _clock.Foreground = face;
        _clock.Effect = null; _clock.HorizontalAlignment = HorizontalAlignment.Left;
        var title = new Grid { RenderTransform = new RotateTransform(-5), RenderTransformOrigin = new Point(0, 1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
        title.Children.Add(far); title.Children.Add(near); title.Children.Add(_clock);

        var japanese = new FontFamily(First("Yu Gothic UI", "Meiryo UI", "Yu Gothic", "Meiryo", "MS Gothic") + ", Segoe UI");
        _date.HorizontalAlignment = HorizontalAlignment.Left; _date.Margin = new Thickness(8, 4, 0, 0);
        _greeting.Text = "おかえり、" + PersonName();
        _greeting.FontFamily = japanese; _greeting.FontWeight = FontWeights.Bold; _greeting.FontSize = 26; _greeting.VerticalAlignment = VerticalAlignment.Center;
        var who = Row();
        if (_settings.ShowUser) { var avatar = Avatar(70); avatar.Margin = new Thickness(0, 0, 16, 0); who.Children.Add(avatar); }
        who.Children.Add(_greeting);
        who.Margin = new Thickness(6, 40, 0, 0);
        _message.HorizontalAlignment = HorizontalAlignment.Left; _message.TextAlignment = TextAlignment.Left; _message.Margin = new Thickness(8, 10, 0, 0);

        // The field as a speech bubble, its tail pointing up at you.
        var block = FieldBlock(HorizontalAlignment.Left);
        block.Children.Remove(_field);
        var bubble = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        bubble.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 40,24 L 22,-20 L 86,22 Z"), Fill = _field.Background, Stroke = _ring, StrokeThickness = 3, StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        });
        bubble.Children.Add(_field);
        block.Children.Insert(0, bubble);
        block.Margin = new Thickness(4, 40, 0, 0);

        var left = Column(HorizontalAlignment.Left, title, _date, who, _message, block);
        Place(left, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(120, 0, 0, 96));

        // The date, written top to bottom down the right side.
        TextBlock Vertical(double fontSize, Brush color) => new()
        {
            FontFamily = japanese, FontSize = fontSize, FontWeight = FontWeights.Bold, Foreground = color, TextAlignment = TextAlignment.Center,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = fontSize * 1.12, VerticalAlignment = VerticalAlignment.Top
        };
        _jpDate = Vertical(60, new LinearGradientBrush(TextColor, WallpaperColors.Mix(TextColor, _accent, .65), 90));
        // Petals fall behind it all the time, so its glow is drawn from a picture.
        var jpGlow = new GlowBox(_jpDate, new DropShadowEffect { ShadowDepth = 0, BlurRadius = 24, Color = _accent, Opacity = .8 });
        _jpDay = Vertical(30, Accent);
        _jpDay.Margin = new Thickness(0, 8, 18, 0);
        var line = new Rectangle { Width = 3, Fill = _ring, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(18, 10, 0, 10) };
        var side = new Grid();
        side.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        side.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        side.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(jpGlow, 1); Grid.SetColumn(line, 2);
        side.Children.Add(_jpDay); side.Children.Add(jpGlow); side.Children.Add(line);
        Place(side, HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 90, 110, 0));

        Place(StatusPills(), HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 52, 52));
        Place(_musicCard, HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 52, 118));
    }

    /// <summary>Petals drifting down across the screen, turning as they fall. Still on the preview.</summary>
    private FrameworkElement Petals()
    {
        var canvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        double width = ActualWidth > 0 ? ActualWidth : 1920, height = ActualHeight > 0 ? ActualHeight : 1080;
        var random = new Random(11);
        var pink = Color.FromRgb(0xFF, 0xC4, 0xDA);
        var shape = Geometry.Parse("M 0,0 C 7,-9 18,-7 21,0 C 18,7 7,9 0,0 Z");
        for (var i = 0; i < 16; i++)
        {
            var scale = .7 + random.NextDouble() * .9;
            var color = WallpaperColors.Mix(pink, _accent, .35);
            var petal = new System.Windows.Shapes.Path
            {
                Data = shape, Fill = new LinearGradientBrush(Color.FromArgb(235, color.R, color.G, color.B), Color.FromArgb(150, 255, 255, 255), 0),
                Opacity = .55 + random.NextDouble() * .4
            };
            var turn = new RotateTransform(random.Next(360), 10, 0);
            var move = new TranslateTransform(random.NextDouble() * width, random.NextDouble() * height);
            var gust = new TranslateTransform();
            petal.RenderTransform = new TransformGroup { Children = { new ScaleTransform(scale, scale), turn, move, gust } };
            canvas.Children.Add(petal);
            if (!_live) continue;
            // Smaller petals are lighter, so the wind takes them further.
            _gusts.Add((gust, 1.6 - scale * .6 + random.NextDouble() * .4));
            var fall = TimeSpan.FromSeconds(10 + random.NextDouble() * 9);
            // Started part way through, so the screen opens with petals already falling.
            var already = -fall.TotalSeconds * random.NextDouble();
            Endless(move, TranslateTransform.YProperty, new DoubleAnimation(-40, height + 40, fall) { RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(already) });
            var x = random.NextDouble() * width;
            Endless(move, TranslateTransform.XProperty, new DoubleAnimation(x, x + 60 + random.NextDouble() * 120, TimeSpan.FromSeconds(3 + random.NextDouble() * 3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            Endless(turn, RotateTransform.AngleProperty, new DoubleAnimation(turn.Angle, turn.Angle + (random.Next(2) == 0 ? 360 : -360), TimeSpan.FromSeconds(5 + random.NextDouble() * 6)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        return canvas;
    }

    private readonly List<(TranslateTransform Push, double Light)> _gusts = new();

    /// <summary>How many petals the wind is moving now, for tests.</summary>
    internal int PetalsBlown => _gusts.Count(gust => gust.Push.HasAnimatedProperties);

    /// <summary>
    /// A breath of wind through the petals: each key pushes them one way, deleting the other way, and they drift back.
    /// A wrong password scatters them, the right one blows them off the screen.
    /// </summary>
    private void Gust(double direction, double strength = 1)
    {
        if (_gusts.Count == 0) return;
        var random = new Random();
        foreach (var (push, light) in _gusts)
        {
            var side = direction == 0 ? (random.Next(2) == 0 ? -1 : 1) : direction;
            var far = side * (28 + light * 64) * strength * (.7 + random.NextDouble() * .6);
            var up = -(10 + light * 26) * strength * random.NextDouble();
            DoubleAnimationUsingKeyFrames Wind(double to, double back) => new()
            {
                KeyFrames =
                {
                    new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)), new CubicEase { EasingMode = EasingMode.EaseOut }),
                    new EasingDoubleKeyFrame(back, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(strength > 3 ? 900 : 1900)), new SineEase { EasingMode = EasingMode.EaseInOut })
                }
            };
            // Blown off for good when the screen leaves; otherwise they settle back into their fall.
            var gone = strength > 3;
            push.BeginAnimation(TranslateTransform.XProperty, Wind(far, gone ? far * 4 : 0));
            push.BeginAnimation(TranslateTransform.YProperty, Wind(up, gone ? up * 3 : 0));
        }
    }

    /// <summary>The date in Japanese numerals, as 十二月十日.</summary>
    internal static string JapaneseDate(DateTime date) => Kanji(date.Month) + "月" + Kanji(date.Day) + "日";

    /// <summary>The day of the week in Japanese, as 木曜日.</summary>
    internal static string JapaneseWeekday(DateTime date) => "日月火水木金土"[(int)date.DayOfWeek] + "曜日";

    private static string Kanji(int number)
    {
        const string digits = "〇一二三四五六七八九";
        if (number < 10) return digits[number].ToString();
        var tens = number / 10;
        var ones = number % 10;
        return (tens > 1 ? digits[tens].ToString() : "") + "十" + (ones > 0 ? digits[ones].ToString() : "");
    }

    private void BuildMinimal()
    {
        _clock.FontWeight = FontWeights.Light; _clock.FontSize = Math.Clamp(_settings.ClockSize * .95, 60, 300);
        _clock.Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 0, Opacity = .45, Color = _accent };
        _date.FontWeight = FontWeights.Normal; _date.Foreground = Soft(.75); _date.FontSize = 24; _date.Typography.Capitals = FontCapitals.Normal;
        foreach (var text in new[] { _clock, _date, _message }) { text.HorizontalAlignment = HorizontalAlignment.Left; text.TextAlignment = TextAlignment.Left; }
        _clock.Margin = new Thickness(-6, 0, 0, -8); _message.Margin = new Thickness(0, 10, 0, 0);
        Place(Column(HorizontalAlignment.Left, _clock, _date, _message), HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(110, 0, 0, 96));

        // No glass, just words.
        foreach (var part in new[] { _weatherPill, _batteryPill, _musicCard }.OfType<Border>())
        {
            part.Background = Brushes.Transparent; part.BorderThickness = new Thickness(0); part.Padding = new Thickness(0); part.Margin = new Thickness(28, 0, 0, 0);
        }
        _weather.FontWeight = _battery.FontWeight = FontWeights.Normal;
        var status = Column(HorizontalAlignment.Right, Row(_weatherPill, _batteryPill), _musicCard);
        _musicCard.HorizontalAlignment = HorizontalAlignment.Right; _musicCard.Margin = new Thickness(0, 14, 0, 0);
        Place(status, HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 110, 100));

        var who = Column(HorizontalAlignment.Center);
        if (_settings.ShowUser) { _greeting.FontSize = 20; _greeting.Foreground = Soft(.7); _greeting.Margin = new Thickness(0, 0, 0, 8); who.Children.Add(_greeting); }
        who.Children.Add(FieldBlock(HorizontalAlignment.Center));
        Place(who, HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 0));
    }

    private TextBlock? _seal;

    /// <summary>
    /// The Mincho that comes with Belie for Washi: Noto Serif JP, cut down to the digits, plain Latin and the kanji of
    /// dates, in a light and a semibold weight. Windows' own Yu Mincho is an optional extra most computers lack.
    /// </summary>
    internal static FontFamily WashiFont(string weight) =>
        // From the files beside the app, which the screensaver and the settings preview both find, with no WPF app needed.
        new(new Uri(System.IO.Path.Combine(AppContext.BaseDirectory, "Fonts") + System.IO.Path.DirectorySeparatorChar), $"./#Belie Washi {weight}, Yu Gothic UI, Segoe UI");

    /// <summary>
    /// Minimal and Japanese, over the wallpaper itself: a thin Mincho clock low on the left inside one open brush circle
    /// in the wallpaper's color, the date written top to bottom down the right edge over a small seal, and little else.
    /// A soft shade from the left keeps the writing readable over any picture.
    /// </summary>
    private void BuildWashi()
    {
        var mincho = WashiFont("Light");
        // The words take the wallpaper's color too: the clock and the dates in it, the small words in a paler tint of it.
        var ink = HexColor.TryParse(_settings.TextColor, out _) ? (Func<double, double, Brush>)((_, alpha) => Soft(alpha)) : InkFor(_accent);
        var shade = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(150, 4, 4, 8), 0));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(60, 4, 4, 8), .45));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 4, 4, 8), .75));
        _back.Children.Add(new Rectangle { Fill = shade, IsHitTestVisible = false });
        var corner = new RadialGradientBrush { Center = new Point(1, 0), GradientOrigin = new Point(1, 0), RadiusX = .35, RadiusY = .6 };
        corner.GradientStops.Add(new GradientStop(Color.FromArgb(110, 4, 4, 8), 0));
        corner.GradientStops.Add(new GradientStop(Color.FromArgb(0, 4, 4, 8), 1));
        _back.Children.Add(new Rectangle { Fill = corner, IsHitTestVisible = false });

        // An ensō in the wallpaper's color: one stroke of the brush, heavy where it starts and thinning where it lifts.
        // It rises behind the clock like a sun, its foot level with the digits, so it never crosses the words.
        const double ensoRadius = 190;
        var enso = new System.Windows.Shapes.Path
        {
            Data = Enso(ensoRadius, 18, 3), Fill = Accent, Opacity = .9, IsHitTestVisible = false, Width = ensoRadius * 2, Height = ensoRadius * 2,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            // Its size does not count in the layout: it reaches up into the empty space above.
            Margin = new Thickness(-40, -ensoRadius * 2, -ensoRadius * 2, -6)
        };

        // The bundled face is light already; a chosen font is asked for its light weight.
        _clock.FontFamily = _clockFont; _clock.FontWeight = _settings.ClockFont.Trim().Length > 0 ? FontWeights.Light : FontWeights.Normal;
        _clock.FontSize = Math.Clamp(_settings.ClockSize * 1.3, 100, 320);
        _clock.Foreground = ink(.12, 1); _clock.Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 40, Opacity = .45, Color = Colors.Black };
        _date.FontWeight = FontWeights.Normal; _date.FontSize = 22; _date.Foreground = ink(0, .95); _date.Typography.Capitals = FontCapitals.Normal;
        _date.Margin = new Thickness(8, 0, 0, 0);
        var mark = new Rectangle { Width = 56, Height = 2, Fill = Accent, Margin = new Thickness(8, 4, 0, 16), HorizontalAlignment = HorizontalAlignment.Left };
        _message.Foreground = ink(.45, .85); _message.Margin = new Thickness(8, 6, 0, 0);
        foreach (var text in new[] { _clock, _date, _message }) { text.HorizontalAlignment = HorizontalAlignment.Left; text.TextAlignment = TextAlignment.Left; }
        var time = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        time.Children.Add(enso); time.Children.Add(_clock);
        // One column on one edge: the time, the date and the note, then who it is for over the line to type on.
        var left = Column(HorizontalAlignment.Left, time, mark, _date, _message);
        var block = FieldBlock(HorizontalAlignment.Left);
        block.Margin = new Thickness(2, 0, 0, 0);
        if (_settings.ShowUser)
        {
            _greeting.FontSize = 17; _greeting.Foreground = ink(.4, .7); _greeting.HorizontalAlignment = HorizontalAlignment.Left;
            _greeting.Margin = new Thickness(6, 0, 0, 0);
            block.Children.Insert(0, _greeting);
        }
        block.Margin = new Thickness(2, 52, 0, 0);
        _verdict.TextAlignment = TextAlignment.Left; _verdict.Margin = new Thickness(6, 10, 0, 0); _verdict.MinHeight = 0;
        // The way back in and Windows sign-in side by side under the line, starting where it starts.
        var links = block.Children.OfType<System.Windows.Controls.Button>().ToList();
        if (links.Count > 0)
        {
            var row = Row();
            row.Margin = new Thickness(6, 4, 0, 0);
            foreach (var link in links)
            {
                block.Children.Remove(link);
                link.Padding = new Thickness(0, 4, 0, 4); link.Margin = new Thickness(0, 0, 26, 0); link.FontSize = 14;
                row.Children.Add(link);
            }
            block.Children.Add(row);
        }
        left.Children.Add(block);
        Place(left, HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(150, 0, 0, 96));

        // The day written down the right edge, as on a hanging scroll, with the weekday's seal under it.
        TextBlock Vertical(double size, Brush color) => new()
        {
            FontFamily = mincho, FontSize = size, Foreground = color, TextAlignment = TextAlignment.Center,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = size * 1.2, HorizontalAlignment = HorizontalAlignment.Center
        };
        _jpDate = Vertical(34, ink(.12, 1));
        _jpDay = Vertical(20, ink(.3, .7));
        _jpDay.Margin = new Thickness(0, 4, 18, 0);
        var words = Row(_jpDay, _jpDate);
        words.HorizontalAlignment = HorizontalAlignment.Center;
        // The seal's character in dark or light, whichever reads on the wallpaper's color.
        var light = (_accent.R * .299 + _accent.G * .587 + _accent.B * .114) / 255 > .62;
        _seal = new TextBlock { FontFamily = WashiFont("SemiBold"), FontSize = 26, Foreground = new SolidColorBrush(light ? Color.FromRgb(20, 18, 16) : Colors.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var seal = new Border
        {
            Child = _seal, Width = 46, Height = 46, CornerRadius = new CornerRadius(5), Background = Accent, Margin = new Thickness(22, 26, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, LayoutTransform = new RotateTransform(-4)
        };
        Place(Column(HorizontalAlignment.Center, words, seal), HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 96, 112, 0));

        // No glass: the weather, the battery and the music are small words at the top.
        foreach (var part in new[] { _weatherPill, _batteryPill, _musicCard }.OfType<Border>())
        {
            part.Background = Brushes.Transparent; part.BorderThickness = new Thickness(0); part.Padding = new Thickness(0); part.Margin = new Thickness(0, 0, 26, 0);
        }
        _weather.FontWeight = _battery.FontWeight = _musicTitle.FontWeight = FontWeights.Normal;
        _weather.FontSize = _battery.FontSize = _musicTitle.FontSize = 17;
        _weather.Foreground = _battery.Foreground = _musicTitle.Foreground = ink(.45, .8);
        var status = Column(HorizontalAlignment.Left, Row(_weatherPill, _batteryPill), _musicCard);
        _musicCard.HorizontalAlignment = HorizontalAlignment.Left; _musicCard.Margin = new Thickness(0, 14, 0, 0);
        Place(status, HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(156, 90, 0, 0));
    }

    /// <summary>
    /// Brushes in the wallpaper's color that read on the dark side of the screen: a dark accent is lifted toward white
    /// first, then each is paled by <c>toward white</c> and given its own opacity.
    /// </summary>
    internal static Func<double, double, Brush> InkFor(Color accent)
    {
        var lifted = WallpaperInk(accent, 0);
        return (towardWhite, alpha) =>
        {
            var color = WallpaperColors.Mix(lifted, Colors.White, towardWhite);
            var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * alpha), color.R, color.G, color.B));
            brush.Freeze();
            return brush;
        };
    }

    /// <summary>
    /// An open brush circle as one filled shape, <paramref name="heavy"/> wide where the brush comes down and thinning to
    /// <paramref name="light"/> where it lifts, with the slight wobble of a hand. It fits a square twice the radius.
    /// </summary>
    internal static Geometry Enso(double radius, double heavy, double light)
    {
        // Starts low on the left, goes round clockwise, and stops short of where it began.
        const double start = 200, sweep = 318;
        const int steps = 160;
        Point On(double r, double degrees) => new(radius + r * Math.Cos(degrees * Math.PI / 180), radius + r * Math.Sin(degrees * Math.PI / 180));
        var outer = new List<Point>(); var inner = new List<Point>();
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (double)steps;
            var angle = start + sweep * t;
            // Full width for the first part of the stroke, then drying out towards the end.
            var width = light + (heavy - light) * Math.Pow(1 - t, 1.6);
            var wobble = Math.Sin(t * Math.PI * 3) * radius * .012;
            outer.Add(On(radius + wobble, angle));
            inner.Add(On(radius + wobble - width, angle));
        }
        inner.Reverse();
        var figure = new PathFigure { StartPoint = outer[0], IsClosed = true, IsFilled = true };
        figure.Segments.Add(new PolyLineSegment(outer.Skip(1).Concat(inner), true));
        var geometry = new PathGeometry(new[] { figure });
        geometry.Freeze();
        return geometry;
    }

    private static void Detach(FrameworkElement element)
    {
        if (element.Parent is System.Windows.Controls.Panel panel) panel.Children.Remove(element);
        else if (element.Parent is Decorator decorator) decorator.Child = null;
    }

    // ---------------------------------------------------------------- motion

    /// <summary>The way in: the foreground rises and fades in, one part after another.</summary>
    private void Enter()
    {
        var delay = 250;
        foreach (var part in _entrances)
        {
            var move = new TranslateTransform(0, 34);
            part.RenderTransform = move;
            part.Opacity = 0;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var start = TimeSpan.FromMilliseconds(delay);
            part.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(650)) { BeginTime = start, EasingFunction = ease });
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(34, 0, TimeSpan.FromMilliseconds(750)) { BeginTime = start, EasingFunction = ease });
            delay += 110;
        }
    }

    // ---------------------------------------------------------------- what it shows

    private void Refresh()
    {
        var now = DateTime.Now;
        var hours = _settings.Clock24Hour ? "HH" : "h";
        var pattern = hours + ":mm" + (_settings.ClockSeconds ? ":ss" : "");
        _clock.Text = now.ToString(pattern, CultureInfo.CurrentCulture);
        _hours.Text = now.ToString(_settings.Clock24Hour ? "HH" : "hh", CultureInfo.CurrentCulture);
        _minutes.Text = now.ToString("mm", CultureInfo.CurrentCulture);
        try { _date.Text = now.ToString(_settings.DateFormat.Length > 0 ? _settings.DateFormat : "dddd, d MMMM", CultureInfo.CurrentCulture); }
        catch (FormatException) { _date.Text = now.ToString("dddd, d MMMM", CultureInfo.CurrentCulture); }
        if (_settings.Style == LockStyle.Neon) _date.Text = string.Join(" ", _date.Text.ToUpper(CultureInfo.CurrentCulture).ToCharArray());
        if (_hourHand != null)
        {
            _hourHand.Angle = (now.Hour % 12 + now.Minute / 60d) * 30;
            _minuteHand!.Angle = (now.Minute + now.Second / 60d) * 6;
            _secondHand!.Angle = now.Second * 6;
            if (now.Second == 0) _faceGlow?.Remake();
        }
        foreach (var echo in _clockEchoes) echo.Text = _clock.Text;
        if (_jpDate != null) _jpDate.Text = string.Join("\n", JapaneseDate(now).ToCharArray());
        if (_jpDay != null) _jpDay.Text = string.Join("\n", JapaneseWeekday(now).ToCharArray());
        if (_seal != null) _seal.Text = JapaneseWeekday(now)[..1];
        if (_ticks++ % 5 == 0) _ = InfoAsync();
    }

    /// <summary>Called after the weather, battery and music are read, for styles that show them in their own way.</summary>
    private Action? _infoShown;

    private async Task InfoAsync()
    {
        try { await ShowInfoAsync(); }
        finally { _infoShown?.Invoke(); }
    }

    private async Task ShowInfoAsync()
    {
        _weather.Text = _state.Weather;
        _weatherPill.Visibility = _settings.ShowWeather && _state.Weather.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var battery = _settings.ShowBattery ? Battery() : null;
        _batteryPill.Visibility = battery != null ? Visibility.Visible : Visibility.Collapsed;
        if (battery is { } level)
        {
            _battery.Text = _settings.Style == LockStyle.Terminal ? $"{level.Percent}%{(level.Charging ? " (charging)" : "")}" : level.Percent + "%";
            _batteryGlyph.Text = BatteryGlyph(level.Percent, level.Charging);
        }
        if (!_settings.ShowNowPlaying) { _musicCard.Visibility = Visibility.Collapsed; return; }
        if (!_live)
        {
            _musicTitle.Text = "Song title"; _musicArtist.Text = "Artist";
            _musicCard.Visibility = Visibility.Visible;
            return;
        }
        try
        {
            _music ??= new WindowsNowPlayingSource();
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var playing = await _music.ReadAsync(cancel.Token);
            // What the lock screen paused still shows, as what you were listening to.
            var show = playing.HasSession && (playing.IsPlaying || LockMedia.PausedSomething);
            _musicTitle.Text = _settings.Style == LockStyle.Terminal ? playing.Title + (playing.Artist.Length > 0 ? " — " + playing.Artist : "") : playing.Title;
            _musicArtist.Text = playing.Artist;
            _art.Source = playing.Artwork;
            ShowPlaying(playing.IsPlaying);
            _musicCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
        // Closed while it was reading: there is nothing left to show it on.
        catch (ObjectDisposedException) { }
        catch (Exception ex) { Logger.Warn("The lock screen could not read what is playing: " + ex.Message); }
    }

    internal static (int Percent, bool Charging)? Battery()
    {
        var power = WinForms.SystemInformation.PowerStatus;
        if ((power.BatteryChargeStatus & (WinForms.BatteryChargeStatus.NoSystemBattery | WinForms.BatteryChargeStatus.Unknown)) != 0
            || power.BatteryLifePercent is < 0 or > 1) return null;
        return ((int)Math.Round(power.BatteryLifePercent * 100), power.PowerLineStatus == WinForms.PowerLineStatus.Online);
    }

    /// <summary>The Segoe Fluent Icons battery for a charge: ten steps, and the charging ones.</summary>
    internal static string BatteryGlyph(int percent, bool charging)
    {
        var step = Math.Clamp(percent / 10, 0, 10);
        if (step == 10) return charging ? "" : "";
        return ((char)((charging ? 0xE85A : 0xE850) + step)).ToString();
    }

    // ---------------------------------------------------------------- the background

    private async Task ShowBackgroundAsync()
    {
        var path = _state.Wallpaper;
        var size = new System.Drawing.Size(Math.Max(64, (int)(ActualWidth * Dpi())), Math.Max(36, (int)(ActualHeight * Dpi())));
        if (_live && _settings.Background == LockBackground.Live && WallpaperEngine.IsLiveFile(path) && File.Exists(path))
        {
            PlayVideo(path);
            return;
        }
        var settings = _settings;
        var accent = _accent;
        var still = WallpaperEngine.IsLiveFile(path) && File.Exists(_state.Still) ? _state.Still : path;
        var blur = BackgroundBlur();
        // Opening, the sharp wallpaper blurs over, the way hyprlock fades its blur in.
        var opening = _live && blur > .01 && !Recolor;
        var drawn = await Task.Run(() => (Blurred: Cached(still, settings, accent, size, blur), Sharp: opening ? Cached(still, settings, accent, size, 0) : null));
        if (drawn.Blurred == null) return;
        _background.Source = drawn.Blurred;
        if (!_live) return;
        _sharp.Source = drawn.Sharp;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        if (Recolor)
        {
            // Taking over from a screen already up: the picture is simply there, and keeps breathing.
            if (_settings.Background != LockBackground.Live) return;
            var resting = new ScaleTransform(1, 1);
            _back.RenderTransformOrigin = new Point(.5, .5);
            _back.RenderTransform = resting;
            var breathing = new DoubleAnimation(1, 1.07, TimeSpan.FromSeconds(40)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() };
            Endless(resting, ScaleTransform.ScaleXProperty, breathing);
            Endless(resting, ScaleTransform.ScaleYProperty, breathing);
            return;
        }
        _background.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(opening ? 1100 : 450)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(opening ? 150 : 0) });
        var zoom = new ScaleTransform(1.07, 1.07);
        _back.RenderTransformOrigin = new Point(.5, .5);
        _back.RenderTransform = zoom;
        var settle = new DoubleAnimation(1.07, 1, TimeSpan.FromMilliseconds(1400)) { EasingFunction = ease };
        if (_settings.Background == LockBackground.Live)
        {
            // A still picture then breathes slowly, so the screen never looks frozen.
            settle.Completed += (_, _) =>
            {
                var breathe = new DoubleAnimation(1, 1.07, TimeSpan.FromSeconds(40)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() };
                Endless(zoom, ScaleTransform.ScaleXProperty, breathe);
                Endless(zoom, ScaleTransform.ScaleYProperty, breathe);
            };
        }
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
    }

    /// <summary>Anime leaves the art sharp; Washi only softens it a little, so the picture stays the point.</summary>
    private double BackgroundBlur() => _settings.Background == LockBackground.Wallpaper || _settings.Style == LockStyle.Anime ? 0
        : _settings.Style == LockStyle.Washi ? Math.Min(_settings.Blur, .18) : _settings.Blur;

    /// <summary>
    /// The desktop got a new wallpaper while the screen is up, from a slideshow or a profile: the new one fades in behind
    /// the clock, so the screen never shows an older picture than the desktop. A new accent is a new screen, which
    /// <see cref="LockScreenWindow.ShowAll"/> fades in over this one.
    /// </summary>
    public async Task ChangeWallpaperAsync(LockScreenState state)
    {
        if (state.Wallpaper.Length == 0 || (state.Wallpaper == _state.Wallpaper && state.Still == _state.Still)) return;
        _state.Wallpaper = state.Wallpaper; _state.Still = state.Still;
        // A playing video background is left to play; the next time the screen opens it has the new wallpaper.
        if (_video != null || _unlocking) return;
        var path = _state.Wallpaper;
        var still = WallpaperEngine.IsLiveFile(path) && File.Exists(_state.Still) ? _state.Still : path;
        var size = new System.Drawing.Size(Math.Max(64, (int)(ActualWidth * Dpi())), Math.Max(36, (int)(ActualHeight * Dpi())));
        var (settings, accent, blur) = (_settings, _accent, BackgroundBlur());
        var drawn = await Task.Run(() => (Blurred: Cached(still, settings, accent, size, blur), Sharp: _live && blur > .01 ? Cached(still, settings, accent, size, 0) : null));
        if (drawn.Blurred == null || _unlocking || _state.Wallpaper != path) return;
        if (!_live || _resting)
        {
            _background.BeginAnimation(OpacityProperty, null);
            _background.Source = drawn.Blurred; _sharp.Source = drawn.Sharp;
            return;
        }
        // The old picture stays underneath while the new one fades in over it.
        _sharp.Source = _background.Source;
        _background.Source = drawn.Blurred;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(900)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        fade.Completed += (_, _) => { if (!_unlocking) _sharp.Source = drawn.Sharp; };
        _background.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>The wallpaper the screen shows now, for tests.</summary>
    internal string ShownWallpaper => _state.Wallpaper;

    private double Dpi() => PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

    private static readonly List<(string Key, BitmapSource Picture)> Drawn = new();

    /// <summary>Lets go of the drawn backgrounds kept for the next screen.</summary>
    internal static void ForgetDrawn() { lock (Drawn) Drawn.Clear(); }

    /// <summary>
    /// The settings page shows the screen several times at once, every style over the same background, so a drawn
    /// background is kept for the next one that asks for the same.
    /// </summary>
    private static BitmapSource? Cached(string path, LockScreenSettings settings, Color accent, System.Drawing.Size size, double blur)
    {
        var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;
        var key = $"{path}|{stamp}|{size.Width}x{size.Height}|{blur:0.###}|{settings.Dim:0.###}|{accent}";
        lock (Drawn)
        {
            var found = Drawn.FindIndex(entry => entry.Key == key);
            if (found >= 0) return Drawn[found].Picture;
        }
        var picture = Draw(path, settings, accent, size, blur);
        if (picture == null) return null;
        lock (Drawn)
        {
            Drawn.Add((key, picture));
            if (Drawn.Count > 6) Drawn.RemoveAt(0);
        }
        return picture;
    }
    private static BitmapSource? Draw(string path, LockScreenSettings settings, Color accent, System.Drawing.Size size, double blur)
    {
        using var source = LockImage.Open(path);
        if (source == null) return null;
        using var picture = LockImage.Render(source, size, blur, settings.Dim, accent);
        var data = picture.LockBits(new System.Drawing.Rectangle(0, 0, size.Width, size.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        try
        {
            var bitmap = BitmapSource.Create(size.Width, size.Height, 96, 96, PixelFormats.Bgr32, null, data.Scan0, data.Stride * size.Height, data.Stride);
            bitmap.Freeze();
            return bitmap;
        }
        finally { picture.UnlockBits(data); }
    }

    // ---------------------------------------------------------------- resting

    private readonly Dictionary<(IAnimatable Target, DependencyProperty Property), AnimationTimeline> _endless = new();
    private MediaElement? _video;
    private bool _resting;

    /// <summary>Starts an animation that never ends, kept so that resting can stop it and waking start it again.</summary>
    private void Endless(IAnimatable target, DependencyProperty property, AnimationTimeline? animation)
    {
        if (animation == null) _endless.Remove((target, property)); else _endless[(target, property)] = animation;
        if (!_resting) target.BeginAnimation(property, animation);
    }

    /// <summary>
    /// Stops everything that keeps the screen drawing: the endless animations, the clock and a video background. Nobody is
    /// looking, so the computer can idle and stay cool.
    /// </summary>
    public void Rest()
    {
        if (_resting) return;
        _resting = true;
        foreach (var (target, property) in _endless.Keys) target.BeginAnimation(property, null);
        _tick.Stop();
        _video?.Pause();
    }

    /// <summary>Starts it all again, with the clock up to date.</summary>
    public void Wake()
    {
        if (!_resting) return;
        _resting = false;
        foreach (var ((target, property), animation) in _endless) target.BeginAnimation(property, animation);
        if (!_backgroundOnly && _scene.Children.Count > 0) { Refresh(); _tick.Start(); }
        _video?.Play();
    }

    /// <summary>How many endless animations are running, for tests.</summary>
    internal int Animating => _endless.Keys.Count(key => key.Target.HasAnimatedProperties);

    /// <summary>Whether the clock is ticking, for tests.</summary>
    internal bool Ticking => _tick.IsEnabled;

    private void PlayVideo(string path)
    {
        var video = new MediaElement
        {
            Source = new Uri(path), IsMuted = true, Stretch = Stretch.UniformToFill, LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close,
            Effect = _settings.Blur > .01 ? new BlurEffect { Radius = _settings.Blur * 70, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance } : null
        };
        video.MediaEnded += (_, _) => { video.Position = TimeSpan.Zero; video.Play(); };
        _video = video;
        _back.Children.Insert(2, video);
        // The same wash and shade that the still pictures get.
        _back.Children.Insert(3, new Rectangle { Fill = new LinearGradientBrush(Color.FromArgb(0, _accent.R, _accent.G, _accent.B), Color.FromArgb(46, _accent.R, _accent.G, _accent.B), 90) });
        _back.Children.Insert(4, new Rectangle { Fill = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(_settings.Dim, 0, .95) * 255), 6, 7, 10)) });
        if (!_resting) video.Play();
    }

    // ---------------------------------------------------------------- the password

    /// <summary>Whether the field is taking the password now.</summary>
    public bool AskingPassword => _active;

    /// <summary>Wakes the field and puts the keys in it.</summary>
    public void ShowPassword()
    {
        if (!_asks) return;
        _active = true;
        Shape(active: true);
        ShowPlaceholder();
        _password.Focus();
        System.Windows.Input.Keyboard.Focus(_password);
        _quiet.Stop(); _quiet.Start();
    }

    private void HidePassword()
    {
        if (_checking || _waiting) return;
        _quiet.Stop();
        _password.Clear();
        _verdict.Text = "";
        if (_recovering)
        {
            _recovering = false;
            if (_forgot != null) _forgot.Content = "Forgot password?";
            System.Windows.Automation.AutomationProperties.SetName(_password, "Password");
        }
        _active = false;
        Shape(active: false);
        ShowPlaceholder();
        System.Windows.Input.Keyboard.ClearFocus();
    }

    /// <summary>
    /// Too many wrong tries with nothing behind Belie's screen: the field closes for a while, longer each time, so a
    /// password cannot be guessed quickly.
    /// </summary>
    private async Task WaitAsync()
    {
        _waiting = true;
        _password.IsEnabled = false;
        var seconds = 30 * (1 << Math.Min(_lockouts++, 5));
        for (var left = seconds; left > 0; left--)
        {
            _verdict.Text = $"Too many tries. Try again in {left} s.";
            await Task.Delay(1000);
        }
        _wrong = 0;
        _waiting = false;
        _password.IsEnabled = true;
        _verdict.Text = "";
        if (_active) _password.Focus();
    }

    /// <summary>The wait after too many tries, for tests.</summary>
    internal bool Waiting => _waiting;

    private bool _unlocking;

    /// <summary>
    /// The way out once the password is right, in the style's own manner. The field lights up in the accent and the
    /// typed characters leave as the style has them leave, a check mark taking their place. Then the screen goes: most
    /// styles grow, blur and fade while the blurred background comes into focus as the wallpaper, but a terminal
    /// switches off like an old monitor, neon glitches out, Stacked lifts up and away, and so on.
    /// </summary>
    private async Task PlayUnlockAsync()
    {
        var style = _settings.Style;
        var bright = WallpaperColors.Mix(_accent, Colors.White, .35);
        Gust(1, 5);
        var outEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        var inEase = new CubicEase { EasingMode = EasingMode.EaseIn };
        var calm = style is LockStyle.Terminal or LockStyle.Minimal;

        // The border turns to the accent alone, bright to deep, and spins once, quickly: in a calm style it simply lights.
        if (calm) _field.BorderBrush = new SolidColorBrush(bright);
        else
        {
            var lit = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            lit.GradientStops.Add(new GradientStop(Colors.White, 0));
            lit.GradientStops.Add(new GradientStop(bright, .35));
            lit.GradientStops.Add(new GradientStop(_accent, 1));
            var spin = new RotateTransform(0, .5, .5);
            lit.RelativeTransform = spin;
            spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 540, Ms(900)) { EasingFunction = outEase });
            _field.BorderBrush = lit;
            // A line stays a line: only the box styles grow a thicker border all round.
            _field.BorderThickness = Kind == FieldKind.Underline ? new Thickness(0, 0, 0, Math.Max(2.5, _field.BorderThickness.Bottom + 1))
                : new Thickness(Math.Max(2.5, _field.BorderThickness.Left + 1));
        }
        // And it fills with a soft wash of the accent, which fades again.
        var wash = new SolidColorBrush(Color.FromArgb(0, bright.R, bright.G, bright.B));
        var fill = new Grid();
        // A line has nothing to fill, so it only lights up.
        if (Kind != FieldKind.Underline && _field.Child is UIElement content) { _field.Child = null; fill.Children.Add(new Border { Background = wash, CornerRadius = _field.CornerRadius, Margin = new Thickness(-_field.Padding.Left, -_field.Padding.Top, -_field.Padding.Right, -_field.Padding.Bottom) }); fill.Children.Add(content); _field.Child = fill; }
        var flood = new ColorAnimationUsingKeyFrames { Duration = Ms(style == LockStyle.Washi ? 1100 : 700) };
        flood.KeyFrames.Add(new EasingColorKeyFrame(Color.FromArgb((byte)(calm ? 60 : 110), bright.R, bright.G, bright.B), At(style == LockStyle.Washi ? 520 : 160), outEase));
        flood.KeyFrames.Add(new EasingColorKeyFrame(Color.FromArgb(40, bright.R, bright.G, bright.B), At(style == LockStyle.Washi ? 1100 : 700), new SineEase()));
        wash.BeginAnimation(SolidColorBrush.ColorProperty, flood);
        _glow.Color = bright;
        // The glow grows and brightens on the way out, so for that last second it is the real, live effect.
        if (Kind is not (FieldKind.Prompt or FieldKind.Underline)) _field.Effect = _glow;
        if (style == LockStyle.Neon)
        {
            // The tube strikes, stutters and holds.
            _glow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(_glow.BlurRadius, 80, Ms(300)));
            _glow.BeginAnimation(DropShadowEffect.OpacityProperty, Jumps((0, 1), (50, .1), (90, 1), (150, .3), (190, 1), (260, .6), (300, 1)));
        }
        else if (!calm)
        {
            _glow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(_glow.BlurRadius, 90, Ms(420)) { EasingFunction = outEase });
            _glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(_glow.Opacity, 1, Ms(260)));
        }
        if (!calm)
        {
            var swell = new ScaleTransform(1, 1);
            _field.RenderTransformOrigin = new Point(.5, .5);
            _field.RenderTransform = swell;
            var pulse = Keys((0, 1), (180, style == LockStyle.Anime ? 1.12 : 1.06), (520, 1.02));
            swell.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            swell.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        }

        // The typed characters leave, each style its own way, and a check mark pops up where they were.
        Endless(_caret, OpacityProperty, null);
        _caret.Visibility = Visibility.Collapsed;
        _placeholder.Visibility = Visibility.Collapsed;
        var dots = _dots.Children.OfType<FrameworkElement>().Where(dot => dot != _caret && dot != _placeholder).ToList();
        for (var i = 0; i < dots.Count; i++)
        {
            var dot = dots[i];
            var (shrink, turn, move) = Movable(dot);
            var toMiddle = (dots.Count - 1) / 2d - i;
            var step = dot.ActualWidth + dot.Margin.Left + dot.Margin.Right;
            switch (style)
            {
                case LockStyle.Terminal:
                    // Gone at once, as a screen is cleared.
                    dot.Opacity = 0;
                    break;
                case LockStyle.Stacked:
                    // The bars shoot up out of the field.
                    shrink.CenterY = dot.Height;
                    Run(shrink, ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 2.4, Ms(260)) { BeginTime = T(i * 22), EasingFunction = inEase });
                    Run(move, TranslateTransform.YProperty, new DoubleAnimation(0, -34, Ms(260)) { BeginTime = T(i * 22), EasingFunction = inEase });
                    Run(dot, OpacityProperty, new DoubleAnimation(0, Ms(260)) { BeginTime = T(i * 22), EasingFunction = inEase });
                    break;
                case LockStyle.Wordmark:
                    // Wiped away to the right, like a line of type pushed off the bed.
                    Run(move, TranslateTransform.XProperty, new DoubleAnimation(0, (dots.Count - i) * step, Ms(240)) { EasingFunction = inEase });
                    Run(shrink, ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 0, Ms(240)) { EasingFunction = inEase });
                    break;
                case LockStyle.Neon:
                    // Each one shorts out.
                    Run(dot, OpacityProperty, Jumps((0, 1), (30 + i * 25, .2), (60 + i * 25, 1), (90 + i * 25, 0)));
                    break;
                case LockStyle.Washi:
                    // The ink spreads out into the paper and is gone.
                    Run(shrink, ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 2.6, Ms(520)) { EasingFunction = outEase });
                    Run(shrink, ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 2.6, Ms(520)) { EasingFunction = outEase });
                    Run(dot, OpacityProperty, new DoubleAnimation(0, Ms(520)));
                    break;
                case LockStyle.Minimal:
                    Run(dot, OpacityProperty, new DoubleAnimation(0, Ms(220)) { BeginTime = T(i * 12) });
                    break;
                default:
                    // They rush to the middle and shrink away, one after another; Anime's stars spin as they go.
                    var begin = T(Math.Abs(toMiddle) * 18);
                    Run(move, TranslateTransform.XProperty, new DoubleAnimation(0, toMiddle * step, Ms(260)) { BeginTime = begin, EasingFunction = inEase });
                    var gone = new DoubleAnimation(1, 0, Ms(260)) { BeginTime = begin, EasingFunction = inEase };
                    Run(shrink, ScaleTransform.ScaleXProperty, gone);
                    Run(shrink, ScaleTransform.ScaleYProperty, gone);
                    if (style == LockStyle.Anime) Run(turn, RotateTransform.AngleProperty, new DoubleAnimation(0, 360, Ms(260)) { BeginTime = begin });
                    break;
            }
        }
        var ink = Kind == FieldKind.Bubble ? new SolidColorBrush(WallpaperColors.Mix(_accent, Colors.Black, .4)) : Brushes.White;
        var check = new TextBlock
        {
            Text = "\uE73E", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = style == LockStyle.Minimal ? 22 : 30, FontWeight = FontWeights.Bold, Foreground = ink,
            VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(.5, .5),
            Effect = calm ? null : new DropShadowEffect { ShadowDepth = 0, BlurRadius = 22, Color = bright, Opacity = 1 }
        };
        var holder = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = _dots.HorizontalAlignment };
        holder.Children.Add(check);
        if (_dots.Parent is Grid inside) inside.Children.Add(holder);
        if (style == LockStyle.Terminal)
        {
            // A terminal says so, a letter at a time.
            const string granted = "access granted";
            check.FontFamily = _textFont; check.FontSize = 20; check.FontWeight = FontWeights.Normal; check.Foreground = new SolidColorBrush(bright);
            check.Margin = new Thickness(4, 0, 0, 0);
            var typing = new StringAnimationUsingKeyFrames();
            for (var i = 0; i <= granted.Length; i++) typing.KeyFrames.Add(new DiscreteStringKeyFrame(granted[..i] + (i < granted.Length ? "▌" : ""), At(i * 22)));
            check.BeginAnimation(TextBlock.TextProperty, typing);
        }
        else
        {
            var pop = new ScaleTransform(0, 0);
            check.RenderTransform = style == LockStyle.Anime ? new TransformGroup { Children = { pop, new RotateTransform(-14) } } : pop;
            var grow = style switch
            {
                LockStyle.Anime => new DoubleAnimation(2.4, 1.15, Ms(180)) { BeginTime = T(160), EasingFunction = outEase },
                LockStyle.Neon => (AnimationTimeline)Jumps((0, 0), (200, 1), (240, 0), (280, 1), (320, .4), (360, 1)),
                LockStyle.Minimal => new DoubleAnimation(0, 1, Ms(260)) { BeginTime = T(140), EasingFunction = outEase },
                _ => new DoubleAnimation(0, 1, Ms(380)) { BeginTime = T(200), EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .6 } }
            };
            pop.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            pop.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        }

        // Everything else leaves while the wallpaper comes into focus.
        await Task.Delay(style == LockStyle.Terminal ? 440 : 380);
        var scale = new ScaleTransform(1, 1);
        var skew = new SkewTransform();
        var rotate = new RotateTransform();
        var shift = new TranslateTransform();
        _foreground.RenderTransformOrigin = new Point(.5, .5);
        _foreground.RenderTransform = new TransformGroup { Children = { scale, skew, rotate, shift } };
        var blur = new BlurEffect { Radius = 0, RenderingBias = RenderingBias.Performance };
        _foreground.Effect = blur;
        void Grow(double to, double ms, IEasingFunction? ease = null)
        {
            Run(scale, ScaleTransform.ScaleXProperty, new DoubleAnimation(1, to, Ms(ms)) { EasingFunction = ease ?? inEase });
            Run(scale, ScaleTransform.ScaleYProperty, new DoubleAnimation(1, to, Ms(ms)) { EasingFunction = ease ?? inEase });
        }
        void Blur(double to, double ms, IEasingFunction? ease = null) => Run(blur, BlurEffect.RadiusProperty, new DoubleAnimation(0, to, Ms(ms)) { EasingFunction = ease ?? inEase });
        void Fade(double ms, IEasingFunction? ease = null) => Run(_foreground, OpacityProperty, new DoubleAnimation(1, 0, Ms(ms)) { EasingFunction = ease ?? inEase });
        var away = 520;
        switch (style)
        {
            case LockStyle.Terminal:
                // Switched off like an old monitor: squeezed to a bright line, then to a dot, then dark.
                away = 420;
                Run(scale, ScaleTransform.ScaleYProperty, Keys((0, 1), (200, .006), (420, .006)));
                Run(scale, ScaleTransform.ScaleXProperty, Keys((0, 1), (200, 1), (380, 0)));
                Run(_foreground, OpacityProperty, Keys((0, 1), (300, 1), (420, 0)));
                break;
            case LockStyle.Neon:
                // Glitches out: jumps, tears and flickers, then cuts to black.
                away = 380;
                Run(shift, TranslateTransform.XProperty, Jumps((0, 0), (40, -30), (80, 22), (120, -8), (160, 40), (200, -18), (240, 6), (280, -50), (320, 0)));
                Run(skew, SkewTransform.AngleXProperty, Jumps((0, 0), (40, 10), (120, -14), (200, 6), (280, -20), (320, 0)));
                Run(scale, ScaleTransform.ScaleYProperty, Jumps((0, 1), (80, .9), (120, 1), (240, .7), (280, .2), (340, .02)));
                Run(_foreground, OpacityProperty, Jumps((0, 1), (60, .3), (100, 1), (180, .5), (220, .9), (300, .2), (340, .6), (370, 0)));
                break;
            case LockStyle.Stacked:
                // Lifted straight up and away.
                away = 480;
                Run(shift, TranslateTransform.YProperty, new DoubleAnimation(0, -110, Ms(away)) { EasingFunction = inEase });
                Blur(10, away);
                Fade(away);
                break;
            case LockStyle.Glass:
                // The glass fogs over and melts away.
                away = 620;
                Grow(1.14, away, new SineEase { EasingMode = EasingMode.EaseIn });
                Blur(44, away, new SineEase { EasingMode = EasingMode.EaseIn });
                Fade(away, new SineEase { EasingMode = EasingMode.EaseIn });
                break;
            case LockStyle.Wordmark:
                // Slides off to the side, leaning into it.
                away = 440;
                Run(shift, TranslateTransform.XProperty, new DoubleAnimation(0, -180, Ms(away)) { EasingFunction = inEase });
                Run(skew, SkewTransform.AngleXProperty, new DoubleAnimation(0, 8, Ms(away)) { EasingFunction = inEase });
                Fade(away);
                break;
            case LockStyle.Analog:
                // Turns away like a dial.
                Run(rotate, RotateTransform.AngleProperty, new DoubleAnimation(0, -12, Ms(away)) { EasingFunction = inEase });
                Grow(.92, away);
                Blur(12, away);
                Fade(away);
                break;
            case LockStyle.Minimal:
                // Simply fades.
                away = 600;
                Fade(away, new SineEase { EasingMode = EasingMode.EaseInOut });
                break;
            case LockStyle.Bento:
                // Gathers itself and drops away.
                Run(scale, ScaleTransform.ScaleXProperty, Keys((0, 1), (140, 1.03), (520, .84)));
                Run(scale, ScaleTransform.ScaleYProperty, Keys((0, 1), (140, 1.03), (520, .84)));
                Blur(8, away);
                Fade(away);
                break;
            case LockStyle.Anime:
                // Zooms off toward you, as a panel ends with a rush.
                away = 380;
                Grow(1.55, away);
                Blur(18, away);
                Fade(away);
                break;
            case LockStyle.Washi:
                // Dissolves, like ink in water.
                away = 800;
                Grow(1.02, away, new SineEase());
                Blur(30, away, new SineEase());
                Fade(away, new SineEase { EasingMode = EasingMode.EaseInOut });
                break;
            default:
                Grow(1.08, away);
                Blur(22, away);
                Fade(away);
                break;
        }
        RevealBackground();
        await Task.Delay(Math.Max(560, away + 40));
    }

    /// <summary>
    /// A wrong try, in the style's own manner. The field flashes and moves (Hyprlock shakes, Stacked thuds, Glass
    /// wobbles like jelly, Analog swings, Neon glitches with its colors split), and the typed characters
    /// lifted out of it by <see cref="LiftDots"/> leave as the style has them leave.
    /// </summary>
    private void PlayWrong(StackPanel? spent)
    {
        Flash(Wrong, 900);
        Gust(0, 2);
        var style = _settings.Style;
        // Anime's field is a speech bubble with a tail, which moves with it.
        var target = style == LockStyle.Anime && _field.Parent is FrameworkElement bubble ? bubble : _field;
        var scale = new ScaleTransform(1, 1);
        var skew = new SkewTransform();
        var turn = new RotateTransform();
        var move = new TranslateTransform();
        target.RenderTransformOrigin = style == LockStyle.Analog ? new Point(.5, -3) : new Point(.5, .5);
        target.RenderTransform = new TransformGroup { Children = { scale, skew, turn, move } };
        var dots = spent?.Children.OfType<FrameworkElement>().ToList() ?? new List<FrameworkElement>();
        var inside = spent?.Parent as Grid;
        var inEase = new CubicEase { EasingMode = EasingMode.EaseIn };
        var linger = 700;
        void EachDot(Action<FrameworkElement, int, ScaleTransform, RotateTransform, TranslateTransform> act)
        {
            for (var i = 0; i < dots.Count; i++)
            {
                var (s, r, m) = Movable(dots[i]);
                act(dots[i], i, s, r, m);
            }
        }
        switch (style)
        {
            case LockStyle.Stacked:
                // A heavy thud, and the bars drop back into the floor.
                Run(move, TranslateTransform.YProperty, Keys((0, 0), (90, 12), (180, -5), (260, 2), (340, 0)));
                Run(scale, ScaleTransform.ScaleYProperty, Keys((0, 1), (90, .9), (200, 1.03), (340, 1)));
                EachDot((dot, i, s, _, _) =>
                {
                    s.CenterY = dot.Height;
                    Run(s, ScaleTransform.ScaleYProperty, new DoubleAnimation(0, Ms(200)) { BeginTime = T((dots.Count - 1 - i) * 25), EasingFunction = inEase });
                });
                break;
            case LockStyle.Glass:
                // Wobbles like jelly, and the beads fog over.
                Run(scale, ScaleTransform.ScaleXProperty, Keys((0, 1), (110, 1.07), (220, .96), (330, 1.02), (440, 1)));
                Run(scale, ScaleTransform.ScaleYProperty, Keys((0, 1), (110, .9), (220, 1.05), (330, .99), (440, 1)));
                if (spent != null)
                {
                    var fog = new BlurEffect { Radius = 0 };
                    spent.Effect = fog;
                    fog.BeginAnimation(BlurEffect.RadiusProperty, new DoubleAnimation(16, Ms(450)));
                    spent.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Ms(450)));
                }
                EachDot((_, _, s, _, _) => { Run(s, ScaleTransform.ScaleXProperty, new DoubleAnimation(1.5, Ms(450))); Run(s, ScaleTransform.ScaleYProperty, new DoubleAnimation(1.5, Ms(450))); });
                break;
            case LockStyle.Terminal:
                // Hard jumps, no easing, and the asterisks deleted one by one from the end, as a held backspace does.
                Run(move, TranslateTransform.XProperty, Jumps((0, 0), (50, -10), (100, 10), (150, -6), (200, 6), (250, 0)));
                EachDot((dot, i, _, _, _) => Run(dot, OpacityProperty, Jumps((0, 1), ((dots.Count - 1 - i) * 28 + 20, 0))));
                linger = dots.Count * 28 + 100;
                break;
            case LockStyle.Wordmark:
                // A sharp, leaning shake, and the squares are knocked off to the right.
                Run(move, TranslateTransform.XProperty, Keys((0, 0), (70, -18), (150, 12), (230, -6), (300, 2), (380, 0)));
                Run(skew, SkewTransform.AngleXProperty, Keys((0, 0), (70, -14), (150, 10), (230, -5), (300, 2), (380, 0)));
                EachDot((dot, i, _, _, m) =>
                {
                    Run(m, TranslateTransform.XProperty, new DoubleAnimation(70, Ms(240)) { BeginTime = T(i * 18), EasingFunction = inEase });
                    Run(dot, OpacityProperty, new DoubleAnimation(0, Ms(240)) { BeginTime = T(i * 18), EasingFunction = inEase });
                });
                break;
            case LockStyle.Analog:
                // Swings like a pendulum and comes to rest, and the ticks tip over.
                var settle = new SineEase { EasingMode = EasingMode.EaseInOut };
                Run(turn, RotateTransform.AngleProperty, Keys(settle, (0, 0), (130, -2.4), (280, 1.8), (430, -1), (580, .4), (720, 0)));
                EachDot((dot, i, _, r, _) =>
                {
                    r.CenterY = dot.Height;
                    Run(r, RotateTransform.AngleProperty, new DoubleAnimation(90, Ms(280)) { BeginTime = T(i * 30), EasingFunction = inEase });
                    Run(dot, OpacityProperty, new DoubleAnimation(0, Ms(280)) { BeginTime = T(i * 30), EasingFunction = inEase });
                });
                linger = 260 + dots.Count * 30 + 100;
                break;
            case LockStyle.Neon:
                // A glitch: the field jumps and tears and flickers, while the squares split into red and cyan and cut out.
                Run(move, TranslateTransform.XProperty, Jumps((0, 0), (35, -14), (70, 9), (105, -4), (140, 18), (175, -11), (210, 3), (245, -7), (280, 12), (315, 0)));
                Run(move, TranslateTransform.YProperty, Jumps((0, 0), (70, 3), (140, -2), (210, 4), (280, 0)));
                Run(skew, SkewTransform.AngleXProperty, Jumps((0, 0), (35, 12), (105, -9), (175, 6), (245, -14), (315, 0)));
                Run(scale, ScaleTransform.ScaleYProperty, Jumps((0, 1), (105, .82), (140, 1), (245, 1.1), (280, 1)));
                Run(target, OpacityProperty, Jumps((0, 1), (50, .35), (85, 1), (190, .55), (225, 1), (300, .2), (330, 1)));
                if (spent != null && inside != null)
                {
                    var random = new Random(dots.Count);
                    foreach (var (color, side) in new[] { (Color.FromRgb(0xFF, 0x2A, 0x6D), -1), (Color.FromRgb(0x00, 0xF0, 0xFF), 1) })
                    {
                        // A copy of the squares in one color, offset and jittering: the colors coming apart.
                        var split = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = spent.HorizontalAlignment, VerticalAlignment = VerticalAlignment.Center, Margin = spent.Margin, IsHitTestVisible = false, Opacity = .85 };
                        foreach (var dot in dots) split.Children.Add(new Rectangle { Width = dot.Width, Height = dot.Height, Margin = dot.Margin, VerticalAlignment = VerticalAlignment.Center, Fill = new SolidColorBrush(color) });
                        var jitter = new TranslateTransform();
                        split.RenderTransform = jitter;
                        jitter.BeginAnimation(TranslateTransform.XProperty, Jumps((0, side * 5), (40, -side * 7), (80, side * 9), (120, -side * 4), (160, side * 12), (200, -side * 6), (240, side * 3), (280, 0)));
                        split.BeginAnimation(OpacityProperty, Jumps((0, .85), (300, 0), (330, .7), (360, 0)));
                        inside.Children.Insert(inside.Children.IndexOf(spent), split);
                        Later(linger, () => inside.Children.Remove(split));
                    }
                    spent.BeginAnimation(OpacityProperty, Jumps((0, 1), (300, 0), (330, .8), (360, 0)));
                    EachDot((_, _, _, _, m) => Run(m, TranslateTransform.XProperty, Jumps((0, 0), (60, random.Next(-10, 11)), (120, random.Next(-10, 11)), (200, 0))));
                }
                break;
            case LockStyle.Minimal:
                // A small, soft shake of the head.
                Run(move, TranslateTransform.XProperty, Keys(new SineEase { EasingMode = EasingMode.EaseInOut }, (0, 0), (140, -6), (300, 4), (440, -1.5), (560, 0)));
                spent?.BeginAnimation(OpacityProperty, new DoubleAnimation(0, Ms(300)));
                break;
            case LockStyle.Bento:
                // Squashed and bounced back, and the tiles fall out.
                Run(scale, ScaleTransform.ScaleXProperty, Keys((0, 1), (90, .93), (220, 1.03), (340, .99), (420, 1)));
                Run(scale, ScaleTransform.ScaleYProperty, Keys((0, 1), (90, .93), (220, 1.03), (340, .99), (420, 1)));
                Run(move, TranslateTransform.XProperty, Keys((0, 0), (90, -6), (180, 5), (270, -2), (340, 0)));
                EachDot((dot, i, _, r, m) =>
                {
                    var fall = new QuadraticEase { EasingMode = EasingMode.EaseIn };
                    Run(m, TranslateTransform.YProperty, new DoubleAnimation(30, Ms(320)) { BeginTime = T(i * 35), EasingFunction = fall });
                    Run(r, RotateTransform.AngleProperty, new DoubleAnimation(i % 2 == 0 ? 28 : -28, Ms(320)) { BeginTime = T(i * 35) });
                    Run(dot, OpacityProperty, new DoubleAnimation(0, Ms(320)) { BeginTime = T(i * 35), EasingFunction = fall });
                });
                linger = 320 + dots.Count * 35 + 100;
                break;
            case LockStyle.Anime:
                // A big comic shake, the stars burst, and a cross is stamped on the bubble.
                Run(turn, RotateTransform.AngleProperty, Keys((0, 0), (50, -5), (100, 5), (150, -4), (200, 3), (260, -1), (320, 0)));
                Run(move, TranslateTransform.XProperty, Keys((0, 0), (50, -22), (100, 20), (150, -14), (200, 9), (260, -4), (320, 0)));
                EachDot((dot, _, s, r, _) =>
                {
                    Run(s, ScaleTransform.ScaleXProperty, new DoubleAnimation(1.8, Ms(280)));
                    Run(s, ScaleTransform.ScaleYProperty, new DoubleAnimation(1.8, Ms(280)));
                    Run(r, RotateTransform.AngleProperty, new DoubleAnimation(180, Ms(280)));
                    Run(dot, OpacityProperty, new DoubleAnimation(0, Ms(280)));
                });
                if (_dots.Parent is Grid bubbleInside)
                {
                    var stamp = new TextBlock
                    {
                        Text = "✖", FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI"), FontSize = 38, FontWeight = FontWeights.Bold,
                        Foreground = new SolidColorBrush(WallpaperColors.Mix(Wrong, Colors.Black, .2)), IsHitTestVisible = false,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(.5, .5), Opacity = 0
                    };
                    var slam = new ScaleTransform();
                    stamp.RenderTransform = new TransformGroup { Children = { slam, new RotateTransform(-12) } };
                    var down = new DoubleAnimation(2.6, 1, Ms(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                    slam.BeginAnimation(ScaleTransform.ScaleXProperty, down);
                    slam.BeginAnimation(ScaleTransform.ScaleYProperty, down);
                    stamp.BeginAnimation(OpacityProperty, Keys((0, 0), (60, 1), (560, 1), (800, 0)));
                    bubbleInside.Children.Add(stamp);
                    Later(820, () => bubbleInside.Children.Remove(stamp));
                }
                break;
            case LockStyle.Washi:
                // A slow sway, and the ink runs down the paper.
                Run(move, TranslateTransform.XProperty, Keys(new SineEase { EasingMode = EasingMode.EaseInOut }, (0, 0), (180, -5), (380, 3), (560, -1), (700, 0)));
                EachDot((dot, i, s, _, m) =>
                {
                    var run = new QuadraticEase { EasingMode = EasingMode.EaseIn };
                    var begin = T((i * 7 % Math.Max(1, dots.Count)) * 40);
                    s.CenterY = 0;
                    Run(s, ScaleTransform.ScaleYProperty, new DoubleAnimation(2.4, Ms(600)) { BeginTime = begin, EasingFunction = run });
                    Run(s, ScaleTransform.ScaleXProperty, new DoubleAnimation(.7, Ms(600)) { BeginTime = begin, EasingFunction = run });
                    Run(m, TranslateTransform.YProperty, new DoubleAnimation(14, Ms(600)) { BeginTime = begin, EasingFunction = run });
                    Run(dot, OpacityProperty, new DoubleAnimation(0, Ms(600)) { BeginTime = begin, EasingFunction = run });
                });
                linger = 600 + dots.Count * 40 + 100;
                break;
            default:
                // A quick shake, and the dots shrink away.
                Run(move, TranslateTransform.XProperty, Keys((0, 0), (60, -16), (120, 14), (180, -10), (240, 7), (300, -3), (380, 0)));
                EachDot((_, i, s, _, _) =>
                {
                    var gone = new DoubleAnimation(0, Ms(220)) { BeginTime = T(i * 15), EasingFunction = inEase };
                    Run(s, ScaleTransform.ScaleXProperty, gone);
                    Run(s, ScaleTransform.ScaleYProperty, gone);
                });
                break;
        }
        if (spent == null || inside == null) return;
        Later(linger, () => inside.Children.Remove(spent));
        // The words asking again wait until the old characters are gone, so the two never overlap.
        _placeholder.BeginAnimation(OpacityProperty, Keys((0, 0), (Math.Max(0, linger - 150), 0), (linger + 100, 1)));
    }

    /// <summary>
    /// Takes the typed characters out of the field into a row of their own over it, so they can play out a wrong try
    /// while the field is already empty for the next one. Characters still shrinking away from a delete just go.
    /// </summary>
    private StackPanel? LiftDots()
    {
        if (!_live || _dots.Parent is not Grid inside) return null;
        var kept = _dots.Children.Count - 2 - _leaving;
        var typed = _dots.Children.OfType<FrameworkElement>().Take(Math.Max(0, kept)).ToList();
        if (typed.Count == 0) return null;
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = _dots.HorizontalAlignment, VerticalAlignment = VerticalAlignment.Center,
            Margin = _dots.Margin, IsHitTestVisible = false
        };
        _dots.Children.RemoveRange(0, _dots.Children.Count - 2);
        _leaving = 0;
        foreach (var dot in typed) row.Children.Add(dot);
        inside.Children.Add(row);
        return row;
    }

    /// <summary>Gives a typed character a scale, a turn and a move about its own middle, keeping the scale it already has.</summary>
    private static (ScaleTransform Scale, RotateTransform Turn, TranslateTransform Move) Movable(FrameworkElement dot)
    {
        var (width, height) = (double.IsNaN(dot.Width) ? dot.ActualWidth : dot.Width, double.IsNaN(dot.Height) ? dot.ActualHeight : dot.Height);
        var was = dot.RenderTransform as ScaleTransform;
        var scale = new ScaleTransform(was?.ScaleX ?? 1, was?.ScaleY ?? 1, width / 2, height / 2);
        var turn = new RotateTransform(0, width / 2, height / 2);
        var move = new TranslateTransform();
        dot.RenderTransform = new TransformGroup { Children = { scale, turn, move } };
        return (scale, turn, move);
    }

    private static void Run(IAnimatable target, DependencyProperty property, AnimationTimeline animation) => target.BeginAnimation(property, animation);
    private static Duration Ms(double ms) => TimeSpan.FromMilliseconds(ms);
    private static TimeSpan T(double ms) => TimeSpan.FromMilliseconds(ms);
    private static KeyTime At(double ms) => KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms));

    /// <summary>Smooth keyframes, straight from one value to the next, or eased.</summary>
    private static DoubleAnimationUsingKeyFrames Keys(params (double Ms, double Value)[] frames) => Keys(null, frames);
    private static DoubleAnimationUsingKeyFrames Keys(IEasingFunction? ease, params (double Ms, double Value)[] frames)
    {
        var animation = new DoubleAnimationUsingKeyFrames();
        foreach (var (ms, value) in frames)
            animation.KeyFrames.Add(ease == null ? new LinearDoubleKeyFrame(value, At(ms)) : new EasingDoubleKeyFrame(value, At(ms), ease));
        return animation;
    }

    /// <summary>Keyframes that jump from one value to the next with nothing between, for glitches and flickers.</summary>
    private static DoubleAnimationUsingKeyFrames Jumps(params (double Ms, double Value)[] frames)
    {
        var animation = new DoubleAnimationUsingKeyFrames();
        foreach (var (ms, value) in frames) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(value, At(ms)));
        return animation;
    }

    /// <summary>Does something once, a little later, on this thread.</summary>
    private static void Later(int milliseconds, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        timer.Start();
    }

    /// <summary>The blurred background gives way to the sharp wallpaper and any slow zoom settles, as the screen leaves.</summary>
    public void RevealBackground()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        if (_sharp.Source != null) _background.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(650)) { EasingFunction = ease });
        if (_back.RenderTransform is ScaleTransform zoom)
        {
            _endless.Remove((zoom, ScaleTransform.ScaleXProperty));
            _endless.Remove((zoom, ScaleTransform.ScaleYProperty));
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(650)) { EasingFunction = ease });
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(650)) { EasingFunction = ease });
        }
    }

    private void Flash(Color color, int milliseconds)
    {
        _field.BorderBrush = new SolidColorBrush(color);
        _glow.Color = color;
        var back = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        back.Tick += (_, _) => { back.Stop(); _field.BorderBrush = _ring; _glow.Color = _accent; };
        back.Start();
    }

    private async Task CheckAsync()
    {
        if (_checking || _waiting || _password.SecurePassword.Length == 0) return;
        _checking = true;
        _verdict.Text = "Checking…";
        var pulse = new DoubleAnimation(1, .45, TimeSpan.FromMilliseconds(420)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
        _field.BeginAnimation(OpacityProperty, pulse);
        var typed = _password.SecurePassword;
        typed.MakeReadOnly();
        bool right;
        // Belie's own password is checked against its hash; otherwise Windows checks the account's, once per try.
        var own = _settings.OwnPassword;
        // A recovery code is checked against its own hash, the same way.
        var recovery = _recovering ? _settings.RecoveryCode : null;
        try { right = await Task.Run(() => recovery != null ? RecoveryCodes.Verify(typed, recovery) : own != null ? OwnPasswords.Verify(typed, own) : LockScreenSystem.VerifyPassword(typed)); }
        finally { typed.Dispose(); _checking = false; _field.BeginAnimation(OpacityProperty, null); _field.Opacity = 1; }
        // The dots stay on screen for the way out; only their number was ever kept.
        if (right && _live) _unlocking = true;
        // A wrong try's characters are taken out of the field first, so they can leave in the style's own way.
        var spent = right ? null : LiftDots();
        _password.Clear();
        if (right && recovery != null)
        {
            // The forgotten password goes, and the code with it: it worked once.
            Recovered?.Invoke();
            _verdict.Text = "Recovery code accepted. Your Belie password is removed: set a new one in Belie.";
            if (_live) await Task.Delay(2600);
        }
        if (right)
        {
            if (recovery == null) _verdict.Text = "Welcome back";
            if (_live) { Unlocking?.Invoke(); await PlayUnlockAsync(); }
            else { Flash(Right, 2000); await Task.Delay(260); }
            Unlocked?.Invoke();
            return;
        }
        _wrong++;
        PlayWrong(spent);
        if (_wrong >= LockScreenSystem.MostTries)
        {
            if (_canHandOver)
            {
                _verdict.Text = "Too many tries. Windows takes over.";
                _password.IsEnabled = false;
                await Task.Delay(1200);
                HandOver?.Invoke();
                return;
            }
            await WaitAsync();
            return;
        }
        var left = LockScreenSystem.MostTries - _wrong;
        var what = recovery != null ? "Wrong recovery code." : "Wrong password.";
        _verdict.Text = _canHandOver ? $"{what} {left} {(left == 1 ? "try" : "tries")} left before Windows takes over."
            : $"{what} {left} {(left == 1 ? "try" : "tries")} left.";
        _password.Focus();
    }
}
