namespace Ample.Language;

/// <summary>Values that are read in hundredths so that their decimals count: a compressor ratio, times in milliseconds, percentages and the frequencies of simple filters.</summary>
public static class Fine
{
    /// <summary>True when the effect's shared number reader gives this parameter in hundredths.</summary>
    /// <param name="blockType">The type of the block.</param>
    /// <param name="name">The name of the parameter.</param>
    public static bool Is(string blockType, string name) => (blockType, name) is ("compressor", "ratio" or "attack" or "release")
        or ("deesser", "ratio") or ("limiter", "lookahead" or "release") or ("gate", "attack" or "hold" or "release") or ("delay", "time")
        or ("chorus" or "flanger", "depth" or "period" or "mix") or ("phaser", "period" or "mix") or ("flanger", "feedback") or ("delay", "feedback" or "mix")
        or ("reverb", "size" or "decay" or "mix") or ("width", "width") or ("bitcrusher", "mix") or ("distortion", "mix" or "tone")
        or ("eq", "low_hz" or "high_hz") or ("deesser", "frequency") or ("duck", "release") or ("scratch", "depth" or "mix") or ("filter", "lfo_depth")
        or ("synth", "attack" or "decay" or "release" or "sustain" or "detune") or ("sampler", "release") or ("bass" or "piano" or "guitar" or "drums", "humanize")
        or ("filter", "cutoff") or ("stretch", "speed") or ("pan", "pan") or ("drums", "swing") or ("guitar", "stagger") or ("pitch", "range");

    /// <summary>The samples of a time given in hundredths of a millisecond (the same whole number as before for a whole millisecond).</summary>
    /// <param name="centiMs">The time in hundredths of a millisecond.</param>
    /// <param name="rate">The sample rate.</param>
    public static int Samples(int centiMs, int rate) => (int)((long)centiMs * rate / 100000);
}
