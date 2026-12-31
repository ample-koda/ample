using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A note or a hit in a small drawing.</summary>
/// <param name="At">Where it starts, in beats from the first bar.</param>
/// <param name="Length">How long it is, in beats.</param>
/// <param name="Row">Its height: 0 is the highest, 1 the lowest.</param>
internal readonly record struct NoteMark(double At, double Length, double Row);

/// <summary>
/// The notes of a sound as small marks, for the channel rack and the clips of the Playlist in AMPLE Metal. The marks count from the first bar of the block; a block that is written shorter
/// than it plays starts again after <see cref="Bars"/>. Pure, without WPF.
/// </summary>
/// <param name="BeatsPerBar">The beats of a bar.</param>
/// <param name="Bars">The bars after which the notes start again.</param>
/// <param name="Marks">The marks, in the order of time.</param>
internal sealed record NoteArt(double BeatsPerBar, int Bars, IReadOnlyList<NoteMark> Marks)
{
    /// <summary>The most marks that are kept of a block.</summary>
    public const int Most = 6000;

    /// <summary>Gets where the notes play when that is written in another block (a midi-clip that a synth plays): the bars from 1 and their number; empty for the clip itself.</summary>
    public IReadOnlyList<(double At, double Length)> Placed { get; init; } = [];

    /// <summary>Gets the first bar of the block in the song, or null for notes that start again in every clip. A second clip of a block goes on in its notes.</summary>
    public double? First { get; init; }

    /// <summary>Gets a value indicating whether the notes are played once: after their last bar the block is silent.</summary>
    public bool Once { get; init; }

    /// <summary>Makes the marks of compact notes.</summary>
    /// <param name="text">The notes as written.</param>
    /// <param name="bars">The bars the clip has, 0 for as many as its notes need.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The drawing, or null without notes.</returns>
    public static NoteArt? OfNotes(string text, int bars, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(text);
        double beats = Math.Max(1, beatsPerBar);
        if (text.Length == 0 || !RowRollWindow.Playable(text)) return null;
        List<RowNote> notes = [.. RowRoll.Read(text).Take(Most)];
        if (notes.Count == 0) return null;
        int high = notes.Max(n => n.Pitch), low = notes.Min(n => n.Pitch);
        double range = high - low;
        return new NoteArt(beats, Math.Max(bars, notes.Max(n => n.Bar)),
            [.. notes.Select(n => new NoteMark(RowRoll.StartOf(n, beats), n.Length, range < 1 ? 0.5 : (high - n.Pitch) / range)).OrderBy(m => m.At)]);
    }

    /// <summary>The drawing of notes that go round, begun a number of bars later: what a loop plays when the clip hides its first bars.</summary>
    /// <param name="bars">The bars that are hidden.</param>
    /// <returns>The drawing; what was hidden comes at its end.</returns>
    public NoteArt Turned(int bars)
    {
        double all = Math.Max(1, Bars) * BeatsPerBar, by = bars * BeatsPerBar % all;
        return by <= 0 ? this : this with { Marks = [.. Marks.Select(m => m with { At = m.At < by ? m.At - by + all : m.At - by }).OrderBy(m => m.At)] };
    }

    /// <summary>Makes the marks of rows of steps: a line for each row with a hit.</summary>
    /// <param name="rows">The steps of the rows, a bar after another.</param>
    /// <param name="bars">The bars of the pattern.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The drawing, or null without hits.</returns>
    public static NoteArt? OfSteps(IEnumerable<string> rows, int bars, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(rows);
        double beats = Math.Max(1, beatsPerBar);
        int width = SequenceSteps.PerBar(beats);
        List<IReadOnlyList<string>> hit = [.. rows.Select(r => SequenceSteps.BarsOfRow(r, bars, width)).Where(r => r.Any(b => b.Any(SequenceSteps.IsHit)))];
        List<NoteMark> marks = [];
        for (int row = 0; row < hit.Count; row++)
        {
            for (int bar = 0; bar < hit[row].Count; bar++)
            {
                string steps = hit[row][bar];
                double step = beats / Math.Max(1, steps.Length);
                for (int i = 0; i < steps.Length && marks.Count < Most; i++)
                {
                    if (SequenceSteps.IsHit(steps[i])) marks.Add(new NoteMark((bar * beats) + (i * step), step * 0.8, hit.Count < 2 ? 0.5 : row / (hit.Count - 1.0)));
                }
            }
        }

        return marks.Count == 0 ? null : new NoteArt(beats, Math.Max(1, bars), [.. marks.OrderBy(m => m.At)]);
    }

