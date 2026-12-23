using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using Bitmap = System.Drawing.Bitmap;
using Button = System.Windows.Controls.Button;
using Image = System.Windows.Controls.Image;

namespace WallpaperProfiles.UI;

internal sealed class TransitionsPage : SettingsPage<AppSettings>
{
    /// <summary>The styles as the page shows them, in groups.</summary>
    internal static readonly (string Name, string? Note, (WallpaperTransitionStyle Style, string Name, string About)[] Styles)[] Families =
    {
        ("Like skwd-wall", null, new[]
        {
            (WallpaperTransitionStyle.Layers, "Layers", "Sparks crackle along the lines, then bands of pencil, paper, ink and flat color sweep in before the picture."),
            (WallpaperTransitionStyle.SandDrift, "Drift", "The old picture turns to grains that gather in a drifting cloud, take the new colors and settle."),
            (WallpaperTransitionStyle.InkAndTilt, "Ink and tilt", "Pen and ink draw the new subject while the old picture tips back and breaks into shards."),
            (WallpaperTransitionStyle.GrainSweep, "Grain sweep", "A band of grains sweeps the old picture away, then a burst of static settles."),
            (WallpaperTransitionStyle.Blueprint, "Blueprint", "Orange construction lines mark out the subject, it fills in blocks, then the rest arrives.")
        }),
        ("Let Belie pick", null, new[]
        {
            (WallpaperTransitionStyle.Automatic, "Automatic", "Outlines the subject when the picture has a clear one, otherwise spreads in colonies."),
            (WallpaperTransitionStyle.Random, "Surprise me", "A different one each time."),
            (WallpaperTransitionStyle.None, "None", "The picture changes at once.")
        }),
        ("Classic", null, new[]
        {
            (WallpaperTransitionStyle.Fade, "Fade", "The whole picture blends into the next."),
            (WallpaperTransitionStyle.FadeThrough, "Fade through color", "Fades to the glow color, then to the new picture."),
            (WallpaperTransitionStyle.Pixelate, "Pixelate", "Breaks into blocks, swaps, and sharpens again."),
            (WallpaperTransitionStyle.Colonies, "Pixel colonies", "Patches land on the screen and eat through it."),
            (WallpaperTransitionStyle.Grow, "Grow", "A circle opens from a random point."),
            (WallpaperTransitionStyle.Wipe, "Wipe", "A straight edge crosses the screen."),
            (WallpaperTransitionStyle.Blinds, "Blinds", "Strips open side by side."),
            (WallpaperTransitionStyle.Spiral, "Spiral", "Sweeps around the middle."),
            (WallpaperTransitionStyle.InkSplash, "Ink splash", "Spiky splashes spread and fling droplets."),
            (WallpaperTransitionStyle.ColorMatch, "Color match", "Where the two pictures look alike changes first, so one melts into the other.")
        }),
        ("Warp", null, new[]
        {
            (WallpaperTransitionStyle.Crosswarp, "Crosswarp", "The old picture shrinks away as the new one grows in from the side."),
            (WallpaperTransitionStyle.Morph, "Morph", "The pictures bend along their own light and dark parts as they swap."),
            (WallpaperTransitionStyle.ZoomBlur, "Zoom blur", "A rush of motion blur carries the new picture in."),
            (WallpaperTransitionStyle.HeatMelt, "Heat melt", "The dark parts of the old picture run down like wax."),
            (WallpaperTransitionStyle.Smoke, "Smoke", "Swirling smoke clears to the new picture from the middle out."),
            (WallpaperTransitionStyle.SoftWarp, "Soft warp", "A gentle wobble while one picture blends into the next."),
            (WallpaperTransitionStyle.Plasma, "Plasma", "The pictures flow like liquid as they swap."),
            (WallpaperTransitionStyle.Ripple, "Ripple", "A drop lands and its rings carry the new picture out."),
            (WallpaperTransitionStyle.Push, "Push", "The old picture slides away and the new one follows it in.")
        }),
        ("Break up", null, new[]
        {
            (WallpaperTransitionStyle.Glitch, "Glitch", "Bands jump sideways and the colors split."),
            (WallpaperTransitionStyle.ChromaticBloom, "Chromatic bloom", "The colors split apart and glow as the pictures swap."),
            (WallpaperTransitionStyle.MosaicTumble, "Mosaic tumble", "The camera flies over a wall of tiles and lands on the new picture."),
            (WallpaperTransitionStyle.FlyingShards, "Flying shards", "The old picture breaks and its shards fly away."),
            (WallpaperTransitionStyle.PixelWave, "Pixel wave", "A wave of big pixels crosses the screen.")
        }),
        ("Studio", null, new[]
        {
            (WallpaperTransitionStyle.PhotoCutout, "Photo cutout", "A scalloped frame shows the old picture in black and white, then the new one in color."),
            (WallpaperTransitionStyle.CropRelay, "Crop relay", "The screen splits, and a strip carries the new picture across."),
            (WallpaperTransitionStyle.PaperHeart, "Paper heart", "A paper heart rises, prints the new picture and opens to fill the screen."),
            (WallpaperTransitionStyle.SpinningSlats, "Spinning slats", "The picture splits into slats that turn over to the new one."),
            (WallpaperTransitionStyle.SunlitArcade, "Sunlit arcade", "The camera walks past a row of columns to the new picture.")
        })
    };

