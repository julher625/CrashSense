using System.Globalization;

namespace CrashSense.Core.Memory;

/// <summary>
/// A pointer path such as "exe+1A69A98,18,70,B48": read the pointer stored at module base + 0x1A69A98,
/// add 0x18 and read the next pointer, add 0x70 and read again, and the value is at that pointer + 0xB48.
/// Offsets are hex, in the order they are applied (Cheat Engine shows them the other way round).
/// </summary>
public sealed record PointerPath(ulong ModuleOffset, IReadOnlyList<long> Offsets)
{
    public static bool TryParse(string? text, out PointerPath? path)
    {
        path = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        string[] parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string head = parts[0];
        int plus = head.IndexOf('+');
        if (plus < 0 || !TryHex(head[(plus + 1)..], out long moduleOffset) || moduleOffset < 0)
        {
            return false;
        }
        var offsets = new List<long>();
        foreach (string part in parts.Skip(1))
        {
            if (!TryHex(part, out long o))
            {
                return false;
            }
            offsets.Add(o);
        }
        if (offsets.Count == 0)
        {
            return false;
        }
        path = new PointerPath((ulong)moduleOffset, offsets);
        return true;
    }

    /// <summary>Follows the path. Null when a pointer on the way is missing (e.g. during a loading screen).</summary>
    public ulong? Resolve(GameMemory memory)
    {
        if (!memory.TryReadPointer(memory.ModuleBase + ModuleOffset, out ulong address) || address == 0)
        {
            return null;
        }
        for (int i = 0; i < Offsets.Count - 1; i++)
        {
            if (!memory.TryReadPointer((ulong)((long)address + Offsets[i]), out address) || address == 0)
            {
                return null;
            }
        }
        return (ulong)((long)address + Offsets[^1]);
    }

    public int? ReadInt32(GameMemory memory) =>
        Resolve(memory) is { } a && memory.TryReadInt32(a, out int v) ? v : null;

    public override string ToString() =>
        $"exe+{ModuleOffset:X}," + string.Join(',', Offsets.Select(o => o < 0 ? $"-{-o:X}" : o.ToString("X")));

    private static bool TryHex(string s, out long value)
    {
        bool negative = s.StartsWith('-');
        string t = negative ? s[1..] : s;
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            t = t[2..];
        }
        bool ok = long.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        if (negative)
        {
            value = -value;
        }
        return ok;
    }
}
