using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using WallpaperProfiles.Engine;
using Point = System.Windows.Point;
using FontFamily = System.Windows.Media.FontFamily;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace WallpaperProfiles.UI;

/// <summary>What the core in the middle of an orbit panel shows, and what a click on it does.</summary>
internal sealed record OrbitCore(string Glyph, string Name, string State, bool Filled, bool On, string HoverGlyph, string HoverState, Action? Click);

/// <summary>A card that circles the core.</summary>
internal sealed record OrbitCard(string Name, string Glyph, string Status, bool Filled, string Tip, Action? Click);

/// <summary>
/// After serpantinum's network panel: a round core in the middle that shows what is connected, with cards that pop out
/// from behind it one after another and slowly circle it, and drift away and fade when the radio goes off.
/// </summary>
internal class OrbitPanel : Canvas
{
    public const double PanelWidth = 640, PanelHeight = 420;
    protected const double CoreSize = 150, CardWidth = 168, CardHeight = 44, MaxCards = 8;
    protected static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    protected readonly Brush Text, Accent, Ink;
    protected readonly Color AccentColor, TextColor;
    protected readonly bool Moves;

    private readonly Border _core;
    private readonly SolidColorBrush _coreFill = new(), _coreRing = new();
    private readonly TextBlock _coreIcon = new() { FontFamily = Icons, FontSize = 34, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _coreName = new() { FontSize = 13, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = CoreSize - 28, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _coreState = new() { FontSize = 10, FontWeight = FontWeights.Bold, Opacity = .75, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = CoreSize - 24, Margin = new Thickness(0, 2, 0, 0) };
    private readonly ScaleTransform _coreScale = new();
    private readonly TranslateTransform _coreShift = new();
    private readonly System.Windows.Shapes.Ellipse[] _ripples = new System.Windows.Shapes.Ellipse[3];
    private readonly ScaleTransform[] _rippleSizes = new ScaleTransform[3];
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _note = new() { FontSize = 11, Opacity = .7, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Width = PanelWidth - 80 };
    private readonly List<Card> _cards = new();
    private OrbitCore? _shown;
    private DateTime _started = DateTime.UtcNow, _last = DateTime.UtcNow;
    private double _angle, _coreHover, _drift, _pulse = -1;
    private DateTime? _popped, _shaken;
    private bool _rendering;

    private sealed class Card
    {
        public required Border Frame { get; init; }
        public required OrbitCard Item { get; init; }
        public readonly TranslateTransform Move = new();
        public readonly ScaleTransform Size = new(0, 0);
        public double Delay, Hover, Pull, PullTo;
    }

    internal IReadOnlyList<OrbitCard> Cards => _cards.Select(card => card.Item).ToList();

    protected OrbitPanel(string title, Brush text, Brush accent, Brush ink, bool moves)
    {
        (Text, Accent, Ink, Moves) = (text, accent, ink, moves);
        AccentColor = accent is SolidColorBrush { Color: var a } ? a : Colors.SkyBlue;
        TextColor = text is SolidColorBrush { Color: var t } ? t : Colors.White;
        Width = PanelWidth; Height = PanelHeight; ClipToBounds = true;
        Background = Brushes.Transparent;

        // A faint orbit for the cards to follow.
        var orbit = new System.Windows.Shapes.Ellipse
        {
            Width = 2 * 215, Height = 2 * 140, Stroke = Frozen(Color.FromArgb(28, TextColor.R, TextColor.G, TextColor.B)), StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 2, 5 }, IsHitTestVisible = false
        };
        Place(orbit, PanelWidth / 2 - 215, PanelHeight / 2 - 140);

        var inside = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        inside.Children.Add(_coreIcon); inside.Children.Add(_coreName); inside.Children.Add(_coreState);
        _core = new Border
        {
            Width = CoreSize, Height = CoreSize, CornerRadius = new CornerRadius(CoreSize / 2), Background = _coreFill, BorderBrush = _coreRing,
            BorderThickness = new Thickness(2), Child = inside, RenderTransform = new TransformGroup { Children = { _coreScale, _coreShift } }, RenderTransformOrigin = new Point(.5, .5)
        };
        // Rings that ripple out of the core while it connects, and once more when it has.
        for (var i = 0; i < _ripples.Length; i++)
        {
            _rippleSizes[i] = new ScaleTransform();
            _ripples[i] = new System.Windows.Shapes.Ellipse
            {
                Width = CoreSize, Height = CoreSize, Stroke = Accent, StrokeThickness = 2, Opacity = 0, IsHitTestVisible = false,
                RenderTransform = _rippleSizes[i], RenderTransformOrigin = new Point(.5, .5)
            };
            Place(_ripples[i], PanelWidth / 2 - CoreSize / 2, PanelHeight / 2 - CoreSize / 2);
        }
        AutomationProperties.SetAutomationId(_core, "OrbitCore");
        _core.MouseLeftButtonUp += (_, _) => _shown?.Click?.Invoke();
        _core.MouseEnter += (_, _) => ShowCore();
        _core.MouseLeave += (_, _) => ShowCore();
        Place(_core, PanelWidth / 2 - CoreSize / 2, PanelHeight / 2 - CoreSize / 2);

        Place(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold }, 18, 14);
        _buttons.Loaded += (_, _) => SetLeft(_buttons, PanelWidth - 14 - _buttons.ActualWidth);
        _buttons.SizeChanged += (_, _) => SetLeft(_buttons, PanelWidth - 14 - _buttons.ActualWidth);
        Place(_buttons, PanelWidth - 200, 12);
        Place(_note, 40, PanelHeight - 34);

        Loaded += (_, _) => { if (Moves && !_rendering) { _rendering = true; CompositionTarget.Rendering += Frame; } };
        Unloaded += (_, _) => { if (_rendering) { _rendering = false; CompositionTarget.Rendering -= Frame; } };
    }

