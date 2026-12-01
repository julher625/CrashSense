using System.Globalization;

namespace CrashSense.Core.Feedback;

/// <summary>What pressing L2 or R2 does in the game.</summary>
public enum TriggerAction
{
    /// <summary>Leave the trigger as it is (in Crash 3: R2 = Crash Dash, L2 + Circle = Fruit Bazooka).</summary>
    Original,

    /// <summary>Crouch / slide / body slam: the same as Circle (or R1).</summary>
    Agacharse,

    /// <summary>Spin attack: the same as Square.</summary>
    Girar,

    /// <summary>Jump: the same as Cross.</summary>
    Saltar,
}

/// <summary>
/// Gives L2 and R2 a real use in all three games by pressing a face button when the trigger passes a threshold.
/// The trigger itself is then hidden from the game, so Crash 3's own trigger moves don't fire at the same time.
/// </summary>
public sealed class TriggerRemapper
{
    private readonly TriggerAction _left;
    private readonly TriggerAction _right;
    private readonly byte _pressAt;
    private readonly byte _releaseAt;
    private bool _leftDown;
    private bool _rightDown;

    public TriggerRemapper(CrashSenseSettings settings)
    {
        _left = ParseAction(settings.LeftTriggerAction);
        _right = ParseAction(settings.RightTriggerAction);
        int percent = Math.Clamp(settings.TriggerPressPercent, 5, 95);
        _pressAt = (byte)Math.Round(percent * 255 / 100.0);
        // A little hysteresis so a trigger held right at the threshold doesn't flicker.
        _releaseAt = (byte)Math.Max(_pressAt - 20, 1);
    }

    public TriggerAction Left => _left;
    public TriggerAction Right => _right;

    public PadState Apply(PadState s)
    {
        if (_left == TriggerAction.Original && _right == TriggerAction.Original)
        {
            return s;
        }

        _leftDown = Pressed(s.L2, _leftDown);
        _rightDown = Pressed(s.R2, _rightDown);

        bool circle = s.Circle, square = s.Square, cross = s.Cross;
        Press(_left, _leftDown, ref circle, ref square, ref cross);
        Press(_right, _rightDown, ref circle, ref square, ref cross);

        return s with
        {
            Circle = circle,
            Square = square,
            Cross = cross,
            L2 = _left == TriggerAction.Original ? s.L2 : (byte)0,
            L2Button = _left == TriggerAction.Original && s.L2Button,
            R2 = _right == TriggerAction.Original ? s.R2 : (byte)0,
            R2Button = _right == TriggerAction.Original && s.R2Button,
        };
    }

    private bool Pressed(byte value, bool wasDown) => wasDown ? value >= _releaseAt : value >= _pressAt;

    private static void Press(TriggerAction action, bool down, ref bool circle, ref bool square, ref bool cross)
    {
        if (!down)
        {
            return;
        }
        switch (action)
        {
            case TriggerAction.Agacharse:
                circle = true;
                break;
            case TriggerAction.Girar:
                square = true;
                break;
            case TriggerAction.Saltar:
                cross = true;
                break;
        }
    }

    public static TriggerAction ParseAction(string? text) => SpanishText.Fold(text) switch
    {
        "agacharse" or "deslizarse" or "circulo" => TriggerAction.Agacharse,
        "girar" or "giro" or "cuadrado" => TriggerAction.Girar,
        "saltar" or "salto" or "equis" => TriggerAction.Saltar,
        _ => TriggerAction.Original,
    };

    public static string Describe(TriggerAction action) => action switch
    {
        TriggerAction.Agacharse => "agacharse/deslizarse (○)",
        TriggerAction.Girar => "girar (□)",
        TriggerAction.Saltar => "saltar (✕)",
        _ => "original del juego",
    };
}

/// <summary>Lower-case, trimmed and without accents, so "Vibración" and "vibracion" match.</summary>
public static class SpanishText
{
    public static string Fold(string? text)
    {
        string t = (text ?? "").Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(t.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }
}
