using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using WallpaperProfiles.UI;
using Xunit;

namespace WallpaperProfiles.Tests;

// TEMPORARY: reports what WPF windows do on GitHub's runner. Remove before merging.
public class RunnerDiagnosticTests
{
    [Fact]
    public void Report_what_windows_do_here()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") return;
        var report = new StringBuilder();
        var thread = new Thread(() =>
        {
            try
            {
                report.AppendLine($"session {System.Diagnostics.Process.GetCurrentProcess().SessionId}, interactive {Environment.UserInteractive}, screen {SystemParameters.PrimaryScreenWidth}x{SystemParameters.PrimaryScreenHeight}, tier {RenderCapability.Tier >> 16}, app {(Application.Current != null)}");
                var view = new LockScreenView(new LockScreenSettings(), new LockScreenState(), live: false, secure: false, asksPassword: true);
                var loads = 0; view.Loaded += (_, _) => loads++;
                var window = new Window { Content = view, Width = 960, Height = 540, Left = -20000, Top = -20000, WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false };
                window.Show();
                report.AppendLine($"after Show: visible {window.IsVisible}, view visible {view.IsVisible}, loaded {view.IsLoaded}, loads {loads}, size {view.ActualWidth}x{view.ActualHeight}, source {PresentationSource.FromVisual(view) != null}, tree {Count(view)}");
                window.UpdateLayout();
                report.AppendLine($"after UpdateLayout: loaded {view.IsLoaded}, loads {loads}, size {view.ActualWidth}x{view.ActualHeight}, window tree {Count(window)}, view tree {Count(view)}");
                Pump(1000);
                report.AppendLine($"after Pump: loaded {view.IsLoaded}, loads {loads}, view tree {Count(view)}");
                try { view.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent)); } catch (Exception ex) { report.AppendLine("raising Loaded threw " + ex); }
                Pump(1000);
                window.UpdateLayout();
                report.AppendLine($"after raising Loaded: loads {loads}, view tree {Count(view)}, texts [{string.Join(" | ", All(view).OfType<System.Windows.Controls.TextBlock>().Select(t => t.Text).Take(8))}]");
                window.Close();

                var folder = Path.Combine(Path.GetTempPath(), "belie-diag-" + Guid.NewGuid().ToString("N"));
                var page = new LockScreenPage(new LockScreenStore(folder), service: null);
                var host = new Window { Content = page, Width = 900, Height = 700, Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false };
                host.Show(); host.UpdateLayout();
                report.AppendLine($"page: tree {Count(page)}, sliders {All(page).OfType<System.Windows.Controls.Slider>().Count()}, size {page.ActualWidth}x{page.ActualHeight}, top [{string.Join(", ", All(page).Take(12).Select(d => d.GetType().Name))}]");
                host.Close();
            }
            catch (Exception ex) { report.AppendLine("threw " + ex); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        thread.Join(TimeSpan.FromSeconds(60));
        Assert.Fail(report.ToString());
    }

    private static int Count(DependencyObject parent) => All(parent).Count();

    private static IEnumerable<DependencyObject> All(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var descendant in All(child)) yield return descendant;
        }
    }

    private static void Pump(int milliseconds)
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
}
