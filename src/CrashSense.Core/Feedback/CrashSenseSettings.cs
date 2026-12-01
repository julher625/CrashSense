using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CrashSense.Core.DualSense;

namespace CrashSense.Core.Feedback;

/// <summary>How a trigger feels while nothing is happening in the game.</summary>
public sealed class TriggerRestSettings
{
    /// <summary>"Libre", "Resistencia", "Arma" or "Vibracion".</summary>
    [JsonPropertyName("modo")]
    public string Mode { get; set; } = "Resistencia";

    /// <summary>Zone where the effect starts: 0 = released, 9 = fully pressed.</summary>
    [JsonPropertyName("desde")]
    public int Start { get; set; } = 3;

    /// <summary>Zone where the "Arma" click happens (2-8).</summary>
    [JsonPropertyName("hasta")]
    public int End { get; set; } = 6;

    /// <summary>1 (light) to 8 (hard).</summary>
    [JsonPropertyName("fuerza")]
    public int Strength { get; set; } = 2;

    /// <summary>Only for "Vibracion".</summary>
    [JsonPropertyName("frecuenciaHz")]
    public int FrequencyHz { get; set; } = 40;

    public TriggerEffect ToEffect() => SpanishText.Fold(Mode) switch
    {
        "resistencia" => TriggerEffect.Feedback(Start, Strength),
        "arma" => TriggerEffect.Weapon(Start, End, Strength),
        "vibracion" => TriggerEffect.Vibration(Start, Strength, FrequencyHz),
        _ => TriggerEffect.Off,
    };
}

/// <summary>Pointer paths to the game's counters (see <see cref="CrashSense.Core.Memory.PointerPath"/>).</summary>
public sealed class PointerSettings
{
    [JsonPropertyName("frutas")]
    public string Wumpa { get; set; } = "exe+1A69A98,18,70,B48";

    [JsonPropertyName("vidas")]
    public string Lives { get; set; } = "exe+1AA27C8,10";

    [JsonPropertyName("cajas")]
    public string Crates { get; set; } = "exe+1A877A0,70,60,D38";

    /// <summary>Aku Aku masks held (0-3). Moved 0x28 bytes in the Nov 2026 update compared with the CE table.</summary>
    [JsonPropertyName("mascaras")]
    public string Masks { get; set; } = "exe+1A69A98,30,1B8";

    /// <summary>1 while Aku Aku makes Crash invincible (three masks), 0 otherwise.</summary>
    [JsonPropertyName("invencible")]
    public string Invincible { get; set; } = "exe+1A69A98,78,A0,38";

    public CrashSense.Core.Memory.GamePointers ToPointers() => new(
        Parse(Wumpa), Parse(Lives), Parse(Crates), Parse(Masks), Parse(Invincible));

    private static CrashSense.Core.Memory.PointerPath? Parse(string text) =>
        CrashSense.Core.Memory.PointerPath.TryParse(text, out var path) ? path : null;
}

/// <summary>CrashSense settings, stored as JSON with Spanish keys so they can be edited by hand.</summary>
public sealed class CrashSenseSettings
{
    /// <summary>Process names (without .exe) that count as "the game is running". Partial matches are fine.</summary>
    [JsonPropertyName("procesosDelJuego")]
    public List<string> GameProcesses { get; set; } = ["CrashBandicootNSaneTrilogy"];

    /// <summary>When true, trigger effects only run while one of <see cref="GameProcesses"/> is open.</summary>
    [JsonPropertyName("soloConElJuegoAbierto")]
    public bool OnlyWhileGameRuns { get; set; } = true;

    /// <summary>Hide the real DualSense with HidHide so games only see the virtual DualShock 4.</summary>
    [JsonPropertyName("ocultarDualSense")]
    public bool HideDualSense { get; set; } = true;

    /// <summary>0..100 % of the rumble the game asks for.</summary>
    [JsonPropertyName("intensidadVibracion")]
    public int RumbleIntensity { get; set; } = 100;

    /// <summary>Triggers vibrate when the game rumbles (hits, crates, Aku Aku...).</summary>
    [JsonPropertyName("gatillosConGolpes")]
    public bool ImpactEffects { get; set; } = true;

    /// <summary>Minimum rumble (0..100 %) that makes the triggers react.</summary>
    [JsonPropertyName("umbralGolpe")]
    public int ImpactThreshold { get; set; } = 15;

    /// <summary>How long the trigger buzz takes to fade after the game stops rumbling.</summary>
    [JsonPropertyName("duracionGolpeMs")]
    public int ImpactDecayMs { get; set; } = 300;

    /// <summary>Trigger buzz frequency when the big (heavy) motor dominates.</summary>
    [JsonPropertyName("frecuenciaGolpeFuerteHz")]
    public int HeavyImpactHz { get; set; } = 30;

    /// <summary>Trigger buzz frequency when the small (light) motor dominates.</summary>
    [JsonPropertyName("frecuenciaGolpeSuaveHz")]
    public int LightImpactHz { get; set; } = 90;

    /// <summary>What L2 does: "Girar" (□), "Agacharse" (○), "Saltar" (✕) or "Original" (Crash 3's bazooka).</summary>
    [JsonPropertyName("accionL2")]
    public string LeftTriggerAction { get; set; } = "Girar";

