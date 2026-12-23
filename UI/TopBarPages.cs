using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using DragEventArgs = System.Windows.DragEventArgs;
using DragDropEffects = System.Windows.DragDropEffects;
using DragDrop = System.Windows.DragDrop;

namespace WallpaperProfiles.UI;

/// <summary>Both pages edit the same file, which the bar's own process watches.</summary>
internal abstract class BarSettingsPage : SettingsPage<TopBarSettings>
{
    private readonly TopBarStore _store;
    private readonly Action<string> _start;
    protected TopBarStore Bar => _store;

    protected BarSettingsPage(string title, string description, TopBarStore store, Action<string>? start) : base(title, description)
    {
        _store = store;
        _start = start ?? TopBarProcess.Start;
    }

    protected override TopBarSettings Load() => _store.Load().Normalize();

    protected override void Store(TopBarSettings settings)
    {
        _store.Save(settings);
        if (settings.Runs) _start(_store.FilePath);
    }

    protected static List<string> Apps(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();

    internal static string FormatAppWorkspaces(IReadOnlyDictionary<string, int> apps)
        => string.Join(", ", apps.OrderBy(item => item.Value).ThenBy(item => item.Key, StringComparer.OrdinalIgnoreCase).Select(item => $"{item.Key}: {item.Value}"));

    /// <summary>Reads "firefox: 2, spotify: 3". Entries without a workspace number are left out.</summary>
    internal static Dictionary<string, int> ParseAppWorkspaces(string text)
    {
        var apps = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var split = part.LastIndexOfAny(new[] { ':', '=' });
            if (split > 0 && int.TryParse(part[(split + 1)..].Trim(), out var index)) apps[part[..split].Trim()] = index;
        }
        return apps;
    }
}

internal enum WeatherFrom { Here, Place, Off }

internal sealed partial class TopBarPage : BarSettingsPage
{
    private static readonly (BarModuleKind Kind, string Name, string About)[] ModuleNames =
    {
        (BarModuleKind.Workspaces, "Workspaces", "Your workspaces, to click or scroll"), (BarModuleKind.Title, "Window title", "The window you are using"),
        (BarModuleKind.Clock, "Clock", "The time; click for a calendar"), (BarModuleKind.Date, "Date", "Today; click for a calendar"),
        (BarModuleKind.Media, "Music player", "What is playing; click for the player"), (BarModuleKind.Visualizer, "Visualizer", "Bars that move with the sound"),
        (BarModuleKind.Cpu, "Processor", "How busy the processor is"), (BarModuleKind.Memory, "Memory", "How much memory is in use"),
        (BarModuleKind.Disk, "Disk", "How full the system drive is"), (BarModuleKind.Network, "Network", "Download and upload speed"),
        (BarModuleKind.Volume, "Volume", "Scroll to change, click to mute"), (BarModuleKind.Battery, "Battery", "Charge, when there is a battery"),
        (BarModuleKind.Uptime, "Uptime", "Time since Windows started"), (BarModuleKind.Weather, "Weather", "Now; click for the forecast"),
        (BarModuleKind.Island, "Pulse", "Clock and music that pop out when something happens"), (BarModuleKind.Wallpaper, "Wallpaper", "Opens the switcher; scroll to go through wallpapers"),
        (BarModuleKind.Text, "Text", "Your own words or symbol"), (BarModuleKind.Launcher, "Launcher", "Opens an app, file or address"),
        (BarModuleKind.Script, "Script", "Shows what a command of yours writes"), (BarModuleKind.Separator, "Separator", "A line or symbol between modules"),
        (BarModuleKind.Team, "Team", "Your creature team's leader; click for the team"),
        (BarModuleKind.ScreenTime, "Screen time", "Today's time at the computer; click for apps and heatmaps"),
        (BarModuleKind.KeepAwake, "Keep awake", "Click to stop the computer and screen sleeping"),
        (BarModuleKind.Keyboard, "Keyboard", "The keyboard layout; click for the next one"),
        (BarModuleKind.Focus, "Focus timer", "Click to focus for a while; scroll to change how long"),
        (BarModuleKind.System, "System", "Volume, brightness, Wi-Fi, Bluetooth, microphone and power; scroll for volume")
    };

    private static readonly (string Name, string Left, string Center, string Right)[] Sets =
    {
        ("Essentials", "Workspaces Title", "Clock", "Volume Battery"),
        ("Music", "Workspaces Media", "Clock", "Visualizer Volume"),
        ("System monitor", "Workspaces Title", "Clock Date", "Cpu Memory Disk Network Battery"),
        ("Everything", "Workspaces Title", "Clock Date Weather", "Media Visualizer Network Cpu Memory Disk Volume Battery")
    };

    private readonly List<BarModule>[] _modules = { new(), new(), new() };
    private readonly WrapPanel[] _rows = { new(), new(), new() };

    public TopBarPage(TopBarStore store, Action<string>? start = null)
        : base("Top bar", "Pick what the bar shows and how it looks. Changes appear on the bar straight away.", store, start)
    {
        StartLooks();
        Reload();
    }

    internal static string NameOf(BarModuleKind kind) => ModuleNames.First(item => item.Kind == kind).Name;

