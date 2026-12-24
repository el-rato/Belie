using System.Globalization;
using System.Text.RegularExpressions;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine;

/// <summary>What each kind of module can show and do. What the choices mean on the bar is in TopBarWindow.Options.cs.</summary>
internal static partial class BarModuleConfig
{
    private static Key One(string name, string about, (string Word, string Value)[] words, Func<BarModule, TopBarSettings, string> get, Action<BarModule, TopBarSettings, string> set)
    {
        string Word(string value) => words.FirstOrDefault(word => word.Value.Equals(value, StringComparison.OrdinalIgnoreCase)) is { Word: not null } found ? found.Word : words[0].Word;
        return new(name, $"{about}: {string.Join(", ", words[..^1].Select(word => word.Word))} or {words[^1].Word}", words[0].Word,
            (module, settings) => Word(get(module, settings)), (module, settings, value) => set(module, settings, words.First(word => word.Word == value).Value))
            { Usual = words[0].Word, Read = value => words.FirstOrDefault(word => word.Word.Equals(value, StringComparison.OrdinalIgnoreCase)).Word };
    }

    /// <summary>A choice kept in the module. The first word is the usual one.</summary>
    private static Key Word(string name, string option, string about, params (string Word, string Value)[] words)
        => One(name, about, words, (module, _) => module.Option(option, words[0].Value), (module, _, value) => module.SetOption(option, value, words[0].Value));

    /// <summary>A choice kept in the bar's settings.</summary>
    private static Key Word<T>(string name, string about, Func<TopBarSettings, T> get, Action<TopBarSettings, T> set, params (string Word, T Value)[] words) where T : struct, Enum
        => One(name, about, words.Select(word => (word.Word, word.Value.ToString())).ToArray(), (_, settings) => get(settings).ToString(), (_, settings, value) => set(settings, Enum.Parse<T>(value)))
            with { Usual = words.First(word => word.Value.Equals(get(new TopBarSettings()))).Word };

    private static (string Word, string Value)[] YesNo => new[] { ("yes", "true"), ("no", "false") };

    private static Key Yes(string name, string option, string about, bool usual)
        => One(name, about, YesNo, (module, _) => module.Option(option, usual) ? "true" : "false", (module, _, value) => module.SetOption(option, value, usual ? "true" : "false")) with { Usual = usual ? "yes" : "no" };

    private static Key Yes(string name, string about, Func<TopBarSettings, bool> get, Action<TopBarSettings, bool> set)
        => One(name, about, YesNo, (_, settings) => get(settings) ? "true" : "false", (_, settings, value) => set(settings, value == "true")) with { Usual = get(new TopBarSettings()) ? "yes" : "no" };

    private static Key Number(string name, string about, double low, double high, string unit, double usual, Func<BarModule, TopBarSettings, double> get, Action<BarModule, TopBarSettings, double> set)
    {
        string Say(double value) => Math.Round(Math.Clamp(value, low, high), 2).ToString(CultureInfo.InvariantCulture) + unit;
        double? Take(string text) => Regex.Match(text, @"\A(\d+(?:\.\d+)?)\s*(\S*)\z") is { Success: true } match && (match.Groups[2].Length == 0 || match.Groups[2].Value.Equals(unit.Trim(), StringComparison.OrdinalIgnoreCase))
            ? double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;
        string Plain(double value) => value.ToString(CultureInfo.InvariantCulture);
        return new(name, $"{about}, from {Plain(low)} to {Plain(high)}", Say(usual), (module, settings) => Say(get(module, settings)), (module, settings, value) => set(module, settings, Take(value)!.Value))
            { Usual = Say(usual), Read = text => Take(text) is { } value ? Say(value) : null };
    }

    private static Key Number(string name, string option, string about, double usual, double low, double high, string unit)
        => Number(name, about, low, high, unit, usual, (module, _) => module.Option(option, usual, low, high),
            (module, _, value) => module.SetOption(option, value.ToString(CultureInfo.InvariantCulture), usual.ToString(CultureInfo.InvariantCulture)));

    private static Key Number(string name, string about, double low, double high, string unit, Func<TopBarSettings, double> get, Action<TopBarSettings, double> set)
        => Number(name, about, low, high, unit, get(new TopBarSettings()), (_, settings) => get(settings), (_, settings, value) => set(settings, value));

