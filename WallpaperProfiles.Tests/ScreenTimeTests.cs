using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallpaperProfiles.Engine;
using WallpaperProfiles.UI;
using Xunit;

namespace WallpaperProfiles.Tests;

public sealed class ScreenTimeTests
{
    /// <summary>A made-up half year: busier evenings, quiet weekends, a browser, an editor and a game.</summary>
    internal static ScreenTimeLog Sample(DateTime today)
    {
        var log = new ScreenTimeLog();
        var random = new Random(4);
        for (var back = 0; back < 190; back++)
        {
            var date = today.AddDays(-back);
            if (random.NextDouble() < .1) continue; // Days away.
            var day = log.Day(date);
            var weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            for (var hour = 8; hour < 24; hour++)
            {
                var busy = hour is >= 9 and <= 12 or >= 19 and <= 22 ? .8 : .35;
                if (weekend) busy *= .5;
                if (back == 0 && hour > 15) break; // Today is not over.
                day.Hours[hour] = (int)(3600 * busy * random.NextDouble());
            }
            var total = day.Total;
            day.Apps["firefox"] = total / 2; day.Apps["Code"] = total / 4; day.Apps["steam"] = total / 8; day.Apps["Discord"] = total - total / 2 - total / 4 - total / 8;
        }
        log.Names["firefox"] = "Firefox"; log.Names["Code"] = "Visual Studio Code";
        return log;
    }

    [Fact]
    public void TheLogAddsUpAveragesAndForgetsTheOldestDays()
    {
        var today = new DateTime(2026, 12, 15);
        var log = new ScreenTimeLog();
        log.Day(today).Hours[10] = 1800;
        log.Day(today.AddDays(-1)).Hours[9] = 3600;
        log.Day(today.AddDays(-3)).Hours[20] = 7200;
        log.Day(today.AddDays(-30)).Hours[20] = 99999; // Not in the last week.
        log.Day(today.AddDays(-ScreenTimeLog.KeptDays - 1)).Hours[1] = 5;
        Assert.Equal(1800, log.TotalOn(today));
        Assert.Equal(5400, log.Average(today)); // Days without use do not lower it.
        log.Normalize(today);
        Assert.Null(log.On(today.AddDays(-ScreenTimeLog.KeptDays - 1)));
        Assert.NotNull(log.On(today.AddDays(-30)));
        Assert.Equal(("12m", "1h", "3h 12m"), (ScreenTimeLog.Duration(720), ScreenTimeLog.Duration(3600), ScreenTimeLog.Duration(3 * 3600 + 12 * 60)));
        Assert.Equal("chrome", log.NameOf("chrome"));
    }

