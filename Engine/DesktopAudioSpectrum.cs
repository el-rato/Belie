using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;
using WallpaperProfiles.Infrastructure;

namespace WallpaperProfiles.Engine;

// Loopback samples stay in memory and are discarded after spectrum analysis.
internal sealed class DesktopAudioSpectrum : IDisposable
{
    private readonly Func<MMDevice> _findDevice;
    private MMDeviceEnumerator? _devices;
    private MMDevice? _device;
    private WasapiLoopbackCapture? _capture;
    private readonly SpectrumAnalyzer _analyzer = new();
    private volatile bool _stopped;
    private DateTime _nextDeviceCheck;
    public string? Error { get; private set; }

    internal DesktopAudioSpectrum(Func<MMDevice>? findDevice = null)
        => _findDevice = findDevice ?? (() => (_devices ??= new()).GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia));

    [ThreadStatic] private static DesktopAudioSpectrum? _shared;
    [ThreadStatic] private static int _users;

    /// <summary>However many visualizers a thread shows, they listen once. Every Rent needs its Return.</summary>
    public static DesktopAudioSpectrum Rent() { _users++; return _shared ??= new DesktopAudioSpectrum(); }

    public static void Return()
    {
        if (_users == 0 || --_users > 0) return;
        _shared?.Dispose(); _shared = null;
    }

    public float[] Read()
    {
        if (DateTime.UtcNow >= _nextDeviceCheck)
        {
            _nextDeviceCheck = DateTime.UtcNow.AddSeconds(3);
            MMDevice? selected = null;
            try
            {
                selected = _findDevice();
                if (_capture == null || _stopped || selected.ID != _device?.ID)
                {
                    Stop();
                    _device = selected; selected = null;
                    _capture = new WasapiLoopbackCapture(_device) { WaveFormat = new WaveFormat(SpectrumAnalyzer.SampleRate, 16, 2) };
                    _capture.DataAvailable += Samples;
                    _capture.RecordingStopped += Stopped;
                    _stopped = false;
                    _capture.StartRecording();
                }
                Error = null;
            }
            // Any kind: .NET turns some Windows audio errors into ordinary exceptions, such as E_POINTER into a
            // NullReferenceException. One that escapes stops the visualizer's timer and the refresh of every widget.
            catch (Exception ex)
            {
                if (Error == null) Logger.Error("Listening to the desktop sound failed; trying again every few seconds.", ex);
                Stop();
                Error = "Audio unavailable · reconnect your speakers or headphones";
            }
            finally { selected?.Dispose(); }
        }
        return _analyzer.Read(Environment.TickCount64);
    }

    private void Samples(object? sender, WaveInEventArgs e) => _analyzer.AddPcm16Stereo(e.Buffer, e.BytesRecorded, Environment.TickCount64);
    private void Stopped(object? sender, StoppedEventArgs e) => _stopped = true;

    private void Stop()
    {
        if (_capture != null)
        {
            _capture.DataAvailable -= Samples; _capture.RecordingStopped -= Stopped;
        }
        // Let go of both first, so a device that fails to close is not tried again for ever.
        var capture = _capture; var device = _device;
        _capture = null; _device = null;
        Close(capture); Close(device);
        _analyzer.Clear();
    }

    private static void Close(IDisposable? item)
    {
        try { item?.Dispose(); }
        catch (Exception ex) { Logger.Error("Closing the sound device failed.", ex); }
    }

    public void Dispose() { Stop(); Close(_devices); _devices = null; }
}

internal sealed class SpectrumAnalyzer
{
    internal const int SampleRate = 44100;
    internal const int BarCount = 56;
    private const int FftSize = 2048;
    private static readonly float[] Window = Enumerable.Range(0, FftSize).Select(i => (float)FastFourierTransform.HannWindow(i, FftSize)).ToArray();
    private static readonly (int Low, int High)[] Bins = Enumerable.Range(0, BarCount).Select(band =>
    {
        var low = Math.Clamp((int)(45 * Math.Pow(16000d / 45, band / (double)BarCount) * FftSize / SampleRate), 1, FftSize / 2 - 1);
        return (low, Math.Clamp((int)(45 * Math.Pow(16000d / 45, (band + 1d) / BarCount) * FftSize / SampleRate), low + 1, FftSize / 2));
    }).ToArray();
    private readonly object _gate = new();
    private readonly Complex[] _fft = new Complex[FftSize];
    private readonly float[] _bands = new float[BarCount];
    private int _position;
    private long _lastSamples;

    public void AddPcm16Stereo(byte[] buffer, int count, long timestamp)
    {
        lock (_gate)
        {
            for (var offset = 0; offset + 3 < Math.Min(count, buffer.Length); offset += 4)
            {
                var left = BitConverter.ToInt16(buffer, offset) / 32768f;
                var right = BitConverter.ToInt16(buffer, offset + 2) / 32768f;
                // Select the stronger channel so opposite-phase stereo does not cancel.
                var sample = Math.Abs(left) >= Math.Abs(right) ? left : right;
                _fft[_position].X = sample * Window[_position];
                _fft[_position].Y = 0;
                if (++_position != FftSize) continue;
                _position = 0;
                FastFourierTransform.FFT(true, 11, _fft);
                for (var band = 0; band < BarCount; band++)
                {
                    var (low, high) = Bins[band];
                    double peak = 0;
                    for (var bin = low; bin < high; bin++) peak = Math.Max(peak, Math.Sqrt(_fft[bin].X * _fft[bin].X + _fft[bin].Y * _fft[bin].Y));
                    _bands[band] = (float)Math.Clamp((20 * Math.Log10(Math.Max(peak, 1e-8)) + 65) / 55, 0, 1);
                }
                _lastSamples = timestamp;
            }
        }
    }

    public float[] Read(long timestamp)
    {
        lock (_gate) return timestamp - _lastSamples > 250 ? new float[BarCount] : (float[])_bands.Clone();
    }

    public void Clear()
    {
        lock (_gate) { Array.Clear(_fft); Array.Clear(_bands); _position = 0; _lastSamples = 0; }
    }
}
