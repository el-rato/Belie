using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Orientation = System.Windows.Controls.Orientation;

namespace WallpaperProfiles.UI;

/// <summary>
/// Asks for a Wi-Fi password. The bar never takes the keyboard, so this is a small window of its own that does,
/// laid over the Wi-Fi panel's core.
/// </summary>
internal sealed class WifiPasswordCard : Window
{
    private readonly TaskCompletionSource<string?> _answer = new();
    private readonly PasswordBox _box;

    private WifiPasswordCard(string network, Brush text, Brush accent, Brush ink, Color fill)
    {
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; SizeToContent = SizeToContent.WidthAndHeight; Title = "Wi-Fi password";
        _box = new PasswordBox
        {
            Width = 220, Height = 32, FontSize = 13, Padding = new Thickness(10, 6, 10, 6), Foreground = text, CaretBrush = text,
            Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), BorderBrush = accent, BorderThickness = new Thickness(1.5), Margin = new Thickness(0, 10, 0, 12)
        };
        System.Windows.Automation.AutomationProperties.SetName(_box, "Password");
        Border Button(string label, bool main, Action click)
        {
            var button = new Border
            {
                CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(main ? 8 : 0, 0, 0, 0), Cursor = Cursors.Hand,
                Background = main ? accent : new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                Child = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = main ? ink : text }
            };
            System.Windows.Automation.AutomationProperties.SetName(button, label);
            button.MouseLeftButtonUp += (_, _) => click();
            return button;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Button("Cancel", false, () => Finish(null)));
        buttons.Children.Add(Button("Join", true, () => Finish(_box.Password)));
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = "", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 22, Foreground = accent, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(new TextBlock { Text = network, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = text, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(new TextBlock { Text = "Password", FontSize = 11, Foreground = text, Opacity = .7, HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(_box); stack.Children.Add(buttons);
        Content = new Border
        {
            Background = new SolidColorBrush(fill), BorderBrush = accent, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(22),
            Padding = new Thickness(20, 16, 20, 16), Child = stack, Margin = new Thickness(6)
        };
        PreviewKeyDown += (_, e) => OnKey(e);
        Deactivated += (_, _) => Finish(null);
        Loaded += (_, _) => { Activate(); _box.Focus(); Keyboard.Focus(_box); };
    }

    private void OnKey(KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Finish(_box.Password); e.Handled = true; }
        else if (e.Key == Key.Escape) { Finish(null); e.Handled = true; }
    }

    private void Finish(string? password)
    {
        if (_answer.Task.IsCompleted) return;
        _answer.TrySetResult(string.IsNullOrEmpty(password) ? null : password);
        Close();
    }

    /// <summary>Shows the card centered on <paramref name="center"/>, in device-independent screen units, and waits for the password.</summary>
    public static Task<string?> AskAsync(string network, Point center, Brush text, Brush accent, Brush ink, Color fill)
    {
        var card = new WifiPasswordCard(network, text, accent, ink, fill) { Left = center.X - 140, Top = center.Y - 95, WindowStartupLocation = WindowStartupLocation.Manual };
        card.Show();
        card.Left = center.X - card.ActualWidth / 2; card.Top = center.Y - card.ActualHeight / 2;
        return card._answer.Task;
    }
}
