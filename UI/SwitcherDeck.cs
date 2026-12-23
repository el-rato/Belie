using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace WallpaperProfiles.UI;

/// <summary>How the cards of the wallpaper switcher look.</summary>
internal sealed record SwitcherLook(SwitcherLayout Layout, double Size, double Slant, double Spacing, double Radius, double Outline, int Sides, double Speed)
{
    public static SwitcherLook From(AppSettings settings) => new(settings.SwitcherLayout, settings.SwitcherSize, settings.SwitcherSlant,
        settings.SwitcherSpacing, settings.SwitcherRadius, settings.SwitcherOutline, settings.SwitcherSides, settings.SwitcherSpeed);

    /// <summary>Rows of cards that scroll, rather than a line of them around the chosen one.</summary>
    public bool Tiled => Layout == SwitcherLayout.Grid;
    /// <summary>How far the cards lean. Tiles, slices and the fan stay upright.</summary>
    public double Lean => Layout is SwitcherLayout.Grid or SwitcherLayout.Fan or SwitcherLayout.Slices ? 0 : Slant;
    /// <summary>Takes the whole screen.</summary>
    public bool Covers => Tiled || Layout == SwitcherLayout.Fan;
    /// <summary>How many cards are shown on each side of the chosen one.</summary>
    public int Reach => Layout == SwitcherLayout.Sandy ? Sides * 3 : Sides;
    /// <summary>The height the cards need, as a share of one card's height.</summary>
    public double Tallness => Layout == SwitcherLayout.Sandy ? 1.5 : 1.25;
}

/// <summary>Where a card goes, around the middle of the deck.</summary>
internal readonly record struct CardPlace(double X, double Y, double Scale, double Opacity, int Order);

/// <summary>A picture cut into a leaning card. The picture itself stays upright.</summary>
internal sealed class SwitcherCard : FrameworkElement
{
    private static readonly System.Windows.Media.Brush Empty = Frozen(Color.FromArgb(150, 22, 24, 28));
    private ImageSource? _image;
    private SwitcherLook? _look;
    private System.Windows.Media.Brush _outline = Brushes.Black;

    public string Path { get; init; } = "";
    public int Index { get; init; }
    public bool HasImage => _image != null;
    public ScaleTransform Scaling { get; } = new(1, 1);
    public TranslateTransform Moving { get; } = new();

    public SwitcherCard()
    {
        RenderTransformOrigin = new Point(.5, .5);
        RenderTransform = new TransformGroup { Children = { Scaling, Moving } };
        Cursor = System.Windows.Input.Cursors.Hand;
    }

    public void Show(ImageSource image) { _image = image; InvalidateVisual(); }

    public void Shape(SwitcherLook look, System.Windows.Media.Brush outline)
    {
        if (_look == look && _outline == outline) return;
        _look = look; _outline = outline;
        InvalidateVisual();
    }

    /// <summary>How far the top of a card reaches past its bottom.</summary>
    public static double Lean(double height, double slant) => height * Math.Tan(slant * Math.PI / 180);

    public static Geometry Outline(Size size, double slant, double radius)
    {
        var lean = Lean(size.Height, slant);
        double left = Math.Max(0, -lean), right = Math.Max(0, lean);
        return Rounded(new[]
        {
            new Point(right, 0), new Point(size.Width - left, 0), new Point(size.Width - right, size.Height), new Point(left, size.Height)
        }, radius);
    }

