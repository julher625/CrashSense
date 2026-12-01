using CrashSense.Core.DualSense;

namespace CrashSense.Core.Feedback;

/// <summary>
/// Turns what happens in the game into DualSense output: the rumble the game sends to its virtual DualShock 4,
/// plus events read from the game's memory (fruit, crates, lives, Aku Aku masks). Produces rumble, adaptive
/// trigger effects and lights. Thread-safe: feedback arrives on ViGEm's thread, <see cref="Compute"/> runs on
/// the app's tick loop.
/// </summary>
public sealed class GameFeedbackEngine
{
    /// <summary>A short effect started by a game event; everything fades linearly over its duration.</summary>
    private readonly record struct Pulse(
        TimeSpan Start, double DurationMs, byte Heavy, byte Light, int TriggerAmplitude, int TriggerHz,
        (byte R, byte G, byte B)? Color, double ColorMs);

    private readonly object _lock = new();
    private readonly CrashSenseSettings _settings;
    private readonly TriggerEffect _leftRest;
    private readonly TriggerEffect _rightRest;
    private readonly (byte R, byte G, byte B) _baseColor;
    private readonly List<Pulse> _pulses = [];

    private RumbleRequest _rumble;
    private LightbarRequest? _gameLight;
    private bool _heavyDominant = true;
    private double _envelope;
    private TimeSpan? _lastTick;
    private int _masks;
    private bool? _invincible;
    private bool _audioHapticsAvailable;

    public GameFeedbackEngine(CrashSenseSettings settings)
    {
        _settings = settings;
        _leftRest = settings.LeftTrigger.ToEffect();
        _rightRest = settings.RightTrigger.ToEffect();
        _baseColor = settings.ParseLightbarColor();
    }

    /// <summary>The controller can play sound on its haptic motors right now (USB, game audio captured).</summary>
    public void SetAudioHapticsAvailable(bool available)
    {
        lock (_lock)
        {
            _audioHapticsAvailable = available;
        }
    }

    /// <summary>True when the last <see cref="Compute"/> handed the motors to the game's audio.</summary>
    public bool AudioHapticsActive { get; private set; }

    /// <summary>Current hit strength 1..8, or 0 when the triggers are at rest. For the status line.</summary>
    public int ImpactLevel { get; private set; }

    public RumbleRequest LastRumble
    {
        get
        {
            lock (_lock)
            {
                return _rumble;
            }
        }
    }

    public void OnGameFeedback(VirtualFeedback feedback)
    {
        lock (_lock)
        {
            if (feedback.Rumble is { } rumble)
            {
                _rumble = rumble;
                if (rumble.HeavyMotor != 0 || rumble.LightMotor != 0)
                {
                    _heavyDominant = rumble.HeavyMotor >= rumble.LightMotor;
                }
            }
            if (feedback.Lightbar is { } light)
            {
                _gameLight = light;
            }
        }
    }

    /// <summary>Starts the effect for something that just happened in the game.</summary>
    public void OnGameEvent(GameEvent e, TimeSpan now)
    {
        if (!_settings.GameEventEffects)
        {
            return;
        }
        lock (_lock)
        {
            switch (e.Kind)
            {
                case GameEventKind.FruitCollected:
                    // A light tick per fruit; a crate full of fruit gives a slightly longer one.
                    _pulses.Add(new(now, 60 + 15 * Math.Min(e.Amount, 5), 0, 110, 2, 120, (255, 190, 0), 140));
                    break;
                case GameEventKind.CrateBroken:
                    _pulses.Add(new(now, 120, 150, 40, 5, 45, (255, 140, 40), 160));
                    break;
                case GameEventKind.LifeGained:
                    _pulses.Add(new(now, 350, 90, 200, 4, 80, (40, 255, 80), 700));
                    break;
                case GameEventKind.LifeLost:
                    _pulses.Add(new(now, 500, 255, 120, 8, 25, (255, 0, 0), 1000));
                    break;
                case GameEventKind.MaskGained:
                    _pulses.Add(new(now, 220, 0, 170, 3, 70, (255, 235, 150), 500));
                    break;
                case GameEventKind.MaskLost:
                    _pulses.Add(new(now, 320, 220, 80, 7, 30, (255, 60, 0), 500));
                    break;
            }
            if (e.Kind is GameEventKind.MaskGained or GameEventKind.MaskLost)
            {
                _masks = e.Value;
            }
        }
    }

    /// <summary>Aku Aku masks currently held (0-3), so the LEDs can show them.</summary>
    public void SetMasks(int masks)
    {
        lock (_lock)
        {
            _masks = Math.Clamp(masks, 0, 3);
        }
    }

    /// <summary>Whether Aku Aku's invincibility is running, when the game tells us (otherwise 3 masks = invincible).</summary>
    public void SetInvincible(bool invincible)
    {
        lock (_lock)
        {
            _invincible = invincible;
        }
    }

