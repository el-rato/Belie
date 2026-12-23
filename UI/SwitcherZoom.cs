using System.Windows;
using System.Windows.Media;
using Point = System.Windows.Point;

namespace WallpaperProfiles.UI;

/// <summary>Where the chosen wallpaper sits in the switcher when it is picked: a card's box, or a wedge of the fan.</summary>
internal readonly record struct ZoomStart(Rect Box, double Radius, Point Pivot = default, double Upper = 0, double Lower = 0, bool Wedge = false);

/// <summary>
/// The picked wallpaper growing from its card until it fills the screen, fading as it grows so that the transition
/// already playing underneath takes over.
/// </summary>
internal sealed class SwitcherZoom : FrameworkElement
{
    /// <summary>How long it takes, in milliseconds.</summary>
    internal const double Length = 460;

    private readonly ImageSource _picture;
    private ZoomStart _from;
    private double _progress;

    public SwitcherZoom(ImageSource picture, ZoomStart from)
    {
        _picture = picture; _from = from;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    internal ZoomStart From { get => _from; set { _from = value; InvalidateVisual(); } }

    /// <summary>From 0, where the card was, to 1, gone.</summary>
    internal double Progress
    {
        get => _progress;
        set { _progress = Math.Clamp(value, 0, 1); InvalidateVisual(); }
    }

    /// <summary>
    /// Covers the whole screen, so nothing under it needs drawing. A fan's wedge does once it is open far enough that only
    /// a sliver by the dial is left, and from then on it is drawn whole.
    /// </summary>
    internal bool Covers => !_from.Wedge ? Grown(_progress) >= 1 : Half(Grown(_progress)) >= 120;

    private double Half(double grown) => (_from.Upper - _from.Lower) / 2 + (181 - (_from.Upper - _from.Lower) / 2) * grown;

    /// <summary>How far it has grown: quick at first and settling at the end.</summary>
    internal static double Grown(double progress) => 1 - Math.Pow(1 - Math.Clamp(progress, 0, 1), 3);

    /// <summary>How much of it shows: all of it until halfway, then less, until nothing.</summary>
    internal static double Shown(double progress)
    {
        var t = Math.Clamp((progress - .5) / .5, 0, 1);
        return 1 - t * t * (3 - 2 * t);
    }

    protected override void OnRender(DrawingContext context)
    {
        if (ActualWidth < 2 || ActualHeight < 2 || _picture.Width < 1 || _picture.Height < 1) return;
        var whole = new Rect(0, 0, ActualWidth, ActualHeight);
        double grown = Grown(_progress), shown = Shown(_progress);
        if (shown <= 0) return;
        context.PushOpacity(shown);
        if (_from.Wedge)
        {
            // The chosen wedge swings open around the dial until it covers everything.
            var middle = (_from.Upper + _from.Lower) / 2;
            var half = Half(grown);
            if (Covers) Fill(context, whole);
            else context.DrawGeometry(Painting(whole), null, Wedge(_from.Pivot, middle + half, middle - half, whole.Width + whole.Height));
        }
        else
        {
            var box = new Rect(
                Lerp(_from.Box.X, 0, grown), Lerp(_from.Box.Y, 0, grown),
                Math.Max(1, Lerp(_from.Box.Width, whole.Width, grown)), Math.Max(1, Lerp(_from.Box.Height, whole.Height, grown)));
            var radius = Lerp(_from.Radius, 0, grown);
            // Filling the shape with the picture is drawn straight by the graphics card, where cutting it out needs a mask.
            context.DrawRoundedRectangle(Painting(box), null, box, radius, radius);
        }
        context.Pop();
    }

    /// <summary>The picture as paint that covers the box, cutting off what does not fit.</summary>
    private ImageBrush Painting(Rect box)
    {
        var scale = Math.Max(box.Width / _picture.Width, box.Height / _picture.Height);
        double width = _picture.Width * scale, height = _picture.Height * scale;
        var paint = new ImageBrush(_picture)
        {
            ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill,
            Viewport = new Rect(box.X + (box.Width - width) / 2, box.Y + (box.Height - height) / 2, width, height)
        };
        paint.Freeze();
        return paint;
    }

    /// <summary>Covers the box with the picture, cutting off what does not fit, as a wallpaper filling the screen.</summary>
    private void Fill(DrawingContext context, Rect box)
    {
        var scale = Math.Max(box.Width / _picture.Width, box.Height / _picture.Height);
        double width = _picture.Width * scale, height = _picture.Height * scale;
        context.DrawImage(_picture, new Rect(box.X + (box.Width - width) / 2, box.Y + (box.Height - height) / 2, width, height));
    }

    private static Geometry Wedge(Point pivot, double upper, double lower, double reach)
    {
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(pivot, true, true);
            var parts = Math.Max(1, (int)Math.Ceiling((upper - lower) / 20));
            for (var i = 0; i <= parts; i++)
            {
                var radians = (upper - (upper - lower) * i / parts) * Math.PI / 180;
                draw.LineTo(pivot + new Vector(-Math.Cos(radians), -Math.Sin(radians)) * reach, false, false);
            }
        }
        shape.Freeze();
        return shape;
    }

    private static double Lerp(double from, double to, double t) => from + (to - from) * t;
}
