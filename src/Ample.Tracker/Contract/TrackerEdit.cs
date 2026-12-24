using System.Text.Json.Serialization;

namespace Ample.Tracker;

/// <summary>A change of a text: Length characters from Start on become Replacement.</summary>
public readonly record struct TextPatch(int Start, int Length, string Replacement);

/// <summary>A block of a pattern, both corners in it. Channels count from 1.</summary>
public sealed record TrackerSelection(
    int Pattern, int Row1, int Channel1, TrackerColumn Column1, int Row2, int Channel2, TrackerColumn Column2);

/// <summary>A cell and its new text (the four columns, without the channel number).</summary>
[method: JsonConstructor]
public readonly record struct TrackerCellText(int Pattern, int Row, int Channel, string Text);

/// <summary>What a cell must have. Null does not matter; notes and instruments are ranges, both ends in them; letters are those of the
/// format (<c>v</c>, <c>G</c>, <c>S8</c>).</summary>
public sealed record TrackerFind(
    string? NoteFrom = null, string? NoteTo = null, int? InstrumentFrom = null, int? InstrumentTo = null,
    string? VolumeLetter = null, int? VolumeFrom = null, int? VolumeTo = null, string? EffectLetter = null, int? ParamFrom = null, int? ParamTo = null);

/// <summary>What a found cell gets. Null leaves a column. A text sets it (empty clears it); a Delta adds to it.</summary>
public sealed record TrackerReplace(
    string? Note = null, int NoteDelta = 0, int? Instrument = null, int InstrumentDelta = 0,
    string? Volume = null, int VolumeDelta = 0, string? Effect = null, int ParamDelta = 0);

/// <summary>What an edit did. No patches and an Error: it was refused and nothing changed. Files are new sample files; none replaces an
/// old one.</summary>
public sealed record TrackerEditResult(
    IReadOnlyList<TextPatch> Patches,
    IReadOnlyList<(string Path, byte[] Bytes)> Files,
    IReadOnlyList<TrackerIssue> Issues,
    TrackerSelection? Selection);

/// <summary>Changes tracker texts. One command is one list of patches and one step of undo.</summary>
public static partial class TrackerEdit
{
    /// <summary>Applies a command. Only the lines that change get a patch, so comments and spaces elsewhere stay.</summary>
    /// <param name="text">The text.</param>
    /// <param name="command">What to do.</param>
    /// <param name="samples">Gives the WAV files.</param>
    /// <returns>The patches, sorted and apart from each other, against <paramref name="text"/>.</returns>
    public static partial TrackerEditResult Apply(string text, TrackerEditCommand command, TrackerSampleSource samples);

    /// <summary>The text with the patches in it.</summary>
    /// <param name="text">The text they were made for.</param>
    /// <param name="patches">Sorted patches.</param>
    /// <returns>The new text.</returns>
    public static partial string Patched(string text, IReadOnlyList<TextPatch> patches);
}

public abstract partial record TrackerEditCommand
{
    /// <summary>The command as JSON.</summary>
    /// <returns>One object with <c>op</c> first.</returns>
    public partial string ToJson();

    /// <summary>Reads a command.</summary>
    /// <param name="json">One object with <c>op</c>.</param>
    /// <returns>The command.</returns>
    /// <exception cref="System.Text.Json.JsonException">It is no JSON, the operation is unknown, or it has a field that does not exist.</exception>
    public static partial TrackerEditCommand FromJson(string json);
}
