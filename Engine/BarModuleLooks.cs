using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine;

/// <summary>A ready-made look for one kind of module, written as its config file would have it.</summary>
internal sealed record BarModuleLook(string Name, string Config = "")
{
    /// <summary>
    /// What choosing a look changes: icon, colors, fonts and spacing, and those settings that any look of this kind chooses,
    /// such as the ring. The rest, such as limits, clicks and the name in the stylesheet, stays.
    /// </summary>
    public static IReadOnlyList<BarModuleConfig.Key> Keys(BarModuleKind kind) => Chosen(For(kind), BarModuleConfig.Keys(kind), key => key.Part == BarModuleConfig.Part.Look);

    /// <summary>The keys that any of these looks chooses, and those that are always part of one.</summary>
    public static IReadOnlyList<BarModuleConfig.Key> Chosen(IReadOnlyList<BarModuleLook> looks, IReadOnlyList<BarModuleConfig.Key> keys, Func<BarModuleConfig.Key, bool>? always = null)
    {
        var chosen = looks.SelectMany(look => BarModuleConfig.Lines(look.Config)).Select(line => line.Name).ToHashSet();
        return keys.Where(key => always?.Invoke(key) == true || key.Part == BarModuleConfig.Part.Shows && chosen.Contains(key.Name)).ToArray();
    }

    public void ApplyTo(BarModule module, TopBarSettings settings) => ApplyTo(Keys(module.Kind), module, settings);
    public void ApplyTo(IReadOnlyList<BarModuleConfig.Key> keys, BarModule module, TopBarSettings settings)
    {
        foreach (var key in keys) key.Set(module, settings, BarModuleConfig.Said(Config, key));
    }

    public bool IsOn(BarModule module, TopBarSettings settings) => IsOn(Keys(module.Kind), module, settings);
    public bool IsOn(IReadOnlyList<BarModuleConfig.Key> keys, BarModule module, TopBarSettings settings)
        => keys.All(key => BarModuleConfig.Now(key, module, settings) == BarModuleConfig.Said(Config, key));

    /// <summary>The look there is now, to go back to.</summary>
    public static BarModuleLook Of(string name, IReadOnlyList<BarModuleConfig.Key> keys, BarModule module, TopBarSettings settings)
        => new(name, string.Join('\n', keys.Select(key => $"{key.Name} = {BarModuleConfig.Now(key, module, settings)}")));

    internal static BarModuleLook L(string name, params string[] lines) => new(name, string.Join('\n', lines));

    private const string Mono = "font-family = Cascadia Mono, Consolas";

    private static readonly BarModuleLook Plain = L("Like the bar");

    /// <summary>Made for each kind, the bar's own first.</summary>
    public static IReadOnlyList<BarModuleLook> For(BarModuleKind kind) => Own(kind).Prepend(Plain).ToArray();