    // After Families, which it is made from: static fields are set in the order they are written.
    internal static readonly (WallpaperTransitionStyle Style, string Name, string About)[] Styles = Families.SelectMany(family => family.Styles).ToArray();

    private readonly SettingsStore _store;
    private readonly AppSettings _settings;
    private readonly TransitionPreview _preview;
    private readonly Dictionary<WallpaperTransitionStyle, Button> _buttons = new();
    private WallpaperTransitionStyle _style;
    /// <summary>The transitions chosen for every profile (under <see cref="Guid.Empty"/>) and for each profile that has its own.</summary>
    private readonly Dictionary<Guid, List<WallpaperTransitionStyle>> _sets = new();
    private Guid _for = Guid.Empty;
    private System.Windows.Controls.CheckBox? _several;
    private TextBlock? _chosen;
    private Button? _reset;
    private readonly List<(Expander Fold, WallpaperTransitionStyle[] Styles)> _folds = new();
    private readonly Func<IEnumerable<(Guid Id, string Name)>> _profiles;
    private TextBlock? _about;
    private Func<TransitionOptions>? _options;
    private readonly Func<IEnumerable<string>> _wallpapers;
    private static CancellationTokenSource? _downloading;

    /// <param name="pictures">Two pictures to show in the preview; fewer are made up.</param>
    /// <param name="wallpapers">Every wallpaper, to cut out once the model arrives.</param>
    /// <param name="profiles">The profiles that can keep transitions of their own.</param>
    public TransitionsPage(SettingsStore store, AppSettings settings, Func<IEnumerable<string>> pictures, Func<IEnumerable<string>>? wallpapers = null,
        Func<IEnumerable<(Guid Id, string Name)>>? profiles = null)
        : base("Transitions", "How one wallpaper gives way to the next, in slideshows and when profiles change.")
    {
        _store = store; _settings = settings;
        _profiles = profiles ?? Array.Empty<(Guid, string)>;
        _wallpapers = wallpapers ?? Array.Empty<string>;
        _preview = new TransitionPreview(pictures);
        Reload();
    }

    protected override AppSettings Load() => _settings;
    protected override void Store(AppSettings settings)
    {
        _store.Save(settings);
        var wasOn = SubjectModel.IsOn;
        SubjectModel.IsOn = settings.SubjectModelOn;
        if (!wasOn && settings.SubjectModelOn) SubjectModel.Warm(_wallpapers());
    }

