using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using WallpaperProfiles.Engine;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Size = System.Windows.Size;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace WallpaperProfiles.UI;

/// <summary>Today's screen time as a thin line under the value, or a ring beside it.</summary>
internal sealed class BarGauge : FrameworkElement
{
    private double _ratio;
    private Brush _fill = Brushes.White, _track = Brushes.Gray;

    public bool Ring { get; init; }

    public void Show(double ratio, Brush fill, Brush track)
    {
        ratio = double.IsFinite(ratio) ? Math.Clamp(ratio, 0, 1) : 0;
        if (Math.Abs(ratio - _ratio) < .001 && fill == _fill && track == _track) return;
        (_ratio, _fill, _track) = (ratio, fill, track);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width < 1 || height < 1) return;
        if (!Ring)
        {
            var radius = height / 2;
            context.DrawRoundedRectangle(_track, null, new Rect(0, 0, width, height), radius, radius);
            if (_ratio > 0) context.DrawRoundedRectangle(_fill, null, new Rect(0, 0, Math.Max(height, width * _ratio), height), radius, radius);
            return;
        }
        var thick = Math.Max(2, Math.Min(width, height) * .16);
        var middle = new Point(width / 2, height / 2);
        var r = Math.Min(width, height) / 2 - thick / 2;
        context.DrawEllipse(null, new Pen(_track, thick), middle, r, r);
        if (_ratio <= 0) return;
        if (_ratio >= .999) { context.DrawEllipse(null, new Pen(_fill, thick), middle, r, r); return; }
        var angle = _ratio * 2 * Math.PI;
        var end = new Point(middle.X + r * Math.Sin(angle), middle.Y - r * Math.Cos(angle));
        var arc = new StreamGeometry();
        using (var draw = arc.Open())
        {
            draw.BeginFigure(new Point(middle.X, middle.Y - r), false, false);
            draw.ArcTo(end, new Size(r, r), 0, _ratio > .5, SweepDirection.Clockwise, true, false);
        }
        arc.Freeze();
        context.DrawGeometry(null, new Pen(_fill, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, arc);
    }

    /// <summary>The color for so much of the limit: yellow from 85%, red at the limit, otherwise the accent.</summary>
    internal static Color Tone(double ratio, bool limited, Color accent)
        => !limited ? accent : ratio >= 1 ? Color.FromRgb(232, 106, 98) : ratio >= .85 ? Color.FromRgb(236, 190, 90) : accent;
}

/// <summary>
/// What the bar's screen time opens: today against the usual day or the limit, the last week, the apps of today,
/// a heatmap of the hours of the last week and a calendar of the last half year.
/// </summary>
internal sealed class WellbeingPanel : Border
{
    public const double PanelWidth = 480, PanelHeight = 700;
    private const int CalendarWeeks = 26;

    private readonly Brush _text, _accent, _faint;
    private readonly Color _accentColor;

