using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using WallpaperProfiles.Infrastructure;

namespace WallpaperProfiles.Engine;

/// <summary>A playback or recording device, or an app that is playing.</summary>
/// <param name="Id">The device's id, or the app's session id.</param>
/// <param name="Volume">From 0 to 1.</param>
internal sealed record AudioPart(string Id, string Name, string About, float Volume, bool Muted, bool Default);

internal sealed record AudioState(IReadOnlyList<AudioPart> Outputs, IReadOnlyList<AudioPart> Inputs, IReadOnlyList<AudioPart> Apps)
{
    public AudioPart? Output => Outputs.FirstOrDefault(part => part.Default);
    public static readonly AudioState Empty = new(Array.Empty<AudioPart>(), Array.Empty<AudioPart>(), Array.Empty<AudioPart>());
}

/// <summary>The devices and apps of Windows' volume mixer, for the bar's volume panel.</summary>
internal static class AudioMixer
{
    public static AudioState Read()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            var outputs = Devices(devices, DataFlow.Render);
            var inputs = Devices(devices, DataFlow.Capture);
            var apps = new List<AudioPart>();
            if (devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                using var output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var manager = output.AudioSessionManager;
                manager.RefreshSessions();
                var sessions = manager.Sessions;
                for (var i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    if (session.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired) continue;
                    var system = session.IsSystemSoundsSession;
                    var name = system ? "System sounds" : NameOf(session);
                    if (name.Length == 0 || apps.Any(app => app.Name == name)) continue;
                    apps.Add(new AudioPart(session.GetSessionInstanceIdentifier, name, system ? "Windows" : "",
                        session.SimpleAudioVolume.Volume, session.SimpleAudioVolume.Mute, false));
                }
            }
            return new AudioState(outputs, inputs, apps.OrderBy(app => app.Name == "System sounds").ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
        }
        catch (COMException ex) { Logger.Warn("The volume mixer could not be read: " + ex.Message); return AudioState.Empty; }
    }

    /// <summary>
    /// Only the default playback device's volume, for the system panel. Listing every device with its name takes Windows
    /// the best part of a second, which the bar would otherwise wait for on each click; this takes a few milliseconds.
    /// </summary>
    public static AudioState ReadOutput()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            if (!devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return AudioState.Empty;
            using var output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var volume = output.AudioEndpointVolume;
            return AudioState.Empty with { Outputs = new[] { new AudioPart(output.ID, "", "", volume.MasterVolumeLevelScalar, volume.Mute, true) } };
        }
        catch (COMException ex) { Logger.Warn("The volume could not be read: " + ex.Message); return AudioState.Empty; }
    }

    private static List<AudioPart> Devices(MMDeviceEnumerator devices, DataFlow flow)
    {
        var chosen = devices.HasDefaultAudioEndpoint(flow, Role.Multimedia) ? devices.GetDefaultAudioEndpoint(flow, Role.Multimedia).ID : "";
        var result = new List<AudioPart>();
        foreach (var device in devices.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            using (device)
            {
                string name = device.FriendlyName, about = "";
                try { (name, about) = (device.DeviceFriendlyName, device.FriendlyName); } catch (COMException) { }
                // "Speakers (Realtek Audio)" reads better as "Speakers", with the rest under it.
                var open = about.IndexOf(" (", StringComparison.Ordinal);
                if (open > 0 && about.EndsWith(')')) (name, about) = (about[..open], about[(open + 2)..^1]);
                result.Add(new AudioPart(device.ID, name, about, device.AudioEndpointVolume.MasterVolumeLevelScalar, device.AudioEndpointVolume.Mute, device.ID == chosen));
            }
        }
        return result.OrderByDescending(part => part.Default).ThenBy(part => part.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string NameOf(AudioSessionControl session)
    {
        if (session.DisplayName is { Length: > 0 } shown && !shown.StartsWith('@')) return shown;
        try
        {
            using var process = Process.GetProcessById((int)session.GetProcessID);
            var file = process.MainModule?.FileName;
            var described = file != null ? FileVersionInfo.GetVersionInfo(file).FileDescription : null;
            var name = described is { Length: > 0 } ? described : process.ProcessName;
            return name.Length > 40 ? name[..40] : name;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return ""; }
    }

    public static void SetDevice(string id, float? volume = null, bool? muted = null) => WithDevice(id, device =>
    {
        if (volume is { } level) device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(level, 0, 1);
        if (muted is { } mute) device.AudioEndpointVolume.Mute = mute;
    });

    public static void SetApp(string id, float? volume = null, bool? muted = null)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var sessions = output.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                if (sessions[i].GetSessionInstanceIdentifier != id) continue;
                if (volume is { } level) sessions[i].SimpleAudioVolume.Volume = Math.Clamp(level, 0, 1);
                if (muted is { } mute) sessions[i].SimpleAudioVolume.Mute = mute;
            }
        }
        catch (COMException) { } // The app stopped playing.
    }

    private static void WithDevice(string id, Action<MMDevice> action)
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            using var device = devices.GetDevice(id);
            action(device);
        }
        catch (COMException) { } // The device was just removed.
    }

    /// <summary>Makes a device the one Windows plays through, or records from, for everything.</summary>
    public static void MakeDefault(string id)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            foreach (var role in new[] { 0, 1, 2 }) Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role));
            Marshal.ReleaseComObject(policy);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { Logger.Warn("The sound device could not be changed: " + ex.Message); }
    }

    // Windows' own way to change the default device, which its sound settings use; it has been the same since Windows 7.
    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(); [PreserveSig] int GetDeviceFormat(); [PreserveSig] int ResetDeviceFormat(); [PreserveSig] int SetDeviceFormat();
        [PreserveSig] int GetProcessingPeriod(); [PreserveSig] int SetProcessingPeriod(); [PreserveSig] int GetShareMode(); [PreserveSig] int SetShareMode();
        [PreserveSig] int GetPropertyValue(); [PreserveSig] int SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
        [PreserveSig] int SetEndpointVisibility();
    }
}