    /// <summary>A small button at the top right, such as Settings.</summary>
    protected Border AddButton(string glyph, string label, string tip, Action click)
    {
        var button = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 5, 12, 5), Margin = new Thickness(6, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = tip,
            Background = Frozen(Color.FromArgb(34, TextColor.R, TextColor.G, TextColor.B)),
            Child = Row(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) },
                new TextBlock { Text = label, FontSize = 11, VerticalAlignment = VerticalAlignment.Center })
        };
        AutomationProperties.SetName(button, label);
        button.MouseLeftButtonUp += (_, _) => click();
        _buttons.Children.Add(button);
        return button;
    }

    protected static void Relabel(Border button, string glyph, string label)
    {
        if (button.Child is StackPanel { Children: [TextBlock icon, TextBlock words] }) { icon.Text = glyph; words.Text = label; }
        AutomationProperties.SetName(button, label);
    }

    /// <summary>A line under the orbit, for what the panel cannot show.</summary>
    protected void Note(string text) => _note.Text = text;

    protected void SetCore(OrbitCore core) { _shown = core; ShowCore(); }

    private void ShowCore()
    {
        if (_shown is not { } core) return;
        var hovered = _core.IsMouseOver && core.Click != null;
        _core.Cursor = core.Click != null ? Cursors.Hand : null;
        Color fill = core.Filled ? AccentColor : core.On ? Color.FromArgb(46, AccentColor.R, AccentColor.G, AccentColor.B) : Color.FromArgb(26, TextColor.R, TextColor.G, TextColor.B);
        Color ring = core.On ? Color.FromArgb(core.Filled ? (byte)0 : (byte)200, AccentColor.R, AccentColor.G, AccentColor.B) : Color.FromArgb(60, TextColor.R, TextColor.G, TextColor.B);
        Ease(_coreFill, fill); Ease(_coreRing, ring);
        _coreIcon.Foreground = _coreName.Foreground = _coreState.Foreground = core.Filled ? Ink : Text;
        // Under the pointer, the core says what a click will do.
        _coreIcon.Text = hovered ? core.HoverGlyph : core.Glyph;
        _coreIcon.Opacity = core.On || hovered ? 1 : .6;
        _coreName.Text = core.Name;
        _coreState.Text = hovered ? core.HoverState : core.State;
    }

    private void Ease(SolidColorBrush brush, Color to)
    {
        if (brush.Color == to) return;
        if (Moves && IsLoaded) brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(250)));
        else { brush.BeginAnimation(SolidColorBrush.ColorProperty, null); brush.Color = to; }
    }

    /// <summary>Rings ripple out of the core until <see cref="Settle"/>, and the card being connected glides into it.</summary>
    protected void Connecting(string? card)
    {
        if (!Moves) return;
        if (_pulse < 0) _pulse = 0;
        foreach (var each in _cards) each.PullTo = each.Item.Name == card ? 1 : 0;
    }

    /// <summary>Ends <see cref="Connecting"/>: the core pops when it worked, or shakes and lets the card go back when it did not.</summary>
    protected void Settle(bool worked)
    {
        _pulse = -1;
        foreach (var card in _cards) card.PullTo = 0;
        if (!Moves) return;
        if (worked) _popped = DateTime.UtcNow; else _shaken = DateTime.UtcNow;
    }

    /// <summary>Puts new cards around the core; they pop out again, one after another.</summary>
    protected void SetCards(IEnumerable<OrbitCard> items)
    {
        foreach (var card in _cards) Children.Remove(card.Frame);
        _cards.Clear();
        _started = DateTime.UtcNow; _drift = 0;
        foreach (var item in items.Take((int)MaxCards))
        {
            var ink = item.Filled ? Ink : Text;
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = item.Name, FontSize = 12, FontWeight = FontWeights.Bold, Foreground = ink, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = CardWidth - 56 });
            words.Children.Add(new TextBlock { Text = item.Status, FontSize = 10, Foreground = ink, Opacity = .7 });
            var frame = new Border
            {
                Width = CardWidth, Height = CardHeight, CornerRadius = new CornerRadius(CardHeight / 2), Cursor = item.Click != null ? Cursors.Hand : null,
                Background = item.Filled ? Accent : Frozen(Color.FromArgb(40, TextColor.R, TextColor.G, TextColor.B)),
                BorderBrush = Frozen(Color.FromArgb(item.Filled ? (byte)0 : (byte)50, TextColor.R, TextColor.G, TextColor.B)), BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 0, 12, 0), RenderTransformOrigin = new Point(.5, .5), ToolTip = item.Tip,
                Child = Row(new TextBlock { Text = item.Glyph, FontFamily = Icons, FontSize = 17, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) }, words)
            };
            AutomationProperties.SetName(frame, item.Name);
            var card = new Card { Frame = frame, Item = item, Delay = .04 + _cards.Count * .03 };
            frame.RenderTransform = new TransformGroup { Children = { card.Size, card.Move } };
            if (item.Click != null) frame.MouseLeftButtonUp += (_, _) => item.Click();
            _cards.Add(card);
            // Under the core, so they come out from behind it.
            SetLeft(frame, 0); SetTop(frame, 0); Children.Insert(Children.IndexOf(_core), frame);
        }
        if (!Moves) Position(1, 1);
    }

    /// <summary>The cards drift out and fade, as the radio goes quiet.</summary>
    protected void ClearCards()
    {
        if (!Moves || _cards.Count == 0) { foreach (var card in _cards) Children.Remove(card.Frame); _cards.Clear(); return; }
        _drift = 1;
    }

    private void Frame(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        var step = Math.Clamp((now - _last).TotalSeconds, 0, .05);
        _last = now;
        _angle += step * .09;
        var follow = 1 - Math.Exp(-step * 14);
        _coreHover += ((_core.IsMouseOver && _shown?.Click != null ? 1 : 0) - _coreHover) * follow;
        var pop = 0.0;
        if (_popped is { } popped)
        {
            var t = (now - popped).TotalSeconds;
            if (t > 1.2) _popped = null;
            else pop = .16 * Math.Exp(-t * 5) * Math.Cos(t * 16);
        }
        // While connecting the core breathes, in time with the rings.
        var breathe = _pulse >= 0 ? .03 * Math.Sin(_pulse * Math.PI * 2) : 0;
        _coreScale.ScaleX = _coreScale.ScaleY = 1 + .035 * _coreHover + pop + breathe;
        _coreShift.X = 0;
        if (_shaken is { } shaken)
        {
            var t = (now - shaken).TotalSeconds;
            if (t > .7) _shaken = null;
            else _coreShift.X = 9 * Math.Exp(-t * 7) * Math.Sin(t * 42);
        }
        Ripple(step, now);
        foreach (var card in _cards) card.Pull += (card.PullTo - card.Pull) * (1 - Math.Exp(-step * (card.PullTo > card.Pull ? 7 : 5)));
        foreach (var card in _cards) card.Hover += ((card.Frame.IsMouseOver && card.Item.Click != null ? 1 : 0) - card.Hover) * follow;
        if (_drift > 0)
        {
            _drift = Math.Min(2, _drift + step * 2.5);
            if (_drift >= 2) { foreach (var card in _cards) Children.Remove(card.Frame); _cards.Clear(); _drift = 0; }
        }
        Position((now - _started).TotalSeconds, -1);
    }

    private void Ripple(double step, DateTime now)
    {
        if (_pulse >= 0) _pulse += step / 1.4;
        for (var i = 0; i < _ripples.Length; i++)
        {
            double phase, strength;
            if (_pulse >= 0) { phase = (_pulse + i / (double)_ripples.Length) % 1; strength = Math.Min(1, _pulse * 3); }
            else if (_popped is { } popped && i == 0) { phase = Math.Min(1, (now - popped).TotalSeconds / .8); strength = 1.4; }
            else { _ripples[i].Opacity = 0; continue; }
            var eased = 1 - (1 - phase) * (1 - phase);
            _rippleSizes[i].ScaleX = _rippleSizes[i].ScaleY = 1 + eased * 1.1;
            _ripples[i].Opacity = (1 - phase) * .55 * strength;
        }
    }

    /// <summary>Puts each card on its orbit, popped out as far as its entry has come.</summary>
    private void Position(double since, double fixedEntry)
    {
        var count = Math.Max(1, _cards.Count);
        for (var i = 0; i < _cards.Count; i++)
        {
            var card = _cards[i];
            var entry = fixedEntry >= 0 ? fixedEntry : Back(Math.Clamp((since - card.Delay) / .6, 0, 1));
            var ring = i % 2 * 18;
            var away = _drift > 0 ? (_drift - 1) * 40 : 0;
            double rx = (197 + ring + away) * entry, ry = (122 + ring + away) * entry;
            var angle = (Moves ? _angle : 0) + i / (double)count * Math.PI * 2 - Math.PI / 2;
            // A card being connected is drawn into the core, shrinking and fading as it goes.
            var keep = 1 - card.Pull;
            card.Move.X = PanelWidth / 2 - CardWidth / 2 + Math.Cos(angle) * rx * keep;
            card.Move.Y = PanelHeight / 2 - CardHeight / 2 + Math.Sin(angle) * ry * keep;
            card.Size.ScaleX = card.Size.ScaleY = Math.Max(0, entry) * (1 + .05 * card.Hover) * (1 - .55 * card.Pull);
            card.Frame.Opacity = (_drift > 0 ? Math.Max(0, 2 - _drift) : Math.Clamp(entry * 2, 0, 1)) * (1 - .9 * card.Pull);
        }
    }

    private static double Back(double t)
    {
        const double over = 1.3;
        var u = t - 1;
        return 1 + (over + 1) * u * u * u + over * u * u;
    }

    private void Place(UIElement element, double x, double y) { SetLeft(element, x); SetTop(element, y); Children.Add(element); }

    protected static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }

    protected static Brush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }
}

