using System.Collections.Immutable;

namespace Ample.Tracker;

/// <summary>What a period is and how it moves.</summary>
public enum PitchLaw : byte
{
    /// <summary>ProTracker: the period table.</summary>
    AmigaPeriods,
    /// <summary>FT2 with Amiga periods.</summary>
    Ft2Amiga,
    /// <summary>FT2 with 64 steps per semitone.</summary>
    Ft2Linear,
    /// <summary>ST3: four times the Amiga period.</summary>
    St3Periods,
    /// <summary>IT and OpenMPT: the pitch in Hz, moved by ratios.</summary>
    ItLinear,
    /// <summary>IT with Amiga periods.</summary>
    ItPeriods,
    /// <summary>Older OpenMPT: the pitch in Hz, moved by Hz.</summary>
    HertzPeriods,
}

/// <summary>How speed and tempo make a tick.</summary>
public enum TempoMode : byte
{
    /// <summary>2.5 seconds divided by the tempo.</summary>
    Classic,
    /// <summary>One second divided by the tempo.</summary>
    Alternative,
    /// <summary>The tempo is beats per minute, with the rows per beat.</summary>
    Modern,
}

/// <summary>How loud and how wide voices add up.</summary>
public enum MixLaw : byte
{
    /// <summary>ModPlug: the level falls with the number of channels.</summary>
    Original,
    /// <summary>OpenMPT 1.17 RC1.</summary>
    Rc1,
    /// <summary>OpenMPT 1.17 RC2.</summary>
    Rc2,
    /// <summary>OpenMPT 1.17 RC3.</summary>
    Rc3,
    /// <summary>IT and ST3: a fixed level, linear pan.</summary>
    Compatible,
    /// <summary>The same with the square root pan of FT2.</summary>
    CompatibleFt2,
}

/// <summary>How the samples of an instrument are read; the numbers are those of OpenMPT's files.</summary>
public enum ResamplingChoice : byte
{
    /// <summary>As the song.</summary>
    Default,
    /// <summary>Without interpolation.</summary>
    Nearest,
    /// <summary>Linear.</summary>
    Linear,
    /// <summary>Cubic.</summary>
    Cubic,
    /// <summary>Sinc without a filter.</summary>
    Sinc8,
    /// <summary>Sinc with a filter for downward steps.</summary>
    Sinc8LowPass,
    /// <summary>The Paula chip.</summary>
    Amiga,
}

/// <summary>How volumes glide.</summary>
public enum RampLaw : byte
{
    /// <summary>363 us up, 952 us down.</summary>
    Standard,
    /// <summary>5 ms.</summary>
    Ft2,
    /// <summary>Only a cut glides (Paula).</summary>
    None,
}

/// <summary>The behaviours of old programs that are switched on: one byte, 0 or 1, per number of <see cref="Quirk"/>.</summary>
public sealed record TrackerQuirks(ImmutableArray<byte> Bits)
{
    /// <summary>None at all.</summary>
    public static TrackerQuirks None { get; } = new([.. new byte[Quirk.Count]]);

    /// <summary>Whether a behaviour is on.</summary>
    /// <param name="quirk">Its number.</param>
    /// <returns>True when on.</returns>
    public bool Has(int quirk) => quirk < Bits.Length && Bits[quirk] != 0;

    /// <summary>The same set with one behaviour on or off.</summary>
    /// <param name="quirk">Its number.</param>
    /// <param name="on">On or off.</param>
    /// <returns>The new set.</returns>
    public TrackerQuirks With(int quirk, bool on) => new(Bits.SetItem(quirk, on ? (byte)1 : (byte)0));

    /// <summary>Whether two sets are the same.</summary>
    /// <param name="other">The other one.</param>
    /// <returns>True when every behaviour is equal.</returns>
    public bool Equals(TrackerQuirks? other) => other is not null && Bits.AsSpan().SequenceEqual(other.Bits.AsSpan());

    /// <summary>A hash of the set.</summary>
    /// <returns>The hash.</returns>
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.AddBytes(Bits.AsSpan());
        return hash.ToHashCode();
    }
}

/// <summary>How a module plays: the behaviours of its program and the values of the whole song.</summary>
public sealed record TrackerProfile
{
    /// <summary>The profile's name.</summary>
    public string Name { get; init; } = "openmpt";
    /// <summary>The format whose rules and letters hold.</summary>
    public TrackerFormat Format { get; init; } = TrackerFormat.Mptm;
    /// <summary>The behaviours that are on.</summary>
    public TrackerQuirks Quirks { get; init; } = TrackerQuirks.None;
    /// <summary>What pitch is.</summary>
    public PitchLaw Pitch { get; init; } = PitchLaw.ItLinear;
    /// <summary>How ticks are made.</summary>
    public TempoMode Tempo { get; init; }
    /// <summary>Rows of a beat.</summary>
    public int RowsPerBeat { get; init; } = 4;
    /// <summary>Rows of a measure.</summary>
    public int RowsPerMeasure { get; init; } = 16;
    /// <summary>The weight of each row of a beat (2^24 is one); empty is even.</summary>
    public ImmutableArray<uint> Swing { get; init; } = [];
    /// <summary>How voices add up.</summary>
    public MixLaw Mix { get; init; } = MixLaw.Compatible;
    /// <summary>0 to 256.</summary>
    public int GlobalVolume { get; init; } = 256;
    /// <summary>The gain of samples.</summary>
    public int SamplePreAmp { get; init; } = 48;
    /// <summary>The gain of plugins.</summary>
    public int SynthPreAmp { get; init; } = 48;
    /// <summary>The width that the file gives, 0 to 128.</summary>
    public int PanSeparation { get; init; } = 128;
    /// <summary>The bend range that an IT header gives.</summary>
    public int PitchWheelDepth { get; init; }
    /// <summary>False plays in the middle.</summary>
    public bool Stereo { get; init; } = true;
    /// <summary>Pitch stays in the three octaves of an Amiga.</summary>
    public bool AmigaLimits { get; init; }
    /// <summary>Volume slides move on the first tick too (ST 3.00).</summary>
    public bool FastVolumeSlides { get; init; }
    /// <summary>IT's old effects.</summary>
    public bool OldEffects { get; init; }
    /// <summary>IT's compatible Gxx.</summary>
    public bool CompatibleGxx { get; init; }
    /// <summary>The filter goes up to 20 kHz.</summary>
    public bool ExtendedFilterRange { get; init; }
    /// <summary>Tempo effects are speeds.</summary>
    public bool VBlank { get; init; }
    /// <summary>Cells name instruments, not samples.</summary>
    public bool InstrumentMode { get; init; }
    /// <summary>The header flag that ST3 and IT use to skip silent voices; kept.</summary>
    public bool PlayZeroVolume { get; init; }
    /// <summary>How samples are read when the song says.</summary>
    public ResamplingChoice Resampling { get; init; }
    /// <summary>How volumes glide.</summary>
    public RampLaw Ramp { get; init; }
}
