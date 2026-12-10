using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.UI;
using Xunit;

namespace WallpaperProfiles.Tests;

public class AboutWindowTests
{
    [Fact]
    public void About_shows_the_version_and_where_to_go_next()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var theme = (ResourceDictionary)System.Windows.Application.LoadComponent(new Uri("/Belie;component/UI/Theme.xaml", UriKind.Relative));
                var notes = 0;
                var about = new AboutWindow(null, () => notes++) { Left = -20000, Top = -20000, ShowActivated = false };
                about.Resources.MergedDictionaries.Add(theme);
                about.Show();
                Pump();
                var texts = Descendants(about).OfType<TextBlock>().Select(text => text.Text).ToList();
                Assert.Contains(texts, text => text.Contains(AppUpdater.CurrentVersion.ToString(3)));
                var buttons = Descendants(about).OfType<Button>().ToList();
                Assert.Contains(buttons, button => Equals(button.Content, "GitHub ↗"));
                buttons.Single(button => Equals(button.Content, "What's new")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(1, notes);

                var shot = Environment.GetEnvironmentVariable("BELIE_ABOUT_SHOT");
                if (!string.IsNullOrEmpty(shot) && about.Content is FrameworkElement root)
                {
                    var picture = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    picture.Render(root);
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(picture));
                    using var file = File.Create(shot); encoder.Save(file);
                }
                about.Close();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void Pump()
    {
        for (var i = 0; i < 10; i++)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(20);
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Descendants(child)) yield return deeper;
        }
    }
}
