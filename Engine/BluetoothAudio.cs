using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using WallpaperProfiles.Infrastructure;

namespace WallpaperProfiles.Engine;

/// <summary>
/// Connects and disconnects paired Bluetooth headphones and speakers, which Windows offers no plain API for. Every Bluetooth
/// audio device has a kernel-streaming filter behind its sound endpoints, and that filter takes a one-shot "reconnect" or
/// "disconnect" request, the same one Windows' own Connect button sends.
/// </summary>
internal static class BluetoothAudio
{
    private static readonly Guid BtAudioProperties = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D");
    private const int OneShotReconnect = 0, OneShotDisconnect = 1, PropertyGet = 1, AllContexts = 23;

    /// <summary>The paired Bluetooth devices that play or record sound, so the panel can connect them itself.</summary>
    public static IReadOnlySet<string> Names() => Filters().Select(filter => filter.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether an endpoint's device name belongs to the paired device of that name.</summary>
    internal static bool Matches(string endpoint, string device) =>
        endpoint.Equals(device, StringComparison.OrdinalIgnoreCase) || endpoint.StartsWith(device + " ", StringComparison.OrdinalIgnoreCase);

    /// <summary>Asks the device to connect or disconnect. Returns false when it has no Bluetooth audio filter to ask.</summary>
    public static bool Request(string device, bool connect)
    {
        var filters = Filters().Where(filter => Matches(filter.Name, device)).Select(filter => filter.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (filters.Count == 0) return false;
        var asked = false;
        var enumerator = (IDeviceEnumerator)OpenEnumerator();
        try
        {
            foreach (var id in filters)
            {
                IDevice? filter = null;
                object? control = null;
                try
                {
                    if (enumerator.GetDevice(id, out filter) != 0 || filter == null) continue;
                    var iid = typeof(IKsControl).GUID;
                    if (filter.Activate(ref iid, AllContexts, IntPtr.Zero, out control) != 0 || control is not IKsControl ks) continue;
                    var property = new KsProperty { Set = BtAudioProperties, Id = connect ? OneShotReconnect : OneShotDisconnect, Flags = PropertyGet };
                    var result = ks.KsProperty(ref property, Marshal.SizeOf<KsProperty>(), IntPtr.Zero, 0, out _);
                    if (result == 0) asked = true;
                    else Logger.Warn($"Bluetooth {(connect ? "connect" : "disconnect")} of {device} was refused: 0x{result:X8}");
                }
                finally
                {
                    if (control != null && Marshal.IsComObject(control)) Marshal.ReleaseComObject(control);
                    if (filter != null) Marshal.ReleaseComObject(filter);
                }
            }
        }
        finally { Marshal.ReleaseComObject(enumerator); }
        return asked;
    }

    /// <summary>Each Bluetooth audio endpoint's device name and the kernel-streaming filter behind it.</summary>
    private static List<(string Name, string Id)> Filters()
    {
        var found = new List<(string, string)>();
        try
        {
            using var devices = new MMDeviceEnumerator();
            foreach (var endpoint in devices.EnumerateAudioEndPoints(DataFlow.All, DeviceState.Active | DeviceState.Unplugged))
                using (endpoint)
                    try
                    {
                        var topology = endpoint.DeviceTopology;
                        if (topology.ConnectorCount == 0) continue;
                        var id = topology.GetConnector(0).ConnectedToDeviceId;
                        if (IsBluetooth(id) && endpoint.DeviceFriendlyName is { Length: > 0 } name) found.Add((name, id));
                    }
                    catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException) { } // Not wired to a filter.
        }
        catch (COMException ex) { Logger.Warn("The sound devices could not be read for Bluetooth: " + ex.Message); }
        return found;
    }

    internal static bool IsBluetooth(string filter) =>
        filter.Contains("BTHENUM", StringComparison.OrdinalIgnoreCase) || filter.Contains("BTHHFENUM", StringComparison.OrdinalIgnoreCase)
        || filter.Contains("BTHLE", StringComparison.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential)]
    private struct KsProperty { public Guid Set; public int Id; public int Flags; }

    /// <summary>
    /// Windows' device enumerator in a wrapper of its own. Windows hands out one shared enumerator per process and .NET one
    /// wrapper per object, typed by whoever asked first, so a plain "new" fails while NAudio (the visualizer, say) holds it,
    /// and would make NAudio's fail in turn.
    /// </summary>
    internal static object OpenEnumerator()
    {
        var type = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        var wanted = typeof(IDeviceEnumerator).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(ref type, IntPtr.Zero, AllContexts, ref wanted, out var pointer));
        try { return Marshal.GetUniqueObjectForIUnknown(pointer); }
        finally { Marshal.Release(pointer); }
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid type, IntPtr outer, int context, ref Guid wanted, out IntPtr result);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IntPtr device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IKsControl
    {
        [PreserveSig] int KsProperty(ref KsProperty property, int length, IntPtr data, int dataLength, out int returned);
    }
}
