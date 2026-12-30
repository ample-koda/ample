namespace Ample.Language;

/// <summary>
/// The values that follow a fade (<c>fadein(...)</c>, <c>fadeout(...)</c>). Everywhere else a fade is a word that is read and then does nothing, so the check says it (AMP2265).
/// Not the same as the values that follow <c>auto(...)</c>: the mix of a ring modulator follows that one and no fade. <c>FadesThatAreHeardTests</c> builds every value and
/// compares it with this list.
/// </summary>
public static class FadeTargets
{
    private static readonly HashSet<string> Followed = new(StringComparer.Ordinal)
    {
        "volume.gain", "bus.gain", "bitcrusher.mix", "chorus.mix", "delay.mix", "distortion.mix", "flanger.mix", "phaser.mix", "reverb.mix",
    };

    /// <summary>Where a fade works, for a person.</summary>
    public const string Places = "A fade works on the gain of a volume or bus, and on the mix of a bitcrusher, chorus, delay, distortion, flanger, phaser or reverb.";

    /// <summary>Whether the build follows a fade on this value. No option inside a section does.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="parameter">The parameter.</param>
    /// <returns>True when it does.</returns>
    public static bool Follows(string type, string parameter) => Followed.Contains(type + "." + parameter);

    /// <summary>Whether a value is a fade.</summary>
    /// <param name="value">The value as written.</param>
    /// <returns>True when it is.</returns>
    public static bool IsFade(string value)
    {
        string text = Comments.WithoutTrailing(value).Trim().Trim('"').Trim();
        return NoteCatalog.FadeFunctions.Any(f => text.StartsWith(f + "(", StringComparison.Ordinal));
    }
}
