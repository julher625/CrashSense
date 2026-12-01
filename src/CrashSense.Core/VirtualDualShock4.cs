using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;

namespace CrashSense.Core;

public readonly record struct RumbleRequest(byte HeavyMotor, byte LightMotor);

public readonly record struct LightbarRequest(byte Red, byte Green, byte Blue);

/// <summary>Rumble and/or lightbar the game sent to the virtual DualShock 4. Null = not part of this request.</summary>
public readonly record struct VirtualFeedback(RumbleRequest? Rumble, LightbarRequest? Lightbar)
{
    /// <summary>
    /// Decodes the DS4 USB output report (0x05) ViGEm hands back. Byte 1 says which parts are valid:
    /// 0x01 rumble, 0x02 lightbar.
    /// </summary>
    public static bool TryParseDs4OutputReport(ReadOnlySpan<byte> report, out VirtualFeedback feedback)
    {
        feedback = default;
        if (report.Length < 9 || report[0] != 0x05)
        {
            return false;
        }
        byte flags = report[1];
        RumbleRequest? rumble = (flags & 0x01) != 0 ? new RumbleRequest(report[5], report[4]) : null;
        LightbarRequest? light = (flags & 0x02) != 0 ? new LightbarRequest(report[6], report[7], report[8]) : null;
        if (rumble is null && light is null)
        {
            return false;
        }
        feedback = new VirtualFeedback(rumble, light);
        return true;
    }
}

/// <summary>Connection to the ViGEm Bus driver, which creates virtual controllers.</summary>
public sealed class ViGEmBus : IDisposable
{
    private readonly ViGEmClient _client;

    private ViGEmBus(ViGEmClient client) => _client = client;

    public static bool TryConnect(out ViGEmBus? bus, out string? error)
    {
        try
        {
            bus = new ViGEmBus(new ViGEmClient());
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            bus = null;
            error = "No se encontró el driver ViGEm Bus / ViGEm Bus driver not found: "
                + "https://github.com/nefarius/ViGEmBus/releases "
                + $"({ex.GetType().Name})";
            return false;
        }
    }

    /// <summary>Plugs in a virtual DualShock 4 (054C:05C4, the model Crash N. Sane Trilogy recognises).</summary>
    public VirtualDualShock4 CreateDualShock4() => new(_client);

    public void Dispose() => _client.Dispose();
}

/// <summary>A virtual DualShock 4 on the ViGEm bus. The game sees it as a real PS4 controller.</summary>
public sealed class VirtualDualShock4 : IDisposable
{
    private readonly IDualShock4Controller _pad;
    private readonly Thread _feedbackThread;
    private volatile bool _running = true;

    internal VirtualDualShock4(ViGEmClient client)
    {
        _pad = client.CreateDualShock4Controller();
        _pad.AutoSubmitReport = false;
        _pad.Connect();
        _feedbackThread = new Thread(FeedbackLoop) { IsBackground = true, Name = "Virtual DS4 feedback" };
        _feedbackThread.Start();
    }

    /// <summary>Raised on a background thread when the game sends rumble or a lightbar colour.</summary>
    public event EventHandler<VirtualFeedback>? FeedbackReceived;

    public void Update(PadState state)
    {
        if (_running)
        {
            _pad.SubmitRawReport(Ds4ReportEncoder.Encode(state));
        }
    }

    public void Dispose()
    {
        if (!_running)
        {
            return;
        }
        _running = false;
        try
        {
            _pad.Disconnect();
        }
        catch (Exception)
        {
            // ViGEm may already have dropped the target.
        }
        _feedbackThread.Join(TimeSpan.FromSeconds(1));
    }

    private void FeedbackLoop()
    {
        while (_running)
        {
            byte[] report;
            try
            {
                report = _pad.AwaitRawOutputReport(250, out bool timedOut).ToArray();
                if (timedOut)
                {
                    continue;
                }
            }
            catch (Exception)
            {
                return; // disconnected while waiting
            }

            if (VirtualFeedback.TryParseDs4OutputReport(report, out VirtualFeedback feedback))
            {
                FeedbackReceived?.Invoke(this, feedback);
            }
        }
    }
}