    protected override void Build(AppSettings settings)
    {
        _buttons.Clear();
        _style = settings.WallpaperTransition;
        _sets.Clear();
        _sets[Guid.Empty] = settings.TransitionSet.Count > 0 ? settings.TransitionSet.ToList() : new() { settings.WallpaperTransition };
        var profiles = _profiles().ToArray();
        foreach (var (id, styles) in settings.ProfileTransitions)
            if (styles.Count > 0 && profiles.Any(profile => profile.Id == id)) _sets[id] = styles.ToList();
        if (!_sets.ContainsKey(_for)) _for = Guid.Empty;
        if (_preview.Parent is System.Windows.Controls.Panel before) before.Children.Remove(_preview);
        Tab("Style");
        // The preview and what to choose for sit side by side, and the second goes under the first in a narrow window.
        var top = new WrapPanel();
        var shown = new StackPanel { Width = 380, Margin = new Thickness(0, 0, 16, 8) };
        var side = new StackPanel { Width = 330, Margin = new Thickness(0, 0, 0, 8), VerticalAlignment = VerticalAlignment.Top };
        top.Children.Add(shown); top.Children.Add(side);
        Add(top);
        shown.Children.Add(_preview);
        Into(shown, () => _about = Hint(""));
        var choices = new[] { new Choice<Guid>(Guid.Empty, "Every profile") }
            .Concat(profiles.Select(profile => new Choice<Guid>(profile.Id, profile.Name.Length > 0 ? profile.Name : "Unnamed profile"))).ToArray();
        var target = new System.Windows.Controls.ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(choice => choice.Value == _for) ?? choices[0], Width = 180 };
        target.SelectionChanged += (_, _) =>
        {
            if (target.SelectedItem is not Choice<Guid> choice) return;
            _for = choice.Value;
            ShowStyle();
        };
        _reset = Press("Use every profile's", "TransitionsForEveryone", () =>
        {
            if (_for == Guid.Empty || !_sets.Remove(_for)) return;
            ShowStyle(); Changed();
        });
        _reset.ToolTip = "This profile stops keeping its own transitions and plays the ones chosen for every profile.";
        Into(side, () =>
        {
            Row("Choosing for", "TransitionsFor", target);
            _several = Switch("Pick several", "TransitionsSeveral", Mine.Count > 1, (_, _) => { });
            _several.ToolTip = "One of them plays each time, at random. Ctrl+click also adds or removes one.";
            _chosen = Hint("");
            _reset.Margin = new Thickness(0, 2, 0, 0);
            _reset.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            Add(_reset);
        });
        _folds.Clear();
        for (var index = 0; index < Families.Length; index++)
        {
            var family = Families[index];
            var styles = new WrapPanel();
            foreach (var item in family.Styles)
            {
                var button = Press(item.Name, "Transition" + item.Style, () => Choose(item.Style));
                button.ToolTip = item.About;
                _buttons[item.Style] = button; styles.Children.Add(button);
            }
            var fold = Folded($"{family.Name}  ·  {family.Styles.Length}", "Transitions" + family.Name.Replace(" ", "").Replace("-", ""), () => Add(styles));
            // The first group is open; the others open when they hold a transition that plays.
            fold.IsExpanded = index == 0;
            _folds.Add((fold, family.Styles.Select(item => item.Style).ToArray()));
        }
        Hint("All but Classic are drawn by the graphics card, and fade instead without a usable one. The longer ones take a few seconds whatever the length is set to.");
        OnSave(to =>
        {
            var everyone = _sets[Guid.Empty];
            to.WallpaperTransition = everyone[0];
            to.TransitionSet = everyone.Count > 1 ? everyone.ToList() : new();
            to.ProfileTransitions = _sets.Where(pair => pair.Key != Guid.Empty && pair.Value.Count > 0)
                .ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
            Engine.Gpu.GpuDevice.Warm(to.AllTransitions());
        });

        Tab("Options");
        var seconds = Slide("Length", "TransitionSeconds", .3, 6, .1, settings.TransitionSeconds, " s", (to, value) => to.TransitionSeconds = Math.Round(value, 1));
        var cell = Slide("Square size", "TransitionCell", 2, 48, 1, settings.TransitionCell, " px", (to, value) => to.TransitionCell = (int)Math.Round(value));
        Hint("Small squares look smooth, large ones look like pixels. Fade, Fade through color and Pixelate have none.");
        var angle = Slide("Direction", "TransitionAngle", 0, 345, 15, settings.TransitionAngle, "°", (to, value) => to.TransitionAngle = value);
        Hint("For Wipe and Blinds. 0° goes to the right, 90° goes down.");
        var dim = Slide("Dim the old wallpaper", "TransitionDim", 0, 90, 5, Math.Round(settings.TransitionDim * 100), "%", (to, value) => to.TransitionDim = value / 100);
        Hint("While the subject's outline is drawn, so that the line stands out. 0% leaves it as it is.");
        Heading("Glow");
        var glow = Switch("Squares glow as they change", "TransitionGlow", settings.TransitionGlow, (to, value) => to.TransitionGlow = value);
        var length = Slide("Glow length", "TransitionGlowLength", 1, 40, 1, Math.Round(settings.TransitionGlowLength * 100), "%", (to, value) => to.TransitionGlowLength = value / 100);
        var color = Color("Glow color", "TransitionGlowColor", settings.TransitionGlowColor, (to, value) => to.TransitionGlowColor = value, optional: true);
        Hint("Leave the color empty to take it from each picture.");
        _options = () => new TransitionOptions(_style, seconds.Value, (int)cell.Value, glow.IsChecked == true, color.Text.Trim(), length.Value / 100, angle.Value, dim.Value / 100);
        _preview.Options = () => _options();