    /// <summary>What R2 does: "Agacharse" (○), "Girar" (□), "Saltar" (✕) or "Original" (Crash 3's Crash Dash).</summary>
    [JsonPropertyName("accionR2")]
    public string RightTriggerAction { get; set; } = "Agacharse";

    /// <summary>How far (0..100 %) a trigger has to go for its action to count. 55 % lines up with the L2 click.</summary>
    [JsonPropertyName("umbralGatilloPorcentaje")]
    public int TriggerPressPercent { get; set; } = 55;

    /// <summary>L2 at rest: a gun-style click right where the spin fires.</summary>
    [JsonPropertyName("gatilloL2")]
    public TriggerRestSettings LeftTrigger { get; set; } = new() { Mode = "Arma", Start = 3, End = 5, Strength = 6 };

    /// <summary>R2 at rest: firm resistance, so crouching and sliding feel like pushing down.</summary>
    [JsonPropertyName("gatilloR2")]
    public TriggerRestSettings RightTrigger { get; set; } = new() { Mode = "Resistencia", Start = 2, Strength = 4 };

    /// <summary>Read fruit, crates, lives and Aku Aku masks from the game's memory (read-only).</summary>
    [JsonPropertyName("leerMemoriaDelJuego")]
    public bool ReadGameMemory { get; set; } = true;

    /// <summary>Rumble, trigger and light effects for each fruit, crate, life and mask.</summary>
    [JsonPropertyName("efectosDelJuego")]
    public bool GameEventEffects { get; set; } = true;

    /// <summary>
    /// Pointer paths to the counters ("exe+module offset,offset,…,final offset", hex). From the community
    /// Cheat Engine table by tentaclelad (FearLessRevolution t=32930); fruit, lives and crates still valid after the
    /// Nov 2026 update, masks re-found with 'memoria vigilar'.
    /// </summary>
    [JsonPropertyName("punteros")]
    public PointerSettings Pointers { get; set; } = new();

    /// <summary>
    /// While Aku Aku makes Crash invincible, the game's own audio (the invincibility music and every sound)
    /// drives the DualSense's haptic motors directly. USB only; over Bluetooth the normal effects stay.
    /// </summary>
    [JsonPropertyName("hapticaInvencible")]
    public bool HapticInvincible { get; set; } = true;

    /// <summary>How much the game audio is amplified for the haptic motors (1 = as loud as the game).</summary>
    [JsonPropertyName("hapticaGanancia")]
    public double HapticGain { get; set; } = 3.0;

    /// <summary>Only frequencies below this reach the motors; lower = more thump, higher = more buzz.</summary>
    [JsonPropertyName("hapticaFiltroHz")]
    public double HapticLowPassHz { get; set; } = 800;

    public CrashSense.Core.Audio.HapticSettings ToHapticSettings() => new(HapticGain, HapticLowPassHz);

    /// <summary>Lightbar colour as #RRGGBB (Crash orange by default).</summary>
    [JsonPropertyName("colorBarra")]
    public string LightbarColor { get; set; } = "#FF5A00";

    /// <summary>Use the colour the game sends, when it sends one.</summary>
    [JsonPropertyName("usarColorDelJuego")]
    public bool UseGameLightbar { get; set; } = true;

    /// <summary>The lightbar flashes towards white with each hit.</summary>
    [JsonPropertyName("destelloConGolpes")]
    public bool FlashOnImpact { get; set; } = true;

    public (byte R, byte G, byte B) ParseLightbarColor()
    {
        string hex = (LightbarColor ?? "").Trim().TrimStart('#');
        if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            return ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }
        return (0xFF, 0x5A, 0x00);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrashSense", "settings.json");

    /// <summary>
    /// Loads the settings, creating the file with the defaults the first time. When a newer version adds keys,
    /// they are written into the existing file (keeping the user's values) so every option is visible.
    /// </summary>
    public static CrashSenseSettings LoadOrCreate(string path, out string? warning)
    {
        warning = null;
        if (File.Exists(path))
        {
            try
            {
                string json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<CrashSenseSettings>(json, JsonOptions) ?? new();
                if (MissesKeys(json, loaded))
                {
                    TryWrite(path, loaded, ref warning);
                }
                return loaded;
            }
            catch (JsonException ex)
            {
                warning = $"No se pudo leer {path} ({ex.Message}). Se usan los valores por defecto.";
                return new();
            }
        }
        var settings = new CrashSenseSettings();
        TryWrite(path, settings, ref warning);
        return settings;
    }

    private static bool MissesKeys(string json, CrashSenseSettings loaded)
    {
        using var existing = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        using var full = JsonDocument.Parse(JsonSerializer.Serialize(loaded, JsonOptions));
        var present = existing.RootElement.EnumerateObject().Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return full.RootElement.EnumerateObject().Any(p => !present.Contains(p.Name));
    }

    private static void TryWrite(string path, CrashSenseSettings settings, ref string? warning)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch (IOException ex)
        {
            warning = $"No se pudo guardar {path}: {ex.Message}";
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