    protected override void Build(TopBarSettings settings)
    {
        BuildLooks(settings);
        Tab("Modules");
        if (!settings.WorkspacesEnabled && settings.Shows(BarModuleKind.Workspaces))
            Hint("Workspaces are off, so their module stays hidden. They can be turned on under Workspaces.");
        Switch("Primary monitor only", "TopBarPrimaryOnly", settings.PrimaryMonitorOnly, (to, value) => to.PrimaryMonitorOnly = value);
        Heading("On the bar");
        Hint("The arrows move a module along the bar, and on into the next part. Click its name to change how it looks and what it does.");
        var lists = new[] { settings.Left!, settings.Center!, settings.Right! };
        for (var part = 0; part < 3; part++)
        {
            var index = part;
            _modules[part] = lists[part].Select(module => module.Copy()).ToList();
            var name = new[] { "Left", "Center", "Right" }[part];
            var add = Press("+  Add", "TopBarAdd" + name, () => { });
            add.Click += (_, _) => OpenAddMenu(add, index);
            add.VerticalAlignment = VerticalAlignment.Top;
            var header = new DockPanel { Margin = new Thickness(0, 4, 0, 6) };
            DockPanel.SetDock(add, Dock.Right);
            header.Children.Add(add);
            header.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            _rows[part] = new WrapPanel { MinHeight = 44, AllowDrop = true, Background = System.Windows.Media.Brushes.Transparent };
            var target = index;
            _rows[part].DragOver += (_, e) => DragOverRow(target, e);
            _rows[part].DragEnter += (_, e) => DragOverRow(target, e);
            _rows[part].DragLeave += (_, _) => HideMarker();
            _rows[part].Drop += (_, e) => DropOnRow(target, e);
            var body = new StackPanel(); body.Children.Add(header); body.Children.Add(_rows[part]);
            var card = new Border { Child = body, CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 8, 14, 10), Margin = new Thickness(0, 0, 0, 10) };
            card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            Add(card);
        }
        ShowModules();
        Bin();
        OnSave(to => (to.Left, to.Center, to.Right) = (Copy(0), Copy(1), Copy(2)));
        _edited = null; _editor.Children.Clear();
        Detach(_editor); Add(_editor);
        Heading("Start from a set");
        var sets = new WrapPanel();
        foreach (var set in Sets) sets.Children.Add(Press(set.Name, "TopBarSet" + set.Name.Replace(" ", ""), () => UseSet(set)));
        Add(sets);

