namespace Ample.Audio.Stk;

/// <summary>An STK instrument that can play the exact tuning (<c>tuning exact</c>, Ample.Language.PhysicalTuning) instead of the lengths of STK 5.0.1.</summary>
internal interface IStkTuned
{
    /// <summary>Gets or sets a value indicating whether the instrument takes the delays of its loop off the length of its string or bore.</summary>
    bool Exact { get; set; }
}

/// <summary>
/// The measured corrections of the exact tuning, the same numbers as web/lib/stk/stk-group1.mjs. Measured at 44.1 kHz by the spectral peak of the
/// steady part of a note (tests/Ample.Engine.Tests/PitchedTuningTests.cs keeps them): the jet of the flute pulls the note 29 cents and 0.3 sample up
/// (the bore is lengthened, the jet keeps its length), and the open tonehole of blowhole (its default) takes 7.56 samples off the period. A number of samples scales with the rate.
/// </summary>
internal static class StkTuning
{
    /// <summary>2^(-29/1200) as a literal, so C# and JS read the same double.</summary>
    public const double FluteRatio = 0.9833884619739165;

    /// <summary>The part of a sample the flute's period is lengthened by, at 44.1 kHz.</summary>
    public const double FluteSamples = 0.3;

    /// <summary>The samples the open tonehole of blowhole takes off the period, at 44.1 kHz.</summary>
    public const double BlowHoleOpen = 7.56;
}
