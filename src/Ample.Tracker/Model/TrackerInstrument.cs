using System.Collections.Immutable;

namespace Ample.Tracker;

/// <summary>What a key plays: a note (0 is the key itself) and a sample from 1 (0 is none).</summary>
public readonly record struct NoteMapEntry(byte Note, ushort Sample);

/// <summary>What happens to a note when the next one comes.</summary>
public enum NewNoteAction : byte
{
    /// <summary>It stops.</summary>
    Cut,
    /// <summary>It sounds on.</summary>
    Continue,
    /// <summary>Its key is released.</summary>
    Off,
    /// <summary>It fades out.</summary>
    Fade,
}

/// <summary>Which older notes count as the same.</summary>
public enum DuplicateCheck : byte
{
    /// <summary>None.</summary>
    None,
    /// <summary>The same note.</summary>
    Note,
    /// <summary>The same sample.</summary>
    Sample,
    /// <summary>The same instrument.</summary>
    Instrument,
    /// <summary>The same plugin.</summary>
    Plugin,
}

/// <summary>What happens to an older note that is the same.</summary>
public enum DuplicateAction : byte
{
    /// <summary>It stops.</summary>
    Cut,
    /// <summary>Its key is released.</summary>
    Off,
    /// <summary>It fades out.</summary>
    Fade,
}

/// <summary>The kind of filter an instrument asks for.</summary>
public enum FilterMode : byte
{
    /// <summary>The channel's.</summary>
    Unchanged,
    /// <summary>Low-pass.</summary>
    LowPass,
    /// <summary>High-pass.</summary>
    HighPass,
}

/// <summary>What a plugin's velocity comes from.</summary>
public enum PluginVelocity : byte
{
    /// <summary>The channel volume.</summary>
    ChannelVolume,
    /// <summary>The volume of the note.</summary>
    NoteVolume,
}

/// <summary>What the volume does to a plugin's sound.</summary>
public enum PluginVolume : byte
{
    /// <summary>MIDI controller 7.</summary>
    MidiVolume,
    /// <summary>The dry and wet mix.</summary>
    DryWet,
    /// <summary>Nothing.</summary>
    Ignore,
    /// <summary>An older way of OpenMPT; kept.</summary>
    Custom,
}

/// <summary>One point of an envelope: a tick and a value (volume 0 to 64, pan and pitch -32 to 32).</summary>
public readonly record struct EnvelopePoint(int Tick, int Value);

/// <summary>Two points of an envelope, by number from 0.</summary>
public readonly record struct EnvelopeRange(int Start, int End);

/// <summary>One envelope.</summary>
public sealed record TrackerEnvelope
{
    /// <summary>No envelope.</summary>
    public static TrackerEnvelope None { get; } = new();

    /// <summary>The points, by tick.</summary>
    public ImmutableArray<EnvelopePoint> Points { get; init; } = [];
    /// <summary>Whether it works.</summary>
    public bool On { get; init; }
    /// <summary>A new note goes on where the last one was.</summary>
    public bool Carry { get; init; }
    /// <summary>The pitch envelope moves the filter.</summary>
    public bool IsFilter { get; init; }
    /// <summary>The loop.</summary>
    public EnvelopeRange? Loop { get; init; }
    /// <summary>The loop while the key is held.</summary>
    public EnvelopeRange? Sustain { get; init; }
    /// <summary>The point where the release starts.</summary>
    public int? ReleaseNode { get; init; }
}

/// <summary>One instrument.</summary>
public sealed record TrackerInstrument
{
    /// <summary>The length of <see cref="Map"/>.</summary>
    public const int Keys = 120;
    /// <summary>A number without an instrument.</summary>
    public static TrackerInstrument Empty { get; } = new();

