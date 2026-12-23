using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WallpaperProfiles.Engine;
using Point = System.Windows.Point;
using Panel = System.Windows.Controls.Panel;
using Size = System.Windows.Size;
using FontFamily = System.Windows.Media.FontFamily;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Cursors = System.Windows.Input.Cursors;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;

namespace WallpaperProfiles.UI;

/// <summary>A slider drawn as a rounded track that fills with the accent, with a knob that grows under the pointer.</summary>
internal sealed class PillSlider : FrameworkElement
{
    private double _value, _shown, _hover;
    private bool _dragging;
    public Brush Fill { get; set; } = Brushes.White;
    public Brush Track { get; set; } = Brushes.Gray;
    public Brush Knob { get; set; } = Brushes.White;
    public bool Dragging => _dragging;

    /// <summary>While dragging or scrolling, with the new value from 0 to 1.</summary>
    public event Action<double>? Changed;

    public PillSlider() { Height = 24; Cursor = Cursors.Hand; Focusable = false; }

    public double Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (_dragging || Math.Abs(value - _value) < .001) return;
            _value = value;
            if (!IsLoaded) { _shown = value; InvalidateVisual(); return; }
            Ease();
        }
    }

    private DateTime _easeStart;
    private double _easeFrom;

    private void Ease()
    {
        _easeFrom = _shown; _easeStart = DateTime.UtcNow;
        CompositionTarget.Rendering -= Step;
        CompositionTarget.Rendering += Step;
    }

    private void Step(object? sender, EventArgs e)
    {
        var t = Math.Min(1, (DateTime.UtcNow - _easeStart).TotalMilliseconds / 260);
        var eased = 1 - Math.Pow(1 - t, 4);
        _shown = _easeFrom + (_value - _easeFrom) * eased;
        var target = IsMouseOver || _dragging ? 1 : 0;
        _hover += (target - _hover) * .25;
        InvalidateVisual();
        if (t >= 1 && Math.Abs(_hover - target) < .01) { _hover = target; CompositionTarget.Rendering -= Step; InvalidateVisual(); }
    }

    protected override void OnRender(DrawingContext context)
    {
        double width = ActualWidth, middle = ActualHeight / 2, track = 6 + 2 * _hover;
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        context.DrawRoundedRectangle(Track, null, new Rect(0, middle - track / 2, width, track), track / 2, track / 2);
        var x = 8 + (width - 16) * _shown;
        context.DrawRoundedRectangle(Fill, null, new Rect(0, middle - track / 2, Math.Max(track, x), track), track / 2, track / 2);
        var knob = 6 + 2.5 * _hover;
        context.DrawEllipse(Knob, new Pen(Fill, 2), new Point(x, middle), knob, knob);
    }

    private void Take(Point at)
    {
        _value = _shown = Math.Clamp((at.X - 8) / Math.Max(1, ActualWidth - 16), 0, 1);
        InvalidateVisual();
        Changed?.Invoke(_value);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { _dragging = true; CaptureMouse(); Take(e.GetPosition(this)); Ease(); e.Handled = true; }
    protected override void OnMouseMove(MouseEventArgs e) { if (_dragging) Take(e.GetPosition(this)); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { _dragging = false; ReleaseMouseCapture(); Ease(); e.Handled = true; }
    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); Ease(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); Ease(); }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        _value = _shown = Math.Clamp(_value + (e.Delta > 0 ? .02 : -.02), 0, 1);
        InvalidateVisual();
        Changed?.Invoke(_value);
        e.Handled = true;
    }
}

/// <summary>Shared look for the bar's sound and system panels.</summary>
internal abstract class BarPanel : Border
{
    protected static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    protected readonly Brush TextBrush, AccentBrush, InkBrush, Faint, Faintest;
    protected readonly Color AccentColor;

    protected BarPanel(Brush text, Brush accent, Brush ink)
    {
        (TextBrush, AccentBrush, InkBrush) = (text, accent, ink);
        AccentColor = accent is SolidColorBrush { Color: var a } ? a : Colors.SkyBlue;
        var t = text is SolidColorBrush { Color: var c } ? c : Colors.White;
        Faint = Frozen(Color.FromArgb(46, t.R, t.G, t.B));
        Faintest = Frozen(Color.FromArgb(22, t.R, t.G, t.B));
    }

    protected PillSlider Slider() => new() { Fill = AccentBrush, Track = Faint, Knob = TextBrush, VerticalAlignment = VerticalAlignment.Center };