    private static Geometry Rounded(Point[] corners, double radius)
    {
        var count = corners.Length;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (var i = 0; i < count; i++)
            {
                var corner = corners[i];
                Vector before = corners[(i + count - 1) % count] - corner, after = corners[(i + 1) % count] - corner;
                var cut = Math.Min(radius, Math.Min(before.Length, after.Length) / 2);
                before.Normalize(); after.Normalize();
                if (i == 0) context.BeginFigure(corner + before * cut, true, true); else context.LineTo(corner + before * cut, true, true);
                if (cut > 0) context.QuadraticBezierTo(corner, corner + after * cut, true, true);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    protected override void OnRender(DrawingContext context)
    {
        if (_look == null || RenderSize.Width < 2 || RenderSize.Height < 2) return;
        // Slices always have soft corners, as skwd-wall draws them.
        var radius = _look.Layout == SwitcherLayout.Slices ? Math.Max(10, _look.Radius) : _look.Radius;
        var outline = Outline(RenderSize, _look.Lean, radius);
        context.DrawGeometry(Empty, null, outline);
        if (_image != null)
        {
            var scale = Math.Max(RenderSize.Width / _image.Width, RenderSize.Height / _image.Height);
            double width = _image.Width * scale, height = _image.Height * scale;
            context.PushClip(outline);
            context.DrawImage(_image, new Rect((RenderSize.Width - width) / 2, (RenderSize.Height - height) / 2, width, height));
            context.Pop();
        }
        if (_look.Outline > 0) context.DrawGeometry(null, new Pen(_outline, _look.Outline) { LineJoin = PenLineJoin.Round }, outline);
    }

    private static System.Windows.Media.Brush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);
}

/// <summary>
/// The wallpapers of a profile as cards to move through. Only the cards near the chosen one exist, so a folder can
/// hold any number of pictures.
/// </summary>
internal sealed class SwitcherDeck : Canvas
{
    private const int Kept = 48;
    private readonly Dictionary<int, SwitcherCard> _cards = new();
    private readonly Dictionary<string, ImageSource> _pictures = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _recent = new();
    private readonly HashSet<string> _loading = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _reading = new(3);
    // The pictures on screen now: only those are read.
    private readonly HashSet<string> _wanted = new(StringComparer.OrdinalIgnoreCase);
    private SwitcherFan? _fan;
    private readonly Stopwatch _clock = new();
    private IReadOnlyList<string> _items = Array.Empty<string>();
    private SwitcherLook _look = SwitcherLook.From(new AppSettings());
    private System.Windows.Media.Brush _outline = Brushes.Black;
    private double _position, _target;
    private bool _moving, _closed;

    /// <summary>The proportions of the screen the pictures are for.</summary>
    public double Aspect { get; set; } = 16 / 9d;
    /// <summary>The height that the size is a share of, when the deck covers only part of the screen.</summary>
    public double ScreenHeight { get; set; }
    public Func<string, int, ImageSource?> Read { get; init; } = ReadPicture;
    public event Action<string>? Chosen;
    public event Action? SelectionChanged;
    /// <summary>A picture that may be the selected one has been read.</summary>
    public event Action<string>? PictureRead;

    public SwitcherDeck()
    {
        ClipToBounds = false;
        Background = Brushes.Transparent;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        SizeChanged += (_, _) => Arrange();
        MouseWheel += (_, e) => { MoveBy(e.Delta > 0 ? -1 : 1); e.Handled = true; };
        Unloaded += (_, _) => StopMoving();
    }

    public int Selected => _items.Count == 0 ? -1 : Wrap((int)Math.Round(_target));
    public string SelectedPath => Selected < 0 ? "" : _items[Selected];
    public IReadOnlyList<string> Items => _items;
    internal IReadOnlyDictionary<int, SwitcherCard> Cards => _cards;
    internal bool IsMoving => _moving;
    internal ImageSource? Picture(string path) => _pictures.GetValueOrDefault(path);
    /// <summary>Goes around, when there are enough cards that none would be seen twice.</summary>
    // The fan always goes around: its wedges fill the screen however few wallpapers there are.
    private bool Endless => !_look.Tiled && (_look.Layout == SwitcherLayout.Fan ? _items.Count >= 3 : _items.Count >= Reach * 2 + 3);
    internal SwitcherFan? Fan => _fan;