    /// <summary>The name.</summary>
    public string Name { get; init; } = "";
    /// <summary>The file name in the module.</summary>
    public string FileName { get; init; } = "";
    /// <summary>What each of the 120 keys plays; empty is nothing.</summary>
    public ImmutableArray<NoteMapEntry> Map { get; init; } = [];
    /// <summary>Out of 32768 per tick: 32 times the IT value, and the XM value itself.</summary>
    public int Fadeout { get; init; }
    /// <summary>0 to 128.</summary>
    public int GlobalVolume { get; init; } = 128;
    /// <summary>0 to 256, or null.</summary>
    public int? Pan { get; init; }
    /// <summary>How far the pan follows the key, -32 to 32.</summary>
    public int PitchPanSeparation { get; init; }
    /// <summary>The key that stays in place.</summary>
    public int PitchPanCenter { get; init; } = TrackerNote.Middle;
    /// <summary>The volume envelope.</summary>
    public TrackerEnvelope VolumeEnvelope { get; init; } = TrackerEnvelope.None;
    /// <summary>The pan envelope.</summary>
    public TrackerEnvelope PanEnvelope { get; init; } = TrackerEnvelope.None;
    /// <summary>The pitch or filter envelope.</summary>
    public TrackerEnvelope PitchEnvelope { get; init; } = TrackerEnvelope.None;
    /// <summary>What the next note does to this one.</summary>
    public NewNoteAction Nna { get; init; }
    /// <summary>Which older notes are the same.</summary>
    public DuplicateCheck Dct { get; init; }
    /// <summary>What happens to them.</summary>
    public DuplicateAction Dca { get; init; }
    /// <summary>The filter's cutoff, 0 to 127, or null.</summary>
    public byte? Cutoff { get; init; }
    /// <summary>The filter's resonance, 0 to 127, or null.</summary>
    public byte? Resonance { get; init; }
    /// <summary>The filter's kind.</summary>
    public FilterMode Filter { get; init; }
    /// <summary>Percent.</summary>
    public int RandomVolume { get; init; }
    /// <summary>0 to 64.</summary>
    public int RandomPan { get; init; }
    /// <summary>0 to 64.</summary>
    public int RandomCutoff { get; init; }
    /// <summary>0 to 64.</summary>
    public int RandomResonance { get; init; }
    /// <summary>The plugin slot, or 0.</summary>
    public int Plugin { get; init; }
    /// <summary>0 none, 1 to 16, 17 is the pattern channel's own.</summary>
    public byte MidiChannel { get; init; }
    /// <summary>0 none, 1 to 128.</summary>
    public byte MidiProgram { get; init; }
    /// <summary>0 none, 1 to 16384.</summary>
    public ushort MidiBank { get; init; }
    /// <summary>Semitones.</summary>
    public int PitchWheelDepth { get; init; } = 2;
    /// <summary>What velocity is.</summary>
    public PluginVelocity VelocityStyle { get; init; }
    /// <summary>What volume does.</summary>
    public PluginVolume VolumeStyle { get; init; }
    /// <summary>The attack in 1/100000 s; 0 is the song's.</summary>
    public ushort VolumeRamp { get; init; }
    /// <summary>How its samples are read.</summary>
    public ResamplingChoice Resampling { get; init; }
    /// <summary>The tuning, from 1, or null.</summary>
    public int? Tuning { get; init; }
    /// <summary>The tempo at which its pitch is right, in 1/10000 BPM; 0 is no lock.</summary>
    public int LockTempo { get; init; }
    /// <summary>The type byte of the XM header, which FT2 leaves unset.</summary>
    public byte XmTypeByte { get; init; }
}

/// <summary>Tuning of the notes of an instrument.</summary>
public enum TuningKind : byte
{
    /// <summary>A ratio for every note.</summary>
    General,
    /// <summary>Ratios of one group; the group repeats at a ratio.</summary>
    GroupGeometric,
    /// <summary>Equal steps.</summary>
    Geometric,
}

/// <summary>One tuning of a module: Ratios for the notes from FirstNote on (0 is C-5).</summary>
public sealed record TrackerTuning(
    string Name,
    TuningKind Kind,
    int FirstNote,
    ImmutableArray<double> Ratios,
    int GroupSize,
    double GroupRatio,
    int FineSteps,
    ImmutableArray<TuningName> NoteNames);

/// <summary>The name of a note in its group.</summary>
public readonly record struct TuningName(int Index, string Name);
