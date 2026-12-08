using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using Brush = System.Windows.Media.Brush;

namespace WallpaperProfiles.UI;

/// <summary>A bin that appears when a wallpaper card is dragged out of the profile's row, and removes what is dropped on it.</summary>
internal partial class MainWindow
{
    private string? _binPath;

    /// <summary>Answers the "remove this wallpaper?" question instead of asking; tests use it.</summary>
    internal Func<string, bool>? ConfirmRemoveWallpaperAction { get; set; }

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>A picture added on its own can go; one that comes from the source folder would have to be deleted from it.</summary>
    internal bool CanRemoveWallpaper(string path) =>
        _additionalWallpapers.Any(asset => SamePath(asset.FilePath, path)) || SamePath(FolderBox.Text.Trim(), path) && !Directory.Exists(path);

    private void ShowWallpaperBin(string? path)
    {
        _binPath = path;
        if (path == null) { SetBinHot(false); Fade(WallpaperBin, false); return; }
        var removable = CanRemoveWallpaper(path);
        WallpaperBinText.Text = removable ? "Drop here to remove it from this profile" : "It comes from the source folder, so it stays";
        WallpaperBinIcon.Text = removable ? "\uE74D" : "\uE72E";
        SetBinHot(false);
        Fade(WallpaperBin, true);
    }

    /// <summary>Removes a wallpaper from the profile being edited. It is saved with the rest of the profile.</summary>
    internal void RemoveWallpaperFromProfile(string path)
    {
        if (!CanRemoveWallpaper(path)) return;
        var extra = _additionalWallpapers.FirstOrDefault(asset => SamePath(asset.FilePath, path));
        if (extra != null) _additionalWallpapers.Remove(extra);
        else
        {
            // The first wallpaper is the profile's source, so the next one in the row takes its place.
            var shown = ProfileWallpaperList.Items.Cast<string>().ToList();
            var next = shown.Where(item => !SamePath(item, path)).Select(item => _additionalWallpapers.FirstOrDefault(asset => SamePath(asset.FilePath, item)))
                .FirstOrDefault(asset => asset != null) ?? _additionalWallpapers.FirstOrDefault();
            if (next != null) { _additionalWallpapers.Remove(next); FolderBox.Text = next.FilePath; }
            else FolderBox.Clear();
        }
        _wallpaperOrder.RemoveAll(item => SamePath(item, path));
        UpdateDraftState();
    }

    private bool BinAccepts(DragEventArgs e) =>
        _binPath != null && ProfileWallpaperList.DraggedPath(e.Data) is { } path && SamePath(path, _binPath) && CanRemoveWallpaper(path);

    private void WallpaperBin_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var accepts = BinAccepts(e);
        e.Effects = accepts ? DragDropEffects.Move : DragDropEffects.None;
        SetBinHot(accepts);
    }

    private void WallpaperBin_DragLeave(object sender, DragEventArgs e) => SetBinHot(false);

    private void WallpaperBin_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var accepts = BinAccepts(e);
        e.Effects = accepts ? DragDropEffects.Move : DragDropEffects.None;
        var path = _binPath;
        ShowWallpaperBin(null);
        // Ask once the drag has finished, so the question is not shown in the middle of it.
        if (accepts) Dispatcher.BeginInvoke(() => { if (ConfirmRemoveWallpaper(path!)) RemoveWallpaperFromProfile(path!); });
    }

    private bool ConfirmRemoveWallpaper(string path) =>
        ConfirmRemoveWallpaperAction?.Invoke(path) ?? DraftGuard.ConfirmRemoval(this, "Remove this wallpaper?",
            $"“{Path.GetFileName(path)}” will be taken out of this profile. The picture itself stays where it is, and nothing changes until you save.",
            "Remove");

    private void SetBinHot(bool hot)
    {
        var danger = (Brush)FindResource("DangerBrush");
        WallpaperBin.BorderBrush = hot ? danger : (Brush)FindResource("BorderBrush");
        if (hot) WallpaperBinIcon.Foreground = danger; else WallpaperBinIcon.ClearValue(System.Windows.Controls.TextBlock.ForegroundProperty);
        Scale(WallpaperBinScale, hot ? 1.08 : 1);
    }

    private static void Scale(ScaleTransform scale, double to)
    {
        if (!SystemParameters.ClientAreaAnimation) { scale.BeginAnimation(ScaleTransform.ScaleXProperty, null); scale.BeginAnimation(ScaleTransform.ScaleYProperty, null); scale.ScaleX = scale.ScaleY = to; return; }
        var grow = new DoubleAnimation(to, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    private void Fade(FrameworkElement element, bool show)
    {
        if (show) element.Visibility = Visibility.Visible;
        if (!SystemParameters.ClientAreaAnimation)
        {
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = show ? 1 : 0;
            if (!show) element.Visibility = Visibility.Collapsed;
            return;
        }
        var fade = new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 140 : 110));
        if (!show) fade.Completed += (_, _) => { if (_binPath == null) element.Visibility = Visibility.Collapsed; };
        element.BeginAnimation(OpacityProperty, fade);
        if (show) { WallpaperBinScale.ScaleX = WallpaperBinScale.ScaleY = .9; Scale(WallpaperBinScale, 1); }
    }
}