    /// <summary>Where the chosen wallpaper is drawn, measured in that element: its card, or its wedge of the fan.</summary>
    internal ZoomStart? ChosenPlace(Visual to)
    {
        if (Selected < 0) return null;
        if (_look.Layout == SwitcherLayout.Fan)
        {
            if (_fan is not { } fan || fan.Wedges.FirstOrDefault(wedge => wedge.Chosen) is not { Path.Length: > 0 } wedge) return null;
            var place = fan.TransformToVisual(to);
            return new ZoomStart(place.TransformBounds(new Rect(fan.RenderSize)), 0, place.Transform(fan.Pivot), wedge.Upper, wedge.Lower, true);
        }
        if (_cards.Values.FirstOrDefault(card => card.Index == Selected) is not { } chosen || chosen.RenderSize.Width < 1) return null;
        var bounds = chosen.TransformToVisual(to).TransformBounds(new Rect(chosen.RenderSize));
        return new ZoomStart(bounds, _look.Radius * bounds.Height / chosen.RenderSize.Height);
    }

    /// <summary>How many cards are shown on each side of the chosen one.</summary>
    private int Reach => _look.Layout switch
    {
        SwitcherLayout.Fan => SwitcherFan.Reach,
        SwitcherLayout.Slices => (int)Math.Ceiling(ActualWidth / 2 / Math.Max(8, SliceWidths.Narrow + SliceWidths.Gap)) + 1,
        _ => _look.Reach
    };

    /// <summary>The slices: narrow ones the full height of the chosen card, which is as wide as the screen's shape.</summary>
    private (double Height, double Narrow, double Wide, double Gap) SliceWidths
    {
        get
        {
            var height = Math.Max(20, FullHeight * _look.Size);
            return (height, height * .26, height * Aspect, Math.Max(2, 10 + _look.Spacing));
        }
    }
    private bool Animates => _look.Speed > 0 && SystemParameters.ClientAreaAnimation;

    public void Show(IReadOnlyList<string> items, string selected)
    {
        _items = items;
        foreach (var card in _cards.Values) Children.Remove(card);
        _cards.Clear();
        var index = 0;
        for (var i = 0; i < items.Count; i++) if (string.Equals(items[i], selected, StringComparison.OrdinalIgnoreCase)) index = i;
        _position = _target = index;
        if (_look.Layout == SwitcherLayout.Fan && items.Count > 0)
        {
            Fan_().StartOpening(Animates);
            if (Animates && !_moving) { _moving = true; _clock.Restart(); CompositionTarget.Rendering += Move; }
        }
        Arrange();
        SelectionChanged?.Invoke();
    }

    private SwitcherFan Fan_()
    {
        if (_fan != null) return _fan;
        _fan = new SwitcherFan { Picture = path => _pictures.GetValueOrDefault(path) };
        _fan.MouseLeftButtonUp += (_, e) =>
        {
            var index = _fan.At(e.GetPosition(_fan));
            if (index < 0) return;
            e.Handled = true;
            if (index == Selected) Choose(); else Select(index);
        };
        return _fan;
    }

    public void Apply(SwitcherLook look, System.Windows.Media.Brush outline)
    {
        (_look, _outline) = (look, outline);
        // A target that went around may be out of range for a deck that does not.
        if (_items.Count > 0) _position = _target = Selected;
        Arrange();
    }

    public void MoveBy(int by)
    {
        if (_items.Count == 0 || by == 0) return;
        var target = Math.Round(_target) + by;
        // Past the end of a short deck is its other end.
        if (!Endless) target = Math.Abs(by) == 1 ? Wrap((int)target) : Math.Clamp(target, 0, _items.Count - 1);
        MoveTo(target);
    }

    /// <summary>Up and down, where there are rows.</summary>
    public void MoveRows(int by)
    {
        if (!_look.Tiled || _items.Count == 0) { MoveBy(by); return; }
        // From the last row down, or the first up, stays put; a shorter row below takes its last card.
        var row = Selected / Columns + by;
        if (row < 0 || row > (_items.Count - 1) / Columns) return;
        Select(Math.Min(_items.Count - 1, Selected + by * Columns));
    }

    public void Select(int index)
    {
        if (_items.Count == 0) return;
        index = Math.Clamp(index, 0, _items.Count - 1);
        MoveTo(Endless ? Math.Round(_target) + Distance(index, Math.Round(_target)) : index);
    }

    public void Choose() { if (Selected >= 0) Chosen?.Invoke(SelectedPath); }

