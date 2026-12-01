namespace CrashSense.Core;

public enum ConnectionType
{
    Usb,
    Bluetooth,
}

/// <summary>Direction of the D-pad as a hat switch (0-7, 8 = released). Same values on DS4 and DualSense.</summary>
public enum DPadDirection : byte
{
    Up = 0,
    UpRight = 1,
    Right = 2,
    DownRight = 3,
    Down = 4,
    DownLeft = 5,
    Left = 6,
    UpLeft = 7,
    None = 8,
}

/// <summary>One touchpad finger, in DualShock 4 coordinates.</summary>
public readonly record struct TouchPoint(bool Active, byte Id, int X, int Y)
{
    /// <summary>DualShock 4 touchpad resolution.</summary>
    public const int MaxX = 1920;
    public const int MaxY = 943;
}

public readonly record struct Vector3S(short X, short Y, short Z);

/// <summary>
/// Controller state in DualShock 4 terms: what the virtual DS4 reports to the game.
/// </summary>
public sealed record PadState
{
    // Sticks: 0..255, 128 = centre. Y grows downwards.
    public byte LeftX { get; init; } = 128;
    public byte LeftY { get; init; } = 128;
    public byte RightX { get; init; } = 128;
    public byte RightY { get; init; } = 128;

    // Analog triggers: 0..255.
    public byte L2 { get; init; }
    public byte R2 { get; init; }

    public DPadDirection DPad { get; init; } = DPadDirection.None;

    public bool Square { get; init; }
    public bool Cross { get; init; }
    public bool Circle { get; init; }
    public bool Triangle { get; init; }
    public bool L1 { get; init; }
    public bool R1 { get; init; }
    public bool L2Button { get; init; }
    public bool R2Button { get; init; }
    public bool Share { get; init; }
    public bool Options { get; init; }
    public bool L3 { get; init; }
    public bool R3 { get; init; }
    public bool PS { get; init; }
    public bool TouchpadClick { get; init; }

    /// <summary>6-bit rolling counter.</summary>
    public byte Counter { get; init; }

    /// <summary>False for the reduced Bluetooth report, which carries only sticks, buttons and triggers.</summary>
    public bool HasExtendedData { get; init; }

    /// <summary>DS4 clock in units of ~5.33 µs; games integrate the gyro with it.</summary>
    public ushort Timestamp { get; init; }

    public Vector3S Gyro { get; init; }
    public Vector3S Accel { get; init; }

    /// <summary>DS4 battery nibble: 0..8 on battery, 0..11 while on the cable.</summary>
    public byte BatteryLevel { get; init; }
    public bool CableConnected { get; init; }

    public byte TouchPacketCounter { get; init; }
    public TouchPoint Touch1 { get; init; }
    public TouchPoint Touch2 { get; init; }

    public static PadState Neutral { get; } = new();
}
