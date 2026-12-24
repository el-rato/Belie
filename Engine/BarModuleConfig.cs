using System.Globalization;
using System.Text.RegularExpressions;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine;

/// <summary>
/// The config file of one module, topbar.clock.conf, which holds everything about it that can be changed: what it shows,
/// how it looks and what clicks do. Lines are "key = value", and a line starting with # is off. The file has the last word
/// over what topbar.json keeps, and changing it from the app leaves every other line, such as someone's notes, as it is.
/// </summary>
internal static partial class BarModuleConfig
{
    /// <summary>One thing that can be changed. Values are text as the file has it.</summary>
    internal sealed record Key(string Name, string About, string Example, Func<BarModule, TopBarSettings, string> Get, Action<BarModule, TopBarSettings, string> Set)
    {
        /// <summary>The value the way Belie writes it, or null when it means nothing here.</summary>
        public Func<string, string?> Read { get; init; } = value => value;
        /// <summary>What it is while its line is off.</summary>
        public string Usual { get; init; } = "";
        public Part Part { get; init; } = Part.Shows;
        /// <summary>The style property a value is for, which decides whether it works.</summary>
        public string? Property { get; init; }
    }

    internal enum Part { Shows, Look, Clicks, Stylesheet }

    internal static readonly (string Name, string Command)[] Actions =
    {
        ("Choose a wallpaper", "belie:wallpapers"), ("Next wallpaper", "belie:next-wallpaper"), ("Previous wallpaper", "belie:previous-wallpaper"),
        ("Play or pause", "belie:play"), ("Next track", "belie:next-track"), ("Previous track", "belie:previous-track"),
        ("Mute", "belie:mute"), ("Louder", "belie:volume-up"), ("Quieter", "belie:volume-down"),
        ("Next workspace", "belie:next-workspace"), ("Previous workspace", "belie:previous-workspace"), ("Bar settings", "belie:settings")
    };

    /// <summary>What someone would open from this module, listed first in its file.</summary>
    internal static (string Name, string Command)[] ActionsFor(BarModuleKind kind) => kind switch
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

    private static readonly Dictionary<BarModuleKind, Key[]> Built = new();

    /// <summary>Only what does something for this kind of module.</summary>
    internal static IReadOnlyList<Key> Keys(BarModuleKind kind)
    {
        lock (Built) return Built.TryGetValue(kind, out var keys) ? keys : Built[kind] = Shows(kind).Concat(LookOf(kind)).Concat(Clicks(kind)).Append(NameKey).ToArray();
    }

    private static string Unended(string value) => value.TrimEnd(';').TrimEnd();

    // Colors, fonts and spacing, the same words a stylesheet has.
    private static Key Style(string name, string example, string about) => new(name, about, example,
        (module, _) => module.Style.GetValueOrDefault(name, ""), (module, _, value) => { if (value.Length == 0) module.Style.Remove(name); else module.Style[name] = value; })
        { Part = Part.Look, Property = name, Read = Unended };

    private static readonly Key[] LookKeys =
    {
        new("icon", "Any symbol or Nerd Font icon in place of the usual one; - for none", "★", (module, _) => module.Icon, (module, _, value) => module.Icon = value) { Part = Part.Look },
        new("format", "What goes around the reading", "{icon} {value}", (module, _) => module.Format, (module, _, value) => module.Format = value) { Part = Part.Look },
        Style("color", "#88c0d0", "Text color: a #hex color, @accent, @text, or linear-gradient(90deg, #f0f, #0ff)"),
        Style("icon-color", "@accent", "Icon color"),
        Style("background", "alpha(@accent, .2)", "What is behind it: a color, a gradient, or none"),
        Style("font-family", "Cascadia Mono, Consolas", "Font; the first one you have is used"),
        Style("font-size", "15px", "Text size"),
        Style("font-weight", "bold", "lighter, normal, 500, 600 or bold"),
        Style("font-style", "italic", "italic or normal"),
        Style("border", "1px solid @accent", "A line around it"),
        Style("border-radius", "10px", "How round its corners are"),
        Style("padding", "0 10px", "Space inside: top and bottom, then the sides"),
        Style("margin", "4px 0", "Space around it"),
        Style("min-width", "60px", "The least width, so it stops moving as the reading changes"),
        Style("opacity", "0.8", "From 0 to 1"),
    };

    private static IEnumerable<Key> LookOf(BarModuleKind kind)
    {
        IEnumerable<Key> Only(params string[] names) => LookKeys.Where(key => names.Contains(key.Name));
        IEnumerable<Key> Without(params string[] names) => LookKeys.Where(key => !names.Contains(key.Name));
        return kind switch
        {
            BarModuleKind.Separator => Only("color", "margin", "opacity"),
            BarModuleKind.Workspaces or BarModuleKind.Visualizer => Only("color", "background", "border", "border-radius", "padding", "margin", "opacity"),
            BarModuleKind.Island => Pulse(),
            // These have no reading for a format to go around, or no icon.
            BarModuleKind.Team => Without("icon", "format", "icon-color"),
            BarModuleKind.Media or BarModuleKind.Wallpaper or BarModuleKind.Text or BarModuleKind.Launcher or BarModuleKind.System => Without("format"),
            _ => LookKeys
        };
    }

