
namespace CrashSense.Core.DualSense;

/// <summary>Everything CrashSense sets on a DualSense: rumble, adaptive triggers, lightbar and LEDs.</summary>
public readonly record struct DualSenseOutput(
    byte HeavyMotor,
    byte LightMotor,
    TriggerEffect LeftTrigger,
    TriggerEffect RightTrigger,
    byte Red,
    byte Green,
    byte Blue,
    byte PlayerLeds,
    bool MicLed,
    bool AudioHaptics = false)
{
    /// <summary>Player LEDs bit mask (5 LEDs under the touchpad, bit 0 = leftmost).</summary>
    public const byte PlayerLedCenter = 0x04;

    public static DualSenseOutput Default { get; } =
        new(0, 0, TriggerEffect.Off, TriggerEffect.Off, 0, 0, 64, PlayerLedCenter, false);
}

/// <summary>
/// Builds DualSense output reports. Layout from the Linux hid-playstation driver
/// (struct dualsense_output_report_common, 47 bytes), sent as report 0x02 over USB and 0x31 over Bluetooth.
/// </summary>
public static class DualSenseOutputReport
{
    public const int CommonLength = 47;
    public const int UsbLength = 48;
    public const int BluetoothLength = 78;

    // valid_flag0
    private const byte CompatibleVibration = 0x01;
    private const byte HapticsSelect = 0x02;
    private const byte RightTriggerEffect = 0x04;
    private const byte LeftTriggerEffect = 0x08;

    // valid_flag1
    private const byte MicMuteLedControl = 0x01;
    private const byte LightbarControl = 0x04;
    private const byte PlayerIndicatorControl = 0x10;

    // valid_flag2
    private const byte LightbarSetupControl = 0x02;
    private const byte CompatibleVibration2 = 0x04;
    private const byte LightbarSetupLightOut = 0x02;

    /// <summary>
    /// Fills the 47-byte common block. <paramref name="vibrationV2"/> must be true on firmware 2.24 and later,
    /// which ignores the old "compatible vibration" flag.
    /// </summary>
    /// <remarks>
    /// With <see cref="DualSenseOutput.AudioHaptics"/> the rumble-emulation flags are left out, so the haptic
    /// motors follow the audio sent to channels 3-4 of the controller's USB sound card instead.
    /// </remarks>
    public static void WriteCommon(Span<byte> c, in DualSenseOutput o, bool vibrationV2)
    {
        c[..CommonLength].Clear();
        byte rumbleFlags = o.AudioHaptics ? (byte)0 : (byte)(HapticsSelect | (vibrationV2 ? 0 : CompatibleVibration));
        c[0] = (byte)(rumbleFlags | RightTriggerEffect | LeftTriggerEffect);
        c[1] = MicMuteLedControl | LightbarControl | PlayerIndicatorControl;
        c[2] = o.AudioHaptics ? (byte)0 : o.LightMotor;   // motor_right: small, high-frequency
        c[3] = o.AudioHaptics ? (byte)0 : o.HeavyMotor;   // motor_left: big, low-frequency
        c[8] = (byte)(o.MicLed ? 1 : 0);
        o.RightTrigger.Bytes.CopyTo(c[10..]);
        o.LeftTrigger.Bytes.CopyTo(c[21..]);
        c[38] = (byte)(vibrationV2 && !o.AudioHaptics ? CompatibleVibration2 : 0);
        c[42] = 0; // LED brightness: 0 = high
        c[43] = (byte)(o.PlayerLeds & 0x1F);
        c[44] = o.Red;
        c[45] = o.Green;
        c[46] = o.Blue;
    }

    /// <summary>
    /// Turns off the blue "pairing" animation the controller runs on its own, so our lightbar colour shows.
    /// The driver sends this once after connecting.
    /// </summary>
    public static void WriteLightbarSetup(Span<byte> c)
    {
        c[..CommonLength].Clear();
        c[38] = LightbarSetupControl;
        c[41] = LightbarSetupLightOut;
    }

    public static byte[] BuildUsb(ReadOnlySpan<byte> common, int minimumLength = UsbLength)
    {
        var report = new byte[Math.Max(UsbLength, minimumLength)];
        report[0] = 0x02;
        common[..CommonLength].CopyTo(report.AsSpan(1));
        return report;
    }

    /// <summary>Bluetooth report 0x31: sequence tag, 0x10 tag byte, common block, CRC-32 over 0xA2 + bytes 0..73.</summary>
    public static byte[] BuildBluetooth(ReadOnlySpan<byte> common, byte sequence)
    {
        var report = new byte[BluetoothLength];
        report[0] = 0x31;
        report[1] = (byte)((sequence & 0x0F) << 4);
        report[2] = 0x10;
        common[..CommonLength].CopyTo(report.AsSpan(3));

        uint crc = Crc32.Update(0xFFFFFFFFu, [0xA2]);
        crc = Crc32.Finish(Crc32.Update(crc, report.AsSpan(0, BluetoothLength - 4)));
        report[74] = (byte)crc;
        report[75] = (byte)(crc >> 8);
        report[76] = (byte)(crc >> 16);
        report[77] = (byte)(crc >> 24);
        return report;
    }
}
