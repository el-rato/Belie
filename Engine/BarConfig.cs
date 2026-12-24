using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine;

/// <summary>
/// The config file of the whole bar, topbar.bar.conf: where it is, its shape, font and colors, and a style for each of its
/// parts. It works like a module's file, see <see cref="BarModuleConfig"/>, and is in use as soon as it is there.
/// </summary>
internal static partial class BarModuleConfig
{
    private static Key Paint(string name, string about, Func<TopBarSettings, string> get, Action<TopBarSettings, string> set)
        => new(name, about + ", as a #hex color", "#88c0d0", (_, settings) => get(settings), (_, settings, value) => set(settings, value))
        { Usual = get(new TopBarSettings()), Read = value => HexColor.TryParse(value, out _) ? value.ToUpperInvariant() : null };

    internal static readonly Key[] BarPlace =
    {
        Word("position", "The edge of the screen it is on", settings => settings.Edge, (settings, value) => settings.Edge = value, ("top", TopBarEdge.Top), ("bottom", TopBarEdge.Bottom)),
        Yes("draw-over-windows", "Hides while a window is under it, until the pointer rests at the edge, instead of keeping its own strip like the taskbar", settings => settings.AutoHide, (settings, value) => settings.AutoHide = value),
        Word("shape", "Three floating parts, a pill for each module, or one solid bar", settings => settings.Style, (settings, value) => settings.Style = value, ("islands", TopBarStyle.Islands), ("pills", TopBarStyle.Pills), ("solid", TopBarStyle.Solid)),
        Number("height", "How tall it is", 24, 64, "px", settings => settings.Height, (settings, value) => settings.Height = value),
        Number("margin", "Space between it and the edges of the screen", 0, 32, "px", settings => settings.BarMargin, (settings, value) => settings.BarMargin = value),
        Number("roundness", "How round its corners are", 0, 32, "px", settings => settings.CornerRadius, (settings, value) => settings.CornerRadius = value),
        Number("spacing", "Space between modules", 2, 48, "px", settings => settings.ModuleSpacing, (settings, value) => settings.ModuleSpacing = value),
        Number("border-width", "A line around it; 0 is none", 0, 4, "px", settings => settings.BorderWidth, (settings, value) => settings.BorderWidth = value),
    };

    internal static readonly Key[] BarText =
    {
        Words("font", "One font, or several with commas between: the first one you have is used", "Segoe UI", (_, settings) => settings.FontFamily, (_, settings, value) => settings.FontFamily = value)
            with { Usual = new TopBarSettings().FontFamily, Read = value => value.Length > 0 ? value : null },
        Number("text-size", "Text size", 9, 24, "pt", settings => settings.FontSize, (settings, value) => settings.FontSize = value),
        Yes("bold", "Bold text", settings => settings.Bold, (settings, value) => settings.Bold = value),
        Yes("icons", "Show the modules' icons", settings => settings.ShowIcons, (settings, value) => settings.ShowIcons = value),
    };

    internal static readonly Key[] BarColors =
    {
        Word("colors-from", "Use the colors below, or take them from the wallpaper", settings => settings.Colors, (settings, value) => settings.Colors = value, ("here", TopBarColors.Custom), ("wallpaper", TopBarColors.Wallpaper)),
        Paint("background", "Behind the modules", settings => settings.BackgroundColor, (settings, value) => settings.BackgroundColor = value),
        Paint("text", "Text", settings => settings.TextColor, (settings, value) => settings.TextColor = value),
        Paint("accent", "Icons, the open workspace and meters", settings => settings.AccentColor, (settings, value) => settings.AccentColor = value),
        Paint("border-color", "The line around it", settings => settings.BorderColor, (settings, value) => settings.BorderColor = value),
        Number("opacity", "How solid the background is", 20, 100, "%", settings => Math.Round(settings.Opacity * 100, 2), (settings, value) => settings.Opacity = value / 100),
    };

