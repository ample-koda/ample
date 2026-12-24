namespace Ample.Language;

/// <summary>Values that are read in hundredths so that their decimals count: a compressor ratio, times in milliseconds, percentages and the frequencies of simple filters.</summary>
public static class Fine
{
    private static readonly System.Text.RegularExpressions.Regex Fraction =
        new(@"(?<![\d.])\d*\.\d*[1-9]", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// True when a value holds a number with a decimal part that is not zero: <c>-3.5</c>, <c>.5</c>, <c>-.25 dB</c>, <c>auto(1:-3.5, 3:0)</c>; not <c>2.0</c> or <c>3</c>.
    /// The one rule for the warning on whole-number parameters (AMP2100) and for the identity of a take whose decimals count now.
    /// </summary>
    /// <param name="value">The value as written.</param>
    /// <returns>True when it has a decimal part.</returns>
    public static bool HasFraction(string value) => Fraction.IsMatch(value ?? string.Empty);

    /// <summary>True when the effect's shared number reader gives this parameter in hundredths.</summary>
    /// <param name="blockType">The type of the block.</param>
    /// <param name="name">The name of the parameter.</param>
    public static bool Is(string blockType, string name) => (blockType, name) is ("compressor", "ratio" or "attack" or "release")
        or ("deesser", "ratio") or ("limiter", "lookahead" or "release") or ("gate", "attack" or "hold" or "release") or ("delay", "time")
        or ("chorus" or "flanger", "depth" or "period" or "mix") or ("phaser", "period" or "mix") or ("flanger", "feedback") or ("delay", "feedback" or "mix")
        or ("reverb", "size" or "decay" or "mix") or ("width", "width") or ("bitcrusher", "mix") or ("distortion", "mix" or "tone")
        or ("eq", "low_hz" or "high_hz") or ("deesser", "frequency") or ("duck", "release") or ("scratch", "depth" or "mix") or ("filter", "lfo_depth")
        or ("synth", "attack" or "decay" or "release" or "sustain" or "detune") or ("sampler", "release") or ("bass" or "piano" or "guitar" or "drums", "humanize")
        or ("filter", "cutoff") or ("stretch", "speed") or ("pan", "pan") or ("drums" or "sequencer", "swing") or ("guitar", "stagger") or ("pitch", "range");

    /// <summary>The samples of a time given in hundredths of a millisecond (the same whole number as before for a whole millisecond).</summary>
    /// <param name="centiMs">The time in hundredths of a millisecond.</param>
    /// <param name="rate">The sample rate.</param>
    public static int Samples(int centiMs, int rate) => (int)((long)centiMs * rate / 100000);
}
