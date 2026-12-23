using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using WallpaperProfiles.Infrastructure;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine;

internal enum PasswordState { None, Set, Unknown }

/// <summary>
/// The Windows side of Belie's lock screen: whether the account has a password, and the screensaver settings that make
/// Windows show the lock screen when the computer is idle and ask for the password when it goes away.
/// </summary>
internal static class LockScreenSystem
{
    private const string DesktopKey = @"Control Panel\Desktop";
    private const int ErrorLogonFailure = 1326, ErrorAccountRestriction = 1327;
    private static PasswordState? _password;

    /// <summary>
    /// Whether this account signs in with a password. Asks Windows to sign in with an empty one: a blank password is
    /// refused with "account restriction", any other with "wrong password". On an account with a password that counts
    /// as one failed sign-in, so the answer is kept for as long as the app runs.
    /// </summary>
    public static PasswordState Password(bool fresh = false)
    {
        if (_password is { } known && !fresh) return known;
        try
        {
            var ok = LogonUser(Environment.UserName, ".", "", LogonInteractive, 0, out var token);
            var error = Marshal.GetLastWin32Error();
            if (ok) CloseHandle(token);
            _password = Classify(ok, error);
        }
        catch (Exception ex)
        {
            Logger.Warn("Checking for a password failed: " + ex.Message);
            _password = PasswordState.Unknown;
        }
        return _password.Value;
    }

    /// <summary>
    /// Whether this is the account's password, asked of Windows the way it checks a sign in. A wrong one counts toward
    /// Windows' lockout, which is why the lock screen gives up after a few. The password is wiped from memory afterwards.
    /// </summary>
    public static bool VerifyPassword(System.Security.SecureString password)
    {
        var text = IntPtr.Zero;
        try
        {
            text = Marshal.SecureStringToGlobalAllocUnicode(password);
            // One attempt per guess: each failure counts toward Windows' lockout, so a second try under another name would count twice.
            if (!LogonUserPointer(Environment.UserName, ".", text, LogonInteractive, 0, out var token)) return false;
            CloseHandle(token);
            return true;
        }
        catch (Exception ex) { Logger.Warn("Checking the password failed: " + ex.GetType().Name); return false; }
        finally { if (text != IntPtr.Zero) Marshal.ZeroFreeGlobalAllocUnicode(text); }
    }

    /// <summary>The most wrong passwords Belie takes before handing over to the Windows lock screen.</summary>
    public const int MostTries = 5;

    internal static PasswordState Classify(bool signedIn, int error) => signedIn ? PasswordState.None : error switch
    {
        ErrorAccountRestriction => PasswordState.None,
        ErrorLogonFailure => PasswordState.Set,
        _ => PasswordState.Unknown
    };

    /// <summary>Whether Windows asks for the password when the lock screen goes away. Unknown errs on the side of asking.</summary>
    public static bool IsSecure(LockMode mode, PasswordState password) => mode switch
    {
        LockMode.Privacy or LockMode.BeliePassword => false,
        LockMode.Secure => true,
        _ => password != PasswordState.None
    };