    public WellbeingPanel(ScreenTimeLog log, Brush text, Brush accent, int limitMinutes, DateTime? now = null)
    {
        _text = text; _accent = accent;
        _accentColor = accent is SolidColorBrush { Color: var color } ? color : Colors.Teal;
        _faint = Frozen(Color.FromArgb(26, ((SolidColorBrush)text).Color.R, ((SolidColorBrush)text).Color.G, ((SolidColorBrush)text).Color.B));
        var today = (now ?? DateTime.Now).Date;
        var stack = new StackPanel();
        AutomationProperties.SetAutomationId(stack, "WellbeingPanel");
        Header(stack, log, today, limitMinutes);
        Heading(stack, "Last 7 days");
        stack.Children.Add(Week(log, today, limitMinutes));
        Heading(stack, "Most used today");
        Apps(stack, log, today);
        Heading(stack, "When you use it");
        stack.Children.Add(Hours(log, today));
        Heading(stack, $"Last {CalendarWeeks} weeks");
        stack.Children.Add(Calendar(log, today));
        Child = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private void Header(StackPanel stack, ScreenTimeLog log, DateTime today, int limitMinutes)
    {
        var total = log.TotalOn(today);
        var average = log.Average(today);
        stack.Children.Add(new TextBlock { Text = "Screen time today", Opacity = .7, FontSize = 12 });
        var big = new TextBlock { Text = ScreenTimeLog.Duration(total), FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = _accent, Margin = new Thickness(0, 0, 0, 2) };
        AutomationProperties.SetAutomationId(big, "WellbeingToday");
        stack.Children.Add(big);
        string note;
        if (limitMinutes > 0)
        {
            var left = limitMinutes * 60 - total;
            note = left > 0 ? $"{ScreenTimeLog.Duration(left)} left of your {ScreenTimeLog.Duration(limitMinutes * 60)} limit"
                : $"{ScreenTimeLog.Duration(-left)} over your {ScreenTimeLog.Duration(limitMinutes * 60)} limit";
        }
        else if (average <= 0) note = "Belie counts the app in front while you use the computer. Come back tomorrow for a comparison.";
        else
        {
            var change = (total - average) / average;
            note = Math.Abs(change) < .05 ? $"About your daily average of {ScreenTimeLog.Duration(average)}"
                : $"{Math.Abs(change):P0} {(change > 0 ? "more" : "less")} than your daily average of {ScreenTimeLog.Duration(average)}";
        }
        stack.Children.Add(new TextBlock { Text = note, Opacity = .75, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        if (limitMinutes > 0)
        {
            var ratio = total / (limitMinutes * 60.0);
            var line = new BarGauge { Height = 5, Margin = new Thickness(0, 8, 0, 0) };
            line.Show(ratio, Frozen(BarGauge.Tone(ratio, true, _accentColor)), _faint);
            stack.Children.Add(line);
        }
    }

    private void Heading(StackPanel stack, string text)
        => stack.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, 14, 0, 7) });

