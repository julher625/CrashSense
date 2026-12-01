using System.Globalization;
using CrashSense.Core.Feedback;
using CrashSense.Core.Memory;

namespace CrashSense;

/// <summary>
/// Developer tool to find where the game keeps its counters (lives, Wumpa fruit, masks, crates), so the
/// addresses can be put in the game profile. Read-only: it never writes to the game.
///   memoria info
///   memoria inventario vidas=4 frutas=37 [mascaras=1] [cajas=12]
///   memoria buscar 37 [nombre]   first scan for a value (saved under a name for the next step)
///   memoria filtrar 38           keep addresses that now hold 38 (or: cambio / igual)
///   memoria lista                show the saved addresses and their current values
///   memoria ver 0x1234ABCD [n]   dump n int32 values from an address
///   memoria punteros 0x1234ABCD  static pointers in the game's .exe that point just before an address
/// </summary>
internal static class MemoryTool
{
    // Offsets of the inventory counters relative to "lives", from the community Cheat Engine table
    // (FearLessRevolution t=32930, build 2964270): base+0x10 lives, base-0x60 masks, base+0x18A0 crates,
    // base+0x3100 Wumpa. They may move with game updates; this command checks them.
    private const long MasksFromLives = -0x70;
    private const long CratesFromLives = 0x1890;
    private const long WumpaFromLives = 0x30F0;

    private static string _scanName = "scan";

    private static string StatePath => Path.Combine(Path.GetTempPath(), "CrashSense", $"{_scanName}.bin");

    public static int Run(string[] args, CrashSenseSettings settings)
    {
        string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "info";
        using GameMemory? memory = GameMemory.TryOpen(settings.GameProcesses);
        if (memory is null)
        {
            Console.WriteLine("No encontré el juego abierto (o no se pudo leer su memoria).");
            return 1;
        }

        switch (sub)
        {
            case "info":
                Info(memory);
                return 0;
            case "inventario":
                return Inventory(memory, args.Skip(2));
            case "buscar":
                _scanName = args.Length > 3 ? args[3] : "scan";
                return FirstScan(memory, ParseInt(Arg(args, 2)));
            case "filtrar":
                _scanName = args.Length > 3 ? args[3] : "scan";
                return NextScan(memory, Arg(args, 2));
            case "lista":
                _scanName = args.Length > 2 ? args[2] : "scan";
                return ListSaved(memory);
            case "ver":
                return Dump(memory, ParseAddress(Arg(args, 2)), args.Length > 3 ? ParseInt(args[3]) : 32);
            case "punteros":
                return Pointers(memory, ParseAddress(Arg(args, 2)), args.Length > 3 ? (ulong)ParseInt(args[3]) : 0x4000);
            case "patron":
                return Pattern(memory, args.Skip(2));
            case "estado":
                return LiveState(memory, settings, args.Length > 2 ? ParseInt(args[2]) : 30);
            case "vigilar":
                return Watch(memory, args.Skip(2).ToArray());
            default:
                Console.WriteLine("Uso: memoria info | inventario vidas=N frutas=N [mascaras=N] [cajas=N] | buscar N | filtrar N|cambio|igual | lista | ver DIR [n] | punteros DIR [rango]");
                return 2;
        }
    }

    /// <summary>
    /// memoria vigilar SEGUNDOS DIR1 [DIR2 …]: every 50 ms reads 64 int32 values starting 0x80 bytes before each
    /// address and prints every change with a timestamp, so changes can be matched to what happened in the game.
    /// </summary>
    private static int Watch(GameMemory memory, string[] args)
    {
        int seconds = ParseInt(Arg(args, 0));
        ulong[] centers = args.Skip(1).Select(ParseAddress).ToArray();
        const int Count = 64;
        const int Before = 0x80;
        var last = new int[centers.Length][];
        var buffer = new byte[Count * 4];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Console.WriteLine($"Vigilando {centers.Length} zona(s) durante {seconds} s. Juega normalmente.");
        while (clock.Elapsed.TotalSeconds < seconds && !memory.HasExited)
        {
            for (int z = 0; z < centers.Length; z++)
            {
                ulong start = centers[z] - Before;
                if (!memory.TryRead(start, buffer))
                {
                    continue;
                }
                int[] now = new int[Count];
                Buffer.BlockCopy(buffer, 0, now, 0, buffer.Length);
                if (last[z] is { } prev)
                {
                    for (int i = 0; i < Count; i++)
                    {
                        if (now[i] != prev[i])
                        {
                            long rel = i * 4 - Before;
                            Console.WriteLine($"{clock.Elapsed.TotalSeconds,7:F2}s  zona {z + 1}  {(rel < 0 ? "-" : "+")}0x{Math.Abs(rel):X2}  {prev[i]} → {now[i]}");
                        }
                    }
                }
                last[z] = now;
            }
            Thread.Sleep(50);
        }
        return 0;
    }

