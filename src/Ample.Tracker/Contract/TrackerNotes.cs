namespace Ample.Tracker;

/// <summary>How a module becomes notes.</summary>
public sealed record TrackerNoteOptions
{
    /// <summary>Steps per quarter note of the text.</summary>
    public int Ppq { get; init; } = 96;
    /// <summary>The tempo of the song that takes the notes; 0 is the module's first tempo.</summary>
    public int TempoTenThousandths { get; init; }
    /// <summary>Quarter notes in a bar of that song.</summary>
    public int BeatsPerBar { get; init; } = 4;
    /// <summary>One track per channel and instrument, or one per channel.</summary>
    public bool SplitByInstrument { get; init; } = true;
    /// <summary>Semitones that a bend may reach; more is listed as a loss.</summary>
    public int BendRange { get; init; } = 12;
}

/// <summary>One track of notes; ClipText is the text of <c>midi-clip { ppq N notes "..." }</c>.</summary>
public sealed record TrackerNoteTrack(int Channel, int Instrument, string Name, string ClipText, int Ppq);

/// <summary>A module as notes: its tracks, its tempo changes and what notes cannot hold.</summary>
public sealed record TrackerProjection(
    IReadOnlyList<TrackerNoteTrack> Tracks,
    IReadOnlyList<(long Frame, int TempoTenThousandths, int RowsPerBeat)> Tempo,
    IReadOnlyList<TrackerLoss> Losses);

/// <summary>One note with exact frames. Pitch is a MIDI number (60 is the middle C), Velocity 1 to 127, Pan -100 to 100. Tied: it goes
/// on from the note before.</summary>
public readonly record struct TrackerNoteEvent(
    long Frame, long Frames, int Channel, int Instrument, int Pitch, int Cents, int Velocity, int Pan, bool Tied);

/// <summary>The values that a module can give to AMPLE as a control.</summary>
public enum TrackerControlKind
{
    /// <summary>The volume of channel A.</summary>
    Volume,
    /// <summary>The pan of channel A; 500 is the middle.</summary>
    Pan,
    /// <summary>0 at a pattern's first row, 1000 at its last.</summary>
    Row,
    /// <summary>1000 at a beat, falling to 0 at the next.</summary>
    Beat,
    /// <summary>The global volume.</summary>
    Global,
    /// <summary>Parameter B of the plugin in slot A.</summary>
    Plugin,
    /// <summary>The last macro value of channel A.</summary>
    Macro,
}

/// <summary>Which control: a kind and its numbers.</summary>
public readonly record struct TrackerControlSource(TrackerControlKind Kind, int A = 0, int B = 0);

/// <summary>The notes and the movements of a module.</summary>
public static partial class TrackerNotes
{
    /// <summary>The notes as clip texts for an arrangement.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="options">The form of the text.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>Tracks, tempo and losses.</returns>
    public static partial TrackerProjection Project(TrackerPlan plan, TrackerNoteOptions options, CancellationToken token);

    /// <summary>The notes with exact frames, by frame and channel.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The notes.</returns>
    public static partial IReadOnlyList<TrackerNoteEvent> Events(TrackerPlan plan, CancellationToken token);

    /// <summary>A movement of the module as steps from 0 to 1000; a value holds until the next.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="source">Which one.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The steps.</returns>
    public static partial IReadOnlyList<(long Frame, int Value)> Controls(TrackerPlan plan, TrackerControlSource source, CancellationToken token);
}

/// <summary>The help of one effect: its letters as written, name, what it does, the range of its parameter and what 00
/// repeats.</summary>
public sealed record TrackerEffectInfo(string Letter, string Name, string Help, string Range, string Memory, TrackerEffect Effect, int SubCommand);

/// <summary>The effects of a format, for tooltips and the docs.</summary>
public static partial class TrackerEffects
{
    /// <summary>Every effect of a format, the sub-commands apart.</summary>
    /// <param name="format">The format.</param>
    /// <returns>The effects in the order of their letters.</returns>
    public static partial IReadOnlyList<TrackerEffectInfo> For(TrackerFormat format);
}