    protected TextBlock Glyph(string glyph, double size, Brush? color = null) =>
        new() { Text = glyph, FontFamily = Icons, FontSize = size, Foreground = color ?? TextBrush, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    /// <summary>A round button that eases its fill between on and off.</summary>
    protected Border Round(string glyph, double size, string tip, Action click)
    {
        var button = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Cursor = Cursors.Hand, ToolTip = tip,
            Background = new SolidColorBrush(((SolidColorBrush)Faint).Color), Child = Glyph(glyph, size * .38)
        };
        AutomationProperties.SetName(button, tip);
        button.MouseLeftButtonUp += (_, _) => click();
        return button;
    }

    protected void Light(Border button, bool on, Brush? onFill = null)
    {
        var fill = on ? ((SolidColorBrush)(onFill ?? AccentBrush)).Color : ((SolidColorBrush)Faint).Color;
        if (button.Background is SolidColorBrush { IsFrozen: false } brush)
        {
            // Eased once on screen; set straight away before, so it opens as it is.
            if (button.IsLoaded) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(fill, TimeSpan.FromMilliseconds(200)));
            else { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = fill; }
        }
        foreach (var text in Within<TextBlock>(button)) text.Foreground = on ? InkBrush : TextBrush;
    }

    protected static IEnumerable<T> Within<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is Border { Child: { } child }) { if (child is T found) yield return found; foreach (var deeper in Within<T>(child)) yield return deeper; }
        if (parent is Panel panel)
            foreach (UIElement item in panel.Children) { if (item is T found) yield return found; foreach (var deeper in Within<T>(item)) yield return deeper; }
    }

    protected static string Percent(float volume) => $"{Math.Round(volume * 100)}%";

    protected static Brush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }

    protected static TextBlock Words(string text, double size, bool bold = false, double opacity = 1) =>
        new() { Text = text, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Opacity = opacity, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
}

