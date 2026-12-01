using CrashSense.Core.DualSense;
using CrashSense.Core.Feedback;
using CrashSense.Core.Memory;

namespace CrashSense.Tests;

public class GameEventTests
{
    [Fact]
    public void ParsesPointerPaths()
    {
        Assert.True(PointerPath.TryParse("exe+1A69A98,18,70,B48", out PointerPath? p));
        Assert.Equal(0x1A69A98UL, p!.ModuleOffset);
        Assert.Equal(new long[] { 0x18, 0x70, 0xB48 }, p.Offsets);
        Assert.Equal("exe+1A69A98,18,70,B48", p.ToString());

        Assert.True(PointerPath.TryParse("CrashBandicootNSaneTrilogy.exe+0x1AA27C8, 0x10", out PointerPath? lives));
        Assert.Equal(new long[] { 0x10 }, lives!.Offsets);

        Assert.True(PointerPath.TryParse("exe+10,-60", out PointerPath? negative));
        Assert.Equal(-0x60, negative!.Offsets[0]);

        Assert.False(PointerPath.TryParse("exe+1A69A98", out _));
        Assert.False(PointerPath.TryParse("1A69A98,10", out _));
        Assert.False(PointerPath.TryParse("exe+zz,10", out _));
    }

    [Fact]
    public void DefaultPointerSettingsAllParse()
    {
        GamePointers p = new CrashSenseSettings().Pointers.ToPointers();
        Assert.NotNull(p.Wumpa);
        Assert.NotNull(p.Lives);
        Assert.NotNull(p.Crates);
        Assert.NotNull(p.Masks);
    }

    private static List<GameEvent> Step(GameEventDetector d, int? wumpa, int? lives, int? crates, int? masks) =>
        d.Update(new GameCounters(wumpa, lives, crates, masks));

    [Fact]
    public void FirstReadingIsNotAnEvent()
    {
        var d = new GameEventDetector();
        Assert.Empty(Step(d, 37, 4, 6, 0));
    }

    [Fact]
    public void DetectsFruitCratesLivesAndMasks()
    {
        var d = new GameEventDetector();
        Step(d, 37, 4, 6, 0);
        Assert.Equal([new GameEvent(GameEventKind.FruitCollected, 3, 40)], Step(d, 40, 4, 6, 0));
        Assert.Equal([new GameEvent(GameEventKind.CrateBroken, 1, 7)], Step(d, 40, 4, 7, 0));
        Assert.Equal([new GameEvent(GameEventKind.MaskGained, 1, 1)], Step(d, 40, 4, 7, 1));
        Assert.Equal([new GameEvent(GameEventKind.MaskLost, 1, 0)], Step(d, 40, 4, 7, 0));
        Assert.Equal([new GameEvent(GameEventKind.LifeLost, 1, 3)], Step(d, 40, 3, 7, 0));
    }

    [Fact]
    public void HundredFruitRollsIntoALifeNotAReset()
    {
        var d = new GameEventDetector();
        Step(d, 99, 4, 6, 0);
        List<GameEvent> events = Step(d, 0, 5, 6, 0);
        Assert.Contains(new GameEvent(GameEventKind.LifeGained, 1, 5), events);
        Assert.Contains(new GameEvent(GameEventKind.FruitCollected, 1, 0), events);
    }

    [Fact]
    public void LevelLoadResetsAreIgnored()
    {
        var d = new GameEventDetector();
        Step(d, 68, 4, 9, 1);
        Assert.Empty(Step(d, 0, 4, 0, 1));           // new level: fruit and crates back to 0
        Assert.Empty(Step(d, null, null, null, null)); // loading screen: nothing readable
        Assert.Equal([new GameEvent(GameEventKind.CrateBroken, 1, 1)], Step(d, 0, 4, 1, 1));
    }

    [Fact]
    public void EventsDriveTriggersRumbleAndLight()
    {
        var engine = new GameFeedbackEngine(new CrashSenseSettings());
        TimeSpan t0 = TimeSpan.FromSeconds(5);
        engine.Compute(t0, true, true);

        engine.OnGameEvent(new GameEvent(GameEventKind.LifeLost, 1, 3), t0);
        DualSenseOutput hit = engine.Compute(t0 + TimeSpan.FromMilliseconds(1), true, true);
        Assert.Equal(TriggerEffect.Vibration(0, 8, 25), hit.RightTrigger);
        Assert.Equal(255, hit.HeavyMotor);
        Assert.Equal(((byte)255, (byte)0, (byte)0), (hit.Red, hit.Green, hit.Blue));

        DualSenseOutput later = engine.Compute(t0 + TimeSpan.FromSeconds(2), true, true);
        Assert.Equal(TriggerEffect.Feedback(2, 4), later.RightTrigger);
        Assert.Equal(0, later.HeavyMotor);
    }

    [Fact]
    public void MasksLightThePlayerLedsAndEventsCanBeTurnedOff()
    {
        var engine = new GameFeedbackEngine(new CrashSenseSettings());
        engine.SetMasks(2);
        Assert.Equal(0x0E, engine.Compute(TimeSpan.FromSeconds(1), true, true).PlayerLeds);

        var quiet = new GameFeedbackEngine(new CrashSenseSettings { GameEventEffects = false });
        quiet.OnGameEvent(new GameEvent(GameEventKind.CrateBroken, 1, 1), TimeSpan.Zero);
        Assert.Equal(0, quiet.Compute(TimeSpan.FromMilliseconds(1), true, true).HeavyMotor);
    }
}

public class InvincibilityTests
{
    [Fact]
    public void GoldShimmerFollowsTheGamesInvincibilityFlag()
    {
        var engine = new GameFeedbackEngine(new CrashSenseSettings { UseGameLightbar = false });
        engine.SetMasks(3);
        engine.SetInvincible(false); // three masks but the timer ran out
        DualSenseOutput o = engine.Compute(TimeSpan.FromSeconds(1), true, true);
        Assert.Equal(((byte)0xFF, (byte)0x5A, (byte)0x00), (o.Red, o.Green, o.Blue));

        engine.SetInvincible(true);
        DualSenseOutput gold = engine.Compute(TimeSpan.FromSeconds(2), true, true);
        Assert.Equal(255, gold.Red);
        Assert.True(gold.Green >= 170);
    }
}
