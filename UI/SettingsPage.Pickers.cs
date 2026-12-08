using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using ContextMenu = System.Windows.Controls.ContextMenu;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MenuItem = System.Windows.Controls.MenuItem;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;

namespace WallpaperProfiles.UI;

/// <summary>Fields that offer choices instead of an empty box to type into.</summary>
internal abstract partial class SettingsPage<T>
{
    private const string CustomFormat = "\u0001custom";

    /// <summary>
    /// A time or date format chosen from examples of today's date. "Custom" shows a box for a format of your own,
    /// and typing in that box picks Custom.
    /// </summary>
    protected TextBox FormatPick(string label, string id, string value, IEnumerable<string> formats, Action<T, string> set, string usual)
    {
        static string Example(string format) => DateTime.Now.ToString(format.Length == 1 ? "%" + format : format, CultureInfo.CurrentCulture);
        var known = formats.ToList();
        var choices = new List<Choice<string>> { new("", $"Usual ({usual})") };
        choices.AddRange(known.Select(format => new Choice<string>(format, Example(format))));
        choices.Add(new(CustomFormat, "Custom…"));
        var pick = new ComboBox { ItemsSource = choices, Width = 220 };
        pick.SelectedItem = choices.FirstOrDefault(choice => choice.Value == value) ?? choices[^1];
        var custom = new TextBox { Text = known.Contains(value) ? "" : value, Width = 220, Margin = new Thickness(0, 4, 0, 0), ToolTip = "A .NET date and time format" };
        Placeholder.SetText(custom, "e.g. ddd HH:mm");
        void ShowCustom() => custom.Visibility = Equals((pick.SelectedItem as Choice<string>)?.Value, CustomFormat) ? Visibility.Visible : Visibility.Collapsed;
        pick.SelectionChanged += (_, _) => { ShowCustom(); Changed(); };
        custom.TextChanged += (_, _) =>
        {
            if (custom.IsVisible || custom.Text.Length > 0) pick.SelectedItem = choices[^1];
            Changed();
        };
        ShowCustom();
        OnSave(settings => set(settings, pick.SelectedItem is Choice<string> { Value: CustomFormat } ? custom.Text.Trim() : ((Choice<string>?)pick.SelectedItem)?.Value ?? ""));
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        stack.Children.Add(pick); stack.Children.Add(custom);
        Row(label, id + "Pick", stack);
        AutomationProperties.SetAutomationId(pick, id + "Pick"); AutomationProperties.SetName(pick, label);
        AutomationProperties.SetAutomationId(custom, id); AutomationProperties.SetName(custom, label + ", custom");
        return custom;
    }

    /// <summary>
    /// A list of apps shown as chips, added from the apps that are open now or by name. With workspaces, each app
    /// also gets the workspace it belongs to. The value is kept as text, "Spotify, Discord" or "firefox: 2, spotify: 3".
    /// </summary>
    protected TextBox AppPicker(string label, string id, string value, Action<T, string> set, Func<int>? workspaces = null)
    {
        var text = new TextBox { Text = value, Visibility = Visibility.Collapsed };
        var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 440 };
        var typing = new TextBox { Width = 150, Margin = new Thickness(4, 2, 0, 2), Visibility = Visibility.Collapsed };
        Placeholder.SetText(typing, "App name, then Enter");
        var add = new Button { Content = "+ Add app", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(4, 2, 0, 2) };
        AutomationProperties.SetName(add, "Add an app to " + label);

