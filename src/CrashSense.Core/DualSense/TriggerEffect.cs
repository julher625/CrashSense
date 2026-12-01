namespace CrashSense.Core.DualSense;

/// <summary>
/// One adaptive trigger effect: the 11 bytes the DualSense takes per trigger in its output report.
/// Encodings follow Nielk1's reverse-engineered "TriggerEffectGenerator" (the same ones DSX and DS4Windows use).
/// The trigger travel is split into 10 zones: 0 = released, 9 = fully pressed.
/// </summary>
public readonly struct TriggerEffect : IEquatable<TriggerEffect>
{
    public const int Length = 11;

    private readonly byte[]? _bytes;

    private TriggerEffect(byte[] bytes) => _bytes = bytes;

    /// <summary>The 11 bytes to copy into the output report (Off when created with <c>default</c>).</summary>
    public ReadOnlySpan<byte> Bytes => _bytes ?? OffBytes;

    private static readonly byte[] OffBytes = [0x05, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    /// <summary>No resistance: the trigger moves freely.</summary>
    public static TriggerEffect Off { get; } = new(OffBytes);

    /// <summary>
    /// Constant resistance from <paramref name="startZone"/> (0-9) to the end of the travel.
    /// <paramref name="strength"/> 1 (light) to 8 (hard).
    /// </summary>
    public static TriggerEffect Feedback(int startZone, int strength)
    {
        startZone = Math.Clamp(startZone, 0, 9);
        byte force = (byte)((Math.Clamp(strength, 1, 8) - 1) & 0x07);
        uint forceZones = 0;
        ushort activeZones = 0;
        for (int i = startZone; i < 10; i++)
        {
            forceZones |= (uint)force << (3 * i);
            activeZones |= (ushort)(1 << i);
        }
        var b = new byte[Length];
        b[0] = 0x21;
        b[1] = (byte)activeZones;
        b[2] = (byte)(activeZones >> 8);
        b[3] = (byte)forceZones;
        b[4] = (byte)(forceZones >> 8);
        b[5] = (byte)(forceZones >> 16);
        b[6] = (byte)(forceZones >> 24);
        return new TriggerEffect(b);
    }

    /// <summary>
    /// A "gun trigger": resistance that builds between <paramref name="startZone"/> (2-7) and
    /// <paramref name="endZone"/> (start+1 to 8), then breaks with a click. <paramref name="strength"/> 1-8.
    /// </summary>
    public static TriggerEffect Weapon(int startZone, int endZone, int strength)
    {
        startZone = Math.Clamp(startZone, 2, 7);
        endZone = Math.Clamp(endZone, startZone + 1, 8);
        ushort zones = (ushort)((1 << startZone) | (1 << endZone));
        var b = new byte[Length];
        b[0] = 0x25;
        b[1] = (byte)zones;
        b[2] = (byte)(zones >> 8);
        b[3] = (byte)((Math.Clamp(strength, 1, 8) - 1) & 0x07);
        return new TriggerEffect(b);
    }

    /// <summary>
    /// The trigger itself vibrates from <paramref name="startZone"/> (0-9) onwards.
    /// <paramref name="amplitude"/> 1-8, <paramref name="frequencyHz"/> 1-255.
    /// </summary>
    public static TriggerEffect Vibration(int startZone, int amplitude, int frequencyHz)
    {
        startZone = Math.Clamp(startZone, 0, 9);
        byte strength = (byte)((Math.Clamp(amplitude, 1, 8) - 1) & 0x07);
        uint amplitudeZones = 0;
        ushort activeZones = 0;
        for (int i = startZone; i < 10; i++)
        {
            amplitudeZones |= (uint)strength << (3 * i);
            activeZones |= (ushort)(1 << i);
        }
        var b = new byte[Length];
        b[0] = 0x26;
        b[1] = (byte)activeZones;
        b[2] = (byte)(activeZones >> 8);
        b[3] = (byte)amplitudeZones;
        b[4] = (byte)(amplitudeZones >> 8);
        b[5] = (byte)(amplitudeZones >> 16);
        b[6] = (byte)(amplitudeZones >> 24);
        b[9] = (byte)Math.Clamp(frequencyHz, 1, 255);
        return new TriggerEffect(b);
    }

    public bool Equals(TriggerEffect other) => Bytes.SequenceEqual(other.Bytes);

    public override bool Equals(object? obj) => obj is TriggerEffect other && Equals(other);

    public static bool operator ==(TriggerEffect a, TriggerEffect b) => a.Equals(b);

    public static bool operator !=(TriggerEffect a, TriggerEffect b) => !a.Equals(b);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(Bytes);
        return hash.ToHashCode();
    }

    public override string ToString() => Bytes[0] switch
    {
        0x21 => "resistencia",
        0x25 => "gatillo de arma",
        0x26 => "vibración",
        _ => "libre",
    };
}
