using System.Runtime.InteropServices;
using WallpaperProfiles.Infrastructure;
using Windows.Devices.Radios;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;

namespace WallpaperProfiles.Engine;

/// <param name="Bars">Signal from 0 to 4.</param>
/// <param name="Saved">Windows knows its password, so it joins with a click.</param>
internal sealed record WifiNetwork(string Name, int Bars, bool Secured, bool Saved);

/// <param name="On">Whether the Wi-Fi radio is on; null without Wi-Fi.</param>
/// <param name="Connected">The network in use, or null.</param>
/// <param name="Hidden">Windows found networks but hid their names, which it does until desktop apps may use location.</param>
internal sealed record WifiState(bool? On, string? Connected, int Bars, IReadOnlyList<WifiNetwork> Networks, bool Hidden, bool Wired);

/// <summary>The Wi-Fi networks around, and joining and leaving them, for the bar's Wi-Fi panel.</summary>
internal static class WifiNetworks
{
    private static WiFiAdapter? _adapter;

    private static async Task<WiFiAdapter?> AdapterAsync()
    {
        if (_adapter != null) return _adapter;
        if (await WiFiAdapter.RequestAccessAsync() != WiFiAccessStatus.Allowed) { Logger.Warn("Windows did not let Belie use Wi-Fi."); return null; }
        return _adapter = (await WiFiAdapter.FindAllAdaptersAsync()).FirstOrDefault();
    }

    private static async Task<Radio?> RadioAsync()
    {
        try { return (await Radio.GetRadiosAsync()).FirstOrDefault(radio => radio.Kind == RadioKind.WiFi); }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { return null; }
    }

    public static async Task<WifiState> ReadAsync(bool scan = true)
    {
        var wired = false;
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            wired = profile != null && !profile.IsWlanConnectionProfile && !profile.IsWwanConnectionProfile && profile.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None;
            var radio = await RadioAsync();
            var adapter = await AdapterAsync();
            if (radio == null && adapter == null) return new WifiState(null, null, 0, Array.Empty<WifiNetwork>(), false, wired);
            var on = radio?.State != RadioState.Off;
            if (!on || adapter == null) return new WifiState(on, null, 0, Array.Empty<WifiNetwork>(), false, wired);
            string? connected = null;
            var bars = 0;
            if (await adapter.NetworkAdapter.GetConnectedProfileAsync() is { IsWlanConnectionProfile: true } current)
            {
                var ssid = current.WlanConnectionProfileDetails.GetConnectedSsid();
                connected = ssid.Length > 0 ? ssid : current.ProfileName;
                bars = current.GetSignalBars() ?? 3;
            }
            if (scan) await adapter.ScanAsync();
            var saved = NetworkInformation.GetConnectionProfiles().Where(known => known.IsWlanConnectionProfile).Select(known => known.ProfileName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var report = adapter.NetworkReport.AvailableNetworks;
            var hidden = report.Count > 0 && report.All(network => network.Ssid.Length == 0);
            var networks = report.Where(network => network.Ssid.Length > 0 && !network.Ssid.Equals(connected, StringComparison.Ordinal))
                .GroupBy(network => network.Ssid)
                .Select(same => same.MaxBy(network => network.SignalBars)!)
                .Select(network => new WifiNetwork(network.Ssid, Math.Min((int)network.SignalBars, 4),
                    network.SecuritySettings.NetworkAuthenticationType is not (NetworkAuthenticationType.Open80211 or NetworkAuthenticationType.None),
                    saved.Contains(network.Ssid)))
                .OrderByDescending(network => network.Saved).ThenByDescending(network => network.Bars).ThenBy(network => network.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            return new WifiState(true, connected, bars, networks, hidden, wired);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            Logger.Warn("Wi-Fi networks could not be read: " + ex.Message);
            return new WifiState(null, null, 0, Array.Empty<WifiNetwork>(), false, wired);
        }
    }

    /// <summary>Joins a network, with its password when Windows does not know it. Returns why it failed, or null.</summary>
    public static async Task<string?> ConnectAsync(string name, string? password)
    {
        try
        {
            if (await AdapterAsync() is not { } adapter) return "Windows did not let Belie use Wi-Fi.";
            var network = adapter.NetworkReport.AvailableNetworks.Where(found => found.Ssid == name).MaxBy(found => found.SignalBars);
            if (network == null) { await adapter.ScanAsync(); network = adapter.NetworkReport.AvailableNetworks.Where(found => found.Ssid == name).MaxBy(found => found.SignalBars); }
            if (network == null) return $"{name} is out of reach now.";
            var result = password == null
                ? await adapter.ConnectAsync(network, WiFiReconnectionKind.Automatic)
                : await adapter.ConnectAsync(network, WiFiReconnectionKind.Automatic, new PasswordCredential { Password = password });
            return result.ConnectionStatus switch
            {
                WiFiConnectionStatus.Success => null,
                WiFiConnectionStatus.InvalidCredential => "That password did not work.",
                WiFiConnectionStatus.NetworkNotAvailable => $"{name} is out of reach now.",
                WiFiConnectionStatus.Timeout => $"{name} did not answer.",
                WiFiConnectionStatus.AccessRevoked => "Windows did not let Belie use Wi-Fi.",
                _ => $"{name} could not be joined."
            };
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            Logger.Warn("Joining a Wi-Fi network failed: " + ex.Message);
            return $"{name} could not be joined.";
        }
    }

    public static async Task DisconnectAsync()
    {
        try { (await AdapterAsync())?.Disconnect(); }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { Logger.Warn("Leaving the Wi-Fi network failed: " + ex.Message); }
    }

    /// <summary>Turns the Wi-Fi radio on or off.</summary>
    public static async Task TogglePowerAsync()
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) { Logger.Warn("Windows did not let Belie change Wi-Fi."); return; }
            if (await RadioAsync() is { } radio) await radio.SetStateAsync(radio.State == RadioState.On ? RadioState.Off : RadioState.On);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { Logger.Warn("Wi-Fi could not be changed: " + ex.Message); }
    }
}