    private static Key Words(string name, string about, string example, Func<BarModule, TopBarSettings, string> get, Action<BarModule, TopBarSettings, string> set) => new(name, about, example, get, set);

    private static Key Text(string about, string example) => Words("text", about, example, (module, _) => module.Text, (module, _, value) => module.Text = value);

    private static Key Moment(string name, string about, string example, Func<TopBarSettings, string> get, Action<TopBarSettings, string> set)
        => Words(name, about, example, (_, settings) => get(settings), (_, settings, value) => set(settings, value)) with
        {
            Read = value =>
            {
                if (value.Length == 0) return value;
                try { DateTime.Now.ToString(value.Length == 1 ? "%" + value : value, CultureInfo.CurrentCulture); return value; }
                catch (FormatException) { return null; }
            }
        };

    private static readonly Key LongestWidth = Number("longest-width", "width", "The most room it takes; 0 is as much as it needs", 0, 0, 800, "px");
    private static Key ShowAs => Word("show-as", "gauge", "Draw it as", ("number", "text"), ("ring", "ring"), ("line", "line"));
    private static Key RedFrom(string of) => Number("red-from", "warn", $"Turns red from this much {of}; 0 is never", 0, 0, 100, "%");
    private static Key VolumeStep => Number("scroll-step", "step", "How much each scroll changes the volume", 2, 1, 20, "%");

