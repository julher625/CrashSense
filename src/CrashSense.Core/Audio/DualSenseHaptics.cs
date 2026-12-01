using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace CrashSense.Core.Audio;

/// <summary>
/// Plays sound on the DualSense's haptic actuators. Over USB the controller is a 4-channel sound card:
/// channels 1-2 go to its speaker / headphone jack, channels 3-4 drive the left and right haptic motors.
/// Feed it stereo audio with <see cref="Push"/>; it is only heard (felt) while <see cref="Active"/> is true.
/// </summary>
public sealed class DualSenseHaptics : IDisposable
{
    private readonly WasapiOut _output;
    private readonly HapticProvider _provider;

    public string DeviceName { get; }

    private DualSenseHaptics(MMDevice device, HapticSettings settings)
    {
        DeviceName = device.FriendlyName;
        WaveFormat mix = device.AudioClient.MixFormat;
        _provider = new HapticProvider(mix, settings);
        _output = new WasapiOut(device, AudioClientShareMode.Shared, true, 30);
        _output.Init(_provider);
        _output.Play();
    }

    /// <summary>Finds the DualSense's speaker endpoint (USB only) and starts streaming silence to it.</summary>
    public static DualSenseHaptics? TryOpen(HapticSettings settings, out string? error)
    {
        error = null;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            MMDevice? device = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
                .FirstOrDefault(d => d.FriendlyName.Contains("DualSense", StringComparison.OrdinalIgnoreCase)
                    || d.FriendlyName.Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase));
            if (device is null)
            {
                error = "No hay audio del DualSense (la háptica por sonido solo funciona por cable USB).";
                return null;
            }
            if (device.AudioClient.MixFormat.Channels < 4)
            {
                error = $"El audio del DualSense tiene {device.AudioClient.MixFormat.Channels} canales; hacen falta 4.";
                return null;
            }
            return new DualSenseHaptics(device, settings);
        }
        catch (Exception ex)
        {
            error = $"No se pudo abrir el audio del DualSense: {ex.Message}";
            return null;
        }
    }

    /// <summary>When false the motors get silence (with a short fade, so there's no click).</summary>
    public bool Active
    {
        get => _provider.Active;
        set => _provider.Active = value;
    }

    /// <summary>Interleaved 48 kHz stereo float samples, e.g. from <see cref="ProcessAudioCapture"/>.</summary>
    public void Push(float[] stereo, int count) => _provider.Push(stereo, count);

    /// <summary>Changes strength and filter on the fly.</summary>
    public void Update(HapticSettings settings) => _provider.Update(settings);

    /// <summary>Peak level sent to the motors since the last call (0-1), for the status line.</summary>
    public float TakePeak() => _provider.TakePeak();

    /// <summary>Plays a test pattern straight away (ignores <see cref="Active"/>), for checking the hardware.</summary>
    public void PlayTestTone(double frequencyHz, TimeSpan duration) => _provider.Tone(frequencyHz, duration);

    public void Dispose()
    {
        _output.Stop();
        _output.Dispose();
    }
}

/// <summary>How the game audio is turned into haptics.</summary>
public sealed record HapticSettings(double Gain = 2.0, double LowPassHz = 800);

/// <summary>Builds the 4-channel stream: silence on 1-2, filtered and amplified game audio on 3-4.</summary>
internal sealed class HapticProvider : IWaveProvider
{
    private const int InputRate = ProcessAudioCapture.SampleRate;
    private const int MaxBufferedFrames = InputRate / 5;   // 200 ms: beyond this we are drifting, drop the oldest
    private const int TargetBufferedFrames = InputRate / 20; // 50 ms

    private readonly object _lock = new();
    private readonly float[] _ring = new float[InputRate * 2 * 2]; // 1 s of stereo
    private HapticSettings _settings;
    private readonly int _channels;
    private readonly bool _float;
    private readonly double _step;
    private double _lowPassAlpha;
    private float _peak;
    private int _readIndex;
    private int _writeIndex;
    private int _buffered; // frames
    private double _fraction;
    private float _gain; // ramps towards 0 or 1
    private float _lpLeft, _lpRight;
    private double _tonePhase;
    private double _toneHz;
    private long _toneFramesLeft;

