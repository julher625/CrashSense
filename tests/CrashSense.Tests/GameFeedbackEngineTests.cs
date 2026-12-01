using CrashSense.Core;
using CrashSense.Core.DualSense;
using CrashSense.Core.Feedback;

namespace CrashSense.Tests;

public class GameFeedbackEngineTests
{
    private static readonly TimeSpan T0 = TimeSpan.FromSeconds(10);

    [Fact]
    public void RestsWithConfiguredEffectsAndColour()
    {
        var engine = new GameFeedbackEngine(new CrashSenseSettings());
        DualSenseOutput o = engine.Compute(T0, gameActive: true, effectsEnabled: true);
        Assert.Equal(TriggerEffect.Weapon(3, 5, 6), o.LeftTrigger);
        Assert.Equal(TriggerEffect.Feedback(2, 4), o.RightTrigger);
        Assert.Equal(((byte)0xFF, (byte)0x5A, (byte)0x00), (o.Red, o.Green, o.Blue));
        Assert.Equal(0, o.HeavyMotor);
        Assert.False(o.MicLed);
    }

    [Fact]
    public void GameRumbleBecomesTriggerBuzzThatFades()
    {
        var engine = new GameFeedbackEngine(new CrashSenseSettings { ImpactDecayMs = 300 });
        engine.Compute(T0, true, true);
        engine.OnGameFeedback(new VirtualFeedback(new RumbleRequest(255, 0), null));
        DualSenseOutput hit = engine.Compute(T0 + TimeSpan.FromMilliseconds(10), true, true);
        Assert.Equal(TriggerEffect.Vibration(0, 8, 30), hit.RightTrigger);
        Assert.Equal(255, hit.HeavyMotor);
        Assert.True(hit.Green > 0x5A); // flash towards white

        engine.OnGameFeedback(new VirtualFeedback(new RumbleRequest(0, 0), null));
        DualSenseOutput fading = engine.Compute(T0 + TimeSpan.FromMilliseconds(160), true, true);
        Assert.Equal(0x26, fading.RightTrigger.Bytes[0]);
        Assert.Equal(0, fading.HeavyMotor);

        DualSenseOutput rest = engine.Compute(T0 + TimeSpan.FromMilliseconds(500), true, true);
        Assert.Equal(TriggerEffect.Feedback(2, 4), rest.RightTrigger);
    }

    [Fact]
    public void LightRumbleUsesTheHigherFrequency()
    {
        var engine = new GameFeedbackEngine(new CrashSenseSettings());
        engine.OnGameFeedback(new VirtualFeedback(new RumbleRequest(0, 128), null));
        DualSenseOutput o = engine.Compute(T0, true, true);
        Assert.Equal(TriggerEffect.Vibration(0, 5, 90), o.LeftTrigger);
    }

    [Fact]
    public void SmallRumbleBelowThresholdKeepsTriggersAtRest()
    {
        var engine = new GameFeedbackEngine(new CrashSenseSettings { ImpactThreshold = 15 });
        engine.OnGameFeedback(new VirtualFeedback(new RumbleRequest(20, 0), null));
        DualSenseOutput o = engine.Compute(T0, true, true);
        Assert.Equal(TriggerEffect.Feedback(2, 4), o.RightTrigger);
        Assert.Equal(20, o.HeavyMotor);
    }

    [Fact]
    public void PausedOrNoGameLeavesTriggersFreeButKeepsRumble()
    {
        var engine = new GameFeedbackEngine(new CrashSenseSettings { RumbleIntensity = 50 });
        engine.OnGameFeedback(new VirtualFeedback(new RumbleRequest(200, 100), null));

        DualSenseOutput paused = engine.Compute(T0, gameActive: true, effectsEnabled: false);
        Assert.Equal(TriggerEffect.Off, paused.LeftTrigger);
        Assert.True(paused.MicLed);
        Assert.Equal(((byte)100, (byte)50), (paused.HeavyMotor, paused.LightMotor));

        DualSenseOutput noGame = engine.Compute(T0, gameActive: false, effectsEnabled: true);
        Assert.Equal(TriggerEffect.Off, noGame.RightTrigger);
        Assert.Equal(0, noGame.PlayerLeds);
    }

    [Fact]
    public void GameLightbarWinsWhenEnabled()
    {
        var engine = new GameFeedbackEngine(new CrashSenseSettings { FlashOnImpact = false });
        engine.OnGameFeedback(new VirtualFeedback(null, new LightbarRequest(0, 0, 255)));
        DualSenseOutput o = engine.Compute(T0, true, true);
        Assert.Equal(((byte)0, (byte)0, (byte)255), (o.Red, o.Green, o.Blue));
    }

    [Fact]
    public void RestModesParseSpanishNamesWithOrWithoutAccents()
    {
        Assert.Equal(TriggerEffect.Vibration(2, 3, 40),
            new TriggerRestSettings { Mode = "Vibración", Start = 2, Strength = 3 }.ToEffect());
        Assert.Equal(TriggerEffect.Weapon(3, 6, 5), new TriggerRestSettings { Mode = "arma", Strength = 5 }.ToEffect());
        Assert.Equal(TriggerEffect.Off, new TriggerRestSettings { Mode = "Libre" }.ToEffect());
    }

    [Fact]
    public void SettingsRoundTripWithSpanishKeys()
    {
        string path = Path.Combine(Path.GetTempPath(), $"crashsense-{Guid.NewGuid():N}.json");
        try
        {
            var created = CrashSenseSettings.LoadOrCreate(path, out string? warning);
            Assert.Null(warning);
            string json = File.ReadAllText(path);
            Assert.Contains("\"gatilloR2\"", json);
            Assert.Contains("\"colorBarra\": \"#FF5A00\"", json);

            File.WriteAllText(path, json.Replace("\"intensidadVibracion\": 100", "\"intensidadVibracion\": 40"));
            Assert.Equal(40, CrashSenseSettings.LoadOrCreate(path, out _).RumbleIntensity);
            Assert.Equal(100, created.RumbleIntensity);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
