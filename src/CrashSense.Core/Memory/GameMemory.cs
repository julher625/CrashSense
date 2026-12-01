using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CrashSense.Core.Memory;

/// <summary>One committed, readable and writable block of the game's memory.</summary>
public readonly record struct MemoryRegion(ulong Start, ulong Size, bool IsImage);

/// <summary>
/// Read-only access to another process's memory (ReadProcessMemory). CrashSense never writes to the game.
/// </summary>
public sealed class GameMemory : IDisposable
{
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint MemCommit = 0x1000;
    private const uint MemImage = 0x1000000;
    private const uint PageGuard = 0x100;
    private const uint PageNoAccess = 0x01;
    private const uint ReadWriteMask = 0x04 | 0x08 | 0x40 | 0x80; // RW, WRITECOPY, EXECUTE_RW, EXECUTE_WRITECOPY

    private readonly IntPtr _handle;

    public Process Process { get; }

    /// <summary>Base address of the main module (CrashBandicootNSaneTrilogy.exe).</summary>
    public ulong ModuleBase { get; }

    public int ModuleSize { get; }

    private GameMemory(Process process, IntPtr handle)
    {
        Process = process;
        _handle = handle;
        try
        {
            ProcessModule main = process.MainModule!;
            ModuleBase = (ulong)main.BaseAddress;
            ModuleSize = main.ModuleMemorySize;
        }
        catch (Win32Exception)
        {
            // Without module info, absolute addresses still work.
        }
    }

    public static GameMemory? TryOpen(IEnumerable<string> processNames)
    {
        foreach (Process p in Process.GetProcesses())
        {
            if (!processNames.Any(n => p.ProcessName.Contains(n, StringComparison.OrdinalIgnoreCase)))
            {
                p.Dispose();
                continue;
            }
            IntPtr handle = OpenProcess(ProcessVmRead | ProcessQueryInformation, false, p.Id);
            if (handle != IntPtr.Zero)
            {
                return new GameMemory(p, handle);
            }
            p.Dispose();
        }
        return null;
    }

    public bool HasExited
    {
        get
        {
            try
            {
                return Process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }

    public bool TryRead(ulong address, Span<byte> buffer)
    {
        unsafe
        {
            fixed (byte* p = buffer)
            {
                return ReadProcessMemory(_handle, (IntPtr)(long)address, (IntPtr)p, (nuint)buffer.Length, out nuint read)
                    && read == (nuint)buffer.Length;
            }
        }
    }

    public bool TryReadInt32(ulong address, out int value)
    {
        Span<byte> b = stackalloc byte[4];
        value = 0;
        if (!TryRead(address, b))
        {
            return false;
        }
        value = BitConverter.ToInt32(b);
        return true;
    }

    public bool TryReadPointer(ulong address, out ulong value)
    {
        Span<byte> b = stackalloc byte[8];
        value = 0;
        if (!TryRead(address, b))
        {
            return false;
        }
        value = BitConverter.ToUInt64(b);
        return true;
    }

    /// <summary>Every committed, writable region (where game variables live).</summary>
    public List<MemoryRegion> WritableRegions()
    {
        var regions = new List<MemoryRegion>();
        ulong address = 0;
        int infoSize = Marshal.SizeOf<MemoryBasicInformation>();
        while (VirtualQueryEx(_handle, (IntPtr)(long)address, out MemoryBasicInformation info, (nuint)infoSize) != 0)
        {
            ulong start = (ulong)info.BaseAddress;
            ulong size = (ulong)info.RegionSize;
            if (info.State == MemCommit
                && (info.Protect & ReadWriteMask) != 0
                && (info.Protect & (PageGuard | PageNoAccess)) == 0)
            {
                regions.Add(new MemoryRegion(start, size, info.Type == MemImage));
            }
            ulong next = start + size;
            if (next <= address)
            {
                break;
            }
            address = next;
        }
        return regions;
    }

    public void Dispose()
    {
        CloseHandle(_handle);
        Process.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public IntPtr RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, IntPtr buffer, nuint size, out nuint read);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nuint VirtualQueryEx(IntPtr process, IntPtr address, out MemoryBasicInformation info, nuint length);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