/// <summary>
/// The volume panel, after serpantinum's: the device in use with a big level and a mute button, its slider,
/// and tabs for the playback devices, the recording devices and the apps that are playing, each with a slider of its own.
/// </summary>
internal sealed class VolumePanel : BarPanel
{
    public const double PanelWidth = 470, PanelHeight = 540;
    private readonly Func<AudioState> _read;
    private readonly Action<double> _volumeChanged;
    private readonly TextBlock _name = Words("", 15, true), _about = Words("", 11, false, .65), _level = new() { FontSize = 30, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _mute;
    private readonly PillSlider _main;
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 10) };
    private readonly StackPanel _rows = new();
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, (PillSlider Slider, TextBlock Level, Border? Mute)> _parts = new();
    private AudioState _state = AudioState.Empty;
    private string _tab = "Outputs";
    private string _shape = "";

    internal AudioState State => _state;
    internal string Tab { get => _tab; set { _tab = value; _shape = ""; Show(_state); } }

    /// <summary>Whether the devices and apps have been read in full yet, rather than only the device in use.</summary>
    private bool _full;
    private bool _reading, _again;

    /// <param name="first">What to show at once, such as the device in use alone, which Windows gives quickly. Everything else is
    /// then read away from the bar, as listing all the devices and apps takes Windows a second or two. Without it, it is read now.</param>
    public VolumePanel(Func<AudioState> read, Brush text, Brush accent, Brush ink, Action<double> volumeChanged, AudioState? first = null) : base(text, accent, ink)
    {
        (_read, _volumeChanged) = (read, volumeChanged);
        AutomationProperties.SetAutomationId(this, "VolumePanel");
        _mute = Round("", 54, "Mute or unmute", () => { if (_state.Output is { } output) { AudioMixer.SetDevice(output.Id, muted: !output.Muted); Reload(); } });
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 10, 0) };
        names.Children.Add(_name); names.Children.Add(_about);
        var head = new DockPanel();
        DockPanel.SetDock(_mute, Dock.Left); DockPanel.SetDock(_level, Dock.Right);
        head.Children.Add(_mute); head.Children.Add(_level); head.Children.Add(names);
        _main = Slider();
        _main.Margin = new Thickness(0, 16, 0, 0);
        _main.Height = 28;
        _main.Changed += value =>
        {
            if (_state.Output is not { } output) return;
            AudioMixer.SetDevice(output.Id, (float)value, muted: false);
            _level.Text = $"{Math.Round(value * 100)}%";
            _volumeChanged(value);
        };
        foreach (var tab in new[] { "Outputs", "Inputs", "Apps" })
        {
            var pill = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 6, 0), Cursor = Cursors.Hand, Background = new SolidColorBrush(Colors.Transparent), Child = Words(tab, 12, true), Tag = tab };
            AutomationProperties.SetName(pill, tab);
            pill.MouseLeftButtonUp += (_, _) => Tab = tab;
            _tabs.Children.Add(pill);
        }
        var stack = new StackPanel();
        stack.Children.Add(head); stack.Children.Add(_main); stack.Children.Add(_tabs);
        stack.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, MaxHeight = PanelHeight - 32 - 190 });
        Child = stack;
        _refresh.Tick += (_, _) => { if (!_parts.Values.Any(part => part.Slider.Dragging) && !_main.Dragging) Reload(); };
        Loaded += (_, _) => _refresh.Start();
        Unloaded += (_, _) => _refresh.Stop();
        if (first == null) { _full = true; Show(read()); return; }
        Show(first);
        Reload();
    }

    /// <summary>Reads the devices and apps away from the bar's thread, which would otherwise stop for as long as Windows takes.</summary>
    private async void Reload()
    {
        if (_reading) { _again = true; return; }
        _reading = true;
        try
        {
            do
            {
                _again = false;
                var state = await Task.Run(_read);
                _full = true;
                Show(state);
            } while (_again);
        }
        catch (Exception ex) { WallpaperProfiles.Infrastructure.Logger.Warn("The volume mixer could not be read: " + ex.Message); }
        finally { _reading = false; }
    }

    internal void Show(AudioState state)
    {
        _state = state;
        var output = state.Output;
        _name.Text = output?.Name ?? "No playback device";
        _about.Text = output?.About ?? "";
        _level.Text = output == null ? "" : output.Muted ? "Muted" : Percent(output.Volume);
        _main.Value = output?.Volume ?? 0;
        Light(_mute, output is { Muted: false });
        ((TextBlock)_mute.Child).Text = output is { Muted: true } ? "" : output?.Volume < .34 ? "" : output?.Volume < .67 ? "" : "";
        foreach (Border pill in _tabs.Children) Light(pill, (string)pill.Tag == _tab);

        var parts = _tab switch { "Inputs" => state.Inputs, "Apps" => state.Apps, _ => state.Outputs };
        var shape = _full ? _tab + "|" + string.Join("|", parts.Select(part => part.Id + part.Default)) : "reading";
        if (shape != _shape)
        {
            _shape = shape;
            _rows.Children.Clear(); _parts.Clear();
            if (!_full) { _rows.Children.Add(new TextBlock { Text = "Reading your devices and apps…", Opacity = .6, FontSize = 12, Margin = new Thickness(4, 10, 0, 0) }); return; }
            if (parts.Count == 0)
                _rows.Children.Add(new TextBlock { Text = _tab == "Apps" ? "No app is playing sound." : "No devices.", Opacity = .6, FontSize = 12, Margin = new Thickness(4, 10, 0, 0) });
            foreach (var part in parts) _rows.Children.Add(Row(part));
        }
        foreach (var part in parts)
            if (_parts.TryGetValue(part.Id, out var shown))
            {
                shown.Slider.Value = part.Volume;
                shown.Level.Text = part.Muted ? "Muted" : Percent(part.Volume);
                if (shown.Mute != null) ((TextBlock)shown.Mute.Child).Text = part.Muted ? "" : "";
            }
    }

    private FrameworkElement Row(AudioPart part)
    {
        var app = _tab == "Apps";
        var input = _tab == "Inputs";
        var row = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 6), Background = part.Default ? Frozen(Color.FromArgb(40, AccentColor.R, AccentColor.G, AccentColor.B)) : Faintest };
        var top = new DockPanel();
        var level = new TextBlock { Text = part.Muted ? "Muted" : Percent(part.Volume), FontSize = 12, FontWeight = FontWeights.SemiBold, Opacity = .8, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(level, Dock.Right);
        Border? mute = null;
        if (app)
        {
            mute = Round(part.Muted ? "" : "", 26, "Mute or unmute this app", () => { AudioMixer.SetApp(part.Id, muted: !(_state.Apps.FirstOrDefault(found => found.Id == part.Id)?.Muted ?? false)); Reload(); });
            mute.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(mute, Dock.Right);
            top.Children.Add(mute);
        }
        top.Children.Add(level);
        var icon = Glyph(app ? "" : input ? "" : "", 15, part.Default ? AccentBrush : null);
        icon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(icon, Dock.Left);
        top.Children.Add(icon);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Words(part.Name, 12.5, true));
        var under = part.Default ? (input ? "Recording from this" : "Playing through this") : part.About;
        if (under.Length > 0) names.Children.Add(Words(under, 10.5, false, .6));
        top.Children.Add(names);
        if (!app && !part.Default)
        {
            // A device that is not in use becomes the one in use with a click on its name.
            names.Cursor = Cursors.Hand;
            names.ToolTip = input ? "Click to record from this" : "Click to play through this";
            names.Background = Brushes.Transparent;
            names.MouseLeftButtonUp += (_, _) => { AudioMixer.MakeDefault(part.Id); _shape = ""; Reload(); };
        }
        var slider = Slider();
        slider.Margin = new Thickness(25, 4, 0, 0);
        slider.Value = part.Volume;
        slider.Changed += value =>
        {
            if (app) AudioMixer.SetApp(part.Id, (float)value, muted: false); else AudioMixer.SetDevice(part.Id, (float)value, muted: false);
            level.Text = Percent((float)value);
            if (part.Default && !input) { _main.Value = value; _level.Text = Percent((float)value); _volumeChanged(value); }
        };
        _parts[part.Id] = (slider, level, mute);
        var stack = new StackPanel();
        stack.Children.Add(top); stack.Children.Add(slider);
        row.Child = stack;
        AutomationProperties.SetName(row, part.Name);
        return row;
    }
}

