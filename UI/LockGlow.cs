using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Size = System.Windows.Size;
using Color = System.Windows.Media.Color;
using BindingOperations = System.Windows.Data.BindingOperations;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;

namespace WallpaperProfiles.UI;

/// <summary>
/// Glows drawn from a picture made once, instead of by a <see cref="DropShadowEffect"/> on the element itself. An
/// effect is worked out again every time anything inside its element changes, and on the lock screen something always
/// does: the border's colors turn and the cursor blinks. With a handful of glows, a laptop's built-in graphics card
/// cannot do that 144 times a second, and the whole screen stutters. The picture is made again only when the glow
/// itself changes: its color, its size, or the size of what it is around.
/// </summary>
internal static class LockGlow
{
    private static readonly DependencyProperty[] Watched = { DropShadowEffect.OpacityProperty, DropShadowEffect.ColorProperty, DropShadowEffect.BlurRadiusProperty };

    /// <summary>
    /// Has the element drawn again whenever the glow's opacity, color or size changes, animated or not. A glow that is
    /// on no element is not told about its animations through <see cref="Freezable.Changed"/>, but bindings are.
    /// </summary>
    internal static void Follow(FrameworkElement element, DependencyProperty[] mirrors, DropShadowEffect? glow)
    {
        for (var i = 0; i < Watched.Length; i++)
        {
            if (glow == null) BindingOperations.ClearBinding(element, mirrors[i]);
            else BindingOperations.SetBinding(element, mirrors[i], new System.Windows.Data.Binding(Watched[i].Name) { Source = glow, Mode = System.Windows.Data.BindingMode.OneWay });
        }
    }

    /// <summary>Three properties, mirroring the glow's opacity, color and size, that redraw the owner when they change.</summary>
    internal static DependencyProperty[] Mirrors(Type owner) => new[]
    {
        DependencyProperty.Register("GlowOpacity", typeof(double), owner, new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender)),
        DependencyProperty.Register("GlowColor", typeof(Color), owner, new FrameworkPropertyMetadata(Colors.Transparent, FrameworkPropertyMetadataOptions.AffectsRender)),
        DependencyProperty.Register("GlowRadius", typeof(double), owner, new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender))
    };

    /// <summary>
    /// Draws the glow that the given content casts, and only the glow, into a picture with room around it; the picture
    /// is that much bigger on every side, and goes under the content. Where the content is see-through the glow shows
    /// through it, as with the real effect. The glow is at full strength: its opacity is for drawing.
    /// </summary>
    internal static BitmapSource? Bake(Visual what, Size size, DropShadowEffect glow, double dpi, out double room)
    {
        room = Math.Ceiling(glow.BlurRadius + glow.ShadowDepth) + 4;
        if (size.Width < 1 || size.Height < 1) return null;
        var effect = new DropShadowEffect { Color = glow.Color, BlurRadius = glow.BlurRadius, ShadowDepth = glow.ShadowDepth, Direction = glow.Direction, Opacity = 1, RenderingBias = glow.RenderingBias };
        var scale = dpi / 96;
        var (width, height) = ((int)Math.Ceiling((size.Width + 2 * room) * scale), (int)Math.Ceiling((size.Height + 2 * room) * scale));
        var at = room;
        RenderTargetBitmap Draw(Effect? with)
        {
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                var brush = new VisualBrush(what) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(size) };
                context.DrawRectangle(brush, null, new Rect(at, at, size.Width, size.Height));
            }
            var holder = new ContainerVisual { Effect = with };
            holder.Children.Add(drawing);
            var bitmap = new RenderTargetBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32);
            bitmap.Render(holder);
            return bitmap;
        }
        // The content with its glow, less the content alone, leaves the glow: where the content covers it partly, the
        // glow is worked back out from how much shows through.
        var lit = new byte[width * height * 4];
        var bare = new byte[width * height * 4];
        Draw(effect).CopyPixels(lit, width * 4, 0);
        Draw(null).CopyPixels(bare, width * 4, 0);
        for (var i = 0; i < lit.Length; i += 4)
        {
            var cover = bare[i + 3];
            if (cover == 0) continue;
            if (cover >= 250) { lit[i] = lit[i + 1] = lit[i + 2] = lit[i + 3] = 0; continue; }
            var through = 255d / (255 - cover);
            for (var c = 0; c < 4; c++) lit[i + c] = (byte)Math.Clamp((lit[i + c] - bare[i + c]) * through, 0, 255);
        }
        var picture = BitmapSource.Create(width, height, dpi, dpi, PixelFormats.Pbgra32, null, lit, width * 4);
        picture.Freeze();
        return picture;
    }
}

/// <summary>
/// A border that glows from a picture: <see cref="Glow"/> says how, and may change or be animated, as the password
/// field's does when it takes the password, turns red at a wrong one, and so on. The glow is made from the border's
/// shape alone, so it does not change as the border's colors turn. Setting <see cref="UIElement.Effect"/> as well
/// draws that effect instead, for a moment that needs the real thing.
/// </summary>
internal sealed class GlowBorder : Border
{
    private static readonly DependencyProperty[] GlowMirrors = LockGlow.Mirrors(typeof(GlowBorder));
    private DropShadowEffect? _glow;
    private BitmapSource? _picture;
    private double _room;
    private object? _madeFor;