    internal static readonly Key[] BarParts = new (string Name, Func<TopBarSettings, Dictionary<string, string>> Of)[]
        { ("bar", settings => settings.BarStyle), ("left", settings => settings.LeftStyle), ("center", settings => settings.CenterStyle), ("right", settings => settings.RightStyle) }
        .SelectMany(part => new[]
        {
            ("shape", "island"), ("color", "#88c0d0"), ("background", "alpha(@background, .6)"), ("font-family", "Cascadia Mono, Consolas"), ("font-size", "14px"), ("border", "1px solid @accent"),
            ("border-radius", "12px"), ("padding", "0 12px"), ("margin", "4px 0"), ("spacing", "16px"), ("opacity", "0.8")
        }
        // The bar as a whole has its own shape, margin and spacing above.
        .Where(style => part.Name != "bar" || style.Item1 is not ("shape" or "margin" or "spacing"))
        .Select(style => new Key(part.Name + "." + style.Item1, "", style.Item2, (_, settings) => part.Of(settings).GetValueOrDefault(style.Item1, ""),
            (_, settings, value) => { if (value.Length == 0) part.Of(settings).Remove(style.Item1); else part.Of(settings)[style.Item1] = value; })
            { Property = style.Item1, Read = Unended })).ToArray();
}

internal static class BarConfig
{
    public const string FileName = "bar";
    public static readonly IReadOnlyList<BarModuleConfig.Key> Keys = BarModuleConfig.BarPlace.Concat(BarModuleConfig.BarText).Concat(BarModuleConfig.BarColors).Concat(BarModuleConfig.BarParts).ToArray();
    /// <summary>The keys are written for modules and ask for one; the bar's never look at it.</summary>
    internal static readonly BarModule NoModule = new();

    public static void Apply(string text, TopBarSettings settings) => BarModuleConfig.Apply(text, Keys, NoModule, settings);
    public static string Write(string text, TopBarSettings settings) => BarModuleConfig.Write(text, Keys, NoModule, settings);
    public static List<string> Problems(string text, BarPalette palette) => BarModuleConfig.Problems(text, Keys, "the bar", palette);
    public static string Template(TopBarSettings settings) => BarModuleConfig.Template("Belie's top bar as a whole", "under Top bar, Style", Keys, NoModule, settings,
        ("Place and shape", BarModuleConfig.BarPlace, Array.Empty<string>()), ("Text", BarModuleConfig.BarText, Array.Empty<string>()), ("Colors", BarModuleConfig.BarColors, Array.Empty<string>()),
        ("Parts", BarModuleConfig.BarParts, new[]
        {
            "A style for the whole bar, or for its left, center or right part alone, over what is chosen above.",
            "shape is none, island or notch. Colors are a #hex color, @accent, @text, @background,",
            "alpha(@accent, .5) or linear-gradient(90deg, #f0f, #0ff). The Stylesheet in Belie can do more still."
        }));

    /// <summary>Three sets of looks, each for something else, so they can be mixed. The colors include themes from the themes folder.</summary>
    public static IReadOnlyList<(string Title, IReadOnlyList<BarModuleLook> Looks)> Looks => new (string, IReadOnlyList<BarModuleLook>)[]
    {
        ("Shape", new[]
        {
            BarModuleLook.L("Islands"), BarModuleLook.L("Outlined islands", "roundness = 16px", "border-width = 1.5px"), BarModuleLook.L("Notch", "center.shape = notch"),
            BarModuleLook.L("Pills", "shape = pills", "roundness = 14px"), BarModuleLook.L("Tall pills", "shape = pills", "height = 46px", "margin = 6px", "roundness = 18px", "spacing = 18px"),
            BarModuleLook.L("Square tiles", "shape = pills", "roundness = 3px", "margin = 3px", "spacing = 8px"),
            BarModuleLook.L("Solid", "shape = solid", "roundness = 0px"), BarModuleLook.L("Slim", "shape = solid", "height = 26px", "roundness = 0px", "spacing = 10px"),
            BarModuleLook.L("Floating", "shape = solid", "height = 40px", "margin = 8px", "roundness = 18px"),
        }),
        ("Text", new[]
        {
            BarModuleLook.L("Usual"), BarModuleLook.L("Bold", "bold = yes"), BarModuleLook.L("Code", "font = Cascadia Mono, Consolas"), BarModuleLook.L("Book", "font = Georgia, Cambria", "text-size = 14pt"),
            BarModuleLook.L("Wide", "font = Bahnschrift, Segoe UI", "text-size = 14pt"), BarModuleLook.L("Large", "text-size = 16pt"), BarModuleLook.L("Small", "text-size = 11pt"), BarModuleLook.L("Words only", "icons = no"),
        }),
        ("Colors", UI.UiAppearance.Themes.Select(theme => BarModuleLook.L(theme.Name, "background = " + theme.Background, "text = " + theme.Text, "accent = " + theme.Accent, "border-color = " + theme.Border))
            .Prepend(BarModuleLook.L("From the wallpaper", "colors-from = wallpaper")).ToArray()),
    };
}
