using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Models;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace WallpaperProfiles.UI;

/// <summary>What the choices of one kind of module do on the bar. Their editors are in <see cref="TopBarPage"/>.</summary>
internal sealed partial class TopBarWindow
{
    private static DateTime? _awakeUntil;
    private static int _focusLength = 25;

    /// <summary>The bar's module of a kind that appears once, or null when it is not on the bar.</summary>
    private BarModule? Module(BarModuleKind kind) => _settings.Modules.FirstOrDefault(module => module.Kind == kind);

    /// <summary>Whether only the icon is wanted. Without an icon the words stay, or nothing would be left to click.</summary>
    private bool IconAlone(BarModule module) => module.Kind is BarModuleKind.Volume or BarModuleKind.KeepAwake && module.Option("show") == "icon" && IconFor(module).Length > 0;

    private static ScreenTimeStyle GaugeOf(BarModule module) => module.Option("gauge") switch { "line" => ScreenTimeStyle.Line, "ring" => ScreenTimeStyle.Ring, _ => ScreenTimeStyle.Text };

    private static void LimitWidth(View view)
    {
        if (view.Module.Kind is BarModuleKind.Title or BarModuleKind.Text or BarModuleKind.Script && view.Module.Option("width", 0, 0, 800) is > 0 and var width)
            view.Frame.MaxWidth = width;
    }

    private FrameworkElement BuildSeparator(BarModule module, Brush color)
    {
        var shape = module.Option("shape");
        if (shape == "space") return new Border { Width = module.Option("size", 16, 2, 120) };
        var thick = module.Option("thick", shape == "dot" ? 5 : 1.5, 1, 12);
        return new Border
        {
            Width = thick, Height = shape == "dot" ? thick : Math.Max(4, _settings.Height * module.Option("length", 42, 10, 100) / 100),
            CornerRadius = new CornerRadius(shape == "dot" ? thick / 2 : Math.Min(1, thick / 2)), VerticalAlignment = VerticalAlignment.Center,
            Background = color, Opacity = module.Option("strength", 30, 5, 100) / 100
        };
    }

    /// <summary>Processor, memory, disk, network and uptime, each the way its module asks.</summary>
    private void ShowReadings(SystemSnapshot reading)
    {
        Measure(BarModuleKind.Cpu, "CPU", reading.Cpu, $"{reading.Cpu}%");
        Measure(BarModuleKind.Memory, "RAM", reading.Memory, Module(BarModuleKind.Memory)?.Option("show") switch
        {
            "used" when reading.MemoryTotal > 0 => SystemSnapshot.Size(reading.MemoryUsed),
            "free" when reading.MemoryTotal > 0 => SystemSnapshot.Size(reading.MemoryTotal - reading.MemoryUsed) + " free",
            _ => $"{reading.Memory}%"
        });
        Measure(BarModuleKind.Disk, "Disk", reading.Disk, Module(BarModuleKind.Disk)?.Option("show") switch
        {
            "used" when reading.DiskTotal > 0 => SystemSnapshot.Size(reading.DiskTotal - reading.DiskFree),
            "free" when reading.DiskTotal > 0 => SystemSnapshot.Size(reading.DiskFree) + " free",
            _ => $"{reading.Disk}%"
        });
        var network = Module(BarModuleKind.Network);
        string Speed(double bytes) => network?.Option("units") == "bits" ? SystemSnapshot.BitSpeed(bytes) : SystemSnapshot.Speed(bytes);
        var idle = reading.Down < 1000 && reading.Up < 1000;
        Set(BarModuleKind.Network, !idle || network?.Option("hides", false) != true, network?.Option("show") switch
        {
            "down" => "↓ " + Speed(reading.Down), "up" => "↑ " + Speed(reading.Up), _ => $"↓ {Speed(reading.Down)}  ↑ {Speed(reading.Up)}"
        });
        Set(BarModuleKind.Uptime, true, UptimeText(reading.Uptime, Module(BarModuleKind.Uptime)?.Option("show") ?? "", DateTime.Now), "Up");
        foreach (var view in Of(BarModuleKind.Uptime))
            Warn(view, view.Module.Option("warn", 0, 0, 60) is > 0 and var days && reading.Uptime.TotalDays >= days);
    }