    private static BarModuleLook[] Own(BarModuleKind kind) => kind switch
    {
        BarModuleKind.Workspaces => new[]
        {
            L("Dots", "labels = dots"), L("Pill", "labels = pill"), L("Long pill", "labels = pill", "dot-size = 5px", "open-length = 36px", "dot-spacing = 8px"), L("Roman", "labels = roman"),
            L("Tray", "background = alpha(@text, .1)", "border-radius = 12px", "padding = 0 10px", "margin = 4px 0"),
            L("Framed", "border = 1px solid alpha(@accent, .6)", "border-radius = 12px", "padding = 0 10px", "margin = 4px 0"),
            L("Dark dock", "labels = pill", "background = #0b0c0f", "border-radius = 12px", "padding = 0 14px", "margin = 3px 0"),
            L("Faded", "opacity = 0.6"),
        },
        BarModuleKind.Title => new[]
        {
            L("Quiet", "opacity = 0.65"), L("Italic", "font-style = italic", "font-family = Georgia, Cambria", "icon = -"),
            L("Bold", "font-weight = bold", "color = @accent", "icon = -"),
            L("Tab", "background = alpha(@text, .12)", "border-radius = 8px 8px 0 0", "padding = 0 14px", "margin = 5px 0 0 0"),
        },
        BarModuleKind.Clock => new[]
        {
            L("Digital", Mono, "color = #7dff9b", "background = #07130b", "font-weight = bold", "border-radius = 4px", "padding = 0 10px", "margin = 4px 0"),
            L("Headline", "font-size = 18px", "font-weight = bold"),
            L("Badge", "color = @background", "background = @accent", "font-weight = bold", "border-radius = 12px", "padding = 0 12px", "margin = 4px 0"),
            L("Classic", "font-family = Georgia, Cambria", "font-size = 16px", "font-style = italic"),
        },
        BarModuleKind.Date => new[]
        {
            L("Quiet", "opacity = 0.65"), L("Calendar page", "color = #ffffff", "background = #d9483b", "font-weight = bold", "border-radius = 5px", "padding = 0 9px", "margin = 5px 0"),
            L("Diary", "font-family = Georgia, Cambria", "font-style = italic", "icon = -"),
            L("Outline", "border = 1px solid alpha(@text, .4)", "border-radius = 8px", "padding = 0 9px", "margin = 5px 0"),
        },
        BarModuleKind.Media => new[]
        {
            L("Title only", "show-as = title"), L("Buttons", "show-as = buttons"), L("Cover only", "show-as = cover"),
            L("Record sleeve", "background = #16120e", "color = #f2d8a7", "border-radius = 6px", "padding = 0 12px 0 6px", "margin = 3px 0"),
            L("Neon", "color = linear-gradient(90deg, #ff5fd2, #5fd7ff)", "font-weight = bold"),
            L("Soft pill", "background = alpha(@accent, .18)", "border-radius = 14px", "padding = 0 14px 0 8px", "margin = 4px 0"),
            L("Liner notes", "font-family = Georgia, Cambria", "font-style = italic", "opacity = 0.85"),
        },
        BarModuleKind.Visualizer => new[]
        {
            L("Mirrored", "shape = mirrored"), L("Wave", "shape = wave"), L("Line", "shape = line"), L("Dots", "shape = dots"),
            L("Neon", "color = linear-gradient(90deg, #ff5fd2, #5fd7ff)"), L("Fire", "color = linear-gradient(0deg, #ffd45f, #ff4d3d)"),
            L("Screen", "color = #7dff9b", "background = #07130b", "border-radius = 5px", "padding = 0 8px", "margin = 4px 0"),
            L("Shadow", "color = @text", "opacity = 0.35"),
        },
        BarModuleKind.Cpu => new[]
        {
            L("Ring", "show-as = ring"), L("Line", "show-as = line"),
            L("Named", "icon = -", "format = CPU {value}", Mono), L("Terminal", "icon = -", "format = cpu[{value}]", Mono, "color = #7dff9b"),
            L("Cool", "color = #8ecbff", "icon-color = #8ecbff", "background = alpha(#8ecbff, .15)", "border-radius = 10px", "padding = 0 10px", "margin = 4px 0"),
            L("Steady", Mono, "min-width = 64px"),
        },
        BarModuleKind.Memory => new[]
        {
            L("Ring", "show-as = ring"), L("Line", "show-as = line"), L("Gigabytes", "number = used"),
            L("Named", "icon = -", "format = RAM {value}", Mono), L("Terminal", "icon = -", "format = mem[{value}]", Mono, "color = #ffcf6b"),
            L("Violet", "color = #cdb4ff", "icon-color = #cdb4ff", "background = alpha(#cdb4ff, .15)", "border-radius = 10px", "padding = 0 10px", "margin = 4px 0"),
            L("Steady", Mono, "min-width = 64px"),
        },
        BarModuleKind.Disk => new[]
        {
            L("Ring", "show-as = ring"), L("Line", "show-as = line"), L("Space left", "number = free"),
            L("Named", "icon = -", "format = Disk {value}", Mono), L("Terminal", "icon = -", "format = dsk[{value}]", Mono, "color = #ff9e7a"),
            L("Sand", "color = #f0d3a0", "icon-color = #f0d3a0", "background = alpha(#f0d3a0, .15)", "border-radius = 10px", "padding = 0 10px", "margin = 4px 0"),
            L("Quiet", "opacity = 0.65"),
        },
        BarModuleKind.Network => new[]
        {
            L("Download only", "show = download"),
            L("Steady", Mono, "min-width = 150px"), L("Terminal", "icon = -", Mono, "color = #7dff9b"),
            L("Teal", "color = #8fe3d6", "icon-color = #8fe3d6", "background = alpha(#8fe3d6, .15)", "border-radius = 10px", "padding = 0 10px", "margin = 4px 0"),
            L("Quiet", "font-size = 11px", "opacity = 0.7"),
        },
        BarModuleKind.Volume => new[]
        {
            L("Icon only", "show = icon"),
            L("No box", "background = none"), L("Named", "background = none", "icon = -", "format = Vol {value}"),
            L("Knob", "color = #ffffff", "icon-color = #ffb454", "background = #1b1b1f", "border = 1px solid #ffb454", "border-radius = 14px", "padding = 0 12px", "margin = 4px 0"),
            L("Coral", "color = #2a0f0c", "icon-color = #2a0f0c", "background = #ff8a75", "border-radius = 14px", "padding = 0 12px", "margin = 4px 0"),
        },
        BarModuleKind.Battery => new[]
        {
            L("With time left", "show = both"),
            L("No box", "background = none"), L("Named", "background = none", "icon = -", "format = Bat {value}", Mono),
            L("Green cell", "color = #0d2412", "icon-color = #0d2412", "background = #8fe08a", "font-weight = bold", "border-radius = 4px", "padding = 0 10px", "margin = 5px 0"),
            L("Outline", "background = none", "border = 1.5px solid alpha(@text, .5)", "border-radius = 5px", "padding = 0 8px", "margin = 5px 0"),
        },
        BarModuleKind.Uptime => new[]
        {
            L("In words", "show = long"), L("Since when", "show = since"),
            L("Named", "icon = -", "format = up {value}", Mono), L("Quiet", "opacity = 0.6"),
            L("Counter", Mono, "color = #ffd45f", "background = #14110a", "font-weight = bold", "border-radius = 4px", "padding = 0 10px", "margin = 4px 0"),
            L("Footnote", "icon = -", "font-size = 11px", "font-style = italic", "opacity = 0.75"),
        },
        BarModuleKind.Weather => new[]
        {
            L("In words", "show = words"), L("Feels like", "show = feels"),
            L("Sky", "color = #ffffff", "icon-color = #ffe27a", "background = linear-gradient(90deg, #2f6fb5, #6fb1e4)", "border-radius = 12px", "padding = 0 12px", "margin = 4px 0"),
            L("Dusk", "color = #ffffff", "icon-color = #ffd9a0", "background = linear-gradient(90deg, #5b3a86, #e0765a)", "border-radius = 12px", "padding = 0 12px", "margin = 4px 0"),
            L("Sunny", "icon-color = #ffcf4a", "font-weight = bold"), L("Only degrees", "icon = -", "font-size = 16px", "font-weight = lighter"),
        },
        BarModuleKind.Text => new[]
        {
            L("Sticker", "color = #1c1606", "background = #ffd84d", "font-weight = bold", "border-radius = 4px", "padding = 0 10px", "margin = 5px 0"),
            L("Handwritten", "font-family = Segoe Print, Ink Free", "color = @accent"), L("Neon", "color = linear-gradient(90deg, #ff5fd2, #5fd7ff)", "font-weight = bold"),
            L("Whisper", "font-style = italic", "opacity = 0.6"),
        },
        BarModuleKind.Launcher => new[]
        {
            L("Button", "color = @background", "icon-color = @background", "background = @accent", "font-weight = bold", "border-radius = 8px", "padding = 0 12px", "margin = 4px 0"),
            L("Key", "background = alpha(@text, .1)", "border = 1px solid alpha(@text, .35)", "border-radius = 5px", "padding = 0 10px", "margin = 5px 0", Mono),
            L("Link", "color = @accent", "icon = -", "font-style = italic"), L("Quiet", "opacity = 0.65"),
        },
        BarModuleKind.Wallpaper => new[]
        {
            L("Frame", "border = 1.5px solid @accent", "border-radius = 4px", "padding = 0 8px", "margin = 6px 0"),
            L("Sunset", "color = #ffffff", "icon-color = #ffffff", "background = linear-gradient(135deg, #ff7e5f, #6a3093)", "border-radius = 10px", "padding = 0 10px", "margin = 5px 0"),
            L("Round", "background = alpha(@accent, .2)", "border-radius = 14px", "padding = 0 8px", "margin = 4px 0"), L("Quiet", "icon-color = @text", "opacity = 0.6"),
        },
        BarModuleKind.Script => new[]
        {
            L("Terminal", "icon = -", Mono, "color = #7dff9b", "background = #07130b", "border-radius = 4px", "padding = 0 10px", "margin = 4px 0"),
            L("Prompt", "icon = -", "format = > {value}", Mono), L("Label", "background = alpha(@accent, .2)", "border-radius = 10px", "padding = 0 10px", "margin = 4px 0"),
            L("Quiet", "font-size = 11px", "opacity = 0.7"),
        },
        BarModuleKind.Separator => new[]
        {
            L("Dot", "shape = dot"), L("Thick line", "thickness = 3px", "line-height = 60%", "strength = 50%"), L("Empty space", "shape = space"),
            L("Accent", "color = @accent"), L("Faint", "opacity = 0.35"), L("Wide", "margin = 0 14px"), L("Bright and wide", "color = @accent", "margin = 0 14px"),
        },
        BarModuleKind.Team => new[]
        {
            L("With its name", "show = name"), L("Creature only", "show = creature"),
            L("Trainer card", "color = #ffd45f", "background = #1d2440", "font-weight = bold", "border-radius = 8px", "padding = 0 12px 0 6px", "margin = 2px 0"),
            L("Arcade", "font-family = Press Start 2P, Silkscreen, Consolas", "font-size = 10px", "color = #7dff9b"),
            L("Ring", "border = 1.5px solid @accent", "border-radius = 16px", "padding = 0 12px 0 6px", "margin = 2px 0"), L("Quiet", "color = @text", "opacity = 0.7"),
        },
        BarModuleKind.ScreenTime => new[]
        {
            L("Ring", "show-as = ring"), L("Only the number", "show-as = number"),
            L("Calm", "color = #b8e0c8", "background = alpha(#b8e0c8, .13)", "border-radius = 12px", "padding = 0 12px", "margin = 4px 0"),
            L("Stopwatch", Mono, "font-weight = bold"), L("Quiet", "font-size = 11px", "opacity = 0.7"),
            L("Outline", "border = 1px solid alpha(@accent, .6)", "border-radius = 12px", "padding = 0 12px", "margin = 4px 0"),
        },
        BarModuleKind.KeepAwake => new[]
        {
            L("Icon only", "show = icon"),
            L("Coffee", "color = #f3dcc0", "icon-color = #f3dcc0", "background = #5a3a22", "border-radius = 12px", "padding = 0 12px", "margin = 4px 0"),
            L("No box", "background = none"), L("Outline", "background = none", "border = 1px solid alpha(@text, .4)", "border-radius = 12px", "padding = 0 12px", "margin = 4px 0"),
            L("Night", "color = #aebcff", "icon-color = #ffe08a", "background = #161a33", "border-radius = 12px", "padding = 0 12px", "margin = 4px 0"),
        },
        BarModuleKind.Keyboard => new[]
        {
            L("Full name", "show = name"),
            L("Keycap", "color = #22252b", "icon-color = #22252b", "background = linear-gradient(180deg, #ffffff, #cfd4dc)", "font-weight = bold", "border-radius = 5px", "padding = 0 10px", "margin = 5px 0"),
            L("Letters only", "icon = -", "background = none", "font-weight = bold"), L("Typewriter", "icon = -", "background = none", "font-family = Courier New, Consolas"),
            L("Outline", "background = none", "border = 1px solid alpha(@text, .4)", "border-radius = 5px", "padding = 0 8px", "margin = 5px 0"),
        },
        BarModuleKind.Focus => new[]
        {
            L("Tomato", "color = #ffffff", "icon-color = #ffffff", "background = #c8402f", "font-weight = bold", "border-radius = 14px", "padding = 0 12px", "margin = 4px 0"),
            L("Zen", "color = #d5e8d4", "icon-color = #d5e8d4", "background = #2f4a3a", "border-radius = 14px", "padding = 0 12px", "margin = 4px 0"),
            L("Stopwatch", "background = none", Mono, "font-size = 16px"), L("No box", "background = none"),
        },
        BarModuleKind.Island => new[]
        {
            L("Black notch", "shape = notch", "background = #000000", "color = #ffffff"), L("Black island", "background = #000000", "color = #ffffff"),
            L("Soft corners", "roundness = 40%"), L("Square", "roundness = 0%", "font-weight = bold"),
            L("Accent", "background = @accent", "color = @background", "icon-color = @background", "font-weight = bold"),
            L("Paper", "background = #f3efe4", "color = #26231c", "icon-color = #b4532a", "roundness = 50%", "font-family = Georgia, Cambria"),
            L("Neon", "background = #120d1f", "color = #ff9cf0", "icon-color = #5fd7ff", "border = 1px solid #5fd7ff"),
        },
        BarModuleKind.System => new[]
        {
            L("Round", "background = alpha(@accent, .22)", "border-radius = 14px", "padding = 0 9px", "margin = 4px 0"),
            L("Solid", "icon-color = @background", "color = @background", "background = @accent", "border-radius = 8px", "padding = 0 10px", "margin = 4px 0"),
            L("Outline", "border = 1px solid alpha(@text, .4)", "border-radius = 8px", "padding = 0 9px", "margin = 5px 0"), L("Quiet", "icon-color = @text", "opacity = 0.6"),
        },
        _ => Array.Empty<BarModuleLook>()
    };
}
