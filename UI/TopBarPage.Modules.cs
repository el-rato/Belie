using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.UI;

/// <summary>What a config file cannot do for a module: picking an app, permissions, and forgetting what was kept.</summary>
internal sealed partial class TopBarPage
{
    private void ModuleActions(BarModule module, TopBarSettings settings)
    {
        switch (module.Kind)
        {
            case BarModuleKind.Workspaces:
                if (!settings.WorkspacesEnabled) Hint("Workspaces are off, so this stays hidden. Turn them on under Workspaces.");
                break;
            case BarModuleKind.Weather:
                WeatherPermission(settings);
                break;
            case BarModuleKind.Launcher:
                ActionButton("Choose an app or file…", "ModuleBrowse", () =>
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Title = "What should it open?", Filter = "Apps (*.exe;*.lnk)|*.exe;*.lnk|All files|*.*", DereferenceLinks = false };
                    if (dialog.ShowDialog(Window.GetWindow(this)) == true) OpenWith(module, settings, dialog.FileName);
                });
                break;
            case BarModuleKind.Team:
                Hint("Choose the leader and the team itself under Team.");
                break;
            case BarModuleKind.ScreenTime:
                Hint("Belie counts the app in front while you use the computer and this module is on the bar. Time away from the keys and mouse for 3 minutes, and the lock screen, do not count. Only app names and seconds are kept, on this computer.");
                ActionButton("Forget all screen time", "TopBarForgetScreenTime", () =>
                {
                    if (System.Windows.MessageBox.Show("Forget every day of screen time Belie has counted? This cannot be undone.", "Screen time",
                        MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
                    try { ScreenTimeTracker.ForgetAll(); } catch (Exception ex) { Logger.Warn("Screen time could not be forgotten: " + ex.Message); }
                });
                break;
        }
    }

    private System.Windows.Controls.Button ActionButton(string text, string id, Action does)
    {
        var button = Press(text, id, does);
        button.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        Add(button);
        return button;
    }

    /// <summary>Has a launcher open a file, under the file's name unless it was given one.</summary>
    internal void OpenWith(BarModule module, TopBarSettings settings, string file) => Change(module, settings, () =>
    {
        module.Command = $"\"{file}\"";
        if (module.Text is "" or "Explorer") module.Text = Path.GetFileNameWithoutExtension(file);
        ShowModules();
    });

    /// <summary>The place is in the config file. Whether Belie may know where you are is a permission, so it is asked here.</summary>
    private void WeatherPermission(TopBarSettings settings)
    {
        // Says straight away what the weather is, or why there is none.
        var now = Hint("");
        AutomationProperties.SetAutomationId(now, "TopBarWeatherNow");
        System.Windows.Controls.Button? allow = null;
        var checking = 0;
        async void Check()
        {
            var place = settings.WeatherPlace.Trim();
            allow!.Content = WeatherLocation.Allowed == true ? "Stop using my location" : "Use my location";
            allow.Visibility = place.Length > 0 && WeatherLocation.Allowed != true ? Visibility.Collapsed : Visibility.Visible;
            var ticket = ++checking;
            if (place.Length == 0 && WeatherLocation.Allowed != true) { now.Text = "No weather yet: let Belie use your location, or write a place in the config file."; return; }
            if (place.Length == 0) WeatherLocation.RetryNow();
            now.Text = "Looking up the weather…";
            var report = await WeatherSource.GetAsync(place, settings.WeatherFahrenheit);
            if (ticket != checking) return;
            now.Text = report != null ? $"Now {report.Degrees(report.Temperature)}, {WeatherSource.Describe(report.Code).ToLowerInvariant()}, in {report.Place}."
                : place.Length > 0 ? "That place was not found, or there is no connection."
                : WeatherLocation.Problem.Length > 0 ? WeatherLocation.Problem : "The weather could not be read. Check the connection.";
        }
        allow = ActionButton("Use my location", "TopBarWeatherLocation", () => { WeatherLocation.Allowed = WeatherLocation.Allowed != true; Check(); Changed(); });
        var shown = (settings.WeatherPlace, settings.WeatherFahrenheit);
        now.Loaded += (_, _) => Check();
        _moduleFollowed += () => { if (shown == (settings.WeatherPlace, settings.WeatherFahrenheit)) return; shown = (settings.WeatherPlace, settings.WeatherFahrenheit); Check(); };
        Hint("Only while weather is shown, Belie sends open-meteo.com the place you chose or, for where you are, your position from Windows rounded to about a kilometre.");
    }
}
