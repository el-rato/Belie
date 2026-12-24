using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;

namespace WallpaperProfiles.UI;

/// <summary>The editor of one module.</summary>
internal sealed partial class TopBarPage
{
    private readonly StackPanel _editor = new();
    private BarModule? _edited;

    /// <summary>Includes the colors the stylesheet names.</summary>
    private BarPalette Palette()
    {
        static System.Windows.Media.Color Of(string text) => HexColor.TryParse(text, out var color) ? color : System.Windows.Media.Colors.Gray;
        var palette = new BarPalette(Of(_shown.BackgroundColor), Of(_shown.TextColor), Of(_shown.AccentColor), Of(_shown.BorderColor));
        palette.Define(BarStylesheet.Parse(_css.Text).Colors);
        return palette;
    }

    /// <summary>Looks made for the module to start from, and its config file for everything it can be.</summary>
    internal void Edit(BarModule? module)
    {
        _edited = module;
        if (module == null) { Editor(_editor, null); return; }
        Editor(_editor, settings =>
        {
            Bar.ReadConfig(module, settings);
            Heading(NameOf(module.Kind));
            _moduleFollowed = () => { };
            ModuleActions(module, settings);
            LookSettings(module, settings);
            var done = Press("Done", "ModuleDone", () => Edit(null));
            done.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            Add(done);
        });
    }

    private static void Detach(FrameworkElement element) { if (element.Parent is System.Windows.Controls.Panel panel) panel.Children.Remove(element); }
}
