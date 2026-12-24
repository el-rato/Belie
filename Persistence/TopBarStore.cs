using WallpaperProfiles.Engine;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.Persistence;

/// <summary>Top bar settings. The bar lives in its own process, which is signaled after every save.</summary>
internal sealed class TopBarStore
{
    public string FilePath { get; }
    public TopBarStore(string path) => FilePath = Path.GetFullPath(path);

    public TopBarSettings Load()
    {
        try
        {
            if (File.Exists(FilePath) && AtomicJsonFile.Read<TopBarSettings>(FilePath) is { } settings)
            {
                settings.Css = LoadCss();
                settings.Normalize();
                ReadConfig(settings);
                foreach (var module in settings.Modules) ReadConfig(module, settings);
                return settings;
            }
        }
        catch (Exception ex) { Logger.Error("Could not read the top bar settings; using defaults.", ex); }
        var fresh = new TopBarSettings { Css = LoadCss() };
        ReadConfig(fresh);
        return fresh;
    }

    /// <summary>The bar's stylesheet, a plain file that any editor can change.</summary>
    public string CssPath => Path.ChangeExtension(FilePath, ".css");

    public string LoadCss()
    {
        try
        {
            if (!File.Exists(CssPath)) return "";
            using var reader = new StreamReader(new FileStream(CssPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Warn("The bar's stylesheet could not be read: " + ex.Message); return ""; }
    }

    public void SaveCss(string text)
    {
        if (text.Length == 0 && !File.Exists(CssPath) || File.Exists(CssPath) && LoadCss() == text) return;
        File.WriteAllText(CssPath, text);
        Announce();
    }

    /// <summary>Where a module's config file is, beside the settings.</summary>
    public string ConfigPath(string name) => Path.ChangeExtension(FilePath, "." + name + ".conf");

    /// <summary>The module's config file, or null when it has none.</summary>
    public string? LoadConfig(BarModule module) => BarModuleConfig.IsFileName(module.Config) ? LoadConfig(module.Config) : null;

    /// <summary>The config file of the bar itself, or null when it has none.</summary>
    public string? LoadConfig() => LoadConfig(BarConfig.FileName);

    private string? LoadConfig(string name)
    {
        if (!File.Exists(ConfigPath(name))) return null;
        try
        {
            using var reader = new StreamReader(new FileStream(ConfigPath(name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Warn($"The config file {name} could not be read: {ex.Message}"); return null; }
    }

    /// <summary>What the file says replaces what the settings keep. Without one they stay.</summary>
    public void ReadConfig(BarModule module, TopBarSettings settings)
    {
        if (LoadConfig(module) is not { } text) return;
        BarModuleConfig.Apply(text, module, settings);
        module.ConfigText = text;
    }

    private void ReadConfig(TopBarSettings settings)
    {
        if (LoadConfig() is not { } text) return;
        BarConfig.Apply(text, settings);
        settings.ConfigText = text;
    }

    /// <summary>Brings the bar's own file in line with the settings, making it when there is none.</summary>
    public string WriteConfig(TopBarSettings settings)
    {
        var path = ConfigPath(BarConfig.FileName);
        var before = File.Exists(path) ? LoadConfig() ?? throw new IOException("the config file is in use") : null;
        var after = before == null ? BarConfig.Template(settings).ReplaceLineEndings() : BarConfig.Write(before, settings);
        if (after != before) File.WriteAllText(path, after);
        settings.ConfigText = after;
        return path;
    }

    /// <summary>Brings the module's file in line with it, making one from the template when it has none.</summary>
    /// <param name="taken">File names other modules on the bar use.</param>
    public string WriteConfig(BarModule module, TopBarSettings settings, string title, IReadOnlyCollection<string> taken)
    {
        if (module.Config.Length == 0)
        {
            var usual = BarModuleConfig.FileName(module.Kind);
            var name = usual;
            for (var number = 2; taken.Contains(name); number++) name = $"{usual}-{number}";
            module.Config = name;
            // One left by a module that is gone, or by the look before this one, is kept beside the new one.
            if (File.Exists(ConfigPath(name))) File.Move(ConfigPath(name), ConfigPath(name) + ".old", overwrite: true);
        }
        var path = ConfigPath(module.Config);
        var before = File.Exists(path) ? LoadConfig(module) ?? throw new IOException("the config file is in use") : null;
        var after = before == null ? BarModuleConfig.Template(module, settings, title).ReplaceLineEndings() : BarModuleConfig.Write(before, module, settings);
        if (after != before) File.WriteAllText(path, after);
        module.ConfigText = after;
        return path;
    }

    public void Save(TopBarSettings settings)
    {
        settings.Normalize();
        // What was changed here goes into the config files too, or they would undo it. A file changed since it was read wins.
        if (LoadConfig() is { } own) { if (own != settings.ConfigText) ReadConfig(settings); else WriteConfig(settings); }
        foreach (var module in settings.Modules)
        {
            if (LoadConfig(module) is not { } text) continue;
            if (text != module.ConfigText) ReadConfig(module, settings);
            else if (BarModuleConfig.Write(text, module, settings) is var after && after != text) { File.WriteAllText(ConfigPath(module.Config), after); module.ConfigText = after; }
        }
        AtomicJsonFile.Write(FilePath, settings);
        Announce();
    }

    private void Announce()
    {
        if (EventWaitHandle.TryOpenExisting(TopBarProcess.MutexName(FilePath) + ".Changed", out var changed))
        { using (changed) changed.Set(); }
    }
}
