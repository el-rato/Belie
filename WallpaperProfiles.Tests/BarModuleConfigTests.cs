using System.IO;
using WallpaperProfiles.Engine;
using WallpaperProfiles.Models;
using WallpaperProfiles.Persistence;
using Xunit;
using Color = System.Windows.Media.Color;

namespace WallpaperProfiles.Tests;

public sealed class BarModuleConfigTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "belie-module-config-" + Guid.NewGuid().ToString("N"));
    private readonly TopBarStore _store;
    private static readonly BarPalette Palette = new(Color.FromRgb(17, 22, 19), Color.FromRgb(243, 245, 236), Color.FromRgb(221, 247, 157), Color.FromRgb(54, 66, 57));

    public BarModuleConfigTests() { Directory.CreateDirectory(_dir); _store = new TopBarStore(Path.Combine(_dir, "topbar.json")); }
    public void Dispose() => Directory.Delete(_dir, true);

    private static IEnumerable<BarModuleKind> Kinds => Enum.GetValues<BarModuleKind>().Where(kind => !BarModule.Retired(kind));

    [Fact]
    public void EveryKindHasATemplateThatChangesNothingAndWhoseExamplesWork()
    {
        foreach (var kind in Kinds)
        {
            var text = BarModuleConfig.Template(new BarModule(kind), new TopBarSettings(), kind.ToString());
            var (module, settings) = (new BarModule(kind), new TopBarSettings());
            BarModuleConfig.Apply(text, module, settings);
            Assert.Equal(Json(new BarModule(kind)), Json(module)); Assert.Equal(Json(new TopBarSettings()), Json(settings));
            Assert.Empty(BarModuleConfig.Problems(text, kind, Palette));
            // Everything that can be changed is there to see, with what it means.
            foreach (var key in BarModuleConfig.Keys(kind)) Assert.Matches($@"(?m)^(# )?{key.Name} =", text);
            Assert.Equal(BarModuleConfig.Keys(kind).Count, BarModuleConfig.Keys(kind).Select(key => key.Name).Distinct().Count());
            // Switching every example on works too.
            var on = string.Join("\n", text.Split('\n').Select(line => System.Text.RegularExpressions.Regex.IsMatch(line, @"^# [a-z-]+ = ") ? line[2..] : line));
            Assert.Empty(BarModuleConfig.Problems(on, kind, Palette));
            BarModuleConfig.Apply(on, module, settings);
            Assert.NotEqual(Json(new BarModule(kind)), Json(module));
        }
    }

    private static string Json(object value) => System.Text.Json.JsonSerializer.Serialize(value);

    [Fact]
    public void EverySettingSurvivesTheFile()
    {
        foreach (var kind in Kinds)
            foreach (var key in BarModuleConfig.Keys(kind).Where(key => key.Part == BarModuleConfig.Part.Shows))
            {
                // Every word a choice offers, or a number inside the range and one far outside it.
                var words = key.About.Contains(": ") ? key.About[(key.About.LastIndexOf(": ") + 2)..].Split(new[] { ", ", " or " }, StringSplitOptions.None) : Array.Empty<string>();
                var values = words.Where(word => key.Read(word) == word).Concat(new[] { "9", "100000", "Example", "D:" }).Where(value => key.Read(value) != null).ToArray();
                Assert.NotEmpty(values);
                foreach (var value in values)
                {
                    var (module, settings) = (new BarModule(kind), new TopBarSettings());
                    BarModuleConfig.Apply($"{key.Name} = {value}", module, settings);
                    var now = BarModuleConfig.Now(key, module, settings);
                    if (key.Name != "height") Assert.True(key.Read(value) == now, $"{kind} {key.Name} = {value} became {now}");
                    Assert.Equal(now, BarModuleConfig.Now(key, module, settings.Normalize()));
                    var (other, others) = (new BarModule(kind), new TopBarSettings());
                    BarModuleConfig.Apply(BarModuleConfig.Template(module, settings, "x"), other, others);
                    Assert.Equal((Json(module), Json(settings.Normalize())), (Json(other), Json(others.Normalize())));
                }
            }
    }

    [Fact]
    public void EveryKindHasLooksOfItsOwnThatWork()
    {
        var seen = new Dictionary<string, BarModuleKind>();
        foreach (var kind in Kinds)
        {
            var looks = BarModuleLook.For(kind);
            Assert.True(looks.Count >= 5, kind + " has too few looks");
            Assert.Equal(looks.Count, looks.Select(look => look.Name).Distinct().Count());
            foreach (var look in looks)
            {
                Assert.True(BarModuleConfig.Problems(look.Config, kind, Palette) is { Count: 0 }, $"{kind} {look.Name}");
                var (module, settings) = (new BarModule(kind) { OnClick = "keep" }, new TopBarSettings { ScreenTimeLimit = 90, MediaWidth = 300, IslandWidth = 500 });
                look.ApplyTo(module, settings);
                Assert.Same(look, looks.Single(other => other.IsOn(module, settings)));
                Assert.Equal(("keep", 90, 300, 500), (module.OnClick, settings.ScreenTimeLimit, settings.MediaWidth, settings.IslandWidth));
                // What there was can be had back.
                var mine = BarModuleLook.Of("Yours", BarModuleLook.Keys(kind), module, settings);
                looks[0].ApplyTo(module, settings); mine.ApplyTo(module, settings);
                Assert.True(look.IsOn(module, settings));
            }
            // No two kinds offer the same set.
            Assert.True(seen.TryAdd(string.Join("|", looks.Select(look => look.Config)), kind), kind + " has the looks of another module");
        }
    }

    [Fact]
    public void WritingKeepsNotesAndOtherLines()
    {
        var module = new BarModule(BarModuleKind.Clock) { OnClick = "calc.exe" };
        var settings = new TopBarSettings();
        module.Style["color"] = "#112233";
        var text = "# mine: color = pretty\r\n\r\ncolor = red\r\n  Font-Size = 20px;\r\nclick = calc.exe\r\nodd line\r\n";
        var after = BarModuleConfig.Write(text, module, settings);
        Assert.Equal("# mine: color = pretty\r\n\r\ncolor = #112233\r\n# Font-Size = 20px;\r\nclick = calc.exe\r\nodd line\r\n", after);
        module.Style["font-size"] = "15px"; module.Style["opacity"] = "0.5"; settings.Use24Hour = false;
        Assert.Contains("font-size = 15px\r\nclick = calc.exe\r\nodd line\r\n24-hour = no\r\nopacity = 0.5\r\n", BarModuleConfig.Write(after, module, settings));
        var (read, others) = (new BarModule(BarModuleKind.Clock) { OnRightClick = "gone" }, new TopBarSettings());
        BarModuleConfig.Apply(BarModuleConfig.Write(after, module, settings), read, others);
        Assert.Equal(module.Style, read.Style); Assert.Equal(("calc.exe", "", false), (read.OnClick, read.OnRightClick, others.Use24Hour));
        // A value past the range counts as the nearest that works, and is left as it was written.
        var width = "longest-width = 9000px\n";
        var title = new BarModule(BarModuleKind.Title); BarModuleConfig.Apply(width, title, settings);
        Assert.Equal((800, width), (title.Option("width", 0, 0, 800), BarModuleConfig.Write(width, title, settings)));
    }

    [Fact]
    public void TheWholeBarHasAFileOfItsOwn()
    {
        // Every built-in look goes through the file and back.
        foreach (var rice in BarRice.BuiltIn)
        {
            var settings = rice.ApplyTo(new TopBarSettings());
            var read = rice.ApplyTo(new TopBarSettings());
            foreach (var key in BarConfig.Keys) key.Set(BarConfig.NoModule, read, key.Usual);
            BarConfig.Apply(BarConfig.Template(settings), read);
            Assert.True(string.Equals(Json(settings), Json(read), StringComparison.OrdinalIgnoreCase), rice.Name);
            Assert.Empty(BarConfig.Problems(BarConfig.Template(settings), Palette));
        }
        var text = BarConfig.Template(new TopBarSettings());
        var on = string.Join("\n", text.Split('\n').Select(line => System.Text.RegularExpressions.Regex.IsMatch(line, @"^# [a-z.-]+ = ") ? line[2..] : line));
        Assert.Empty(BarConfig.Problems(on, Palette));
        foreach (var key in BarConfig.Keys) Assert.Matches($@"(?m)^(# )?{System.Text.RegularExpressions.Regex.Escape(key.Name)} =", text);
        Assert.Equal(BarConfig.Keys.Count, BarConfig.Keys.Select(key => key.Name).Distinct().Count());
        Assert.Contains("the bar has no", BarConfig.Problems("wings = 2", Palette).Single());

        // The sets never touch each other's keys, and exactly one look of each is on.
        var sets = BarConfig.Looks.Select(set => (set.Looks, Keys: BarModuleLook.Chosen(set.Looks, BarConfig.Keys))).ToArray();
        Assert.Equal(sets.Sum(set => set.Keys.Count), sets.SelectMany(set => set.Keys).Distinct().Count());
        foreach (var (looks, keys) in sets)
            foreach (var look in looks)
            {
                Assert.True(BarConfig.Problems(look.Config, Palette).Count == 0, look.Name);
                var settings = new TopBarSettings { AutoHide = false };
                look.ApplyTo(keys, BarConfig.NoModule, settings);
                Assert.Same(look, looks.Single(other => other.IsOn(keys, BarConfig.NoModule, settings)));
                Assert.False(settings.AutoHide);
            }
        // No module can take the bar's file.
        Assert.False(BarModuleConfig.IsFileName("bar"));
    }

    [Fact]
    public void AChangeInTheAppReachesTheFileAndAChangeInTheFileWins()
    {
        var pulse = new BarModule(BarModuleKind.Island);
        var settings = new TopBarSettings { Left = new(), Center = new() { pulse }, Right = new(), IslandBackground = "#0C0D10", IslandBold = true, IslandWidth = 420 };
        var path = _store.WriteConfig(pulse, settings, "Pulse", Array.Empty<string>());
        foreach (var line in new[] { "background = #0C0D10", "font-weight = bold", "open-width = 420px" }) Assert.Contains(line, File.ReadAllLines(path));
        _store.Save(settings);
        var loaded = _store.Load();
        loaded.IslandWidth = 500;
        _store.Save(loaded);
        Assert.Contains("open-width = 500px", File.ReadAllLines(path)); Assert.Equal(500, _store.Load().IslandWidth);
        // Written with an editor between reading and saving: that is newer than what is being saved.
        var stale = _store.Load();
        File.WriteAllText(path, File.ReadAllText(path).Replace("open-width = 500px", "open-width = 640px"));
        stale.IslandWidth = 200; stale.Height = 40;
        _store.Save(stale);
        Assert.Equal((640, 40), (_store.Load().IslandWidth, _store.Load().Height)); Assert.Contains("open-width = 640px", File.ReadAllLines(path));
    }

    [Fact]
    public void MistakesAreNamedByLine()
    {
        var problems = BarModuleConfig.Problems("color = red\nopacity = lots\nwhat\nicon = x\nfont-size = 4px\nshape = star\nline-height = tall", BarModuleKind.Separator, Palette);
        Assert.Equal(6, problems.Count);
        Assert.StartsWith("Line 2", problems[0]); Assert.StartsWith("Line 3", problems[1]); Assert.Contains("icon", problems[2]); Assert.Contains("font-size", problems[3]);
        Assert.Contains("line, dot or space", problems[4]); Assert.Contains("from 10 to 100", problems[5]);
    }

    [Fact]
    public void TheFileHasTheLastWordAndRepeatedModulesKeepTheirOwn()
    {
        var clock = new BarModule(BarModuleKind.Clock); clock.Style["color"] = "red";
        BarModule one = new(BarModuleKind.Text) { Text = "one" }, two = new(BarModuleKind.Text) { Text = "two" };
        var settings = new TopBarSettings();
        var path = _store.WriteConfig(clock, settings, "Clock", Array.Empty<string>());
        _store.WriteConfig(one, settings, "Text", Array.Empty<string>()); _store.WriteConfig(two, settings, "Text", new[] { one.Config });
        Assert.Equal(("clock", "text", "text-2"), (clock.Config, one.Config, two.Config));
        Assert.Contains("\ncolor = red", File.ReadAllText(path).Replace("\r\n", "\n"));
        _store.Save(new TopBarSettings { Left = new() { one, two }, Center = new() { clock }, Right = new() });
        File.WriteAllText(path, "color = blue\nright-click = belie:mute");
        File.WriteAllText(_store.ConfigPath("text-2"), "text = second\nopacity = 0.4");
        var loaded = _store.Load();
        Assert.Equal(("blue", "belie:mute"), (loaded.Center![0].Style["color"], loaded.Center[0].OnRightClick));
        Assert.Empty(loaded.Left![0].Style); Assert.Equal(("one", "second"), (loaded.Left[0].Text, loaded.Left[1].Text)); Assert.Equal("0.4", loaded.Left[1].Style["opacity"]);
        // Without its file a module keeps what the settings have.
        _store.Save(loaded); File.Delete(path);
        Assert.Equal("blue", _store.Load().Center![0].Style["color"]);

        // A look takes what the file says along, and never the file.
        var rice = BarRice.From("Mine", _store.Load()).ApplyTo(new TopBarSettings());
        Assert.All(rice.Modules, module => Assert.Equal("", module.Config));
        Assert.Equal("0.4", rice.Left![1].Style["opacity"]);
        // A new file does not lose the one that was there.
        _store.WriteConfig(rice.Left[1], rice, "Text", Array.Empty<string>());
        Assert.True(File.Exists(_store.ConfigPath("text") + ".old"));
    }

    [Theory]
    [InlineData("..\\evil"), InlineData("a/b"), InlineData("a.b"), InlineData("C:"), InlineData("clock\n"), InlineData(null)]
    public void OnlyPlainNamesBecomeFiles(string? name)
    {
        var settings = new TopBarSettings { Left = new() { new BarModule(BarModuleKind.Clock) { Config = name! } } }.Normalize();
        Assert.Equal("", settings.Left![0].Config);
    }

    [Fact]
    public void TwoModulesNeverShareAFile()
    {
        var settings = new TopBarSettings { Left = new() { new(BarModuleKind.Text) { Config = "text" }, new(BarModuleKind.Text) { Config = "text" } } }.Normalize();
        Assert.Equal(new[] { "text", "" }, settings.Left!.Select(module => module.Config));
    }
}