/// <summary>Bluetooth from the bar: what is connected in the core, which turns Bluetooth on and off, and the paired devices around it.</summary>
internal sealed class BluetoothPanel : OrbitPanel
{
    private readonly Action _togglePower, _openSettings;
    private readonly Func<Task<IReadOnlyList<PairedDevice>>> _load;
    private readonly Func<string, bool, Task<string?>>? _connect;
    private ConnectionSnapshot? _state;
    private bool? _wasOn;
    private bool _busy;

    internal IReadOnlyList<string> Shown => Cards.Select(card => card.Name).ToList();

    public BluetoothPanel(ConnectionSnapshot? state, Brush text, Brush accent, Brush ink, bool moves, Action togglePower, Action openSettings,
        Func<Task<IReadOnlyList<PairedDevice>>> load, Func<string, bool, Task<string?>>? connect = null) : base("Bluetooth", text, accent, ink, moves)
    {
        (_togglePower, _openSettings, _load, _connect) = (togglePower, openSettings, load, connect);
        AutomationProperties.SetAutomationId(this, "BluetoothPanel");
        AddButton("", "Settings", "Open Bluetooth settings", openSettings);
        Update(state);
    }

    public static string Glyph(DeviceKind kind) => kind switch
    {
        DeviceKind.Headphones => "", DeviceKind.Speaker => "", DeviceKind.Phone => "",
        DeviceKind.Mouse => "", DeviceKind.Keyboard => "", DeviceKind.Controller => "", _ => ""
    };

