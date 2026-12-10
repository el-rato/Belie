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
    private readonly Border _field = new();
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
            if (!_backgroundOnly && _scene.Children.Count == 0) { Build(); Refresh(); _tick.Tick += (_, _) => Refresh(); _tick.Start(); }
            if (_live) Enter();
            await ShowBackgroundAsync();
        };
        Unloaded += (_, _) => { _tick.Stop(); _quiet.Stop(); _password.Clear(); _music?.Dispose(); _music = null; };
        SizeChanged += (_, _) => Fit();
    }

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
        var words = Column(HorizontalAlignment.Left, _musicTitle, _musicArtist);
        _musicTitle.HorizontalAlignment = _musicArtist.HorizontalAlignment = HorizontalAlignment.Left;
        words.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Child = Row(art, words), CornerRadius = new CornerRadius(20), Padding = new Thickness(12, 12, 26, 12),
            Background = new SolidColorBrush(Color.FromArgb(110, 14, 15, 20)), BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed
        };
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
        grid.Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 30, Opacity = .45, Color = _accent };
        return grid;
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
                _field.Effect = _glow;
                break;
            case FieldKind.Underline:
                _field.Width = 340; _field.Height = 50; _field.Padding = new Thickness(6, 0, 6, 0);
                _field.Background = Brushes.Transparent;
                break;
            case FieldKind.Neon:
                _field.Width = 410; _field.Height = 60; _field.CornerRadius = new CornerRadius(6); _field.Padding = new Thickness(24, 0, 24, 0);
                _field.Background = new SolidColorBrush(Color.FromArgb(150, 10, 4, 22));
                _glow.BlurRadius = 42;
                _field.Effect = _glow;
                break;
            case FieldKind.Bubble:
                // A white speech bubble with dark writing, as in a manga panel.
                _field.Width = 400; _field.Height = 64; _field.CornerRadius = new CornerRadius(32); _field.Padding = new Thickness(28, 0, 28, 0);
                _field.Background = new SolidColorBrush(Color.FromArgb(245, 252, 251, 255));
                _placeholder.Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x6A, 0x78));
                // The cursor in the accent made dark, so it shows on white.
                _caret.Fill = new SolidColorBrush(WallpaperColors.Mix(_accent, Colors.Black, .35));
                _field.Effect = _glow;
                break;
            default:
                _field.Width = 380; _field.Height = 62; _field.CornerRadius = new CornerRadius(31); _field.Padding = new Thickness(28, 0, 28, 0);
                _field.Background = new SolidColorBrush(Color.FromArgb(120, 12, 13, 18));
                _field.Effect = _glow;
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
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .55 };
        if (length != shown) Gust(length > shown ? 1 : -1);
        for (; shown < length; shown++)
        {
            var dot = Dot();
            var grow = new ScaleTransform(0, 0, dot.Width / 2, dot.Height / 2);
            dot.RenderTransform = grow;
            _dots.Children.Insert(_dots.Children.Count - 2 - _leaving, dot);
            var pop = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease };
            grow.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            grow.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            dot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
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

    /// <summary>One typed character, in the style's shape.</summary>
    private FrameworkElement Dot()
    {
        const double size = 12;
        FrameworkElement dot = Kind switch
        {
            FieldKind.Pill or FieldKind.Underline => new Ellipse { Width = size, Height = size, Fill = Text },
            FieldKind.Neon => new Rectangle { Width = size, Height = size, Fill = Accent, Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Color = _accent, Opacity = .9 } },
            FieldKind.Box => new Rectangle { Width = size, Height = size, Fill = Accent },
            FieldKind.Bubble => new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(WallpaperColors.Mix(_accent, Colors.Black, .55)) },
            _ => new Rectangle { Width = size - 2, Height = size - 2, Fill = Text }
        };
        dot.Margin = new Thickness(4, 0, 4, 0);
        dot.VerticalAlignment = VerticalAlignment.Center;
        return dot;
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
        _date.FontSize = 30; _greeting.FontSize = 26;
        foreach (var text in new[] { _date, _greeting, _message }) { text.HorizontalAlignment = HorizontalAlignment.Left; text.TextAlignment = TextAlignment.Left; }
        var line = new Rectangle { Width = 90, Height = 4, RadiusX = 2, RadiusY = 2, Fill = _ring, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 26, 0, 22) };
        var column = Column(HorizontalAlignment.Left, _hours, _minutes, line, _date);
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
        var glass = new Border
        {
            Child = card, Width = 560, CornerRadius = new CornerRadius(34), Padding = new Thickness(40, 42, 40, 30),
            Background = new LinearGradientBrush(Color.FromArgb(46, 255, 255, 255), Color.FromArgb(18, 255, 255, 255), 90),
            BorderBrush = new LinearGradientBrush(Color.FromArgb(90, 255, 255, 255), Color.FromArgb(20, 255, 255, 255), 90), BorderThickness = new Thickness(1.2),
            Effect = new DropShadowEffect { ShadowDepth = 18, BlurRadius = 70, Opacity = .35, Color = Colors.Black, Direction = 270 }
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
        grid.Effect = glow;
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
            reveal.Completed += (_, _) => grid.OpacityMask = null;
            fade.BeginAnimation(GradientStop.OffsetProperty, reveal);
            Endless(glow, DropShadowEffect.OpacityProperty, new DoubleAnimation(.35, .75, TimeSpan.FromSeconds(3.2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase(), BeginTime = TimeSpan.FromSeconds(1.4) });
        }
        return grid;
    }
    private RotateTransform? _hourHand, _minuteHand, _secondHand;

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
            var hand = new Rectangle { Width = width, Height = length + 18, RadiusX = width / 2, RadiusY = width / 2, Fill = color, RenderTransform = turn };
            Canvas.SetLeft(hand, middle - width / 2); Canvas.SetTop(hand, middle - length);
            hand.Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = .5, Color = Colors.Black };
            face.Children.Add(hand);
            return hand;
        }
        Hand(112, 10, Text, out var hours); _hourHand = hours;
        Hand(160, 6, Text, out var minutes); _minuteHand = minutes;
        Hand(174, 2.5, Accent, out var seconds); _secondHand = seconds;
        var pin = new Ellipse { Width = 18, Height = 18, Fill = Accent, Stroke = Text, StrokeThickness = 2 };
        Canvas.SetLeft(pin, middle - 9); Canvas.SetTop(pin, middle - 9);
        face.Children.Add(pin);
        face.Effect = new DropShadowEffect { BlurRadius = 50, ShadowDepth = 0, Opacity = .35, Color = _accent };

        _clock.FontSize = 34; _clock.FontWeight = FontWeights.Normal; _clock.Foreground = Soft(.75); _clock.Effect = null;
        _clock.Margin = new Thickness(0, 2, 0, 0); _date.Margin = new Thickness(0, 24, 0, 0);
        var column = Column(HorizontalAlignment.Center, face, _date, _clock);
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
        var sunGlow = new Grid { Effect = new DropShadowEffect { BlurRadius = 80, ShadowDepth = 0, Color = second, Opacity = .9 } };
        sunGlow.Children.Add(sun);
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
        land.Children.Add(grid);
        if (_live)
            Endless(grid, OpacityProperty, new DoubleAnimation(.75, 1, TimeSpan.FromSeconds(2.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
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
        Tile(Column(HorizontalAlignment.Left, art, _musicTitle, _musicArtist), 2, 3);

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
        _back.Children.Add(new Rectangle { Fill = tone, OpacityMask = fade, Opacity = .32, IsHitTestVisible = false });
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
        _jpDate.Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 24, Color = _accent, Opacity = .8 };
        _jpDay = Vertical(30, Accent);
        _jpDay.Margin = new Thickness(0, 8, 18, 0);
        var line = new Rectangle { Width = 3, Fill = _ring, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(18, 10, 0, 10) };
        var side = new Grid();
        side.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        side.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        side.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_jpDate, 1); Grid.SetColumn(line, 2);
        side.Children.Add(_jpDay); side.Children.Add(_jpDate); side.Children.Add(line);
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
            _musicCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }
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
        var opening = _live && blur > .01;
        var drawn = await Task.Run(() => (Blurred: Cached(still, settings, accent, size, blur), Sharp: opening ? Cached(still, settings, accent, size, 0) : null));
        if (drawn.Blurred == null) return;
        _background.Source = drawn.Blurred;
        if (!_live) return;
        _sharp.Source = drawn.Sharp;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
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
    /// the clock, so the screen never shows an older picture than the desktop. The colors stay as they opened.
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
        video.Play();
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
    /// The way out once the password is right. The field lights up in the accent, its border spinning once, and the
    /// dots gather into a check mark. Then everything on the screen grows, blurs and fades, while the blurred background
    /// comes into focus as the wallpaper, so the desktop appears as if the screen were lifted off it.
    /// </summary>
    private async Task PlayUnlockAsync()
    {
        var bright = WallpaperColors.Mix(_accent, Colors.White, .35);
        Gust(1, 5);
        var outEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        var inEase = new CubicEase { EasingMode = EasingMode.EaseIn };
        Duration Ms(double ms) => TimeSpan.FromMilliseconds(ms);

        // The border turns to the accent alone, bright to deep, and spins once, quickly.
        var lit = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        lit.GradientStops.Add(new GradientStop(Colors.White, 0));
        lit.GradientStops.Add(new GradientStop(bright, .35));
        lit.GradientStops.Add(new GradientStop(_accent, 1));
        var spin = new RotateTransform(0, .5, .5);
        lit.RelativeTransform = spin;
        spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 540, Ms(900)) { EasingFunction = outEase });
        _field.BorderBrush = lit;
        _field.BorderThickness = new Thickness(Math.Max(2.5, _field.BorderThickness.Left + 1));
        // And it fills with a soft wash of the accent, which fades again.
        var wash = new SolidColorBrush(Color.FromArgb(0, bright.R, bright.G, bright.B));
        var under = _field.Background;
        var fill = new Grid();
        if (_field.Child is UIElement content) { _field.Child = null; fill.Children.Add(new Border { Background = wash, CornerRadius = _field.CornerRadius, Margin = new Thickness(-_field.Padding.Left, -_field.Padding.Top, -_field.Padding.Right, -_field.Padding.Bottom) }); fill.Children.Add(content); _field.Child = fill; }
        var flood = new ColorAnimationUsingKeyFrames { Duration = Ms(700) };
        flood.KeyFrames.Add(new EasingColorKeyFrame(Color.FromArgb(110, bright.R, bright.G, bright.B), KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160)), outEase));
        flood.KeyFrames.Add(new EasingColorKeyFrame(Color.FromArgb(40, bright.R, bright.G, bright.B), KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(700)), new SineEase()));
        wash.BeginAnimation(SolidColorBrush.ColorProperty, flood);
        _glow.Color = bright;
        _glow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(_glow.BlurRadius, 90, Ms(420)) { EasingFunction = outEase });
        _glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(_glow.Opacity, 1, Ms(260)));
        var swell = new ScaleTransform(1, 1);
        _field.RenderTransformOrigin = new Point(.5, .5);
        _field.RenderTransform = swell;
        var pulse = new DoubleAnimationUsingKeyFrames { Duration = Ms(520) };
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.06, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180)), outEase));
        pulse.KeyFrames.Add(new EasingDoubleKeyFrame(1.02, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(520)), new SineEase()));
        swell.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        swell.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);

        // The dots rush to the middle and shrink away, one after another, and a check mark pops up where they met.
        Endless(_caret, OpacityProperty, null);
        _caret.Visibility = Visibility.Collapsed;
        _placeholder.Visibility = Visibility.Collapsed;
        var dots = _dots.Children.OfType<FrameworkElement>().Where(dot => dot != _caret && dot != _placeholder).ToList();
        for (var i = 0; i < dots.Count; i++)
        {
            var dot = dots[i];
            var toMiddle = (dots.Count - 1) / 2d - i;
            var move = new TranslateTransform();
            var shrink = new ScaleTransform(1, 1);
            dot.RenderTransformOrigin = new Point(.5, .5);
            dot.RenderTransform = new TransformGroup { Children = { shrink, move } };
            var begin = TimeSpan.FromMilliseconds(Math.Abs(toMiddle) * 18);
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, toMiddle * (dot.ActualWidth + dot.Margin.Left + dot.Margin.Right), Ms(260)) { BeginTime = begin, EasingFunction = inEase });
            var gone = new DoubleAnimation(1, 0, Ms(260)) { BeginTime = begin, EasingFunction = inEase };
            shrink.BeginAnimation(ScaleTransform.ScaleXProperty, gone);
            shrink.BeginAnimation(ScaleTransform.ScaleYProperty, gone);
        }
        var check = new TextBlock
        {
            Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 30, FontWeight = FontWeights.Bold, Foreground = Kind == FieldKind.Bubble ? new SolidColorBrush(WallpaperColors.Mix(_accent, Colors.Black, .4)) : Brushes.White,
            VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(.5, .5),
            Effect = new DropShadowEffect { ShadowDepth = 0, BlurRadius = 22, Color = bright, Opacity = 1 }
        };
        var pop = new ScaleTransform(0, 0);
        check.RenderTransform = pop;
        // The check takes the dots' place, so it sits where they gathered.
        var holder = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        holder.Children.Add(check);
        if (_dots.Parent is Grid inside) inside.Children.Add(holder);
        var grow = new DoubleAnimation(0, 1, Ms(380)) { BeginTime = TimeSpan.FromMilliseconds(200), EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .6 } };
        pop.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        pop.BeginAnimation(ScaleTransform.ScaleYProperty, grow);

        // Everything else lifts away while the wallpaper comes into focus.
        await Task.Delay(380);
        var lift = new ScaleTransform(1, 1);
        _foreground.RenderTransformOrigin = new Point(.5, .5);
        _foreground.RenderTransform = lift;
        var blur = new BlurEffect { Radius = 0, RenderingBias = RenderingBias.Performance };
        _foreground.Effect = blur;
        var away = Ms(520);
        lift.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 1.08, away) { EasingFunction = inEase });
        lift.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 1.08, away) { EasingFunction = inEase });
        blur.BeginAnimation(BlurEffect.RadiusProperty, new DoubleAnimation(0, 22, away) { EasingFunction = inEase });
        _foreground.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, away) { EasingFunction = inEase });
        RevealBackground();
        await Task.Delay(560);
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
        Flash(Wrong, 900);
        Gust(0, 2);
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
        var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(380) };
        foreach (var (at, x) in new[] { (0, 0d), (60, -16d), (120, 14d), (180, -10d), (240, 7d), (300, -3d), (380, 0d) })
            shake.KeyFrames.Add(new LinearDoubleKeyFrame(x, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(at))));
        _field.RenderTransform.BeginAnimation(TranslateTransform.XProperty, shake);
        _password.Focus();
    }
}