    /// <summary>The screensaver: a copy of the app's own launcher with the extension Windows looks for.</summary>
    public static string ScreenSaverPath => Path.ChangeExtension(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Belie.exe"), ".scr");

    /// <summary>Whether this process was started by Windows as the screensaver.</summary>
    public static bool IsScreenSaverProcess => string.Equals(Path.GetExtension(Environment.ProcessPath), ".scr", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Windows starts the screensaver with nothing but a switch, so a test build that keeps its data elsewhere leaves a
    /// note beside it saying where. Without the note the screensaver would read the real settings instead.
    /// </summary>
    internal static string DataNotePath(string screenSaver) => screenSaver + ".data";

    /// <summary>Run first thing in the screensaver, before anything reads the data folder.</summary>
    public static void UseDataOfItsApp()
    {
        if (!IsScreenSaverProcess || Environment.ProcessPath is not { } self) return;
        try
        {
            var note = DataNotePath(self);
            if (File.Exists(note) && File.ReadAllText(note).Trim() is { Length: > 0 } folder && Directory.Exists(folder))
                Environment.SetEnvironmentVariable(AppPaths.DevDataVariable, folder);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void WriteDataNote(string screenSaver)
    {
        var note = DataNotePath(screenSaver);
        if (AppPaths.IsDevBuild) File.WriteAllText(note, AppPaths.BaseDir);
        else if (File.Exists(note)) File.Delete(note);
    }

    internal enum ScreenSaverRequest { Show, Preview, Configure }

    /// <summary>Reads the switches Windows starts a screensaver with: /s, /p 1234, /p:1234, /c, /c:1234 or nothing.</summary>
    internal static ScreenSaverRequest ReadRequest(IReadOnlyList<string> args)
    {
        var first = args.Count > 0 ? args[0].Trim().ToLowerInvariant() : "";
        if (first.StartsWith("/s") || first.StartsWith("-s")) return ScreenSaverRequest.Show;
        if (first.StartsWith("/p") || first.StartsWith("-p")) return ScreenSaverRequest.Preview;
        return ScreenSaverRequest.Configure;
    }

    /// <summary>Copies the launcher to the .scr beside it when it is missing or older. Updates replace the app's folder, so this runs at each start.</summary>
    public static string EnsureScreenSaver()
    {
        var source = Environment.ProcessPath ?? throw new InvalidOperationException("The app's own path is unknown.");
        var target = ScreenSaverPath;
        if (IsScreenSaverProcess) return target;
        var copy = !File.Exists(target) || new FileInfo(target).Length != new FileInfo(source).Length
            || File.GetLastWriteTimeUtc(target) < File.GetLastWriteTimeUtc(source);
        if (copy) File.Copy(source, target, overwrite: true);
        return target;
    }

    /// <summary>Makes Belie the screensaver, or gives Windows back what it had. Returns the backup to keep in the settings.</summary>
    public static ScreenSaverBackup? Apply(LockScreenSettings settings, bool secure, RegistryKey? root = null, bool tellWindows = true)
    {
        using var desktop = (root ?? Registry.CurrentUser).CreateSubKey(DesktopKey, writable: true);
        string Get(string name) => desktop.GetValue(name) as string ?? "";
        var changed = false;
        // Only what differs is written, so saving settings that leave the screensaver as it is touches nothing.
        void Put(string name, string value)
        {
            if (Get(name) == value && (value.Length > 0 || desktop.GetValue(name) == null)) return;
            if (value.Length > 0) desktop.SetValue(name, value); else desktop.DeleteValue(name, throwOnMissingValue: false);
            changed = true;
        }
        var backup = settings.Previous;
        if (settings.Enabled)
        {
            backup ??= new ScreenSaverBackup { Active = Get("ScreenSaveActive"), Path = Get("SCRNSAVE.EXE"), Secure = Get("ScreenSaverIsSecure"), TimeOut = Get("ScreenSaveTimeOut") };
            var path = root == null ? EnsureScreenSaver() : ScreenSaverPath;
            if (root == null) WriteDataNote(path);
            Put("SCRNSAVE.EXE", ShortPath(path));
            // With no idle time Windows never starts it by itself, and the keys still do.
            Put("ScreenSaveActive", settings.IdleMinutes > 0 ? "1" : "0");
            Put("ScreenSaveTimeOut", (Math.Max(1, settings.IdleMinutes) * 60).ToString());
            Put("ScreenSaverIsSecure", secure ? "1" : "0");
        }
        else if (backup != null)
        {
            Put("ScreenSaveActive", backup.Active); Put("SCRNSAVE.EXE", backup.Path);
            Put("ScreenSaverIsSecure", backup.Secure); Put("ScreenSaveTimeOut", backup.TimeOut);
            backup = null;
        }
        else return null;
        if (changed && tellWindows) TellWindows(desktop);
        return backup;
    }

    /// <summary>
    /// The registry alone is read at sign in; these make the change count now. They are not announced to every window:
    /// that announcement takes a fifth of a second each and makes docked bars, Belie's top bar among them, dock again.
    /// </summary>
    private static void TellWindows(RegistryKey desktop)
    {
        const uint SetActive = 0x0011, SetTimeout = 0x000F, SetSecure = 0x0077, Update = 0;
        int Number(string name) => int.TryParse(desktop.GetValue(name) as string, out var value) ? value : 0;
        SystemParametersInfo(SetTimeout, (uint)Math.Max(60, Number("ScreenSaveTimeOut")), IntPtr.Zero, Update);
        SystemParametersInfo(SetSecure, (uint)Number("ScreenSaverIsSecure"), IntPtr.Zero, Update);
        SystemParametersInfo(SetActive, (uint)Number("ScreenSaveActive"), IntPtr.Zero, Update);
    }

    /// <summary>
    /// Shows the lock screen now. With an idle time it is started as the screensaver, the same way Windows does when the
    /// computer is idle. With "Keys only" the screensaver is off, and Windows ignores the request then, so the lock screen
    /// is started directly instead. Windows' setting is never switched on for it: Windows refuses to switch it off again
    /// while the lock screen is up, and left on it would show the lock screen whenever the computer is idle. Started
    /// directly, the lock screen still locks Windows on the way out when Windows is to ask for the password. Rather than
    /// start one, a lock screen already waiting (<see cref="LockScreenStandby"/>) is shown when there is one, which is instant.
    /// </summary>
    public static async Task StartScreenSaver()
    {
        const int SysCommand = 0x0112, ScreenSave = 0xF140;
        const uint GetActive = 0x0010, GetRunning = 0x0072;
        if (!GetFlag(GetActive))
        {
            if (LockScreenStandby.TryShow())
            {
                Logger.Info("Showing the lock screen (screensaver off, so the waiting one shows it).");
                return;
            }
            Logger.Info("Showing the lock screen (screensaver off, so started directly).");
            StartDirectly();
            return;
        }
        Logger.Info("Showing the lock screen as the screensaver.");
        PostMessage(GetDesktopWindow(), SysCommand, (IntPtr)ScreenSave, IntPtr.Zero);
        for (var waited = 0; !GetFlag(GetRunning) && waited < 3000; waited += 50) await Task.Delay(50);
        if (GetFlag(GetRunning)) return;
        Logger.Warn("Windows did not start the screensaver, so it is started directly.");
        StartDirectly();

        static void StartDirectly() =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ScreenSaverPath, "/s") { UseShellExecute = false });

        static bool GetFlag(uint action)
        {
            var value = 0;
            return SystemParametersInfo(action, 0, ref value, 0) && value != 0;
        }
    }

    /// <summary>Locks the computer, as Win+L does.</summary>
    public static void Lock() => LockWorkStation();

    /// <summary>Old screensaver code splits the path at spaces, so it is stored without them when Windows can.</summary>
    private static string ShortPath(string path)
    {
        if (!path.Contains(' ') || !File.Exists(path)) return path;
        var buffer = new StringBuilder(520);
        var length = GetShortPathName(path, buffer, buffer.Capacity);
        return length > 0 && length < buffer.Capacity ? buffer.ToString() : path;
    }

    private const int LogonInteractive = 2;

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LogonUser(string user, string domain, string password, int type, int provider, out IntPtr token);
    [DllImport("advapi32.dll", EntryPoint = "LogonUserW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LogonUserPointer(string user, string domain, IntPtr password, int type, int provider, out IntPtr token);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, uint value, IntPtr data, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint action, uint value, ref int data, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool LockWorkStation();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetShortPathName(string path, StringBuilder buffer, int size);
}
