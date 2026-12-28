using System.Globalization;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>A pattern where it plays in the song.</summary>
/// <param name="Order">Its place in the order list, from 0.</param>
/// <param name="Pattern">Its number.</param>
/// <param name="Name">Its name, or its number when it has none.</param>
/// <param name="At">Where it begins, in bars from the start of the song (0 is the first bar line).</param>
/// <param name="Bars">How long it plays.</param>
public sealed record TrackerSpan(int Order, int Pattern, string Name, double At, double Bars);

/// <summary>A note of a channel where it sounds in the song.</summary>
/// <param name="At">Where it begins, in bars from the start of the song.</param>
/// <param name="Bars">How long it sounds.</param>
/// <param name="Pitch">The note, 60 is C-5.</param>
public readonly record struct TrackerSpanNote(double At, double Bars, int Pitch);

/// <summary>
/// The patterns and the notes of a tracker block on the bars of its song: what the arrangement draws and what <c>ample tracker timeline</c> lists. The borders come from the walk
/// through the module, so a break, a jump and a change of tempo stand where they are heard.
/// </summary>
/// <param name="Spans">The patterns, in the order they play; every placement of the block has its own.</param>
/// <param name="Channels">The name and the notes of every channel that plays.</param>
public sealed record TrackerArrangement(IReadOnlyList<TrackerSpan> Spans, IReadOnlyList<(string Name, IReadOnlyList<TrackerSpanNote> Notes)> Channels)
{
    private const int MostSpans = 20_000, MostNotes = 200_000;

    /// <summary>Works out a block.</summary>
    /// <param name="files">The files of the project.</param>
    /// <param name="block">The block.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The patterns and the notes, or null when the block cannot play.</returns>
    public static TrackerArrangement? Of(BuildFiles files, BlockNode block, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(block);
        BlockClock clock = TrackerPreflight.ClockOf(block);
        TrackerPrepared prepared;
        try
        {
            prepared = TrackerPrepared.Of(files, block, clock, Bars(files, block, clock, token), null, TrackerLimits.Default, token);
        }
        catch (AmpleException)
        {
            return null;   // the check of the song says why
        }

        TrackerModule module = prepared.Loaded.Module;
        TrackerPlan? plan = null;
        IReadOnlyList<TrackerRowTime> rows = [];
        IReadOnlyList<TrackerNoteEvent> notes = [];
        List<TrackerSpan> spans = [];
        SortedDictionary<int, List<TrackerSpanNote>> channels = [];
        int count = 0;
        for (int part = 0; part < prepared.Places.Parts.Count; part++)
        {
            (long start, long end) = prepared.Places.Parts[part];
            // a placement that begins again at another tempo of the song has rows and notes of its own
            if (!ReferenceEquals(plan, prepared.PlanOf(part)))
            {
                plan = prepared.PlanOf(part);
                rows = TrackerTimeline.Rows(plan, token);
                notes = TrackerNotes.Events(plan, token);
            }

            // with "placements restart" the module begins at every placement, else it goes on with the song
            long shift = prepared.Places.Restart ? start : 0;
            AddSpans(module, rows, plan.LengthFrames, shift, start, end, clock, spans);
            foreach (TrackerNoteEvent note in notes)
            {
                long from = Math.Max(start, note.Frame + shift), to = Math.Min(end, note.Frame + note.Frames + shift);
                if (from >= to || ++count > MostNotes) continue;
                if (!channels.TryGetValue(note.Channel, out List<TrackerSpanNote>? list)) channels[note.Channel] = list = [];
                list.Add(new TrackerSpanNote(clock.BarsAt(from), LengthOf(clock, from, to), note.Pitch));
            }
        }

        return new TrackerArrangement(spans, [.. channels.Select(c => (NameOf(module, c.Key), (IReadOnlyList<TrackerSpanNote>)c.Value))]);
    }

    // a block without a placement plays its bars, or as long as the module
    private static int Bars(BuildFiles files, BlockNode block, BlockClock clock, CancellationToken token)
    {
        if (block.Parts.Count > 0) return 1;
        if (int.TryParse(TrackerFiles.Value(block, "bars"), NumberStyles.None, CultureInfo.InvariantCulture, out int bars) && bars > 0) return bars;
        long length = TrackerAudio.Length(files, block, clock, token);
        return (int)Math.Clamp(clock.BarsFor(length), 1, int.MaxValue - 1);
    }

    // the bars between two frames: in a song with one bar length one division, as it always was
    private static double LengthOf(BlockClock clock, long from, long to) =>
        clock.Song is null ? (to - from) / (double)clock.SamplesPerBar : clock.BarsAt(to) - clock.BarsAt(from);

    private static void AddSpans(TrackerModule module, IReadOnlyList<TrackerRowTime> rows, long length, long shift, long start, long end, BlockClock clock, List<TrackerSpan> spans)
    {
        for (int i = 0; i < rows.Count;)
        {
            int next = i + 1;
            // a pattern that jumps back to an earlier row of itself is still the same stretch; the same order again after another one is not
            while (next < rows.Count && rows[next].Order == rows[i].Order && rows[next].Pattern == rows[i].Pattern && rows[next].Pass == rows[i].Pass) next++;
            long from = Math.Max(start, rows[i].Frame + shift), to = Math.Min(end, (next < rows.Count ? rows[next].Frame : length) + shift);
            if (from < to && spans.Count < MostSpans)
            {
                spans.Add(new TrackerSpan(rows[i].Order, rows[i].Pattern, NameOf(module.Patterns, rows[i].Pattern), clock.BarsAt(from), LengthOf(clock, from, to)));
            }

            i = next;
        }
    }

    private static string NameOf(IReadOnlyList<TrackerPattern> patterns, int pattern) =>
        pattern >= 0 && pattern < patterns.Count && !string.IsNullOrWhiteSpace(patterns[pattern].Name) ? patterns[pattern].Name.Trim() : pattern.ToString(CultureInfo.InvariantCulture);

    private static string NameOf(TrackerModule module, int channel)
    {
        string number = channel.ToString(CultureInfo.InvariantCulture);
        return channel <= module.Channels.Length && !string.IsNullOrWhiteSpace(module.Channels[channel - 1].Name) ? number + " " + module.Channels[channel - 1].Name.Trim() : number;
    }
}
