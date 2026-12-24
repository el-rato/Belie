using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using Button = System.Windows.Controls.Button;
using Image = System.Windows.Controls.Image;

namespace WallpaperProfiles.UI;

/// <summary>
/// Ready-made looks for the open module, each a picture of it on this bar, and its config file, which has everything that
/// can be changed. Choosing a look writes it into that file, so there is only one place to look.
/// </summary>
internal sealed partial class TopBarPage
{
    private readonly DispatcherTimer _configWatch = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly Queue<Action> _lookPictures = new(), _barPictures = new();
    private bool _drawingModuleLooks;
    /// <summary>The bar's settings as the open module has them; some of what it can do is kept there.</summary>
    private TopBarSettings _editedSettings = new();
    /// <summary>Brings the editor in line after a look was chosen or the file was changed.</summary>
    private Action _moduleFollowed = () => { };

    private void StartModuleLooks()
    {
        _configWatch.Tick += (_, _) => FollowConfig();
        IsVisibleChanged += (_, _) => { if (IsVisible) { FollowConfig(); _configWatch.Start(); DrawModuleLooks(); } else _configWatch.Stop(); };
    }

    private void LookSettings(BarModule module, TopBarSettings settings)
    {
        _editedSettings = settings;
        _moduleFollowed = _lookPictures.Clear + _moduleFollowed;
        _moduleFollowed += LookCards("Ready-made looks", "ModuleLook", BarModuleLook.For(module.Kind), BarModuleLook.Keys(module.Kind), module, settings, 190, 56, _lookPictures,
            use => Change(module, settings, use), look => BarPreview.RenderModule(_shown, module.Copy(), look, _wallpaperColors, _wallpaper));
        _moduleFollowed += ConfigFile("ModuleConfig",
            "Everything this module can show and do is in a file of its own: sizes in px, colors, font, spacing, what it shows and what clicks do, each with a line on what it means. The bar follows when you save it.",
            () => PrepareConfig(module), () => module.ConfigText == null ? new() : BarModuleConfig.Problems(module.ConfigText, module.Kind, Palette()));
        _moduleFollowed += DrawModuleLooks;
        _moduleFollowed();
    }

    /// <summary>The bar's settings as the Style tab has them.</summary>
    private TopBarSettings _barSettings = new();
    /// <summary>Brings the Style tab in line after a look was chosen or the bar's file was changed.</summary>
    private Action _barFollowed = () => { };

    private void BarLooks(TopBarSettings settings)
    {
        _barSettings = settings;
        _barFollowed = _barPictures.Clear;
        Hint("Pick a shape, a text and colors: each leaves the others as they are.");
        foreach (var (title, looks) in BarConfig.Looks)
        {
            var keys = BarModuleLook.Chosen(looks, BarConfig.Keys);
            _barFollowed += LookCards(title, "Bar" + title, looks, keys, BarConfig.NoModule, settings, 226, 50, _barPictures, ChangeBar,
                look => BarPreview.RenderBar(_shown, look, keys, _wallpaperColors, _wallpaper));
        }
        _barFollowed += ConfigFile("BarConfig",
            "Everything about the bar as a whole is in one file: where it is, whether it hides, height, margins and other sizes in px, font, colors, and a style for its left, center and right part. Each line says what it means. The bar follows when you save it.",
            PrepareBarConfig, () => _barSettings.ConfigText == null ? new() : BarConfig.Problems(_barSettings.ConfigText, Palette()));
        _barFollowed += DrawModuleLooks;
        _barFollowed();
    }

