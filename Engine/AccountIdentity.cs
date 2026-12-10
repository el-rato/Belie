using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace WallpaperProfiles.Engine;

/// <summary>The signed in person's name and Windows account picture, for the lock screen's greeting.</summary>
internal static class AccountIdentity
{
    /// <summary>The name Windows shows for the account, or the account name made readable ("USER" becomes "User").</summary>
    public static string Name()
    {
        try
        {
            var size = 256u;
            var buffer = new StringBuilder((int)size);
            if (GetUserNameEx(3, buffer, ref size) && buffer.ToString().Trim() is { Length: > 0 } display) return display;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        return Readable(Environment.UserName);
    }

    internal static string Readable(string account)
    {
        account = account.Trim();
        if (account.Length == 0) return "there";
        return account.Any(char.IsLower) ? account : CultureInfo.CurrentCulture.TextInfo.ToTitleCase(account.ToLowerInvariant());
    }

    /// <summary>The largest account picture Windows keeps for this account, or null when it has none.</summary>
    public static string? Picture()
    {
        try
        {
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (sid == null) return null;
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\" + sid);
            if (key == null) return null;
            foreach (var name in new[] { "Image448", "Image424", "Image240", "Image208", "Image192", "Image96" })
                if (key.GetValue(name) is string path && File.Exists(path)) return path;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return null;
    }

    [DllImport("secur32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserNameEx(int format, StringBuilder name, ref uint size);
}
