using System.Collections.Immutable;
using Ample.Tracker.Foundations;

namespace Ample.Tracker;

/// <summary>What a sample holds.</summary>
public enum SampleEncoding : byte
{
    /// <summary>8 bits: the values are -128 to 127.</summary>
    Pcm8,
    /// <summary>16 bits.</summary>
    Pcm16,
    /// <summary>Twelve bytes for the FM chip and no sound.</summary>
    Opl,
}

/// <summary>How a file packed a sample.</summary>
public enum SampleStorage : byte
{
    /// <summary>As it is.</summary>
    Raw,
    /// <summary>Differences.</summary>
    Delta,
    /// <summary>Impulse Tracker 2.14 packing.</summary>
    It214,
    /// <summary>Impulse Tracker 2.15 packing.</summary>
    It215,
    /// <summary>ModPlug's 4-bit packing.</summary>
    Adpcm4,
    /// <summary>Ogg Vorbis.</summary>
    Vorbis,
}

/// <summary>How the file stored a sample; only an export looks at it.</summary>
#pragma warning disable CA1720 // the word of the text form and of the formats
public sealed record SampleSource(SampleStorage Storage, bool Unsigned = false, bool BigEndian = false);
#pragma warning restore CA1720

/// <summary>How a loop turns.</summary>
public enum LoopKind : byte
{
    /// <summary>From the end to the start.</summary>
    Forward,
    /// <summary>Forth and back.</summary>
    PingPong,
}

/// <summary>A loop in frames; End is the first frame that is not in it. OneShotFirst: the whole sample plays once first
/// (ProTracker).</summary>
public readonly record struct TrackerLoop(int Start, int End, LoopKind Kind = LoopKind.Forward, bool OneShotFirst = false);

/// <summary>The waves of the vibrato that a sample has by itself.</summary>
public enum VibratoWave : byte
{
    /// <summary>Sine.</summary>
    Sine,
    /// <summary>Falling saw.</summary>
    RampDown,
    /// <summary>Square.</summary>
    Square,
    /// <summary>Random.</summary>
    Random,
    /// <summary>Rising saw (FT2).</summary>
    RampUp,
}

/// <summary>The vibrato that a sample has by itself: speed, depth, and how fast it comes in.</summary>
public sealed record AutoVibrato(byte Speed = 0, byte Depth = 0, byte Sweep = 0, VibratoWave Wave = VibratoWave.Sine);

/// <summary>One sample.</summary>
public sealed record TrackerSample
{
    /// <summary>A number without a sample.</summary>
    public static TrackerSample Empty { get; } = new();

    /// <summary>The name.</summary>
    public string Name { get; init; } = "";
    /// <summary>The file name in the module.</summary>
    public string FileName { get; init; } = "";
    /// <summary>What it holds.</summary>
    public SampleEncoding Encoding { get; init; }
    /// <summary>1 or 2.</summary>
    public int Channels { get; init; } = 1;
    /// <summary>The length.</summary>
    public int Frames { get; init; }
    /// <summary>The frames, interleaved; an 8-bit value stays -128 to 127.</summary>
    public ReadOnlyMemory<short> Data { get; init; }
    /// <summary>The rate at which C-5 plays it, in Hz.</summary>
    public int C5Rate { get; init; } = 8363;
    /// <summary>XM: semitones up.</summary>
    public sbyte RelativeNote { get; init; }
    /// <summary>MOD: -8 to 7; XM: -128 to 127 (1/128 semitone).</summary>
    public sbyte Finetune { get; init; }
    /// <summary>The volume a note starts with, 0 to 64.</summary>
    public int Volume { get; init; } = 64;
    /// <summary>A volume on top of that, 0 to 64.</summary>
    public int GlobalVolume { get; init; } = 64;
    /// <summary>The pan a note starts with, 0 to 256, or null.</summary>
    public int? Pan { get; init; }
    /// <summary>The loop.</summary>
    public TrackerLoop? Loop { get; init; }
    /// <summary>The loop while the key is held.</summary>
    public TrackerLoop? Sustain { get; init; }
    /// <summary>Its own vibrato.</summary>
    public AutoVibrato Vibrato { get; init; } = new();
    /// <summary>Up to nine places in frames; empty is every 2048 frames.</summary>
    public ImmutableArray<int> Cues { get; init; } = [];
    /// <summary>The FM sound, for <see cref="SampleEncoding.Opl"/>.</summary>
    public OplPatch? Opl { get; init; }
    /// <summary>The path of a sample outside the module, as the file has it; never opened by the core.</summary>
    public string? ExternalPath { get; init; }
    /// <summary>The sound is not here: outside the module, or packed in a way that could not be read.</summary>
    public bool Missing { get; init; }
    /// <summary>How the file stored it.</summary>
    public SampleSource Source { get; init; } = new(SampleStorage.Raw);
    /// <summary>The path in the tracker text; empty for a module that never was one.</summary>
    public string TextPath { get; init; } = "";
    /// <summary>The hash of the frames, lower-case hex; empty without sound.</summary>
    public string Sha256 { get; init; } = "";

    /// <summary>Whether the sample has neither sound nor an FM patch.</summary>
    public bool IsSilent => Frames == 0 && Opl is null;
}