    /// <summary>memoria estado [segundos]: prints the counters read through the pointer paths, and every event.</summary>
    private static int LiveState(GameMemory memory, CrashSenseSettings settings, int seconds)
    {
        var reader = new GameStateReader(settings.Pointers.ToPointers());
        var detector = new GameEventDetector();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        GameCounters? shown = null;
        while (clock.Elapsed.TotalSeconds < seconds && !memory.HasExited)
        {
            GameCounters c = reader.Read(memory);
            foreach (GameEvent e in detector.Update(c))
            {
                Console.WriteLine($"{clock.Elapsed.TotalSeconds,7:F2}s  EVENTO {e.Kind} x{e.Amount} (ahora {e.Value})");
            }
            if (c != shown)
            {
                Console.WriteLine($"{clock.Elapsed.TotalSeconds,7:F2}s  frutas {c.Wumpa?.ToString() ?? "-"} · cajas {c.Crates?.ToString() ?? "-"} · vidas {c.Lives?.ToString() ?? "-"} · máscaras {c.Masks?.ToString() ?? "-"}{(c.Invincible == 1 ? " · invencible" : "")}");
                shown = c;
            }
            Thread.Sleep(33);
        }
        return 0;
    }

    private static void Info(GameMemory memory)
    {
        var regions = memory.WritableRegions();
        ulong total = regions.Aggregate(0UL, (s, r) => s + r.Size);
        Console.WriteLine($"Proceso {memory.Process.ProcessName} (PID {memory.Process.Id})");
        Console.WriteLine($"Módulo principal en 0x{memory.ModuleBase:X}, {memory.ModuleSize / 1024 / 1024} MB");
        Console.WriteLine($"{regions.Count} regiones escribibles, {total / 1024 / 1024} MB");
    }

    private static int Inventory(GameMemory memory, IEnumerable<string> pairs)
    {
        var values = pairs.Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .ToDictionary(p => p[0].ToLowerInvariant(), p => ParseInt(p[1]));
        if (!values.TryGetValue("vidas", out int lives))
        {
            Console.WriteLine("Indica al menos las vidas, por ejemplo: memoria inventario vidas=4 frutas=37");
            return 2;
        }
        var constraints = new List<Int32Constraint> { new(0, lives) };
        if (values.TryGetValue("frutas", out int wumpa)) constraints.Add(new(WumpaFromLives, wumpa));
        if (values.TryGetValue("mascaras", out int masks)) constraints.Add(new(MasksFromLives, masks));
        if (values.TryGetValue("cajas", out int crates)) constraints.Add(new(CratesFromLives, crates));

        var hits = MemoryScanner.Find(memory, constraints, limit: 50);
        Console.WriteLine($"{hits.Count} coincidencia(s) con la estructura conocida del inventario:");
        foreach (ulong a in hits)
        {
            Console.WriteLine($"  vidas en 0x{a:X}: vidas {Read(memory, a)} · frutas {Read(memory, a + WumpaFromLives)} · " +
                $"máscaras {Read(memory, (ulong)((long)a + MasksFromLives))} · cajas {Read(memory, a + CratesFromLives)}");
        }
        return hits.Count > 0 ? 0 : 1;
    }

    /// <summary>memoria patron 0=4 0xC=0 -0x8=5: addresses where every offset holds its value.</summary>
    private static int Pattern(GameMemory memory, IEnumerable<string> pairs)
    {
        var constraints = pairs.Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .Select(p => new Int32Constraint(ParseOffset(p[0]), ParseInt(p[1]))).ToList();
        var hits = MemoryScanner.Find(memory, constraints, limit: 200);
        Console.WriteLine($"{hits.Count} coincidencia(s):");
        foreach (ulong a in hits.Take(40))
        {
            Console.WriteLine($"  0x{a:X}");
        }
        return 0;
    }

