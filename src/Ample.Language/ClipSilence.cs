using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A clip of the arrangement in which its instrument has nothing to play.</summary>
/// <param name="Block">The instrument.</param>
/// <param name="Part">Which of its parts, 0 for the first.</param>
/// <param name="At">The first bar.</param>
/// <param name="Bars">How many bars.</param>
/// <param name="Notes">The midi-clip whose notes it plays.</param>
/// <param name="End">The last bar of the arrangement that a note of that clip falls in for this instrument, or 0 when it has no notes at all.</param>
public sealed record SilentClip(BlockNode Block, int Part, int At, int Bars, string Notes, int End)
{
    /// <summary>Gets a value indicating whether the clip lies in a gap between the clips of its notes, which gives none there (<see cref="GapNotes"/>).</summary>
    public bool InGap { get; init; }
}

/// <summary>
/// Finds the clips without a note (L015). A second part of an instrument goes on in the notes of its midi-clip, and those can be over: then there is a clip on the screen and nothing
/// to hear. Only what is certain is said: an instrument that reads a midi-clip directly, and notes that are known without a build. The lint and the Playlist both ask here.
/// </summary>
public static partial class ClipSilence
{
    /// <summary>The clips of a song without a note.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="notes">The notes of the clips that are pipelines (NoteFlow.Analyze), by name, or null when they are not known: such a clip is then left out.</param>
    /// <returns>The clips, in the order of the song.</returns>
    public static IReadOnlyList<SilentClip> Of(AmpleDocument doc, IReadOnlyDictionary<string, FlowEntry>? notes = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return Of(doc.Blocks, doc.Project, notes);
    }