    /// <summary>Shows Bluetooth as it is now, and reads the devices again when it has just come on.</summary>
    public void Update(ConnectionSnapshot? state)
    {
        _state = state;
        // Mid-connect the core says so; the reading that follows the connect shows the outcome.
        if (_busy) return;
        var on = state?.Bluetooth == true;
        var device = on ? state?.Device : null;
        SetCore(new OrbitCore(
            !on ? "" : device != null ? Glyph(state!.Kind) : "",
            !on ? "Off" : device ?? "On",
            !on ? "Bluetooth is off" : device != null ? (state!.Devices > 1 ? $"and {state.Devices - 1} more" : "Connected") : "Nothing connected",
            device != null, on, "", on ? "Turn off" : "Turn on", _togglePower));
        if (on != _wasOn)
        {
            _wasOn = on;
            if (on) _ = LoadAsync(); else ClearCards();
        }
    }

    private async Task LoadAsync()
    {
        IReadOnlyList<PairedDevice> devices;
        try { devices = await _load(); }
        catch (Exception) { devices = Array.Empty<PairedDevice>(); }
        if (_wasOn == true) SetDevices(devices);
    }

    internal void SetDevices(IReadOnlyList<PairedDevice> devices)
    {
        SetCards(devices.Select(device => device.Audio && _connect != null
            ? new OrbitCard(device.Name, Glyph(device.Kind), device.Connected ? "Connected" : "Paired", device.Connected,
                $"{device.Name}: {(device.Connected ? "connected. Click to disconnect." : "paired. Click to connect.")}", () => _ = Toggle(device))
            : new OrbitCard(device.Name, Glyph(device.Kind), device.Connected ? "Connected" : "Paired", device.Connected,
                $"{device.Name}: {(device.Connected ? "connected" : "paired")}. Windows connects this kind of device itself; click for its Bluetooth settings.", _openSettings)));
        Note(devices.Count == 0 ? "No paired devices. Pair one in Settings." : "");
    }

