using CrashSense.Core.Memory;

namespace CrashSense.Core.Feedback;

public enum GameEventKind
{
    FruitCollected,
    CrateBroken,
    LifeGained,
    LifeLost,
    MaskGained,
    MaskLost,
}

/// <param name="Amount">How many fruits / crates / lives at once.</param>
/// <param name="Value">The counter's new value (e.g. 3 masks = invincible).</param>
public readonly record struct GameEvent(GameEventKind Kind, int Amount, int Value);

/// <summary>
/// Turns successive counter readings into game events. Resets (level loads, deaths that rewind crates,
/// the fruit counter wrapping at 100) are not reported as events.
/// </summary>
public sealed class GameEventDetector
{
    private GameCounters _last;

    public GameCounters Last => _last;

    public List<GameEvent> Update(GameCounters now)
    {
        var events = new List<GameEvent>();

        // Lives first: a +1 life with the fruit counter dropping is the 100-fruit bonus, not a reset.
        if (_last.Lives is { } l0 && now.Lives is { } l1 && l1 != l0)
        {
            int delta = l1 - l0;
            if (delta < 0 && delta >= -1)
            {
                events.Add(new(GameEventKind.LifeLost, -delta, l1));
            }
            else if (delta > 0 && delta <= 5)
            {
                events.Add(new(GameEventKind.LifeGained, delta, l1));
            }
        }

        if (_last.Wumpa is { } w0 && now.Wumpa is { } w1 && w1 != w0)
        {
            int delta = w1 - w0;
            if (delta < 0 && w0 >= 90 && events.Any(e => e.Kind == GameEventKind.LifeGained))
            {
                delta += 100; // 99 -> 100 rolls over into a life
            }
            if (delta is > 0 and <= 20)
            {
                events.Add(new(GameEventKind.FruitCollected, delta, w1));
            }
        }

        if (_last.Crates is { } c0 && now.Crates is { } c1 && c1 - c0 is > 0 and <= 10)
        {
            events.Add(new(GameEventKind.CrateBroken, c1 - c0, c1));
        }

        if (_last.Masks is { } m0 && now.Masks is { } m1 && m1 != m0)
        {
            events.Add(m1 > m0
                ? new(GameEventKind.MaskGained, m1 - m0, m1)
                : new(GameEventKind.MaskLost, m0 - m1, m1));
        }

        // Keep the last known value of counters that couldn't be read this time (loading screens).
        _last = new GameCounters(
            now.Wumpa ?? _last.Wumpa,
            now.Lives ?? _last.Lives,
            now.Crates ?? _last.Crates,
            now.Masks ?? _last.Masks,
            now.Invincible ?? _last.Invincible);
        return events;
    }

    /// <summary>Forget everything, e.g. when the game restarts.</summary>
    public void Reset() => _last = default;
}