    internal static IReadOnlyList<SilentClip> Of(IReadOnlyList<BlockNode> blocks, ProjectInfo? project, IReadOnlyDictionary<string, FlowEntry>? notes)
    {
        List<SilentClip> silent = [];
        Dictionary<string, BlockNode> clips = new(StringComparer.Ordinal);
        foreach (BlockNode b in blocks.Where(b => !b.Skipped && b.Type == "midi-clip")) clips.TryAdd(b.Name, b);
        Dictionary<string, IReadOnlyCollection<int>?> known = new(StringComparer.Ordinal);
        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Parts.Count > 0 && b.Type != "midi-clip"))
        {
            FromLine[] read = [.. block.Froms.Where(f => !f.Disabled && NoteOutputs.Is(f.Output))];
            if (read.Length != 1 || !clips.TryGetValue(read[0].Block, out BlockNode? clip)) continue;
            if (!known.TryGetValue(clip.Name, out IReadOnlyCollection<int>? bars)) known[clip.Name] = bars = Sounding(clip, project, notes);
            if (bars is null) continue;
            IReadOnlyList<int> gap = GapNotes.SilencesIn(clip, AmpleVersions.Of(project)) ? GapNotes.GapBars(clip) : [];
            if (gap.Count > 0) bars = [.. bars.Where(bar => !gap.Contains(bar))];
            int origin = block.Parts.Min(p => p.At), last = bars.Count == 0 ? 0 : origin + bars.Max() - 1;
            for (int i = 0; i < block.Parts.Count; i++)
            {
                Part part = block.Parts[i];
                int from = part.At - origin + 1;
                if (bars.Any(bar => bar >= from && bar < from + part.Length)) continue;
                silent.Add(new SilentClip(block, i, part.At, part.Length, clip.Name, last) { InGap = Enumerable.Range(from, part.Length).All(gap.Contains) });
            }
        }

        return silent;
    }

    /// <summary>What the lint and the Playlist say about such a clip. The web page reads the block and the bars out of this sentence, so it keeps its form.</summary>
    /// <param name="clip">The clip.</param>
    /// <returns>The sentence.</returns>
    public static string Text(SilentClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        string where = string.Create(CultureInfo.InvariantCulture, $"\"{clip.Block.Name}\" has no notes in bars {clip.At} to {clip.At + clip.Bars - 1}: ");
        if (clip.InGap) return where + $"there is no clip of {clip.Notes} there.";
        return where + (clip.End == 0 ? $"{clip.Notes} is empty." : string.Create(CultureInfo.InvariantCulture, $"the notes of {clip.Notes} end at bar {clip.End}."));
    }

    /// <summary>Reads what <see cref="Text"/> says out of a warning, so that an editor can mark the clip.</summary>
    /// <param name="message">The message of a diagnostic with the code L015.</param>
    /// <returns>The instrument, the first bar of the clip and the reason; null for another sentence.</returns>
    public static (string Block, int At, string Why)? Read(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return Sentence().Match(message) is { Success: true } m && int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int at)
            ? (m.Groups[1].Value, at, char.ToUpperInvariant(m.Groups[3].Value[0]) + m.Groups[3].Value[1..])
            : null;
    }

    [GeneratedRegex(@"^""([^""]+)"" has no notes in bars (\d+) to \d+: ([^\[]+?)(\s+\[[\w-]+\])?$", RegexOptions.CultureInvariant)]
    private static partial Regex Sentence();

    // the bars of a clip, from 1 in its own time, that a note sounds in: what its renderer writes; null when that is not known here
    private static HashSet<int>? Sounding(BlockNode clip, ProjectInfo? project, IReadOnlyDictionary<string, FlowEntry>? flow) =>
        Sounding(clip, ClipBars.Of(project, clip), AmpleVersions.Of(project), flow);

    /// <summary>The bars of a clip, from 1 in its own time, in which a piece of a note begins, or null when that is not known from its text.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="meter">Its bars.</param>
    /// <param name="version">The version its song is written for.</param>
    /// <returns>The bars, or null.</returns>
    internal static IReadOnlySet<int>? BarsWithNotes(BlockNode clip, ClipBars meter, int version) => Sounding(clip, meter, version, null);

    private static HashSet<int>? Sounding(BlockNode clip, ClipBars meter, int version, IReadOnlyDictionary<string, FlowEntry>? flow)
    {
        string? Value(string name) => clip.Parameters.LastOrDefault(p => p.Name == name)?.Value;
        int origin = clip.Parts.Count > 0 ? clip.Parts.Min(p => p.At) : 1;
        int count = clip.Parts.Count > 0 ? clip.Parts.Max(p => p.At + p.Length) - origin : ClipEdits.OwnBars(clip) ?? clip.AutoBars ?? 8;
        if (!ClipLoop.TryParse(Value("loop"), out ClipLoop? loop)) return null;
        IReadOnlyList<ClipPlace>? places = ClipPlaces.Of(clip, unplaced: count);
        // the bars of the notes, once for every placement of a clip that begins again there
        HashSet<int> Placed(IEnumerable<int> bars) => places is null ? [.. bars] : [.. ClipPlaces.Apply(places, [.. bars.Distinct()], bar => bar - 1).Select(n => n.Note + n.Offset)];
        if (Value("notes") is { } notes)
        {
            if (flow is not null && flow.TryGetValue(clip.Name, out FlowEntry? entry))
            {
                if (entry.Result.Value is not { } value || entry.Result.Errors.Count > 0) return null;
                HashSet<int> made = [];
                foreach (PipeNote note in value.Events)
                {
                    int first = meter.Place(note.At).Bar, last = meter.Place(Math.Max(note.At, note.At + note.Len - 1)).Bar;
                    for (int bar = first; bar <= Math.Min(last, count); bar++) made.Add(bar);
                }

                return made;
            }

            int ticks = int.TryParse(Value("ppq"), NumberStyles.None, CultureInfo.InvariantCulture, out int own) ? own : StructuredMidiNotes.MicrobeatsPerBeat;
            if (NotePipeline.IsExpression(notes) || !StructuredMidiNotes.TryParse(notes, ticks, out IReadOnlyList<StructuredMidiNote> read, meter)) return null;
            // these are the written bars: a clip that hides its first ones (ClipWindow) hears bars behind its own length, and Placed takes the hidden ones off
            int written = places is null ? count : ClipPlaces.Longest(places);
            return Placed(loop is { } rule
                ? rule.Apply(read, n => n.Bar - 1, written, (n, _, offset) => n.Bar + offset)
                : read.Select(n => n.Bar).Where(bar => bar <= written));
        }

        if ((Value("melody") ?? string.Empty).Trim().Trim('"') is { Length: > 0 } melody)
        {
            bool legacy = ClipShorthand.IsLegacyLengths(Value("melody-lengths"));
            bool legacyBarLine = ClipShorthand.IsLegacyBarLine(clip, version);
            return places is null   // where notes start: how long they are is not asked
                ? [.. ClipShorthand.MelodyLooped(melody, 1, count, meter, loop, legacy, longNotes: false, legacyBarLine).Select(n => n.Bar)]
                : [.. ClipPlaces.Melody(places, melody, meter, loop, legacy, longNotes: false, legacyBarLine).Select(n => n.Bar)];
        }

        List<string> chords = ClipShorthand.ChordList(Value("chords"));
        if (chords.Count == 0) return null;
        if (places is not null) return [.. ClipPlaces.ChordBars(places, loop, chords.Count).Select(b => b.Bar).Where(Active().Contains)];
        IEnumerable<int> Active() => clip.Parts.Count == 0 ? Enumerable.Range(1, count) : clip.Parts.SelectMany(p => Enumerable.Range(p.At - origin + 1, p.Length));
        return [.. Active().Where(bar => loop is not { } again || again.Allows(bar - 1, chords.Count))];
    }
}