        Tab("Subject");
        BuildModel();
        ShowStyle();
    }

    /// <summary>The optional BiRefNet model that finds subjects on busy pictures too.</summary>
    private void BuildModel()
    {
        Heading("Finding the subject");
        Hint("Automatic, Ink and tilt and Blueprint start from the wallpaper's subject. Without the model they guess it, or work without one.");
        var use = Switch("Cut out new wallpapers with BiRefNet", "SubjectModelOn", _settings.SubjectModelOn, (to, value) => to.SubjectModelOn = value);
        var useRow = (FrameworkElement)use.Parent;
        var state = Hint("");
        var bar = new System.Windows.Controls.ProgressBar { Height = 4, Maximum = 1, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8), MaxWidth = 420, HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        Add(bar);
        var buttons = new WrapPanel();
        Button? get = null, remove = null;
        void Show()
        {
            var pending = SubjectModel.Pending;
            useRow.Visibility = SubjectModel.IsInstalled ? Visibility.Visible : Visibility.Collapsed;
            state.Text = _downloading != null ? "Downloading the model…"
                : SubjectModel.IsInstalled && !SubjectModel.IsOn ? "BiRefNet is off: new wallpapers are not cut out, so it never wakes the graphics card. Wallpapers cut out already keep their outline. Turn it on to cut out the rest."
                : SubjectModel.IsInstalled ?"BiRefNet is installed. Each wallpaper is cut out once, in the background, the first time it is coming up; until then it gets the simple outline or colonies." + (pending > 0 ? $" {pending} waiting." : "")
                : $"Automatic only finds subjects on plain backgrounds. BiRefNet, a model that runs on this computer, finds them in busy pictures too. It is a {SubjectModel.ModelBytes / 1_000_000} MB download from rembg's releases on GitHub; nothing is sent anywhere.";
            get!.Visibility = SubjectModel.IsInstalled ? Visibility.Collapsed : Visibility.Visible;
            get.Content = _downloading != null ? "Cancel" : "Download BiRefNet";
            remove!.Visibility = SubjectModel.IsInstalled ? Visibility.Visible : Visibility.Collapsed;
        }
        get = Press("Download BiRefNet", "SubjectModelDownload", async () =>
        {
            if (_downloading != null) { _downloading.Cancel(); return; }
            using var cancel = _downloading = new CancellationTokenSource();
            bar.Visibility = Visibility.Visible; bar.Value = 0;
            Show();
            try
            {
                await SubjectModel.DownloadAsync(new Progress<double>(done => bar.Value = done), cancel.Token);
                SubjectModel.Warm(_wallpapers());
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Logger.Error("Downloading the subject model failed.", ex); Status = "The model could not be downloaded: " + ex.Message; }
            finally { _downloading = null; bar.Visibility = Visibility.Collapsed; Show(); }
        });
        remove = Press("Remove the model", "SubjectModelRemove", () =>
        {
            try { SubjectModel.Remove(); }
            catch (Exception ex) { Status = "The model could not be removed: " + ex.Message; }
            Show();
        });
        buttons.Children.Add(get); buttons.Children.Add(remove);
        Add(buttons);
        void Moved(int _) => Dispatcher.BeginInvoke(Show);
        SubjectModel.Progress += Moved;
        Unloaded += (_, _) => SubjectModel.Progress -= Moved;
        Show();
    }

    /// <summary>The transitions of the profile being chosen for, which until it has its own are every profile's.</summary>
    private List<WallpaperTransitionStyle> Mine => _sets.TryGetValue(_for, out var own) ? own : _sets[Guid.Empty];

    private void Choose(WallpaperTransitionStyle style)
    {
        _style = style;
        var several = _several?.IsChecked == true || System.Windows.Input.Keyboard.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control);
        // A profile's first change starts from every profile's transitions, so picking several adds to what it had.
        var mine = _sets.TryGetValue(_for, out var own) ? own : _sets[_for] = _sets[Guid.Empty].ToList();
        if (!several) { mine.Clear(); mine.Add(style); }
        else if (!mine.Remove(style)) mine.Add(style);
        else if (mine.Count == 0) mine.Add(style); // At least one always plays.
        if (mine.Count > 1 && _several != null) _several.IsChecked = true;
        ShowStyle(); Changed();
        _preview.Play();
    }

    private void ShowStyle()
    {
        var mine = Mine;
        foreach (var (style, button) in _buttons)
        {
            var picked = mine.Contains(style);
            if (picked) button.SetResourceReference(BackgroundProperty, "AccentSubtleBrush"); else button.ClearValue(BackgroundProperty);
            AutomationProperties.SetItemStatus(button, picked ? "Selected" : "");
        }
        if (_about != null) _about.Text = Styles.First(item => item.Style == _style).About;
        foreach (var (fold, styles) in _folds) if (styles.Any(mine.Contains)) fold.IsExpanded = true;
        if (_reset != null) _reset.Visibility = _for != Guid.Empty && _sets.ContainsKey(_for) ? Visibility.Visible : Visibility.Collapsed;
        if (_chosen != null)
        {
            var names = mine.Select(style => Styles.FirstOrDefault(item => item.Style == style).Name ?? style.ToString()).ToArray();
            var whose = _for == Guid.Empty ? "Every profile" : _sets.ContainsKey(_for) ? "This profile" : "This profile has none of its own, so it";
            _chosen.Text = names.Length == 1 ? $"{whose} plays {names[0]}." : $"{whose} plays one of {names.Length}: {string.Join(", ", names)}.";
        }
    }
}

