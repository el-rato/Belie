using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Persistence;
using WallpaperProfiles.Models;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using ListBox = System.Windows.Controls.ListBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using Control = System.Windows.Controls.Control;
using ComboBox = System.Windows.Controls.ComboBox;

namespace WallpaperProfiles.UI;

internal sealed partial class DesktopCanvasView
{
    private readonly StackPanel _workspaceActions = new();
    private Grid _workspaceBody = null!;
    private bool _compactWorkspace;
    private (bool Compact, bool Editing)? _workspaceLayout;

    private FrameworkElement BuildWorkspace()
    {
        var workspace = new Grid { Margin = new Thickness(28, 20, 28, 18) };
        workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        workspace.RowDefinitions.Add(new RowDefinition());
        workspace.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var headerFrame = new Border { Style = (Style)FindResource("WorkspaceBanner"), Margin = new Thickness(0, 0, 0, 16) };
        var header = new Grid(); headerFrame.Child = header;
        header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var heading = new StackPanel();
        heading.Children.Add(new TextBlock { Text = "Widgets", Style = (Style)FindResource("WorkspaceHeading") });
        _status.Margin = new Thickness(0, 3, 0, 0); _status.FontSize = 12; _status.FontFamily = (System.Windows.Media.FontFamily)FindResource("MonoFont");
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush"); heading.Children.Add(_status);

        var quickAdd = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        foreach (var kind in new[] { DesktopWidgetKind.Clock, DesktopWidgetKind.Visualizer, DesktopWidgetKind.NowPlaying })
        {
            var captured = kind;
            var quick = ActionButton("+ " + (kind == DesktopWidgetKind.NowPlaying ? "Now playing" : kind.ToString()), "QuickAdd" + kind + "Button", () => Add(captured));
            quick.Padding = new Thickness(12, 9, 12, 9); quick.FontSize = 12;
            quick.SetResourceReference(Control.BackgroundProperty, "SurfaceRaisedBrush");
            var glyph = WidgetGlyph(kind);
            var quickContent = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            var icon = new TextBlock { Text = glyph, FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"), FontSize = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            quickContent.Children.Add(icon);
            quickContent.Children.Add(new TextBlock { Text = kind == DesktopWidgetKind.NowPlaying ? "Now playing" : kind.ToString(), VerticalAlignment = VerticalAlignment.Center });
            quick.Content = quickContent;
            quickAdd.Children.Add(quick);
        }
        header.Children.Add(heading);
        var add = ActionButton("+  Add widget", "AddWidgetButton", () => _addPopup.IsOpen = !_addPopup.IsOpen);
        add.SetResourceReference(StyleProperty, "AccentPillButton"); add.VerticalAlignment = VerticalAlignment.Center; add.Margin = new Thickness(0);
        add.Padding = new Thickness(16, 8, 16, 8); add.FontSize = 13;
        var headerActions = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var more = new Button { Content = "\uE712", Margin = new Thickness(0, 0, 8, 0) };
        RegisterName("WidgetActionsButton", more);
        more.SetResourceReference(StyleProperty, "PillButton");
        more.FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"); more.Width = 36; more.Height = 34; more.Padding = new Thickness(0);
        more.ToolTip = "Widget actions";
        System.Windows.Automation.AutomationProperties.SetName(more, "Widget actions");
        var menu = new System.Windows.Controls.Primitives.Popup { PlacementTarget = more, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            StaysOpen = false, AllowsTransparency = true };
        var menuFrame = new Border { Child = _workspaceActions, Width = 288, Padding = new Thickness(8), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Margin = new Thickness(0, 6, 0, 0) };
        menuFrame.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush"); menuFrame.SetResourceReference(Border.BorderBrushProperty, "CardEdgeBrush");
        menu.Child = menuFrame; workspace.Children.Add(menu);
        more.Click += (_, _) => menu.IsOpen = !menu.IsOpen;
        menu.Opened += (_, _) => _workspaceActions.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
        _workspaceActions.PreviewKeyDown += (_, e) => { if (e.Key != System.Windows.Input.Key.Escape) return; menu.IsOpen = false; more.Focus(); e.Handled = true; };
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(_workspaceActions, System.Windows.Input.KeyboardNavigationMode.Cycle);
        _workspaceActions.AddHandler(Button.ClickEvent, new RoutedEventHandler((_, _) => menu.IsOpen = false));
        _workspaceActions.Children.Add(ActionButton("Widget gallery", "OpenStyleCatalogueButton", () => OpenCatalogue(false)));
        _workspaceActions.Children.Add(new TextBlock { Text = "Quick add", FontSize = 12, Margin = new Thickness(8) });
        quickAdd.Margin = new Thickness(0, 0, 0, 8); _workspaceActions.Children.Add(quickAdd);
        headerActions.Children.Add(more); headerActions.Children.Add(add);
        Grid.SetColumn(headerActions, 1); header.Children.Add(headerActions); workspace.Children.Add(headerFrame);
        _addPopup.PlacementTarget = add; _addPopup.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        var picker = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        foreach (var kind in Enum.GetValues<DesktopWidgetKind>())
        {
            var captured = kind;
            var label = KindName(kind);
            var choice = ActionButton(label, "Add" + kind + "Button", () => { _addPopup.IsOpen = false; Add(captured); });
            var choiceContent = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            choiceContent.Children.Add(new TextBlock { Text = WidgetGlyph(kind), FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
            choiceContent.Children.Add(new TextBlock { Text = label, FontSize = 14 });
            choice.Content = choiceContent; choice.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left;
            choice.Margin = new Thickness(0, 2, 0, 2); choice.BorderThickness = new Thickness(0); choice.MinWidth = 170; picker.Children.Add(choice);
        }
        var browse = ActionButton("Browse the gallery", "BrowseGalleryButton", () => { _addPopup.IsOpen = false; OpenCatalogue(false); });
        browse.SetResourceReference(StyleProperty, "AccentPillButton"); browse.Margin = new Thickness(0, 0, 0, 8); browse.Padding = new Thickness(12, 8, 12, 8);
        var pickerStack = new StackPanel(); pickerStack.Children.Add(browse); pickerStack.Children.Add(picker);
        var pickerFrame = new Border { Child = pickerStack, CornerRadius = new CornerRadius(14), Padding = new Thickness(8), BorderThickness = new Thickness(1), Margin = new Thickness(0, 6, 0, 0) };
        pickerFrame.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush"); pickerFrame.SetResourceReference(Border.BorderBrushProperty, "CardEdgeBrush");
        _addPopup.Child = pickerFrame; workspace.Children.Add(_addPopup); RegisterName("WidgetTypePicker", _addPopup);

        var body = _workspaceBody = new Grid();
        body.RowDefinitions.Add(new RowDefinition()); body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Grid.SetRow(body, 2); workspace.Children.Add(body);
        body.ColumnDefinitions.Add(_galleryColumn); body.ColumnDefinitions.Add(_editorColumn);
        var gallery = _galleryFrame; gallery.Margin = new Thickness(0, 0, 16, 0); body.Children.Add(gallery);
        var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var actions = new WrapPanel { MaxWidth = 270 };
        _showAll = ActionButton("Show widgets", "ShowWidgetsButton", ShowWidgets); _hideAll = ActionButton("Hide widgets", "HideWidgetsButton", HideWidgets);
        actions.Children.Add(_showAll); actions.Children.Add(_hideAll);
        var find = ActionButton("Find widgets", "FindWidgetsButton", FindWidgets); find.ToolTip = "Bring widgets into view"; find.FontSize = 12; find.Padding = new Thickness(8, 2, 8, 2); actions.Children.Add(find);
        foreach (Button action in actions.Children.Cast<Button>().ToArray()) { actions.Children.Remove(action); _workspaceActions.Children.Add(action); }
        DockPanel.SetDock(_scopeFilter, Dock.Left); toolbar.Children.Add(_scopeFilter);
        var studioToolbar = new WrapPanel();
        toolbar.Margin = new Thickness(0, 0, 16, 8);
        studioToolbar.Children.Add(toolbar); studioToolbar.Children.Add(BuildCanvasToolbar());
        Grid.SetRow(studioToolbar, 1); workspace.Children.Add(studioToolbar);
        var galleryArea = new Grid(); gallery.Children.Add(galleryArea);
        _list.Background = System.Windows.Media.Brushes.Transparent; _list.BorderThickness = new Thickness(0); _list.Padding = new Thickness(0);
        _list.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(StackPanel)));
        _list.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch;
        _list.ItemContainerStyle = GalleryItemStyle(); _list.DisplayMemberPath = ""; _list.ItemTemplate = GalleryCardTemplate(); galleryArea.Children.Add(_list);
        _empty.Text = "Drop a file, link or note"; _empty.FontSize = 14; _empty.TextAlignment = TextAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center; _empty.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        _empty.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush"); _empty.IsHitTestVisible = false; galleryArea.Children.Add(_empty);

        _overviewFrame.CornerRadius = new CornerRadius(18); _overviewFrame.Padding = new Thickness(0);
        _overviewFrame.BorderThickness = new Thickness(1); RoundedClip.SetRadius(_overviewFrame, 18);
        _overviewFrame.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x0B, 0x0E, 0x0C));
        _overviewFrame.SetResourceReference(Border.BorderBrushProperty, "CardEdgeBrush");
        var overview = new Grid(); _overviewFrame.Child = overview;
        var desktopPreview = new Viewbox { Child = _desktopOverview, Stretch = Stretch.Uniform };
        overview.Children.Add(desktopPreview);
        _overviewCaption.FontSize = 12; _overviewCaption.TextTrimming = TextTrimming.CharacterEllipsis;
        _overviewCaption.Foreground = System.Windows.Media.Brushes.White;
        var overviewHeading = new StackPanel();
        overviewHeading.Children.Add(new TextBlock { Text = "Desktop preview", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = System.Windows.Media.Brushes.White });
        overviewHeading.Children.Add(_overviewCaption);
        var previewLabel = new Border { Child = overviewHeading, Style = (Style)FindResource("PreviewOverlay"), VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Margin = new Thickness(14), Padding = new Thickness(12, 8, 12, 8), IsHitTestVisible = false };
        overview.Children.Add(previewLabel);
        var overviewHint = new TextBlock { Text = "Drag to arrange · Save to keep", FontSize = 12 };
        overviewHint.Foreground = System.Windows.Media.Brushes.White;
        overview.Children.Add(new Border { Child = overviewHint, Style = (Style)FindResource("PreviewOverlay"), VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(14), IsHitTestVisible = false });
        overview.ToolTip = "Drag widgets to arrange them. Save to keep your composition. Each wallpaper restores its saved layout when it plays.";
        Grid.SetColumn(_overviewFrame, 1); body.Children.Add(_overviewFrame);

