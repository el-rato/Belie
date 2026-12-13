namespace WallpaperProfiles.Models;

/// <summary>Whether Windows asks for the password when the lock screen goes away.</summary>
public enum LockMode
{
    /// <summary>Secure when the account has a password or PIN, a privacy screen when it has none.</summary>
    Automatic,
    /// <summary>Hides the desktop; any key brings it back. Protects nothing.</summary>
    Privacy,
    /// <summary>Windows asks for the password, PIN or face when it goes away.</summary>
    Secure,
    /// <summary>
    /// Opt-in. Belie's own screen asks for the account password and Windows is never locked. It looks the part but is
    /// not a real lock: Ctrl+Alt+Del still reaches Task Manager, and only the password works, not a PIN or face.
    /// </summary>
    BeliePassword
}

/// <summary>What fills the screen behind the clock.</summary>
public enum LockBackground { Blurred, Wallpaper, Live }

public enum LockClockPlace { Center, Top, BottomLeft }

/// <summary>The whole arrangement of the screen.</summary>
public enum LockStyle
{
    /// <summary>A bold clock, your picture in a turning ring, a round password field, status pills in the corner.</summary>
    Hyprlock,
    /// <summary>Huge hours over minutes down the left side.</summary>
    Stacked,
    /// <summary>Everything on one frosted card in the middle.</summary>
    Glass,
    /// <summary>A shell prompt.</summary>
    Terminal,
    /// <summary>The name in big block letters over a slim box.</summary>
    Wordmark,
    /// <summary>A clock face with hands.</summary>
    Analog,
    /// <summary>A glowing clock over a horizon grid.</summary>
    Neon,
    /// <summary>A thin clock in the corner and little else.</summary>
    Minimal,
    /// <summary>No longer offered; settings saved with it are read as <see cref="Wordmark"/>.</summary>
    Manuscript,
    /// <summary>A grid of rounded tiles: clock, calendar, weather, battery, music, you and the password.</summary>
    Bento,
    /// <summary>The wallpaper left sharp, a manga-title clock, the date written down the side and a speech bubble.</summary>
    Anime,
    /// <summary>Minimal and Japanese over the wallpaper: a thin Mincho clock in a brush circle, the date down the side and a seal.</summary>
    Washi
}

/// <summary>A password set in Belie, kept only as a salted PBKDF2 hash.</summary>
public sealed class OwnPassword
{
    public string Salt { get; set; } = "";
    public string Hash { get; set; } = "";
    public int Iterations { get; set; }
}

/// <summary>The screensaver settings Windows had before Belie took them over, so turning it off gives them back.</summary>
public sealed class ScreenSaverBackup
{
    public string Active { get; set; } = "";
    public string Path { get; set; } = "";
    public string Secure { get; set; } = "";
    public string TimeOut { get; set; } = "";
}

/// <summary>
/// Belie's own lock screen: a full screen clock over the wallpaper that shows when the computer is idle or the keys are
/// pressed. It runs as the Windows screensaver, so with a password Windows itself asks for it when it goes away.
/// </summary>
public class LockScreenSettings
{
    public bool Enabled { get; set; }
    public LockMode Mode { get; set; }
    /// <summary>
    /// Whether the account had a password when last checked; null before the first check. Each check is a failed sign-in
    /// on an account with a password, so it is done when the lock screen settings are opened, not every time it shows.
    /// </summary>
    public bool? HasPassword { get; set; }
    /// <summary>A password set in Belie for its own screen, used instead of the Windows one. Null uses the Windows password.</summary>
    public OwnPassword? OwnPassword { get; set; }
    /// <summary>The hash of a one-time code that gets back in when <see cref="OwnPassword"/> is forgotten. Null when none was made.</summary>
    public OwnPassword? RecoveryCode { get; set; }

    public LockStyle Style { get; set; } = LockStyle.Hyprlock;
    /// <summary>Your Windows account picture and a greeting.</summary>
    public bool ShowUser { get; set; } = true;
    /// <summary>Empty uses the Windows account's name.</summary>
    public string DisplayName { get; set; } = "";
    /// <summary>Hyprland's two color border, slowly turning around the field and the picture.</summary>
    public bool AnimatedBorder { get; set; } = true;
    /// <summary>Fine film grain and darker corners over the background.</summary>
    public bool Grain { get; set; } = true;

    public LockBackground Background { get; set; }
    /// <summary>0 is sharp, 1 is a soft wash of color.</summary>
    public double Blur { get; set; } = .55;
    /// <summary>How much darker the background gets, so the clock reads.</summary>
    public double Dim { get; set; } = .35;
    /// <summary>Empty takes it from the wallpaper.</summary>
    public string AccentColor { get; set; } = "";
    /// <summary>Empty follows the wallpaper: a pale tint of its accent.</summary>
    public string TextColor { get; set; } = "";

    /// <summary>Empty uses the style's own.</summary>
    public string ClockFont { get; set; } = "";
    /// <summary>The height of the clock's digits, in pixels on a 1080 pixel high screen.</summary>
    public double ClockSize { get; set; } = 160;
    public bool Clock24Hour { get; set; } = true;
    public bool ClockSeconds { get; set; }
    public LockClockPlace ClockPlace { get; set; }
    public string DateFormat { get; set; } = "dddd, d MMMM";

    public bool ShowWeather { get; set; } = true;
    /// <summary>Empty uses where you are, when that is allowed.</summary>
    public string WeatherPlace { get; set; } = "";
    public bool ShowBattery { get; set; } = true;
    public bool ShowNowPlaying { get; set; } = true;
    /// <summary>Pause music and videos while the lock screen is up, and play them again afterwards.</summary>
    public bool PauseMedia { get; set; } = true;
    /// <summary>Mute other apps while the lock screen is up, so calls and notifications ring silently, and unmute them afterwards.</summary>
    public bool MuteSounds { get; set; } = true;
    /// <summary>Turn the screen black and stop drawing after a minute with nobody there.</summary>
    public bool GoDark { get; set; } = true;
    /// <summary>Put the other apps into Windows' efficiency mode after ten minutes locked, and back on unlock.</summary>
    public bool EfficiencyMode { get; set; } = true;
    /// <summary>A line of your own under the clock. Empty shows none.</summary>
    public string Message { get; set; } = "";
    public bool ShowHint { get; set; } = true;

    /// <summary>Idle minutes before it shows. 0 leaves it to the keys alone.</summary>
    public int IdleMinutes { get; set; } = 5;
    /// <summary>Empty turns the keys off.</summary>
    public string Keys { get; set; } = "Ctrl+Alt+L";

    /// <summary>Also gives the Windows lock screen a matching picture: the wallpaper, blurred and tinted the same way.</summary>
    public bool WindowsLockImage { get; set; } = true;

    /// <summary>Kept while Belie runs the screensaver; null when Windows has its own settings.</summary>
    public ScreenSaverBackup? Previous { get; set; }
}

/// <summary>What the lock screen shows, written by the app for the screensaver, which runs as a process of its own.</summary>
public sealed class LockScreenState
{
    public string Wallpaper { get; set; } = "";
    /// <summary>A still picture of the wallpaper, for videos and GIFs when the live background is not wanted.</summary>
    public string Still { get; set; } = "";
    public string Accent { get; set; } = "";
    public string Weather { get; set; } = "";
    /// <summary>Whether Windows asks for the password afterwards, decided by the app so the screensaver never checks.</summary>
    public bool Secure { get; set; } = true;
}