    public HapticProvider(WaveFormat mix, HapticSettings settings)
    {
        WaveFormat = mix;
        _settings = settings;
        _channels = mix.Channels;
        _float = mix.BitsPerSample == 32;
        _step = InputRate / (double)mix.SampleRate;
        _settings = settings;
        Update(settings);
    }

    public void Update(HapticSettings settings)
    {
        lock (_lock)
        {
            _settings = settings;
            double dt = 1.0 / WaveFormat.SampleRate;
            double rc = 1.0 / (2 * Math.PI * Math.Clamp(settings.LowPassHz, 20, 20000));
            _lowPassAlpha = dt / (rc + dt);
        }
    }

    public float TakePeak()
    {
        lock (_lock)
        {
            float p = _peak;
            _peak = 0;
            return p;
        }
    }

    public WaveFormat WaveFormat { get; }

    public volatile bool Active;

    public void Push(float[] stereo, int count)
    {
        lock (_lock)
        {
            for (int i = 0; i + 1 < count; i += 2)
            {
                _ring[_writeIndex] = stereo[i];
                _ring[_writeIndex + 1] = stereo[i + 1];
                _writeIndex = (_writeIndex + 2) % _ring.Length;
                _buffered++;
            }
            if (_buffered > MaxBufferedFrames)
            {
                int drop = _buffered - TargetBufferedFrames;
                _readIndex = (_readIndex + drop * 2) % _ring.Length;
                _buffered -= drop;
            }
        }
    }

    public void Tone(double hz, TimeSpan duration)
    {
        lock (_lock)
        {
            _toneHz = hz;
            _toneFramesLeft = (long)(duration.TotalSeconds * WaveFormat.SampleRate);
        }
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        int bytesPerSample = _float ? 4 : 2;
        int frames = count / (bytesPerSample * _channels);
        float fadeStep = 1f / (WaveFormat.SampleRate * 0.05f); // 50 ms fade
        lock (_lock)
        {
            for (int f = 0; f < frames; f++)
            {
                float left = 0, right = 0;
                if (_toneFramesLeft > 0)
                {
                    // Test tone: pulsing sine, left then right.
                    float s = (float)(Math.Sin(_tonePhase) * 0.8);
                    _tonePhase += 2 * Math.PI * _toneHz / WaveFormat.SampleRate;
                    bool leftSide = (_toneFramesLeft / (WaveFormat.SampleRate / 2)) % 2 == 0;
                    left = leftSide ? s : 0;
                    right = leftSide ? 0 : s;
                    _toneFramesLeft--;
                }
                else
                {
                    float target = Active ? 1f : 0f;
                    _gain = _gain < target ? Math.Min(target, _gain + fadeStep) : Math.Max(target, _gain - fadeStep);
                    if (_buffered > 0)
                    {
                        left = _ring[_readIndex];
                        right = _ring[_readIndex + 1];
                        _fraction += _step;
                        while (_fraction >= 1 && _buffered > 0)
                        {
                            _fraction -= 1;
                            _readIndex = (_readIndex + 2) % _ring.Length;
                            _buffered--;
                        }
                    }
                    _lpLeft += (float)(_lowPassAlpha * (left - _lpLeft));
                    _lpRight += (float)(_lowPassAlpha * (right - _lpRight));
                    float g = _gain * (float)_settings.Gain;
                    left = Math.Clamp(_lpLeft * g, -1f, 1f);
                    right = Math.Clamp(_lpRight * g, -1f, 1f);
                    _peak = Math.Max(_peak, Math.Max(Math.Abs(left), Math.Abs(right)));
                }

                for (int c = 0; c < _channels; c++)
                {
                    float v = c == 2 ? left : c == 3 ? right : 0f;
                    int at = offset + (f * _channels + c) * bytesPerSample;
                    if (_float)
                    {
                        BitConverter.TryWriteBytes(buffer.AsSpan(at, 4), v);
                    }
                    else
                    {
                        BitConverter.TryWriteBytes(buffer.AsSpan(at, 2), (short)(v * short.MaxValue));
                    }
                }
            }
        }
        return frames * bytesPerSample * _channels;
    }
}
