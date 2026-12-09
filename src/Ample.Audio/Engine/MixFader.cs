namespace Ample.Audio.Engine;

/// <summary>
/// The fader of a bus or mixer as the paths that cannot move it per sample read it (the segment planner, the live sum of the Studio): the rule is
/// <see cref="Fader"/>, the same knob and curve as the volume block.
/// </summary>
public static class MixFader
{
    /// <summary>The Q15 gain of a fader that does not move: 32768 when it is not written or sits at 100 %; null when it moves (auto, lfo, env, a fade, a control).</summary>
    /// <param name="text">The fader text.</param>
    /// <param name="curve">The fader-curve text: linear or nectar.</param>
    /// <returns>The gain, or null.</returns>
    public static int? Fixed(string? text, string? curve)
    {
        string t = (text ?? string.Empty).Trim().Trim('"').Trim();
        if (Automation.Is(t) || Ample.Language.ControlExpression.LooksLike(t)) return null;
        return Fader.Of(t, curve ?? string.Empty, 1, 44100)?.Fixed ?? 32768;
    }
}