/// <summary>Plays the transition in the page, with the same code that plays it on the desktop.</summary>
internal sealed class TransitionPreview : Grid
{
    private const int Width_ = 640, Height_ = 360;
    private readonly Func<IEnumerable<string>> _paths;
    private readonly WriteableBitmap _shown = new(Width_, Height_, 96, 96, PixelFormats.Bgr32, null);
    private readonly Stopwatch _clock = new();
    private TransitionPainter? _painter;
    private Bitmap[]? _pictures;
    private (byte[], System.Drawing.RectangleF)?[] _cutouts = Array.Empty<(byte[], System.Drawing.RectangleF)?>();
    private int _current;
    private double _length;
    private Task<(Bitmap[], (byte[], System.Drawing.RectangleF)?[])>? _reading;

    public Func<TransitionOptions> Options { get; set; } = () => WallpaperTransitionStyle.Automatic;
    public bool IsPlaying => _clock.IsRunning;

    public TransitionPreview(Func<IEnumerable<string>> paths)
    {
        _paths = paths;
        MaxWidth = 380; HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        var image = new Image { Source = _shown, Stretch = Stretch.Uniform };
        AutomationProperties.SetName(image, "Transition preview");
        var play = new Button { Content = "Play", HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10), Padding = new Thickness(14, 7, 14, 7) };
        AutomationProperties.SetAutomationId(play, "TransitionPlay");
        play.Click += (_, _) => Play();
        Children.Add(image); Children.Add(play);
        IsVisibleChanged += (_, _) => { if (IsVisible) Show(); else Stop(); };
        Unloaded += (_, _) => Release();
    }

    private async void Show()
    {
        try { if (await Prepare()) Paint(_pictures![_current]); }
        catch (Exception ex) { Logger.Error("The transition preview failed.", ex); }
    }

    private async Task<bool> Prepare()
    {
        if (_pictures != null) return true;
        if (_reading == null) { var paths = _paths().ToArray(); _reading = Task.Run(() => Read(paths)); }
        // Showing and playing may both wait for the same pictures.
        var reading = _reading;
        try { await reading; }
        catch { if (_reading == reading) _reading = null; throw; }
        if (_reading == reading) { _reading = null; (_pictures, _cutouts) = reading.Result; }
        return _pictures != null;
    }

    private static (Bitmap[], (byte[], System.Drawing.RectangleF)?[]) Read(IEnumerable<string> paths)
    {
        var pictures = new List<Bitmap>();
        var cutouts = new List<(byte[], System.Drawing.RectangleF)?>();
        foreach (var path in paths)
        {
            if (pictures.Count == 2) break;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var image = System.Drawing.Image.FromStream(stream, false, false);
                var place = WallpaperTransition.Place(image.Size, FitMode.Fill, new System.Drawing.Rectangle(0, 0, Width_, Height_), new System.Drawing.Rectangle(0, 0, Width_, Height_));
                var picture = new Bitmap(Width_, Height_, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                using (var graphics = System.Drawing.Graphics.FromImage(picture)) { graphics.InterpolationMode = InterpolationMode.HighQualityBicubic; graphics.DrawImage(image, place); }
                pictures.Add(picture);
                cutouts.Add(SubjectModel.Cached(path) is { } map
                    ? (map, new System.Drawing.RectangleF(place.X / (float)Width_, place.Y / (float)Height_, place.Width / (float)Width_, place.Height / (float)Height_)) : null);
            }
            catch (Exception ex) { Logger.Warn("A picture could not be used for the transition preview: " + ex.Message); }
        }
        var colors = new[] { (0x1B2B3A, 0x79D5C8), (0x3A1B2B, 0xFFA58C) };
        while (pictures.Count < 2)
        {
            var (from, to) = colors[pictures.Count];
            var picture = new Bitmap(Width_, Height_, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var graphics = System.Drawing.Graphics.FromImage(picture))
            using (var brush = new System.Drawing.Drawing2D.LinearGradientBrush(new System.Drawing.Rectangle(0, 0, Width_, Height_), System.Drawing.Color.FromArgb(255 << 24 | from), System.Drawing.Color.FromArgb(255 << 24 | to), 60f))
                graphics.FillRectangle(brush, 0, 0, Width_, Height_);
            pictures.Add(picture);
            cutouts.Add(null);
        }
        return (pictures.ToArray(), cutouts.ToArray());
    }

    private void Paint(Bitmap picture)
    {
        var data = picture.LockBits(new System.Drawing.Rectangle(0, 0, Width_, Height_), ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
        _shown.WritePixels(new Int32Rect(0, 0, Width_, Height_), data.Scan0, data.Stride * Height_, data.Stride);
        picture.UnlockBits(data);
    }

    internal async void Play()
    {
        try
        {
            if (!await Prepare() || _pictures == null) return;
            Stop();
            var options = Options();
            Paint(_pictures[_current]);
            _current = 1 - _current;
            var next = _pictures[_current];
            if (options.Style == WallpaperTransitionStyle.None) { Paint(next); return; }
            // The squares keep their proportion to the screen.
            options = TransitionField.Timed(options with { Style = TransitionField.Resolve(options.Style, Random.Shared), Cell = Math.Max(1, (int)Math.Round(options.Cell * Width_ / SystemParameters.PrimaryScreenWidth)) });
            var plan = WallpaperTransition.Plan(next, options, Random.Shared, _cutouts.ElementAtOrDefault(_current), _pictures[1 - _current]);
            _length = options.Seconds * (plan.Field?.Lines.Count > 0 ? 1100 : 1000);
            _painter = new TransitionPainter(_shown.BackBuffer, Width_, Height_);
            _painter.Begin(next, plan.Field, plan.Glow, plan.Line, plan.Options);
            _clock.Restart();
            CompositionTarget.Rendering += Frame;
        }
        catch (Exception ex) { Logger.Error("The transition preview failed.", ex); Stop(); }
    }

    private void Frame(object? sender, EventArgs e)
    {
        if (_painter == null) return;
        var progress = (float)Math.Min(1, _clock.Elapsed.TotalMilliseconds / _length);
        _shown.Lock();
        var dirty = _painter.Draw(progress);
        if (!dirty.IsEmpty) _shown.AddDirtyRect(new Int32Rect(dirty.X, dirty.Y, dirty.Width, dirty.Height));
        _shown.Unlock();
        if (progress >= 1) Stop();
    }

    private void Stop()
    {
        CompositionTarget.Rendering -= Frame;
        _clock.Reset();
        _painter?.Dispose(); _painter = null;
    }

    private void Release()
    {
        Stop();
        if (_pictures != null) foreach (var picture in _pictures) picture.Dispose();
        _pictures = null; _reading = null;
    }
}
