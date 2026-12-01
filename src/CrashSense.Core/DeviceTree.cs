using System.Runtime.InteropServices;
using System.Text;

namespace CrashSense.Core;

/// <summary>Helpers over the Windows PnP device tree (cfgmgr32).</summary>
public static class DeviceTree
{
    private const int CrSuccess = 0;
    private const int MaxDeviceIdLength = 200;

    /// <summary>
    /// Converts a HID device path (\\?\hid#vid_054c&amp;pid_0ce6#9&amp;abc&amp;0&amp;0000#{guid}) to its
    /// device instance id (HID\VID_054C&amp;PID_0CE6\9&amp;ABC&amp;0&amp;0000), which is what HidHide uses.
    /// </summary>
    public static string ToInstanceId(string devicePath)
    {
        string p = devicePath;
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            p = p[4..];
        }
        int lastHash = p.LastIndexOf('#');
        if (lastHash > 0 && p.IndexOf('{', lastHash) == lastHash + 1)
        {
            p = p[..lastHash]; // drop the interface class GUID
        }
        return p.Replace('#', '\\').ToUpperInvariant();
    }

    /// <summary>True when the device hangs off a software bus (ViGEm and similar): a virtual controller.</summary>
    public static bool IsVirtual(string instanceId)
    {
        foreach (string ancestor in Ancestors(instanceId))
        {
            if (ancestor.StartsWith(@"ROOT\SYSTEM\", StringComparison.OrdinalIgnoreCase)
                || ancestor.Contains("VIGEM", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static IEnumerable<string> Ancestors(string instanceId)
    {
        if (!OperatingSystem.IsWindows()
            || CM_Locate_DevNodeW(out uint node, instanceId, 0) != CrSuccess)
        {
            yield break;
        }
        for (int depth = 0; depth < 8; depth++)
        {
            if (CM_Get_Parent(out uint parent, node, 0) != CrSuccess)
            {
                yield break;
            }
            var buffer = new StringBuilder(MaxDeviceIdLength);
            if (CM_Get_Device_IDW(parent, buffer, buffer.Capacity, 0) != CrSuccess)
            {
                yield break;
            }
            yield return buffer.ToString();
            node = parent;
        }
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int bufferLen, uint flags);
}