    public DropShadowEffect? Glow
    {
        get => _glow;
        set
        {
            _glow = value;
            LockGlow.Follow(this, GlowMirrors, value);
            InvalidateVisual();
        }
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        // With a real effect on, the picture is not drawn as well: the glow would be twice as strong.
        if (e.Property == EffectProperty) InvalidateVisual();
    }

    /// <summary>Whether a glow picture is drawn now, for tests.</summary>
    internal bool GlowsFromPicture => _picture != null && Effect == null;

    protected override void OnRender(DrawingContext context)
    {
        var size = RenderSize;
        if (_glow != null && Effect == null && _glow.Opacity > .004 && size.Width >= 1 && size.Height >= 1)
        {
            var fill = Background is SolidColorBrush solid ? solid.Color : (object?)Background;
            var key = (size, CornerRadius, BorderThickness, fill, _glow.Color, Math.Round(_glow.BlurRadius), _glow.ShadowDepth, _glow.Direction);
            if (_picture == null || !key.Equals(_madeFor))
            {
                // The shape alone, in any solid color: a glow takes only how solid each part is.
                var shape = new Border { Width = size.Width, Height = size.Height, CornerRadius = CornerRadius, BorderThickness = BorderThickness, Background = Background, BorderBrush = Brushes.White };
                shape.Measure(size);
                shape.Arrange(new Rect(size));
                _picture = LockGlow.Bake(shape, size, _glow, 96, out _room);
                _madeFor = key;
            }
            if (_picture != null)
            {
                context.PushOpacity(_glow.Opacity);
                context.DrawImage(_picture, new Rect(-_room, -_room, size.Width + 2 * _room, size.Height + 2 * _room));
                context.Pop();
            }
        }
        base.OnRender(context);
    }
}

/// <summary>
/// Puts a glow from a picture under what it holds. The picture is made from how the content looks the first time it
/// is drawn, and again when its size or the glow's color or size changes, or when <see cref="Remake"/> is called; the
/// content can keep moving inside without the glow being worked out again.
/// </summary>
internal sealed class GlowBox : Decorator
{
    private static readonly DependencyProperty[] GlowMirrors = LockGlow.Mirrors(typeof(GlowBox));
    private readonly DropShadowEffect _glow;
    private BitmapSource? _picture;
    private double _room;
    private object? _madeFor;

    public GlowBox(UIElement child, DropShadowEffect glow)
    {
        Child = child;
        _glow = glow;
        LockGlow.Follow(this, GlowMirrors, glow);
        // Words are made again when they change, as a clock's do every minute.
        if (child is TextBlock words)
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock)).AddValueChanged(words, (_, _) => Remake());
        if (child is FrameworkElement element)
        {
            HorizontalAlignment = element.HorizontalAlignment; VerticalAlignment = element.VerticalAlignment;
            Margin = element.Margin; element.Margin = new Thickness(0);
        }
    }

    public DropShadowEffect Glow => _glow;

    /// <summary>Makes the picture again from how the content looks now.</summary>
    public void Remake() { _picture = null; InvalidateVisual(); }

    protected override void OnRender(DrawingContext context)
    {
        if (Child is not FrameworkElement child || child.Effect != null || _glow.Opacity <= .004) return;
        var size = child.RenderSize;
        if (size.Width < 1 || size.Height < 1) return;
        var key = (size, _glow.Color, Math.Round(_glow.BlurRadius), _glow.ShadowDepth, _glow.Direction);
        if (_picture == null || !key.Equals(_madeFor))
        {
            // A real effect works on the content before it is cut, faded or made see-through, so the picture is made
            // from the content without those; they are put back on the picture when it is drawn.
            var (cut, fade, seeThrough) = (child.Clip, child.OpacityMask, child.Opacity);
            child.Clip = null; child.OpacityMask = null; child.Opacity = 1;
            try { _picture = LockGlow.Bake(child, size, _glow, 96, out _room); }
            finally { child.Clip = cut; child.OpacityMask = fade; child.Opacity = seeThrough; }
            _madeFor = key;
        }
        if (_picture == null) return;
        var at = VisualTreeHelper.GetOffset(child);
        // A real effect is cut and faded with its element: so is the picture.
        var pushed = 0;
        if (child.Clip != null)
        {
            var clip = child.Clip.Clone();
            clip.Transform = new TransformGroup { Children = { clip.Transform ?? Transform.Identity, new TranslateTransform(at.X, at.Y) } };
            context.PushClip(clip);
            pushed++;
        }
        if (child.OpacityMask is LinearGradientBrush mask && mask.MappingMode == BrushMappingMode.RelativeToBoundingBox)
        {
            var placed = mask.Clone();
            placed.MappingMode = BrushMappingMode.Absolute;
            placed.StartPoint = new Point(at.X + mask.StartPoint.X * size.Width, at.Y + mask.StartPoint.Y * size.Height);
            placed.EndPoint = new Point(at.X + mask.EndPoint.X * size.Width, at.Y + mask.EndPoint.Y * size.Height);
            context.PushOpacityMask(placed);
            pushed++;
        }
        context.PushOpacity(_glow.Opacity * child.Opacity);
        context.DrawImage(_picture, new Rect(at.X - _room, at.Y - _room, size.Width + 2 * _room, size.Height + 2 * _room));
        context.Pop();
        for (; pushed > 0; pushed--) context.Pop();
    }
}