    /// <param name="now">Monotonic time (e.g. a Stopwatch).</param>
    /// <param name="gameActive">The game is running (or detection is off).</param>
    /// <param name="effectsEnabled">The player didn't pause the effects with the mute button.</param>
    public DualSenseOutput Compute(TimeSpan now, bool gameActive, bool effectsEnabled)
    {
        lock (_lock)
        {
            double dt = _lastTick is { } last ? Math.Max((now - last).TotalMilliseconds, 0) : 0;
            _lastTick = now;

            double target = Math.Max(_rumble.HeavyMotor, _rumble.LightMotor) / 255.0;
            double decay = dt / Math.Max(_settings.ImpactDecayMs, 1);
            _envelope = Math.Max(target, _envelope - decay);

            bool triggersLive = gameActive && effectsEnabled;
            int level = 0;
            if (triggersLive && _settings.ImpactEffects && _envelope * 100 >= _settings.ImpactThreshold && _envelope > 0)
            {
                level = Math.Clamp((int)Math.Ceiling(_envelope * 8), 1, 8);
            }
            ImpactLevel = level;
            int hz = _heavyDominant ? _settings.HeavyImpactHz : _settings.LightImpactHz;

            // Event pulses: take the strongest one still running for each output.
            _pulses.RemoveAll(p => (now - p.Start).TotalMilliseconds > Math.Max(p.DurationMs, p.ColorMs));
            double pulseHeavy = 0, pulseLight = 0;
            int pulseAmp = 0, pulseHz = 0;
            (byte R, byte G, byte B)? pulseColor = null;
            double pulseColorMix = 0;
            if (gameActive)
            {
                foreach (Pulse p in _pulses)
                {
                    double t = (now - p.Start).TotalMilliseconds;
                    if (t < 0)
                    {
                        continue;
                    }
                    // Eighths, so a fading pulse changes the output a few times instead of every tick.
                    double k = Math.Ceiling(Math.Max(0, 1 - t / p.DurationMs) * 8) / 8;
                    pulseHeavy = Math.Max(pulseHeavy, p.Heavy * k);
                    pulseLight = Math.Max(pulseLight, p.Light * k);
                    int amp = (int)Math.Ceiling(p.TriggerAmplitude * k);
                    if (amp > pulseAmp)
                    {
                        pulseAmp = amp;
                        pulseHz = p.TriggerHz;
                    }
                    double c = Math.Max(0, 1 - t / p.ColorMs);
                    if (p.Color is { } color && c > pulseColorMix)
                    {
                        pulseColor = color;
                        pulseColorMix = c;
                    }
                }
            }

            TriggerEffect left, right;
            if (!triggersLive)
            {
                left = right = TriggerEffect.Off;
            }
            else if (pulseAmp > level && pulseAmp > 0)
            {
                left = right = TriggerEffect.Vibration(0, pulseAmp, pulseHz);
            }
            else if (level > 0)
            {
                left = right = TriggerEffect.Vibration(0, level, hz);
            }
            else
            {
                left = _leftRest;
                right = _rightRest;
            }

            double scale = Math.Clamp(_settings.RumbleIntensity, 0, 100) / 100.0;
            byte heavy = (byte)Math.Round(Math.Max(_rumble.HeavyMotor, pulseHeavy) * scale);
            byte light = (byte)Math.Round(Math.Max(_rumble.LightMotor, pulseLight) * scale);

            (byte r, byte g, byte b) = _settings.UseGameLightbar && _gameLight is { } gl
                ? (gl.Red, gl.Green, gl.Blue)
                : _baseColor;
            if (gameActive && (_invincible ?? _masks >= 3))
            {
                // Three masks = invincible: the lightbar shimmers gold.
                double wave = (Math.Sin(now.TotalMilliseconds / 120.0) + 1) / 2;
                (r, g, b) = (255, (byte)(170 + 70 * wave), (byte)(40 * wave));
            }
            if (pulseColor is { } pc && pulseColorMix > 0)
            {
                // Quantised so a fading colour doesn't send a new report every tick.
                double m = Math.Round(pulseColorMix * 8) / 8;
                r = Blend(r, pc.R, m);
                g = Blend(g, pc.G, m);
                b = Blend(b, pc.B, m);
            }
            else if (triggersLive && _settings.FlashOnImpact && level > 0)
            {
                double mix = level / 8.0 * 0.6;
                r = Blend(r, 255, mix);
                g = Blend(g, 255, mix);
                b = Blend(b, 255, mix);
            }

            // Player LEDs show the Aku Aku masks (1-3 lit from the centre out); just the centre when there are none.
            byte playerLeds = !gameActive ? (byte)0 : (byte)(_masks switch
            {
                1 => 0x04,
                2 => 0x0E,
                3 => 0x1F,
                _ => DualSenseOutput.PlayerLedCenter,
            });
            // Invincible: the motors play the game's own audio (the Aku Aku music) instead of rumble.
            bool audioHaptics = triggersLive && _settings.HapticInvincible && _audioHapticsAvailable
                && (_invincible ?? _masks >= 3);
            AudioHapticsActive = audioHaptics;
            if (audioHaptics)
            {
                heavy = light = 0;
            }
            return new DualSenseOutput(heavy, light, left, right, r, g, b, playerLeds, MicLed: !effectsEnabled, audioHaptics);
        }
    }

    private static byte Blend(byte from, byte to, double mix) => (byte)Math.Round(from + (to - from) * mix);
}
