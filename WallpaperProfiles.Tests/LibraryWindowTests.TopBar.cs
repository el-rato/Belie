using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using WallpaperProfiles.UI;
using WallpaperProfiles.Workspaces;
using Xunit;

namespace WallpaperProfiles.Tests;

public sealed partial class LibraryWindowTests
{
    private static void CheckTopBar(string dir)
    {
        CheckTopBarSettings(dir);
        // Never shown, so the test run does not reserve space on the real desktop.
        var bar = new TopBarWindow("test");
        var settings = new TopBarSettings { WorkspacesEnabled = true, WorkspaceCount = 3, ShowIcons = false };
        bar.Apply(settings);
        bar.UpdateWorkspaces(new[] { new WorkspaceState(1, true, 1), new WorkspaceState(2, false, 2), new WorkspaceState(3, false, 0) });
        bar.UpdateTitle("Notes"); bar.UpdateMedia(null);
        bar.UpdateSystem(new SystemSnapshot(12, 48, 40, false, 88, false));
        var content = (FrameworkElement)bar.Content;
        var buttons = Within<Button>(content).ToArray();
        Assert.True(buttons.Length >= 3);
        Assert.Equal("Workspace 1, 1 window, open", AutomationProperties.GetName(buttons[0]));
        Assert.Equal("Workspace 2, 2 windows", AutomationProperties.GetName(buttons[1]));
        int? chosen = null;
        bar.WorkspaceChosen += index => chosen = index;
        buttons[2].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(3, chosen);
        string Text(string name) => Within<TextBlock>(content).Single(text => text.Name == name).Text;
        Assert.Equal("Notes", Text("TopBarTitle"));
        Assert.Equal("CPU 12%", Text("TopBarCpu"));
        Assert.Equal("Vol 40%", Text("TopBarVolume"));
        Assert.Equal("Bat 88%", Text("TopBarBattery"));
        bar.UpdateSystem(new SystemSnapshot(0, 0, 40, true, null, true));
        Assert.Equal("Muted", Text("TopBarVolume"));
        static bool Hidden(DependencyObject? item) => item is UIElement element and not Window && (element.Visibility != Visibility.Visible || Hidden(LogicalTreeHelper.GetParent(item)));
        Assert.True(Hidden(Within<TextBlock>(content).Single(text => text.Name == "TopBarBattery")));
        Assert.False(Hidden(Within<TextBlock>(content).Single(text => text.Name == "TopBarVolume")));
        CheckModuleOptions();
        settings.WorkspaceCount = 2; settings.WorkspaceLabels = WorkspaceLabelStyle.Dots; bar.Apply(settings);
        Assert.Equal(2, Within<Button>(content).Count());
        // Every module, in every style, with every kind of label.
        var every = new TopBarSettings { WorkspacesEnabled = true, WorkspaceCount = 4, WorkspaceNames = new() { "Web", "Code" }, Left = new(), Center = new(), Right = new() };
        foreach (var kind in Enum.GetValues<BarModuleKind>())
            (kind <= BarModuleKind.Title ? every.Left : kind <= BarModuleKind.Date ? every.Center : every.Right).Add(new BarModule(kind) { Text = "Files", Command = "explorer.exe" });
        foreach (var style in Enum.GetValues<TopBarStyle>())
        {
            every.Style = style; every.BarMargin = style == TopBarStyle.Solid ? 0 : 6; every.BorderWidth = style == TopBarStyle.Pills ? 1 : 0;
            every.MediaStyle = (BarMediaStyle)(int)style; every.WorkspaceLabels = (WorkspaceLabelStyle)((int)style + 1);
            bar.Apply(every.Normalize());
            bar.UpdateWorkspaces(Enumerable.Range(1, 4).Select(index => new WorkspaceState(index, index == 1, index % 3)).ToArray());
            bar.UpdateTitle("Notes"); bar.UpdateClock(new DateTime(2026, 11, 25, 9, 30, 0));
            bar.UpdateSystem(new SystemSnapshot(12, 48, 40, false, 88, false, 61, 2_400_000, 120_000, TimeSpan.FromHours(5)));
            bar.UpdateWeather(new WeatherReport("Lisbon", 21, 20, 56, 12, 2, true, false, Array.Empty<WeatherDay>()));
            bar.UpdateMedia(new WidgetStyles.SamplePlayer().ReadAsync(default).Result);
            bar.UpdateConnections(new ConnectionSnapshot("Home", 4, true, true, 2, false));
            content.Measure(new Size(1900, 64)); content.Arrange(new Rect(0, 0, 1900, 50)); content.UpdateLayout();
            // The island shows one thing at a time, and here that is the volume.
            foreach (var kind in Enum.GetValues<BarModuleKind>().Except(new[] { BarModuleKind.Workspaces, BarModuleKind.Visualizer, BarModuleKind.Island }))
                Assert.False(Hidden(Within<TextBlock>(content).FirstOrDefault(text => text.Name == "TopBar" + kind) ?? (DependencyObject)content), kind.ToString());
            if (Environment.GetEnvironmentVariable("BELIE_TOPBAR_EXPORT") is { Length: > 0 } export) Capture(content, Path.Combine(export, $"live-{style}.png"));
            // The sides take the room the middle leaves, and what does not fit is left out whole.
            foreach (var width in new[] { 2600d, 1900, 1500, 900, 300 })
            {
                content.Measure(new Size(width, 64)); content.Arrange(new Rect(0, 0, width, 50)); content.UpdateLayout();
                var rows = Within<BarRow>(content).ToArray();
                foreach (var row in rows)
                {
                    if (width == 2600) Assert.True(row.Omitted.Count == 0, $"{style} {row.ActualWidth} of {row.Firm}: " + string.Join(", ", row.Children.Cast<FrameworkElement>().Select(item => Within<TextBlock>(item).LastOrDefault()?.Name + " " + item.DesiredSize.Width)));
                    foreach (var module in row.Children.Cast<FrameworkElement>().Where(item => item.Visibility == Visibility.Visible).Except(row.Omitted.Cast<FrameworkElement>()))
                        Assert.True(module.TranslatePoint(new Point(module.ActualWidth, 0), row).X <= row.ActualWidth + 2, $"{style} {width}");
                }
                if (width == 300) Assert.NotEmpty(rows[^1].Omitted);
            }
        }
        Assert.Equal(System.Windows.Media.Brushes.Black, TopBarWindow.InkFor(Colors.White));
        Assert.Equal(System.Windows.Media.Brushes.White, TopBarWindow.InkFor(Colors.Navy));
        bar.Close();
    }

