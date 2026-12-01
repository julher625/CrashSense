using CrashSense.Core;
using CrashSense.Core.DualSense;

namespace CrashSense.Tests;

public class DualSenseTests
{
    // USB input report 0x01 with known values at the offsets of the Linux hid-playstation layout.
    internal static byte[] UsbInput()
    {
        var r = new byte[64];
        r[0] = 0x01;
        Span<byte> d = r.AsSpan(1);
        d[0] = 10; d[1] = 250; d[2] = 128; d[3] = 0;   // sticks
        d[4] = 200; d[5] = 37;                         // L2, R2
        d[6] = 0x47;                                   // sequence
        d[7] = 0x05 | 0x20 | 0x80;                     // hat down-left, cross, triangle
        d[8] = 0x01 | 0x08 | 0x20 | 0x80;              // L1, R2 button, options, R3
        d[9] = 0x01 | 0x02 | 0x04;                     // PS, touchpad, mute
        d[15] = 0xFD; d[16] = 0xFF;                    // gyro X = -3
        d[17] = 0xB0; d[18] = 0x04;                    // gyro Y = 1200
        d[21] = 0x00; d[22] = 0x20;                    // accel X = 8192
        uint ts = 0x0001_2340;                         // ticks of 0.33 µs
        d[27] = (byte)ts; d[28] = (byte)(ts >> 8); d[29] = (byte)(ts >> 16); d[30] = (byte)(ts >> 24);
        // Touch 1 active, id 5, x = 1000, y = 1079 (bottom edge).
        d[32] = 0x05; d[33] = 1000 & 0xFF; d[34] = (byte)((1000 >> 8) | ((1079 & 0x0F) << 4)); d[35] = 1079 >> 4;
        d[36] = 0x80;                                  // touch 2 inactive
        d[52] = 0x18;                                  // charging, level 8
        return r;
    }

    [Fact]
    public void ParsesUsbInputReport()
    {
        Assert.True(DualSenseReportParser.TryParse(UsbInput(), ConnectionType.Usb, out DualSenseInput input));
        PadState p = input.Pad;
        Assert.Equal(((byte)10, (byte)250, (byte)128, (byte)0), (p.LeftX, p.LeftY, p.RightX, p.RightY));
        Assert.Equal(((byte)200, (byte)37), (p.L2, p.R2));
        Assert.Equal(DPadDirection.DownLeft, p.DPad);
        Assert.True(p.Cross && p.Triangle && !p.Square && !p.Circle);
        Assert.True(p.L1 && p.R2Button && p.Options && p.R3 && !p.R1 && !p.Share);
        Assert.True(p.PS && p.TouchpadClick && input.Mute);
        Assert.Equal(new Vector3S(-3, 1200, 0), p.Gyro);
        Assert.Equal(8192, p.Accel.X);
        Assert.Equal(0x0001_2340 / 16, p.Timestamp);
        Assert.True(p.Touch1.Active);
        Assert.Equal(5, p.Touch1.Id);
        Assert.Equal(1000, p.Touch1.X);
        Assert.Equal(TouchPoint.MaxY - 1, p.Touch1.Y);
        Assert.False(p.Touch2.Active);
        Assert.True(input.Charging);
        Assert.Equal(85, input.BatteryPercent);
    }

    [Fact]
    public void ParsesBluetoothFullReportWithTheSameLayoutShiftedByOne()
    {
        byte[] usb = UsbInput();
        var bt = new byte[78];
        bt[0] = 0x31;
        bt[1] = 0x10;
        usb.AsSpan(1).CopyTo(bt.AsSpan(2));
        Assert.True(DualSenseReportParser.TryParse(bt, ConnectionType.Bluetooth, out DualSenseInput input));
        Assert.True(DualSenseReportParser.TryParse(usb, ConnectionType.Usb, out DualSenseInput fromUsb));
        Assert.Equal(fromUsb.Pad, input.Pad);
    }

    [Fact]
    public void ParsesReducedBluetoothReport()
    {
        byte[] r = [0x01, 1, 2, 3, 4, 0x08 | 0x40, 0x02, 0x01, 99, 100];
        Assert.True(DualSenseReportParser.TryParse(r, ConnectionType.Bluetooth, out DualSenseInput input));
        Assert.Equal(DPadDirection.None, input.Pad.DPad);
        Assert.True(input.Pad.Circle && input.Pad.R1 && input.Pad.PS);
        Assert.Equal(((byte)99, (byte)100), (input.Pad.L2, input.Pad.R2));
        Assert.False(input.Pad.HasExtendedData);
    }

