
namespace CrashSense.Core.DualSense;

/// <summary>What a DualSense input report carries, converted to the DS4 shape the virtual controller needs.</summary>
/// <param name="Pad">Sticks, buttons, motion, touch and battery in DS4 units (touch Y scaled to the DS4 pad).</param>
/// <param name="Mute">The microphone button (the DS4 has none, so CrashSense uses it as a shortcut).</param>
/// <param name="BatteryPercent">0..100, or -1 when the report doesn't carry it.</param>
/// <param name="Charging">True while on the cable and charging or full.</param>
public sealed record DualSenseInput(PadState Pad, bool Mute, int BatteryPercent, bool Charging);

/// <summary>
/// Parses DualSense input reports: USB 0x01 (64 bytes), Bluetooth 0x31 (78 bytes) and the reduced Bluetooth
/// 0x01 report sent before the host reads a feature report. Layout from the Linux hid-playstation driver.
/// </summary>
public static class DualSenseReportParser
{
    /// <summary>DualSense touchpad resolution.</summary>
    public const int TouchMaxX = 1919;
    public const int TouchMaxY = 1079;

    public static bool TryParse(ReadOnlySpan<byte> report, ConnectionType connection, out DualSenseInput input)
    {
        input = null!;
        if (report.Length == 0)
        {
            return false;
        }

        if (connection == ConnectionType.Usb && report[0] == 0x01 && report.Length >= 64)
        {
            input = ParseFull(report[1..]);
            return true;
        }
        if (connection == ConnectionType.Bluetooth && report[0] == 0x31 && report.Length >= 65)
        {
            input = ParseFull(report[2..]);
            return true;
        }
        if (connection == ConnectionType.Bluetooth && report[0] == 0x01 && report.Length >= 10)
        {
            input = ParseReduced(report[1..]);
            return true;
        }
        return false;
    }

    // d[0] is the first byte after the report id (and after the sequence byte over Bluetooth).
    private static DualSenseInput ParseFull(ReadOnlySpan<byte> d)
    {
        byte b0 = d[7], b1 = d[8], b2 = d[9];
        byte status = d[52];
        int level = Math.Min(status & 0x0F, 10);
        int chargeState = status >> 4; // 0 discharging, 1 charging, 2 full
        bool cable = chargeState is 1 or 2;
        uint sensorTime = (uint)(d[27] | d[28] << 8 | d[29] << 16 | d[30] << 24);

        var pad = new PadState
        {
            LeftX = d[0],
            LeftY = d[1],
            RightX = d[2],
            RightY = d[3],
            L2 = d[4],
            R2 = d[5],
            DPad = Hat(b0),
            Square = (b0 & 0x10) != 0,
            Cross = (b0 & 0x20) != 0,
            Circle = (b0 & 0x40) != 0,
            Triangle = (b0 & 0x80) != 0,
            L1 = (b1 & 0x01) != 0,
            R1 = (b1 & 0x02) != 0,
            L2Button = (b1 & 0x04) != 0,
            R2Button = (b1 & 0x08) != 0,
            Share = (b1 & 0x10) != 0,     // "Create" on the DualSense
            Options = (b1 & 0x20) != 0,
            L3 = (b1 & 0x40) != 0,
            R3 = (b1 & 0x80) != 0,
            PS = (b2 & 0x01) != 0,
            TouchpadClick = (b2 & 0x02) != 0,
            Counter = (byte)(d[6] & 0x3F),
            HasExtendedData = true,
            // DualSense clock ticks are 0.33 µs; the DS4's are 5.33 µs (16x longer) and only 16 bits wide.
            Timestamp = (ushort)(sensorTime / 16),
            Gyro = Vector(d[15..]),
            Accel = Vector(d[21..]),
            // DualSense reports 0..10; the DS4 nibble is 0..8 on battery and 0..11 on the cable. Round to nearest.
            BatteryLevel = (byte)(cable ? (level * 11 + 5) / 10 : (level * 8 + 5) / 10),
            CableConnected = cable,
            TouchPacketCounter = d[6],
            Touch1 = Touch(d[32..]),
            Touch2 = Touch(d[36..]),
        };
        bool mute = (b2 & 0x04) != 0;
        return new DualSenseInput(pad, mute, Math.Min(level * 10 + 5, 100), cable);
    }

    // Reduced Bluetooth report: sticks, buttons and triggers only (same order as the DS4's reduced report).
    private static DualSenseInput ParseReduced(ReadOnlySpan<byte> d)
    {
        byte b0 = d[4], b1 = d[5], b2 = d[6];
        var pad = new PadState
        {
            LeftX = d[0],
            LeftY = d[1],
            RightX = d[2],
            RightY = d[3],
            DPad = Hat(b0),
            Square = (b0 & 0x10) != 0,
            Cross = (b0 & 0x20) != 0,
            Circle = (b0 & 0x40) != 0,
            Triangle = (b0 & 0x80) != 0,
            L1 = (b1 & 0x01) != 0,
            R1 = (b1 & 0x02) != 0,
            L2Button = (b1 & 0x04) != 0,
            R2Button = (b1 & 0x08) != 0,
            Share = (b1 & 0x10) != 0,
            Options = (b1 & 0x20) != 0,
            L3 = (b1 & 0x40) != 0,
            R3 = (b1 & 0x80) != 0,
            PS = (b2 & 0x01) != 0,
            TouchpadClick = (b2 & 0x02) != 0,
            L2 = d[7],
            R2 = d[8],
        };
        return new DualSenseInput(pad, false, -1, false);
    }

    private static DPadDirection Hat(byte b) => (b & 0x0F) is var h && h <= 7 ? (DPadDirection)h : DPadDirection.None;

    private static Vector3S Vector(ReadOnlySpan<byte> d) =>
        new((short)(d[0] | d[1] << 8), (short)(d[2] | d[3] << 8), (short)(d[4] | d[5] << 8));

    private static TouchPoint Touch(ReadOnlySpan<byte> d)
    {
        bool active = (d[0] & 0x80) == 0;
        int x = d[1] | (d[2] & 0x0F) << 8;
        int y = d[2] >> 4 | d[3] << 4;
        // The DS4 pad is shorter (943 vs 1079): scale Y so the virtual controller covers its whole pad.
        int scaledY = Math.Min(y, TouchMaxY) * TouchPoint.MaxY / TouchMaxY;
        return new TouchPoint(active, (byte)(d[0] & 0x7F), Math.Min(x, TouchPoint.MaxX - 1), Math.Min(scaledY, TouchPoint.MaxY - 1));
    }
}