    /// <summary>A bar for each of the last seven days, today in full color, with the limit as a line.</summary>
    private FrameworkElement Week(ScreenTimeLog log, DateTime today, int limitMinutes)
    {
        const double tall = 58;
        var days = Enumerable.Range(0, 7).Select(back => today.AddDays(back - 6)).ToArray();
        var totals = days.Select(log.TotalOn).ToArray();
        var top = Math.Max(Math.Max(totals.Max(), limitMinutes * 60), 3600);
        var grid = new Grid { Height = tall + 18 };
        for (var i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < 7; i++)
        {
            var column = new Grid();
            var height = Math.Max(totals[i] > 0 ? 3 : 0, tall * totals[i] / top);
            var bar = new Border
            {
                Height = height, Width = 26, CornerRadius = new CornerRadius(5, 5, 2, 2), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 18),
                Background = i == 6 ? _accent : Frozen(Color.FromArgb(110, _accentColor.R, _accentColor.G, _accentColor.B)),
                ToolTip = $"{days[i]:dddd d MMMM}: {ScreenTimeLog.Duration(totals[i])}"
            };
            column.Children.Add(new Border { Width = 26, Height = tall, Background = _faint, CornerRadius = new CornerRadius(5, 5, 2, 2), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 18) });
            column.Children.Add(bar);
            column.Children.Add(new TextBlock
            {
                Text = i == 6 ? "Today" : days[i].ToString("ddd", CultureInfo.CurrentCulture), FontSize = 11, Opacity = i == 6 ? 1 : .65,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom
            });
            Grid.SetColumn(column, i);
            grid.Children.Add(column);
        }
        if (limitMinutes > 0)
        {
            var line = new Border
            {
                Height = 1.5, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 18 + tall * limitMinutes * 60 / top),
                Background = Frozen(BarGauge.Tone(1, true, _accentColor)), Opacity = .7, ToolTip = "Your daily limit"
            };
            Grid.SetColumnSpan(line, 7);
            grid.Children.Add(line);
        }
        return grid;
    }

    private void Apps(StackPanel stack, ScreenTimeLog log, DateTime today)
    {
        var day = log.On(today);
        var apps = day?.Apps.OrderByDescending(app => app.Value).Take(5).ToArray() ?? Array.Empty<KeyValuePair<string, int>>();
        if (apps.Length == 0) { stack.Children.Add(new TextBlock { Text = "Nothing yet today.", Opacity = .65 }); return; }
        var most = apps[0].Value;
        var total = Math.Max(1, day!.Total);
        foreach (var (app, seconds) in apps)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
            var name = new TextBlock { Text = log.NameOf(app), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = app };
            var line = new BarGauge { Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0) };
            line.Show(seconds / (double)most, _accent, _faint);
            var time = new TextBlock
            {
                Text = $"{ScreenTimeLog.Duration(seconds)}", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Opacity = .8,
                ToolTip = $"{seconds / (double)total:P0} of today"
            };
            Grid.SetColumn(line, 1); Grid.SetColumn(time, 2);
            row.Children.Add(name); row.Children.Add(line); row.Children.Add(time);
            stack.Children.Add(row);
        }
    }

    /// <summary>The last seven days by hour: the darker a square, the more of that hour was spent at the computer.</summary>
    private FrameworkElement Hours(ScreenTimeLog log, DateTime today)
    {
        const double cell = 13, gap = 2.5, label = 38;
        var canvas = new Canvas { Height = 7 * (cell + gap) + 16, Width = label + 24 * (cell + gap) };
        AutomationProperties.SetAutomationId(canvas, "WellbeingHours");
        var grid = new HeatGrid { Width = canvas.Width, Height = 7 * (cell + gap) };
        Place(canvas, grid, 0, 0);
        for (var row = 0; row < 7; row++)
        {
            var date = today.AddDays(row - 6);
            var day = log.On(date);
            Place(canvas, new TextBlock { Text = row == 6 ? "Today" : date.ToString("ddd", CultureInfo.CurrentCulture), FontSize = 10, Opacity = .65 }, 0, row * (cell + gap) + 1);
            for (var hour = 0; hour < 24; hour++)
            {
                var seconds = day?.Hours[hour] ?? 0;
                grid.Add(new Rect(label + hour * (cell + gap), row * (cell + gap), cell, cell), Fill(seconds / 3600.0),
                    $"{date:ddd d MMM}, {hour:00}:00–{hour + 1:00}:00: {ScreenTimeLog.Duration(seconds)}");
            }
        }
        foreach (var hour in new[] { 0, 6, 12, 18 })
            Place(canvas, new TextBlock { Text = $"{hour:00}:00", FontSize = 10, Opacity = .55 }, label + hour * (cell + gap), 7 * (cell + gap) + 1);
        return canvas;
    }

    /// <summary>A calendar of the last weeks, a column a week from Monday down, as contribution graphs are drawn.</summary>
    private FrameworkElement Calendar(ScreenTimeLog log, DateTime today)
    {
        const double cell = 11, gap = 2.5, label = 38;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var first = monday.AddDays(-7 * (CalendarWeeks - 1));
        var totals = Enumerable.Range(0, CalendarWeeks * 7).Select(offset => first.AddDays(offset)).Where(day => day <= today).ToDictionary(day => day, log.TotalOn);
        // The busiest days set the scale, so that one long day does not wash out the rest.
        var sorted = totals.Values.Where(total => total > 0).OrderBy(total => total).ToArray();
        var full = sorted.Length == 0 ? 1 : Math.Max(1800, sorted[(int)Math.Floor((sorted.Length - 1) * .9)]);
        var canvas = new Canvas { Height = 7 * (cell + gap) + 30, Width = label + CalendarWeeks * (cell + gap) };
        AutomationProperties.SetAutomationId(canvas, "WellbeingCalendar");
        var squares = new HeatGrid { Width = canvas.Width, Height = 7 * (cell + gap), Mark = _text };
        Place(canvas, squares, 0, 0);
        foreach (var (row, name) in new[] { (0, "Mon"), (2, "Wed"), (4, "Fri") })
            Place(canvas, new TextBlock { Text = CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)((row + 1) % 7)), FontSize = 10, Opacity = .55 }, 0, row * (cell + gap) - 1);
        int lastMonth = -1, labelled = -3;
        foreach (var (day, total) in totals)
        {
            var week = (int)((day - first).TotalDays / 7);
            var row = ((int)day.DayOfWeek + 6) % 7;
            squares.Add(new Rect(label + week * (cell + gap), row * (cell + gap), cell, cell), Fill(total / (double)full), $"{day:dddd d MMMM}: {ScreenTimeLog.Duration(total)}", day == today);
            if (row == 0 && day.Month != lastMonth && week < CalendarWeeks - 1 && week - labelled >= 3)
            {
                lastMonth = day.Month; labelled = week;
                Place(canvas, new TextBlock { Text = day.ToString("MMM", CultureInfo.CurrentCulture), FontSize = 10, Opacity = .55 }, label + week * (cell + gap), 7 * (cell + gap) + 1);
            }
        }
        // The key, from none to the most.
        var key = new StackPanel { Orientation = Orientation.Horizontal };
        key.Children.Add(new TextBlock { Text = "Less", FontSize = 10, Opacity = .55, Margin = new Thickness(0, 0, 4, 0) });
        foreach (var share in new[] { 0, .25, .5, .75, 1 }) { var square = Square(cell - 2, share, ""); square.Margin = new Thickness(1, 1, 1, 0); key.Children.Add(square); }
        key.Children.Add(new TextBlock { Text = "More", FontSize = 10, Opacity = .55, Margin = new Thickness(4, 0, 0, 0) });
        Place(canvas, key, canvas.Width - 120, 7 * (cell + gap) + 15);
        return canvas;
    }

    /// <summary>A heatmap color, from the faint empty one to the full accent at <paramref name="share"/> 1.</summary>
    private Brush Fill(double share)
    {
        share = Math.Clamp(share, 0, 1);
        return share <= 0 ? _faint : Frozen(Color.FromArgb((byte)Math.Round(60 + 195 * Math.Sqrt(share)), _accentColor.R, _accentColor.G, _accentColor.B));
    }

    /// <summary>A heatmap square for the key.</summary>
    private Border Square(double size, double share, string tip, bool marked = false)
    {
        var square = new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(size * .25), Background = Fill(share),
            BorderBrush = marked ? _text : null, BorderThickness = new Thickness(marked ? 1 : 0)
        };
        if (tip.Length > 0) { square.ToolTip = tip; ToolTipService.SetInitialShowDelay(square, 100); }
        return square;
    }

    private static void Place(Canvas canvas, UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x); Canvas.SetTop(element, y);
        canvas.Children.Add(element);
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// The squares of a heatmap, drawn in one go: hundreds of elements of their own made the panel slow to open.
/// The square under the pointer says what it stands for.
/// </summary>
internal sealed class HeatGrid : FrameworkElement
{
    internal readonly List<(Rect Box, Brush Fill, string Tip, bool Marked)> Squares = new();
    public Brush? Mark { get; init; }
    private int _shown = -1;
    private readonly System.Windows.Controls.ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };

    public HeatGrid()
    {
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 100);
        ToolTipService.SetBetweenShowDelay(this, 0);
        // Stays empty, and so hidden, until the pointer is over a square.
        _tip.Opened += (_, _) => { if (_shown < 0) _tip.IsOpen = false; };
    }

    public void Add(Rect box, Brush fill, string tip, bool marked = false) => Squares.Add((box, fill, tip, marked));

    protected override void OnRender(DrawingContext context)
    {
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        Pen? mark = Mark != null ? new Pen(Mark, 1) : null;
        foreach (var (box, fill, _, marked) in Squares)
        {
            var round = box.Width * .25;
            context.DrawRoundedRectangle(fill, marked ? mark : null, marked ? new Rect(box.X + .5, box.Y + .5, box.Width - 1, box.Height - 1) : box, round, round);
        }
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var at = e.GetPosition(this);
        var found = Squares.FindIndex(square => { var box = square.Box; box.Inflate(1.25, 1.25); return box.Contains(at); });
        if (found == _shown) return;
        _shown = found;
        if (found < 0) { _tip.IsOpen = false; return; }
        _tip.Content = Squares[found].Tip;
        // Moved along with the pointer, from one square to the next.
        _tip.IsOpen = false; _tip.IsOpen = true;
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e) { base.OnMouseLeave(e); _shown = -1; _tip.IsOpen = false; }
}
