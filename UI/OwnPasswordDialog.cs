using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Models;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;

namespace WallpaperProfiles.UI;

/// <summary>Asks for a new Belie password twice. Only its hash leaves this window.</summary>
internal sealed class OwnPasswordDialog : Window
{
    private readonly PasswordBox _first = new(), _second = new();
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), MinHeight = 18 };
    private OwnPassword? _made;

    private OwnPasswordDialog(Window? owner)
    {
        Title = "Belie password";
        Owner = owner; WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        SizeToContent = SizeToContent.Height; Width = 380; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "SurfaceRaisedBrush");
        SetResourceReference(ForegroundProperty, "TextPrimaryBrush");

        TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 10, 0, 4) };
        foreach (var box in new[] { _first, _second }) { box.SetResourceReference(StyleProperty, "SettingsPasswordBox"); box.FontSize = 15; }
        // The title bar follows the app's dark or light look, like Belie's other windows.
        SourceInitialized += (_, _) => UiAppearance.UpdateFrame(this);
        System.Windows.Automation.AutomationProperties.SetName(_first, "New password");
        System.Windows.Automation.AutomationProperties.SetName(_second, "New password again");
        _problem.Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0x8B, 0xA8));

        var save = new Button { Content = "Save", IsDefault = true, MinWidth = 84, Padding = new Thickness(12, 6, 12, 6) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 84, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(8, 0, 0, 0) };
        foreach (var button in new[] { save, cancel }) button.SetResourceReference(StyleProperty, "PillButton");
        save.Click += (_, _) => Save();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(save); buttons.Children.Add(cancel);

        var hint = new TextBlock { Text = "Only for Belie's screen. It is not your Windows password and is never stored as typed.", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        hint.SetResourceReference(StyleProperty, "HintText");
        var body = new StackPanel { Margin = new Thickness(22, 14, 22, 20) };
        body.Children.Add(hint);
        body.Children.Add(Label("New password")); body.Children.Add(_first);
        body.Children.Add(Label("Again")); body.Children.Add(_second);
        body.Children.Add(_problem);
        body.Children.Add(buttons);
        Content = body;
        Loaded += (_, _) => _first.Focus();
        Closed += (_, _) => { _first.Clear(); _second.Clear(); };
    }

    private void Save()
    {
        using var first = _first.SecurePassword;
        using var second = _second.SecurePassword;
        if (first.Length < OwnPasswords.Shortest) { _problem.Text = $"Use at least {OwnPasswords.Shortest} characters."; return; }
        if (!OwnPasswords.Same(first, second)) { _problem.Text = "The two don't match."; _second.Clear(); _second.Focus(); return; }
        _made = OwnPasswords.Make(first);
        DialogResult = true;
    }

    /// <summary>The new password's hash, or null when cancelled.</summary>
    public static OwnPassword? Ask(Window? owner)
    {
        var dialog = new OwnPasswordDialog(owner);
        return dialog.ShowDialog() == true ? dialog._made : null;
    }
}