    /// <summary>Pulse's look was kept among the bar's settings before it had a file. A style of the module's own won over those.</summary>
    private static IEnumerable<Key> Pulse()
    {
        Key Both(string name, Func<TopBarSettings, string> get, Action<TopBarSettings> clear)
        {
            var style = LookKeys.First(key => key.Name == name);
            return style with
            {
                Get = (module, settings) => style.Get(module, settings) is { Length: > 0 } own ? own : get(settings),
                Set = (module, settings, value) => { clear(settings); style.Set(module, settings, value); }
            };
        }
        yield return Both("color", settings => settings.IslandTextColor, settings => settings.IslandTextColor = "");
        yield return Both("background", settings => settings.IslandBackground, settings => settings.IslandBackground = "");
        yield return Both("icon-color", settings => settings.IslandAccentColor, settings => settings.IslandAccentColor = "") with { About = "Color of its icons, meters and visualizer" };
        yield return Both("font-family", settings => settings.IslandFont, settings => settings.IslandFont = "");
        yield return Both("font-size", _ => "", _ => { });
        yield return Both("font-weight", settings => settings.IslandBold ? "bold" : "", settings => settings.IslandBold = false);
        yield return Both("border", _ => "", _ => { });
        yield return Both("border-radius", _ => "", _ => { });
    }

    private static IEnumerable<Key> Clicks(BarModuleKind kind)
    {
        static Key Command(string name, Func<BarModule, string> get, Action<BarModule, string> set) => new(name, "", "", (module, _) => get(module), (module, _, value) => set(module, value)) { Part = Part.Clicks };
        // The click of these is what they are for.
        if (kind is not (BarModuleKind.Workspaces or BarModuleKind.Launcher)) yield return Command("click", module => module.OnClick, (module, value) => module.OnClick = value);
        yield return Command("right-click", module => module.OnRightClick, (module, value) => module.OnRightClick = value);
        yield return Command("middle-click", module => module.OnMiddleClick, (module, value) => module.OnMiddleClick = value);
        yield return Command("scroll-up", module => module.OnScrollUp, (module, value) => module.OnScrollUp = value);
        yield return Command("scroll-down", module => module.OnScrollDown, (module, value) => module.OnScrollDown = value);
    }

    private static string Plain(string value) => string.Concat(value.Where(letter => char.IsLetterOrDigit(letter) || letter is '-' or '_'));
    private static readonly Key NameKey = new("name", "A name for the stylesheet, where it is then #custom-mine", "mine", (module, _) => module.Name, (module, _, value) => module.Name = value)
        { Part = Part.Stylesheet, Read = Plain };

    /// <summary>What a file for this kind is called, before any number that keeps two apart.</summary>
    internal static string FileName(BarModuleKind kind) => kind switch
    {
        BarModuleKind.Island => "pulse", BarModuleKind.Media => "music", BarModuleKind.Cpu => "processor", BarModuleKind.ScreenTime => "screen-time",
        BarModuleKind.KeepAwake => "keep-awake", BarModuleKind.Title => "window-title", _ => kind.ToString().ToLowerInvariant()
    };

    /// <summary>It becomes part of a path, so nothing else is let through. The bar's own file is not for a module.</summary>
    internal static bool IsFileName(string? name) => name != null && name != BarConfig.FileName && Regex.IsMatch(name, @"\A[a-z0-9-]{1,40}\z");

    /// <summary>What a file has for a key: the last line that counts, the way Belie writes it, or the usual value.</summary>
    private static string InFile(IEnumerable<(int Index, string Name, string Value)> lines, Key key)
        => lines.LastOrDefault(line => line.Name == key.Name) is { Name: not null } line ? key.Read(line.Value) ?? key.Usual : key.Usual;

    /// <summary>What a key is now, the way Belie writes it.</summary>
    internal static string Now(Key key, BarModule module, TopBarSettings settings) => key.Read(key.Get(module, settings).ReplaceLineEndings(" ").Trim()) ?? key.Usual;

    /// <summary>What the lines have for a key.</summary>
    internal static string Said(string text, Key key) => InFile(Lines(text), key);

    /// <summary>Gives the module what the file says. What the file leaves out is as usual.</summary>
    internal static void Apply(string text, BarModule module, TopBarSettings settings) => Apply(text, Keys(module.Kind), module, settings);

    internal static void Apply(string text, IReadOnlyList<Key> keys, BarModule module, TopBarSettings settings)
    {
        var lines = Lines(text).ToArray();
        foreach (var key in keys) key.Set(module, settings, InFile(lines, key));
    }

