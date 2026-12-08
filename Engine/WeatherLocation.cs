using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.UI;
using Windows.Devices.Geolocation;
using Button = System.Windows.Controls.Button;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace WallpaperProfiles.Engine;

internal sealed record Spot(double Latitude, double Longitude, string Name)
{
    public string Query => $"latitude={Latitude.ToString("0.##", CultureInfo.InvariantCulture)}&longitude={Longitude.ToString("0.##", CultureInfo.InvariantCulture)}";
}

/// <summary>
/// Weather for where you are, when no place is typed. Belie asks once, the first time weather is shown,
/// and every Belie process keeps to that answer. The position comes from Windows and is rounded to about a kilometre.
/// </summary>
internal static class WeatherLocation
{
    private sealed record Answer(bool Allowed);
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Spot? _here;
    private static DateTime _found;
    private static bool _asking;

    /// <summary>Why the last attempt found no position, in words for the settings page; empty when it worked.</summary>
    public static string Problem { get; private set; } = "";

    private static string FilePath => Path.Combine(AppPaths.BaseDir, "weather-location.json");

    /// <summary>Null until the person has answered.</summary>
    public static bool? Allowed
    {
        get
        {
            try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<Answer>(File.ReadAllText(FilePath))?.Allowed : null; }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
        }
        set
        {
            try
            {
                if (value == null) { File.Delete(FilePath); return; }
                Directory.CreateDirectory(AppPaths.BaseDir);
                var temporary = FilePath + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(new Answer(value.Value)));
                File.Move(temporary, FilePath, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Warn("The location choice could not be saved: " + ex.Message); }
            _here = null;
        }
    }

    /// <summary>Asks once whether weather may use your location. Call it on the UI thread, when weather is about to be shown without a place.</summary>
    public static void AskOnce(Window? owner = null)
    {
        // Only Belie itself asks; a host without it (such as the tests) never puts a question on screen.
        if (_asking || (AskAction == null && System.Windows.Application.Current is not App) || Allowed != null) return;
        _asking = true;
        try
        {
            if (Allowed != null) return;
            Allowed = Ask(owner);
        }
        finally { _asking = false; }
    }

    /// <summary>Test hook that answers in place of the question.</summary>
    internal static Func<bool>? AskAction { get; set; }

    private static bool Ask(Window? owner)
    {
        if (AskAction != null) return AskAction();
        var dialog = new Window
        {
            Title = "Weather for where you are", Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner, ShowInTaskbar = owner == null, Topmost = owner == null, FontSize = 14
        };
        dialog.SetResourceReference(Window.BackgroundProperty, "BgBrush");
        dialog.SetResourceReference(Window.ForegroundProperty, "TextPrimaryBrush");
        var content = new StackPanel { Margin = new Thickness(24) };
        content.Children.Add(new TextBlock { Text = "Use your location for the weather?", FontSize = 22, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var detail = new TextBlock
        {
            Text = "Belie finds where you are with Windows location, rounds it to about a kilometre, and sends only that to open-meteo.com to look up the weather. "
                + "Belie asks only this once. You can change it, or type a place instead, on the Top bar page under Modules.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 24)
        };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        content.Children.Add(detail);
        var commands = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var no = new Button { Content = "Not now", MinWidth = 90, MinHeight = 36, IsCancel = true };
        var yes = new Button { Content = "Use my location", MinWidth = 130, MinHeight = 36, Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
        yes.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        yes.Click += (_, _) => dialog.DialogResult = true;
        commands.Children.Add(no); commands.Children.Add(yes);
        content.Children.Add(commands);
        UiAppearance.SetDialogContent(dialog, content, "Weather for where you are");
        return dialog.ShowDialog() == true;
    }

    /// <summary>Where you are, or null when it is not allowed or Windows cannot tell.</summary>
    public static async Task<Spot?> HereAsync()
    {
        if (Allowed != true) { Problem = "Belie was not allowed to use your location."; return null; }
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_here != null && DateTime.UtcNow - _found < KeepFor) return _here;
            if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed)
            {
                Problem = "Windows location is off for apps. Turn on Location, and Let desktop apps access your location, in Windows Settings > Privacy & security > Location.";
                Logger.Warn(Problem);
                return _here;
            }
            var position = await new Geolocator { DesiredAccuracy = PositionAccuracy.Default }
                .GetGeopositionAsync(TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(15));
            var point = position.Coordinate.Point.Position;
            var city = position.CivicAddress?.City;
            _here = new Spot(Math.Round(point.Latitude, 2), Math.Round(point.Longitude, 2), string.IsNullOrWhiteSpace(city) ? "" : city);
            _found = DateTime.UtcNow;
            Problem = "";
            Logger.Info("Found your location for the weather.");
            return _here;
        }
        catch (Exception ex)
        {
            Problem = "Windows could not tell where you are right now.";
            Logger.Warn("Your location could not be found: " + ex.Message);
            return _here;
        }
        finally { Gate.Release(); }
    }
}
