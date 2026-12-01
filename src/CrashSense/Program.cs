using System.Diagnostics;
using System.Text;
using CrashSense.Core;
using CrashSense.Core.DualSense;
using CrashSense.Core.Feedback;

namespace CrashSense;

/// <summary>
/// CrashSense: DualSense -> virtual DualShock 4 bridge with adaptive triggers driven by the game's rumble.
///   CrashSense            run the bridge (Ctrl+C to quit)
///   CrashSense --siempre  same, but effects run even if the game isn't open (for testing)
///   CrashSense demo       try the trigger effects without the game
///   CrashSense leer [s]   show what the DualSense sends, for s seconds
///   CrashSense lista      list the DualSense controllers found
/// </summary>
internal static class Program
{
    private static readonly CancellationTokenSource Quit = new();

    /// <summary>--haptica-siempre: game audio on the haptic motors all the time (for tuning).</summary>
    private static bool _hapticAlways;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Quit.Cancel();
        };

        string command = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal))?.ToLowerInvariant() ?? "";
        bool always = args.Contains("--siempre", StringComparer.OrdinalIgnoreCase);
        _hapticAlways = args.Contains("--haptica-siempre", StringComparer.OrdinalIgnoreCase);
        try
        {
            return command switch
            {
                "lista" or "list" => List(),
                "leer" or "read" => Read(args.Length > 1 && int.TryParse(args[1], out int s) ? s : 5),
                "demo" => Demo(),
                "haptica" => HapticsTest(args),
                "memoria" => MemoryTool.Run(args, CrashSenseSettings.LoadOrCreate(CrashSenseSettings.DefaultPath, out _)),
                "" => Run(always),
                _ => Usage(),
            };
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static int Usage()
    {
        Console.WriteLine("Uso: CrashSense [--siempre] | demo | leer [segundos] | lista");
        return 2;
    }

    private static int List()
    {
        var found = DualSenseDevice.Enumerate();
        if (found.Count == 0)
        {
            Console.WriteLine("No se encontró ningún DualSense.");
            return 1;
        }
        foreach (var info in found)
        {
            Console.WriteLine($"{info}  {info.InstanceId}");
        }
        return 0;
    }

    private static DualSenseDeviceInfo? FindController() =>
        DualSenseDevice.Enumerate().OrderBy(i => i.Connection == ConnectionType.Usb ? 0 : 1).FirstOrDefault();

    private static DualSenseDevice OpenOrThrow()
    {
        DualSenseDeviceInfo info = FindController()
            ?? throw new InvalidOperationException("No se encontró ningún DualSense. Conéctalo por USB o Bluetooth.");
        var device = DualSenseDevice.Open(info);
        Console.WriteLine($"Conectado: {info} · firmware 0x{device.FirmwareUpdateVersion:X4}");
        return device;
    }

    private static int Read(int seconds)
    {
        using var device = OpenOrThrow();
        device.Start();
        var end = Stopwatch.StartNew();
        while (end.Elapsed.TotalSeconds < seconds && !Quit.IsCancellationRequested)
        {
            if (device.Input is { } input)
            {
                PadState p = input.Pad;
                Status($"Izq {p.LeftX,3},{p.LeftY,3}  Der {p.RightX,3},{p.RightY,3}  L2 {p.L2,3}  R2 {p.R2,3}  " +
                    $"{Buttons(p)}{(input.Mute ? " MUTE" : "")}  bat {input.BatteryPercent}%{(input.Charging ? " (cargando)" : "")}  " +
                    $"giro {p.Gyro.X},{p.Gyro.Y},{p.Gyro.Z}");
            }
            Thread.Sleep(50);
        }
        Console.WriteLine();
        return 0;
    }

    private static int Demo()
    {
        using var device = OpenOrThrow();
        device.Start();
        var orange = DualSenseOutput.Default with { Red = 255, Green = 90, Blue = 0, PlayerLeds = DualSenseOutput.PlayerLedCenter };

        (string Text, DualSenseOutput Output, int Ms)[] steps =
        [
            ("Resistencia suave en L2 y R2 (aprieta los gatillos)", orange with
                { LeftTrigger = TriggerEffect.Feedback(3, 2), RightTrigger = TriggerEffect.Feedback(3, 2) }, 5000),
            ("Resistencia fuerte", orange with
                { LeftTrigger = TriggerEffect.Feedback(2, 8), RightTrigger = TriggerEffect.Feedback(2, 8) }, 5000),
            ("Gatillo de arma: R2 hace clic a mitad de recorrido", orange with
                { RightTrigger = TriggerEffect.Weapon(3, 6, 8) }, 5000),
            ("Golpe fuerte: los gatillos vibran a 30 Hz + vibración grande", orange with
                { HeavyMotor = 200, LeftTrigger = TriggerEffect.Vibration(0, 8, 30), RightTrigger = TriggerEffect.Vibration(0, 8, 30),
                  Red = 255, Green = 200, Blue = 150 }, 1500),
            ("Golpe suave: los gatillos vibran a 90 Hz + vibración pequeña", orange with
                { LightMotor = 160, LeftTrigger = TriggerEffect.Vibration(0, 4, 90), RightTrigger = TriggerEffect.Vibration(0, 4, 90) }, 1500),
            ("Todo apagado", DualSenseOutput.Default, 500),
        ];

        foreach (var (text, output, ms) in steps)
        {
            if (Quit.IsCancellationRequested)
            {
                break;
            }
            Console.WriteLine($"→ {text}");
            device.SetOutput(output);
            Quit.Token.WaitHandle.WaitOne(ms);
        }
        device.SetOutput(DualSenseOutput.Default);
        return 0;
    }

    /// <summary>
    /// haptica tono: test tone on the haptic motors (left, then right). haptica juego [s]: the game's own audio
    /// on the haptic motors for s seconds. USB only.
    /// </summary>
    private static int HapticsTest(string[] args)
    {
        string mode = args.Length > 1 ? args[1].ToLowerInvariant() : "tono";
        if (mode == "sesiones")
        {
            using var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator();
            foreach (var dev in enumerator.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.DeviceState.Active))
            {
                var sessions = dev.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var session = sessions[i];
                    string name;
                    try { name = System.Diagnostics.Process.GetProcessById((int)session.GetProcessID).ProcessName; }
                    catch (Exception) { name = "?"; }
                    Console.WriteLine($"{dev.FriendlyName} | {name} (PID {session.GetProcessID}) | {session.State} | pico {session.AudioMeterInformation.MasterPeakValue:F3} | silenciado {session.SimpleAudioVolume.Mute}");
                }
            }
            return 0;
        }
        using var device = OpenOrThrow();
        device.SetOutput(DualSenseOutput.Default with { Red = 255, Green = 200, Blue = 40, AudioHaptics = true });
        using var haptics = CrashSense.Core.Audio.DualSenseHaptics.TryOpen(new CrashSense.Core.Audio.HapticSettings(), out string? error);
        if (haptics is null)
        {
            Console.WriteLine(error);
            return 1;
        }
        Console.WriteLine($"Audio: {haptics.DeviceName}");
        if (mode == "tono")
        {
            Console.WriteLine("Tono de 150 Hz: medio segundo en el motor izquierdo, medio en el derecho, durante 4 s.");
            haptics.PlayTestTone(150, TimeSpan.FromSeconds(4));
            Quit.Token.WaitHandle.WaitOne(4500);
            return 0;
        }

        int seconds = args.Length > 2 && int.TryParse(args[2], out int s) ? s : 10;
        var settings = CrashSenseSettings.LoadOrCreate(CrashSenseSettings.DefaultPath, out _);
        using var game = CrashSense.Core.Memory.GameMemory.TryOpen(settings.GameProcesses)
            ?? throw new InvalidOperationException("No encontré el juego abierto.");
        using var capture = CrashSense.Core.Audio.ProcessAudioCapture.Start(game.Process.Id);
        long samples = 0;
        float peak = 0;
        capture.DataAvailable += (data, count) =>
        {
            haptics.Push(data, count);
            samples += count;
            for (int i = 0; i < count; i++) peak = Math.Max(peak, Math.Abs(data[i]));
        };
        haptics.Active = true;
        Console.WriteLine($"Audio del juego → motores hápticos durante {seconds} s…");
        Quit.Token.WaitHandle.WaitOne(seconds * 1000);
        haptics.Active = false;
        Thread.Sleep(100);
        Console.WriteLine($"Capturadas {samples / 2 / 48000.0:F1} s de audio, pico {peak:F2}.");
        return 0;
    }

    private static int Run(bool always)
    {
        string settingsPath = CrashSenseSettings.DefaultPath;
        var settings = CrashSenseSettings.LoadOrCreate(settingsPath, out string? warning);
        Console.WriteLine("CrashSense · DualSense → DualShock 4 virtual con gatillos adaptativos");
        Console.WriteLine($"Ajustes: {settingsPath}");
        if (warning is not null)
        {
            Console.WriteLine(warning);
        }

        if (!ViGEmBus.TryConnect(out ViGEmBus? host, out string? vigemError))
        {
            Console.WriteLine(vigemError);
            return 1;
        }
        using var _ = host!;

        var watcher = new GameWatcher(settings.GameProcesses);
        while (!Quit.IsCancellationRequested)
        {
            DualSenseDeviceInfo? info = FindController();
            if (info is null)
            {
                Status("Esperando un DualSense (conéctalo por USB o Bluetooth)…");
                Quit.Token.WaitHandle.WaitOne(2000);
                continue;
            }
            Console.WriteLine();
            RunSession(info, host!, settings, watcher, always);
        }
        Console.WriteLine();
        Console.WriteLine("Listo, CrashSense cerrado.");
        return 0;
    }

    /// <summary>One connected controller, until it disconnects or the user quits.</summary>
    private static void RunSession(DualSenseDeviceInfo info, ViGEmBus host, CrashSenseSettings settings,
        GameWatcher watcher, bool always)
    {
        HidHideService? hidHide = settings.HideDualSense ? HidHideService.TryFind() : null;
        bool hidden = false;
        if (settings.HideDualSense)
        {
            if (hidHide is null || !HidHideService.IsFilterActive())
            {
                Console.WriteLine("Aviso: HidHide no está activo; los juegos también verán el DualSense real.");
            }
            else
            {
                try
                {
                    hidHide.HideDevice(info.InstanceId, Environment.ProcessPath!);
                    hidden = true;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Aviso: no se pudo ocultar el DualSense con HidHide: {ex.Message}");
                }
            }
        }

        using var lost = new ManualResetEventSlim();
        DualSenseDevice? device = null;
        VirtualDualShock4? pad = null;
        try
        {
            device = DualSenseDevice.Open(info);
            Console.WriteLine($"Conectado: {info} · firmware 0x{device.FirmwareUpdateVersion:X4}" +
                (hidden ? " · oculto para los juegos (HidHide)" : ""));
            Console.WriteLine("Botón de micrófono: pausa/activa los gatillos (luz del micrófono encendida = en pausa). Ctrl+C para salir.");

            var remapper = new TriggerRemapper(settings);
            Console.WriteLine($"L2 = {TriggerRemapper.Describe(remapper.Left)} · R2 = {TriggerRemapper.Describe(remapper.Right)}");

            var engine = new GameFeedbackEngine(settings);
            pad = host.CreateDualShock4();
            pad.FeedbackReceived += (_, feedback) => engine.OnGameFeedback(feedback);

            bool effectsEnabled = true;
            bool lastMute = false;
            device.InputReceived += (_, input) =>
            {
                if (input.Mute && !lastMute)
                {
                    effectsEnabled = !effectsEnabled;
                }
                lastMute = input.Mute;
                pad.Update(remapper.Apply(input.Pad));
            };
            device.Disconnected += (_, _) => lost.Set();
            device.Start();

            var clock = Stopwatch.StartNew();
            TimeSpan lastStatus = TimeSpan.Zero;
            var memory = new GameMemoryLink(settings);
            using var hapticsLink = new HapticsLink(settings, CrashSenseSettings.DefaultPath, info.Connection, _hapticAlways);
            while (!Quit.IsCancellationRequested && !lost.IsSet)
            {
                bool gameRunning = watcher.IsRunning(clock.Elapsed);
                bool gameActive = always || !settings.OnlyWhileGameRuns || gameRunning;
                if (gameRunning && settings.ReadGameMemory)
                {
                    memory.Poll(clock.Elapsed, engine);
                }
                DualSenseOutput output = engine.Compute(clock.Elapsed, gameActive, effectsEnabled);
                device.SetOutput(output);
                hapticsLink.Tick(clock.Elapsed, gameRunning ? memory.ProcessId : null, engine);

                if (clock.Elapsed - lastStatus > TimeSpan.FromMilliseconds(250))
                {
                    lastStatus = clock.Elapsed;
                    RumbleRequest r = engine.LastRumble;
                    string game = gameRunning ? "abierto" : always ? "no detectado (--siempre)" : "esperando…";
                    string triggers = !effectsEnabled ? "en pausa"
                        : !gameActive ? "libres"
                        : engine.ImpactLevel > 0 ? $"golpe {engine.ImpactLevel}/8"
                        : $"L2 {output.LeftTrigger} · R2 {output.RightTrigger}";
                    string battery = device.Input is { BatteryPercent: >= 0 } i ? $"{i.BatteryPercent}%" : "?";
                    Status($"Juego: {game} | {memory.Describe()} | {hapticsLink.Describe()} | Vibración {r.HeavyMotor,3}/{r.LightMotor,3} | Gatillos: {triggers} | Batería {battery}");
                }
                Thread.Sleep(10);
            }
            memory.Dispose();

            if (lost.IsSet)
            {
                Console.WriteLine();
                Console.WriteLine("Se desconectó el DualSense.");
            }
        }
        finally
        {
            pad?.Dispose();
            device?.Dispose();
            if (hidden)
            {
                try
                {
                    hidHide!.UnhideDevice(info.InstanceId);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Aviso: no se pudo volver a mostrar el DualSense en HidHide: {ex.Message}");
                }
            }
        }
    }

    private static string Buttons(PadState p)
    {
        var parts = new List<string>();
        if (p.Cross) parts.Add("✕");
        if (p.Circle) parts.Add("○");
        if (p.Square) parts.Add("□");
        if (p.Triangle) parts.Add("△");
        if (p.L1) parts.Add("L1");
        if (p.R1) parts.Add("R1");
        if (p.Share) parts.Add("Create");
        if (p.Options) parts.Add("Options");
        if (p.PS) parts.Add("PS");
        if (p.TouchpadClick) parts.Add("Panel");
        if (p.DPad != DPadDirection.None) parts.Add($"Cruceta:{p.DPad}");
        return string.Join(' ', parts);
    }

    private static void Status(string text)
    {
        int width = Console.IsOutputRedirected ? 200 : Math.Max(Console.WindowWidth - 1, 40);
        Console.Write("\r" + (text.Length > width ? text[..width] : text.PadRight(width)));
    }
}

/// <summary>Checks every couple of seconds whether the game is open.</summary>
internal sealed class GameWatcher(IReadOnlyList<string> processNames)
{
    private TimeSpan? _lastCheck;
    private bool _running;

    public bool IsRunning(TimeSpan now)
    {
        if (_lastCheck is { } last && now - last < TimeSpan.FromSeconds(2))
        {
            return _running;
        }
        _lastCheck = now;
        _running = Process.GetProcesses().Any(p =>
        {
            using (p)
            {
                return processNames.Any(n => p.ProcessName.Contains(n, StringComparison.OrdinalIgnoreCase));
            }
        });
        return _running;
    }
}