    /// <summary>Connects a paired device that is not, or disconnects one that is, with the core telling how it goes.</summary>
    private async Task Toggle(PairedDevice device)
    {
        if (_busy || _connect == null) return;
        _busy = true;
        var connect = !device.Connected;
        var doing = connect ? "Connecting\u2026" : "Disconnecting\u2026";
        string? problem;
        try
        {
            SetCore(new OrbitCore(Glyph(device.Kind), device.Name, doing, false, true, Glyph(device.Kind), doing, null));
            Note("");
            Connecting(device.Name);
            problem = await _connect(device.Name, connect);
        }
        catch (Exception ex) { problem = ex.Message; }
        finally { _busy = false; }
        Settle(problem == null);
        if (problem == null && connect)
            SetCore(new OrbitCore(Glyph(device.Kind), device.Name, "Connected", true, true, "\uE7E8", "Turn off", _togglePower));
        else Update(_state);
        await LoadAsync();
        if (problem != null) Note(problem);
    }
}

/// <summary>What the Wi-Fi panel asks of the bar.</summary>
internal sealed record WifiActions(Func<bool, Task<WifiState>> Read, Func<string, string?, Task<string?>> Connect, Func<Task> Disconnect, Func<Task> TogglePower,
    Action OpenSettings, Action OpenLocation, Func<string, Task<string?>> AskPassword, Action Changed);

/// <summary>Wi-Fi from the bar: the network in use in the core, which leaves it, and the networks in reach around it, which join with a click.</summary>
internal sealed class WifiPanel : OrbitPanel
{
    private readonly WifiActions _actions;
    private readonly Border _power;
    private readonly System.Windows.Threading.DispatcherTimer _rescan = new() { Interval = TimeSpan.FromSeconds(12) };
    private Border? _location;
    private WifiState? _state;
    private bool _busy;

    internal WifiState? State => _state;