    private void MoveTo(double target)
    {
        if (target == _target) return;
        _target = target;
        if (Animates)
        {
            if (!_moving) { _moving = true; _clock.Restart(); CompositionTarget.Rendering += Move; }
        }
        else { _position = _target; Arrange(); }
        SelectionChanged?.Invoke();
    }

    private void Move(object? sender, EventArgs e)
    {
        var seconds = Math.Min(.05, _clock.Elapsed.TotalSeconds);
        _clock.Restart();
        _position += (_target - _position) * (1 - Math.Exp(-seconds * 16 * _look.Speed));
        var opening = _fan != null && _look.Layout == SwitcherLayout.Fan && _fan.Opening();
        if (Math.Abs(_target - _position) < .002) { _position = _target; if (!opening) StopMoving(); }
        Arrange();
    }

    private void StopMoving() { if (!_moving) return; _moving = false; CompositionTarget.Rendering -= Move; }

    private int Wrap(int index) => (index % _items.Count + _items.Count) % _items.Count;

    /// <summary>From one position to an item, the short way around.</summary>
    private double Distance(int index, double from)
    {
        var distance = index - from;
        if (!Endless) return distance;
        var count = _items.Count;
        return distance - count * Math.Round(distance / count);
    }

    private double FullHeight => ScreenHeight > 0 ? ScreenHeight : ActualHeight;

    /// <summary>The chosen card's size, with the part that leans.</summary>
    public Size CardSize
    {
        get
        {
            var height = Math.Max(20, FullHeight * _look.Size);
            var width = height * Aspect;
            if (_look.Tiled)
            {
                width = Math.Max(20, (ActualWidth - _look.Spacing * (Columns + 1)) / Columns);
                return new Size(width, width / Aspect);
            }
            return new Size(width + Math.Abs(SwitcherCard.Lean(height, _look.Lean)), height);
        }
    }

    private int Columns
    {
        get
        {
            var tile = FullHeight * _look.Size * .75 * Aspect;
            return Math.Max(1, (int)Math.Round(ActualWidth / Math.Max(40, tile + _look.Spacing)));
        }
    }

    /// <summary>Where the card that is so many steps from the chosen one goes.</summary>
    internal static CardPlace Place(SwitcherLook look, double steps, Size card)
    {
        double away = Math.Abs(steps), side = Math.Sign(steps), sides = look.Reach;
        // Cards past the last side fade away while they arrive or leave.
        var edge = Math.Clamp(sides + 1 - away, 0, 1);
        var body = card.Width - Math.Abs(SwitcherCard.Lean(card.Height, look.Lean));
        var order = 1000 - (int)Math.Round(away * 10);
        var near = Math.Min(1, away);
        switch (look.Layout)
        {
            case SwitcherLayout.Depth:
            {
                // Each card further back is smaller and closer to the one in front of it.
                const double falloff = .55;
                var x = side * (Math.Log(1 + falloff * away) / falloff * body * .5 + look.Spacing * away);
                return new CardPlace(x, 0, 1 / (1 + falloff * away), edge * Math.Max(.15, 1 - .22 * away), order);
            }
            case SwitcherLayout.Sandy:
            {
                // One large card over a strip of small ones, with a gap where it was lifted out.
                var y = card.Height * (.62 * near - .12 * (1 - near));
                return new CardPlace(side * away * (body * .21 + look.Spacing * .5), y, 1 - .8 * near, edge * (1 - .2 * near), order);
            }
            case SwitcherLayout.Filmstrip:
            {
                var scale = .62 + .12 * Math.Max(0, 1 - away);
                return new CardPlace(steps * (body * .62 + look.Spacing), 0, scale, edge * (away < 1 ? 1 - .25 * away : .75), order);
            }
            default:   // Carousel
            {
                var scale = Math.Max(.3, 1 - .22 * away);
                var x = side * (body * .62 * away * (1 - .06 * away) + look.Spacing * away);
                return new CardPlace(x, card.Height * .07 * away * away, scale, edge * Math.Max(.2, 1 - .18 * away), order);
            }
        }
    }

