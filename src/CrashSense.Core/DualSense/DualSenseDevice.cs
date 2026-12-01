using HidSharp;

namespace CrashSense.Core.DualSense;

/// <summary>A DualSense (or DualSense Edge) found on the system, not opened yet.</summary>
public sealed record DualSenseDeviceInfo(string Path, int ProductId, ConnectionType Connection)
{
    /// <summary>Device instance id (what HidHide works with).</summary>
    public string InstanceId => DeviceTree.ToInstanceId(Path);

    public string Name => ProductId == DualSenseDevice.EdgeProductId ? "DualSense Edge" : "DualSense";

    public override string ToString() =>
        $"{Name} ({(Connection == ConnectionType.Bluetooth ? "Bluetooth" : "USB")})";
}

/// <summary>
/// An open DualSense. Reads input on a background thread (<see cref="InputReceived"/>) and sends rumble,
/// adaptive triggers and lights with <see cref="SetOutput"/>. Never sends audio or haptics streams.
/// </summary>
public sealed class DualSenseDevice : IDisposable
{
    public const int SonyVendorId = 0x054C;
    public const int ProductId = 0x0CE6;
    public const int EdgeProductId = 0x0DF2;

    private const string BluetoothHidServiceGuid = "00001124-0000-1000-8000-00805f9b34fb";
    private const byte CalibrationFeature = 0x05;
    private const byte FirmwareFeature = 0x20;

    private readonly HidDevice _device;
    private readonly HidStream _stream;
    private readonly int _outputLength;
    private readonly object _writeLock = new();
    private readonly byte[] _common = new byte[DualSenseOutputReport.CommonLength];
    private Thread? _readThread;
    private volatile bool _running;
    private DualSenseOutput? _lastOutput;
    private byte _btSequence;

    public DualSenseDeviceInfo Info { get; }
    public ConnectionType Connection => Info.Connection;

    /// <summary>Firmware "update version" (e.g. 0x0224), or 0 if it couldn't be read.</summary>
    public int FirmwareUpdateVersion { get; }

    /// <summary>Firmware 2.24+ uses the second rumble-emulation flag.</summary>
    public bool UsesVibrationV2 => FirmwareUpdateVersion >= 0x0224;

    public DualSenseInput? Input { get; private set; }

    public event EventHandler<DualSenseInput>? InputReceived;

    public event EventHandler<Exception?>? Disconnected;

    private DualSenseDevice(HidDevice device, HidStream stream, DualSenseDeviceInfo info)
    {
        _device = device;
        _stream = stream;
        Info = info;
        _outputLength = SafeLength(device.GetMaxOutputReportLength);

        // Reading the calibration report also switches Bluetooth from the reduced 0x01 report to the full 0x31.
        TryGetFeature(CalibrationFeature, out _);
        if (TryGetFeature(FirmwareFeature, out byte[]? firmware) && firmware!.Length >= 46)
        {
            FirmwareUpdateVersion = firmware[44] | firmware[45] << 8;
        }
    }

    public static IReadOnlyList<DualSenseDeviceInfo> Enumerate() =>
        FindHidDevices().Select(ToInfo).ToList();

    public static DualSenseDevice Open(DualSenseDeviceInfo info)
    {
        HidDevice device = FindHidDevices().FirstOrDefault(d => d.DevicePath == info.Path)
            ?? throw new InvalidOperationException("El DualSense ya no está disponible.");

        if (!device.TryOpen(out HidStream stream))
        {
            throw new InvalidOperationException(
                "No se pudo abrir el DualSense. Cierra DSX, DS4Windows u otra app que lo tenga en uso, " +
                "y revisa que HidHide no lo esté ocultando para esta app.");
        }

        var ds = new DualSenseDevice(device, stream, info);
        ds.SendLightbarSetup();
        return ds;
    }

    public void Start()
    {
        if (_running)
        {
            return;
        }
        _running = true;
        _readThread = new Thread(ReadLoop) { IsBackground = true, Name = "DualSense reader" };
        _readThread.Start();
    }

    /// <summary>Sends rumble, triggers and lights. Skips the write when nothing changed.</summary>
    public void SetOutput(DualSenseOutput output)
    {
        lock (_writeLock)
        {
            if (_lastOutput == output)
            {
                return;
            }
            DualSenseOutputReport.WriteCommon(_common, output, UsesVibrationV2);
            Write(_common);
            _lastOutput = output;
        }
    }

    public void Dispose()
    {
        _running = false;
        try
        {
            // Leave the controller as a game would expect it: no rumble, free triggers.
            if (_lastOutput is { } last)
            {
                SetOutput(last with
                {
                    HeavyMotor = 0,
                    LightMotor = 0,
                    LeftTrigger = TriggerEffect.Off,
                    RightTrigger = TriggerEffect.Off,
                    MicLed = false,
                });
            }
        }
        catch (Exception)
        {
            // The controller may already be gone.
        }
        _stream.Dispose();
        _readThread?.Join(TimeSpan.FromSeconds(1));
    }

    private void SendLightbarSetup()
    {
        lock (_writeLock)
        {
            DualSenseOutputReport.WriteLightbarSetup(_common);
            Write(_common);
        }
    }

    private void Write(byte[] common)
    {
        byte[] report = Connection == ConnectionType.Bluetooth
            ? DualSenseOutputReport.BuildBluetooth(common, _btSequence++)
            : DualSenseOutputReport.BuildUsb(common, _outputLength);
        _stream.Write(report);
    }

    private bool TryGetFeature(byte reportId, out byte[]? data)
    {
        data = null;
        int length = SafeLength(_device.GetMaxFeatureReportLength);
        if (length <= 0)
        {
            return false;
        }
        try
        {
            var buffer = new byte[length];
            buffer[0] = reportId;
            _stream.GetFeature(buffer);
            data = buffer;
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private void ReadLoop()
    {
        var buffer = new byte[Math.Max(SafeLength(_device.GetMaxInputReportLength), 78)];
        _stream.ReadTimeout = 2000;
        Exception? error = null;

        while (_running)
        {
            int read;
            try
            {
                read = _stream.Read(buffer, 0, buffer.Length);
            }
            catch (TimeoutException)
            {
                continue;
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                error = _running ? ex : null;
                break;
            }

            try
            {
                if (read > 0 && DualSenseReportParser.TryParse(buffer.AsSpan(0, read), Connection, out DualSenseInput input))
                {
                    Input = input;
                    InputReceived?.Invoke(this, input);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DualSense subscriber error: {ex}");
            }
        }

        if (_running)
        {
            _running = false;
            Disconnected?.Invoke(this, error);
        }
    }

    private static IEnumerable<HidDevice> FindHidDevices() =>
        DeviceList.Local.GetHidDevices(SonyVendorId)
            .Where(d => (d.ProductID == ProductId || d.ProductID == EdgeProductId)
                && !DeviceTree.IsVirtual(DeviceTree.ToInstanceId(d.DevicePath)));

    private static DualSenseDeviceInfo ToInfo(HidDevice d)
    {
        bool bluetooth = d.DevicePath.Contains(BluetoothHidServiceGuid, StringComparison.OrdinalIgnoreCase);
        return new DualSenseDeviceInfo(d.DevicePath, d.ProductID,
            bluetooth ? ConnectionType.Bluetooth : ConnectionType.Usb);
    }

    private static int SafeLength(Func<int> getter)
    {
        try
        {
            return getter();
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
