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

    public TriggerEffect ToEffect() => Normalize(Mode) switch
    {
        "resistencia" => TriggerEffect.Feedback(Start, Strength),
        "arma" => TriggerEffect.Weapon(Start, End, Strength),
        "vibracion" => TriggerEffect.Vibration(Start, Strength, FrequencyHz),
        _ => TriggerEffect.Off,
    };

    private static string Normalize(string? mode)
    {
        string text = (mode ?? "").Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(text.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }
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

    [JsonPropertyName("gatilloL2")]
    public TriggerRestSettings LeftTrigger { get; set; } = new();

    [JsonPropertyName("gatilloR2")]
    public TriggerRestSettings RightTrigger { get; set; } = new();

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

    /// <summary>Loads the settings, creating the file with the defaults the first time.</summary>
    public static CrashSenseSettings LoadOrCreate(string path, out string? warning)
    {
        warning = null;
        if (File.Exists(path))
        {
            try
            {
                return JsonSerializer.Deserialize<CrashSenseSettings>(File.ReadAllText(path), JsonOptions) ?? new();
            }
            catch (JsonException ex)
            {
                warning = $"No se pudo leer {path} ({ex.Message}). Se usan los valores por defecto.";
                return new();
            }
        }
        var settings = new CrashSenseSettings();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch (IOException ex)
        {
            warning = $"No se pudo crear {path}: {ex.Message}";
        }
        return settings;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
