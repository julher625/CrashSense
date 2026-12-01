using CrashSense.Core.Feedback;
using CrashSense.Core.Memory;

namespace CrashSense;

/// <summary>
/// Keeps a read-only handle on the game, reads its counters ~30 times a second and feeds the resulting
/// events (fruit, crates, lives, masks) to the feedback engine. Reconnects if the game restarts.
/// </summary>
internal sealed class GameMemoryLink(CrashSenseSettings settings) : IDisposable
{
    private readonly GameStateReader _reader = new(settings.Pointers.ToPointers());
    private readonly GameEventDetector _detector = new();
    private GameMemory? _memory;
    private TimeSpan? _lastRead;
    private TimeSpan? _lastOpenAttempt;
    private GameCounters _counters;

    public void Poll(TimeSpan now, GameFeedbackEngine engine)
    {
        if (_lastRead is { } lr && now - lr < TimeSpan.FromMilliseconds(33))
        {
            return;
        }
        _lastRead = now;

        if (_memory is { HasExited: true })
        {
            _memory.Dispose();
            _memory = null;
            _detector.Reset();
        }
        if (_memory is null)
        {
            if (_lastOpenAttempt is { } lo && now - lo < TimeSpan.FromSeconds(2))
            {
                return;
            }
            _lastOpenAttempt = now;
            _memory = GameMemory.TryOpen(settings.GameProcesses);
            if (_memory is null)
            {
                return;
            }
        }

        _counters = _reader.Read(_memory);
        foreach (GameEvent e in _detector.Update(_counters))
        {
            engine.OnGameEvent(e, now);
        }
        if (_counters.Masks is { } masks)
        {
            engine.SetMasks(masks);
        }
        if (_counters.Invincible is { } invincible)
        {
            engine.SetInvincible(invincible == 1);
        }
    }

    /// <summary>The game's process id while it is open and readable.</summary>
    public int? ProcessId => _memory is { HasExited: false } m ? m.Process.Id : null;

    public string Describe()
    {
        if (!settings.ReadGameMemory)
        {
            return "memoria: apagada";
        }
        if (_memory is null || !_counters.Any)
        {
            return "memoria: buscando…";
        }
        return $"Frutas {Show(_counters.Wumpa)} · Cajas {Show(_counters.Crates)} · Vidas {Show(_counters.Lives)} · Máscaras {Show(_counters.Masks)}{(_counters.Invincible == 1 ? " (invencible)" : "")}";
    }

    private static string Show(int? v) => v?.ToString() ?? "-";

    public void Dispose() => _memory?.Dispose();
}