    [Fact]
    public void RejectsUnknownReports()
    {
        Assert.False(DualSenseReportParser.TryParse([0x05, 1, 2], ConnectionType.Usb, out _));
        Assert.False(DualSenseReportParser.TryParse([0x31, 0, 0], ConnectionType.Bluetooth, out _));
    }

    [Fact]
    public void TriggerEffectsMatchKnownEncodings()
    {
        Assert.Equal(new byte[] { 0x05, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, TriggerEffect.Off.Bytes.ToArray());
        Assert.Equal(TriggerEffect.Off, default);

        // Feedback from zone 0 at max strength: all 10 zones active, force 7 in each 3-bit slot.
        byte[] fb = TriggerEffect.Feedback(0, 8).Bytes.ToArray();
        Assert.Equal(0x21, fb[0]);
        Assert.Equal(0x03FF, fb[1] | fb[2] << 8);
        Assert.Equal(0x3FFF_FFFFu, (uint)(fb[3] | fb[4] << 8 | fb[5] << 16 | fb[6] << 24));

        byte[] weapon = TriggerEffect.Weapon(3, 6, 8).Bytes.ToArray();
        Assert.Equal(new byte[] { 0x25, 0x48, 0x00, 0x07, 0, 0, 0, 0, 0, 0, 0 }, weapon);

        byte[] vib = TriggerEffect.Vibration(9, 1, 30).Bytes.ToArray();
        Assert.Equal(0x26, vib[0]);
        Assert.Equal(1 << 9, vib[1] | vib[2] << 8);
        Assert.Equal(30, vib[9]);
    }

    [Fact]
    public void OutputReportPlacesFieldsAndSignsBluetooth()
    {
        var o = new DualSenseOutput(200, 100, TriggerEffect.Weapon(3, 6, 8), TriggerEffect.Feedback(2, 3),
            1, 2, 3, DualSenseOutput.PlayerLedCenter, MicLed: true);
        var common = new byte[DualSenseOutputReport.CommonLength];
        DualSenseOutputReport.WriteCommon(common, o, vibrationV2: false);
        Assert.Equal(0x0F, common[0]);
        Assert.Equal(100, common[2]);
        Assert.Equal(200, common[3]);
        Assert.Equal(1, common[8]);
        Assert.Equal(0x21, common[10]); // right trigger (R2) = Feedback
        Assert.Equal(0x25, common[21]); // left trigger (L2) = Weapon
        Assert.Equal(((byte)1, (byte)2, (byte)3), (common[44], common[45], common[46]));

        byte[] usb = DualSenseOutputReport.BuildUsb(common);
        Assert.Equal(0x02, usb[0]);
        Assert.Equal(common, usb[1..48]);

        byte[] bt = DualSenseOutputReport.BuildBluetooth(common, 3);
        Assert.Equal(((byte)0x31, (byte)0x30, (byte)0x10), (bt[0], bt[1], bt[2]));
        Assert.Equal(common, bt[3..50]);
        uint expected = Crc32.Compute([0xA2, .. bt[..74]]);
        Assert.Equal(expected, (uint)(bt[74] | bt[75] << 8 | bt[76] << 16 | bt[77] << 24));

        DualSenseOutputReport.WriteCommon(common, o, vibrationV2: true);
        Assert.Equal(0x0E, common[0]);
        Assert.Equal(0x04, common[38]);
    }

    [Fact]
    public void ParsedInputRoundTripsThroughTheDs4Encoder()
    {
        Assert.True(DualSenseReportParser.TryParse(UsbInput(), ConnectionType.Usb, out DualSenseInput input));
        byte[] ds4 = Ds4ReportEncoder.Encode(input.Pad);
        Assert.Equal(Ds4ReportEncoder.DataLength, ds4.Length);
        Assert.Equal(10, ds4[0]);
        Assert.Equal(0x05 | 0x20 | 0x80, ds4[4]);   // same hat + face bits as the DualSense
        Assert.Equal(0x01 | 0x08 | 0x20 | 0x80, ds4[5]);
        Assert.Equal(200, ds4[7]);
        Assert.Equal(0x10 | 9, ds4[29]);              // on cable, level 8 of 10 -> 9 of 11
    }

    [Fact]
    public void ParsesVirtualDs4FeedbackReport()
    {
        byte[] report = [0x05, 0x03, 0, 0, 40, 220, 9, 8, 7];
        Assert.True(VirtualFeedback.TryParseDs4OutputReport(report, out VirtualFeedback f));
        Assert.Equal(new RumbleRequest(220, 40), f.Rumble);
        Assert.Equal(new LightbarRequest(9, 8, 7), f.Lightbar);
    }
}