        List<(string App, int Workspace)> Entries() => text.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part =>
            {
                if (workspaces == null) return (part, 0);
                var split = part.LastIndexOfAny(new[] { ':', '=' });
                return split > 0 && int.TryParse(part[(split + 1)..].Trim(), out var index) ? (part[..split].Trim(), index) : (part, 0);
            }).ToList();
        void Write(IEnumerable<(string App, int Workspace)> entries) =>
            text.Text = string.Join(", ", entries.Select(entry => workspaces == null ? entry.App : $"{entry.App}: {entry.Workspace}"));
        void Put(string app, int workspace)
        {
            app = app.Trim();
            if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) app = app[..^4];
            if (app.Length == 0) return;
            Write(Entries().Where(entry => !string.Equals(entry.App, app, StringComparison.OrdinalIgnoreCase)).Append((app, workspace)));
        }

        void Draw()
        {
            chips.Children.Clear();
            foreach (var (app, workspace) in Entries())
            {
                var chip = new Border { CornerRadius = new CornerRadius(14), Padding = new Thickness(11, 3, 4, 3), Margin = new Thickness(4, 2, 0, 2), BorderThickness = new Thickness(1) };
                chip.SetResourceReference(Border.BackgroundProperty, "AccentSubtleBrush");
                chip.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
                var inside = new StackPanel { Orientation = Orientation.Horizontal };
                inside.Children.Add(new TextBlock { Text = workspaces == null || workspace == 0 ? app : $"{app}  ·  {workspace}", VerticalAlignment = VerticalAlignment.Center });
                var remove = new Button { Content = "", Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(6, 0, 0, 0), FontSize = 10, BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent };
                remove.SetResourceReference(FontFamilyProperty, "IconFont");
                AutomationProperties.SetName(remove, "Remove " + app);
                var name = app;
                remove.Click += (_, _) => Write(Entries().Where(entry => !string.Equals(entry.App, name, StringComparison.OrdinalIgnoreCase)));
                inside.Children.Add(remove);
                chip.Child = inside;
                chips.Children.Add(chip);
            }
            chips.Children.Add(typing);
            chips.Children.Add(add);
        }

        MenuItem Choice(string app)
        {
            var item = new MenuItem { Header = app };
            if (workspaces == null) { item.Click += (_, _) => Put(app, 0); return item; }
            for (var i = 1; i <= Math.Max(1, workspaces()); i++)
            {
                var index = i;
                var place = new MenuItem { Header = $"Workspace {index}" };
                place.Click += (_, _) => Put(app, index);
                item.Items.Add(place);
            }
            return item;
        }

        add.Click += (_, _) =>
        {
            var menu = new ContextMenu { PlacementTarget = add, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var taken = Entries().Select(entry => entry.App).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var app in OpenApps().Where(app => !taken.Contains(app))) menu.Items.Add(Choice(app));
            if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "No other apps are open", IsEnabled = false });
            menu.Items.Add(new Separator());
            var other = new MenuItem { Header = "Other app…" };
            other.Click += (_, _) => { typing.Visibility = Visibility.Visible; typing.Focus(); };
            menu.Items.Add(other);
            menu.IsOpen = true;
        };
        typing.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { typing.Clear(); typing.Visibility = Visibility.Collapsed; e.Handled = true; return; }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            var app = typing.Text.Trim();
            typing.Clear(); typing.Visibility = Visibility.Collapsed;
            if (app.Length == 0) return;
            if (workspaces == null) Put(app, 0);
            else
            {
                // Then which workspace it belongs to.
                var menu = new ContextMenu { PlacementTarget = add, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                for (var i = 1; i <= Math.Max(1, workspaces()); i++)
                {
                    var index = i;
                    var place = new MenuItem { Header = $"{app} on workspace {index}" };
                    place.Click += (_, _) => Put(app, index);
                    menu.Items.Add(place);
                }
                menu.IsOpen = true;
            }
        };

        text.TextChanged += (_, _) => { Draw(); Changed(); };
        Draw();
        OnSave(settings => set(settings, text.Text.Trim()));
        var holder = new Grid();
        holder.Children.Add(text); holder.Children.Add(chips);
        Row(label, id + "Chips", holder);
        AutomationProperties.SetAutomationId(text, id); AutomationProperties.SetName(text, label);
        return text;
    }

    /// <summary>Apps with a window open now, by the name Windows runs them as.</summary>
    private static IEnumerable<string> OpenApps()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
                try
                {
                    if (process.MainWindowHandle != IntPtr.Zero && process.MainWindowTitle.Length > 0 && process.Id != Environment.ProcessId
                        && !process.ProcessName.Equals("Belie", StringComparison.OrdinalIgnoreCase) && !process.ProcessName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
                        names.Add(process.ProcessName);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        return names;
    }
}
