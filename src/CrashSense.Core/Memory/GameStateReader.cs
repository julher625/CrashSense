namespace CrashSense.Core.Memory;

/// <summary>The counters CrashSense reads from the game. Null = couldn't be read right now.</summary>
public readonly record struct GameCounters(int? Wumpa, int? Lives, int? Crates, int? Masks, int? Invincible = null)
{
    public bool Any => Wumpa is not null || Lives is not null || Crates is not null || Masks is not null;
}

/// <summary>Where each counter lives, as pointer paths (editable in the settings when the game updates).</summary>
public sealed record GamePointers(
    PointerPath? Wumpa, PointerPath? Lives, PointerPath? Crates, PointerPath? Masks, PointerPath? Invincible = null);

/// <summary>Reads the counters from the running game through their pointer paths. Read-only.</summary>
public sealed class GameStateReader(GamePointers pointers)
{
    public GameCounters Read(GameMemory memory) => new(
        Sane(pointers.Wumpa?.ReadInt32(memory), 0, 200),
        Sane(pointers.Lives?.ReadInt32(memory), 0, 200),
        Sane(pointers.Crates?.ReadInt32(memory), 0, 1000),
        Sane(pointers.Masks?.ReadInt32(memory), 0, 3),
        Sane(pointers.Invincible?.ReadInt32(memory), 0, 1));

    // A path that lands on the wrong object mid-load reads garbage; treat out-of-range values as unknown.
    private static int? Sane(int? value, int min, int max) => value is { } v && v >= min && v <= max ? v : null;
}
