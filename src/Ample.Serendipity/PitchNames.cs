using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// The name of a pitch, in one place. There are two: the name that is shown, which follows the behaviour <c>notes.names</c> (middle C is C4, or C5 as some other
/// programs have it), and the name that is written in a song, which is always C4 for 60. Nothing that goes into a song text may ask for the shown one.
/// The web Studio has the same (web/lib/pitch-names.mjs); spec-tests/nectar/pitch-names.json holds what both must say.
/// </summary>
public static class PitchNames
{
    /// <summary>Middle C (60) is shown as C4, as in the song text.</summary>
    public const string C4 = "c4";

    /// <summary>Middle C (60) is shown as C5.</summary>
    public const string C5 = "c5";

    private static readonly string[] Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    /// <summary>Gets or sets what gives the style that holds now; the Studio gives the behaviour <c>notes.names</c>.</summary>
    public static Func<string> Style { get; set; } = () => C4;

    /// <summary>The octave a pitch is shown in.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="style">The style, or null for the one that holds now.</param>
    /// <returns>The octave.</returns>
    public static int Octave(int pitch, string? style = null) => (int)Math.Floor(pitch / 12.0) - 1 + ((style ?? Style()) == C5 ? 1 : 0);

    /// <summary>The name of a pitch on the screen.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="style">The style, or null for the one that holds now.</param>
    /// <returns>The name.</returns>
    public static string Shown(int pitch, string? style = null) => Names[Class(pitch)] + Octave(pitch, style).ToString(CultureInfo.InvariantCulture);

    /// <summary>The name of a pitch in a song text: C4 is 60, whatever is shown.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <returns>The name.</returns>
    public static string Written(int pitch) => Names[Class(pitch)] + Octave(pitch, C4).ToString(CultureInfo.InvariantCulture);

    /// <summary>The name for a tip: with other names on the screen it says the name in the song text as well.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="style">The style, or null for the one that holds now.</param>
    /// <returns>"C4", or "C5 · C4 in the song text".</returns>
    public static string Tip(int pitch, string? style = null) => (style ?? Style()) == C5 ? $"{Shown(pitch, C5)} · {Written(pitch)} in the song text" : Written(pitch);

    private static int Class(int pitch) => ((pitch % 12) + 12) % 12;
}
