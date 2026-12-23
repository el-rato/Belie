using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace WallpaperProfiles.UI;

/// <summary>
/// The wallpapers as wedges of the whole screen, all pointing at a dial on its right edge. The chosen one is a wide
/// wedge and the others narrow ones above and below it; moving turns the fan. After skwd-wall's switcher.
/// </summary>
internal sealed class SwitcherFan : FrameworkElement
{
    /// <summary>One wallpaper's wedge, between two angles in degrees: 0 points left, and more points higher.</summary>
    internal readonly record struct Wedge(int Index, string Path, double Upper, double Lower, bool Chosen);

    // The chosen wedge's middle points a little above the horizon, as in skwd-wall.
    private const double Tilt = 10, Narrow = 7, Shrink = .94, Wide = 40, Spread = .3;
    private static readonly Pen Seam = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 1.2));
    private static readonly Pen Bright = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)), 2));
    private static readonly System.Windows.Media.Brush Face = Frozen(new SolidColorBrush(Color.FromArgb(235, 14, 17, 21)));
    private static readonly System.Windows.Media.Brush Empty = Frozen(new SolidColorBrush(Color.FromRgb(24, 26, 30)));
    private readonly Stopwatch _opening = new();
    private IReadOnlyList<Wedge> _wedges = Array.Empty<Wedge>();
    private int _count, _selected;

    public Func<string, ImageSource?> Picture { get; init; } = _ => null;
    public System.Windows.Media.Brush Accent { get; set; } = Brushes.White;
    public double DialRadius => Math.Clamp(ActualHeight * .042, 26, 60);
    public Point Pivot => new(ActualWidth - DialRadius - ActualHeight * .012, ActualHeight * .49);
    internal IReadOnlyList<Wedge> Wedges => _wedges;
    /// <summary>0 to 1 while the fan opens out of a line.</summary>
    public double Open { get; private set; } = 1;

    public SwitcherFan() { IsHitTestVisible = true; }

    /// <summary>How far the edge between two wallpapers is turned, so many steps from the middle of the chosen one.</summary>
    internal static double Turn(double steps)
    {
        double away = Math.Abs(steps);
        var narrow = Narrow * (1 - Math.Pow(Shrink, away)) / -Math.Log(Shrink);
        var wide = Wide * Spread * Math.Sqrt(Math.PI / 2) * Erf(away / (Spread * Math.Sqrt(2)));
        return Math.Sign(steps) * (narrow + wide);
    }

    /// <summary>The wedges for wallpapers at these distances from the chosen one, which may be between two.</summary>
    internal static (double Upper, double Lower) Angles(double steps) => (Tilt - Turn(steps - .5), Tilt - Turn(steps + .5));

    /// <summary>How many wallpapers it takes to fill the screen on each side.</summary>
    internal const int Reach = 24;

    public void StartOpening(bool animate) { Open = animate ? 0 : 1; _opening.Restart(); }

    /// <summary>Moves the opening on; true while it is still opening.</summary>
    public bool Opening()
    {
        if (Open >= 1) return false;
        var t = Math.Min(1, _opening.Elapsed.TotalMilliseconds / 420);
        Open = 1 - Math.Pow(1 - t, 3);
        return Open < 1;
    }

    public void Show(IReadOnlyList<Wedge> wedges, int count, int selected)
    {
        (_wedges, _count, _selected) = (wedges, count, selected);
        InvalidateVisual();
    }

    private double Opened(double angle) => Tilt + (angle - Tilt) * Open;

    private static Vector Direction(double degrees)
    {
        var radians = degrees * Math.PI / 180;
        return new Vector(-Math.Cos(radians), -Math.Sin(radians));
    }

    /// <summary>The wallpaper whose wedge holds this point, or -1.</summary>
    public int At(Point point)
    {
        var from = point - Pivot;
        if (from.Length <= DialRadius) return -1;
        var angle = Math.Atan2(-from.Y, -from.X) * 180 / Math.PI;
        foreach (var wedge in _wedges)
            if (angle <= Opened(wedge.Upper) && angle >= Opened(wedge.Lower)) return wedge.Index;
        return -1;
    }

    protected override void OnRender(DrawingContext context)
    {
        if (ActualWidth < 2 || ActualHeight < 2) return;
        var pivot = Pivot;
        var reach = ActualWidth + ActualHeight; // Further than any corner, since the dial is on the screen.
        var whole = new Rect(0, 0, ActualWidth, ActualHeight);
        // The chosen wedge last, so that its bright edges lie over the others.
        foreach (var wedge in _wedges.OrderBy(wedge => wedge.Chosen))
        {
            double upper = Opened(wedge.Upper), lower = Opened(wedge.Lower);
            if (upper - lower < .05) continue;
            var shape = new StreamGeometry();
            using (var draw = shape.Open())
            {
                draw.BeginFigure(pivot, true, true);
                // Wide wedges get points in between, so that their far side stays off the screen.
                var parts = Math.Max(1, (int)Math.Ceiling((upper - lower) / 20));
                for (var i = 0; i <= parts; i++) draw.LineTo(pivot + Direction(upper - (upper - lower) * i / parts) * reach, false, false);
            }
            shape.Freeze();
            // The wedge is filled with its picture, which the graphics card draws straight; cutting the picture out
            // of the screen needs a mask the size of the screen for each wedge, and that held the fan well under the
            // screen's rate.
            context.DrawGeometry(Picture(wedge.Path) is { } image ? Covering(image, whole) : Empty, null, shape);
            var pen = wedge.Chosen ? Bright : Seam;
            context.DrawLine(pen, pivot, pivot + Direction(upper) * reach);
            context.DrawLine(pen, pivot, pivot + Direction(lower) * reach);
        }
        Dial(context, pivot);
    }

    /// <summary>The picture as paint that covers the screen, as the wallpaper would.</summary>
    private static ImageBrush Covering(ImageSource image, Rect whole)
    {
        var scale = Math.Max(whole.Width / image.Width, whole.Height / image.Height);
        double width = image.Width * scale, height = image.Height * scale;
        var paint = new ImageBrush(image)
        {
            ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill,
            Viewport = new Rect((whole.Width - width) / 2, (whole.Height - height) / 2, width, height)
        };
        paint.Freeze();
        return paint;
    }

    private void Dial(DrawingContext context, Point pivot)
    {
        var radius = DialRadius * (.4 + .6 * Open);
        context.DrawEllipse(Face, new Pen(Accent, 2), pivot, radius, radius);
        // Ticks around the dial, one bright where the chosen wallpaper is among all of them.
        var ticks = new Pen(Accent, 1) { };
        for (var i = 0; i < 36; i++)
        {
            var direction = Direction(i * 10);
            context.PushOpacity(.35);
            context.DrawLine(ticks, pivot + direction * (radius + 3), pivot + direction * (radius + 7));
            context.Pop();
        }
        if (_count > 0)
        {
            var mark = Direction(90 - 360d * _selected / Math.Max(1, _count));
            context.DrawLine(new Pen(Accent, 3), pivot + mark * (radius + 2), pivot + mark * (radius + 10));
        }
        if (Open < .6 || _count == 0) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var number = new FormattedText((_selected + 1).ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, face, radius * .52, Brushes.White, dpi);
        var small = new FormattedText($"of {_count}", CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight, face, radius * .22, new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)), dpi);
        context.DrawText(number, new Point(pivot.X - number.Width / 2, pivot.Y - number.Height * .72));
        context.DrawText(small, new Point(pivot.X - small.Width / 2, pivot.Y + radius * .22));
    }

    private static double Erf(double x)
    {
        // Abramowitz and Stegun 7.1.26: close enough that the wedges meet without a seam.
        var sign = Math.Sign(x); x = Math.Abs(x);
        var t = 1 / (1 + .3275911 * x);
        var y = 1 - ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - .284496736) * t + .254829592) * t * Math.Exp(-x * x);
        return sign * y;
    }

    private static T Frozen<T>(T freezable) where T : Freezable { freezable.Freeze(); return freezable; }
}