    /// <summary>What in the file is not understood, by line.</summary>
    internal static List<string> Problems(string text, BarModuleKind kind, BarPalette palette) => Problems(text, Keys(kind), "this module", palette);

    internal static List<string> Problems(string text, IReadOnlyList<Key> keys, string whose, BarPalette palette)
    {
        var problems = new List<string>();
        var number = 0;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            number++;
            if (line.Trim() is not { Length: > 0 } content || content[0] == '#') continue;
            if (Lines(line).FirstOrDefault() is not { Name.Length: > 0 } entry) problems.Add($"Line {number}: “{content}” is not a “key = value” line.");
            else if (keys.FirstOrDefault(key => key.Name == entry.Name) is not { } key) problems.Add($"Line {number}: {whose} has no “{entry.Name}”.");
            else if (entry.Value.Length == 0) continue;
            else if (key.Read(entry.Value) is not { } value || key.Property != null && !new BarLook().Set(key.Property, value, palette, 13))
                problems.Add($"Line {number}: “{entry.Value}” does not work for {entry.Name}." + (key.Part == Part.Shows ? " " + key.About + "." : ""));
        }
        return problems;
    }

    internal static IEnumerable<(int Index, string Name, string Value)> Lines(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim().TrimStart('\uFEFF');
            var split = line.IndexOf('=');
            if (line.Length == 0 || line[0] == '#' || split <= 0) continue;
            yield return (i, line[..split].Trim().ToLowerInvariant(), line[(split + 1)..].Trim());
        }
    }

    /// <summary>A new file: every key this module has, with what it does and what it is now.</summary>
    internal static string Template(BarModule module, TopBarSettings settings, string name)
    {
        IReadOnlyList<Key> Of(Part part) => Keys(module.Kind).Where(key => key.Part == part).ToArray();
        return Template($"{name} on Belie's top bar", "under Top bar, Modules", Keys(module.Kind), module, settings,
            ("What it shows and does", Of(Part.Shows), Array.Empty<string>()), ("Look", Of(Part.Look), Array.Empty<string>()),
            ("Clicks and scrolling", Of(Part.Clicks), new[] { "An app, a file, a web address, or one of these. Off, it does what it usually does." }
                .Concat(ActionsFor(module.Kind).Concat(Actions).Select(action => $"  {action.Command,-26} {action.Name}")).ToArray()),
            ("Stylesheet", Of(Part.Stylesheet), Array.Empty<string>()));
    }

    internal static string Template(string what, string where, IReadOnlyList<Key> all, BarModule module, TopBarSettings settings, params (string Title, IReadOnlyList<Key> Keys, string[] About)[] sections)
    {
        var text = new System.Text.StringBuilder();
        void Say(string line = "") => text.Append(line).Append('\n');
        Say($"# {what}. The bar follows when you save this file.");
        Say("# A line that starts with # is off: take the # away to use it.");
        Say($"# Ready-made looks are in Belie, {where}. Choosing one there changes the lines it needs here.");
        Say();
        foreach (var (title, keys, about) in sections.Where(section => section.Keys.Count > 0))
        {
            Say($"# ---------- {title} ----------");
            foreach (var line in about) Say("# " + line);
            Say();
            foreach (var key in keys)
            {
                if (key.About.Length > 0) Say("# " + key.About);
                // A setting shows what it is; a style is off until it is wanted.
                Say(key.Usual.Length > 0 ? $"{key.Name} = {key.Usual}" : $"# {key.Name} = {key.Example}".TrimEnd());
                if (key.About.Length > 0) Say();
            }
            if (keys[^1].About.Length == 0) Say();
        }
        return Write(text.ToString().TrimEnd('\n') + "\n", all, module, settings);
    }

    /// <summary>Brings the file in line with the module, touching only the lines that differ.</summary>
    internal static string Write(string text, BarModule module, TopBarSettings settings) => Write(text, Keys(module.Kind), module, settings);

    internal static string Write(string text, IReadOnlyList<Key> keys, BarModule module, TopBarSettings settings)
    {
        var ending = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.ReplaceLineEndings("\n").Split('\n').ToList();
        foreach (var key in keys)
        {
            var value = Now(key, module, settings);
            var on = Lines(string.Join('\n', lines)).Where(line => line.Name == key.Name).ToArray();
            if (InFile(on, key) == value) continue;
            if (value.Length == 0) { foreach (var line in on) lines[line.Index] = "# " + lines[line.Index].TrimStart(); continue; }
            // The last line for a key is the one that counts.
            var at = on.Length > 0 ? on[^1].Index : lines.FindIndex(line => Regex.IsMatch(line, @"\A\s*#\s*" + Regex.Escape(key.Name) + @"\s*=", RegexOptions.IgnoreCase));
            if (at >= 0) lines[at] = $"{key.Name} = {value}";
            else lines.Insert(lines.Count > 0 && lines[^1].Length == 0 ? lines.Count - 1 : lines.Count, $"{key.Name} = {value}");
        }
        return string.Join(ending, lines);
    }
}