        Tab("Style");
        Pick("Position", "TopBarEdge", new[] { new Choice<TopBarEdge>(TopBarEdge.Top, "Top"), new(TopBarEdge.Bottom, "Bottom") }, settings.Edge, (to, value) => to.Edge = value);
        Switch("Draw over windows and hide while one is under the bar", "TopBarAutoHide", settings.AutoHide, (to, value) => to.AutoHide = value);
        Hint("Windows get the whole screen. Rest the pointer at the edge for a moment to bring the bar back, so a quick click on a browser tab still reaches the browser. Off, the bar keeps its own strip like the taskbar.");
        Pick("Style", "TopBarStyle", new[] { new Choice<TopBarStyle>(TopBarStyle.Islands, "Floating islands"), new(TopBarStyle.Pills, "Separate pills"), new(TopBarStyle.Solid, "Solid bar") },
            settings.Style, (to, value) => to.Style = value);
        Slide("Height", "TopBarHeight", 24, 64, 1, settings.Height, " px", (to, value) => to.Height = value);
        Slide("Space around the bar", "TopBarMargin", 0, 32, 1, settings.BarMargin, " px", (to, value) => to.BarMargin = value);
        Slide("Roundness", "TopBarRadius", 0, 32, 1, settings.CornerRadius, " px", (to, value) => to.CornerRadius = value);
        Slide("Space between modules", "TopBarSpacing", 2, 48, 1, settings.ModuleSpacing, " px", (to, value) => to.ModuleSpacing = value);
        Slide("Border", "TopBarBorder", 0, 4, .5, settings.BorderWidth, " px", (to, value) => to.BorderWidth = value);
        Heading("Text");
        var fonts = FontBox(settings.FontFamily, _ => Changed());
        OnSave(to => to.FontFamily = fonts.Text.Trim());
        Row("Font", "TopBarFont", fonts);
        Slide("Text size", "TopBarFontSize", 9, 24, .5, settings.FontSize, " pt", (to, value) => to.FontSize = value);
        Switch("Bold", "TopBarBold", settings.Bold, (to, value) => to.Bold = value);
        Switch("Icons", "TopBarIcons", settings.ShowIcons, (to, value) => to.ShowIcons = value);
        Heading("Colors");
        Pick("Colors from", "TopBarColors", new[] { new Choice<TopBarColors>(TopBarColors.Custom, "The choices below"), new(TopBarColors.Wallpaper, "The wallpaper") },
            settings.Colors, (to, value) => to.Colors = value);
        var background = Color("Background", "TopBarBackground", settings.BackgroundColor, (to, value) => to.BackgroundColor = value);
        var text = Color("Text", "TopBarText", settings.TextColor, (to, value) => to.TextColor = value);
        var accent = Color("Accent", "TopBarAccent", settings.AccentColor, (to, value) => to.AccentColor = value);
        var border = Color("Border color", "TopBarBorderColor", settings.BorderColor, (to, value) => to.BorderColor = value);
        Slide("Opacity", "TopBarOpacity", 20, 100, 1, Math.Round(settings.Opacity * 100), "%", (to, value) => to.Opacity = value / 100);
        Hint("Palettes");
        var palettes = new WrapPanel();
        foreach (var theme in UiAppearance.Themes)
        {
            Border Dot(string color) => new() { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 3, 0),
                Background = (SolidColorBrush)new BrushConverter().ConvertFromString(color)! };
            var face = new StackPanel { Orientation = Orientation.Horizontal };
            face.Children.Add(Dot(theme.Background)); face.Children.Add(Dot(theme.Accent));
            face.Children.Add(new TextBlock { Text = theme.Name, FontSize = 12, Margin = new Thickness(4, 0, 0, 0) });
            var button = Press("", "TopBarPalette" + theme.Name, () =>
            { (background.Text, text.Text, accent.Text, border.Text) = (theme.Background, theme.Text, theme.Accent, theme.Border); });
            button.Content = face; AutomationProperties.SetName(button, theme.Name + " palette");
            palettes.Children.Add(button);
        }
        Add(palettes);
        BuildParts(settings);

        Tab("Clock and music");
        Switch("24-hour time", "TopBarUse24Hour", settings.Use24Hour, (to, value) => to.Use24Hour = value);
        FormatPick("Clock", "TopBarClockFormat", settings.ClockFormat, new[] { "HH:mm", "HH:mm:ss", "h:mm tt", "ddd HH:mm", "ddd h:mm tt" },
            (to, value) => to.ClockFormat = Format(value, "Clock format"), settings.Use24Hour ? DateTime.Now.ToString("HH:mm", CultureInfo.CurrentCulture) : DateTime.Now.ToString("h:mm tt", CultureInfo.CurrentCulture));
        FormatPick("Date", "TopBarDateFormat", settings.DateFormat, new[] { "ddd d MMM", "dddd d MMMM", "d MMM yyyy", "dd/MM/yyyy", "MM/dd/yyyy", "yyyy-MM-dd" },
            (to, value) => to.DateFormat = Format(value, "Date format"), DateTime.Now.ToString("ddd d MMM", CultureInfo.CurrentCulture));
        Heading("Music");
        Pick("Show as", "TopBarMediaStyle", new[] { new Choice<BarMediaStyle>(BarMediaStyle.Cover, "Cover and title"), new(BarMediaStyle.Text, "Title only"), new(BarMediaStyle.Controls, "Cover, title and buttons"), new(BarMediaStyle.CoverOnly, "Cover only") },
            settings.MediaStyle, (to, value) => to.MediaStyle = value);
        Slide("Width", "TopBarMediaWidth", 80, 600, 10, settings.MediaWidth, " px", (to, value) => to.MediaWidth = value);
        Pick("Click", "TopBarMediaClick", new[] { new Choice<BarMediaClick>(BarMediaClick.Player, "Opens the player"), new(BarMediaClick.PlayPause, "Plays or pauses") },
            settings.MediaClick, (to, value) => to.MediaClick = value);
        Pick("Player", "TopBarPlayer", Enum.GetValues<NowPlayingLayout>().Select(layout => new Choice<NowPlayingLayout>(layout, PlayerName(layout))),
            settings.PlayerLayout, (to, value) => to.PlayerLayout = value);
        Pick("Visualizer", "TopBarVisualizer", Enum.GetValues<SpectrumSkin>().Where(skin => skin is not (SpectrumSkin.Ring or SpectrumSkin.Arc or SpectrumSkin.Radial))
            .Select(skin => new Choice<SpectrumSkin>(skin, skin.ToString())), settings.VisualizerSkin, (to, value) => to.VisualizerSkin = value);
        Slide("Visualizer bars", "TopBarVisualizerBars", 3, 64, 1, settings.VisualizerBars, "", (to, value) => to.VisualizerBars = (int)Math.Round(value));
        Slide("Visualizer width", "TopBarVisualizerWidth", 16, 400, 2, settings.VisualizerWidth, " px", (to, value) => to.VisualizerWidth = value);
        Heading("Weather");
        var typed = settings.WeatherPlace.Trim().Length > 0;
        var allowed = WeatherLocation.Allowed;
        var from = typed ? WeatherFrom.Place : allowed == true ? WeatherFrom.Here : WeatherFrom.Off;
        var where = Pick("Weather for", "TopBarWeatherFrom", new[] { new Choice<WeatherFrom>(WeatherFrom.Here, "Where I am"), new(WeatherFrom.Place, "A place I choose"), new(WeatherFrom.Off, "No weather") },
            from, (to, value) =>
            {
                if (value != WeatherFrom.Place) to.WeatherPlace = "";
                // Only a change made here answers the location question; saving other settings leaves it alone.
                if (value == from) return;
                if (value == WeatherFrom.Here) WeatherLocation.Allowed = true;
                else if (value == WeatherFrom.Off) WeatherLocation.Allowed = false;
            });
        var place = Text("Place", "TopBarWeatherPlace", settings.WeatherPlace, (to, value) => { if (((Choice<WeatherFrom>)where.SelectedItem).Value == WeatherFrom.Place) to.WeatherPlace = value; }, "Lisbon", whenDone: true);
        var placeRow = (FrameworkElement)place.Parent;
        void ShowPlace() => placeRow.Visibility = ((Choice<WeatherFrom>)where.SelectedItem).Value == WeatherFrom.Place ? Visibility.Visible : Visibility.Collapsed;
        where.SelectionChanged += (_, _) => ShowPlace();
        ShowPlace();
        var fahrenheit = Switch("Fahrenheit", "TopBarFahrenheit", settings.WeatherFahrenheit, (to, value) => to.WeatherFahrenheit = value);
        // Says straight away what the weather is, or why there is none, and where it shows.
        var weatherNow = Hint("");
        AutomationProperties.SetAutomationId(weatherNow, "TopBarWeatherNow");
        Button addWeather = null!;
        var checking = 0;
        addWeather = Press("Add Weather to the bar", "TopBarAddWeather", () => { AddModule(BarModuleKind.Weather, 2); CheckWeather(); });
        addWeather.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        Add(addWeather);
        async void CheckWeather()
        {
            addWeather.Visibility = _modules.SelectMany(list => list).Any(module => module.Kind == BarModuleKind.Weather) ? Visibility.Collapsed : Visibility.Visible;
            var choice = ((Choice<WeatherFrom>)where.SelectedItem).Value;
            var shown = addWeather.Visibility == Visibility.Visible ? " It is not on the bar yet." : "";
            if (choice == WeatherFrom.Off) { weatherNow.Text = "No weather is looked up."; return; }
            if (choice == WeatherFrom.Place && place.Text.Trim().Length == 0) { weatherNow.Text = "Type a place."; return; }
            if (choice == WeatherFrom.Here && WeatherLocation.Allowed != true) WeatherLocation.Allowed = true;
            if (choice == WeatherFrom.Here) WeatherLocation.RetryNow();
            var ticket = ++checking;
            weatherNow.Text = "Looking up the weather…";
            var report = await WeatherSource.GetAsync(choice == WeatherFrom.Place ? place.Text : "", fahrenheit.IsChecked == true);
            if (ticket != checking) return;
            weatherNow.Text = report != null ? $"Now {report.Degrees(report.Temperature)}, {WeatherSource.Describe(report.Code).ToLowerInvariant()}, in {report.Place}.{shown}"
                : choice == WeatherFrom.Here && WeatherLocation.Problem.Length > 0 ? WeatherLocation.Problem
                : choice == WeatherFrom.Place ? "That place was not found, or there is no connection." : "The weather could not be read. Check the connection.";
        }
        where.SelectionChanged += (_, _) => CheckWeather();
        place.LostKeyboardFocus += (_, _) => CheckWeather();
        place.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) CheckWeather(); };
        fahrenheit.Checked += (_, _) => CheckWeather(); fahrenheit.Unchecked += (_, _) => CheckWeather();
        weatherNow.Loaded += (_, _) => CheckWeather();
        Hint("Only while weather is shown, Belie sends open-meteo.com the place you chose or, for where you are, your position from Windows rounded to about a kilometre.");

        Tab("Screen time");
        Hint("Like a phone's digital wellbeing: Belie counts the app in front, once a second, while you use the computer and the Screen time module is on the bar. Time away from the keys and mouse for 3 minutes, and the lock screen, do not count. Only app names and seconds are kept, on this computer.");
        Button addTime = null!;
        addTime = Press("Add Screen time to the bar", "TopBarAddScreenTime", () => { AddModule(BarModuleKind.ScreenTime, 2); addTime.Visibility = Visibility.Collapsed; });
        addTime.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        addTime.Visibility = settings.Shows(BarModuleKind.ScreenTime) ? Visibility.Collapsed : Visibility.Visible;
        Add(addTime);
        Pick("Show as", "TopBarScreenTimeStyle", new[] { new Choice<ScreenTimeStyle>(ScreenTimeStyle.Line, "Time with a line under it"), new(ScreenTimeStyle.Ring, "Time with a ring"),
            new(ScreenTimeStyle.Text, "Time only") }, settings.ScreenTimeStyle, (to, value) => to.ScreenTimeStyle = value);
        Slide("Daily limit", "TopBarScreenTimeLimit", 0, 12 * 60, 15, settings.ScreenTimeLimit, " min", (to, value) => to.ScreenTimeLimit = (int)Math.Round(value), zero: "None");
        Hint("With a limit, the line turns yellow near it and red past it, and Belie tells you once when you reach it. Without one, the line fills as today nears half again your usual day, or 8 hours until Belie knows your usual day. Screen time wears the wallpaper's accent color.");
        var forget = Press("Forget all screen time", "TopBarForgetScreenTime", () =>
        {
            if (System.Windows.MessageBox.Show("Forget every day of screen time Belie has counted? This cannot be undone.", "Screen time",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            try { ScreenTimeTracker.ForgetAll(); } catch (Exception ex) { Logger.Warn("Screen time could not be forgotten: " + ex.Message); }
        });
        forget.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        Add(forget);

        Tab("Pulse");
        if (!settings.Shows(BarModuleKind.Island)) Hint("Add Pulse to the bar to see these.");
        ShapePicker(settings.IslandShape);
        Switch("Clock", "IslandClock", settings.IslandShowsClock, (to, value) => to.IslandShowsClock = value);
        Switch("Music", "IslandMusic", settings.IslandShowsMusic, (to, value) => to.IslandShowsMusic = value);
        Switch("Music controls", "IslandMusicControls", settings.IslandMusicControls, (to, value) => to.IslandMusicControls = value);
        Heading("Pops out for");
        Switch("New track", "IslandOnTrack", settings.IslandOnTrack, (to, value) => to.IslandOnTrack = value);
        Switch("Hover", "IslandOnHover", settings.IslandOnHover, (to, value) => to.IslandOnHover = value);
        Switch("Volume", "IslandOnVolume", settings.IslandOnVolume, (to, value) => to.IslandOnVolume = value);
        Switch("Workspace", "IslandOnWorkspace", settings.IslandOnWorkspace, (to, value) => to.IslandOnWorkspace = value);
        Switch("Wallpaper", "IslandOnWallpaper", settings.IslandOnWallpaper, (to, value) => to.IslandOnWallpaper = value);
        Switch("Battery", "IslandOnBattery", settings.IslandOnBattery, (to, value) => to.IslandOnBattery = value);
        Switch("Caps and Num Lock", "IslandOnLockKeys", settings.IslandOnLockKeys, (to, value) => to.IslandOnLockKeys = value);
        Switch("Notifications", "IslandOnNotifications", settings.IslandOnNotifications, (to, value) => to.IslandOnNotifications = value);
        Switch("Message text", "IslandNotificationText", settings.IslandNotificationText, (to, value) => to.IslandNotificationText = value);
        AppPicker("Ignored apps", "IslandIgnoredApps", string.Join(", ", settings.IslandIgnoredApps), (to, value) => to.IslandIgnoredApps = Apps(value));
        Heading("Size");
        Slide("Height", "IslandHeight", 0, 64, 1, settings.IslandHeight, " px", (to, value) => to.IslandHeight = value, "Auto");
        Slide("Roundness", "IslandRoundness", 0, 100, 5, settings.IslandRoundness, "%", (to, value) => to.IslandRoundness = value);
        Slide("Open width", "IslandWidth", 160, 900, 10, settings.IslandWidth, " px", (to, value) => to.IslandWidth = value);
        Slide("Open height", "IslandGrowth", 1, 4, .1, settings.IslandGrowth, " × bar", (to, value) => to.IslandGrowth = value);
        Slide("Stays open", "IslandSeconds", 1, 15, .5, settings.IslandSeconds, " s", (to, value) => to.IslandSeconds = value);
        Heading("Look");
        var islandFont = FontBox(settings.IslandFont, _ => Changed());
        islandFont.Width = 220;
        OnSave(to => to.IslandFont = islandFont.Text.Trim());
        Row("Font", "IslandFont", islandFont);
        Switch("Bold", "IslandBold", settings.IslandBold, (to, value) => to.IslandBold = value);
        Color("Background", "IslandBackground", settings.IslandBackground, (to, value) => to.IslandBackground = value, optional: true);
        Color("Text", "IslandText", settings.IslandTextColor, (to, value) => to.IslandTextColor = value, optional: true);
        Color("Accent", "IslandAccent", settings.IslandAccentColor, (to, value) => to.IslandAccentColor = value, optional: true);

        BuildStylesheet();
    }

    /// <summary>Two cards, each a small picture of the shape, so the difference shows at a glance.</summary>
    private void ShapePicker(IslandShape value)
    {
        var chosen = value;
        var cards = new StackPanel { Orientation = Orientation.Horizontal };
        var buttons = new List<(Button Card, IslandShape Shape)>();
        void Show()
        {
            foreach (var (card, shape) in buttons)
            {
                var on = shape == chosen;
                card.SetResourceReference(BackgroundProperty, on ? "AccentSubtleBrush" : "CardHoverBrush");
                card.SetResourceReference(BorderBrushProperty, on ? "AccentBrush" : "CardEdgeBrush");
                card.SetResourceReference(ForegroundProperty, on ? "AccentTextBrush" : "TextPrimaryBrush");
            }
        }
        foreach (var (shape, name) in new[] { (IslandShape.Island, "Island"), (IslandShape.Notch, "Notch") })
        {
            // A strip of screen with its top edge, and the shape on it: floating below the edge, or hanging from it.
            var screen = new Grid { Width = 88, Height = 34, ClipToBounds = true };
            var edge = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Top, Opacity = .5 };
            edge.SetResourceReference(Border.BackgroundProperty, "TextSecondaryBrush");
            var form = new BarFrame { Width = 44, Height = 14, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                CornerRadius = new CornerRadius(7), Margin = new Thickness(0, shape == IslandShape.Notch ? 0 : 9, 0, 0) };
            form.Shape(shape == IslandShape.Notch, false);
            form.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            screen.Children.Add(edge); screen.Children.Add(form);
            var face = new StackPanel();
            face.Children.Add(screen);
            face.Children.Add(new TextBlock { Text = name, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
            var card = Press("", "IslandShape" + name, () => { chosen = shape; Show(); Changed(); });
            card.Content = face; card.Padding = new Thickness(14, 10, 14, 8); card.BorderThickness = new Thickness(1.5);
            AutomationProperties.SetName(card, name);
            buttons.Add((card, shape));
            cards.Children.Add(card);
        }
        Show();
        OnSave(to => to.IslandShape = chosen);
        Row("Shape", "IslandShape", cards);
    }

    internal static string PlayerName(NowPlayingLayout layout) => layout switch
    {
        NowPlayingLayout.Cover => "Full cover", NowPlayingLayout.Vinyl => "Vinyl record", NowPlayingLayout.Ring => "Progress ring", _ => layout.ToString()
    };

    private static string Format(string format, string label)
    {
        if (format.Length == 0) return format;
        try { DateTime.Now.ToString(format.Length == 1 ? "%" + format : format, CultureInfo.CurrentCulture); return format; }
        catch (FormatException) { throw new FormatException(label + " is not a time format."); }
    }

    private List<BarModule> Copy(int part) => _modules[part].Select(module => module.Copy()).ToList();

    private void UseSet((string Name, string Left, string Center, string Right) set)
    {
        var parts = new[] { set.Left, set.Center, set.Right };
        for (var part = 0; part < 3; part++)
            _modules[part] = parts[part].Split(' ').Select(name => new BarModule(Enum.Parse<BarModuleKind>(name))).ToList();
        ShowModules(); Changed();
    }

    private void OpenAddMenu(Button button, int part)
    {
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        // In two columns, so every module fits on the screen at once.
        var columns = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.UniformGrid));
        columns.SetValue(System.Windows.Controls.Primitives.UniformGrid.ColumnsProperty, 2);
        menu.ItemsPanel = new ItemsPanelTemplate(columns);
        menu.MinWidth = 420;
        foreach (var item in Available())
        {
            var entry = new System.Windows.Controls.MenuItem { Header = item.Name, ToolTip = item.About };
            entry.Click += (_, _) => AddModule(item.Kind, part);
            menu.Items.Add(entry);
        }
        menu.IsOpen = true;
    }

    internal IEnumerable<(BarModuleKind Kind, string Name, string About)> Available()
        => ModuleNames.Where(item => BarModule.Repeats(item.Kind) || !_modules.SelectMany(list => list).Any(module => module.Kind == item.Kind));

    internal IReadOnlyList<BarModule> Modules(int part) => _modules[part];

    internal void AddModule(BarModuleKind kind, int part)
    {
        _modules[part].Add(new BarModule(kind) { Text = kind == BarModuleKind.Text ? "Hello" : kind == BarModuleKind.Launcher ? "Explorer" : "", Command = kind == BarModuleKind.Launcher ? "explorer.exe" : kind == BarModuleKind.Script ? "echo Hello" : "" });
        ShowModules(); Changed();
    }

    /// <summary>Along its part, and past the end into the next one.</summary>
    internal void Move(int part, int index, int by)
    {
        var module = _modules[part][index];
        var target = index + by;
        if (target >= 0 && target < _modules[part].Count)
            (_modules[part][index], _modules[part][target]) = (_modules[part][target], module);
        else if (part + by is >= 0 and < 3)
        {
            _modules[part].RemoveAt(index);
            _modules[part + by].Insert(by > 0 ? 0 : _modules[part + by].Count, module);
        }
        else return;
        ShowModules(); Changed();
    }

    private void ShowModules()
    {
        if (_edited != null && !_modules.Any(list => list.Contains(_edited))) Edit(null);
        for (var part = 0; part < 3; part++)
        {
            _rows[part].Children.Clear();
            if (_modules[part].Count == 0)
            {
                var empty = new TextBlock { Text = "Nothing here", VerticalAlignment = VerticalAlignment.Center };
                empty.SetResourceReference(StyleProperty, "HintText");
                _rows[part].Children.Add(empty);
            }
            for (var i = 0; i < _modules[part].Count; i++) _rows[part].Children.Add(Chip(part, i));
        }
    }

    private const string DragFormat = "BelieBarModule";
    private readonly Border _marker = new() { Width = 3, Height = 30, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 8, 8), IsHitTestVisible = false };

    /// <summary>Where in a row a dragged module would land: before the first chip the pointer is ahead of.</summary>
    private int DropIndex(int part, DragEventArgs e)
    {
        var row = _rows[part];
        var point = e.GetPosition(row);
        var chips = row.Children.OfType<Border>().Where(child => child != _marker).ToList();
        for (var i = 0; i < chips.Count; i++)
        {
            var box = chips[i].TransformToAncestor(row).TransformBounds(new Rect(chips[i].RenderSize));
            if (point.Y < box.Top) return i;
            if (point.Y <= box.Bottom + 8 && point.X < box.Left + box.Width / 2) return i;
        }
        return chips.Count;
    }

    private void HideMarker() { if (_marker.Parent is System.Windows.Controls.Panel panel) panel.Children.Remove(_marker); }

    private void DragOverRow(int part, DragEventArgs e)
    {
        e.Handled = true;
        if (!e.Data.GetDataPresent(DragFormat)) { e.Effects = DragDropEffects.None; return; }
        e.Effects = DragDropEffects.Move;
        var index = DropIndex(part, e);
        _marker.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        var row = _rows[part];
        // The marker goes in among the chips; an empty row's "Nothing here" stays put.
        var at = row.Children.OfType<Border>().Where(child => child != _marker).Skip(index).FirstOrDefault() is { } next ? row.Children.IndexOf(next) : row.Children.Count;
        if (_marker.Parent == row && (row.Children.IndexOf(_marker) == at || row.Children.IndexOf(_marker) == at - 1)) return;
        HideMarker();
        row.Children.Insert(Math.Min(at, row.Children.Count), _marker);
    }

    private void DropOnRow(int part, DragEventArgs e)
    {
        e.Handled = true;
        HideMarker();
        if (e.Data.GetData(DragFormat) is not BarModule module) return;
        var from = Array.FindIndex(_modules, list => list.Contains(module));
        if (from < 0) return;
        MoveTo(module, part, DropIndex(part, e));
    }

    internal void Remove(BarModule module)
    {
        foreach (var list in _modules) if (list.Remove(module)) { ShowModules(); Changed(); return; }
    }

    private Border? _bin;
    private System.Windows.Media.ScaleTransform? _binScale;

    /// <summary>A bin at the bottom of the page while a module is dragged. Dropping one on it takes it off the bar.</summary>
    private Border Bin()
    {
        if (_bin != null) return _bin;
        var icon = new TextBlock { Text = "\uE74D", FontSize = 18, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        var words = new TextBlock { Text = "Drop here to remove it from the bar", VerticalAlignment = VerticalAlignment.Center, FontSize = 14 };
        var inside = new StackPanel { Orientation = Orientation.Horizontal };
        inside.Children.Add(icon); inside.Children.Add(words);
        _binScale = new System.Windows.Media.ScaleTransform(1, 1);
        _bin = new Border
        {
            Child = inside, CornerRadius = new CornerRadius(22), Padding = new Thickness(22, 14, 22, 14), BorderThickness = new Thickness(1.5),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 28),
            AllowDrop = true, Visibility = Visibility.Collapsed, Opacity = 0, RenderTransform = _binScale, RenderTransformOrigin = new System.Windows.Point(.5, .5),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = .35 }
        };
        _bin.SetResourceReference(Border.BackgroundProperty, "SurfaceRaisedBrush");
        _bin.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        _bin.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextPrimaryBrush");
        AutomationProperties.SetAutomationId(_bin, "TopBarModuleBin");
        AutomationProperties.SetName(_bin, "Remove module");
        void Hot(bool hot)
        {
            _bin.SetResourceReference(Border.BorderBrushProperty, hot ? "DangerBrush" : "BorderBrush");
            if (hot) icon.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush"); else icon.ClearValue(TextBlock.ForegroundProperty);
            Grow(hot ? 1.08 : 1);
        }
        void Over(object sender, DragEventArgs e)
        {
            e.Handled = true;
            var takes = e.Data.GetDataPresent(DragFormat);
            e.Effects = takes ? DragDropEffects.Move : DragDropEffects.None;
            Hot(takes);
        }
        _bin.DragEnter += Over; _bin.DragOver += Over;
        _bin.DragLeave += (_, _) => Hot(false);
        _bin.Drop += (_, e) =>
        {
            e.Handled = true;
            Hot(false);
            if (e.Data.GetData(DragFormat) is BarModule module) { e.Effects = DragDropEffects.Move; Remove(module); }
        };
        Overlay(_bin);
        return _bin;
    }

    private void Grow(double to)
    {
        if (_binScale == null) return;
        if (!SystemParameters.ClientAreaAnimation) { _binScale.ScaleX = _binScale.ScaleY = to; return; }
        var grow = new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromMilliseconds(140)) { EasingFunction = new System.Windows.Media.Animation.CubicEase() };
        _binScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, grow);
        _binScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, grow);
    }

    internal void ShowBin(bool show)
    {
        var bin = Bin();
        bin.BeginAnimation(OpacityProperty, null);
        if (show)
        {
            bin.Visibility = Visibility.Visible;
            if (_binScale != null) { _binScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null); _binScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null); _binScale.ScaleX = _binScale.ScaleY = .9; }
            Grow(1);
        }
        if (!SystemParameters.ClientAreaAnimation) { bin.Opacity = show ? 1 : 0; if (!show) bin.Visibility = Visibility.Collapsed; return; }
        var fade = new System.Windows.Media.Animation.DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 140 : 110));
        if (!show) fade.Completed += (_, _) => { if (bin.Opacity < .01) bin.Visibility = Visibility.Collapsed; };
        bin.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Puts a module at a place in a row, the same one or another.</summary>
    internal void MoveTo(BarModule module, int part, int index)
    {
        var from = Array.FindIndex(_modules, list => list.Contains(module));
        if (from < 0) return;
        var old = _modules[from].IndexOf(module);
        _modules[from].RemoveAt(old);
        if (from == part && index > old) index--;
        _modules[part].Insert(Math.Clamp(index, 0, _modules[part].Count), module);
        ShowModules(); Changed();
    }

    private FrameworkElement Chip(int part, int index)
    {
        var module = _modules[part][index];
        var name = NameOf(module.Kind);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var open = new Button { Content = module.Text.Length > 0 ? module.Text : name, FontSize = 13, MinHeight = 0, Height = 28, Padding = new Thickness(6, 0, 6, 0), BorderThickness = new Thickness(0),
            ToolTip = ModuleNames.First(item => item.Kind == module.Kind).About + ". Click to change it, or drag it to move it.", Cursor = System.Windows.Input.Cursors.SizeAll };
        AutomationProperties.SetName(open, "Change: " + name);
        open.Click += (_, _) => { Edit(_edited == module ? null : module); _editor.BringIntoView(); };
        row.Children.Add(open);
        // Dragging does it all with a mouse; the menu does the same from the keyboard (the menu key or Shift+F10).
        var menu = new System.Windows.Controls.ContextMenu();
        System.Windows.Controls.MenuItem Item(string header, Action click, bool enabled = true)
        {
            var item = new System.Windows.Controls.MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => click();
            menu.Items.Add(item);
            return item;
        }
        Item("Move left", () => Move(part, index, -1), part > 0 || index > 0);
        Item("Move right", () => Move(part, index, 1), part < 2 || index < _modules[part].Count - 1);
        Item("Remove", () => Remove(module));
        open.ContextMenu = menu;
        var chip = new Border { Child = row, CornerRadius = new CornerRadius(8), Padding = new Thickness(3), Margin = new Thickness(0, 0, 8, 8) };
        chip.SetResourceReference(Border.BackgroundProperty, "SurfaceRaisedBrush");
        // Pressing the name and moving a little picks the module up; letting go without moving still opens it.
        System.Windows.Point? pressed = null;
        open.PreviewMouseLeftButtonDown += (_, e) => pressed = e.GetPosition(chip);
        open.PreviewMouseLeftButtonUp += (_, _) => pressed = null;
        open.PreviewMouseMove += (_, e) =>
        {
            if (pressed is not { } start || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
            var moved = e.GetPosition(chip) - start;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pressed = null;
            chip.Opacity = .45;
            ShowBin(true);
            try { DragDrop.DoDragDrop(chip, new System.Windows.DataObject(DragFormat, module), DragDropEffects.Move); }
            finally { chip.Opacity = 1; HideMarker(); ShowBin(false); }
            e.Handled = true;
        };
        return chip;
    }
}

