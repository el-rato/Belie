using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using WallpaperProfiles.Infrastructure;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace WallpaperProfiles.Engine;

/// <param name="Network">The Wi-Fi network's name, "Ethernet", or null when offline.</param>
/// <param name="Bars">Wi-Fi signal from 0 to 5; 5 for a wired connection.</param>
/// <param name="Bluetooth">Whether the Bluetooth radio is on; null without one.</param>
/// <param name="Devices">Bluetooth devices connected now.</param>
/// <param name="MicMuted">Whether the microphone is muted; null without one.</param>
/// <param name="Device">The first connected Bluetooth device's name.</param>
/// <param name="Kind">What that device is, for its icon.</param>
internal sealed record ConnectionSnapshot(string? Network, int Bars, bool Wireless, bool? Bluetooth, int Devices, bool? MicMuted,
    string? Device = null, DeviceKind Kind = DeviceKind.Other, bool? WifiOn = null);

internal enum DeviceKind { Other, Headphones, Speaker, Phone, Mouse, Keyboard, Controller }

/// <param name="Audio">Headphones or a speaker, which the panel connects and disconnects itself.</param>
internal sealed record PairedDevice(string Name, DeviceKind Kind, bool Connected, bool Audio = false);

/// <summary>Wi-Fi, Bluetooth and microphone readings for the bar.</summary>
internal static class Connections
{
    public static async Task<ConnectionSnapshot> ReadAsync(bool network, bool bluetooth, bool mic)
    {
        var (name, bars, wireless) = network ? ReadNetwork() : (null, 0, false);
        var (on, devices, device, kind) = bluetooth ? await ReadBluetoothAsync() : (null, 0, null, DeviceKind.Other);
        bool? wifi = null;
        if (network)
            try { wifi = (await Radio.GetRadiosAsync()).FirstOrDefault(radio => radio.Kind == RadioKind.WiFi) is { } radio ? radio.State == RadioState.On : null; }
            catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { }
        return new ConnectionSnapshot(name, bars, wireless, on, devices, mic ? ReadMic() : null, device, kind, wifi);
    }

