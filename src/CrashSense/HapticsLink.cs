using CrashSense.Core;
using CrashSense.Core.Audio;
using CrashSense.Core.Feedback;

namespace CrashSense;

/// <summary>
/// Over USB, captures the game's audio and plays it on the DualSense's haptic motors whenever the engine asks
/// (Aku Aku invincibility). Re-reads strength and filter from the settings file while running, for tuning.
/// </summary>
internal sealed class HapticsLink : IDisposable
{
    private readonly CrashSenseSettings _settings;
    private readonly string _settingsPath;
    private readonly DualSenseHaptics? _haptics;
    private ProcessAudioCapture? _capture;
    private int? _capturedPid;
    private DateTime _settingsStamp;
    private TimeSpan? _lastSettingsCheck;
    private float _shownPeak;

    /// <param name="alwaysOn">For tuning: play the game audio on the motors all the time, not only when invincible.</param>
    public HapticsLink(CrashSenseSettings settings, string settingsPath, ConnectionType connection, bool alwaysOn)
    {
        _settings = settings;
        _settingsPath = settingsPath;
        AlwaysOn = alwaysOn;
        if (!settings.HapticInvincible && !alwaysOn)
        {
            return;
        }
        if (connection != ConnectionType.Usb)
        {
            Problem = "háptica por sonido: solo por USB";
            return;
        }
        _haptics = DualSenseHaptics.TryOpen(settings.ToHapticSettings(), out string? error);
        Problem = error;
        _settingsStamp = File.Exists(settingsPath) ? File.GetLastWriteTimeUtc(settingsPath) : default;
    }

    public bool AlwaysOn { get; }

    public string? Problem { get; private set; }

    public void Tick(TimeSpan now, int? gameProcessId, GameFeedbackEngine engine)
    {
        if (_haptics is null)
        {
            engine.SetAudioHapticsAvailable(false);
            return;
        }

        if (gameProcessId != _capturedPid)
        {
            _capture?.Dispose();
            _capture = null;
            _capturedPid = gameProcessId;
            if (gameProcessId is { } pid)
            {
                try
                {
                    _capture = ProcessAudioCapture.Start(pid);
                    _capture.DataAvailable += _haptics.Push;
                    Problem = null;
                }
                catch (Exception ex)
                {
                    Problem = $"no se pudo capturar el audio del juego ({ex.Message})";
                }
            }
        }

        engine.SetAudioHapticsAvailable(_capture is not null);
        _haptics.Active = _capture is not null && (engine.AudioHapticsActive || AlwaysOn);
        ReloadTuning(now);
    }

    public string Describe()
    {
        if (Problem is not null)
        {
            return Problem;
        }
        if (_haptics is null)
        {
            return "háptica: apagada";
        }
        float peak = _haptics.TakePeak();
        _shownPeak = Math.Max(peak, _shownPeak * 0.5f);
        return _haptics.Active
            ? $"HÁPTICA {(int)(_shownPeak * 100),3}% (x{_settings.HapticGain:0.#}, {_settings.HapticLowPassHz:0} Hz)"
            : "háptica lista";
    }

    private void ReloadTuning(TimeSpan now)
    {
        if (_lastSettingsCheck is { } last && now - last < TimeSpan.FromSeconds(1))
        {
            return;
        }
        _lastSettingsCheck = now;
        if (!File.Exists(_settingsPath))
        {
            return;
        }
        DateTime stamp = File.GetLastWriteTimeUtc(_settingsPath);
        if (stamp == _settingsStamp)
        {
            return;
        }
        _settingsStamp = stamp;
        CrashSenseSettings fresh = CrashSenseSettings.LoadOrCreate(_settingsPath, out _);
        _settings.HapticGain = fresh.HapticGain;
        _settings.HapticLowPassHz = fresh.HapticLowPassHz;
        _haptics!.Update(_settings.ToHapticSettings());
    }

    public void Dispose()
    {
        _capture?.Dispose();
        _haptics?.Dispose();
    }
}
