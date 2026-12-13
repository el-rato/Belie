using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WallpaperProfiles.Coordination;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using TextBox = System.Windows.Controls.TextBox;

namespace WallpaperProfiles.UI;

/// <summary>Settings of Belie's own lock screen, with a small copy of it that follows each change.</summary>
internal sealed class LockScreenPage : SettingsPage<LockScreenSettings>
{
    private static readonly string[] SuggestedFonts =
    {
        "JetBrainsMono Nerd Font", "JetBrains Mono", "Segoe UI Variable Display", "Segoe UI", "Bahnschrift", "Cascadia Mono", "Consolas", "Georgia", "Candara", "Corbel", "Gabriola"
    };

    private readonly LockScreenStore _store;
    private readonly LockScreenService? _service;
    private readonly Border _preview = new() { Height = 300, MaxWidth = 534, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(12), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 12) };
    private TextBlock? _keysProblem;
    private TextBlock? _password;

    public LockScreenPage(LockScreenStore store, LockScreenService? service)
        : base("Lock screen", "A clock over your wallpaper when you step away.")
    {
        _store = store; _service = service;
        AutomationProperties.SetAutomationId(_preview, "LockScreenPreview");
        Reload();
    }

    protected override LockScreenSettings Load() => _store.Load();

    protected override void Store(LockScreenSettings settings)
    {
        // The password and its recovery code are changed only on purpose, and a recovery code used on the lock screen
        // removes them from the file: the copy this page holds is never written back over that.
        var saved = _store.Load();
        settings.OwnPassword = saved.OwnPassword;
        settings.RecoveryCode = saved.RecoveryCode;
        _store.Save(settings);
        _service?.Apply();
        ShowPreview(settings);
        if (_keysProblem != null)
        {
            var problem = _service?.KeysProblem ?? "";
            _keysProblem.Text = problem;
            _keysProblem.Visibility = problem.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ShowPreview(LockScreenSettings settings)
    {
        var state = _store.LoadState();
        _preview.Child = new LockScreenView(settings, state, live: false, secure: LockScreenService.Secure(settings), asksPassword: LockScreenService.AsksPassword(settings));
    }

    protected override void Build(LockScreenSettings settings)
    {
        Tab("Look");
        if (_preview.Parent is System.Windows.Controls.Panel before) before.Children.Remove(_preview);
        Add(_preview);
        ShowPreview(settings);
        var buttons = new WrapPanel();
        buttons.Children.Add(Press("Preview full screen", "LockScreenPreviewFull", () => { SaveNow(); _service?.Preview(); }));
        buttons.Children.Add(Press("Lock now", "LockScreenLockNow", () => { SaveNow(); _service?.ShowNow(); }));
        Add(buttons);
        Hint("Press any key or click to close it.");

        Heading("Style");
        StyleCards(settings);
        Switch("Your picture and name", "LockScreenUser", settings.ShowUser, (to, value) => to.ShowUser = value);
        Text("Name", "LockScreenName", settings.DisplayName, (to, value) => to.DisplayName = value.Trim(), AccountIdentity.Name(), whenDone: true);
        Switch("Turning gradient border", "LockScreenAnimatedBorder", settings.AnimatedBorder, (to, value) => to.AnimatedBorder = value);
        Switch("Film grain and dark corners", "LockScreenGrain", settings.Grain, (to, value) => to.Grain = value);
        Hint("Uses your Windows account picture and name.");

        Pick("Background", "LockScreenBackground", new[]
        {
            new Choice<LockBackground>(LockBackground.Blurred, "The wallpaper, blurred"), new(LockBackground.Wallpaper, "The wallpaper, sharp"),
            new(LockBackground.Live, "Moving: videos play, pictures drift")
        }, settings.Background, (to, value) => to.Background = value);
        Slide("Blur", "LockScreenBlur", 0, 100, 5, Math.Round(settings.Blur * 100), "%", (to, value) => to.Blur = value / 100);
        Slide("Darken", "LockScreenDim", 0, 90, 5, Math.Round(settings.Dim * 100), "%", (to, value) => to.Dim = value / 100);
        Placeholder.SetText(Color("Accent", "LockScreenAccent", settings.AccentColor, (to, value) => to.AccentColor = value, optional: true), "Wallpaper");
        Placeholder.SetText(Color("Text", "LockScreenText", settings.TextColor, (to, value) => to.TextColor = value, optional: true), "Wallpaper color");
        

        Heading("Clock");
        var installed = Fonts.SystemFontFamilies.Select(font => font.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fonts = SuggestedFonts.Where(installed.Contains)
            .Concat(installed.Where(font => !SuggestedFonts.Contains(font, StringComparer.OrdinalIgnoreCase)).OrderBy(font => font))
            .Prepend(settings.ClockFont).Where(font => font.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(font => new Choice<string>(font, font)).Prepend(new Choice<string>("", "The style's own"));
        Pick("Font", "LockScreenFont", fonts, settings.ClockFont, (to, value) => to.ClockFont = value);
        Slide("Size", "LockScreenClockSize", 60, 300, 5, settings.ClockSize, " px", (to, value) => to.ClockSize = value);
        Pick("Place", "LockScreenClockPlace", new[]
        {
            new Choice<LockClockPlace>(LockClockPlace.Center, "In the middle"), new(LockClockPlace.Top, "At the top"), new(LockClockPlace.BottomLeft, "Bottom left")
        }, settings.ClockPlace, (to, value) => to.ClockPlace = value);
        Switch("24-hour clock", "LockScreenClock24", settings.Clock24Hour, (to, value) => to.Clock24Hour = value);
        Switch("Seconds", "LockScreenClockSeconds", settings.ClockSeconds, (to, value) => to.ClockSeconds = value);
        Text("Date", "LockScreenDateFormat", settings.DateFormat, (to, value) => to.DateFormat = value, "dddd, d MMMM, ddd d MMM yyyy");
        Hint("d = day, dddd = weekday, MMMM = month, yyyy = year.");

        Tab("Lines");
        
        Switch("Weather", "LockScreenWeather", settings.ShowWeather, (to, value) => to.ShowWeather = value);
        Text("Place", "LockScreenWeatherPlace", settings.WeatherPlace, (to, value) => to.WeatherPlace = value.Trim(), "Lisbon", whenDone: true);
        Hint("Empty = your current location.");
        Switch("Battery", "LockScreenBattery", settings.ShowBattery, (to, value) => to.ShowBattery = value);
        Switch("What is playing", "LockScreenNowPlaying", settings.ShowNowPlaying, (to, value) => to.ShowNowPlaying = value);
        Text("Your own line", "LockScreenMessage", settings.Message, (to, value) => to.Message = value, "If found, call 555 0100");
        Switch("Show \"Press any key\"", "LockScreenHint", settings.ShowHint, (to, value) => to.ShowHint = value);
        

        BuildLocking(settings);
    }

    private void BuildLocking(LockScreenSettings settings)
    {
        Tab("Locking");
        Switch("Use Belie's lock screen", "LockScreenEnabled", settings.Enabled, (to, value) => to.Enabled = value);
        
        var mode = Pick("When it goes away", "LockScreenMode", new[]
        {
            new Choice<LockMode>(LockMode.Automatic, "Ask for the password, if there is one"),
            new(LockMode.Secure, "Always lock"),
            new(LockMode.Privacy, "Just hide the desktop"),
            new(LockMode.BeliePassword, "Type a password on Belie's screen (not secure)")
        }, settings.Mode, (to, value) => to.Mode = value);
        var warning = Hint(WarningText(settings));
        // Belie's own password, for this mode: set here, kept only as a hash.
        var setOwn = Press(settings.OwnPassword == null ? "Set" : "Change", "LockScreenSetOwnPassword", () => SetOwnPassword());
        var removeOwn = Press("Remove", "LockScreenRemoveOwnPassword", () => StoreOwnPassword(null, null));
        var recovery = Press("Recovery code", "LockScreenRecoveryCode", () => NewRecoveryCode());
        setOwn.Margin = new Thickness(0); removeOwn.Margin = recovery.Margin = new Thickness(8, 0, 0, 0);
        var more = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        more.Children.Add(recovery); more.Children.Add(removeOwn);
        var ownRow = Row("Belie password", "LockScreenOwnPassword", setOwn, more);
        var ownText = Hint(OwnText(settings));
        void ShowOwn(LockScreenSettings now)
        {
            var on = now.Mode == LockMode.BeliePassword;
            warning.Visibility = ownRow.Visibility = ownText.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            removeOwn.Visibility = recovery.Visibility = now.OwnPassword != null ? Visibility.Visible : Visibility.Collapsed;
            setOwn.Content = now.OwnPassword == null ? "Set" : "Change";
            ownText.Text = OwnText(now); warning.Text = WarningText(now);
        }
        _showOwn = ShowOwn;
        ShowOwn(settings);
        var chosenMode = settings.Mode;
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedItem is not Choice<LockMode> picked || picked.Value == chosenMode) return;
            if (picked.Value == LockMode.BeliePassword && System.Windows.MessageBox.Show(Window.GetWindow(this)!,
                    "Windows stays unlocked underneath, so anyone can get past this with Ctrl+Alt+Del.\n\nOnly use it somewhere safe, like at home. Turn it on?",
                    "Not a real lock", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                // Put the old choice back; this runs again and finds nothing to ask.
                mode.SelectedItem = ((IEnumerable<Choice<LockMode>>)mode.ItemsSource).First(choice => choice.Value == chosenMode);
                return;
            }
            chosenMode = picked.Value;
            var now = _store.Load();
            now.Mode = picked.Value;
            ShowOwn(now);
            // Without a Windows password there is nothing to type, so ask for one of Belie's own straight away.
            if (picked.Value == LockMode.BeliePassword && now.OwnPassword == null && now.HasPassword == false)
                Dispatcher.BeginInvoke(() => SetOwnPassword());
        };
        var check = Press("Check again", "LockScreenCheckPassword", () =>
        {
            SaveNow();
            var found = LockScreenService.CheckPassword();
            var saved = _store.Load();
            saved.HasPassword = found;
            _store.Save(saved);
            _service?.Apply();
            if (_password != null) _password.Text = PasswordText(found);
        });
        check.Margin = new Thickness(0);
        // The button sits in the card, on the password's own row.
        Row("Password", "LockScreenPasswordState", check);
        _password = Hint(PasswordText(settings.HasPassword));

        Switch("Pause music and videos", "LockScreenPauseMedia", settings.PauseMedia, (to, value) => to.PauseMedia = value);
        Hint("They play again when you unlock.");
        Switch("Silence other apps", "LockScreenMuteSounds", settings.MuteSounds, (to, value) => to.MuteSounds = value);
        Hint("Calls, notifications and other sounds stay quiet while it is up. Their sound comes back when it goes away.");
        Switch("Go dark when idle", "LockScreenGoDark", settings.GoDark, (to, value) => to.GoDark = value);
        Hint("After a minute it turns black and stops drawing, to keep the laptop cool. A key or the mouse brings it back.");
        Switch("Efficiency mode for apps", "LockScreenEfficiencyMode", settings.EfficiencyMode, (to, value) => to.EfficiencyMode = value);
        Hint("After 10 minutes locked, your apps run slower to save power. They are back to normal when you unlock.");
        Slide("Show after idle", "LockScreenIdle", 0, 60, 1, settings.IdleMinutes, " min", (to, value) => to.IdleMinutes = (int)Math.Round(value), zero: "Keys only");
        Keys(settings);
        _keysProblem = Hint("");
        _keysProblem.Visibility = Visibility.Collapsed;
        Hint("Win+L can't be used: Windows keeps it.");

        Heading("Windows lock screen");
        Switch("Use the blurred wallpaper", "LockScreenWindowsImage", settings.WindowsLockImage, (to, value) => to.WindowsLockImage = value);
        Hint("Turns off Windows Spotlight.");
        var open = Press("Open Windows lock screen settings", "LockScreenWindowsSettings", () =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:lockscreen") { UseShellExecute = true }); }
            catch (Exception ex) { Status = "Windows settings could not be opened: " + ex.Message; }
        });
        open.HorizontalAlignment = HorizontalAlignment.Left;
        Add(open);
    }

    private Action<LockScreenSettings>? _showOwn;

    private static string OwnText(LockScreenSettings settings) => settings.OwnPassword == null
        ? settings.HasPassword == false ? "Set one to have something to type." : "Not set: your Windows password is used."
        : settings.RecoveryCode != null ? "Belie's screen asks for this one, not your Windows password. Forgot it? Your recovery code gets you back in."
        : LockScreenService.CanHandOver(settings) ? "Belie's screen asks for this one, not your Windows password. Forgot it? Use Windows sign-in on the lock screen."
        : "Belie's screen asks for this one, not your Windows password. There's no recovery code yet: make one, in case you forget it.";

    private static string WarningText(LockScreenSettings settings) => LockScreenService.CanHandOver(settings)
        ? $"Not a real lock: Ctrl+Alt+Del can get past it. After {LockScreenSystem.MostTries} wrong tries, Windows takes over."
        : $"Not a real lock: Ctrl+Alt+Del can get past it. After {LockScreenSystem.MostTries} wrong tries, it makes you wait.";

    /// <summary>Asks for a new password twice and keeps its hash.</summary>
    private void SetOwnPassword()
    {
        if (OwnPasswordDialog.Ask(Window.GetWindow(this)) is { } made) StoreOwnPassword(made.Password, made.Recovery);
    }

    /// <summary>A new recovery code for the password there is, shown once. The old one stops working.</summary>
    private void NewRecoveryCode()
    {
        var owner = Window.GetWindow(this);
        if (_store.Load().RecoveryCode != null && System.Windows.MessageBox.Show(owner!,
                "Make a new recovery code? The one you have now stops working.", "Recovery code",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var code = OwnPasswordDialog.NewCode(owner);
        SaveNow();
        var saved = _store.Load();
        if (saved.OwnPassword == null) return;
        saved.RecoveryCode = code;
        _store.Save(saved);
        _showOwn?.Invoke(saved);
        Status = "New recovery code made.";
    }

    private void StoreOwnPassword(OwnPassword? own, OwnPassword? recovery)
    {
        SaveNow();
        var saved = _store.Load();
        saved.OwnPassword = own;
        saved.RecoveryCode = recovery;
        _store.Save(saved);
        _service?.Apply();
        _showOwn?.Invoke(saved);
        ShowPreview(saved);
        Status = own == null ? "Belie password removed." : "Belie password set.";
    }

    private static readonly (LockStyle Style, string Name, string About)[] Styles =
    {
        (LockStyle.Hyprlock, "Hyprlock", "Clock, picture, round field"),
        (LockStyle.Stacked, "Stacked", "Huge hours over minutes"),
        (LockStyle.Glass, "Glass", "One frosted card"),
        (LockStyle.Terminal, "Terminal", "A shell prompt"),
        (LockStyle.Wordmark, "Wordmark", "BELIE in big block letters"),
        (LockStyle.Analog, "Analog", "A clock face with hands"),
        (LockStyle.Neon, "Neon", "Glow over a horizon grid"),
        (LockStyle.Minimal, "Minimal", "Thin clock, little else"),
        (LockStyle.Bento, "Bento", "Tiles for everything"),
        (LockStyle.Anime, "Anime", "Sharp art, manga clock, speech bubble"),
        (LockStyle.Washi, "Washi", "Thin Mincho, brush circle, a seal")
    };

    /// <summary>A small live picture of each style, so the choice is made by looking rather than by name.</summary>
    private void StyleCards(LockScreenSettings settings)
    {
        var chosen = settings.Style;
        var state = _store.LoadState();
        var cards = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
        var frames = new Dictionary<LockStyle, Border>();
        void Show()
        {
            foreach (var (style, frame) in frames)
            {
                if (style == chosen) frame.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
                else frame.BorderBrush = System.Windows.Media.Brushes.Transparent;
                AutomationProperties.SetItemStatus(frame, style == chosen ? "Selected" : "");
            }
        }
        foreach (var (style, name, about) in Styles)
        {
            var look = new LockScreenSettings
            {
                Style = style, ShowUser = settings.ShowUser, DisplayName = settings.DisplayName, AnimatedBorder = false, Grain = settings.Grain,
                Background = settings.Background, Blur = settings.Blur, Dim = settings.Dim, AccentColor = settings.AccentColor, TextColor = settings.TextColor,
                ShowWeather = settings.ShowWeather, ShowBattery = settings.ShowBattery, ShowNowPlaying = false, ShowHint = settings.ShowHint, Clock24Hour = settings.Clock24Hour
            };
            var thumbnail = new Border { Width = 192, Height = 108, CornerRadius = new CornerRadius(9), ClipToBounds = true, IsHitTestVisible = false,
                Child = new LockScreenView(look, state, live: false, secure: LockScreenService.Secure(settings)) };
            thumbnail.Clip = new System.Windows.Media.RectangleGeometry(new Rect(0, 0, 192, 108), 9, 9);
            var title = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 8, 0, 0) };
            var line = new TextBlock { Text = about, FontSize = 12, Margin = new Thickness(4, 2, 0, 2) };
            line.SetResourceReference(StyleProperty, "HintText");
            var body = new StackPanel();
            body.Children.Add(thumbnail); body.Children.Add(title); body.Children.Add(line);
            var frame = new Border { Child = body, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12), Padding = new Thickness(4), Margin = new Thickness(0, 0, 10, 10), Cursor = System.Windows.Input.Cursors.Hand, Background = System.Windows.Media.Brushes.Transparent };
            AutomationProperties.SetAutomationId(frame, "LockScreenStyle" + style);
            AutomationProperties.SetName(frame, name + " style");
            frame.MouseLeftButtonUp += (_, _) => { chosen = style; Show(); Changed(); };
            frame.Focusable = true;
            frame.KeyDown += (_, e) => { if (e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space) { chosen = style; Show(); Changed(); e.Handled = true; } };
            frames[style] = frame;
            cards.Children.Add(frame);
        }
        Add(cards);
        OnSave(to => to.Style = chosen);
        Show();
    }

    private static string PasswordText(bool? found) => found switch
    {
        true => "You have a password, so Windows asks for it afterwards.",
        false => "No password on this account: anyone can get past it.",
        null => "Not checked yet."
    };

    private void Keys(LockScreenSettings settings)
    {
        var box = new TextBox { Text = settings.Keys, Width = 220, IsReadOnly = true, ToolTip = "Click, then press the keys" };
        box.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.Tab) return;
            e.Handled = true;
            if (key is Key.Back or Key.Delete) { box.Text = ""; Changed(); return; }
            try
            {
                var text = ProfileShortcutManager.Format(new KeyGesture(key, Keyboard.Modifiers));
                if (ProfileShortcutManager.TryParse(text, out KeyGesture? _, out var error)) { box.Text = text; Changed(); }
                else if (key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)) Status = error;
            }
            catch (Exception ex) when (ex is NotSupportedException or ArgumentException) { }
        };
        OnSave(to => to.Keys = box.Text);
        Row("Keys", "LockScreenKeys", box);
    }
}