    private void Arrange()
    {
        if (_closed || ActualWidth < 2 || ActualHeight < 2) return;
        var size = CardSize;
        var wanted = new HashSet<int>();
        _wanted.Clear();
        if (_look.Layout != SwitcherLayout.Fan && _fan != null) { Children.Remove(_fan); _fan.Show(Array.Empty<SwitcherFan.Wedge>(), 0, 0); }
        if (_look.Layout == SwitcherLayout.Fan) ArrangeFan();
        else if (_look.Layout == SwitcherLayout.Slices)
        {
            // Narrow slices side by side; the chosen one opens to its full width, and the others make room.
            var (height, narrow, wide, gap) = SliceWidths;
            double Edge(double steps) => steps * (narrow + gap) + (wide - narrow) * Math.Clamp(steps, -.5, .5);
            var reach = Reach + 1;
            for (var i = 0; i < _items.Count; i++)
            {
                var steps = Distance(i, _position);
                if (Math.Abs(steps) >= reach) continue;
                double left = Edge(steps - .5), right = Edge(steps + .5) - gap;
                if (ActualWidth / 2 + right < 0 || ActualWidth / 2 + left > ActualWidth) continue;
                wanted.Add(i);
                var opacity = Math.Clamp(reach - Math.Abs(steps), 0, 1);
                Put(i, new Size(Math.Max(2, right - left), height), ActualWidth / 2 + left, (ActualHeight - height) / 2,
                    new CardPlace(0, 0, 1, opacity, 1000 - (int)Math.Round(Math.Abs(steps) * 10)));
            }
        }
        else if (_look.Tiled)
        {
            // The row of the chosen card stays in view; its neighbors scroll past.
            var rowHeight = size.Height + _look.Spacing;
            var rows = (_items.Count + Columns - 1) / Columns;
            var whole = (rows - 1) * rowHeight + size.Height + _look.Spacing * 2;
            var row = _position / Columns;
            var scroll = Math.Clamp(Math.Floor(row) * rowHeight + size.Height / 2 + _look.Spacing - ActualHeight / 2, 0, Math.Max(0, whole - ActualHeight));
            var top = whole < ActualHeight ? (ActualHeight - whole) / 2 + _look.Spacing : _look.Spacing;
            for (var i = 0; i < _items.Count; i++)
            {
                var y = top + i / Columns * rowHeight - scroll;
                if (y > ActualHeight || y + size.Height < 0) continue;
                wanted.Add(i);
                var chosen = i == Selected;
                var x = _look.Spacing + i % Columns * (size.Width + _look.Spacing);
                Put(i, size, x, y, new CardPlace(0, 0, chosen ? 1 : .94, chosen ? 1 : .72, chosen ? 1000 : 1));
            }
        }
        else
        {
            var reach = _look.Reach + 1;
            for (var i = 0; i < _items.Count; i++)
            {
                var steps = Distance(i, _position);
                if (Math.Abs(steps) >= reach) continue;
                wanted.Add(i);
                Put(i, size, (ActualWidth - size.Width) / 2, (ActualHeight - size.Height) / 2, Place(_look, steps, size));
            }
        }
        foreach (var index in _cards.Keys.Where(index => !wanted.Contains(index)).ToArray())
        {
            Children.Remove(_cards[index]);
            _cards.Remove(index);
        }
        foreach (var card in _cards.Values) _wanted.Add(card.Path);
    }