    public WifiPanel(Brush text, Brush accent, Brush ink, bool moves, WifiActions actions, WifiState? known = null) : base("Wi-Fi", text, accent, ink, moves)
    {
        _actions = actions;
        AutomationProperties.SetAutomationId(this, "WifiPanel");
        _power = AddButton("", "Turn off", "Turn Wi-Fi on or off", () => _ = Run("", async () => { await _actions.TogglePower(); }));
        AddButton("", "Settings", "Open Wi-Fi settings", actions.OpenSettings);
        SetCore(new OrbitCore("", "Wi-Fi", "Looking for networks…", false, true, "", "", null));
        _rescan.Tick += async (_, _) => { if (!_busy) Show(await _actions.Read(true)); };
        Loaded += (_, _) => _rescan.Start();
        Unloaded += (_, _) => _rescan.Stop();
        if (known != null) Show(known);
        else Loaded += async (_, _) => { if (_state == null) Show(await _actions.Read(true)); };
    }

    public static string Signal(int bars) => bars switch { <= 1 => "", 2 => "", 3 => "", _ => "" };

    internal void Show(WifiState state)
    {
        var wasOn = _state?.On;
        _state = state;
        var on = state.On == true;
        Relabel(_power, "", on ? "Turn off" : "Turn on");
        if (state.On == null)
            SetCore(new OrbitCore(state.Wired ? "" : "", state.Wired ? "Ethernet" : "No Wi-Fi", state.Wired ? "Connected by cable" : "This computer has no Wi-Fi", state.Wired, state.Wired, "", "", null));
        else if (!on)
            SetCore(new OrbitCore("", "Off", state.Wired ? "Wi-Fi is off; the cable is in use" : "Wi-Fi is off", false, false, "", "Turn on",
                () => _ = Run("", async () => { await _actions.TogglePower(); })));
        else if (state.Connected is { } name)
            SetCore(new OrbitCore(Signal(state.Bars), name, "Connected", true, true, "", "Disconnect", () => _ = Run("", _actions.Disconnect)));
        else
            SetCore(new OrbitCore(state.Wired ? "" : "", state.Wired ? "Ethernet" : "Not connected", state.Wired ? "Wi-Fi is free to join a network" : "Pick a network", state.Wired, true, "", "", null));

        if (!on) { if (wasOn == true || Cards.Count > 0) ClearCards(); }
        else if (!Cards.Select(card => card.Name).SequenceEqual(state.Networks.Take((int)MaxCards).Select(network => network.Name)) || wasOn != true)
            SetCards(state.Networks.Select(network => new OrbitCard(network.Name, Signal(network.Bars),
                network.Saved ? "Saved" : network.Secured ? "Secured" : "Open", false,
                $"{network.Name}: {(network.Saved ? "saved" : network.Secured ? "needs a password" : "open")}, signal {network.Bars} of 4. Click to join.",
                () => _ = Join(network))));
        if (state.Hidden)
        {
            Note("Windows hides the networks' names from apps until desktop apps may use your location.");
            _location ??= AddButton("", "Location", "Open location settings, to let desktop apps see Wi-Fi networks", _actions.OpenLocation);
            _location.Visibility = Visibility.Visible;
        }
        else
        {
            if (_location != null) _location.Visibility = Visibility.Collapsed;
            Note(on && state.Networks.Count == 0 ? "No other networks in reach." : "");
        }
    }

    private async Task Join(WifiNetwork network)
    {
        if (_busy) return;
        string? password = null;
        if (network.Secured && !network.Saved)
        {
            password = await _actions.AskPassword(network.Name);
            if (password == null) return;
        }
        await Run(network.Name, () => _actions.Connect(network.Name, password), Signal(network.Bars));
    }

    /// <summary>Does something to the Wi-Fi, saying so in the core, then reads it again.</summary>
    private Task Run(string joining, Func<Task> work) => Run(joining, async () => { await work(); return null; }, "\uE701");

    /// <summary>The same, for work that says why it failed; joining a network glides its card into the core.</summary>
    private async Task Run(string joining, Func<Task<string?>> work, string glyph)
    {
        if (_busy) return;
        _busy = true;
        string? problem = null;
        try
        {
            if (joining.Length > 0)
            {
                SetCore(new OrbitCore(glyph, joining, "Connecting\u2026", false, true, glyph, "Connecting\u2026", null));
                Connecting(joining);
            }
            Note("");
            try { problem = await work(); }
            catch (Exception ex) { problem = ex.Message; }
            _actions.Changed();
            var state = await _actions.Read(false);
            if (joining.Length > 0) Settle(problem == null);
            Show(state);
            if (problem != null) Note(problem);
        }
        finally { _busy = false; }
    }
}
