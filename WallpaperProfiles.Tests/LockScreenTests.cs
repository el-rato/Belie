using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WallpaperProfiles.Coordination;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using WallpaperProfiles.UI;
using Xunit;
using Color = System.Drawing.Color;
using PixelFormat = System.Drawing.Imaging.PixelFormat;
using Size = System.Drawing.Size;

namespace WallpaperProfiles.Tests;

public class LockScreenTests
{
    [Theory]
    [InlineData(false, 1327, PasswordState.None)]
    [InlineData(true, 0, PasswordState.None)]
    [InlineData(false, 1326, PasswordState.Set)]
    [InlineData(false, 1331, PasswordState.Unknown)]
    internal void A_blank_password_is_told_apart_from_a_wrong_one(bool signedIn, int error, PasswordState expected)
        => Assert.Equal(expected, LockScreenSystem.Classify(signedIn, error));

    [Theory]
    [InlineData(LockMode.Automatic, PasswordState.None, false)]
    [InlineData(LockMode.Automatic, PasswordState.Set, true)]
    [InlineData(LockMode.Automatic, PasswordState.Unknown, true)]
    [InlineData(LockMode.Privacy, PasswordState.Set, false)]
    [InlineData(LockMode.Secure, PasswordState.None, true)]
    internal void Locking_follows_the_mode_and_errs_on_the_side_of_asking(LockMode mode, PasswordState password, bool secure)
        => Assert.Equal(secure, LockScreenSystem.IsSecure(mode, password));

    [Fact]
    public void Belies_own_password_mode_never_locks_Windows_and_needs_a_password_to_ask_for()
    {
        Assert.False(LockScreenSystem.IsSecure(LockMode.BeliePassword, PasswordState.Set));
        Assert.True(LockScreenService.AsksPassword(new LockScreenSettings { Mode = LockMode.BeliePassword, HasPassword = true }));
        Assert.True(LockScreenService.AsksPassword(new LockScreenSettings { Mode = LockMode.BeliePassword, HasPassword = null }));
        // Without a password there is nothing to type: it is a privacy screen.
        Assert.False(LockScreenService.AsksPassword(new LockScreenSettings { Mode = LockMode.BeliePassword, HasPassword = false }));
        Assert.False(LockScreenService.AsksPassword(new LockScreenSettings { Mode = LockMode.Secure, HasPassword = true }));
        Assert.False(LockScreenService.Secure(new LockScreenSettings { Mode = LockMode.BeliePassword, HasPassword = true }));
    }

    [Theory]
    [InlineData(0x5B, false, false, true)]  // Windows key
    [InlineData(0x09, true, false, true)]   // Alt+Tab
    [InlineData(0x09, false, false, false)] // Tab moves between the field and its button
    [InlineData(0x73, true, false, true)]   // Alt+F4
    [InlineData(0x1B, false, true, true)]   // Ctrl+Esc
    [InlineData(0x1B, false, false, false)] // Esc puts the field away
    [InlineData(0x41, false, false, false)] // Letters are typed
    public void Only_the_keys_that_leave_the_screen_are_held_back(int key, bool alt, bool control, bool blocked)
        => Assert.Equal(blocked, KeyboardGuard.Blocks(key, alt, control));