    private void Measure(BarModuleKind kind, string label, int percent, string text)
    {
        Set(kind, true, text, label);
        foreach (var view in Of(kind))
        {
            var over = view.Module.Option("warn", 0, 0, 100) is > 0 and var from && percent >= from;
            Warn(view, over);
            if (!_gauges.TryGetValue(view.Module, out var gauge)) continue;
            var ink = ((SolidColorBrush)_text).Color;
            gauge.Show(percent / 100.0, over ? Alarm : _accent, Frozen(Color.FromArgb(60, ink.R, ink.G, ink.B)));
        }
    }

    private static readonly Brush Alarm = Frozen(Color.FromRgb(232, 106, 98));

    private static void Warn(View view, bool on) { if (on) view.Text!.Foreground = Alarm; else view.Text!.ClearValue(TextBlock.ForegroundProperty); }

    /// <summary>Apps put their own name last: "Report - Word".</summary>
    internal static string TitlePart(string title, string show)
    {
        if (show is not ("app" or "document")) return title;
        var (at, length) = (-1, 0);
        foreach (var dash in new[] { " - ", " – ", " — " })
            if (title.LastIndexOf(dash, StringComparison.Ordinal) is var found && found > at) (at, length) = (found, dash.Length);
        if (at <= 0 || at + length >= title.Length) return title;
        return show == "app" ? title[(at + length)..].Trim() : title[..at].Trim();
    }

    internal static string BatteryText(SystemSnapshot reading, string show)
    {
        var percent = $"{reading.Battery}%";
        // Windows only guesses the time while running on the battery, and not in the first minute.
        if (reading.BatteryLeft is not { } left || reading.Charging) return percent;
        return show switch { "time" => SystemSnapshot.Duration(left), "both" => $"{percent}  {SystemSnapshot.Duration(left)}", _ => percent };
    }

    internal static string UptimeText(TimeSpan uptime, string show, DateTime now)
    {
        static string Count(int number, string unit) => $"{number} {unit}{(number == 1 ? "" : "s")}";
        return show switch
        {
            "days" => Count((int)uptime.TotalDays, "day"),
            "long" => uptime.TotalDays >= 1 ? $"{Count((int)uptime.TotalDays, "day")} {Count(uptime.Hours, "hour")}" : uptime.TotalHours >= 1 ? $"{Count(uptime.Hours, "hour")} {Count(uptime.Minutes, "minute")}" : Count(uptime.Minutes, "minute"),
            "since" => "since " + (now - uptime).ToString(uptime.TotalDays >= 7 ? "d MMM" : "ddd HH:mm", CultureInfo.CurrentCulture),
            _ => SystemSnapshot.Duration(uptime)
        };
    }

    internal static string WeatherText(WeatherReport report, string show)
    {
        var now = report.Degrees(report.Temperature);
        return show switch
        {
            "words" => $"{now} {WeatherSource.Describe(report.Code)}",
            "place" when report.Place.Length > 0 => $"{now} {report.Place}",
            "feels" => $"{now} feels {report.Degrees(report.FeelsLike)}",
            _ => now
        };
    }

    internal static string LayoutName(CultureInfo culture, string show) => show switch
    {
        "name" => (culture.IsNeutralCulture ? culture : culture.Parent).NativeName, "region" => culture.Name, _ => culture.TwoLetterISOLanguageName.ToUpperInvariant()
    };

    /// <summary>Takes a new usual length when the setting changes, and otherwise keeps what scrolling made of it.</summary>
    private void TakeFocusLength()
    {
        if (IsPreview || Module(BarModuleKind.Focus) is not { } focus) return;
        var length = (int)focus.Option("minutes", 25, 5, 180);
        if (length == _focusLength) return;
        _focusLength = _focusMinutes = length;
    }

    /// <summary>Lets the computer sleep again once the time chosen for keeping it awake is over.</summary>
    private void EndAwake() { if (_awake && _awakeUntil is { } until && DateTime.Now >= until) KeepAwake(false); }
}