    /// <summary>Two drawings of the same bars in one: the first above the second.</summary>
    /// <param name="above">The first, or null.</param>
    /// <param name="under">The second, or null.</param>
    /// <returns>The drawing, or null when both are.</returns>
    public static NoteArt? Over(NoteArt? above, NoteArt? under) => above is null || under is null ? above ?? under
        : above with
        {
            Bars = Math.Max(above.Bars, under.Bars),
            Marks = [.. above.Marks.Select(m => m with { Row = m.Row * 0.45 }).Concat(under.Marks.Select(m => m with { Row = 0.55 + (m.Row * 0.45) })).OrderBy(m => m.At)],
        };

    /// <summary>Makes the marks of a drums block: a line for each voice, over all bars of its song line.</summary>
    /// <param name="node">The block.</param>
    /// <param name="project">The project, for its bars.</param>
    /// <returns>The drawing, or null without hits.</returns>
    public static NoteArt? OfDrums(BlockNode node, ProjectInfo? project) => OfDrums(node, project, null);

    /// <summary>Makes the marks of one pattern of a drums block, or of all bars of its song line.</summary>
    /// <param name="node">The block.</param>
    /// <param name="project">The project, for its bars.</param>
    /// <param name="only">The pattern (<see cref="DrumPatternSet.Main"/> for the pattern line), or null for the song line.</param>
    /// <returns>The drawing, or null without hits.</returns>
    public static NoteArt? OfDrums(BlockNode node, ProjectInfo? project, string? only)
    {
        ArgumentNullException.ThrowIfNull(node);
        string Word(string name) => node.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        double beats = Math.Max(1, SongPlaces.BeatsOf(project, node));
        int version = AmpleVersions.OfBlock(node, AmpleVersions.Of(project)), bar = StepPatterns.StepsOfBlock(Word("steps"), beats);
        (IReadOnlyList<PatternSection> sections, _) = DrumPatternSet.ParseSong(Word("song"));
        List<(double At, int Voice)> hits = [];
        List<string> voices = [];
        int all = 0;

        void Add(string name, int start, int times)
        {
            string grid = ChannelRackSong.DrumPattern(node, name).Grid;
            int width = StepPatterns.GridWidth(grid, bar, version);
            (IReadOnlyList<DrumVoice> found, _, string? error) = StepPatterns.ParseDrums(grid, width, version);
            if (error is not null) return;
            int own = Math.Max(1, width / Math.Max(1, bar));
            for (int again = 0; again < times; again += own)
            {
                foreach (DrumVoice voice in found.Where(v => !v.Mute))
                {
                    int row = voices.IndexOf(voice.Name);
                    if (row < 0)
                    {
                        row = voices.Count;
                        voices.Add(voice.Name);
                    }

                    string steps = StepPatterns.Full(voice.Steps, width);
                    for (int i = 0; i < steps.Length && hits.Count < Most; i++)
                    {
                        if (SequenceSteps.IsHit(steps[i])) hits.Add((((start + again) * beats) + (i * beats / bar), row));
                    }
                }
            }
        }

        if (sections.Count == 0 || only is not null)
        {
            only ??= DrumPatternSet.Main;
            all = Math.Max(1, StepPatterns.GridWidth(ChannelRackSong.DrumPattern(node, only).Grid, bar, version) / Math.Max(1, bar));
            Add(only, 0, all);
        }
        else
        {
            foreach ((_, PatternSection section, int start) in DrumPatternSet.Ranges(sections))
            {
                if (section.Name != DrumPatternSet.Rest || DrumPatternSet.ParsePatterns(Word("patterns")).Patterns.Any(p => p.Name == DrumPatternSet.Rest)) Add(section.Name, start - 1, section.Bars);
                all = Math.Max(all, start - 1 + section.Bars);
            }
        }

        return hits.Count == 0 ? null
            : new NoteArt(beats, Math.Max(1, all), [.. hits.Select(h => new NoteMark(h.At, beats / bar * 0.8, voices.Count < 2 ? 0.5 : h.Voice / (voices.Count - 1.0))).OrderBy(m => m.At)]);
    }

