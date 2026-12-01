using System.Runtime.InteropServices;

namespace CrashSense.Core.Memory;

/// <summary>An int32 that must sit at <see cref="Offset"/> bytes from the address being tested.</summary>
public readonly record struct Int32Constraint(long Offset, int Value);

/// <summary>Cheat-Engine-style value scans over the game's writable memory. Read-only.</summary>
public static class MemoryScanner
{
    private const int ChunkSize = 32 * 1024 * 1024;

    /// <summary>
    /// Finds every 4-byte-aligned address A where all constraints hold (the int32 at A + offset equals value).
    /// With one constraint at offset 0 this is a plain value scan.
    /// </summary>
    public static List<ulong> Find(GameMemory memory, IReadOnlyList<Int32Constraint> constraints, int limit = 5_000_000)
    {
        if (constraints.Count == 0)
        {
            throw new ArgumentException("Hace falta al menos un valor.", nameof(constraints));
        }
        long minOffset = Math.Min(0, constraints.Min(c => c.Offset));
        long maxOffset = Math.Max(0, constraints.Max(c => c.Offset));
        // Test the rarest-looking constraint first: big numbers are rarer than 0 or 1.
        Int32Constraint[] ordered = constraints.OrderByDescending(c => Math.Abs((long)c.Value)).ToArray();

        var results = new List<ulong>();
        byte[] buffer = new byte[ChunkSize + (maxOffset - minOffset) + 8];

        foreach (MemoryRegion region in memory.WritableRegions())
        {
            for (ulong chunkStart = region.Start; chunkStart < region.Start + region.Size; chunkStart += ChunkSize)
            {
                ulong chunkEnd = Math.Min(chunkStart + ChunkSize, region.Start + region.Size);
                // Read a margin around the chunk so constraints that reach outside it can be checked.
                ulong readStart = Math.Max(region.Start, (ulong)((long)chunkStart + minOffset));
                ulong readEnd = Math.Min(region.Start + region.Size, (ulong)((long)chunkEnd + maxOffset + 4));
                int length = (int)(readEnd - readStart);
                if (!memory.TryRead(readStart, buffer.AsSpan(0, length)))
                {
                    continue;
                }

                Span<byte> data = buffer.AsSpan(0, length);
                for (ulong a = chunkStart; a + 4 <= chunkEnd; a += 4)
                {
                    bool ok = true;
                    foreach (Int32Constraint c in ordered)
                    {
                        long index = (long)a + c.Offset - (long)readStart;
                        if (index < 0 || index + 4 > length
                            || MemoryMarshal.Read<int>(data.Slice((int)index, 4)) != c.Value)
                        {
                            ok = false;
                            break;
                        }
                    }
                    if (ok)
                    {
                        results.Add(a);
                        if (results.Count >= limit)
                        {
                            return results;
                        }
                    }
                }
            }
        }
        return results;
    }

    /// <summary>Keeps the addresses whose int32 now equals <paramref name="value"/> (or changed / stayed when null).</summary>
    public static List<ulong> Filter(GameMemory memory, IReadOnlyList<ulong> addresses, Func<ulong, int, bool> keep)
    {
        var kept = new List<ulong>();
        byte[] page = new byte[4096];
        ulong currentPage = ulong.MaxValue;
        bool pageOk = false;
        foreach (ulong a in addresses.Order())
        {
            ulong p = a & ~0xFFFUL;
            if (p != currentPage)
            {
                currentPage = p;
                pageOk = memory.TryRead(p, page);
            }
            int offset = (int)(a - p);
            if (pageOk && offset <= 4092 && keep(a, BitConverter.ToInt32(page, offset)))
            {
                kept.Add(a);
            }
        }
        return kept;
    }

    /// <summary>
    /// Finds pointers inside the game module's own memory that point into [target - maxBack, target].
    /// The first step of a pointer path that survives restarts.
    /// </summary>
    public static List<(ulong At, ulong Points)> FindStaticPointers(GameMemory memory, ulong target, ulong maxBack)
    {
        var found = new List<(ulong, ulong)>();
        ulong moduleEnd = memory.ModuleBase + (ulong)memory.ModuleSize;
        foreach (MemoryRegion region in memory.WritableRegions())
        {
            if (region.Start < memory.ModuleBase || region.Start >= moduleEnd)
            {
                continue;
            }
            byte[] data = new byte[region.Size];
            if (!memory.TryRead(region.Start, data))
            {
                continue;
            }
            for (int i = 0; i + 8 <= data.Length; i += 8)
            {
                ulong value = BitConverter.ToUInt64(data, i);
                if (value <= target && target - value <= maxBack)
                {
                    found.Add((region.Start + (ulong)i, value));
                }
            }
        }
        return found;
    }
}
