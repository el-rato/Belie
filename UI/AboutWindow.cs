using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WallpaperProfiles.Infrastructure;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;

namespace WallpaperProfiles.UI;

/// <summary>What Belie is, which version this is, where to go next, and whose work it carries.</summary>
internal sealed class AboutWindow : Window
{
    internal const string Site = "https://github.com/" + AppUpdater.Repository;

    public AboutWindow(Window? owner, Action showNotes)
    {
        Title = "About Belie";
        Owner = owner; WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        Icon = owner?.Icon;

        var body = new StackPanel { Margin = new Thickness(28, 26, 28, 22) };

        // The app's own icon beside its name and version.
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        if (owner?.Icon is ImageSource icon)
        {
            var image = new System.Windows.Controls.Image { Source = icon, Width = 56, Height = 56, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            DockPanel.SetDock(image, Dock.Left); top.Children.Add(image);
        }
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock { Text = "Belie", FontSize = 28, FontWeight = FontWeights.SemiBold });
        var version = new TextBlock { Text = VersionText, FontSize = 13, Margin = new Thickness(0, 2, 0, 0) };
        version.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        System.Windows.Automation.AutomationProperties.SetAutomationId(version, "AboutVersion");
        names.Children.Add(version);
        top.Children.Add(names);
        body.Children.Add(top);

        body.Children.Add(new TextBlock { Text = "Your whole Windows desktop, your way.", FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(Caption("Wallpaper profiles, a top bar you restyle with CSS, workspaces, desktop widgets and a lock screen, in one app that lives in the tray. Free, and made for people who like to rice their desktop.", 6));

        var links = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
        links.Children.Add(Link("GitHub ↗", Site));
        links.Children.Add(Action("What's new", showNotes));
        links.Children.Add(Link("User guide ↗", Site + "/blob/main/docs/USER_GUIDE.md"));
        links.Children.Add(Link("Report a problem ↗", Site + "/issues/new"));
        body.Children.Add(links);

        body.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 18, 0, 16) }.Also(line => line.SetResourceReference(Border.BackgroundProperty, "BorderBrush")));
        body.Children.Add(Caption("Your settings stay on this PC, in " + AppPaths.BaseDir + ".", 0));
        body.Children.Add(Caption("The Washi lock screen draws its clock with Noto Serif JP by Google, under the SIL Open Font License, which ships beside the app in the Fonts folder.", 8));
        body.Children.Add(Caption("Made by el-rato. © 2026.", 8));

        var close = new Button { Content = "Close", IsCancel = true, IsDefault = true, MinWidth = 84, Padding = new Thickness(14, 7, 14, 7), HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        close.Click += (_, _) => Close();
        body.Children.Add(close);

        UiAppearance.SetDialogContent(this, body, "About");
    }

    internal static string VersionText => $"Version {AppUpdater.CurrentVersion.ToString(3)}" + (AppPaths.IsDevBuild ? " · dev build" : "");

    private static TextBlock Caption(string text, double above)
    {
        var caption = new TextBlock { Text = text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0), LineHeight = 19 };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        return caption;
    }

    private static Button Link(string text, string url) => Action(text, () =>
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Logger.Warn("Could not open " + url + ": " + ex.Message); }
    });

    private static Button Action(string text, Action run)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 8), FontSize = 12 };
        button.SetResourceReference(StyleProperty, "PillButton");
        button.Click += (_, _) => run();
        return button;
    }
}

internal static class AboutExtensions
{
    internal static T Also<T>(this T value, Action<T> act) { act(value); return value; }
}
