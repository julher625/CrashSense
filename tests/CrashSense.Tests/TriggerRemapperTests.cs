using CrashSense.Core;
using CrashSense.Core.Feedback;

namespace CrashSense.Tests;

public class TriggerRemapperTests
{
    private static PadState Triggers(byte l2, byte r2) =>
        PadState.Neutral with { L2 = l2, R2 = r2, L2Button = l2 > 0, R2Button = r2 > 0 };

    [Fact]
    public void DefaultsSpinOnL2AndCrouchOnR2AndHideTheTriggers()
    {
        var remapper = new TriggerRemapper(new CrashSenseSettings());
        PadState s = remapper.Apply(Triggers(255, 255));
        Assert.True(s.Square);
        Assert.True(s.Circle);
        Assert.False(s.Cross);
        Assert.Equal(((byte)0, (byte)0), (s.L2, s.R2));
        Assert.False(s.L2Button || s.R2Button);
    }

    [Fact]
    public void ActionFiresOnlyPastTheThresholdWithHysteresis()
    {
        var remapper = new TriggerRemapper(new CrashSenseSettings { TriggerPressPercent = 50 }); // press at 128
        Assert.False(remapper.Apply(Triggers(0, 120)).Circle);
        Assert.True(remapper.Apply(Triggers(0, 130)).Circle);
        Assert.True(remapper.Apply(Triggers(0, 115)).Circle);   // still above 128 - 20
        Assert.False(remapper.Apply(Triggers(0, 100)).Circle);  // released
        Assert.False(remapper.Apply(Triggers(0, 120)).Circle);  // must pass 128 again
    }

    [Fact]
    public void PhysicalButtonsStillWork()
    {
        var remapper = new TriggerRemapper(new CrashSenseSettings());
        PadState s = remapper.Apply(PadState.Neutral with { Circle = true, Square = true });
        Assert.True(s.Circle && s.Square);
    }

    [Fact]
    public void OriginalKeepsCrash3TriggerMoves()
    {
        var remapper = new TriggerRemapper(new CrashSenseSettings { LeftTriggerAction = "Original", RightTriggerAction = "original" });
        PadState input = Triggers(200, 210);
        Assert.Same(input, remapper.Apply(input));

        var mixed = new TriggerRemapper(new CrashSenseSettings { LeftTriggerAction = "Original", RightTriggerAction = "Saltar" });
        PadState s = mixed.Apply(Triggers(200, 210));
        Assert.Equal((byte)200, s.L2);
        Assert.True(s.L2Button);
        Assert.True(s.Cross);
        Assert.Equal((byte)0, s.R2);
    }

    [Theory]
    [InlineData("Agacharse", TriggerAction.Agacharse)]
    [InlineData("círculo", TriggerAction.Agacharse)]
    [InlineData(" GIRAR ", TriggerAction.Girar)]
    [InlineData("Saltar", TriggerAction.Saltar)]
    [InlineData("Original", TriggerAction.Original)]
    [InlineData("algo raro", TriggerAction.Original)]
    public void ParsesActionNames(string text, TriggerAction expected) =>
        Assert.Equal(expected, TriggerRemapper.ParseAction(text));

    [Fact]
    public void OldSettingsFilesGetTheNewKeysWithoutLosingValues()
    {
        string path = Path.Combine(Path.GetTempPath(), $"crashsense-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "intensidadVibracion": 40 }""");
            CrashSenseSettings s = CrashSenseSettings.LoadOrCreate(path, out string? warning);
            Assert.Null(warning);
            Assert.Equal(40, s.RumbleIntensity);
            string json = File.ReadAllText(path);
            Assert.Contains("\"accionR2\": \"Agacharse\"", json);
            Assert.Contains("\"intensidadVibracion\": 40", json);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