    /// <summary>Looks as pictures to click, with a look of one's own beside them. Gives what brings them in line with the settings.</summary>
    private Action LookCards(string heading, string id, IReadOnlyList<BarModuleLook> looks, IReadOnlyList<BarModuleConfig.Key> keys, BarModule module, TopBarSettings settings,
        double width, double height, Queue<Action> pictures, Action<Action> change, Func<BarModuleLook, ImageSource> draw)
    {
        Heading(heading);
        var cards = new WrapPanel();
        Add(cards);
        // Something of one's own is a choice too, and stays one while trying the others.
        BarModuleLook? own = null;
        var buttons = new List<(Button Card, Image Picture, BarModuleLook Look)>();
        void Card(BarModuleLook look, string name)
        {
            var picture = new Image { Stretch = Stretch.Uniform, Width = width, Height = height };
            var face = new StackPanel();
            face.Children.Add(new Border { Child = picture, CornerRadius = new CornerRadius(6), ClipToBounds = true });
            face.Children.Add(new TextBlock { Text = look.Name, FontSize = 12, HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
            var card = Press("", id + name, () => change(() => look.ApplyTo(keys, module, settings)));
            card.Content = face; card.Padding = new Thickness(6, 6, 6, 8); card.BorderThickness = new Thickness(1.5);
            AutomationProperties.SetName(card, heading + ": " + look.Name);
            buttons.Add((card, picture, look));
            cards.Children.Add(card);
        }
        void Build()
        {
            cards.Children.Clear(); buttons.Clear();
            if (own != null) Card(own, "Yours");
            foreach (var look in looks) Card(look, look.Name.Replace(" ", ""));
        }
        Build();
        return () =>
        {
            if (!looks.Any(look => look.IsOn(keys, module, settings)) && own?.IsOn(keys, module, settings) != true) { own = BarModuleLook.Of("Yours", keys, module, settings); Build(); }
            foreach (var (card, picture, look) in buttons)
            {
                var on = look.IsOn(keys, module, settings);
                card.SetResourceReference(BackgroundProperty, on ? "AccentSubtleBrush" : "CardHoverBrush");
                card.SetResourceReference(BorderBrushProperty, on ? "AccentBrush" : "CardEdgeBrush");
                card.SetResourceReference(ForegroundProperty, on ? "AccentTextBrush" : "TextPrimaryBrush");
                AutomationProperties.SetItemStatus(card, on ? "Chosen" : "");
                pictures.Enqueue(() => picture.Source = draw(look));
            }
        };
    }

    /// <summary>The way to a config file, and what in it is not understood. Gives what brings that up to date.</summary>
    private Action ConfigFile(string id, string about, Func<string?> prepare, Func<List<string>> check)
    {
        Heading("Config file");
        Hint(about);
        var problems = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
        problems.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        AutomationProperties.SetAutomationId(problems, id + "Problems");
        AutomationProperties.SetLiveSetting(problems, AutomationLiveSetting.Polite);
        ActionButton("Open the config file", id + "Open", () =>
        {
            if (prepare() is not { } path) return;
            try { using var editor = Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path }, UseShellExecute = false }); }
            catch (Exception ex) { Status = "The config file could not be opened: " + ex.Message; }
        });
        Add(problems);
        return () =>
        {
            var found = check();
            problems.Text = string.Join("\n", found.Take(6)) + (found.Count > 6 ? $"\nand {found.Count - 6} more" : "");
            problems.Visibility = found.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        };
    }

    /// <summary>What is stored now, which another page or an editor may have changed.</summary>
    private void ReadBar()
    {
        var stored = Load();
        foreach (var key in BarConfig.Keys) key.Set(BarConfig.NoModule, _barSettings, BarModuleConfig.Now(key, BarConfig.NoModule, stored));
        _barSettings.ConfigText = stored.ConfigText;
    }

    /// <summary>Changes the bar by way of its file, which is made if there is none.</summary>
    private void ChangeBar(Action change)
    {
        ReadBar();
        change();
        try { Bar.WriteConfig(_barSettings); SaveNow(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status = "The config file could not be saved: " + ex.Message; }
        ReadBar();
        _barFollowed();
    }

    internal string? PrepareBarConfig()
    {
        ChangeBar(() => { });
        return _barSettings.ConfigText != null ? Bar.ConfigPath(BarConfig.FileName) : null;
    }

    /// <summary>Changes the module by way of its file, which it is given if it has none.</summary>
    private void Change(BarModule module, TopBarSettings settings, Action change)
    {
        // What was written in the file since is read first, so it is not undone.
        Bar.ReadConfig(module, settings);
        var before = module.Copy();
        change();
        var fresh = module.Config.Length == 0;
        if (SaveConfig(module, settings)) { if (fresh) SaveNow(); else Changed(); }
        else
        {
            // Everything goes back to what it was: the file is the only place where all of it is kept.
            if (fresh) module.Config = "";
            foreach (var key in BarModuleConfig.Keys(module.Kind)) key.Set(module, settings, BarModuleConfig.Now(key, before, _shown));
        }
        _moduleFollowed();
    }

    private bool SaveConfig(BarModule module, TopBarSettings settings)
    {
        try
        {
            var taken = _modules.SelectMany(list => list).Where(other => other != module).Select(other => other.Config).ToHashSet();
            Bar.WriteConfig(module, settings, NameOf(module.Kind), taken);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status = "The config file could not be saved: " + ex.Message; return false; }
    }

    /// <summary>Makes the module's file if it has none yet, and gives its path.</summary>
    internal string? PrepareConfig(BarModule module)
    {
        Change(module, _editedSettings, () => { });
        return module.Config.Length > 0 ? Bar.ConfigPath(module.Config) : null;
    }

    /// <summary>Shows what was written in the file with an editor.</summary>
    internal void FollowConfig()
    {
        if (Bar.LoadConfig() is { } own && own != _barSettings.ConfigText) { ReadBar(); _barFollowed(); }
        if (_edited is not { } module) return;
        if (Bar.LoadConfig(module) is not { } text || text == module.ConfigText) return;
        var name = module.Text;
        Bar.ReadConfig(module, _editedSettings);
        if (module.Text != name) ShowModules();
        _moduleFollowed();
    }

    /// <summary>One picture at a time, so opening a module stays quick.</summary>
    private async void DrawModuleLooks()
    {
        if (_drawingModuleLooks || !IsVisible) return;
        _drawingModuleLooks = true;
        try
        {
            await ReadWallpaper();
            do await Dispatcher.Yield(DispatcherPriority.Background); while (IsVisible && DrawNextModuleLook());
        }
        finally { _drawingModuleLooks = false; }
    }

    internal bool DrawNextModuleLook()
    {
        if (!_lookPictures.TryDequeue(out var next) && !_barPictures.TryDequeue(out next)) return false;
        try { next(); }
        catch (Exception ex) { Logger.Error("A look could not be drawn.", ex); }
        return true;
    }
}