    private void ArrangeFan()
    {
        var fan = Fan_();
        if (fan.Parent == null) Children.Add(fan);
        fan.Width = ActualWidth; fan.Height = ActualHeight;
        SetLeft(fan, 0); SetTop(fan, 0);
        var wedges = new List<SwitcherFan.Wedge>();
        for (var i = 0; i < _items.Count; i++)
        {
            var steps = Distance(i, _position);
            if (Math.Abs(steps) > SwitcherFan.Reach + .5) continue;
            var (upper, lower) = SwitcherFan.Angles(steps);
            if (lower > 125 || upper < -125) continue;
            wedges.Add(new SwitcherFan.Wedge(i, _items[i], upper, lower, i == Selected));
            _wanted.Add(_items[i]);
            if (!_pictures.ContainsKey(_items[i])) Load(_items[i]);
            else Touch(_items[i]);
        }
        // The outermost wedges reach round to the corners above and below the dial.
        if (wedges.Count > 1)
        {
            wedges.Sort((a, b) => b.Upper.CompareTo(a.Upper));
            wedges[0] = wedges[0] with { Upper = Math.Max(wedges[0].Upper, 130) };
            wedges[^1] = wedges[^1] with { Lower = Math.Min(wedges[^1].Lower, -130) };
        }
        fan.Accent = _outline is SolidColorBrush { Color.A: > 0 } chosen && chosen.Color != Color.FromArgb(220, 12, 13, 16) && chosen.Color != Color.FromRgb(12, 13, 16) ? _outline : Brushes.White;
        fan.Show(wedges, _items.Count, Selected);
    }

    private void Put(int index, Size size, double left, double top, CardPlace place)
    {
        if (!_cards.TryGetValue(index, out var card))
        {
            card = new SwitcherCard { Index = index, Path = _items[index] };
            AutomationProperties.SetName(card, System.IO.Path.GetFileNameWithoutExtension(card.Path));
            card.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (card.Index == Selected) Choose(); else Select(card.Index);
            };
            _cards[index] = card;
            Children.Add(card);
            if (_pictures.TryGetValue(card.Path, out var known)) { card.Show(known); Touch(card.Path); }
        }
        card.Width = size.Width; card.Height = size.Height;
        SetLeft(card, left); SetTop(card, top);
        SetZIndex(card, place.Order);
        // The chosen slice is picked out in white, as in skwd-wall.
        card.Shape(_look, _look.Layout == SwitcherLayout.Slices && index == Selected ? Brushes.White : _outline);
        card.Scaling.ScaleX = place.Scale;
        card.Scaling.ScaleY = place.Scale;
        card.Moving.X = place.X; card.Moving.Y = place.Y;
        card.Opacity = place.Opacity;
        AutomationProperties.SetItemStatus(card, index == Selected ? "Selected" : "");
        _wanted.Add(card.Path);
        if (!card.HasImage) Load(card.Path);
    }

    private async void Load(string path)
    {
        if (!_loading.Add(path)) return;
        // The fan shows each picture as large as the screen, though mostly only a sliver of it.
        var tall = _look.Layout == SwitcherLayout.Fan ? FullHeight * .7 : CardSize.Height;
        var height = (int)Math.Ceiling(Math.Max(120, tall) * VisualTreeHelper.GetDpi(this).DpiScaleY);
        await _reading.WaitAsync();
        try
        {
            // It may have scrolled out of sight while others were read.
            if (_closed || !_wanted.Contains(path)) return;
            var picture = await Task.Run(() => Read(path, height));
            if (_closed || picture == null) return;
            _pictures[path] = picture;
            Touch(path);
            foreach (var card in _cards.Values.Where(card => card.Path == path)) card.Show(picture);
            if (_look.Layout == SwitcherLayout.Fan) _fan?.InvalidateVisual();
            PictureRead?.Invoke(path);
        }
        catch (Exception ex) { Logger.Warn("A wallpaper could not be shown in the switcher: " + ex.Message); }
        finally { _reading.Release(); _loading.Remove(path); }
    }

    private void Touch(string path)
    {
        _recent.Remove(path);
        _recent.Add(path);
        while (_recent.Count > Kept) { _pictures.Remove(_recent[0]); _recent.RemoveAt(0); }
    }

    /// <summary>Lets go of the pictures.</summary>
    public void Close()
    {
        _closed = true;
        StopMoving();
        Children.Clear();
        _cards.Clear(); _pictures.Clear(); _recent.Clear(); _wanted.Clear();
        _fan?.Show(Array.Empty<SwitcherFan.Wedge>(), 0, 0);
    }

    private static ImageSource? ReadPicture(string path, int height)
    {
        if (WallpaperEngine.IsVideoFile(path)) return VideoFrameGrabber.GrabFrame(path, height * 16 / 9);
        using var stream = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        image.DecodePixelHeight = height;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
