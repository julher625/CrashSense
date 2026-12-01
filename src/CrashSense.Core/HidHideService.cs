using System.Diagnostics;

namespace CrashSense.Core;

/// <summary>
/// Thin wrapper over HidHideCLI.exe. While CrashSense runs, the real DualSense is hidden from every app
/// except CrashSense itself, so the game only sees the virtual DualShock 4 (no double input).
/// </summary>
public sealed class HidHideService
{
    private static readonly string[] CandidatePaths =
    [
        @"C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe",
        @"C:\Program Files\Nefarius Software Solutions\HidHide\x86\HidHideCLI.exe",
    ];

    // HIDClass device setup class. HidHide works as an upper filter registered on this class.
    private const string HidClassKey =
        @"SYSTEM\CurrentControlSet\Control\Class\{745a17a0-74d3-11d0-b6fe-00a0c90f57da}";

    private readonly string _cliPath;

    private HidHideService(string cliPath) => _cliPath = cliPath;

    public static HidHideService? TryFind()
    {
        string? path = CandidatePaths.FirstOrDefault(File.Exists);
        return path is null ? null : new HidHideService(path);
    }

    /// <summary>False when HidHide is installed but its filter driver is not attached (broken install).</summary>
    public static bool IsFilterActive()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(HidClassKey);
        return key?.GetValue("UpperFilters") is string[] filters
            && filters.Contains("HidHide", StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> HiddenDevices() => ParseList(Run("--dev-list"), "--dev-hide");

    public IReadOnlyList<string> RegisteredApps() => ParseList(Run("--app-list"), "--app-reg");

    /// <summary>Lets <paramref name="appPath"/> see hidden devices, hides the device and turns cloaking on.</summary>
    public void HideDevice(string instancePath, string appPath)
    {
        var args = new List<string>();
        if (!RegisteredApps().Contains(appPath, StringComparer.OrdinalIgnoreCase))
        {
            args.Add($"--app-reg \"{appPath}\"");
        }
        if (!HiddenDevices().Contains(instancePath, StringComparer.OrdinalIgnoreCase))
        {
            args.Add($"--dev-hide \"{instancePath}\"");
        }
        args.Add("--cloak-on");
        Run(string.Join(' ', args));
    }

    public void UnhideDevice(string instancePath)
    {
        if (HiddenDevices().Contains(instancePath, StringComparer.OrdinalIgnoreCase))
        {
            Run($"--dev-unhide \"{instancePath}\"");
        }
    }

    private static List<string> ParseList(string output, string prefix) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => l.StartsWith(prefix, StringComparison.Ordinal))
            .Select(l => l[prefix.Length..].Trim().Trim('"'))
            .ToList();

    private string Run(string arguments)
    {
        var psi = new ProcessStartInfo(_cliPath, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("HidHideCLI no se pudo ejecutar.");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit(10_000);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"HidHideCLI ({process.ExitCode}): {error.Trim()} {output.Trim()}");
        }
        return output;
    }
}