    [Fact]
    public void ItIsKeptOnDiskAndCanBeForgotten()
    {
        var file = Path.Combine(Path.GetTempPath(), "belie-screentime-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var log = Sample(DateTime.Today);
            log.Save(file);
            var read = ScreenTimeLog.Load(file);
            Assert.Equal(log.TotalOn(DateTime.Today), read.TotalOn(DateTime.Today));
            Assert.Equal("Firefox", read.NameOf("FIREFOX"));
            // Turned off, the tracker counts nothing, and forgetting empties the file.
            using (var tracker = new ScreenTimeTracker(() => (false, 0), file: file))
            {
                Thread.Sleep(1500);
                ScreenTimeTracker.ForgetAll(file);
            }
            Assert.Empty(ScreenTimeLog.Load(file).Days);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void TheToneWarnsNearTheLimit()
    {
        var accent = Colors.Teal;
        Assert.Equal(accent, BarGauge.Tone(.5, true, accent));
        Assert.NotEqual(accent, BarGauge.Tone(.9, true, accent));
        Assert.NotEqual(BarGauge.Tone(.9, true, accent), BarGauge.Tone(1.2, true, accent));
        Assert.Equal(accent, BarGauge.Tone(3, false, accent)); // Without a limit nothing is wrong.
    }

    [Fact]
    public void ThePanelShowsTodayTheWeekTheAppsAndBothHeatmaps()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var now = new DateTime(2026, 12, 15, 16, 0, 0);
                var log = Sample(now.Date);
                var panel = new WellbeingPanel(log, new SolidColorBrush(Color.FromRgb(230, 232, 238)), new SolidColorBrush(Color.FromRgb(214, 150, 92)), 300, now)
                    { Width = WellbeingPanel.PanelWidth - 32, Height = WellbeingPanel.PanelHeight - 32 };
                var frame = new Border { Child = panel, Background = new SolidColorBrush(Color.FromRgb(24, 26, 32)), Padding = new Thickness(16),
                    Width = WellbeingPanel.PanelWidth, Height = WellbeingPanel.PanelHeight };
                frame.SetValue(TextElement.ForegroundProperty, new SolidColorBrush(Color.FromRgb(230, 232, 238)));
                frame.Measure(new Size(frame.Width, frame.Height)); frame.Arrange(new Rect(0, 0, frame.Width, frame.Height)); frame.UpdateLayout();

                var texts = Descendants(frame).OfType<TextBlock>().ToList();
                Assert.Equal(ScreenTimeLog.Duration(log.TotalOn(now.Date)), texts.Single(text => AutomationProperties.GetAutomationId(text) == "WellbeingToday").Text);
                Assert.Contains(texts, text => text.Text == "Firefox");
                var hours = Descendants(frame).OfType<Canvas>().Single(canvas => AutomationProperties.GetAutomationId(canvas) == "WellbeingHours");
                Assert.Equal(7 * 24, hours.Children.OfType<HeatGrid>().Single().Squares.Count);
                var calendar = Descendants(frame).OfType<Canvas>().Single(canvas => AutomationProperties.GetAutomationId(canvas) == "WellbeingCalendar");
                // Every day up to today, Monday to today in the last column.
                Assert.Equal(25 * 7 + ((int)now.DayOfWeek + 6) % 7 + 1, calendar.Children.OfType<HeatGrid>().Single().Squares.Count);
                // Most days of the made-up half year were used, and show in color.
                var lit = calendar.Children.OfType<HeatGrid>().Single().Squares.Count(square => square.Fill is SolidColorBrush { Color.A: > 50 });
                Assert.True(lit > 120, lit.ToString());
                // Nothing spills out of the panel's width.
                Assert.True(calendar.Width <= panel.Width && hours.Width <= panel.Width, $"{calendar.Width} {hours.Width} {panel.Width}");

                var export = Environment.GetEnvironmentVariable("BELIE_TOPBAR_EXPORT");
                if (!string.IsNullOrEmpty(export))
                {
                    var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(frame);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var output = File.Create(Path.Combine(export, "wellbeing.png"));
                    encoder.Save(output);
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void TheBluetoothPanelShowsTheConnectedDeviceInTheCoreAndThePairedOnesAround()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var text = new SolidColorBrush(Color.FromRgb(230, 232, 238));
                var accent = new SolidColorBrush(Color.FromRgb(214, 150, 92));
                var toggled = 0;
                var devices = new[]
                {
                    new PairedDevice("WH-1000XM4", DeviceKind.Headphones, true), new PairedDevice("MX Master 3S", DeviceKind.Mouse, true),
                    new PairedDevice("Pixel 8", DeviceKind.Phone, false), new PairedDevice("Xbox Wireless Controller", DeviceKind.Controller, false),
                    new PairedDevice("JBL Flip 6", DeviceKind.Speaker, false), new PairedDevice("Keychron K2", DeviceKind.Keyboard, false)
                };
                var panel = new BluetoothPanel(new ConnectionSnapshot("Home", 4, true, true, 2, false, "WH-1000XM4", DeviceKind.Headphones), text, accent,
                    new SolidColorBrush(Color.FromRgb(20, 20, 24)), false, () => toggled++, () => { }, () => Task.FromResult<IReadOnlyList<PairedDevice>>(devices));
                panel.SetDevices(devices);
                var frame = new Border { Child = panel, Background = new SolidColorBrush(Color.FromRgb(24, 26, 32)) };
                frame.SetValue(TextElement.ForegroundProperty, text);
                frame.Measure(new Size(BluetoothPanel.PanelWidth, BluetoothPanel.PanelHeight)); frame.Arrange(new Rect(0, 0, BluetoothPanel.PanelWidth, BluetoothPanel.PanelHeight)); frame.UpdateLayout();
                Assert.Equal(6, panel.Shown.Count);
                var texts = Descendants(frame).OfType<TextBlock>().Select(block => block.Text).ToList();
                Assert.Contains("Connected", texts);
                Assert.Contains("Pixel 8", texts);
                Assert.Equal(2, texts.Count(word => word == "WH-1000XM4"));
                // Every card lies inside the panel.
                foreach (var card in Descendants(frame).OfType<Border>().Where(border => AutomationProperties.GetName(border).Length > 0))
                {
                    var box = card.TransformToAncestor(frame).TransformBounds(new Rect(card.RenderSize));
                    Assert.True(box.Left >= 0 && box.Top >= 0 && box.Right <= BluetoothPanel.PanelWidth && box.Bottom <= BluetoothPanel.PanelHeight, $"{AutomationProperties.GetName(card)} {box}");
                }
                var export = Environment.GetEnvironmentVariable("BELIE_TOPBAR_EXPORT");
                if (!string.IsNullOrEmpty(export))
                {
                    var bitmap = new RenderTargetBitmap((int)BluetoothPanel.PanelWidth, (int)BluetoothPanel.PanelHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(frame);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var output = File.Create(Path.Combine(export, "bluetooth.png"));
                    encoder.Save(output);
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void TheBluetoothPanelConnectsHeadphonesItselfAndSendsTheRestToSettings()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var text = new SolidColorBrush(Color.FromRgb(230, 232, 238));
                var asked = new List<(string Device, bool Connect)>();
                var settings = 0;
                var devices = new List<PairedDevice>
                {
                    new("WH-1000XM4", DeviceKind.Headphones, false, Audio: true), new("JBL Flip 6", DeviceKind.Speaker, true, Audio: true),
                    new("MX Master 3S", DeviceKind.Mouse, false)
                };
                var panel = new BluetoothPanel(new ConnectionSnapshot("Home", 4, true, true, 1, false, "JBL Flip 6", DeviceKind.Speaker), text,
                    new SolidColorBrush(Color.FromRgb(214, 150, 92)), new SolidColorBrush(Color.FromRgb(20, 20, 24)), false, () => { }, () => settings++,
                    () => Task.FromResult<IReadOnlyList<PairedDevice>>(devices),
                    (device, connect) => { asked.Add((device, connect)); return Task.FromResult<string?>(null); });
                panel.SetDevices(devices);
                panel.Cards.Single(card => card.Name == "WH-1000XM4").Click!();
                Assert.Equal(("WH-1000XM4", true), Assert.Single(asked));
                panel.SetDevices(devices);
                panel.Cards.Single(card => card.Name == "JBL Flip 6").Click!();
                Assert.Equal(("JBL Flip 6", false), asked[1]);
                Assert.Equal(0, settings);
                // Windows lets no app connect a mouse; that card still opens the Bluetooth settings.
                panel.Cards.Single(card => card.Name == "MX Master 3S").Click!();
                Assert.Equal(1, settings);
                Assert.Equal(2, asked.Count);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Theory]
    [InlineData("WH-1000XM4", "WH-1000XM4", true)]
    [InlineData("WH-1000XM4 Hands-Free AG Audio", "WH-1000XM4", true)]
    [InlineData("WH-1000XM5", "WH-1000XM4", false)]
    public void ABluetoothSoundEndpointBelongsToItsPairedDevice(string endpoint, string device, bool matches) =>
        Assert.Equal(matches, BluetoothAudio.Matches(endpoint, device));

    [Fact]
    public void TheBluetoothRequestAndTheVisualizerCanBothHoldTheSoundDevices()
    {
        using (var visualizer = new NAudio.CoreAudioApi.MMDeviceEnumerator())
        {
            var request = BluetoothAudio.OpenEnumerator();
            System.Runtime.InteropServices.Marshal.ReleaseComObject(request);
            GC.KeepAlive(visualizer);
        }
        var first = BluetoothAudio.OpenEnumerator();
        using (new NAudio.CoreAudioApi.MMDeviceEnumerator()) { }
        System.Runtime.InteropServices.Marshal.ReleaseComObject(first);
    }

    [Fact]
    public void OnlyBluetoothFiltersAreAskedToConnect()
    {
        Assert.True(BluetoothAudio.IsBluetooth(@"{2}.\\?\bthhfenum#{0000111e-0000-1000-8000-00805f9b34fb}_vid&0002054c#8&1#{6994ad04-93ef-11d0-a3cc-00a0c9223196}\ehfaudio"));
        Assert.True(BluetoothAudio.IsBluetooth(@"{2}.\\?\BTHENUM#{0000110b-0000-1000-8000-00805f9b34fb}_VID&0002054c#8&2#{6994ad04-93ef-11d0-a3cc-00a0c9223196}\wave"));
        Assert.False(BluetoothAudio.IsBluetooth(@"{2}.\\?\hdaudio#func_01&ven_10ec&dev_0257#4&1#{6994ad04-93ef-11d0-a3cc-00a0c9223196}\rearlineoutwave"));
    }

    [Fact]
    public void TheWifiPanelShowsTheNetworkInUseAndTheOnesInReach()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var text = new SolidColorBrush(Color.FromRgb(230, 232, 238));
                var accent = new SolidColorBrush(Color.FromRgb(214, 150, 92));
                var joined = new List<(string, string?)>();
                var state = new WifiState(true, "Home", 4, new[]
                {
                    new WifiNetwork("Studio 5G", 3, true, true), new WifiNetwork("Cafe Guest", 2, false, false),
                    new WifiNetwork("Neighbour", 1, true, false), new WifiNetwork("Printer-Direct", 2, true, false)
                }, false, false);
                var actions = new WifiActions(_ => Task.FromResult(state), (name, password) => { joined.Add((name, password)); return Task.FromResult<string?>(null); },
                    () => Task.CompletedTask, () => Task.CompletedTask, () => { }, () => { }, _ => Task.FromResult<string?>("secret"), () => { });
                var panel = new WifiPanel(text, accent, new SolidColorBrush(Color.FromRgb(20, 20, 24)), false, actions, state);
                var frame = new Border { Child = panel, Background = new SolidColorBrush(Color.FromRgb(24, 26, 32)) };
                frame.SetValue(TextElement.ForegroundProperty, text);
                frame.Measure(new Size(OrbitPanel.PanelWidth, OrbitPanel.PanelHeight)); frame.Arrange(new Rect(0, 0, OrbitPanel.PanelWidth, OrbitPanel.PanelHeight)); frame.UpdateLayout();
                Assert.Equal(new[] { "Studio 5G", "Cafe Guest", "Neighbour", "Printer-Direct" }, panel.Cards.Select(card => card.Name));
                Assert.Equal(new[] { "Saved", "Open", "Secured", "Secured" }, panel.Cards.Select(card => card.Status));
                var texts = Descendants(frame).OfType<TextBlock>().Select(block => block.Text).ToList();
                Assert.Contains("Home", texts); Assert.Contains("Connected", texts);
                // A saved network joins without asking; one that is not asks for its password first.
                panel.Cards[0].Click!(); panel.Cards[2].Click!();
                Assert.Equal(new (string, string?)[] { ("Studio 5G", null), ("Neighbour", "secret") }, joined);
                // Windows hides the names until desktop apps may use location, and the panel says how to change that.
                panel.Show(state with { Networks = Array.Empty<WifiNetwork>(), Hidden = true });
                frame.UpdateLayout();
                Assert.Contains(Descendants(frame).OfType<TextBlock>(), block => block.Text.Contains("location"));
                panel.Show(state);
                frame.UpdateLayout();
                var export = Environment.GetEnvironmentVariable("BELIE_TOPBAR_EXPORT");
                if (!string.IsNullOrEmpty(export))
                {
                    var bitmap = new RenderTargetBitmap((int)OrbitPanel.PanelWidth, (int)OrbitPanel.PanelHeight, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(frame);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var output = File.Create(Path.Combine(export, "wifi.png"));
                    encoder.Save(output);
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void TheVolumeAndSystemPanelsShowTheDevicesAppsSwitchesAndPower()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var text = new SolidColorBrush(Color.FromRgb(230, 232, 238));
                var accent = new SolidColorBrush(Color.FromRgb(214, 150, 92));
                var ink = new SolidColorBrush(Color.FromRgb(20, 20, 24));
                var state = new AudioState(
                    new[] { new AudioPart("speakers", "Speakers", "Realtek Audio", .62f, false, true), new AudioPart("headphones", "Headphones", "WH-1000XM4", .4f, false, false) },
                    new[] { new AudioPart("mic", "Microphone Array", "Intel Smart Sound", .8f, false, true) },
                    new[] { new AudioPart("a", "Firefox", "", .9f, false, false), new AudioPart("b", "Spotify", "", .55f, true, false), new AudioPart("c", "System sounds", "Windows", 1, false, false) });
                var volume = new VolumePanel(() => state, text, accent, ink, _ => { }) { Width = VolumePanel.PanelWidth - 32, Height = VolumePanel.PanelHeight - 32 };
                var on = new Dictionary<string, bool> { ["Wi-Fi"] = true, ["Bluetooth"] = false, ["Microphone"] = true, ["Sound"] = true, ["Keep awake"] = false, ["Focus"] = true };
                var system = new SystemPanel("Up 3h 12m  ·  Battery 58%", () => state, 70,
                    on.Keys.Select(name => new QuickToggle(name, "\uE701", () => on[name], () => { on[name] = !on[name]; return Task.CompletedTask; })).ToList(),
                    text, accent, ink, _ => { }, _ => { }) { Width = SystemPanel.PanelWidth - 32, Height = SystemPanel.PanelHeight - 32 };
                var export = Environment.GetEnvironmentVariable("BELIE_TOPBAR_EXPORT");
                foreach (var (panel, name, width, height) in new (FrameworkElement, string, double, double)[]
                    { (volume, "volume", VolumePanel.PanelWidth, VolumePanel.PanelHeight), (system, "system", SystemPanel.PanelWidth, SystemPanel.PanelHeight) })
                {
                    var frame = new Border { Child = panel, Background = new SolidColorBrush(Color.FromRgb(24, 26, 32)), Padding = new Thickness(16), Width = width, Height = height };
                    frame.SetValue(TextElement.ForegroundProperty, text);
                    frame.Measure(new Size(width, height)); frame.Arrange(new Rect(0, 0, width, height)); frame.UpdateLayout();
                    if (name == "volume")
                    {
                        var words = Descendants(frame).OfType<TextBlock>().Select(block => block.Text).ToList();
                        Assert.Contains("Speakers", words); Assert.Contains("62%", words); Assert.Contains("Playing through this", words); Assert.Contains("Headphones", words);
                        volume.Tab = "Apps"; frame.UpdateLayout();
                        words = Descendants(frame).OfType<TextBlock>().Select(block => block.Text).ToList();
                        Assert.Contains("Spotify", words); Assert.Contains("Muted", words);
                    }
                    else
                    {
                        var words = Descendants(frame).OfType<TextBlock>().Select(block => block.Text).ToList();
                        foreach (var toggle in on.Keys) Assert.Contains(toggle, words);
                        Assert.Contains("Shut down", words); Assert.Contains("70%", words);
                        // Every switch fits inside the panel.
                        foreach (var tile in Descendants(frame).OfType<Border>().Where(border => on.ContainsKey(AutomationProperties.GetName(border))))
                        {
                            var box = tile.TransformToAncestor(frame).TransformBounds(new Rect(tile.RenderSize));
                            Assert.True(box.Right <= width && box.Bottom <= height, $"{AutomationProperties.GetName(tile)} {box}");
                        }
                    }
                    if (!string.IsNullOrEmpty(export))
                    {
                        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(frame);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using var output = File.Create(Path.Combine(export, name + ".png"));
                        encoder.Save(output);
                    }
                    if (name == "volume") volume.Tab = "Outputs";
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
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