    private static IEnumerable<Key> Shows(BarModuleKind kind) => kind switch
    {
        BarModuleKind.Workspaces => new[]
        {
            Word("labels", "Draw them as", settings => settings.WorkspaceLabels, (settings, value) => settings.WorkspaceLabels = value,
                ("numbers", WorkspaceLabelStyle.Numbers), ("dots", WorkspaceLabelStyle.Dots), ("pill", WorkspaceLabelStyle.Pills), ("roman", WorkspaceLabelStyle.Roman), ("names", WorkspaceLabelStyle.Names)),
            Number("dot-size", "With labels = pill, the size of a dot", 2, 32, "px", settings => settings.WorkspaceDot, (settings, value) => settings.WorkspaceDot = value),
            Number("open-length", "With labels = pill, how long the open workspace's is", 2, 96, "px", settings => settings.WorkspaceDotOpen, (settings, value) => settings.WorkspaceDotOpen = value),
            Number("dot-spacing", "With labels = pill, the space between them", 0, 48, "px", settings => settings.WorkspaceSpacing, (settings, value) => settings.WorkspaceSpacing = value),
            Yes("hide-empty", "Leave out workspaces without windows", settings => settings.HideEmptyWorkspaces, (settings, value) => settings.HideEmptyWorkspaces = value),
            Yes("scroll-changes", "scrolls", "Scrolling goes to the next workspace", true),
        },
        BarModuleKind.Title => new[] { Word("show", "show", "Show the whole title, without the app's name, or only the app", ("all", ""), ("document", "document"), ("app", "app")), LongestWidth },
        BarModuleKind.Clock => new[]
        {
            Yes("24-hour", "21:41 instead of 9:41 PM", settings => settings.Use24Hour, (settings, value) => settings.Use24Hour = value),
            Moment("time-format", "A format of your own: HH:mm:ss, h:mm tt, ddd HH:mm", "HH:mm:ss", settings => settings.ClockFormat, (settings, value) => settings.ClockFormat = value),
            Word("date-beside", "date", "Show the date beside the time; auto is only without a Date module", ("auto", ""), ("always", "yes"), ("never", "no")),
        },
        BarModuleKind.Date => new[]
        {
            Moment("date-format", "A format of your own: dddd d MMMM, dd/MM/yyyy, yyyy-MM-dd", "dddd d MMMM", settings => settings.DateFormat, (settings, value) => settings.DateFormat = value),
            Yes("week-number", "week", "Add the number of the week", false),
        },
        BarModuleKind.Media => new[]
        {
            Word("show-as", "What it shows", settings => settings.MediaStyle, (settings, value) => settings.MediaStyle = value,
                ("cover-and-title", BarMediaStyle.Cover), ("title", BarMediaStyle.Text), ("buttons", BarMediaStyle.Controls), ("cover", BarMediaStyle.CoverOnly)),
            Number("longest-width", "The most room it takes", 80, 600, "px", settings => settings.MediaWidth, (settings, value) => settings.MediaWidth = value),
            Yes("artist", "artist", "Show the artist after the title", true),
            Yes("mark", "mark", "Show whether it plays or is paused", true),
            Yes("hide-while-paused", "hides", "Leave the bar while nothing plays", false),
            Word("on-click", "A click opens the player, or plays and pauses", settings => settings.MediaClick, (settings, value) => settings.MediaClick = value, ("player", BarMediaClick.Player), ("play-pause", BarMediaClick.PlayPause)),
            Word("player", "The player a click opens", settings => settings.PlayerLayout, (settings, value) => settings.PlayerLayout = value,
                Enum.GetValues<NowPlayingLayout>().Select(layout => (layout.ToString().ToLowerInvariant(), layout)).ToArray()),
            Yes("scroll-changes", "scrolls", "Scrolling goes to the next track", true),
        },
        BarModuleKind.Visualizer => new[]
        {
            Word("shape", "Draw the sound as", settings => settings.VisualizerSkin, (settings, value) => settings.VisualizerSkin = value,
                Enum.GetValues<SpectrumSkin>().Where(skin => skin is not (SpectrumSkin.Ring or SpectrumSkin.Arc or SpectrumSkin.Radial)).Select(skin => (skin.ToString().ToLowerInvariant(), skin)).ToArray()),
            Number("bars", "How many", 3, 64, "", settings => settings.VisualizerBars, (settings, value) => settings.VisualizerBars = (int)Math.Round(value)),
            Number("width", "How wide", 16, 600, "px", settings => settings.VisualizerWidth, (settings, value) => settings.VisualizerWidth = value),
        },
        BarModuleKind.Cpu => new[] { ShowAs, RedFrom("in use") },
        BarModuleKind.Memory => new[] { ShowAs, Word("number", "show", "Percent in use, or GB used or free", ("percent", ""), ("used", "used"), ("free", "free")), RedFrom("in use") },
        BarModuleKind.Disk => new[]
        {
            ShowAs, Word("number", "show", "Percent full, or the space used or free", ("percent", ""), ("used", "used"), ("free", "free")), RedFrom("full"),
            new Key("drive", "Which drive, by its letter; windows is the one Windows is on", "D", (module, _) => module.Option("drive") is { Length: > 0 } drive ? drive : "windows",
                (module, _, value) => module.SetOption("drive", value == "windows" ? "" : value, ""))
                { Usual = "windows", Read = value => value.Equals("windows", StringComparison.OrdinalIgnoreCase) ? "windows" : Regex.IsMatch(value, @"\A[A-Za-z]:?\\?\z") ? value[..1].ToUpperInvariant() : null },
        },
        BarModuleKind.Network => new[]
        {
            Word("show", "show", "Download, upload or both", ("both", ""), ("download", "down"), ("upload", "up")),
            Word("units", "units", "MB/s as downloads show, or Mbps as providers sell", ("bytes", ""), ("bits", "bits")),
            Yes("hide-while-idle", "hides", "Leave the bar while nothing is moving", false),
        },
        BarModuleKind.Volume => new[]
        {
            Word("show", "show", "The icon and the level, or the icon alone", ("level", ""), ("icon", "icon")),
            Word("on-click", "click", "A click opens the volume mixer, or mutes", ("mixer", ""), ("mute", "mute")), VolumeStep,
        },
        BarModuleKind.Battery => new[]
        {
            Word("show", "show", "Show the charge, the time left as Windows guesses it, or both", ("percent", ""), ("time", "time"), ("both", "both")),
            Number("red-from", "low", "Turns red at this charge, and yellow at twice that", 15, 5, 50, "%"),
            Yes("hide-while-plugged-in", "hides", "Leave the bar while plugged in", false),
        },
        BarModuleKind.Uptime => new[]
        {
            Word("show", "show", "1d 4h, 1 day 4 hours, only the days, or when Windows started", ("short", ""), ("long", "long"), ("days", "days"), ("since", "since")),
            Number("red-after", "warn", "Turns red after this many days, as a reminder to restart; 0 is never", 0, 0, 60, " days"),
        },
        BarModuleKind.Weather => new[]
        {
            Word("show", "show", "The temperature, and with it the weather, what it feels like or the place", ("temperature", ""), ("words", "words"), ("feels", "feels"), ("place", "place")),
            Words("place", "The place to show; off, it is where you are, if you let Belie know that", "Lisbon", (_, settings) => settings.WeatherPlace.Trim(), (_, settings, value) => settings.WeatherPlace = value),
            Yes("fahrenheit", "Fahrenheit instead of Celsius", settings => settings.WeatherFahrenheit, (settings, value) => settings.WeatherFahrenheit = value),
        },
        BarModuleKind.Island => new[]
        {
            Word("shape", "A pill that floats, or a notch on the screen's edge", settings => settings.IslandShape, (settings, value) => settings.IslandShape = value, ("island", IslandShape.Island), ("notch", IslandShape.Notch)),
            Number("height", "Its height while small; 0 fits the bar", 0, 64, "px", settings => settings.IslandHeight, (settings, value) => settings.IslandHeight = value is > 0 and < 12 ? 12 : value),
            Number("roundness", "How round its ends are", 0, 100, "%", settings => settings.IslandRoundness, (settings, value) => settings.IslandRoundness = value),
            Number("open-width", "How wide it opens", 160, 900, "px", settings => settings.IslandWidth, (settings, value) => settings.IslandWidth = value),
            Number("open-height", "How tall it opens, in bar heights", 1, 4, "", settings => settings.IslandGrowth, (settings, value) => settings.IslandGrowth = value),
            Number("stays-open", "How long it stays open, in seconds", 1, 30, "", settings => settings.IslandSeconds, (settings, value) => settings.IslandSeconds = value),
            Yes("clock", "Show the clock", settings => settings.IslandShowsClock, (settings, value) => settings.IslandShowsClock = value),
            Yes("music", "Show the music", settings => settings.IslandShowsMusic, (settings, value) => settings.IslandShowsMusic = value),
            Yes("music-buttons", "Previous, play and next while it is open", settings => settings.IslandMusicControls, (settings, value) => settings.IslandMusicControls = value),
            Yes("on-track", "Opens for a new track", settings => settings.IslandOnTrack, (settings, value) => settings.IslandOnTrack = value),
            Yes("on-hover", "Opens under the mouse", settings => settings.IslandOnHover, (settings, value) => settings.IslandOnHover = value),
            Yes("on-volume", "Opens when the volume changes", settings => settings.IslandOnVolume, (settings, value) => settings.IslandOnVolume = value),
            Yes("on-workspace", "Opens when the workspace changes", settings => settings.IslandOnWorkspace, (settings, value) => settings.IslandOnWorkspace = value),
            Yes("on-wallpaper", "Opens for a new wallpaper", settings => settings.IslandOnWallpaper, (settings, value) => settings.IslandOnWallpaper = value),
            Yes("on-battery", "Opens for the battery", settings => settings.IslandOnBattery, (settings, value) => settings.IslandOnBattery = value),
            Yes("on-lock-keys", "Opens for Caps Lock and Num Lock", settings => settings.IslandOnLockKeys, (settings, value) => settings.IslandOnLockKeys = value),
            Yes("on-notifications", "Opens for notifications", settings => settings.IslandOnNotifications, (settings, value) => settings.IslandOnNotifications = value),
            Yes("message-text", "Shows what a notification says, not only who it is from", settings => settings.IslandNotificationText, (settings, value) => settings.IslandNotificationText = value),
            Words("ignored-apps", "Apps whose notifications stay off it, with commas between", "Discord, Steam", (_, settings) => string.Join(", ", settings.IslandIgnoredApps),
                (_, settings, value) => settings.IslandIgnoredApps = Listed(value).ToList()) with { Read = value => string.Join(", ", Listed(value)) },
        },
        BarModuleKind.Wallpaper => new[]
        {
            Text("Words beside the icon", "Wallpaper"), Word("on-click", "click", "A click opens the switcher, or goes to the next wallpaper", ("switcher", ""), ("next", "next")),
            Yes("scroll-changes", "scrolls", "Scrolling goes through your wallpapers", true),
        },
        BarModuleKind.Text => new[] { Text("What it says", "Hello"), LongestWidth },
        BarModuleKind.Launcher => new[]
        {
            Text("Its name on the bar", "Explorer"),
            Words("opens", "The app, file or web address it opens, or one of the belie: actions listed below", "explorer.exe", (module, _) => module.Command, (module, _, value) => module.Command = value),
        },
        BarModuleKind.Script => new[]
        {
            Words("command", "What to run. Its first line of output is shown, the rest when you point at it. It runs as you, hidden, for ten seconds at most", "echo Hello", (module, _) => module.Command, (module, _, value) => module.Command = value),
            Number("every", "How often it runs, in seconds", 1, 86400, "", 10, (module, _) => module.Interval, (module, _, value) => module.Interval = (int)Math.Round(value)), LongestWidth,
        },
        BarModuleKind.Separator => new[]
        {
            Word("shape", "shape", "Draw it as", ("line", ""), ("dot", "dot"), ("space", "space")), Text("A symbol instead of the shape", "|"),
            Number("space-width", "size", "With shape = space, how wide it is", 16, 2, 120, "px"),
            // A line and a dot have a usual thickness each, so off is a value of its own here.
            new Key("thickness", "How thick the line or dot is, from 1px to 12px; off, it is 1.5px for a line and 5px for a dot", "2px", (module, _) => module.Option("thick") is { Length: > 0 } thick ? thick + "px" : "",
                (module, _, value) => module.SetOption("thick", value.Replace("px", ""), "")) { Read = Thickness },
            Number("line-height", "length", "How tall the line is, against the bar", 42, 10, 100, "%"), Number("strength", "strength", "How strongly it shows", 30, 5, 100, "%"),
        },
        BarModuleKind.Team => new[] { Word("show", "show", "Show the leader's level, the name too, or only the creature", ("level", ""), ("name", "name"), ("creature", "creature")), Yes("moves", "moves", "The leader moves", true) },
        BarModuleKind.ScreenTime => new[]
        {
            Word("show-as", "Draw it as", settings => settings.ScreenTimeStyle, (settings, value) => settings.ScreenTimeStyle = value, ("ring", ScreenTimeStyle.Ring), ("line", ScreenTimeStyle.Line), ("number", ScreenTimeStyle.Text)),
            Number("daily-limit", "Your limit for a day, which it fills toward; 0 is none", 0, 1440, " min", settings => settings.ScreenTimeLimit, (settings, value) => settings.ScreenTimeLimit = (int)Math.Round(value)),
            Word("number", "show", "Show the time used today, or what is left of the limit", ("used", ""), ("left", "left")),
        },
        BarModuleKind.KeepAwake => new[]
        {
            Word("show", "show", "The icon and On or Off, or the icon alone", ("state", ""), ("icon", "icon")),
            Number("turns-off-after", "minutes", "Lets the computer sleep again after this long; 0 is never", 0, 0, 1440, " min"),
        },
        BarModuleKind.Keyboard => new[] { Word("show", "show", "EN, English or en-US", ("short", ""), ("name", "name"), ("region", "region")) },
        BarModuleKind.Focus => new[]
        {
            Number("length", "minutes", "How long it counts down", 25, 5, 180, " min"), Number("scroll-step", "step", "How much each scroll changes that", 5, 1, 30, " min"),
            Yes("sound", "sound", "A sound when it is over", true),
        },
        BarModuleKind.System => new[] { Text("Words beside the icon", "System"), VolumeStep, Yes("joins-pulse", "joins", "Becomes one with Pulse when it is beside it", true) },
        _ => Array.Empty<Key>()
    };

    private static IEnumerable<string> Listed(string value) => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase);

    private static string? Thickness(string value) => value.Length == 0 ? "" : Regex.Match(value, @"\A(\d+(?:\.\d+)?)\s*(px)?\z") is { Success: true } match
        ? Math.Clamp(double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), 1, 12).ToString(CultureInfo.InvariantCulture) + "px" : null;
}
