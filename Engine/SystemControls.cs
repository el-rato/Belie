using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using WallpaperProfiles.Infrastructure;

namespace WallpaperProfiles.Engine;

/// <summary>Screen brightness and the power buttons, for the bar's system panel.</summary>
internal static class SystemControls
{
    /// <summary>The built-in screen's brightness from 0 to 100, or null for screens Windows cannot dim, such as most monitors.</summary>
    public static int? Brightness()
    {
        try
        {
            using var search = new ManagementObjectSearcher(new ManagementScope(@"root\WMI"), new SelectQuery("WmiMonitorBrightness"));
            foreach (ManagementObject screen in search.Get()) using (screen) return Convert.ToInt32(screen["CurrentBrightness"]);
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { }
        return null;
    }

    public static void SetBrightness(int percent)
    {
        try
        {
            using var search = new ManagementObjectSearcher(new ManagementScope(@"root\WMI"), new SelectQuery("WmiMonitorBrightnessMethods"));
            foreach (ManagementObject screen in search.Get())
                using (screen) screen.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)Math.Clamp(percent, 0, 100) });
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException) { Logger.Warn("The brightness could not be changed: " + ex.Message); }
    }

    public enum Power { Lock, Sleep, SignOut, Restart, ShutDown }

    public static void Do(Power action)
    {
        try
        {
            switch (action)
            {
                case Power.Lock: LockWorkStation(); break;
                case Power.Sleep: SetSuspendState(false, false, false); break;
                case Power.SignOut: Run("shutdown", "/l"); break;
                case Power.Restart: Run("shutdown", "/r /t 0"); break;
                case Power.ShutDown: Run("shutdown", "/s /t 0"); break;
            }
        }
        catch (Exception ex) { Logger.Warn($"{action} failed: {ex.Message}"); }
    }

    private static void Run(string file, string arguments) =>
        Process.Start(new ProcessStartInfo(file, arguments) { CreateNoWindow = true, UseShellExecute = false })?.Dispose();

    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] private static extern bool SetSuspendState(bool hibernate, bool force, bool wakeEventsDisabled);
}