    /// <summary>Gives the block whose notes a block plays: itself for a midi-clip, else the first midi-clip that goes into it.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The clip, or null.</returns>
    public static BlockNode? ClipOf(AmpleDocument doc, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "midi-clip" ? block
            : block.Froms.Where(f => !f.Disabled).Select(f => doc.Blocks.FirstOrDefault(b => b.Name == f.Block)).FirstOrDefault(b => b?.Type == "midi-clip");
    }

    /// <summary>The bars a clip says it has, or 0.</summary>
    /// <param name="node">The clip.</param>
    /// <returns>The bars.</returns>
    public static int WrittenBars(BlockNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        string text = Comments.WithoutTrailing(node.Parameters.LastOrDefault(p => p.Name == "bars")?.Value ?? string.Empty).Trim();
        return int.TryParse(UnitValues.Bare(text, "bars"), NumberStyles.None, CultureInfo.InvariantCulture, out int bars) ? Math.Min(bars, 512) : 0;
    }

    /// <summary>Where the notes are at a bar of the song: the same bars that <see cref="Over"/> draws in a clip.</summary>
    /// <param name="bar">The bar of the song, from 1 with its fraction.</param>
    /// <param name="clips">The clips of the block itself, from 1; empty when it plays all through the song.</param>
    /// <returns>The bars since the first bar of the drawing, from 0, or null when the block does not play there.</returns>
    public double? PlaceAt(double bar, IReadOnlyList<(double At, double Length)> clips)
    {
        ArgumentNullException.ThrowIfNull(clips);
        bool Here((double At, double Length) c) => bar >= c.At && bar < c.At + c.Length;
        if (!double.IsFinite(bar) || bar < 1 || (clips.Count > 0 && !clips.Any(Here))) return null;
        IReadOnlyList<(double At, double Length)> places = Placed.Count > 0 ? Placed : clips;
        if (places.Count > 0 && !places.Any(Here)) return null;
        double start = places.Where(Here).Select(c => c.At).DefaultIfEmpty(1).Max(), into = bar - (First ?? start);
        int bars = Math.Max(1, Bars);
        return into < 0 || (Once && into >= bars) ? null : into % bars;
    }

    /// <summary>The marks that play in a stretch of bars, with the block started again where it is shorter.</summary>
    /// <param name="bars">How many bars are played.</param>
    /// <param name="most">The most marks to give.</param>
    /// <param name="skip">How many bars of the block came before.</param>
    /// <returns>The marks, counted from the start of the stretch.</returns>
    public IEnumerable<NoteMark> Over(double bars, int most = Most, double skip = 0)
    {
        double end = bars * BeatsPerBar, loop = Math.Max(1, Bars) * BeatsPerBar, before = Math.Max(0, skip) * BeatsPerBar;
        int given = 0;
        for (double from = (Once ? 0 : Math.Floor(before / loop) * loop) - before; from < end; from += loop)
        {
            foreach (NoteMark mark in Marks)
            {
                double at = Math.Max(0, from + mark.At), stop = Math.Min(end, from + mark.At + mark.Length);
                if (from + mark.At >= end) break;
                if (stop <= at) continue;   // it ended before this stretch
                if (++given > most) yield break;
                yield return mark with { At = at, Length = stop - at };
            }

            if (Once) yield break;
        }
    }
}
