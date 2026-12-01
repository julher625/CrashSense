using System.Runtime.InteropServices;

namespace CrashSense.Core.Audio;

/// <summary>
/// Captures the audio of one process only (Windows "process loopback", Windows 10 2004+), e.g. the game,
/// without Spotify or Discord mixed in. Delivers 48 kHz stereo float samples on a background thread.
/// </summary>
public sealed class ProcessAudioCapture : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;

    private const string VirtualProcessLoopbackDevice = "VAD\\Process_Loopback";
    private const int ActivationTypeProcessLoopback = 1;
    private const int LoopbackModeIncludeTree = 0;
    private const uint StreamFlagsLoopback = 0x00020000;
    private const uint StreamFlagsAutoConvertPcm = 0x80000000;
    private const uint StreamFlagsSrcDefaultQuality = 0x08000000;
    private const uint BufferFlagsSilent = 0x2;
    private const ushort VtBlob = 65;

    private static readonly Guid IAudioClientId = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid IAudioCaptureClientId = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");

    private readonly IAudioClient _client;
    private readonly IAudioCaptureClient _capture;
    private readonly Thread _thread;
    private volatile bool _running = true;

    /// <summary>Interleaved stereo float samples (L, R, L, R…). Raised on the capture thread.</summary>
    public event Action<float[], int>? DataAvailable;

    private ProcessAudioCapture(IAudioClient client, IAudioCaptureClient capture)
    {
        _client = client;
        _capture = capture;
        _client.Start();
        _thread = new Thread(Loop) { IsBackground = true, Name = "Game audio capture" };
        _thread.Start();
    }

    /// <summary>Starts capturing what <paramref name="processId"/> (and its child processes) plays.</summary>
    public static ProcessAudioCapture Start(int processId)
    {
        IAudioClient client = Activate(processId);

        // Process loopback has no mix format of its own: ask for 48 kHz stereo float and let Windows convert.
        var format = new WaveFormatEx
        {
            FormatTag = 3, // IEEE float
            Channels = Channels,
            SamplesPerSec = SampleRate,
            BitsPerSample = 32,
            BlockAlign = Channels * 4,
            AvgBytesPerSec = SampleRate * Channels * 4,
        };
        IntPtr formatPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatEx>());
        try
        {
            Marshal.StructureToPtr(format, formatPtr, false);
            const long BufferDuration = 200 * 10_000; // 200 ms in 100-ns units
            client.Initialize(0 /* shared */,
                StreamFlagsLoopback | StreamFlagsAutoConvertPcm | StreamFlagsSrcDefaultQuality,
                BufferDuration, 0, formatPtr, IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(formatPtr);
        }

        Guid captureId = IAudioCaptureClientId;
        client.GetService(ref captureId, out object captureObject);
        return new ProcessAudioCapture(client, (IAudioCaptureClient)captureObject);
    }

    private static IAudioClient Activate(int processId)
    {
        // AUDIOCLIENT_ACTIVATION_PARAMS { type, { targetProcessId, mode } }, wrapped in a VT_BLOB PROPVARIANT.
        IntPtr parameters = Marshal.AllocHGlobal(12);
        IntPtr variant = Marshal.AllocHGlobal(24);
        try
        {
            Marshal.WriteInt32(parameters, 0, ActivationTypeProcessLoopback);
            Marshal.WriteInt32(parameters, 4, processId);
            Marshal.WriteInt32(parameters, 8, LoopbackModeIncludeTree);
            for (int i = 0; i < 24; i += 4)
            {
                Marshal.WriteInt32(variant, i, 0);
            }
            Marshal.WriteInt16(variant, 0, unchecked((short)VtBlob));
            Marshal.WriteInt32(variant, 8, 12);
            Marshal.WriteIntPtr(variant, 16, parameters);

            var handler = new CompletionHandler();
            ActivateAudioInterfaceAsync(VirtualProcessLoopbackDevice, IAudioClientId, variant, handler, out _);
            if (!handler.Done.Wait(TimeSpan.FromSeconds(5)))
            {
                throw new TimeoutException("Windows no respondió al pedir el audio del juego.");
            }
            Marshal.ThrowExceptionForHR(handler.Result);
            return (IAudioClient)handler.Interface!;
        }
        finally
        {
            Marshal.FreeHGlobal(variant);
            Marshal.FreeHGlobal(parameters);
        }
    }

    private void Loop()
    {
        float[] buffer = new float[SampleRate * Channels]; // up to 1 s per packet
        while (_running)
        {
            try
            {
                _capture.GetNextPacketSize(out uint packet);
                while (packet > 0 && _running)
                {
                    _capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _);
                    int count = (int)Math.Min(frames * Channels, (uint)buffer.Length);
                    if ((flags & BufferFlagsSilent) != 0)
                    {
                        Array.Clear(buffer, 0, count);
                    }
                    else
                    {
                        Marshal.Copy(data, buffer, 0, count);
                    }
                    _capture.ReleaseBuffer(frames);
                    DataAvailable?.Invoke(buffer, count);
                    _capture.GetNextPacketSize(out packet);
                }
            }
            catch (COMException)
            {
                return; // the game closed
            }
            Thread.Sleep(5);
        }
    }

    public void Dispose()
    {
        _running = false;
        _thread.Join(TimeSpan.FromSeconds(1));
        try
        {
            _client.Stop();
        }
        catch (COMException)
        {
        }
        Marshal.ReleaseComObject(_capture);
        Marshal.ReleaseComObject(_client);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public int SamplesPerSec;
        public int AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [ComVisible(true)]
    private sealed class CompletionHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public ManualResetEventSlim Done { get; } = new();
        public int Result { get; private set; }
        public object? Interface { get; private set; }

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            operation.GetActivateResult(out int hr, out object activated);
            Result = hr;
            Interface = activated;
            Done.Set();
        }
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation operation);

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceCompletionHandler
    {
        void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivateAudioInterfaceAsyncOperation
    {
        void GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    [ComImport, Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject
    {
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        void GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}