    [Fact]
    public void The_password_field_comes_out_when_asked_and_goes_away_with_Escape()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var view = new LockScreenView(new LockScreenSettings(), new LockScreenState(), live: false, secure: false, asksPassword: true);
                var window = new Window { Content = view, Width = 960, Height = 540, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                Pump();
                Assert.False(view.AskingPassword);
                // With a password to type, the field asks for it from the start.
                Assert.Contains("Enter password", Descendants(view).OfType<TextBlock>().Select(text => text.Text));
                // A click counts only on the field.
                var clicks = 0;
                view.FieldClicked += () => clicks++;
                MouseUp(view);
                Assert.Equal(0, clicks);
                MouseUp(Descendants(view).OfType<Border>().Single(border => border.Cursor == System.Windows.Input.Cursors.Hand && Descendants(border).OfType<PasswordBox>().Any()));
                Assert.Equal(1, clicks);
                // The password box keeps clicks to itself, but a click on it still counts.
                MouseUp(Descendants(view).OfType<PasswordBox>().Single());
                Assert.Equal(2, clicks);
                view.ShowPassword();
                Pump();
                Assert.True(view.AskingPassword);
                var box = Descendants(view).OfType<PasswordBox>().Single();
                // The cursor shows as soon as the field opens, before anything is typed.
                Assert.True(view.CaretShown);
                // Each typed character is drawn, and deleting takes them away again.
                box.Password = "abc";
                Pump();
                Assert.Equal(3, view.TypedDots);
                box.Password = "a";
                Pump();
                Assert.Equal(1, view.TypedDots);
                box.Clear();
                Pump();
                Assert.Equal(0, view.TypedDots);
                Assert.True(view.CaretShown);
                Assert.Contains(Descendants(view).OfType<System.Windows.Controls.Button>(), button => Equals(button.Content, "Use Windows sign-in"));
                var handedOver = false;
                view.HandOver += () => handedOver = true;
                Descendants(view).OfType<System.Windows.Controls.Button>().Single().RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.True(handedOver);
                var source = PresentationSource.FromVisual(box)!;
                box.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, System.Windows.Input.Key.Escape) { RoutedEvent = UIElement.KeyDownEvent });
                Assert.False(view.AskingPassword);
                window.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Theory]
    [InlineData(LockStyle.Hyprlock)]
    [InlineData(LockStyle.Bento)]
    public void The_music_controls_come_up_while_the_pointer_is_on_the_music_icon(LockStyle style)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var view = new LockScreenView(new LockScreenSettings { Style = style }, new LockScreenState(), live: false, secure: false, asksPassword: true);
                var window = new Window { Content = view, Width = 960, Height = 540, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                Pump();
                Assert.False(view.MusicControlsShown);
                view.HoverMusic(true);
                Pump();
                Assert.True(view.MusicControlsShown);
                foreach (var name in new[] { "Previous", "Play or pause", "Next" })
                    Assert.Contains(Descendants(view).OfType<Border>(), border => System.Windows.Automation.AutomationProperties.GetName(border) == name);
                view.HoverMusic(false);
                Pump();
                Assert.False(view.MusicControlsShown);
                window.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>
    /// A glow on something that keeps changing is worked out again every frame, which a laptop's built-in graphics
    /// cannot keep up with at 144 Hz: the turning border colors must never sit under a real effect.
    /// </summary>
    [Fact]
    public void No_glow_is_worked_out_again_every_frame()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                foreach (var style in Enum.GetValues<LockStyle>().Where(style => style != LockStyle.Manuscript))
                {
                    var view = new LockScreenView(new LockScreenSettings { Style = style, AnimatedBorder = true }, new LockScreenState(), live: true, secure: false, asksPassword: true);
                    var window = new Window { Content = view, Width = 960, Height = 540, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                    window.Show();
                    Pump(1500);
                    view.ShowPassword();
                    Pump();
                    static bool Turning(DependencyObject part) => part switch
                    {
                        Border border => border.BorderBrush?.HasAnimatedProperties == true,
                        System.Windows.Shapes.Shape shape => shape.Stroke?.HasAnimatedProperties == true || shape.Fill?.HasAnimatedProperties == true,
                        TextBlock text => text.Foreground?.HasAnimatedProperties == true,
                        _ => false
                    };
                    foreach (var glowing in Descendants(view).OfType<UIElement>().Where(element => element.Effect is System.Windows.Media.Effects.DropShadowEffect))
                        Assert.False(Turning(glowing) || Descendants(glowing).Any(Turning), $"{style}: a {glowing.GetType().Name} glows over turning colors");
                    var field = Descendants(view).OfType<GlowBorder>().Last(border => Descendants(border).OfType<PasswordBox>().Any());
                    Assert.Null(field.Effect);
                    if (style is LockStyle.Hyprlock or LockStyle.Neon or LockStyle.Anime) Assert.True(field.GlowsFromPicture, $"{style}: the field's glow is not drawn");
                    window.Close();
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(120)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void MouseUp(UIElement element) => element.RaiseEvent(
        new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseUpEvent });

    private static void Pump(int milliseconds = 600)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < until)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(20);
        }
    }

    [Fact]
    public void A_test_builds_screensaver_is_told_where_its_data_is()
        => Assert.Equal(@"C:\Apps\Belie.scr.data", LockScreenSystem.DataNotePath(@"C:\Apps\Belie.scr"));

    [Fact]
    public void Unchecked_accounts_are_treated_as_having_a_password()
    {
        Assert.True(LockScreenService.Secure(new LockScreenSettings { HasPassword = null }));
        Assert.False(LockScreenService.Secure(new LockScreenSettings { HasPassword = false }));
    }

    [Theory]
    [InlineData("/s", "Show")]
    [InlineData("/S", "Show")]
    [InlineData("/p 1234", "Preview")]
    [InlineData("/p:1234", "Preview")]
    [InlineData("/c:5678", "Configure")]
    [InlineData("", "Configure")]
    public void The_screensaver_switches_Windows_uses_are_understood(string argument, string expected)
    {
        var args = argument.Length == 0 ? Array.Empty<string>() : argument.Split(' ');
        Assert.Equal(expected, LockScreenSystem.ReadRequest(args).ToString());
    }

    [Theory]
    [InlineData("/s --standby 1234", 1234)]
    [InlineData("/S --STANDBY 42", 42)]
    [InlineData("/s", 0)]
    [InlineData("/s --standby", 0)]
    [InlineData("/s --standby nope", 0)]
    [InlineData("/s --standby -5", 0)]
    public void A_waiting_lock_screen_is_told_which_app_it_waits_for(string argument, int expected)
    {
        var found = LockScreenStandby.TryReadParent(argument.Split(' '), out var parent);
        Assert.Equal(expected > 0, found);
        if (found) Assert.Equal(expected, parent);
        // Still shown as the screensaver, which is what it is.
        Assert.Equal(LockScreenSystem.ScreenSaverRequest.Show, LockScreenSystem.ReadRequest(argument.Split(' ')));
    }

    [Fact]
    public void Turning_it_on_and_off_gives_Windows_back_its_own_screensaver_settings()
    {
        var name = @"Software\Belie.Tests\Lock-" + Guid.NewGuid().ToString("N");
        using var root = Registry.CurrentUser.CreateSubKey(name);
        try
        {
            using (var desktop = root.CreateSubKey(@"Control Panel\Desktop"))
            {
                desktop.SetValue("ScreenSaveActive", "1");
                desktop.SetValue("ScreenSaveTimeOut", "900");
                desktop.SetValue("SCRNSAVE.EXE", @"C:\Windows\system32\Mystify.scr");
            }
            var settings = new LockScreenSettings { Enabled = true, IdleMinutes = 3 };
            settings.Previous = LockScreenSystem.Apply(settings, secure: true, root, tellWindows: false);
            using (var desktop = root.OpenSubKey(@"Control Panel\Desktop")!)
            {
                Assert.EndsWith(".scr", (string)desktop.GetValue("SCRNSAVE.EXE")!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Mystify", (string)desktop.GetValue("SCRNSAVE.EXE")!);
                Assert.Equal("180", desktop.GetValue("ScreenSaveTimeOut"));
                Assert.Equal("1", desktop.GetValue("ScreenSaverIsSecure"));
            }
            Assert.NotNull(settings.Previous);
            Assert.Equal("900", settings.Previous!.TimeOut);

            // A second save while on keeps the first backup, not Belie's own values.
            settings.IdleMinutes = 0;
            settings.Previous = LockScreenSystem.Apply(settings, secure: false, root, tellWindows: false);
            Assert.Equal("900", settings.Previous!.TimeOut);
            using (var desktop = root.OpenSubKey(@"Control Panel\Desktop")!)
                Assert.Equal("0", desktop.GetValue("ScreenSaveActive"));

            settings.Enabled = false;
            settings.Previous = LockScreenSystem.Apply(settings, secure: false, root, tellWindows: false);
            Assert.Null(settings.Previous);
            using (var desktop = root.OpenSubKey(@"Control Panel\Desktop")!)
            {
                Assert.Equal(@"C:\Windows\system32\Mystify.scr", desktop.GetValue("SCRNSAVE.EXE"));
                Assert.Equal("900", desktop.GetValue("ScreenSaveTimeOut"));
                Assert.Equal("1", desktop.GetValue("ScreenSaveActive"));
                // It had none before, so it has none after.
                Assert.Null(desktop.GetValue("ScreenSaverIsSecure"));
            }
            // Off with nothing to give back changes nothing.
            Assert.Null(LockScreenSystem.Apply(settings, secure: false, root, tellWindows: false));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(name, throwOnMissingSubKey: false); }
    }

    [Fact]
    public void The_background_is_blurred_and_darkened()
    {
        using var stripes = new Bitmap(320, 180, PixelFormat.Format32bppRgb);
        for (var x = 0; x < 320; x++)
            for (var y = 0; y < 180; y++)
                stripes.SetPixel(x, y, x / 8 % 2 == 0 ? Color.White : Color.Black);
        double Spread(Bitmap picture) { var values = Enumerable.Range(40, 240).Select(x => (double)picture.GetPixel(x, 90).R).ToArray(); var mean = values.Average(); return values.Average(v => (v - mean) * (v - mean)); }
        double Mean(Bitmap picture) => Enumerable.Range(40, 240).Average(x => (double)picture.GetPixel(x, 90).R);

        using var sharp = LockImage.Render(stripes, new Size(320, 180), 0, 0, null);
        using var soft = LockImage.Render(stripes, new Size(320, 180), .6, 0, null);
        using var dark = LockImage.Render(stripes, new Size(320, 180), .6, .5, null);
        Assert.True(Spread(soft) < Spread(sharp) / 10, $"Blur left a spread of {Spread(soft):0} against {Spread(sharp):0}.");
        Assert.True(Mean(dark) < Mean(soft) * .6);
        Assert.Equal(new Size(320, 180), soft.Size);
    }

    [Fact]
    public void Settings_and_state_are_kept_in_files_of_their_own()
    {
        var folder = Path.Combine(Path.GetTempPath(), "belie-lock-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LockScreenStore(folder);
            Assert.False(store.Load().Enabled);
            store.Save(new LockScreenSettings { Enabled = true, Mode = LockMode.Privacy, HasPassword = false, ClockPlace = LockClockPlace.BottomLeft, Previous = new ScreenSaverBackup { TimeOut = "600" } });
            store.SaveState(new LockScreenState { Wallpaper = @"C:\a.jpg", Accent = "#AABBCC", Secure = false });
            var settings = store.Load();
            Assert.True(settings.Enabled);
            Assert.Equal(LockMode.Privacy, settings.Mode);
            Assert.False(settings.HasPassword);
            Assert.Equal(LockClockPlace.BottomLeft, settings.ClockPlace);
            Assert.Equal("600", settings.Previous!.TimeOut);
            Assert.False(store.LoadState().Secure);
            Assert.Equal("#AABBCC", store.LoadState().Accent);
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    [Theory]
    [InlineData(LockStyle.Hyprlock, false)]
    [InlineData(LockStyle.Hyprlock, true)]
    [InlineData(LockStyle.Stacked, false)]
    [InlineData(LockStyle.Glass, false)]
    [InlineData(LockStyle.Stacked, true)]
    [InlineData(LockStyle.Glass, true)]
    [InlineData(LockStyle.Terminal, false)]
    [InlineData(LockStyle.Terminal, true)]
    [InlineData(LockStyle.Wordmark, false)]
    [InlineData(LockStyle.Wordmark, true)]
    [InlineData(LockStyle.Analog, false)]
    [InlineData(LockStyle.Analog, true)]
    [InlineData(LockStyle.Neon, false)]
    [InlineData(LockStyle.Neon, true)]
    [InlineData(LockStyle.Minimal, false)]
    [InlineData(LockStyle.Minimal, true)]
    [InlineData(LockStyle.Bento, false)]
    [InlineData(LockStyle.Bento, true)]
    [InlineData(LockStyle.Anime, false)]
    [InlineData(LockStyle.Anime, true)]
    [InlineData(LockStyle.Washi, false)]
    [InlineData(LockStyle.Washi, true)]
    public void Each_style_shows_the_clock_over_the_blurred_wallpaper(LockStyle style, bool asks)
    {
        Exception? failure = null;
        var folder = Path.Combine(Path.GetTempPath(), "belie-lock-view-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var thread = new Thread(() =>
        {
            try
            {
                var wallpaper = Environment.GetEnvironmentVariable("BELIE_LOCK_WALLPAPER") is { Length: > 0 } chosen && File.Exists(chosen) ? chosen : Path.Combine(folder, "wallpaper.png");
                if (!File.Exists(wallpaper))
                    using (var picture = new Bitmap(1280, 720))
                    using (var graphics = Graphics.FromImage(picture))
                    using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, 1280, 720), Color.FromArgb(255, 40, 90, 160), Color.FromArgb(255, 230, 140, 80), 30f))
                    {
                        graphics.FillRectangle(brush, 0, 0, 1280, 720);
                        using var sun = new SolidBrush(Color.FromArgb(255, 255, 240, 200));
                        graphics.FillEllipse(sun, 800, 150, 220, 220);
                        picture.Save(wallpaper, ImageFormat.Png);
                    }
                var settings = new LockScreenSettings { Style = style, Message = "Back in five", Mode = asks ? LockMode.BeliePassword : LockMode.Automatic };
                var accent = "#F2C48D";
                if (wallpaper != Path.Combine(folder, "wallpaper.png"))
                    using (var image = System.Drawing.Image.FromFile(wallpaper)) { var found = LockAccent.From(WallpaperColors.Sample(image, 160, 90)); accent = $"#{found.R:X2}{found.G:X2}{found.B:X2}"; }
                var state = new LockScreenState { Wallpaper = wallpaper, Accent = accent, Weather = "☀  21°  Lisbon" };
                var view = new LockScreenView(settings, state, live: false, secure: true, asksPassword: asks);
                var window = new Window { Content = view, Width = 1280, Height = 720, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                Pump(3000);
                if (asks) { view.ShowPassword(); if (Environment.GetEnvironmentVariable("BELIE_LOCK_TYPED") != "0") Descendants(view).OfType<PasswordBox>().Single().Password = "hunter2"; Pump(600); }
                var texts = Descendants(view).OfType<TextBlock>().Select(text => text.Text).ToList();
                var now = new[] { DateTime.Now, DateTime.Now.AddMinutes(-1) };
                if (style == LockStyle.Stacked) Assert.Contains(texts, text => now.Any(time => text == time.ToString("mm")));
                else Assert.Contains(texts, text => now.Any(time => text == time.ToString("HH:mm")));
                Assert.Contains("Back in five", texts);
                Assert.Contains("☀  21°  Lisbon", texts);
                if (!asks) Assert.Contains(texts, text => text.StartsWith(style == LockStyle.Terminal ? "press any key to unlock" : "Press any key to unlock"));
                Assert.Contains(Descendants(view).OfType<System.Windows.Controls.Image>(), image => image.Source is BitmapSource);

                var target = Environment.GetEnvironmentVariable("BELIE_LOCK_SHOT");
                if (!string.IsNullOrEmpty(target))
                {
                    var shot = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    shot.Render(view);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(shot));
                    using var file = File.Create(Path.Combine(target, $"lock-{style}{(asks ? "-password" : "")}.png"));
                    encoder.Save(file);
                }
                window.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        try { Directory.Delete(folder, true); } catch (IOException) { }
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void Belie_passwords_are_kept_as_a_salted_hash_and_checked()
    {
        using var right = Secure("tower-of-london");
        using var wrong = Secure("tower-of-london!");
        var own = OwnPasswords.Make(right);
        Assert.DoesNotContain("tower", own.Hash + own.Salt);
        Assert.NotEqual(own.Salt, OwnPasswords.Make(right).Salt);
        Assert.True(OwnPasswords.Verify(right, own));
        Assert.False(OwnPasswords.Verify(wrong, own));
        Assert.False(OwnPasswords.Verify(right, new OwnPassword { Salt = "x", Hash = "!", Iterations = 1 }));
        using var again = Secure("tower-of-london");
        Assert.True(OwnPasswords.Same(right, again));
        Assert.False(OwnPasswords.Same(right, wrong));
    }

    [Fact]
    public void A_Belie_password_without_a_Windows_one_asks_and_never_hands_over()
    {
        using var typed = Secure("1234");
        var settings = new LockScreenSettings { Mode = LockMode.BeliePassword, HasPassword = false };
        Assert.False(LockScreenService.AsksPassword(settings));
        settings.OwnPassword = OwnPasswords.Make(typed);
        Assert.True(LockScreenService.AsksPassword(settings));
        Assert.False(LockScreenService.CanHandOver(settings));
        settings.HasPassword = true;
        Assert.True(LockScreenService.CanHandOver(settings));
        Assert.True(LockScreenService.CanHandOver(new LockScreenSettings { Mode = LockMode.BeliePassword, HasPassword = true }));
    }

    [Fact]
    public void Typing_sends_a_gust_through_the_petals()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var settings = new LockScreenSettings { Style = LockStyle.Anime, ShowNowPlaying = false, Mode = LockMode.BeliePassword, HasPassword = true };
                var view = new LockScreenView(settings, new LockScreenState(), live: true, secure: false, asksPassword: true);
                var window = new Window { Content = view, Width = 960, Height = 540, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                Pump(1500);
                Assert.Equal(0, view.PetalsBlown);
                view.ShowPassword();
                Descendants(view).OfType<PasswordBox>().Single().Password = "a";
                Pump(200);
                Assert.True(view.PetalsBlown > 10);
                window.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void The_anime_style_writes_the_date_in_Japanese()
    {
        Assert.Equal("十二月十日", LockScreenView.JapaneseDate(new DateTime(2026, 12, 10)));
        Assert.Equal("三月二十一日", LockScreenView.JapaneseDate(new DateTime(2026, 3, 21)));
        Assert.Equal("一月一日", LockScreenView.JapaneseDate(new DateTime(2026, 1, 1)));
        Assert.Equal("木曜日", LockScreenView.JapaneseWeekday(new DateTime(2026, 12, 10)));
    }

    [Fact]
    public void Efficiency_mode_leaves_Windows_Belie_and_already_slowed_apps_alone()
    {
        const string windows = @"C:\Windows";
        Assert.True(AppEfficiency.MaySlow(@"C:\Program Files\Mozilla Firefox\firefox.exe", 0x20, windows));
        Assert.False(AppEfficiency.MaySlow(@"C:\Windows\explorer.exe", 0x20, windows));
        Assert.False(AppEfficiency.MaySlow(@"C:\Users\me\AppData\Local\Belie\app\Belie.exe", 0x20, windows));
        Assert.False(AppEfficiency.MaySlow(@"C:\Program Files\App\app.exe", 0x40, windows));
        Assert.False(AppEfficiency.MaySlow("", 0x20, windows));
    }

    [Fact]
    public void An_app_goes_into_efficiency_mode_and_comes_back_as_it_was()
    {
        var pwsh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe");
        if (!File.Exists(pwsh)) return;
        using var app = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(pwsh, "-NoProfile -Command Start-Sleep 60") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            // It starts at whatever priority this test runs at, which a build machine may have lowered.
            var before = app.PriorityClass;
            if (before == System.Diagnostics.ProcessPriorityClass.Idle) return;
            var slowed = AppEfficiency.Slow(app.Id, Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            Assert.NotNull(slowed);
            app.Refresh();
            Assert.Equal(System.Diagnostics.ProcessPriorityClass.Idle, app.PriorityClass);
            Assert.True(AppEfficiency.Throttled(app.Id));
            Assert.True(AppEfficiency.Restore(slowed!));
            app.Refresh();
            Assert.Equal(before, app.PriorityClass);
            Assert.False(AppEfficiency.Throttled(app.Id));
            // An app that is already at the lowest priority is not touched.
            app.PriorityClass = System.Diagnostics.ProcessPriorityClass.Idle;
            Assert.Null(AppEfficiency.Slow(app.Id, Environment.GetFolderPath(Environment.SpecialFolder.Windows)));
        }
        finally { try { app.Kill(); } catch (InvalidOperationException) { } }
    }

    [Theory]
    [InlineData(LockStyle.Hyprlock)]
    [InlineData(LockStyle.Wordmark)]
    [InlineData(LockStyle.Neon)]
    public void Resting_stops_every_animation_and_the_clock_and_waking_starts_them_again(LockStyle style)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var settings = new LockScreenSettings { Style = style, ShowNowPlaying = false, ShowWeather = false, Background = LockBackground.Live };
                var view = new LockScreenView(settings, new LockScreenState(), live: true, secure: false);
                var window = new Window { Content = view, Width = 1920, Height = 1080, Left = -30000, Top = -30000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                Pump(2500);
                Assert.True(view.Animating > 0);
                Assert.True(view.Ticking);
                var process = System.Diagnostics.Process.GetCurrentProcess();
                TimeSpan Busy(int ms) { process.Refresh(); var from = process.TotalProcessorTime; Pump(ms); process.Refresh(); return process.TotalProcessorTime - from; }
                var awake = Busy(4000);
                view.Rest();
                Pump(300);
                Assert.Equal(0, view.Animating);
                Assert.False(view.Ticking);
                var resting = Busy(4000);
                view.Wake();
                Pump(300);
                Assert.True(view.Animating > 0);
                Assert.True(view.Ticking);
                if (Environment.GetEnvironmentVariable("BELIE_LOCK_CPU") is { Length: > 0 } file)
                    File.AppendAllText(file, $"{style}: awake {awake.TotalMilliseconds:0} ms of CPU in 4 s, resting {resting.TotalMilliseconds:0} ms\n");
                window.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw failure;
    }

    [Fact]
    public void Wrong_Belie_passwords_make_you_wait_and_the_right_one_unlocks()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                using var secret = Secure("letmein");
                var settings = new LockScreenSettings { Mode = LockMode.BeliePassword, HasPassword = false, OwnPassword = OwnPasswords.Make(secret) };
                var view = new LockScreenView(settings, new LockScreenState(), live: false, secure: false, asksPassword: true);
                var window = new Window { Content = view, Width = 960, Height = 540, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                Pump();
                Assert.DoesNotContain(Descendants(view).OfType<System.Windows.Controls.Button>(), button => Equals(button.Content, "Use Windows sign-in"));
                var unlocked = false; var handedOver = false;
                view.Unlocked += () => unlocked = true;
                view.HandOver += () => handedOver = true;
                view.ShowPassword();
                var box = Descendants(view).OfType<PasswordBox>().Single();
                void Type(string text)
                {
                    box.Password = text;
                    var source = PresentationSource.FromVisual(box)!;
                    box.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, System.Windows.Input.Key.Enter) { RoutedEvent = UIElement.KeyDownEvent });
                    Pump(900);
                }
                for (var i = 0; i < LockScreenSystem.MostTries; i++) Type("nope" + i);
                Assert.True(view.Waiting);
                Assert.False(handedOver);
                Assert.Contains(Descendants(view).OfType<TextBlock>(), text => text.Text.StartsWith("Too many tries. Try again in"));
                Assert.False(unlocked);

                var fresh = new LockScreenView(settings, new LockScreenState(), live: false, secure: false, asksPassword: true);
                window.Content = fresh;
                Pump();
                fresh.Unlocked += () => unlocked = true;
                fresh.ShowPassword();
                box = Descendants(fresh).OfType<PasswordBox>().Single();
                Type("letmein");
                Assert.True(unlocked);
                window.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("SemiBold")]
    public void Washi_brings_its_own_Mincho_with_every_character_it_draws(string weight)
    {
        var family = LockScreenView.WashiFont(weight);
        var found = family.GetTypefaces().Select(face => face.TryGetGlyphTypeface(out var glyphs) ? glyphs : null).FirstOrDefault(glyphs => glyphs != null);
        Assert.NotNull(found);
        Assert.Equal($"Belie Washi {weight}", found!.FamilyNames.Values.First());
        var drawn = "0123456789: " + string.Concat(Enumerable.Range(0, 365).Select(day => LockScreenView.JapaneseDate(new DateTime(2026, 1, 1).AddDays(day))))
            + string.Concat(Enumerable.Range(0, 7).Select(day => LockScreenView.JapaneseWeekday(new DateTime(2026, 12, 6 + day))));
        foreach (var c in drawn) Assert.True(found.CharacterToGlyphMap.ContainsKey(c), $"'{c}' is missing");
    }

    [Fact]
    public void An_open_lock_screen_follows_the_wallpaper_when_it_changes()
    {
        Exception? failure = null;
        var folder = Path.Combine(Path.GetTempPath(), "belie-lock-follow-" + Guid.NewGuid().ToString("N"));
        var thread = new Thread(() =>
        {
            try
            {
                Directory.CreateDirectory(folder);
                string Picture(string name, Color color)
                {
                    var path = Path.Combine(folder, name);
                    using var bitmap = new Bitmap(320, 180);
                    using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(color);
                    bitmap.Save(path, ImageFormat.Png);
                    return path;
                }
                var first = Picture("first.png", Color.SteelBlue);
                var second = Picture("second.png", Color.IndianRed);
                var store = new LockScreenStore(folder);
                store.SaveState(new LockScreenState { Wallpaper = first });
                var view = new LockScreenView(new LockScreenSettings { Style = LockStyle.Washi }, store.LoadState(), live: false, secure: false);
                var window = new Window { Content = view, Width = 640, Height = 360, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                Pump();
                var images = Descendants(view).OfType<System.Windows.Controls.Image>().ToList();
                var before = images.Select(image => image.Source).ToList();
                using var following = LockScreenWindow.FollowWallpaper(store.StateFile, () => true, now => _ = view.ChangeWallpaperAsync(now));
                Assert.NotNull(following);
                store.SaveState(new LockScreenState { Wallpaper = second });
                for (var waited = 0; waited < 5000 && view.ShownWallpaper != second; waited += 100) Pump(100);
                Pump(800);
                Assert.Equal(second, view.ShownWallpaper);
                // A new picture is drawn, not the one it opened with.
                Assert.Contains(images, image => image.Source is BitmapSource && !before.Contains(image.Source));
                window.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        try { Directory.Delete(folder, true); } catch (IOException) { }
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void A_recovery_code_is_kept_only_as_a_hash_and_forgives_how_it_is_typed()
    {
        var (code, hash) = RecoveryCodes.Make();
        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){3}$", code);
        Assert.DoesNotContain(code.Replace("-", ""), hash.Hash + hash.Salt);
        Assert.NotEqual(code, RecoveryCodes.Make().Code);
        using (var exact = Secure(code)) Assert.True(RecoveryCodes.Verify(exact, hash));
        // Lower case, no dashes, spaces, and a 0 written as O or a 1 as I or L all still work.
        var loose = code.Replace("-", " ").ToLowerInvariant().Replace('0', 'o').Replace('1', 'l');
        using (var typed = Secure(loose)) Assert.True(RecoveryCodes.Verify(typed, hash));
        var wrong = (code[0] == 'A' ? 'B' : 'A') + code[1..];
        using (var typed = Secure(wrong)) Assert.False(RecoveryCodes.Verify(typed, hash));
        using (var shorter = Secure(code[..^1])) Assert.False(RecoveryCodes.Verify(shorter, hash));
    }

    [Fact]
    public void A_forgotten_password_gets_back_in_with_the_recovery_code_which_then_removes_it()
    {
        Exception? failure = null;
        var folder = Path.Combine(Path.GetTempPath(), "belie-lock-recovery-" + Guid.NewGuid().ToString("N"));
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                using var secret = Secure("letmein");
                var (code, hash) = RecoveryCodes.Make();
                var settings = new LockScreenSettings { Mode = LockMode.BeliePassword, HasPassword = false, OwnPassword = OwnPasswords.Make(secret), RecoveryCode = hash };
                var store = new LockScreenStore(folder);
                store.Save(settings);
                var view = new LockScreenView(settings, new LockScreenState(), live: false, secure: false, asksPassword: true);
                var window = new Window { Content = view, Width = 960, Height = 540, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                Pump();
                var unlocked = false; var recovered = false;
                view.Unlocked += () => unlocked = true;
                view.Recovered += () => recovered = true;
                var forgot = Descendants(view).OfType<System.Windows.Controls.Button>().Single(button => Equals(button.Content, "Forgot password?"));
                forgot.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.True(view.Recovering);
                Assert.True(view.AskingPassword);
                Assert.Contains("Recovery code", Descendants(view).OfType<TextBlock>().Select(text => text.Text));
                var box = Descendants(view).OfType<PasswordBox>().Single();
                void Type(string text)
                {
                    box.Password = text;
                    box.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, System.Windows.Input.Key.Enter) { RoutedEvent = UIElement.KeyDownEvent });
                    Pump(900);
                }
                // The password itself is not a recovery code.
                Type("letmein");
                Assert.False(unlocked);
                Assert.Contains(Descendants(view).OfType<TextBlock>(), text => text.Text.StartsWith("Wrong recovery code."));
                Type(code);
                Assert.True(recovered);
                Assert.True(unlocked);

                // What the lock window does then: the forgotten password and the used code are gone.
                var before = LockScreenWindow.Store;
                LockScreenWindow.Store = store;
                try { LockScreenWindow.ForgetOwnPassword(); } finally { LockScreenWindow.Store = before; }
                var saved = store.Load();
                Assert.Null(saved.OwnPassword);
                Assert.Null(saved.RecoveryCode);
                Assert.Equal(LockMode.BeliePassword, saved.Mode);
                window.Close();

                // Without a code, it says how to get in anyway.
                var none = new LockScreenView(new LockScreenSettings { Mode = LockMode.BeliePassword, HasPassword = false, OwnPassword = OwnPasswords.Make(secret) }, new LockScreenState(), live: false, secure: false, asksPassword: true);
                window = new Window { Content = none, Width = 960, Height = 540, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                Pump();
                none.Forgot();
                Assert.False(none.Recovering);
                Assert.Contains(Descendants(none).OfType<TextBlock>(), text => text.Text.StartsWith("No recovery code was made. Press Ctrl+Alt+Del"));
                window.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(90)));
        try { Directory.Delete(folder, true); } catch (IOException) { }
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void The_lock_accent_is_the_wallpapers_strongest_hue_and_silver_for_a_grey_one()
    {
        var grey = Enumerable.Range(0, 1000).Select(i => (i % 200) * 0x010101).ToArray();
        Assert.Equal(LockAccent.Fallback, LockAccent.From(grey));
        // Mostly dark grey with a red patch: red wins over the grey average.
        var dark = Enumerable.Range(0, 1000).Select(i => i < 150 ? 0x902020 : 0x202020).ToArray();
        var (hue, saturation, light) = LockAccent.ToHsl(LockAccent.From(dark));
        Assert.True(hue < 15 || hue > 345, $"hue {hue}");
        Assert.True(saturation > .45 && light > .55);
    }

    [Fact]
    public void A_grey_accent_brightens_instead_of_turning_into_a_color()
    {
        var turned = LockScreenView.Turn(System.Windows.Media.Color.FromRgb(0x90, 0x90, 0x90), 70);
        Assert.True(Math.Abs(turned.R - turned.G) < 8 && Math.Abs(turned.G - turned.B) < 8);
        Assert.True(turned.R > 200);
    }

    [Fact]
    public void Media_is_paused_while_locked_unless_turned_off()
    {
        Assert.True(new LockScreenSettings().PauseMedia);
        var folder = Path.Combine(Path.GetTempPath(), "belie-lock-media-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LockScreenStore(folder);
            store.Save(new LockScreenSettings { PauseMedia = false });
            Assert.False(store.Load().PauseMedia);
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    [Fact]
    public void Settings_saved_with_the_old_manuscript_style_open_as_the_wordmark()
    {
        var folder = Path.Combine(Path.GetTempPath(), "belie-lock-style-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LockScreenStore(folder);
            store.Save(new LockScreenSettings { Style = LockStyle.Manuscript });
            Assert.Equal(LockStyle.Wordmark, store.Load().Style);
        }
        finally { try { Directory.Delete(folder, true); } catch (IOException) { } }
    }

    private static System.Security.SecureString Secure(string text)
    {
        var secure = new System.Security.SecureString();
        foreach (var c in text) secure.AppendChar(c);
        secure.MakeReadOnly();
        return secure;
    }

    [Theory]
    [InlineData(0, false, "")]
    [InlineData(57, false, "")]
    [InlineData(57, true, "")]
    [InlineData(100, false, "")]
    public void The_battery_icon_follows_the_charge(int percent, bool charging, string glyph)
        => Assert.Equal(glyph, LockScreenView.BatteryGlyph(percent, charging));

    [Fact]
    public void The_second_border_color_is_a_bright_neighbour_of_the_accent()
    {
        var turned = LockScreenView.Turn(System.Windows.Media.Color.FromRgb(0x33, 0xCC, 0xFF), 70);
        Assert.NotEqual(System.Windows.Media.Color.FromRgb(0x33, 0xCC, 0xFF), turned);
        Assert.True(turned.R + turned.G + turned.B > 300);
    }

    [Theory]
    [InlineData("USER", "User")]
    [InlineData("rup", "rup")]
    [InlineData("", "there")]
    public void Account_names_read_well_in_the_greeting(string account, string shown)
        => Assert.Equal(shown, AccountIdentity.Readable(account));
    [Fact]
    public void The_page_builds_and_saves_what_is_changed()
    {
        Exception? failure = null;
        var folder = Path.Combine(Path.GetTempPath(), "belie-lock-page-" + Guid.NewGuid().ToString("N"));
        var thread = new Thread(() =>
        {
            try
            {
                var store = new LockScreenStore(folder);
                using (var own = Secure("letmein")) store.Save(new LockScreenSettings { HasPassword = true, OwnPassword = OwnPasswords.Make(own), Previous = new ScreenSaverBackup { TimeOut = "600" } });
                var page = new LockScreenPage(store, service: null);
                var window = new Window { Content = page, Width = 900, Height = 700, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                var blur = Descendants(page).OfType<Slider>().First(slider => System.Windows.Automation.AutomationProperties.GetAutomationId(slider) == "LockScreenBlur");
                blur.Value = 20;
                var cards = Descendants(page).OfType<Border>().Where(border => System.Windows.Automation.AutomationProperties.GetAutomationId(border).StartsWith("LockScreenStyle")).ToList();
                // Every style but the retired manuscript has a card.
                Assert.Equal(Enum.GetValues<LockStyle>().Length - 1, cards.Count);
                Assert.Equal("Selected", System.Windows.Automation.AutomationProperties.GetItemStatus(cards[0]));
                var glass = cards.Single(card => System.Windows.Automation.AutomationProperties.GetAutomationId(card) == "LockScreenStyleGlass");
                glass.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseUpEvent });
                Assert.Equal("Selected", System.Windows.Automation.AutomationProperties.GetItemStatus(glass));
                Pump(1500);
                if (Environment.GetEnvironmentVariable("BELIE_LOCK_SHOT") is { Length: > 0 } shots)
                {
                    var shot = new RenderTargetBitmap((int)page.ActualWidth, (int)page.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    shot.Render(page);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(shot));
                    using var file = File.Create(Path.Combine(shots, "lock-page.png"));
                    encoder.Save(file);
                }
                // A recovery code used on the lock screen meanwhile removed the password: the page's older copy must not bring it back.
                var recovered = store.Load(); recovered.OwnPassword = null; store.Save(recovered);
                Assert.True(page.SaveNow());
                Assert.Equal(LockStyle.Glass, store.Load().Style);
                var saved = store.Load();
                Assert.Equal(.2, saved.Blur, 3);
                // What the page does not show is kept.
                Assert.True(saved.HasPassword);
                Assert.Equal("600", saved.Previous!.TimeOut);
                Assert.Null(saved.OwnPassword);
                window.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        try { Directory.Delete(folder, true); } catch (IOException) { }
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
