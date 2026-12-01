using CrashSense.Core.DualSense;

namespace CrashSense.Core.Feedback;

/// <summary>
/// Turns what the game sends to its (virtual) DualShock 4 - rumble and lightbar - into DualSense output:
/// rumble, adaptive trigger effects and lights. Thread-safe: the game feedback arrives on ViGEm's thread,
/// <see cref="Compute"/> runs on the app's tick loop.
/// </summary>
public sealed class GameFeedbackEngine
{
    private readonly object _lock = new();
    private readonly CrashSenseSettings _settings;
    private readonly TriggerEffect _leftRest;
    private readonly TriggerEffect _rightRest;
    private readonly (byte R, byte G, byte B) _baseColor;

    private RumbleRequest _rumble;
    private LightbarRequest? _gameLight;
    private bool _heavyDominant = true;
    private double _envelope;
    private TimeSpan? _lastTick;

    public GameFeedbackEngine(CrashSenseSettings settings)
    {
        _settings = settings;
        _leftRest = settings.LeftTrigger.ToEffect();
        _rightRest = settings.RightTrigger.ToEffect();
        _baseColor = settings.ParseLightbarColor();
    }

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

            TriggerEffect left, right;
            if (!triggersLive)
            {
                left = right = TriggerEffect.Off;
            }
            else if (level > 0)
            {
                int hz = _heavyDominant ? _settings.HeavyImpactHz : _settings.LightImpactHz;
                left = right = TriggerEffect.Vibration(0, level, hz);
            }
            else
            {
                left = _leftRest;
                right = _rightRest;
            }

            double scale = Math.Clamp(_settings.RumbleIntensity, 0, 100) / 100.0;
            byte heavy = (byte)Math.Round(_rumble.HeavyMotor * scale);
            byte light = (byte)Math.Round(_rumble.LightMotor * scale);

            (byte r, byte g, byte b) = _settings.UseGameLightbar && _gameLight is { } gl
                ? (gl.Red, gl.Green, gl.Blue)
                : _baseColor;
            if (triggersLive && _settings.FlashOnImpact && level > 0)
            {
                double mix = level / 8.0 * 0.6;
                r = Mix(r, mix);
                g = Mix(g, mix);
                b = Mix(b, mix);
            }

            byte playerLeds = gameActive ? DualSenseOutput.PlayerLedCenter : (byte)0;
            return new DualSenseOutput(heavy, light, left, right, r, g, b, playerLeds, MicLed: !effectsEnabled);
        }
    }

    private static byte Mix(byte channel, double towardsWhite) =>
        (byte)Math.Round(channel + (255 - channel) * towardsWhite);
}
