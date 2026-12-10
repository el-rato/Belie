using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.Persistence;

/// <summary>The lock screen's settings, and what it shows, each in a file of its own beside the app's settings.</summary>
internal sealed class LockScreenStore
{
    public static LockScreenStore Default { get; } = new(AppPaths.BaseDir);

    private readonly string _folder;
    public LockScreenStore(string folder) => _folder = folder;

    public string SettingsFile => Path.Combine(_folder, "lockscreen.json");
    public string StateFile => Path.Combine(_folder, "lockscreen-state.json");

    public LockScreenSettings Load()
    {
        var settings = Read<LockScreenSettings>(SettingsFile) ?? new LockScreenSettings();
        // The manuscript style gave way to the wordmark.
        if (settings.Style == LockStyle.Manuscript) settings.Style = LockStyle.Wordmark;
        return settings;
    }
    public void Save(LockScreenSettings settings) => AtomicJsonFile.Write(SettingsFile, settings);

    public LockScreenState LoadState() => Read<LockScreenState>(StateFile) ?? new LockScreenState();
    public void SaveState(LockScreenState state) => AtomicJsonFile.Write(StateFile, state);

    private static T? Read<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        try { return AtomicJsonFile.Read<T>(path); }
        catch (Exception ex)
        {
            Logger.Warn($"'{Path.GetFileName(path)}' could not be read; using defaults. {ex.Message}");
            return null;
        }
    }
}
