using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;

namespace WallpaperProfiles.UI;

/// <summary>
/// The settings that belong to one kind of module, shown when it is clicked. What they do is in TopBarWindow.Options.cs.
/// Colors, fonts and clicks, which every module shares, are folded away below them by <see cref="Edit"/>.
/// </summary>
internal sealed partial class TopBarPage
{
    // Choices kept in the module itself, rather than in the bar's settings. They change it at once; the page's own save writes it.
    private void OptionPick(BarModule module, string label, string option, params (string Value, string Name)[] choices)
        => OptionPick(module, label, option, null, choices);

    private void OptionPick(BarModule module, string label, string option, Action? then, params (string Value, string Name)[] choices)
    {
        var box = Pick(label, OptionId(option), choices.Select(choice => new Choice<string>(choice.Value, choice.Name)), module.Option(option, choices[0].Value), (_, _) => { });
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is not Choice<string> choice) return;
            module.SetOption(option, choice.Value, choices[0].Value);
            then?.Invoke();
        };
    }

    private void OptionSwitch(BarModule module, string label, string option, bool usual)
    {
        var box = Switch(label, OptionId(option), module.Option(option, usual), (_, _) => { });
        void Take() => module.SetOption(option, box.IsChecked == true ? "true" : "false", usual ? "true" : "false");
        box.Checked += (_, _) => Take(); box.Unchecked += (_, _) => Take();
    }

    private void OptionSlide(BarModule module, string label, string option, double usual, double low, double high, double step, string unit, string? zero = null)
    {
        static string Number(double value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);
        var slider = Slide(label, OptionId(option), low, high, step, module.Option(option, usual, low, high), unit, (_, _) => { }, zero);
        slider.ValueChanged += (_, _) => module.SetOption(option, Number(slider.Value), Number(usual));
    }

    /// <summary>A box with nothing beside it, in line with the lists and sliders around it.</summary>
    private void Alone(string label, string id, string value, string hint, Action<string> set) => Input(label, id, value, hint, set, new Border()).Width = 220;

    private static string OptionId(string option) => "Option" + char.ToUpperInvariant(option[0]) + option[1..];

    /// <summary>Three cards that show what each look of a gauge is, drawn by the gauge itself.</summary>
    private void GaugeCards(string id, ScreenTimeStyle value, string sample, double ratio, Action<ScreenTimeStyle> set)
    {
        FrameworkElement Picture(ScreenTimeStyle style)
        {
            var words = new TextBlock { Text = sample, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
            if (style == ScreenTimeStyle.Text) return words;
            var gauge = new BarGauge { Ring = style == ScreenTimeStyle.Ring };
            var track = TryFindResource("BorderStrongBrush") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.Gray;
            gauge.Show(ratio, TryFindResource("AccentBrush") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.White, track);
            if (gauge.Ring)
            {
                gauge.Width = gauge.Height = 20; gauge.Margin = new Thickness(0, 0, 8, 0);
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(gauge); row.Children.Add(words);
                return row;
            }
            gauge.Height = 3; gauge.Margin = new Thickness(0, 4, 0, 0);
            var stack = new StackPanel();
            stack.Children.Add(words); stack.Children.Add(gauge);
            return stack;
        }
        Cards("Show as", id, value, new[] { (ScreenTimeStyle.Ring, "Ring"), (ScreenTimeStyle.Line, "Line"), (ScreenTimeStyle.Text, "Only the number") }, Picture, set);
    }

    /// <summary>Choices shown as small pictures, side by side.</summary>
    private void Cards<TValue>(string label, string id, TValue value, (TValue Value, string Name)[] choices, Func<TValue, FrameworkElement> picture, Action<TValue> set)
    {
        var chosen = value;
        var cards = new StackPanel { Orientation = Orientation.Horizontal };
        var buttons = new List<(Button Card, TValue Value)>();
        void Show()
        {
            foreach (var (card, its) in buttons)
            {
                var on = Equals(its, chosen);
                card.SetResourceReference(BackgroundProperty, on ? "AccentSubtleBrush" : "CardHoverBrush");
                card.SetResourceReference(BorderBrushProperty, on ? "AccentBrush" : "CardEdgeBrush");
                card.SetResourceReference(ForegroundProperty, on ? "AccentTextBrush" : "TextPrimaryBrush");
                AutomationProperties.SetItemStatus(card, on ? "Chosen" : "");
            }
        }
        foreach (var (its, name) in choices)
        {
            var shown = picture(its);
            shown.HorizontalAlignment = System.Windows.HorizontalAlignment.Center; shown.VerticalAlignment = VerticalAlignment.Center;
            var screen = new Grid { MinWidth = 88, Height = 34 };
            screen.Children.Add(shown);
            var face = new StackPanel();
            face.Children.Add(screen);
            face.Children.Add(new TextBlock { Text = name, FontSize = 12, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
            var card = Press("", id + its, () => { chosen = its; set(its); Show(); Changed(); });
            card.Content = face; card.Padding = new Thickness(14, 10, 14, 8); card.BorderThickness = new Thickness(1.5);
            AutomationProperties.SetName(card, label + ": " + name);
            buttons.Add((card, its));
            cards.Children.Add(card);
        }
        Show();
        Row(label, id, cards);
    }

    /// <summary>Drives that can be read now, by letter.</summary>
    private static (string Value, string Name)[] Drives(string chosen)
    {
        var drives = new List<(string, string)> { ("", "The one Windows is on") };
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.DriveType is DriveType.Fixed or DriveType.Removable))
                drives.Add((drive.Name[..1], drive.Name[..2]));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Warn("The drives could not be listed: " + ex.Message); }
        // One that is unplugged now is still the choice.
        if (drives.All(drive => drive.Item1 != chosen)) drives.Add((chosen, chosen + ":"));
        return drives.ToArray();
    }

    /// <summary>What someone would open from this module, offered first in its click menus.</summary>
    private static (string Name, string Command)[] ActionsFor(BarModuleKind kind) => kind switch
    {
        BarModuleKind.Cpu or BarModuleKind.Memory => new[] { ("Open Task Manager", "taskmgr.exe") },
        BarModuleKind.Disk => new[] { ("Open This PC", "explorer.exe"), ("Open storage settings", "ms-settings:storagesense") },
        BarModuleKind.Network => new[] { ("Open network settings", "ms-settings:network") },
        BarModuleKind.Volume => new[] { ("Open sound settings", "ms-settings:sound") },
        BarModuleKind.Battery => new[] { ("Open battery settings", "ms-settings:batterysaver") },
        BarModuleKind.Uptime => new[] { ("Open Windows Update", "ms-settings:windowsupdate") },
        BarModuleKind.Clock or BarModuleKind.Date => new[] { ("Open date and time settings", "ms-settings:dateandtime") },
        BarModuleKind.Keyboard => new[] { ("Open language settings", "ms-settings:regionlanguage") },
        BarModuleKind.KeepAwake => new[] { ("Open sleep settings", "ms-settings:powersleep") },
        _ => Array.Empty<(string, string)>()
    };

    private void OwnSettings(BarModule module, TopBarSettings settings)
    {
        const string gauge = "gauge";
        void Again() { Changed(); Edit(module); }
        void Gauge(string sample, double ratio) => GaugeCards("OptionGauge", module.Option(gauge) switch { "ring" => ScreenTimeStyle.Ring, "line" => ScreenTimeStyle.Line, _ => ScreenTimeStyle.Text },
            sample, ratio, style => module.SetOption(gauge, style.ToString().ToLowerInvariant(), "text"));
        switch (module.Kind)
        {
            case BarModuleKind.Workspaces:
                if (!settings.WorkspacesEnabled) Hint("Workspaces are off, so this stays hidden. Turn them on under Workspaces.");
                var labels = Pick("Labels", "TopBarLabels", new[] { new Choice<WorkspaceLabelStyle>(WorkspaceLabelStyle.Numbers, "Numbers"), new(WorkspaceLabelStyle.Dots, "Dots"),
                    new(WorkspaceLabelStyle.Pills, "Dots and a pill"), new(WorkspaceLabelStyle.Roman, "Roman numerals"), new(WorkspaceLabelStyle.Names, "Names") }, settings.WorkspaceLabels, (to, value) => to.WorkspaceLabels = value);
                var dots = new FrameworkElement[]
                {
                    Slide("Dot size", "TopBarDot", 2, 24, 1, settings.WorkspaceDot, " px", (to, value) => to.WorkspaceDot = value),
                    Slide("Open workspace's length", "TopBarDotOpen", 2, 60, 1, settings.WorkspaceDotOpen, " px", (to, value) => to.WorkspaceDotOpen = value),
                    Slide("Space between dots", "TopBarDotSpacing", 0, 40, 1, settings.WorkspaceSpacing, " px", (to, value) => to.WorkspaceSpacing = value)
                }.Select(slider => (FrameworkElement)((FrameworkElement)slider.Parent).Parent).ToArray();
                // Only the pill look is drawn from these sizes.
                void ShowDots() { foreach (var row in dots) row.Visibility = labels.SelectedItem is Choice<WorkspaceLabelStyle> { Value: WorkspaceLabelStyle.Pills } ? Visibility.Visible : Visibility.Collapsed; }
                labels.SelectionChanged += (_, _) => ShowDots();
                ShowDots();
                Switch("Hide empty workspaces", "TopBarHideEmpty", settings.HideEmptyWorkspaces, (to, value) => to.HideEmptyWorkspaces = value);
                OptionSwitch(module, "Scroll to change workspace", "scrolls", true);
                break;
            case BarModuleKind.Title:
                OptionPick(module, "Show", "show", ("", "The whole title"), ("document", "Without the app's name"), ("app", "Only the app's name"));
                OptionSlide(module, "Longest width", "width", 0, 0, 800, 20, " px", "Any");
                break;
            case BarModuleKind.Clock:
                Switch("24-hour time", "TopBarUse24Hour", settings.Use24Hour, (to, value) => to.Use24Hour = value);
                FormatPick("Format", "TopBarClockFormat", settings.ClockFormat, new[] { "HH:mm", "HH:mm:ss", "h:mm tt", "ddd HH:mm", "ddd h:mm tt" },
                    (to, value) => to.ClockFormat = Format(value, "Clock format"), settings.Use24Hour ? DateTime.Now.ToString("HH:mm", CultureInfo.CurrentCulture) : DateTime.Now.ToString("h:mm tt", CultureInfo.CurrentCulture));
                OptionPick(module, "Date beside the time", "date", ("", "Without a Date module"), ("yes", "Always"), ("no", "Never"));
                Hint("A format of your own decides about the date itself.");
                break;
            case BarModuleKind.Date:
                FormatPick("Format", "TopBarDateFormat", settings.DateFormat, new[] { "ddd d MMM", "dddd d MMMM", "d MMM yyyy", "dd/MM/yyyy", "MM/dd/yyyy", "yyyy-MM-dd" },
                    (to, value) => to.DateFormat = Format(value, "Date format"), DateTime.Now.ToString("ddd d MMM", CultureInfo.CurrentCulture));
                OptionSwitch(module, "Week number", "week", false);
                break;
            case BarModuleKind.Media:
                Pick("Show as", "TopBarMediaStyle", new[] { new Choice<BarMediaStyle>(BarMediaStyle.Cover, "Cover and title"), new(BarMediaStyle.Text, "Title only"), new(BarMediaStyle.Controls, "Cover, title and buttons"), new(BarMediaStyle.CoverOnly, "Cover only") },
                    settings.MediaStyle, (to, value) => to.MediaStyle = value);
                Slide("Width", "TopBarMediaWidth", 80, 600, 10, settings.MediaWidth, " px", (to, value) => to.MediaWidth = value);
                Pick("Click", "TopBarMediaClick", new[] { new Choice<BarMediaClick>(BarMediaClick.Player, "Opens the player"), new(BarMediaClick.PlayPause, "Plays or pauses") },
                    settings.MediaClick, (to, value) => to.MediaClick = value);
                Pick("Player", "TopBarPlayer", Enum.GetValues<NowPlayingLayout>().Select(layout => new Choice<NowPlayingLayout>(layout, PlayerName(layout))),
                    settings.PlayerLayout, (to, value) => to.PlayerLayout = value);
                OptionSwitch(module, "Artist", "artist", true);
                OptionSwitch(module, "Playing or paused mark", "mark", true);
                OptionSwitch(module, "Hide while paused", "hides", false);
                OptionSwitch(module, "Scroll to change track", "scrolls", true);
                break;
            case BarModuleKind.Visualizer:
                Pick("Shape", "TopBarVisualizer", Enum.GetValues<SpectrumSkin>().Where(skin => skin is not (SpectrumSkin.Ring or SpectrumSkin.Arc or SpectrumSkin.Radial))
                    .Select(skin => new Choice<SpectrumSkin>(skin, skin.ToString())), settings.VisualizerSkin, (to, value) => to.VisualizerSkin = value);
                Slide("Bars", "TopBarVisualizerBars", 3, 64, 1, settings.VisualizerBars, "", (to, value) => to.VisualizerBars = (int)Math.Round(value));
                Slide("Width", "TopBarVisualizerWidth", 16, 400, 2, settings.VisualizerWidth, " px", (to, value) => to.VisualizerWidth = value);
                break;
            case BarModuleKind.Cpu:
                Gauge("14%", .14);
                OptionSlide(module, "Turn red from", "warn", 0, 0, 100, 5, "%", "Never");
                break;
            case BarModuleKind.Memory:
                Gauge("47%", .47);
                OptionPick(module, "Number", "show", ("", "Percent in use"), ("used", "GB in use"), ("free", "GB free"));
                OptionSlide(module, "Turn red from", "warn", 0, 0, 100, 5, "%", "Never");
                break;
            case BarModuleKind.Disk:
                OptionPick(module, "Drive", "drive", Drives(module.Option("drive")));
                Gauge("58%", .58);
                OptionPick(module, "Number", "show", ("", "Percent full"), ("used", "Space used"), ("free", "Space free"));
                OptionSlide(module, "Turn red from", "warn", 0, 0, 100, 5, "% full", "Never");
                break;
            case BarModuleKind.Network:
                OptionPick(module, "Show", "show", ("", "Download and upload"), ("down", "Download only"), ("up", "Upload only"));
                OptionPick(module, "Units", "units", ("", "MB/s, as downloads show"), ("bits", "Mbps, as providers sell"));
                OptionSwitch(module, "Hide while nothing is moving", "hides", false);
                break;
            case BarModuleKind.Volume:
                OptionPick(module, "Show", "show", ("", "Icon and level"), ("icon", "Icon only"));
                OptionPick(module, "Click", "click", ("", "Opens the volume mixer"), ("mute", "Mutes"));
                OptionSlide(module, "Each scroll changes it by", "step", 2, 1, 20, 1, "%");
                break;
            case BarModuleKind.Battery:
                OptionPick(module, "Show", "show", ("", "Percent"), ("time", "Time left"), ("both", "Percent and time left"));
                OptionSlide(module, "Red from", "low", 15, 5, 50, 5, "%");
                OptionSwitch(module, "Hide while plugged in", "hides", false);
                Hint("It turns yellow at twice that. The time left is Windows' own guess, only known while running on the battery.");
                break;
            case BarModuleKind.Uptime:
                OptionPick(module, "Show", "show", ("", "Short, 1d 4h"), ("long", "In words, 1 day 4 hours"), ("days", "Only the days"), ("since", "When Windows started"));
                OptionSlide(module, "Turn red after", "warn", 0, 0, 60, 1, " days", "Never");
                Hint("A red uptime is a reminder that a restart is due.");
                break;
            case BarModuleKind.Weather:
                OptionPick(module, "Show", "show", ("", "Temperature"), ("words", "Temperature and weather"), ("feels", "What it feels like too"), ("place", "Temperature and place"));
                WeatherSettings(settings);
                break;
            case BarModuleKind.Island:
                PulseSettings(settings);
                break;
            case BarModuleKind.Wallpaper:
                Alone("Words beside the icon", "ModuleText", module.Text, "Wallpaper", text => module.Text = text);
                OptionPick(module, "Click", "click", ("", "Opens the switcher"), ("next", "Goes to the next wallpaper"));
                OptionSwitch(module, "Scroll through wallpapers", "scrolls", true);
                break;
            case BarModuleKind.Text:
                Alone("Text", "ModuleText", module.Text, "Hello", text => module.Text = text);
                OptionSlide(module, "Longest width", "width", 0, 0, 800, 20, " px", "Any");
                break;
            case BarModuleKind.Launcher:
                Input("Name", "ModuleText", module.Text, "Explorer", text => module.Text = text);
                CommandField("Opens", "ModuleCommand", module.Command, text => module.Command = text);
                var browse = Press("Choose an app or file…", "ModuleBrowse", () =>
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Title = "What should it open?", Filter = "Apps (*.exe;*.lnk)|*.exe;*.lnk|All files|*.*", DereferenceLinks = false };
                    if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
                    module.Command = $"\"{dialog.FileName}\"";
                    if (module.Text is "" or "Explorer") module.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
                    ShowModules(); Again();
                });
                browse.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
                Add(browse);
                break;
            case BarModuleKind.Script:
                Alone("Command", "ModuleCommand", module.Command, "echo Hello, or C:\\scripts\\mail.ps1", text => module.Command = text.Trim());
                Alone("Run every (seconds)", "ModuleInterval", module.Interval.ToString(CultureInfo.CurrentCulture), "60",
                    text => { if (int.TryParse(text, out var seconds)) module.Interval = Math.Clamp(seconds, 1, 86400); });
                OptionSlide(module, "Longest width", "width", 0, 0, 800, 20, " px", "Any");
                Hint("The first line the command writes is shown on the bar, and the rest when you point at it. It runs as you, hidden, and is stopped after ten seconds.");
                break;
            case BarModuleKind.Separator:
                if (module.Text.Length == 0)
                {
                    var shape = module.Option("shape");
                    OptionPick(module, "Shape", "shape", Again, ("", "Line"), ("dot", "Dot"), ("space", "Empty space"));
                    if (shape == "space") OptionSlide(module, "Width", "size", 16, 2, 120, 2, " px");
                    else
                    {
                        OptionSlide(module, shape == "dot" ? "Size" : "Thickness", "thick", shape == "dot" ? 5 : 1.5, 1, 12, .5, " px");
                        if (shape != "dot") OptionSlide(module, "Height", "length", 42, 10, 100, 2, "%");
                        OptionSlide(module, "Strength", "strength", 30, 5, 100, 5, "%");
                    }
                }
                Alone("A symbol instead", "ModuleText", module.Text, "|", text => module.Text = text);
                break;
            case BarModuleKind.Team:
                OptionPick(module, "Show", "show", ("", "Leader and level"), ("name", "Leader, name and level"), ("creature", "Leader only"));
                OptionSwitch(module, "Leader moves", "moves", true);
                Hint("Choose the leader and the team itself under Team.");
                break;
            case BarModuleKind.ScreenTime:
                ScreenTimeSettings(module, settings);
                break;
            case BarModuleKind.KeepAwake:
                OptionPick(module, "Show", "show", ("", "Icon and state"), ("icon", "Icon only"));
                OptionPick(module, "Turns itself off", "minutes", ("0", "Never"), ("30", "After 30 minutes"), ("60", "After an hour"), ("120", "After 2 hours"), ("240", "After 4 hours"));
                break;
            case BarModuleKind.Keyboard:
                OptionPick(module, "Show", "show", ("", "Short, EN"), ("name", "The language's name"), ("region", "Language and region, en-US"));
                break;
            case BarModuleKind.Focus:
                OptionSlide(module, "Length", "minutes", 25, 5, 180, 5, " min");
                OptionSlide(module, "Each scroll changes it by", "step", 5, 1, 30, 1, " min");
                OptionSwitch(module, "Sound when it is over", "sound", true);
                break;
            case BarModuleKind.System:
                Alone("Words beside the icon", "ModuleText", module.Text, "System", text => module.Text = text);
                OptionSlide(module, "Each scroll changes the volume by", "step", 2, 1, 20, 1, "%");
                OptionSwitch(module, "Join Pulse when beside it", "joins", true);
                break;
        }
    }

    private void ScreenTimeSettings(BarModule module, TopBarSettings settings)
    {
        var chosen = settings.ScreenTimeStyle;
        GaugeCards("TopBarScreenTimeStyle", chosen, "1h 45m", .45, style => chosen = style);
        OnSave(to => to.ScreenTimeStyle = chosen);
        Slide("Daily limit", "TopBarScreenTimeLimit", 0, 12 * 60, 15, settings.ScreenTimeLimit, " min", (to, value) => to.ScreenTimeLimit = (int)Math.Round(value), zero: "None");
        OptionPick(module, "Number", "show", ("", "Time used today"), ("left", "Time left of the limit"));
        Hint("With a limit, the ring or line turns yellow near it and red past it, and Belie tells you once when you reach it. Without one, it fills as today nears half again your usual day, or 8 hours until Belie knows your usual day.");
        Hint("Belie counts the app in front while you use the computer and this module is on the bar. Time away from the keys and mouse for 3 minutes, and the lock screen, do not count. Only app names and seconds are kept, on this computer.");
        var forget = Press("Forget all screen time", "TopBarForgetScreenTime", () =>
        {
            if (System.Windows.MessageBox.Show("Forget every day of screen time Belie has counted? This cannot be undone.", "Screen time",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            try { ScreenTimeTracker.ForgetAll(); } catch (Exception ex) { Logger.Warn("Screen time could not be forgotten: " + ex.Message); }
        });
        forget.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        Add(forget);
    }

    private void WeatherSettings(TopBarSettings settings)
    {
        var typed = settings.WeatherPlace.Trim().Length > 0;
        var from = typed ? WeatherFrom.Place : WeatherLocation.Allowed == true ? WeatherFrom.Here : WeatherFrom.Off;
        var where = Pick("Weather for", "TopBarWeatherFrom", new[] { new Choice<WeatherFrom>(WeatherFrom.Here, "Where I am"), new(WeatherFrom.Place, "A place I choose"), new(WeatherFrom.Off, "Nowhere, it is off") },
            from, (to, value) =>
            {
                if (value != WeatherFrom.Place) to.WeatherPlace = "";
                // Only a change made here answers the location question; saving other settings leaves it alone.
                if (value == from) return;
                from = value;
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
        var checking = 0;
        async void CheckWeather()
        {
            var choice = ((Choice<WeatherFrom>)where.SelectedItem).Value;
            if (choice == WeatherFrom.Off) { weatherNow.Text = "No weather is looked up."; return; }
            if (choice == WeatherFrom.Place && place.Text.Trim().Length == 0) { weatherNow.Text = "Type a place."; return; }
            if (choice == WeatherFrom.Here && WeatherLocation.Allowed != true) WeatherLocation.Allowed = true;
            if (choice == WeatherFrom.Here) WeatherLocation.RetryNow();
            var ticket = ++checking;
            weatherNow.Text = "Looking up the weather…";
            var report = await WeatherSource.GetAsync(choice == WeatherFrom.Place ? place.Text : "", fahrenheit.IsChecked == true);
            if (ticket != checking) return;
            weatherNow.Text = report != null ? $"Now {report.Degrees(report.Temperature)}, {WeatherSource.Describe(report.Code).ToLowerInvariant()}, in {report.Place}."
                : choice == WeatherFrom.Here && WeatherLocation.Problem.Length > 0 ? WeatherLocation.Problem
                : choice == WeatherFrom.Place ? "That place was not found, or there is no connection." : "The weather could not be read. Check the connection.";
        }
        where.SelectionChanged += (_, _) => CheckWeather();
        place.LostKeyboardFocus += (_, _) => CheckWeather();
        place.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) CheckWeather(); };
        fahrenheit.Checked += (_, _) => CheckWeather(); fahrenheit.Unchecked += (_, _) => CheckWeather();
        weatherNow.Loaded += (_, _) => CheckWeather();
        Hint("Only while weather is shown, Belie sends open-meteo.com the place you chose or, for where you are, your position from Windows rounded to about a kilometre.");
    }

    private void PulseSettings(TopBarSettings settings)
    {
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
    }
}
