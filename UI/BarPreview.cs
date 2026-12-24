using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Models;
using WallpaperProfiles.Workspaces;

namespace WallpaperProfiles.UI;

/// <summary>Draws a look as the bar itself would, with made-up readings.</summary>
internal static class BarPreview
{
    public const double Width = 1180;

    /// <summary>One module as this bar would draw it, with nothing beside it.</summary>
    public static BitmapSource RenderModule(TopBarSettings settings, BarModule module, BarModuleLook look, WallpaperColors? colors, ImageSource? wallpaper)
    {
        var alone = System.Text.Json.JsonSerializer.Deserialize<TopBarSettings>(System.Text.Json.JsonSerializer.Serialize(settings, Persistence.JsonOptions.Shared), Persistence.JsonOptions.Shared)!;
        (alone.Left, alone.Center, alone.Right, alone.SystemModuleGiven) = (new(), new() { module.Copy() }, new(), true);
        alone.Css = settings.Css; alone.BarMargin = 0;
        look.ApplyTo(alone.Center[0], alone);
        // Room for a long one; the picture is then cut to fit.
        return Render(alone, colors, wallpaper, 640, fits: true);
    }

    /// <summary>A short bar with a few modules in each part, to show a look of the bar itself.</summary>
    public static BitmapSource RenderBar(TopBarSettings settings, BarModuleLook look, IReadOnlyList<BarModuleConfig.Key> keys, WallpaperColors? colors, ImageSource? wallpaper)
    {
        var shown = System.Text.Json.JsonSerializer.Deserialize<TopBarSettings>(System.Text.Json.JsonSerializer.Serialize(settings, Persistence.JsonOptions.Shared), Persistence.JsonOptions.Shared)!;
        (shown.Left, shown.Center, shown.Right, shown.SystemModuleGiven) = (new() { new(BarModuleKind.Workspaces) }, new() { new(BarModuleKind.Clock) { Options = { ["date"] = "no" } } },
            new() { new(BarModuleKind.Cpu), new(BarModuleKind.Weather) }, true);
        shown.Css = settings.Css; shown.WorkspaceLabels = WorkspaceLabelStyle.Pills; shown.ClockFormat = "";
        look.ApplyTo(keys, BarConfig.NoModule, shown);
        return Render(shown, colors, wallpaper, 370);
    }

    public static BitmapSource Render(TopBarSettings settings, WallpaperColors? colors, ImageSource? wallpaper, double width = Width, bool fits = false)
    {
        var window = new TopBarWindow("preview") { IsPreview = true };
        try
        {
            var sample = System.Text.Json.JsonSerializer.Deserialize<TopBarSettings>(System.Text.Json.JsonSerializer.Serialize(settings, Persistence.JsonOptions.Shared), Persistence.JsonOptions.Shared)!;
            sample.Css = settings.Css; sample.WorkspaceCount = 5; sample.HideEmptyWorkspaces = false; sample.WorkspacesEnabled = true;
            window.Apply(sample.Normalize(), colors);
            window.UpdateWorkspaces(Enumerable.Range(1, 5).Select(index => new WorkspaceState(index, index == 2, index is 1 or 2 or 4 ? 1 : 0)).ToArray());
            window.UpdateTitle("Notes"); window.UpdateClock(DateTime.Today.AddHours(21).AddMinutes(41));
            window.UpdateSystem(new SystemSnapshot(14, 47, 62, false, 86, false, 58, 1_800_000, 90_000, TimeSpan.FromHours(5),
                7.5 * (1L << 30), 16.0 * (1L << 30), 198.0 * (1L << 30), 476.0 * (1L << 30), TimeSpan.FromMinutes(200)));
            // A little under two hours, a quarter of the day it counts toward.
            var hours = new ScreenTimeLog();
            hours.Day(DateTime.Today).Hours[0] = 45 * 60; hours.Day(DateTime.Today).Hours[1] = 60 * 60;
            window.UpdateScreenTime(hours);
            window.UpdateWeather(new WeatherReport("", 21, 20, 56, 12, 2, true, false, Array.Empty<WeatherDay>()));
            window.UpdateMedia(new WidgetStyles.SamplePlayer().ReadAsync(default).Result);
            foreach (var script in sample.Modules.Where(module => module.Kind == BarModuleKind.Script)) window.UpdateScript(script, "Script", "");
            if (sample.Shows(BarModuleKind.Team)) window.ShowTeam();
            var bar = (FrameworkElement)window.Content;
            window.Content = null;
            var height = sample.Height + sample.BarMargin * 2 + 22;
            var scene = new Grid { Width = width, Height = height, ClipToBounds = true };
            scene.Background = wallpaper != null
                ? new ImageBrush(wallpaper) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Viewbox = new Rect(0, 0, 1, .5) }
                : new LinearGradientBrush(System.Windows.Media.Color.FromRgb(58, 68, 92), System.Windows.Media.Color.FromRgb(150, 110, 120), 20);
            scene.Children.Add(bar);
            scene.Measure(new System.Windows.Size(width, height)); scene.Arrange(new Rect(0, 0, width, height)); scene.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(width * 1.25), (int)(height * 1.25), 120, 120, PixelFormats.Pbgra32);
            bitmap.Render(scene);
            bitmap.Freeze();
            var least = Math.Min(width, Math.Max(200, window.WidestModule + 56));
            scene.Children.Clear();
            if (!fits) return bitmap;
            var cut = new CroppedBitmap(bitmap, new Int32Rect((int)((width - least) / 2 * 1.25), 0, (int)(least * 1.25), bitmap.PixelHeight));
            cut.Freeze();
            return cut;
        }
        finally { window.Close(); }
    }
}