    private static long ParseOffset(string s)
    {
        bool negative = s.StartsWith('-');
        string t = negative ? s[1..] : s.TrimStart('+');
        long v = t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.Parse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : long.Parse(t, CultureInfo.InvariantCulture);
        return negative ? -v : v;
    }

    private static int FirstScan(GameMemory memory, int value)
    {
        var hits = MemoryScanner.Find(memory, [new Int32Constraint(0, value)], limit: 40_000_000);
        Save(hits, _ => value);
        Console.WriteLine($"{hits.Count:N0} direcciones con {value}. Cambia el valor en el juego y usa: memoria filtrar <nuevo>");
        return 0;
    }

    private static int NextScan(GameMemory memory, string what)
    {
        var (addresses, previous) = Load();
        if (addresses.Count == 0)
        {
            Console.WriteLine("No hay una búsqueda guardada. Empieza con: memoria buscar N");
            return 1;
        }
        var old = addresses.Zip(previous).ToDictionary(p => p.First, p => p.Second);
        Func<ulong, int, bool> keep = what.ToLowerInvariant() switch
        {
            "cambio" => (a, v) => v != old[a],
            "igual" => (a, v) => v == old[a],
            _ => (a, v) => v == ParseInt(what),
        };
        var kept = MemoryScanner.Filter(memory, addresses, keep);
        Save(kept, a => memory.TryReadInt32(a, out int v) ? v : 0);
        Console.WriteLine($"Quedan {kept.Count:N0} direcciones.");
        if (kept.Count <= 20)
        {
            ListSaved(memory);
        }
        return 0;
    }

    private static int ListSaved(GameMemory memory)
    {
        var (addresses, _) = Load();
        foreach (ulong a in addresses.Take(50))
        {
            string where = a >= memory.ModuleBase && a < memory.ModuleBase + (ulong)memory.ModuleSize
                ? $" (exe+0x{a - memory.ModuleBase:X})" : "";
            Console.WriteLine($"  0x{a:X}{where} = {Read(memory, a)}");
        }
        if (addresses.Count > 50)
        {
            Console.WriteLine($"  … y {addresses.Count - 50:N0} más");
        }
        return 0;
    }

    private static int Dump(GameMemory memory, ulong address, int count)
    {
        for (int i = 0; i < count; i++)
        {
            ulong a = address + (ulong)(i * 4);
            Console.WriteLine($"  +0x{i * 4:X3}  0x{a:X}  {Read(memory, a)}");
        }
        return 0;
    }

    private static int Pointers(GameMemory memory, ulong target, ulong range)
    {
        var found = MemoryScanner.FindStaticPointers(memory, target, range);
        Console.WriteLine($"{found.Count} puntero(s) en el .exe que apuntan a 0x{target:X} - 0x{range:X} o menos:");
        foreach (var (at, points) in found.Take(40))
        {
            Console.WriteLine($"  exe+0x{at - memory.ModuleBase:X} → 0x{points:X} (+0x{target - points:X})");
        }
        return 0;
    }

    private static string Read(GameMemory memory, ulong address) =>
        memory.TryReadInt32(address, out int v) ? v.ToString(CultureInfo.InvariantCulture) : "?";

    private static void Save(List<ulong> addresses, Func<ulong, int> valueOf)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        using var writer = new BinaryWriter(File.Create(StatePath));
        writer.Write(addresses.Count);
        foreach (ulong a in addresses)
        {
            writer.Write(a);
        }
        // Remember the values too, for "cambio" / "igual".
        foreach (ulong a in addresses)
        {
            writer.Write(valueOf(a));
        }
    }

    private static (List<ulong> Addresses, List<int> Values) Load()
    {
        if (!File.Exists(StatePath))
        {
            return ([], []);
        }
        using var reader = new BinaryReader(File.OpenRead(StatePath));
        int count = reader.ReadInt32();
        var addresses = new List<ulong>(count);
        for (int i = 0; i < count; i++)
        {
            addresses.Add(reader.ReadUInt64());
        }
        var values = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            values.Add(reader.ReadInt32());
        }
        return (addresses, values);
    }

    private static string Arg(string[] args, int index) =>
        args.Length > index ? args[index] : throw new ArgumentException("Falta un valor.");

    private static int ParseInt(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    private static ulong ParseAddress(string s) =>
        ulong.Parse(s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s, NumberStyles.HexNumber,
            CultureInfo.InvariantCulture);
}