    private static void CheckModuleOptions()
    {
        static BarModule With(BarModuleKind kind, params (string Name, string Value)[] options) => new(kind) { Options = options.ToDictionary(option => option.Name, option => option.Value) };
        var bar = new TopBarWindow("test") { IsPreview = true };
        bar.Apply(new TopBarSettings
        {
            AnimationsEnabled = false, ScreenTimeStyle = ScreenTimeStyle.Ring, ScreenTimeLimit = 120, SystemModuleGiven = true,
            Left = new() { With(BarModuleKind.Title, ("show", "app"), ("width", "120")), With(BarModuleKind.Separator, ("shape", "space"), ("size", "40")) },
            Center = new() { With(BarModuleKind.Clock, ("date", "no")), With(BarModuleKind.Date, ("week", "true")) },
            Right = new()
            {
                With(BarModuleKind.Cpu, ("gauge", "ring"), ("warn", "50")), With(BarModuleKind.Memory, ("gauge", "line"), ("show", "used")), With(BarModuleKind.Disk, ("show", "free")),
                With(BarModuleKind.Network, ("show", "down"), ("units", "bits")), With(BarModuleKind.Volume, ("show", "icon"), ("click", "mute"), ("step", "7")),
                With(BarModuleKind.Battery, ("show", "both")), With(BarModuleKind.Uptime, ("show", "days")), With(BarModuleKind.Weather, ("show", "place")), With(BarModuleKind.ScreenTime, ("show", "left"))
            }
        }.Normalize());
        var content = (FrameworkElement)bar.Content;
        string Text(string name) => Within<TextBlock>(content).Single(text => text.Name == name).Text;
        BarFrame Frame(string name) { DependencyObject item = Within<TextBlock>(content).Single(text => text.Name == name); while (item is not BarFrame) item = LogicalTreeHelper.GetParent(item); return (BarFrame)item; }
        const double gb = 1L << 30;
        var reading = new SystemSnapshot(60, 50, 40, false, 88, false, 61, 2_000_000, 120_000, TimeSpan.FromHours(50), 8 * gb, 16 * gb, 200 * gb, 500 * gb, TimeSpan.FromMinutes(130));
        bar.UpdateSystem(reading); bar.UpdateTitle("Report - Q4 - Word"); bar.UpdateClock(new DateTime(2026, 12, 24, 21, 41, 0));
        bar.UpdateWeather(new WeatherReport("Lisbon", 21, 20, 56, 12, 2, true, false, Array.Empty<WeatherDay>()));
        var log = new ScreenTimeLog();
        log.Day(DateTime.Today).Hours[0] = 45 * 60;
        bar.UpdateScreenTime(log);
        Assert.Equal("Word", Text("TopBarTitle")); Assert.Equal(120, Frame("TopBarTitle").MaxWidth);
        Assert.Equal("21:41", Text("TopBarClock")); Assert.EndsWith("W52", Text("TopBarDate"));
        Assert.Equal("60%", Text("TopBarCpu")); Assert.Equal((8.0).ToString("0.0") + " GB", Text("TopBarMemory")); Assert.Equal("200 GB free", Text("TopBarDisk"));
        Assert.Equal($"↓ {16.0:0.0} Mbps", Text("TopBarNetwork")); Assert.Equal("", Text("TopBarVolume")); Assert.Equal("88%  2h 10m", Text("TopBarBattery"));
        Assert.Equal("2 days", Text("TopBarUptime")); Assert.Equal("21° Lisbon", Text("TopBarWeather")); Assert.Equal("1h 15m left", Text("TopBarScreenTime"));
        // The rings are really there, the processor's keeps its icon, and past its mark it warns.
        Assert.True(Within<BarGauge>(Frame("TopBarScreenTime")).Single().Ring); Assert.True(Within<BarGauge>(Frame("TopBarCpu")).Single().Ring);
        Assert.False(Within<BarGauge>(Frame("TopBarMemory")).Single().Ring); Assert.Empty(Within<BarGauge>(Frame("TopBarDisk")));
        Assert.Equal(2, Within<TextBlock>(Frame("TopBarCpu")).Count());
        var warned = Within<TextBlock>(content).Single(text => text.Name == "TopBarCpu");
        Assert.NotEqual(DependencyProperty.UnsetValue, warned.ReadLocalValue(TextBlock.ForegroundProperty));
        bar.UpdateSystem(reading with { Cpu = 20 });
        Assert.Equal(DependencyProperty.UnsetValue, warned.ReadLocalValue(TextBlock.ForegroundProperty));
        int? step = null; var muted = 0;
        bar.VolumeScrolled += by => step = by; bar.MuteClicked += () => muted++;
        Frame("TopBarVolume").RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.MouseWheelEvent });
        Frame("TopBarVolume").RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        Assert.Equal((-7, 1), (step, muted));
        if (Environment.GetEnvironmentVariable("BELIE_TOPBAR_EXPORT") is { Length: > 0 } export)
        {
            content.Measure(new Size(1500, 50)); content.Arrange(new Rect(0, 0, 1500, 40)); content.UpdateLayout();
            Capture(content, Path.Combine(export, "module-options.png"));
        }
        bar.Close();
    }

    private static void CheckTopBarSettings(string dir)
    {
        var store = new TopBarStore(Path.Combine(dir, "topbar.json"));
        var profile = new WallpaperProfile { Name = "Focus" };
        var started = 0;
        var bar = new TopBarPage(store, _ => started++);
        var spaces = new WorkspacesPage(store, () => new[] { profile }, _ => started++);
        T Find<T>(FrameworkElement page, string id) where T : FrameworkElement => Within<T>(page).Single(item => AutomationProperties.GetAutomationId(item) == id);
        Assert.True(bar.SaveNow());
        Assert.False(store.Load().Enabled);
        Assert.Equal(0, started);
        Find<CheckBox>(bar, "TopBarEnabled").IsChecked = true;
        Assert.True(bar.SaveNow());
        Assert.Equal(1, started);
        // Each is optional: the bar does not bring workspaces along, and workspaces do not need the bar.
        Assert.False(store.Load().WorkspacesEnabled);
        Find<CheckBox>(bar, "TopBarEnabled").IsChecked = false; Assert.True(bar.SaveNow());
        Assert.Equal(1, started); Assert.False(store.Load().Runs);
        Find<CheckBox>(spaces, "TopBarWorkspaces").IsChecked = true; Assert.True(spaces.SaveNow());
        Assert.Equal(2, started); Assert.False(store.Load().Enabled); Assert.True(store.Load().WorkspacesEnabled);
        Find<CheckBox>(bar, "TopBarEnabled").IsChecked = true; Assert.True(bar.SaveNow());
        Assert.True(store.Load().WorkspacesEnabled);

        Find<ComboBox>(spaces, "TopBarWorkspaceCount").SelectedIndex = 3;
        Find<ComboBox>(spaces, "TopBarShortcuts").SelectedIndex = 2;
        Find<ComboBox>(spaces, "TopBarProfile2").SelectedIndex = 1;
        Find<TextBox>(spaces, "TopBarName2").Text = "Mail";
        Assert.True(Find<CheckBox>(spaces, "TopBarStickyPopouts").IsChecked); Assert.True(Find<CheckBox>(spaces, "TopBarAnimations").IsChecked);
        Find<CheckBox>(spaces, "TopBarStickyPopouts").IsChecked = false;
        Find<CheckBox>(spaces, "TopBarAnimations").IsChecked = false;
        Find<ComboBox>(spaces, "TopBarMotion").SelectedIndex = 1;
        Find<Slider>(spaces, "TopBarAnimationSpeed").Value = 150;
        Find<TextBox>(spaces, "TopBarPinnedApps").Text = "Spotify.exe, Discord";
        Assert.True(spaces.SaveNow());
        var saved = store.Load();
        Assert.False(saved.StickyPopouts); Assert.False(saved.AnimationsEnabled); Assert.Equal(1.5, saved.AnimationSpeed);
        Assert.True(saved.Enabled); Assert.Equal(4, saved.WorkspaceCount);
        Assert.Equal(WorkspaceShortcutModifier.None, saved.Shortcuts); Assert.Equal(WorkspaceMotion.Vertical, saved.Motion);
        Assert.Equal(profile.Id, saved.WorkspaceProfiles[2]); Assert.Equal("Mail", saved.WorkspaceName(2));
        Assert.Equal(new[] { "Spotify", "Discord" }, saved.PinnedApps);

        // The other page was open all along and must not undo any of that.
        void Put(string file, string key, string value) => File.WriteAllLines(file, File.ReadAllLines(file).Where(line => !line.StartsWith(key + " =")).Append(key + " = " + value));
        var barFile = bar.PrepareBarConfig()!;
        Assert.Equal("topbar.bar.conf", Path.GetFileName(barFile));
        Put(barFile, "accent", "pink"); Put(barFile, "height", "44px"); bar.FollowConfig();
        Assert.Contains("accent", Find<TextBlock>(bar, "BarConfigProblems").Text);
        Assert.Equal("#DDF79D", store.Load().AccentColor); Assert.Equal(44, store.Load().Height);
        Put(barFile, "accent", "#FF88AA");
        Assert.True(bar.SaveNow());
        Assert.Equal("#FF88AA", store.Load().AccentColor); Assert.Equal(4, store.Load().WorkspaceCount); Assert.Equal("Mail", store.Load().WorkspaceName(2));
        // The clock's settings are in the clock's own editor.
        Assert.DoesNotContain(Within<TextBox>(bar), item => AutomationProperties.GetAutomationId(item) == "TopBarClockFormat");
        bar.Edit(bar.Modules(1).Single(module => module.Kind == BarModuleKind.Clock));
        var clockFile = bar.PrepareConfig(bar.Modules(1).Single(module => module.Kind == BarModuleKind.Clock))!;
        Put(clockFile, "time-format", "%"); bar.FollowConfig();
        Assert.Contains("time-format", Find<TextBlock>(bar, "ModuleConfigProblems").Text); Assert.Equal("", store.Load().ClockFormat);
        // The page saves other things while the file is being changed, and must not undo that.
        Put(clockFile, "time-format", "HH:mm:ss");
        Assert.True(bar.SaveNow());
        Assert.Equal("HH:mm:ss", store.Load().ClockFormat);
        bar.Edit(bar.Modules(0).Single(module => module.Kind == BarModuleKind.Title));
        var titleFile = bar.PrepareConfig(bar.Modules(0).Single(module => module.Kind == BarModuleKind.Title))!;
        Put(titleFile, "show", "document");
        Assert.Equal("document", store.Load().Modules.Single(module => module.Kind == BarModuleKind.Title).Option("show"));
        Assert.True(bar.SaveNow());
        Assert.Contains("show = document", File.ReadAllLines(titleFile)); Assert.Contains("time-format = HH:mm:ss", File.ReadAllLines(clockFile));
        Put(titleFile, "show", "all");
        bar.Edit(null);
        Assert.True(bar.SaveNow());
        Assert.Empty(store.Load().Modules.Single(module => module.Kind == BarModuleKind.Title).Options);
        // What the Workspaces page changes goes into the module's file, which would undo it otherwise.
        bar.Edit(bar.Modules(0).Single(module => module.Kind == BarModuleKind.Workspaces));
        var spacesFile = bar.PrepareConfig(bar.Modules(0).Single(module => module.Kind == BarModuleKind.Workspaces))!;
        spaces.Reload();
        Find<Slider>(spaces, "TopBarDot").Value = 11; Find<CheckBox>(spaces, "TopBarHideEmpty").IsChecked = true;
        Assert.True(spaces.SaveNow());
        Assert.Equal((11d, true), (store.Load().WorkspaceDot, store.Load().HideEmptyWorkspaces)); Assert.Contains("dot-size = 11px", File.ReadAllLines(spacesFile));
        Assert.True(bar.SaveNow());
        Assert.Equal(11, store.Load().WorkspaceDot);
        bar.Edit(null);
        void Choose(string look) => Find<Button>(bar, look).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        File.AppendAllText(barFile, "# my own note\n");
        Choose("BarColorsNord");
        Assert.Equal(("#88C0D0", 44d), (store.Load().AccentColor, store.Load().Height));
        Assert.Contains("accent = #88C0D0", File.ReadAllLines(barFile)); Assert.Contains("# my own note", File.ReadAllLines(barFile));
        // Each set leaves the others alone, and what was there can be had back.
        Choose("BarShapeFloating"); Choose("BarTextBold");
        Assert.Equal((TopBarStyle.Solid, 40d, true, "#88C0D0"), (store.Load().Style, store.Load().Height, store.Load().Bold, store.Load().AccentColor));
        Assert.Equal("Chosen", AutomationProperties.GetItemStatus(Find<Button>(bar, "BarShapeFloating")));
        Choose("BarShapeYours");
        Assert.Equal((TopBarStyle.Islands, 44d), (store.Load().Style, store.Load().Height));
        Choose("BarTextUsual");

        // Modules: add, move along and into the next part, and start over from a set.
        Assert.DoesNotContain(bar.Available(), item => item.Kind == BarModuleKind.Clock);
        bar.AddModule(BarModuleKind.Weather, 0); bar.AddModule(BarModuleKind.Text, 0); bar.AddModule(BarModuleKind.Text, 0);
        Assert.DoesNotContain(bar.Available(), item => item.Kind == BarModuleKind.Weather);
        Assert.Contains(bar.Available(), item => item.Kind == BarModuleKind.Text);
        bar.Move(0, 2, -1); bar.Move(0, 4, 1);
        Assert.True(bar.SaveNow());
        Assert.Equal(new[] { BarModuleKind.Workspaces, BarModuleKind.Weather, BarModuleKind.Title, BarModuleKind.Text }, store.Load().Left!.Select(module => module.Kind));
        Assert.Equal(new[] { BarModuleKind.Text, BarModuleKind.Clock }, store.Load().Center!.Select(module => module.Kind));
        // Dragging drops a module at any place in any part: here the weather goes to the right, then back to the front of the left.
        var weather = bar.Modules(0).Single(module => module.Kind == BarModuleKind.Weather);
        bar.MoveTo(weather, 2, 0);
        Assert.Equal(BarModuleKind.Weather, bar.Modules(2)[0].Kind);
        bar.MoveTo(weather, 0, 0);
        bar.MoveTo(bar.Modules(0)[0], 0, 2); // Later in the same part counts from where it was taken out.
        Assert.Equal(new[] { BarModuleKind.Workspaces, BarModuleKind.Weather, BarModuleKind.Title, BarModuleKind.Text }, bar.Modules(0).Select(module => module.Kind));
        // Dropping a module on the bin takes it off the bar.
        var bin = Find<Border>(bar, "TopBarModuleBin");
        var dropped = bar.Modules(0).Last();
        var drop = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { new DataObject("BelieBarModule", dropped), DragDropKeyStates.None, DragDropEffects.Move, bin, new System.Windows.Point(4, 4) }, CultureInfo.InvariantCulture)!;
        drop.RoutedEvent = UIElement.DropEvent;
        bin.RaiseEvent(drop);
        Assert.DoesNotContain(dropped, bar.Modules(0));
        bar.AddModule(BarModuleKind.Text, 0);
        Assert.Equal("wallhaven zpvqyj", BarIsland.WallpaperName(@"C:\Pictures\wallhaven-zpvqyj_1920x1080.png"));
        Assert.Equal("mountain dusk", BarIsland.WallpaperName(@"C:\Pictures\mountain_dusk.jpg"));
        Find<Button>(bar, "TopBarSetEssentials").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.True(bar.SaveNow());
        Assert.Equal(new[] { BarModuleKind.Volume, BarModuleKind.Battery }, store.Load().Right!.Select(module => module.Kind));
        Find<Button>(bar, "TopBarSetEverything").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.True(bar.SaveNow());

        var settings = new SettingsStore(Path.Combine(dir, "transition-settings.json"));
        var chosen = new AppSettings();
        var transitions = new TransitionsPage(settings, chosen, () => Array.Empty<string>());
        Find<Button>(transitions, "TransitionSpiral").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Find<Slider>(transitions, "TransitionSeconds").Value = 3; Find<Slider>(transitions, "TransitionCell").Value = 12; Find<Slider>(transitions, "TransitionAngle").Value = 90;
        Find<CheckBox>(transitions, "TransitionGlow").IsChecked = false;
        Find<TextBox>(transitions, "TransitionGlowColor").Text = "#FF0000";
        Assert.True(transitions.SaveNow());
        Assert.Equal(new TransitionOptions(WallpaperTransitionStyle.Spiral, 3, 12, false, "#FF0000", .05, 90), settings.Load().Transition);
        Find<TextBox>(transitions, "TransitionGlowColor").Text = "";
        Assert.True(transitions.SaveNow());
        // Turning the subject model off is saved and stops it at once; on again, it cuts out what is left.
        Find<CheckBox>(transitions, "SubjectModelOn").IsChecked = false;
        Assert.True(transitions.SaveNow());
        Assert.False(settings.Load().SubjectModelOn);
        Assert.False(SubjectModel.IsOn);
        Find<CheckBox>(transitions, "SubjectModelOn").IsChecked = true;
        Assert.True(transitions.SaveNow());
        Assert.True(settings.Load().SubjectModelOn);
        Assert.True(SubjectModel.IsOn);

        // Several transitions for every profile, and sets of their own for two profiles.
        var calm = Guid.NewGuid(); var loud = Guid.NewGuid(); var plain = Guid.NewGuid();
        var mixed = new TransitionsPage(settings, settings.Load(), () => Array.Empty<string>(), profiles: () => new[] { (calm, "Calm"), (loud, "Loud"), (plain, "Plain") });
        void Click(string style) => Find<Button>(mixed, "Transition" + style).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        void For(Guid profile)
        {
            var target = Find<System.Windows.Controls.ComboBox>(mixed, "TransitionsFor");
            target.SelectedItem = target.Items.Cast<object>().Single(item => item.GetType().GetProperty("Value")!.GetValue(item)!.Equals(profile));
        }
        Click("Fade");
        Find<CheckBox>(mixed, "TransitionsSeveral").IsChecked = true;
        Click("Spiral"); Click("Blinds");
        For(calm); Click("Spiral"); Click("Blinds"); Click("Grow");   // Starts from every profile's three: takes two away, adds one.
        For(loud); Find<CheckBox>(mixed, "TransitionsSeveral").IsChecked = false; Click("Glitch");
        For(plain); Click("Morph"); Find<Button>(mixed, "TransitionsForEveryone").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.True(mixed.SaveNow());
        var kept = settings.Load();
        Assert.Equal(new[] { WallpaperTransitionStyle.Fade, WallpaperTransitionStyle.Spiral, WallpaperTransitionStyle.Blinds }, kept.TransitionsFor(Guid.Empty));
        Assert.Equal(new[] { WallpaperTransitionStyle.Fade, WallpaperTransitionStyle.Grow }, kept.TransitionsFor(calm));
        Assert.Equal(new[] { WallpaperTransitionStyle.Glitch }, kept.TransitionsFor(loud));
        Assert.Equal(kept.TransitionsFor(Guid.Empty), kept.TransitionsFor(plain));
        Assert.False(kept.ProfileTransitions.ContainsKey(plain));
        var random = new Random(3);
        var played = Enumerable.Range(0, 60).Select(_ => kept.TransitionFor(calm, random).Style).ToHashSet();
        Assert.Equal(new HashSet<WallpaperTransitionStyle> { WallpaperTransitionStyle.Fade, WallpaperTransitionStyle.Grow }, played);
        Assert.Equal(3, kept.TransitionFor(loud, random).Seconds);
        // A page opened later shows what was saved, and a profile that has gone is forgotten.
        var reopened = new TransitionsPage(settings, settings.Load(), () => Array.Empty<string>(), profiles: () => new[] { (loud, "Loud") });
        string Status(string style) => System.Windows.Automation.AutomationProperties.GetItemStatus(Find<Button>(reopened, "Transition" + style));
        Assert.Equal(("Selected", ""), (Status("Spiral"), Status("Glitch")));
        var shownFor = Find<System.Windows.Controls.ComboBox>(reopened, "TransitionsFor");
        shownFor.SelectedIndex = 1;
        Assert.Equal(("", "Selected"), (Status("Spiral"), Status("Glitch")));
        Assert.True(reopened.SaveNow());
        Assert.False(settings.Load().ProfileTransitions.ContainsKey(calm));
        Assert.True(transitions.SaveNow());

        var export = Environment.GetEnvironmentVariable("BELIE_TOPBAR_EXPORT");
        foreach (var (name, page) in new (string, System.Windows.Controls.UserControl)[] { ("bar", bar), ("workspaces", spaces), ("transitions", transitions) })
        {
            if (name == "bar") bar.Reload(); else if (name == "workspaces") spaces.Reload();
            var window = new Window { Content = page, Width = 860, Height = 760, Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
            window.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "BgBrush");
            window.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "TextPrimaryBrush");
            window.Show();
            var tabs = Within<TabControl>(page).Single();
            for (var tab = 0; tab < tabs.Items.Count; tab++)
            {
                tabs.SelectedIndex = tab;
                PumpUntil(() => true); window.UpdateLayout();
                if (!string.IsNullOrEmpty(export)) Capture((FrameworkElement)page, Path.Combine(export, $"{name}-{tab}.png"));
            }
            if (page == transitions)
            {
                tabs.SelectedIndex = 0; PumpUntil(() => true);
                var preview = Within<TransitionPreview>(page).Single();
                foreach (var style in Enum.GetValues<WallpaperTransitionStyle>())
                {
                    var asked = false;
                    preview.Options = () => { asked = true; return new TransitionOptions(style, .3, 8); };
                    preview.Play();
                    PumpUntil(() => asked);
                    PumpUntil(() => !preview.IsPlaying);
                }
                preview.Options = () => new TransitionOptions(WallpaperTransitionStyle.Spiral, 3, 8);
                preview.Play(); PumpUntil(() => preview.IsPlaying);
                if (!string.IsNullOrEmpty(export))
                {
                    var until = DateTime.UtcNow.AddSeconds(1.5); PumpUntil(() => DateTime.UtcNow > until);
                    Capture(page, Path.Combine(export, "transitions-playing.png"));
                }
            }
            window.Close();
        }
        Assert.False(Within<TransitionPreview>(transitions).Single().IsPlaying);
    }

    private static void Capture(FrameworkElement element, string path)
    {
        var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(path);
        encoder.Save(output);
    }

    private static IEnumerable<T> Within<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in Within<T>(child)) yield return nested;
        }
    }
}