/// <summary>A switch on the system panel.</summary>
/// <param name="More">Opens the switch's own panel, such as the Wi-Fi networks, from the arrow at its side; null when it has none.</param>
internal sealed record QuickToggle(string Name, string Glyph, Func<bool> IsOn, Func<Task> Toggle, Action? More = null);

/// <summary>
/// The system panel, after serpantinum's: sliders for the volume and the screen, quick switches, and the power buttons.
/// Restarting, shutting down and signing out ask for a second click.
/// </summary>
internal sealed class SystemPanel : BarPanel
{
    public const double PanelWidth = 440, PanelHeight = 430;
    private readonly Func<AudioState> _read;
    private readonly IReadOnlyList<QuickToggle> _toggles;
    private readonly List<(Border Tile, QuickToggle Toggle, TextBlock State)> _tiles = new();
    private readonly PillSlider _volume;
    private readonly PillSlider? _brightness;
    private readonly TextBlock _volumeLevel = Words("", 12, true), _brightLevel = Words("", 12, true);
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private Border? _armed;
    private readonly DispatcherTimer _disarm = new() { Interval = TimeSpan.FromSeconds(3) };
    private int _brightTarget = -1;

    internal IReadOnlyList<QuickToggle> Toggles => _toggles;

    public SystemPanel(string summary, Func<AudioState> read, int? brightness, IReadOnlyList<QuickToggle> toggles, Brush text, Brush accent, Brush ink,
        Action<double> volumeChanged, Action<SystemControls.Power> power) : base(text, accent, ink)
    {
        (_read, _toggles) = (read, toggles);
        AutomationProperties.SetAutomationId(this, "SystemPanel");
        var stack = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var detail = Words(summary, 11, false, .65);
        DockPanel.SetDock(detail, Dock.Right);
        head.Children.Add(detail); head.Children.Add(Words("System", 15, true));
        stack.Children.Add(head);

        _volume = Slider();
        _volume.Changed += value =>
        {
            if (_read().Output is { } output) AudioMixer.SetDevice(output.Id, (float)value, muted: false);
            _volumeLevel.Text = $"{Math.Round(value * 100)}%";
            volumeChanged(value);
        };
        stack.Children.Add(SliderRow("", "Volume", _volume, _volumeLevel));
        if (brightness is { } bright)
        {
            _brightness = Slider();
            _brightness.Value = bright / 100.0; _brightLevel.Text = $"{bright}%";
            // The screen changes once the slider rests, as asking Windows for every step would lag behind.
            _settle.Tick += (_, _) => { _settle.Stop(); if (_brightTarget >= 0) { var level = _brightTarget; _ = Task.Run(() => SystemControls.SetBrightness(level)); } };
            _brightness.Changed += value => { _brightTarget = (int)Math.Round(value * 100); _brightLevel.Text = $"{_brightTarget}%"; _settle.Stop(); _settle.Start(); };
            stack.Children.Add(SliderRow("", "Brightness", _brightness, _brightLevel));
        }

        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 12, 0, 6) };
        foreach (var toggle in toggles)
        {
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            words.Children.Add(Words(toggle.Name, 12, true));
            words.Children.Add(Words("", 10, false, .7));
            var row = new DockPanel { LastChildFill = true };
            if (toggle.More is { } more)
            {
                // The arrow opens the switch's own panel; the rest of the tile turns it on or off.
                var arrow = new Border { Width = 26, Height = 40, CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                    Child = Glyph("", 11), ToolTip = $"{toggle.Name} settings", VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(arrow, toggle.Name + " more");
                arrow.MouseEnter += (_, _) => arrow.Background = Faintest;
                arrow.MouseLeave += (_, _) => arrow.Background = Brushes.Transparent;
                arrow.MouseLeftButtonUp += (_, e) => { e.Handled = true; more(); };
                DockPanel.SetDock(arrow, Dock.Right);
                row.Children.Add(arrow);
            }
            var icon = Glyph(toggle.Glyph, 17);
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon); row.Children.Add(words);
            var tile = new Border
            {
                Height = 58, CornerRadius = new CornerRadius(18), Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(14, 0, toggle.More != null ? 4 : 8, 0), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(((SolidColorBrush)Faint).Color), Child = row, ToolTip = $"Turn {toggle.Name} on or off"
            };
            AutomationProperties.SetName(tile, toggle.Name);
            tile.MouseLeftButtonUp += async (_, _) => { await toggle.Toggle(); await Task.Delay(500); ShowToggles(); };
            _tiles.Add((tile, toggle, (TextBlock)words.Children[1]));
            grid.Children.Add(tile);
        }
        stack.Children.Add(grid);

        var buttons = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5, Margin = new Thickness(0, 8, 0, 0) };
        var danger = Frozen(Color.FromRgb(232, 106, 98));
        foreach (var (glyph, name, action, confirm) in new (string, string, SystemControls.Power, bool)[]
        {
            ("", "Lock", SystemControls.Power.Lock, false), ("", "Sleep", SystemControls.Power.Sleep, false),
            ("", "Sign out", SystemControls.Power.SignOut, true), ("", "Restart", SystemControls.Power.Restart, true),
            ("", "Shut down", SystemControls.Power.ShutDown, true)
        })
        {
            var label = Words(name, 10.5, false, .75);
            label.HorizontalAlignment = HorizontalAlignment.Center; label.Margin = new Thickness(0, 6, 0, 0);
            Border button = null!;
            button = Round(glyph, 50, name, () =>
            {
                if (confirm && _armed != button)
                {
                    // A second click within three seconds does it.
                    if (_armed != null) Disarm();
                    _armed = button; Light(button, true, danger); label.Text = "Again?"; label.Opacity = 1;
                    _disarm.Stop(); _disarm.Start();
                    return;
                }
                Disarm();
                power(action);
            });
            button.Tag = (label, name);
            var column = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            column.Children.Add(button); column.Children.Add(label);
            buttons.Children.Add(column);
        }
        _disarm.Tick += (_, _) => Disarm();
        stack.Children.Add(buttons);
        Child = stack;
        _refresh.Tick += (_, _) => { ShowVolume(); ShowToggles(); };
        Loaded += (_, _) => _refresh.Start();
        Unloaded += (_, _) => { _refresh.Stop(); _disarm.Stop(); _settle.Stop(); };
        ShowVolume(); ShowToggles();
    }

    private void Disarm()
    {
        _disarm.Stop();
        if (_armed is { Tag: (TextBlock label, string name) } armed) { Light(armed, false); label.Text = name; label.Opacity = .75; }
        _armed = null;
    }

    private FrameworkElement SliderRow(string glyph, string name, PillSlider slider, TextBlock level)
    {
        var row = new DockPanel { Margin = new Thickness(0, 4, 0, 8) };
        var icon = Glyph(glyph, 16); icon.Width = 26; icon.ToolTip = name;
        level.Width = 42; level.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(level, Dock.Right);
        slider.Margin = new Thickness(8, 0, 8, 0);
        row.Children.Add(icon); row.Children.Add(level); row.Children.Add(slider);
        AutomationProperties.SetName(slider, name);
        return row;
    }

    private void ShowVolume()
    {
        if (_volume.Dragging) return;
        var output = _read().Output;
        _volume.Value = output?.Volume ?? 0;
        _volumeLevel.Text = output == null ? "" : output.Muted ? "Muted" : Percent(output.Volume);
    }

    internal void ShowToggles()
    {
        foreach (var (tile, toggle, state) in _tiles)
        {
            var on = toggle.IsOn();
            Light(tile, on);
            state.Text = on ? "On" : "Off";
        }
    }
}
