using System.Globalization;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// The pure part of the fade editor (plan/native-studio-gaps.md I6, web/lib/fade-model.mjs): where a fade makes sense, reading a fade text with the engine's own
/// <see cref="Fades.Parse"/>, writing it back, and the curve for a picture (floating point is enough to draw; the engine renders with integers).
/// </summary>
public static class FadeModel
{
    /// <summary>The shapes, in the order of the web.</summary>
    public static IReadOnlyList<(string Id, string Label)> Shapes { get; } = [("lin", "straight (lin)"), ("equal", "equal power (equal)"), ("exp", "slow start (exp)")];

    /// <summary>The parameters a fade belongs on: the gain of a volume block and the mix of the effects that have one.</summary>
    public static IReadOnlyDictionary<string, string> Fadeable { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["volume"] = "gain",
        ["delay"] = "mix",
        ["reverb"] = "mix",
        ["chorus"] = "mix",
        ["flanger"] = "mix",
        ["phaser"] = "mix",
        ["bitcrusher"] = "mix",
    };

    /// <summary>The parameter of a block type that takes a fade, or null.</summary>
    /// <param name="type">The block type.</param>
    /// <returns>The parameter.</returns>
    public static string? FadeableParameter(string? type) => type is not null && Fadeable.TryGetValue(type, out string? p) ? p : null;

    /// <summary>A fade text read by the engine, or null when it is not a well formed fade.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The fade, or null.</returns>
    public static FadeSpec? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !Fades.Is(text)) return null;
        try
        {
            return Fades.Parse(text);
        }
        catch (AmpleException)
        {
            return null;
        }
    }

    /// <summary>A fade as text, numbers as short as they can be, with their unit (12s, 5 bars, 1 bar).</summary>
    /// <param name="spec">The fade.</param>
    /// <returns>The text.</returns>
    public static string Format(FadeSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return Fades.Expression(spec.In, Position(spec.Start), Position(spec.Length), ShapeId(spec.Shape));
    }

    /// <summary>The text of a fade from the fields of the editor (direction, start, length and their units, shape), or null when it is not a fade yet.</summary>
    /// <param name="fadeIn">Fade in or out.</param>
    /// <param name="start">The start as typed.</param>
    /// <param name="startSeconds">Whether the start is in seconds.</param>
    /// <param name="length">The length as typed.</param>
    /// <param name="lengthSeconds">Whether the length is in seconds.</param>
    /// <param name="shape">The shape id.</param>
    /// <returns>The text in its written form, or null.</returns>
    public static string? FromFields(bool fadeIn, string start, bool startSeconds, string length, bool lengthSeconds, string shape)
    {
        string Pos(string value, bool seconds) => Unit((value ?? string.Empty).Trim().Replace(',', '.'), seconds);
        FadeSpec? spec = Parse(Fades.Expression(fadeIn, Pos(start, startSeconds), Pos(length, lengthSeconds), shape));
        return spec is null ? null : Format(spec);
    }

    /// <summary>The value of a position as the field shows it (5, 5.5, 12).</summary>
    /// <param name="p">The position.</param>
    /// <returns>The text without its unit.</returns>
    public static string Value(FadePosition p) => (p.Micro / 1e6).ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>The id of a shape (lin, equal, exp).</summary>
    /// <param name="shape">The shape.</param>
    /// <returns>The id.</returns>
    public static string ShapeId(FadeShape shape) => shape switch { FadeShape.Equal => "equal", FadeShape.Exp => "exp", _ => "lin" };

    /// <summary>The amount (0 to 1) of a shape at a place in the fade (0 to 1).</summary>
    /// <param name="shape">The shape.</param>
    /// <param name="p">The place.</param>
    /// <returns>The amount.</returns>
    public static double ShapeAmount(FadeShape shape, double p)
    {
        double x = Math.Clamp(p, 0, 1);
        return shape switch { FadeShape.Equal => Math.Sqrt(x), FadeShape.Exp => x * x, _ => x };
    }

    /// <summary>The amount (0 to 1) of a fade at a time from the beginning of the song (bars count from bar 1).</summary>
    /// <param name="spec">The fade.</param>
    /// <param name="seconds">The time.</param>
    /// <param name="secondsPerBar">The seconds of a bar.</param>
    /// <returns>The amount.</returns>
    public static double AmountAt(FadeSpec spec, double seconds, double secondsPerBar)
    {
        ArgumentNullException.ThrowIfNull(spec);
        double start = spec.Start.Seconds ? spec.Start.Micro / 1e6 : ((spec.Start.Micro / 1e6) - 1) * secondsPerBar;
        double span = Math.Max(1e-6, spec.Length.Seconds ? spec.Length.Micro / 1e6 : spec.Length.Micro / 1e6 * secondsPerBar);
        double p = seconds <= start ? 0 : seconds >= start + span ? 1 : (seconds - start) / span;
        return spec.In ? ShapeAmount(spec.Shape, p) : ShapeAmount(spec.Shape, 1 - p);
    }

    private static string Position(FadePosition p) => Unit(Value(p), p.Seconds);

    // a bare number of a fade is bars, and a bare number where two units are possible is the warning AMP2116: the editor writes the unit
    private static string Unit(string value, bool seconds) => value + (seconds ? "s" : value == "1" ? " bar" : " bars");
}
