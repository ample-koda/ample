using Ample.Language;

namespace Ample.Serendipity.Playback;

/// <summary>What the listening bar of the editor plays (J1, the twin of web/app/listen.js and web/lib/listen-session.mjs).</summary>
public enum ListenTarget
{
    /// <summary>The block under the cursor (or the block it feeds when it has no sound of its own).</summary>
    Cursor,

    /// <summary>The whole song.</summary>
    Song,

    /// <summary>A range of bars of the song.</summary>
    Bars,
}

/// <summary>One listening job: which block to build (a block, or the master for the song and bars) and what loops.</summary>
/// <param name="Key">Equal for the same job: a new build of the same key swaps at the loop return, another key starts again.</param>
/// <param name="Block">The block to build (the master for the song and for bars).</param>
/// <param name="FirstBar">The first bar that loops (bars only).</param>
/// <param name="LastBar">The last bar that loops (bars only).</param>
/// <param name="Label">What the bar says is heard.</param>
public sealed record ListenJob(string Key, string Block, int? FirstBar, int? LastBar, string Label);

/// <summary>The decisions of listening while editing, without a window: which job the text and the cursor ask for, and the loop of a job in seconds.</summary>
public static class ListenModel
{
    /// <summary>The block whose lines hold a line of the text (1-based), or null.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="line">The line of the cursor.</param>
    /// <returns>The block name.</returns>
    public static string? BlockAtLine(AmpleDocument doc, int line)
    {
        ArgumentNullException.ThrowIfNull(doc);
        int index = line - 1;   // the parser counts lines from 0 (BlockNode.Line), the editor from 1
        BlockNode? inside = null;
        foreach (BlockNode b in doc.Blocks.Where(b => !b.Skipped && b.Line >= 0 && b.Line <= index))
        {
            int end = b.CloseLine >= b.Line ? b.CloseLine : b.Line;
            if (index <= end && (inside is null || b.Line > inside.Line)) inside = b;
        }

        return inside?.Name;
    }

    /// <summary>What a block really sounds as: itself when its template has a sound output, else the first block its output feeds (notes into an instrument).</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The block templates.</param>
    /// <param name="block">The block.</param>
    /// <returns>The block to listen to, or null when nothing it feeds is audible.</returns>
    public static string? AudibleBlock(AmpleDocument doc, SpecData spec, string block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(spec);
        HashSet<string> seen = new(StringComparer.Ordinal);
        string? at = block;
        while (at is not null && seen.Add(at))
        {
            BlockNode? node = doc.Blocks.FirstOrDefault(b => b.Name == at && !b.Skipped);
            if (node is null) return null;
            if (spec.Templates.TryGetValue(node.Type, out TemplateSpec? template) && template.Outputs.Any(o => o.Type == "audio")) return node.Name;
            string current = at;
            at = doc.Blocks.FirstOrDefault(b => !b.Skipped && b.Froms.Any(f => f.Block == current && !f.Disabled))?.Name;
        }

        return null;
    }

    /// <summary>The job for the target, the cursor and the bars; null with a reason when there is nothing to hear.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="spec">The block templates.</param>
    /// <param name="target">What to hear.</param>
    /// <param name="caretLine">The line of the cursor (1-based).</param>
    /// <param name="firstBar">The first bar (bars).</param>
    /// <param name="lastBar">The last bar (bars).</param>
    /// <param name="why">Why there is no job, or a note about the job that was chosen instead (no block under the cursor: the song).</param>
    /// <returns>The job.</returns>
    public static ListenJob? JobFor(AmpleDocument doc, SpecData spec, ListenTarget target, int caretLine, int firstBar, int lastBar, out string? why)
    {
        ArgumentNullException.ThrowIfNull(doc);
        why = null;
        string? master = doc.Blocks.FirstOrDefault(b => b.Type == "master" && !b.Skipped)?.Name;
        if (target == ListenTarget.Cursor)
        {
            string? picked = BlockAtLine(doc, caretLine);
            string? audible = picked is null ? null : AudibleBlock(doc, spec, picked);
            if (audible is not null)
            {
                string label = audible == picked ? audible : $"{audible} (fed by {picked})";
                return new ListenJob("block:" + audible, audible, null, null, label);
            }

            why = picked is null ? "No block under the cursor: listening to the song." : $"{picked} feeds nothing audible: listening to the song.";
            target = ListenTarget.Song;
        }

        if (master is null)
        {
            why = "The song has no master block to listen to.";
            return null;
        }

        if (target == ListenTarget.Bars)
        {
            int first = Math.Max(1, firstBar), last = Math.Max(first, lastBar);
            return new ListenJob($"bars:{first}-{last}", master, first, last, $"bars {first} to {last}");
        }

        return new ListenJob("song", master, null, null, "the song");
    }

    /// <summary>The loop of a job in seconds of its take: bars a..b of the song, or all of a block's or the song's take.</summary>
    /// <param name="job">The job.</param>
    /// <param name="tempo">Beats per minute.</param>
    /// <param name="beatsPerBar">Beats in a bar.</param>
    /// <param name="length">The length of the take.</param>
    /// <returns>The loop, or null when it would be empty.</returns>
    public static (TimeSpan From, TimeSpan To)? LoopOf(ListenJob job, double tempo, double beatsPerBar, TimeSpan length)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (length <= TimeSpan.Zero) return null;
        if (job.FirstBar is not { } a || job.LastBar is not { } b) return (TimeSpan.Zero, length);
        double bar = 60.0 / Math.Max(1, tempo) * Math.Max(1, beatsPerBar);
        TimeSpan from = TimeSpan.FromSeconds((a - 1) * bar), to = TimeSpan.FromSeconds(b * bar);
        if (to > length) to = length;
        return from < to ? (from, to) : null;
    }

    /// <summary>The loop of a job (the other <c>LoopOf</c>) by the clock of the song.</summary>
    /// <param name="job">The job.</param>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="length">The length of the take.</param>
    /// <returns>The loop, or null when it would be empty.</returns>
    public static (TimeSpan From, TimeSpan To)? LoopOf(ListenJob job, ProjectInfo? project, TimeSpan length)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!SongPlaces.Changes(project) || job.FirstBar is not { } a || job.LastBar is not { } b) return LoopOf(job, project?.Tempo ?? 120, project?.BeatsPerBar ?? 4, length);
        TimeSpan from = SongTime.At(project, a), to = SongTime.At(project, b + 1);
        if (to > length) to = length;
        return from < to ? (from, to) : null;
    }
}
