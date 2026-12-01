namespace CrashSense.Core;

/// <summary>
/// Encodes a <see cref="PadState"/> into the 63-byte DualShock 4 input block (a USB input report without its id).
/// ViGEm's virtual DualShock 4 takes exactly this layout, which is how gyro, touchpad and battery reach the game.
/// </summary>
public static class Ds4ReportEncoder
{
    public const int DataLength = 63;

    public static byte[] Encode(PadState s)
    {
        var d = new byte[DataLength];
        d[0] = s.LeftX;
        d[1] = s.LeftY;
        d[2] = s.RightX;
        d[3] = s.RightY;

        d[4] = (byte)((byte)s.DPad
            | (s.Square ? 0x10 : 0)
            | (s.Cross ? 0x20 : 0)
            | (s.Circle ? 0x40 : 0)
            | (s.Triangle ? 0x80 : 0));
        d[5] = (byte)((s.L1 ? 0x01 : 0)
            | (s.R1 ? 0x02 : 0)
            | (s.L2Button ? 0x04 : 0)
            | (s.R2Button ? 0x08 : 0)
            | (s.Share ? 0x10 : 0)
            | (s.Options ? 0x20 : 0)
            | (s.L3 ? 0x40 : 0)
            | (s.R3 ? 0x80 : 0));
        d[6] = (byte)((s.PS ? 0x01 : 0) | (s.TouchpadClick ? 0x02 : 0) | ((s.Counter & 0x3F) << 2));
        d[7] = s.L2;
        d[8] = s.R2;

        d[9] = (byte)s.Timestamp;
        d[10] = (byte)(s.Timestamp >> 8);

        WriteVector(d.AsSpan(12), s.Gyro);
        WriteVector(d.AsSpan(18), s.Accel);

        // Without extended data (reduced Bluetooth report) report a full battery so games don't warn.
        byte level = s.HasExtendedData ? s.BatteryLevel : (byte)8;
        d[29] = (byte)((level & 0x0F) | (s.CableConnected ? 0x10 : 0));

        d[32] = 1; // one touch packet
        d[33] = s.TouchPacketCounter;
        WriteTouch(d.AsSpan(34), s.Touch1);
        WriteTouch(d.AsSpan(38), s.Touch2);
        return d;
    }

    private static void WriteVector(Span<byte> d, Vector3S v)
    {
        d[0] = (byte)v.X;
        d[1] = (byte)(v.X >> 8);
        d[2] = (byte)v.Y;
        d[3] = (byte)(v.Y >> 8);
        d[4] = (byte)v.Z;
        d[5] = (byte)(v.Z >> 8);
    }

    private static void WriteTouch(Span<byte> d, TouchPoint t)
    {
        d[0] = (byte)((t.Active ? 0 : 0x80) | (t.Id & 0x7F));
        d[1] = (byte)t.X;
        d[2] = (byte)(((t.X >> 8) & 0x0F) | ((t.Y & 0x0F) << 4));
        d[3] = (byte)(t.Y >> 4);
    }
}