    private static (string? Name, int Bars, bool Wireless) ReadNetwork()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile == null || profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.None) return (null, 0, false);
            // The profile name needs no location permission, unlike the SSID, and is the same for most networks.
            if (profile.IsWlanConnectionProfile) return (profile.ProfileName, profile.GetSignalBars() ?? 3, true);
            return ("Ethernet", 5, false);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { return (null, 0, false); }
    }

    private static async Task<Radio?> BluetoothRadioAsync()
    {
        try { return (await Radio.GetRadiosAsync()).FirstOrDefault(radio => radio.Kind == RadioKind.Bluetooth); }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { return null; }
    }

    private static async Task<(bool? On, int Devices, string? Device, DeviceKind Kind)> ReadBluetoothAsync()
    {
        var radio = await BluetoothRadioAsync();
        if (radio == null) return (null, 0, null, DeviceKind.Other);
        if (radio.State != RadioState.On) return (false, 0, null, DeviceKind.Other);
        try
        {
            // Earbuds and mice are often Bluetooth LE, which the classic list leaves out.
            var classic = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
            var low = await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected));
            var names = classic.Concat(low).Select(device => device.Name).Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (names.Count == 0) return (true, 0, null, DeviceKind.Other);
            var kind = DeviceKind.Other;
            if (classic.Count > 0 && await BluetoothDevice.FromIdAsync(classic[0].Id) is { } first)
            {
                using (first) kind = KindOf(first.ClassOfDevice);
                if (first.Name.Length > 0) names.Remove(first.Name); names.Insert(0, first.Name.Length > 0 ? first.Name : names[0]);
            }
            if (kind == DeviceKind.Other) kind = KindOf(names[0]);
            return (true, names.Count, names[0], kind);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException) { return (true, 0, null, DeviceKind.Other); }
    }

    /// <summary>The Bluetooth devices paired with this computer, connected ones first.</summary>
    public static async Task<IReadOnlyList<PairedDevice>> PairedAsync()
    {
        try
        {
            if (await BluetoothRadioAsync() is not { State: RadioState.On }) return Array.Empty<PairedDevice>();
            var connected = await ConnectedNamesAsync();
            var audio = BluetoothAudio.Names();
            bool Plays(string name) => audio.Any(endpoint => BluetoothAudio.Matches(endpoint, name));
            var result = new List<PairedDevice>();
            foreach (var device in await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)))
            {
                if (device.Name.Length == 0 || result.Any(known => known.Name.Equals(device.Name, StringComparison.OrdinalIgnoreCase))) continue;
                var kind = DeviceKind.Other;
                try { if (await BluetoothDevice.FromIdAsync(device.Id) is { } classic) using (classic) kind = KindOf(classic.ClassOfDevice); }
                catch (Exception ex) when (ex is COMException or ArgumentException) { }
                result.Add(new PairedDevice(device.Name, kind == DeviceKind.Other ? KindOf(device.Name) : kind, connected.Contains(device.Name), Plays(device.Name)));
            }
            foreach (var device in await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)))
                if (device.Name.Length > 0 && !result.Any(known => known.Name.Equals(device.Name, StringComparison.OrdinalIgnoreCase)))
                    result.Add(new PairedDevice(device.Name, KindOf(device.Name), connected.Contains(device.Name), Plays(device.Name)));
            return result.OrderByDescending(device => device.Connected).ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).Take(12).ToList();
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException)
        {
            Logger.Warn("The paired Bluetooth devices could not be read: " + ex.Message);
            return Array.Empty<PairedDevice>();
        }
    }

    private static async Task<HashSet<string>> ConnectedNamesAsync() =>
        (await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)))
            .Concat(await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)))
            .Select(device => device.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Connects or disconnects a paired Bluetooth audio device, and waits a while for it to do so.
    /// Returns why it did not, or null.
    /// </summary>
    public static async Task<string?> SetConnectedAsync(string name, bool connect)
    {
        try
        {
            if (!BluetoothAudio.Request(name, connect)) return $"Windows connects {name} in its Bluetooth settings.";
            // The request returns at once; the device takes a few seconds to answer, or never does when it is off or away.
            for (var waited = 0; waited < 12_000; waited += 400)
            {
                await Task.Delay(400);
                if ((await ConnectedNamesAsync()).Contains(name) == connect) return null;
            }
            return connect ? $"{name} did not answer. Is it on and nearby?" : $"{name} stayed connected.";
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or ArgumentException or InvalidCastException)
        {
            Logger.Warn($"Bluetooth {(connect ? "connect" : "disconnect")} of {name} failed: " + ex.Message);
            return connect ? $"{name} could not be connected." : $"{name} could not be disconnected.";
        }
    }

    private static DeviceKind KindOf(BluetoothClassOfDevice type) => type.MajorClass switch
    {
        BluetoothMajorClass.AudioVideo => type.MinorClass is BluetoothMinorClass.AudioVideoLoudspeaker or BluetoothMinorClass.AudioVideoHifiAudioDevice
            or BluetoothMinorClass.AudioVideoPortableAudio or BluetoothMinorClass.AudioVideoCarAudio ? DeviceKind.Speaker : DeviceKind.Headphones,
        BluetoothMajorClass.Phone => DeviceKind.Phone,
        BluetoothMajorClass.Peripheral => type.MinorClass switch
        {
            BluetoothMinorClass.PeripheralJoystick or BluetoothMinorClass.PeripheralGamepad => DeviceKind.Controller,
            _ => ((int)type.MinorClass & 0x10) != 0 ? DeviceKind.Keyboard : ((int)type.MinorClass & 0x20) != 0 ? DeviceKind.Mouse : DeviceKind.Other
        },
        _ => DeviceKind.Other
    };

    /// <summary>Guesses from the name, for devices that do not say what they are.</summary>
    internal static DeviceKind KindOf(string name)
    {
        var lower = name.ToLowerInvariant();
        bool Has(params string[] words) => words.Any(lower.Contains);
        return Has("headphone", "headset", "buds", "pods", "earphone", "wh-", "wf-") ? DeviceKind.Headphones
            : Has("speaker", "soundbar", "boom", "flip", "charge") ? DeviceKind.Speaker
            : Has("phone", "iphone", "galaxy", "pixel", "android") ? DeviceKind.Phone
            : Has("mouse", "mx master", "trackpad") ? DeviceKind.Mouse
            : Has("keyboard", "keys") ? DeviceKind.Keyboard
            : Has("controller", "gamepad", "xbox", "dualsense", "dualshock", "joy-con") ? DeviceKind.Controller
            : DeviceKind.Other;
    }

    /// <summary>Turns the Bluetooth radio on or off.</summary>
    public static async Task ToggleBluetoothAsync()
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) { Logger.Warn("Windows did not let Belie change Bluetooth."); return; }
            if (await BluetoothRadioAsync() is { } radio)
                await radio.SetStateAsync(radio.State == RadioState.On ? RadioState.Off : RadioState.On);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { Logger.Warn("Bluetooth could not be changed: " + ex.Message); }
    }

    private static bool? ReadMic()
    {
        bool? muted = null;
        WithMic(volume => muted = volume.Mute);
        return muted;
    }

    public static void ToggleMic() => WithMic(volume => volume.Mute = !volume.Mute);

    private static void WithMic(Action<AudioEndpointVolume> action)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            action(device.AudioEndpointVolume);
        }
        catch (COMException) { } // No microphone, or it was just removed.
    }
}