        _editorFrame.SetResourceReference(StyleProperty, "GlassCard"); _editorFrame.CornerRadius = new CornerRadius(16); _editorFrame.Padding = new Thickness(18, 16, 18, 16);
        _editorFrame.Margin = new Thickness(0, 0, 14, 0); body.Children.Add(_editorFrame);
        var editor = new Grid(); _editorFrame.Child = editor;
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) editor.RowDefinitions.Add(new RowDefinition { Height = height });
        var editorHeader = new DockPanel(); _kindLabel.Margin = new Thickness(0); _kindLabel.VerticalAlignment = VerticalAlignment.Center;
        var close = ActionButton("Close", "CloseWidgetEditorButton", CloseEditor); close.ToolTip = "Close editor"; close.SetResourceReference(StyleProperty, "PillButton"); close.Margin = new Thickness(0);
        DockPanel.SetDock(close, Dock.Right); editorHeader.Children.Add(close); editorHeader.Children.Add(_kindLabel); editor.Children.Add(editorHeader);
        // The widget itself, on a dark stage.
        var stage = new Border { Child = _preview, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 12, 0, 12), Padding = new Thickness(8),
            Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x66, 0, 0, 0)) };
        _preview.Margin = new Thickness(0); stage.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = _preview });
        Grid.SetRow(stage, 1); editor.Children.Add(stage);
        var tabs = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        var tabTrack = new Border { Child = tabs, CornerRadius = new CornerRadius(17), Padding = new Thickness(3), Margin = new Thickness(0, 0, 0, 12), BorderThickness = new Thickness(1) };
        tabTrack.SetResourceReference(Border.BackgroundProperty, "CardBrush"); tabTrack.SetResourceReference(Border.BorderBrushProperty, "CardEdgeBrush");
        foreach (var (label, index) in new[] { ("Content", 0), ("Style", 1), ("Layout", 2) })
        {
            var tab = ActionButton(label, "Widget" + label + "Tab", () => SetEditorTab(index)); tab.SetResourceReference(StyleProperty, "NavPill");
            tab.Margin = new Thickness(0); tab.Padding = new Thickness(8, 6, 8, 6); _tabButtons.Add(tab); tabs.Children.Add(tab);
        }
        Grid.SetRow(tabTrack, 2); editor.Children.Add(tabTrack);
        _fields.Children.Add(_contentPage); _fields.Children.Add(_stylePage); _fields.Children.Add(_layoutPage);
        Field(_contentPage, "Title · optional", _title);
        Field(_contentPage, "Show on", _profile);
        _contentLabel.Margin = new Thickness(0, 12, 0, 6); _contentPage.Children.Add(_contentLabel); _contentPage.Children.Add(_content); _contentPage.Children.Add(_browse);
        Field(_linkFields, "Description · optional", _linkDescription); Field(_linkFields, "LeetCode username", _leetCodeUser);
        _linkFields.Children.Add(ActionButton("Refresh details", "RefreshLinkButton", RefreshLink)); _contentPage.Children.Add(_linkFields);
        _musicFields.Children.Add(new TextBlock { Text = "Song details and controls use music players such as Spotify, Apple Music, and TIDAL. The audio spectrum reacts to all desktop audio. Drag the song text or spectrum to move the widget.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), FontSize = 12 });
        Field(_musicFields, "Player layout", _musicLayout);
        foreach (var option in new[] { _albumArt, _playbackControls, _playbackProgress, _audioVisualizer, _artColors, _artBackdrop }) { option.Margin = new Thickness(0, 10, 0, 0); _musicFields.Children.Add(option); }
        _contentPage.Children.Add(_musicFields);
        Field(_systemFields, "Design", _systemSkin);
        foreach (var (_, box) in _metrics) { box.Margin = new Thickness(0, 10, 0, 0); _systemFields.Children.Add(box); }
        _contentPage.Children.Add(_systemFields);
        Field(_weatherFields, "Design", _weatherSkin);
        _fahrenheit.Margin = new Thickness(0, 10, 0, 0); _weatherFields.Children.Add(_fahrenheit);
        _weatherFields.Children.Add(new TextBlock { Text = "Belie sends the place name to open-meteo.com to look up its weather. Leave it empty for where you are: Belie asks once before it uses your location.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), FontSize = 12 });
        _contentPage.Children.Add(_weatherFields);
        Field(_timerFields, "Focus minutes", _timerMinutes); Field(_timerFields, "Break minutes", _timerBreak);
        _contentPage.Children.Add(_timerFields);
        ColorField("Accent", _musicAccent, _accentFields); _contentPage.Children.Add(_accentFields);
        _clockFields.Children.Add(new TextBlock { Text = "Choose a clock design in Style. Pair it with any visualizer, or add a visualizer as a separate widget.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), FontSize = 12 });
        foreach (var (name, option) in new[] { ("Clock24Hour", _clock24Hour), ("ClockGreeting", _clockGreeting), ("ClockVisualizer", _clockVisualizer) })
        {
            option.Margin = new Thickness(0, 10, 0, 0); _clockFields.Children.Add(option); RegisterName(name, option);
            System.Windows.Automation.AutomationProperties.SetName(option, option.Content.ToString());
        }
        _contentPage.Children.Add(_clockFields);
        BuildSkinControls();
        Field(_targetFields, "Date", _date); Field(_targetFields, "Time · HH:mm", _time); _contentPage.Children.Add(_targetFields);
        var presets = new WrapPanel();
        foreach (var name in new[] { "Rainmeter", "Glass", "Paper", "Minimal", "Gothic", "Cathedral", "Crimson", "Parchment", "Royal", "Neon", "Terminal" })
        {
            var preset = name; var chip = ActionButton(preset, "Style" + preset + "Button", () => ApplyStyle(preset)); chip.SetResourceReference(StyleProperty, "PillButton"); chip.Margin = new Thickness(0, 0, 6, 6); chip.FontWeight = FontWeights.Normal; presets.Children.Add(chip);
        }
        _stylePage.Children.Add(presets); _glassEffect.Content = "Glass finish"; _stylePage.Children.Add(_glassEffect);
        Field(_stylePage, "Font", _font); Field(_stylePage, "Text size", _fontSize); Field(_stylePage, "Alignment", _alignment);
        var emphasis = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        _bold.Content = "Bold"; _italic.Content = "Italic"; _italic.Margin = new Thickness(16, 0, 0, 0); emphasis.Children.Add(_bold); emphasis.Children.Add(_italic); _stylePage.Children.Add(emphasis);
        ColorField("Text", _textColor, _stylePage); ColorField("Background", _backgroundColor, _stylePage); ColorField("Border", _borderColor, _stylePage);
        Field(_stylePage, "Border width", _borderWidth); Field(_stylePage, "Opacity", _opacity); Field(_stylePage, "Corners", _radius);
        foreach (var option in new[] { _showHeader, _showBorder, _showBackground }) { option.Margin = new Thickness(0, 8, 0, 0); _stylePage.Children.Add(option); }
        _positionStatus.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush"); _layoutPage.Children.Add(_positionStatus);
        RegisterName("WidgetPositionStatus", _positionStatus);
        Field(_layoutPage, "Position X", _positionX); Field(_layoutPage, "Position Y", _positionY);
        _resetPosition.Margin = new Thickness(0, 10, 0, 0); _resetPosition.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        _layoutPage.Children.Add(_resetPosition);
        Field(_layoutPage, "Width", _width); Field(_layoutPage, "Height", _height); Field(_layoutPage, "Image fit", _imageFit);
        _layoutPage.Children.Add(_enabled); _layoutPage.Children.Add(_locked);
        _editorScroll.Content = _fields; Grid.SetRow(_editorScroll, 3); editor.Children.Add(_editorScroll); RegisterName("WidgetEditorScroll", _editorScroll);
        var footer = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition()); footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _save = ActionButton("Create", "SaveWidgetButton", Save); _save.SetResourceReference(StyleProperty, "AccentPillButton");
        _save.Padding = new Thickness(16, 8, 16, 8); _save.FontSize = 13; footer.Children.Add(_save);
        _duplicate.Content = "Duplicate"; _duplicate.ToolTip = "Duplicate widget"; _duplicate.SetResourceReference(StyleProperty, "PillButton"); _duplicate.Padding = new Thickness(12, 8, 12, 8); _duplicate.Margin = new Thickness(0, 0, 6, 0);
        _duplicate.Click += (_, _) => Run(Duplicate); Grid.SetColumn(_duplicate, 1); footer.Children.Add(_duplicate); RegisterName("DuplicateWidgetButton", _duplicate);
        _delete.Content = "Delete"; _delete.SetResourceReference(StyleProperty, "PillButton"); _delete.SetResourceReference(Control.ForegroundProperty, "DangerBrush"); _delete.ToolTip = "Delete widget"; _delete.Padding = new Thickness(12, 8, 12, 8); _delete.Margin = new Thickness(0);
        _delete.Click += (_, _) => Run(Delete); Grid.SetColumn(_delete, 2); footer.Children.Add(_delete); RegisterName("DeleteWidgetButton", _delete);
        Grid.SetRow(footer, 4); editor.Children.Add(footer);
        _message.Margin = new Thickness(0, 10, 0, 0); Grid.SetRow(_message, 3); workspace.Children.Add(_message);
        _addPopup.Opened += (_, _) => picker.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(picker, System.Windows.Input.KeyboardNavigationMode.Cycle);
        picker.PreviewKeyDown += (_, e) => { if (e.Key != System.Windows.Input.Key.Escape) return; _addPopup.IsOpen = false; add.Focus(); e.Handled = true; };
        SizeChanged += (_, _) => UpdateWorkspaceLayout();
        SetEditorTab(0); SetEditorVisible(false); return workspace;
    }

    private void SetEditorTab(int index)
    {
        var pages = new[] { _contentPage, _stylePage, _layoutPage };
        for (var i = 0; i < pages.Length; i++)
        {
            pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
            _tabButtons[i].Tag = i == index ? "Selected" : null;
        }
        _editorScroll.ScrollToTop();
    }
    private void SetEditorVisible(bool visible)
    {
        _editorFrame.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _overviewFrame.Visibility = Visibility.Visible;
        _galleryFrame.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        UpdateWorkspaceLayout();
    }
    private void CloseEditor()
    {
        if (!TryLeaveDraft()) return;
        _loading = true; _selected = null; _list.SelectedItem = null; _loading = false; _fields.Visibility = Visibility.Collapsed; SetEditorVisible(false);
        _preview.Child = null; _previewWindow?.Close(); _previewWindow = null;
        _save.IsEnabled = _delete.IsEnabled = _duplicate.IsEnabled = false;
        RefreshOverview(_store.Load());
    }

    private void UpdateWorkspaceLayout()
    {
        if (_workspaceBody == null) return;
        _compactWorkspace = ActualWidth < 800;
        var editing = _editorFrame.Visibility == Visibility.Visible;
        if (_workspaceLayout == (_compactWorkspace, editing)) return;
        _workspaceLayout = (_compactWorkspace, editing);
        var list = editing ? (FrameworkElement)_editorFrame : _galleryFrame;
        _galleryColumn.Width = _compactWorkspace ? new GridLength(1, GridUnitType.Star) : new GridLength(editing ? 360 : 300);
        _editorColumn.Width = _compactWorkspace ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumn(_overviewFrame, _compactWorkspace ? 0 : 1);
        Grid.SetRow(list, _compactWorkspace ? 1 : 0);
        list.Margin = _compactWorkspace ? new Thickness(0, 16, 0, 0) : new Thickness(0, 0, 16, 0);
        list.Height = double.NaN;
        _workspaceBody.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
        _workspaceBody.RowDefinitions[1].Height = _compactWorkspace ? new GridLength(editing ? 1.2 : .6, GridUnitType.Star) : GridLength.Auto;
        _overviewFrame.MinHeight = 0;
    }

    private static string WidgetGlyph(DesktopWidgetKind kind) => kind switch
    {
        DesktopWidgetKind.Note => "\uE70B", DesktopWidgetKind.Countdown => "\uE916",
        DesktopWidgetKind.Image => "\uEB9F", DesktopWidgetKind.Link => "\uE71B",
        DesktopWidgetKind.Clock => "\uE917", DesktopWidgetKind.Visualizer => "\uE9D9",
        DesktopWidgetKind.System => "\uE950", DesktopWidgetKind.Weather => "\uE706", DesktopWidgetKind.Calendar => "\uE787",
        DesktopWidgetKind.Checklist => "\uE9D5", DesktopWidgetKind.Timer => "\uE916", _ => "\uE8D6"
    };

    private static Style GalleryItemStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(MarginProperty, new Thickness(0, 0, 0, 8)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10)));
        style.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, System.Windows.HorizontalAlignment.Stretch));
        style.Setters.Add(new Setter(Control.FocusVisualStyleProperty, System.Windows.Application.Current.FindResource("FocusRing")));
        var frame = new FrameworkElementFactory(typeof(Border)); frame.Name = "Card";
        frame.SetResourceReference(StyleProperty, "InteractiveCard");
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        frame.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        frame.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "CardEdgeBrush");
        // The bar on the left edge marks the open widget; the content sits beside it.
        var layout = new FrameworkElementFactory(typeof(Grid));
        var bar = new FrameworkElementFactory(typeof(Border)); bar.Name = "Bar";
        bar.SetValue(WidthProperty, 3.0); bar.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        bar.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Left);
        bar.SetValue(MarginProperty, new Thickness(-5, 6, 0, 6)); bar.SetValue(OpacityProperty, 0.0);
        bar.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Stretch);
        layout.AppendChild(presenter); layout.AppendChild(bar); frame.AppendChild(layout);
        var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = frame };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("CardHoverBrush"), "Card"));
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("BorderStrongBrush"), "Card")); template.Triggers.Add(hover);
        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"), "Card"));
        selected.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentSubtleBrush"), "Card"));
        selected.Setters.Add(new Setter(OpacityProperty, 1.0, "Bar")); template.Triggers.Add(selected);
        style.Setters.Add(new Setter(Control.TemplateProperty, template)); return style;
    }
    private DataTemplate GalleryCardTemplate()
    {
        var content = new FrameworkElementFactory(typeof(ContentControl));
        content.SetValue(Control.HorizontalContentAlignmentProperty, System.Windows.HorizontalAlignment.Stretch);
        content.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding { Converter = new GalleryConverter(BuildGalleryCard) });
        return new DataTemplate { VisualTree = content };
    }
    private sealed class GalleryConverter(Func<DesktopWidget, FrameworkElement> render) : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is DesktopWidget widget ? render(widget) : DependencyProperty.UnsetValue;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }
    private FrameworkElement BuildGalleryCard(DesktopWidget widget)
    {
        // With a wallpaper picked, the eye hides the widget on that wallpaper only; otherwise everywhere.
        var here = !string.IsNullOrEmpty(CanvasPath);
        var hiddenHere = here && widget.IsHiddenOn(CanvasProfile, CanvasPath);
        var shown = widget.Enabled && !hiddenHere;
        var hiddenElsewhere = widget.HiddenOn.Select(h => Path.GetFileName(h.WallpaperPath))
            .Where(name => !here || !string.Equals(name, Path.GetFileName(CanvasPath), StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var panel = new Grid();
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        panel.ColumnDefinitions.Add(new ColumnDefinition());
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // A small framed thumbnail of the widget itself, faded when it is off the desktop.
        var renderer = new DesktopWidgetWindow(widget, _store);
        renderer.UpdatePreview(widget, DesktopWidgetWindow.PreviewScale(widget));
        var visual = (FrameworkElement)renderer.Content; renderer.Content = null;
        visual.Width = widget.Width; visual.Height = widget.Height; renderer.Close();
        var preview = new Viewbox { Height = 50, Stretch = Stretch.Uniform, Child = visual, IsHitTestVisible = false, Opacity = shown ? 1 : .35 };
        var previewFrame = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(6), Child = preview, Margin = new Thickness(0, 0, 14, 0),
            Height = 62, ClipToBounds = true, Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x66, 0, 0, 0)) };
        if (!shown)
        {
            previewFrame.Child = null;
            var veil = new Grid(); veil.Children.Add(preview); previewFrame.Child = veil;
            var off = new TextBlock { Text = "\uED1A", FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"), FontSize = 18,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            off.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush"); veil.Children.Add(off);
        }
        panel.Children.Add(previewFrame);

        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var title = new TextBlock { Text = widget.DisplayTitle, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeights.SemiBold, FontSize = 14 };
        title.SetResourceReference(TextBlock.ForegroundProperty, shown ? "TextPrimaryBrush" : "TextSecondaryBrush");
        details.Children.Add(title);
        var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        chips.Children.Add(Chip(WidgetGlyph(widget.Kind), KindName(widget.Kind), "AccentTextBrush", "AccentSubtleBrush"));
        var allWidgets = _scopeFilter.SelectedItem is ProfileChoice { All: true };
        if (widget.ProfileId == null) chips.Children.Add(Chip("\uE774", "All profiles", "TextSecondaryBrush", "SurfaceRaisedBrush"));
        else if (allWidgets && !here) chips.Children.Add(Chip("\uE77B", ProfileLabel(widget.ProfileId), "TextSecondaryBrush", "SurfaceRaisedBrush"));
        if (!widget.Enabled) chips.Children.Add(Chip("\uED1A", "Hidden", "DangerBrush", null));
        else if (hiddenHere) chips.Children.Add(Chip("\uED1A", "Hidden here", "SignalBrush", null));
        else if (hiddenElsewhere.Count > 0)
            chips.Children.Add(Chip("\uED1A", $"Hidden on {hiddenElsewhere.Count} wallpaper{(hiddenElsewhere.Count == 1 ? "" : "s")}", "TextTertiaryBrush", null));
        details.Children.Add(chips);
        details.ToolTip = CardTip(widget, hiddenHere, hiddenElsewhere);
        System.Windows.Controls.ToolTipService.SetInitialShowDelay(details, 500);
        Grid.SetColumn(details, 1); panel.Children.Add(details);

        var verb = here && widget.Enabled ? (shown ? "Hide on this wallpaper" : "Show on this wallpaper") : (widget.Enabled ? "Hide widget" : "Show widget");
        var toggle = new Button { Name = "CardVisibilityButton", Content = shown ? "\uE890" : "\uED1A", FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"),
            Width = 36, Height = 36, Padding = new Thickness(0), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = verb, Style = EyeButtonStyle() };
        System.Windows.Automation.AutomationProperties.SetName(toggle, (shown ? "Hide " : "Show ") + widget.DisplayTitle + (here && widget.Enabled ? " on this wallpaper" : ""));
        toggle.SetResourceReference(Control.ForegroundProperty, shown ? "AccentTextBrush" : "TextTertiaryBrush");
        toggle.Click += (_, e) => { e.Handled = true; Run(() => ToggleWidget(widget)); };
        Grid.SetColumn(toggle, 2); panel.Children.Add(toggle);

        // A card drifts in the first time it appears; refreshes after a save leave it still.
        if (!SystemParameters.ClientAreaAnimation || !_introducedCards.Add(widget.Id)) return panel;
        var drift = new TranslateTransform(); panel.RenderTransform = drift;
        panel.Loaded += (_, _) =>
        {
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            const System.Windows.Media.Animation.FillBehavior release = System.Windows.Media.Animation.FillBehavior.Stop;
            panel.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease, FillBehavior = release });
            drift.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease, FillBehavior = release });
        };
        return panel;
    }

    /// <summary>A rounded label: filled when <paramref name="fill"/> is given, otherwise outlined in the text color.</summary>
    private FrameworkElement Chip(string glyph, string text, string ink, string? fill)
    {
        var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        var icon = new TextBlock { Text = glyph, FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        var label = new TextBlock { Text = text, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, ink); label.SetResourceReference(TextBlock.ForegroundProperty, ink);
        row.Children.Add(icon); row.Children.Add(label);
        var chip = new Border { Child = row, CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 2, 8, 2), Margin = new Thickness(0, 0, 6, 2), BorderThickness = new Thickness(1) };
        if (fill != null) { chip.SetResourceReference(Border.BackgroundProperty, fill); chip.BorderBrush = System.Windows.Media.Brushes.Transparent; }
        else chip.SetResourceReference(Border.BorderBrushProperty, ink);
        return chip;
    }

    /// <summary>A short summary card instead of one long line: name, type and profile, then where it's hidden.</summary>
    private FrameworkElement CardTip(DesktopWidget widget, bool hiddenHere, IReadOnlyList<string> hiddenElsewhere)
    {
        var tip = new StackPanel { MaxWidth = 280 };
        tip.Children.Add(new TextBlock { Text = widget.DisplayTitle, FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        var sub = new TextBlock { Text = KindName(widget.Kind) + " · " + (widget.ProfileId == null ? "All profiles" : ProfileLabel(widget.ProfileId)), Margin = new Thickness(0, 2, 0, 0) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush"); tip.Children.Add(sub);
        string? note = !widget.Enabled ? "Hidden on every wallpaper." : hiddenHere ? "Hidden on this wallpaper." : null;
        if (note != null)
        {
            var line = new TextBlock { Text = note, Margin = new Thickness(0, 8, 0, 0) };
            line.SetResourceReference(TextBlock.ForegroundProperty, widget.Enabled ? "SignalBrush" : "DangerBrush"); tip.Children.Add(line);
        }
        if (widget.Enabled && hiddenElsewhere.Count > 0)
        {
            var head = new TextBlock { Text = hiddenHere ? "Also hidden on" : "Hidden on", Margin = new Thickness(0, note == null ? 8 : 4, 0, 2) };
            head.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush"); tip.Children.Add(head);
            const int shownNames = 4;
            foreach (var name in hiddenElsewhere.Take(shownNames))
                tip.Children.Add(new TextBlock { Text = "•  " + name, TextTrimming = TextTrimming.CharacterEllipsis });
            if (hiddenElsewhere.Count > shownNames)
            {
                var more = new TextBlock { Text = $"and {hiddenElsewhere.Count - shownNames} more" };
                more.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush"); tip.Children.Add(more);
            }
        }
        return tip;
    }

    private readonly HashSet<Guid> _introducedCards = new();
    private Style? _eyeButtonStyle;
    /// <summary>A borderless round icon button that lights up under the pointer.</summary>
    private Style EyeButtonStyle()
    {
        if (_eyeButtonStyle != null) return _eyeButtonStyle;
        var style = new Style(typeof(Button));
        var ring = new FrameworkElementFactory(typeof(Border)); ring.Name = "Ring";
        ring.SetValue(Border.CornerRadiusProperty, new CornerRadius(18));
        ring.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        ring.SetValue(Border.BorderBrushProperty, System.Windows.Media.Brushes.Transparent);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center); ring.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = ring };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("AccentSubtleBrush"), "Ring")); template.Triggers.Add(hover);
        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("AccentBrush"), "Ring")); template.Triggers.Add(pressed);
        var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("TextPrimaryBrush"), "Ring")); template.Triggers.Add(focus);
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
        return _eyeButtonStyle = style;
    }
    private void ToggleWidget(DesktopWidget widget)
    {
        var visible = false;
        var profile = CanvasProfile; var path = CanvasPath;
        _store.Update(document =>
        {
            var saved = document.Widgets.FirstOrDefault(item => item.Id == widget.Id);
            if (saved == null) return;
            if (saved.Enabled && !string.IsNullOrEmpty(path))
            {
                // Arranging one wallpaper: hide or show the widget on it only, in this profile.
                visible = saved.IsHiddenOn(profile, path);
                saved.SetHiddenOn(profile, path, !visible);
                if (visible) document.Enabled = true;
                return;
            }
            visible = saved.Enabled = !saved.Enabled;
            if (visible) document.Enabled = true;
        });
        RefreshList(); if (visible) _startHost();
    }

    private Button ActionButton(string text, string name, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 8, 10, 8) };
        button.Click += (_, _) => Run(action);
        RegisterName(name, button);
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        return button;
    }
    private static void Field(StackPanel panel, string label, FrameworkElement control)
    {
        var caption = new TextBlock { Text = label, Margin = new Thickness(0, 14, 0, 6), FontSize = 12 };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
        if (control is Slider slider)
        { caption.Text = $"{label} · {slider.Value:0.#}"; slider.ValueChanged += (_, _) => caption.Text = $"{label} · {slider.Value:0.#}"; }
        panel.Children.Add(caption);
        panel.Children.Add(control);
    }
}