internal sealed class WorkspacesPage : BarSettingsPage
{
    private sealed record ProfileChoice(Guid Id, string Name) { public override string ToString() => Name; }
    private readonly Func<IReadOnlyList<WallpaperProfile>> _profiles;

    public WorkspacesPage(TopBarStore store, Func<IReadOnlyList<WallpaperProfile>> profiles, Action<string>? start = null)
        : base("Workspaces", "Each monitor has its own workspaces. Windows on the others are hidden and leave the taskbar until you return.", store, start)
    {
        _profiles = profiles;
        Reload();
    }

    protected override void Build(TopBarSettings settings)
    {
        var profiles = _profiles();
        Tab("Workspaces");
        Switch("Use workspaces", "TopBarWorkspaces", settings.WorkspacesEnabled, (to, value) => to.WorkspacesEnabled = value);
        Hint("Optional, and separate from the top bar. Without the bar, workspaces are opened with the shortcuts below.");
        var count = Pick("Number of workspaces", "TopBarWorkspaceCount",
            Enumerable.Range(1, TopBarSettings.MaxWorkspaces).Select(number => new Choice<int>(number, number.ToString(CultureInfo.CurrentCulture))),
            settings.WorkspaceCount, (to, value) => to.WorkspaceCount = value);
        Pick("Labels", "TopBarLabels", new[] { new Choice<WorkspaceLabelStyle>(WorkspaceLabelStyle.Numbers, "Numbers"), new(WorkspaceLabelStyle.Dots, "Dots"),
            new(WorkspaceLabelStyle.Pills, "Dots and a pill"), new(WorkspaceLabelStyle.Roman, "Roman numerals"), new(WorkspaceLabelStyle.Names, "Names") }, settings.WorkspaceLabels, (to, value) => to.WorkspaceLabels = value);
        Slide("Dot size", "TopBarDot", 2, 24, 1, settings.WorkspaceDot, " px", (to, value) => to.WorkspaceDot = value);
        Slide("Open workspace's length", "TopBarDotOpen", 2, 60, 1, settings.WorkspaceDotOpen, " px", (to, value) => to.WorkspaceDotOpen = value);
        Slide("Space between dots", "TopBarDotSpacing", 0, 40, 1, settings.WorkspaceSpacing, " px", (to, value) => to.WorkspaceSpacing = value);
        Switch("Hide empty workspaces on the bar", "TopBarHideEmpty", settings.HideEmptyWorkspaces, (to, value) => to.HideEmptyWorkspaces = value);
        Pick("Shortcuts", "TopBarShortcuts", new[]
        {
            new Choice<WorkspaceShortcutModifier>(WorkspaceShortcutModifier.Alt, "Alt + number"),
            new(WorkspaceShortcutModifier.CtrlAlt, "Ctrl + Alt + number"), new(WorkspaceShortcutModifier.None, "Off")
        }, settings.Shortcuts, (to, value) => to.Shortcuts = value);
        Hint("Add Shift to send the current window to that workspace.");
        var shared = profiles.Where(profile => ProfileShortcutManager.TryParse(profile.KeyboardShortcut ?? "", out var gesture, out _)
            && new TopBarSettings { WorkspacesEnabled = true, WorkspaceCount = TopBarSettings.MaxWorkspaces, Shortcuts = WorkspaceShortcutModifier.Alt }.WorkspaceFor(gesture!) != null)
            .Select(profile => $"{profile.KeyboardShortcut} ({profile.Name})").ToArray();
        if (shared.Length > 0) Hint($"Also profile shortcuts: {string.Join(", ", shared)}. These open the workspace, then apply its profile below, or the shortcut's own if none is chosen.");
        AppPicker("Apps that stay on every workspace", "TopBarPinnedApps", string.Join(", ", settings.PinnedApps), (to, value) => to.PinnedApps = Apps(value));
        Switch("Remember which workspace each app opens on", "TopBarRememberApps", settings.RememberAppWorkspaces, (to, value) => to.RememberAppWorkspaces = value);
        Hint("Send a window to a workspace with the shortcut or the bar, and its app opens there from then on, taking you along.");
        // The bar adds to this list while the page is open, so it is only written when edited here.
        var appWorkspaces = FormatAppWorkspaces(settings.AppWorkspaces);
        AppPicker("Apps and their workspaces", "TopBarAppWorkspaces", appWorkspaces,
            (to, value) => { if (value != appWorkspaces) to.AppWorkspaces = ParseAppWorkspaces(value); }, () => count.SelectedItem is Choice<int> chosen ? chosen.Value : TopBarSettings.MaxWorkspaces);
        Switch("Keep popout players and calls on every workspace", "TopBarStickyPopouts", settings.StickyPopouts, (to, value) => to.StickyPopouts = value);
        Hint("Picture-in-picture videos and small always-on-top windows, such as mini players and call windows, stay visible when you switch workspaces.");

        Heading("Names and profiles");
        Hint("A profile is applied when its workspace opens on the primary monitor. Belie must be running in the tray.");
        var choices = new[] { new ProfileChoice(Guid.Empty, "Keep current profile") }.Concat(profiles.Select(profile => new ProfileChoice(profile.Id, profile.Name))).ToArray();
        var names = new TextBox[TopBarSettings.MaxWorkspaces]; var boxes = new ComboBox[TopBarSettings.MaxWorkspaces]; var rows = new DockPanel[TopBarSettings.MaxWorkspaces];
        for (var i = 0; i < rows.Length; i++)
        {
            names[i] = new TextBox { Text = settings.WorkspaceName(i + 1), Width = 130, Margin = new Thickness(0, 0, 8, 0), ToolTip = "A name for the bar, if you like" };
            Placeholder.SetText(names[i], "Name");
            AutomationProperties.SetAutomationId(names[i], "TopBarName" + (i + 1)); AutomationProperties.SetName(names[i], $"Workspace {i + 1} name");
            var selected = settings.WorkspaceProfiles.GetValueOrDefault(i + 1);
            boxes[i] = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(choice => choice.Id == selected) ?? choices[0], Width = 200 };
            AutomationProperties.SetAutomationId(boxes[i], "TopBarProfile" + (i + 1)); AutomationProperties.SetName(boxes[i], $"Workspace {i + 1} profile");
            names[i].TextChanged += (_, _) => Changed(); boxes[i].SelectionChanged += (_, _) => Changed();
            var pair = new StackPanel { Orientation = Orientation.Horizontal };
            pair.Children.Add(names[i]); pair.Children.Add(boxes[i]);
            rows[i] = Row($"Workspace {i + 1}", "TopBarWorkspaceRow" + (i + 1), pair);
        }
        void ShowRows() { if (count.SelectedItem is Choice<int> chosen) for (var i = 0; i < rows.Length; i++) rows[i].Visibility = i < chosen.Value ? Visibility.Visible : Visibility.Collapsed; }
        count.SelectionChanged += (_, _) => ShowRows();
        ShowRows();
        OnSave(to =>
        {
            to.WorkspaceNames = names.Select(box => box.Text.Trim()).ToList();
            to.WorkspaceProfiles = Enumerable.Range(0, boxes.Length).Where(i => boxes[i].SelectedItem is ProfileChoice choice && choice.Id != Guid.Empty)
                .ToDictionary(i => i + 1, i => ((ProfileChoice)boxes[i].SelectedItem).Id);
        });

        Tab("Animation");
        Switch("Animate workspace changes", "TopBarAnimations", settings.AnimationsEnabled, (to, value) => to.AnimationsEnabled = value);
        Pick("Workspace change", "TopBarMotion", new[] { new Choice<WorkspaceMotion>(WorkspaceMotion.Horizontal, "Slide sideways"), new(WorkspaceMotion.Vertical, "Slide up and down"), new(WorkspaceMotion.Fade, "Fade") },
            settings.Motion, (to, value) => to.Motion = value);
        Slide("Speed", "TopBarAnimationSpeed", 25, 400, 25, Math.Round(settings.AnimationSpeed * 100), "%", (to, value) => to.AnimationSpeed = value / 100);
    }
}
