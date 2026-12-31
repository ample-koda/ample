using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The notes of a bar in which an instrument has no clip (<c>synth lead at 1 for 1, 3 for 1</c>). Up to ample 3 a synth, a sampler and most other instruments played them at full strength,
/// so a clip that was deleted from the middle was still heard; a piano, a bass, a guitar and a gm did not. From ample 4 on no instrument begins a note there (<c>gap-notes silent</c>, the
/// default); <c>gap-notes ample-legacy-v0.3.2</c> keeps them for one block. What sounds in the bar before is let go at the bar line and rings out with its own release; a note that is held
/// over the gap begins again in the next bar with a clip. A strum of a guitar stops there as at the last clip, also where the clip that gives its chords has the gap
/// (<see cref="NoteGaps"/>). The same holds for a clip that gives the notes: its gap is silent for everything
/// that reads it. In a song with later tempos or meters ample 3 was silent there too. The engine leaves the notes out in one place
/// (<c>PlayedNotes</c>); the browser twin is <c>playedNotes</c> in <c>web/lib/played-notes.mjs</c>.
/// </summary>
public static partial class GapNotes
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "gap-notes";

    /// <summary>The word for a bar without a clip that begins no note (the default from ample 4 on).</summary>
    public const string Silent = "silent";

    /// <summary>The word that keeps the notes of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing begins no note in a bar without a clip.</summary>
    public const int SilentFrom = 4;

    // the instruments of ample 3 that played the notes in a gap
    private static readonly HashSet<string> PlayedOn = new(StringComparer.Ordinal)
    {
        "delay-llama", "drum-voice", "macro", "mda-dx10", "mda-epiano", "mda-piano", "modal", "physical", "plugin-instrument", "sampler", "sequencer", "synth",
    };

    // those that never played them, but let a glide behind the gap hold the note before it, so that it sounded through the gap
    private static readonly HashSet<string> GlidedOn = new(StringComparer.Ordinal) { "bass", "gm", "midi-render", "piano" };

    // a guitar has never strummed there, but let the last strum before a gap ring until the next one
    private static readonly HashSet<string> RangOn = new(StringComparer.Ordinal) { "guitar" };

    // the blocks that give notes: up to ample 3 an instrument that plays on got them in a gap of the clip as well
    private static readonly HashSet<string> GaveOn = new(StringComparer.Ordinal)
    {
        "arpeggiator", "chord", "fire", "marbles", "midi-clip", "midi-humanize", "quantize", "strum", "transpose",
    };

    /// <summary>The rule: the blocks of ample 3 that sounded or gave notes in a gap. One that came with ample 4 has no older reading.</summary>
    public static readonly SoundWord Word = new(Parameter, Silent, Legacy, SilentFrom, PlayedOn.Union(GlidedOn).Union(RangOn).Union(GaveOn).ToHashSet(StringComparer.Ordinal), Differs)
    {
        // a build says it for every gap, so an older song keeps the names of its takes; a text gets the word only where it is heard
        DiffersInSong = (block, song) => !song.WritesText || (song.OneTempo && (GlidedOn.Contains(block.Type) ? MayGlide(block, song)
            : block.Type == "midi-clip" ? MayLieIn(block, block, song) || MayGlide(block, song) : MayPlayThere(block, song))),
        DiffersThroughSong = (block, song) => RangOn.Contains(block.Type) && RingsOverGivers(block, song),
    };

    [GeneratedRegex(@"\bport\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GlideWord();

    /// <summary>Whether a block has a bar without a clip between two of its clips.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it has one.</returns>
    public static bool HasGap(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        int? end = null;
        foreach (Part part in block.Parts.OrderBy(p => p.At))
        {
            if (part.At > end) return true;
            end = Math.Max(end ?? 0, part.At + part.Length);
        }

        return false;
    }

    /// <summary>Whether a block leaves out what would begin in a gap between its clips, as the build reads it (through the steps).</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it does; false for a block without a gap.</returns>
    public static bool Silences(BlockNode block) => Differs(block) && !Word.IsLegacy(block);

    /// <summary>Whether a block leaves out what would begin in a gap between its clips, as its song has it.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    /// <returns>True when it does; false for a block without a gap.</returns>
    public static bool SilencesIn(BlockNode block, int songVersion) => Differs(block) && Word.IsNew(block, songVersion);

    /// <summary>Whether an instrument asks itself in which bars it plays, so that only a glide could sound in a gap.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for a bass, a gm, a midi-render and a piano.</returns>
    public static bool OnlyGlides(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return GlidedOn.Contains(block.Type);
    }

    /// <summary>Whether a block gives its notes to other blocks, so that a gap is silent for all of them.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for a midi-clip, a transpose and the other note blocks; a <c>midi</c> and a tracker have never given a note in a gap.</returns>
    public static bool Gives(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return GaveOn.Contains(block.Type);
    }

    /// <summary>
    /// The notes of a clip as a note pipeline reads them (<c>a.notes |&gt; merge(b.notes)</c>), without those of the gaps of that clip. A note that is held over a gap stops at its first
    /// bar and begins again behind it, and the first note behind it is struck, not glided to. Counted in the meter of the current scope (<see cref="NotePipeline.UseMeter(ClipBars)"/>).
    /// </summary>
    /// <param name="value">The notes.</param>
    /// <param name="bars">The bars of the gaps (<see cref="GapBars"/>).</param>
    /// <returns>The notes that are given.</returns>
    internal static PipeValue Without(PipeValue value, IReadOnlyList<int> bars)
    {
        (long From, long To)[] gaps = [.. bars.Select(bar => (NotePipeline.BarStart(bar), NotePipeline.BarStart(bar + 1)))];
        List<PipeNote> given = [];
        foreach (PipeNote note in value.Events)
        {
            long at = note.At, end = note.At + note.Len;
            foreach ((long from, long to) in gaps)
            {
                if (to <= at || from >= end) continue;
                if (from > at) given.Add(note with { At = at, Len = from - at });
                at = Math.Max(at, to);
            }

            if (at < end || note.Len == 0) given.Add(at == note.At ? note : note with { At = at, Len = Math.Max(0, end - at) });
        }

        // the first struck note of every channel behind every gap has no glide
        Dictionary<(long Gap, string Channel), long> first = [];
        (long, string)? Behind(PipeNote note) =>
            !note.Ext.Contains(";slide=1", StringComparison.Ordinal) && gaps.LastOrDefault(g => g.To <= note.At) is { To: > 0 } gap
                ? (gap.To, note.Tail.Split(':').ElementAtOrDefault(1) ?? string.Empty) : null;
        foreach (PipeNote note in given)
        {
            if (Behind(note) is { } place && (!first.TryGetValue(place, out long known) || note.At < known)) first[place] = note.At;
        }

        List<PipeNote> struck = [.. given.Select(n => Behind(n) is { } place && first[place] == n.At ? n with { Ext = Port().Replace(n.Ext, string.Empty) } : n)];
        return new PipeValue { Events = Untied(struck, gaps), Span = value.Span };
    }

    /// <summary>The tie a piece of a held note belongs to.</summary>
    /// <param name="note">The piece.</param>
    /// <returns>The number, or null for a note of its own.</returns>
    internal static int? TieOf(PipeNote note)
    {
        string? text = Tie().Match(note.Ext) is { Success: true } mark ? mark.Groups[1].Value : note.Tail.Split(':').ElementAtOrDefault(4);
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int tie) ? tie : null;
    }

    /// <summary>The channel of a piece.</summary>
    /// <param name="note">The piece.</param>
    /// <returns>The channel from 0, or -1 when the note says none.</returns>
    internal static int ChannelOf(PipeNote note) =>
        int.TryParse(note.Tail.Split(':').ElementAtOrDefault(1), NumberStyles.None, CultureInfo.InvariantCulture, out int channel) ? channel : -1;

    // pieces of one held note have the same tie: those behind a gap get one of their own, or they would go on with a note that has stopped
    private static List<PipeNote> Untied(List<PipeNote> notes, (long From, long To)[] gaps)
    {
        HashSet<int> used = [.. notes.Select(TieOf).OfType<int>()];
        if (used.Count == 0) return notes;
        Dictionary<int, int> begun = [];
        Dictionary<(int Tie, int Stretch), int> own = [];
        int next = 1;
        List<PipeNote> made = [];
        foreach (PipeNote note in notes.OrderBy(n => n.At))
        {
            int stretch = gaps.Count(g => g.To <= note.At);
            if (TieOf(note) is not { } tie || (begun.TryAdd(tie, stretch) | begun[tie] == stretch))
            {
                made.Add(note);
                continue;
            }

            if (!own.TryGetValue((tie, stretch), out int fresh))
            {
                while (!used.Add(next)) next++;
                own[(tie, stretch)] = fresh = next;
            }

            string text = fresh.ToString(CultureInfo.InvariantCulture);
            made.Add(Tie().IsMatch(note.Ext) ? note with { Ext = Tie().Replace(note.Ext, ";tie=" + text) } : note with { Tail = note.Tail[..(note.Tail.LastIndexOf(':') + 1)] + text });
        }

        return made;
    }

    [GeneratedRegex(@";tie=(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex Tie();

    [GeneratedRegex(@";port=\d+", RegexOptions.CultureInvariant)]
    private static partial Regex Port();

    /// <summary>The bars that lie in a gap between the clips of a block, counted from its first clip as its notes are.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The bars from 1, in order; empty without a gap.</returns>
    public static IReadOnlyList<int> GapBars(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!HasGap(block)) return [];
        int origin = block.Parts.Min(p => p.At), bars = block.Parts.Max(p => p.At + p.Length) - origin;
        return [.. Enumerable.Range(1, bars).Where(bar => !block.Parts.Any(p => bar + origin - 1 >= p.At && bar + origin - 1 < p.At + p.Length))];
    }

    // a sequencer whose playlist begins again at every clip has never played in a gap, and a midi-clip whose notes do gives none there; only the last strum of a guitar channel rang on
    private static bool Differs(BlockNode block) =>
        HasGap(block) && !(block.Type is "sequencer" or "midi-clip" && ClipPlaces.Restarts(block) && !(block.Type == "sequencer" && MayStrum(block)));

    // whether a sequencer has a guitar channel: its text says so, or its sequence is in a file that is not read here
    private static bool MayStrum(BlockNode sequencer) =>
        sequencer.Parameters.Any(p => p.Name == "file" || (p.Name == "sequence" && GuitarWord().IsMatch(p.Value)));

    [GeneratedRegex(@"\bguitar\b", RegexOptions.CultureInvariant)]
    private static partial Regex GuitarWord();

    // whether a note may have a glide (port): the text of a block says so, or it comes from what is not seen here (a helper, the input of a module)
    private static bool MayGlide(BlockNode block, SongFacts song) =>
        block.Froms.Any(f => f.Input == "notes" && !song.Blocks.Any(b => b.Name == f.Block)) || song.Helpers.Count > 0
        || song.Blocks.Any(b => b.Parameters.Concat(b.Sections.SelectMany(s => s.All().Prepend(s)).SelectMany(s => s.Parameters)).Any(p => GlideWord().IsMatch(p.Name + " " + p.Value)));

    // whether a note may lie in a gap: a sequencer has its own; a block that gets no notes has none; one that reads a clip has those
    // of the clip, also when the clip or the connection is off now; every other one is asked no further, for its notes can come through other blocks or a file (a fire makes its own)
    private static bool MayPlayThere(BlockNode block, SongFacts song)
    {
        if (block.Type is "sequencer" or "fire") return true;
        FromLine[] feeds = [.. block.Froms.Where(f => f.Input == "notes")];
        if (feeds.Length != 1 || RangOn.Contains(block.Type)) return feeds.Length > 0;   // a strum before the gap is enough
        return song.Blocks.FirstOrDefault(b => b.Name == feeds[0].Block) is not { Type: "midi-clip" } clip || MayLieIn(block, clip, song) || MayGlide(block, song);
    }

    // whether the last strum of a guitar rang through a gap of what gives its chords, once the givers have their own words: one that keeps its notes there has no silent bar. A module may
    // get its chords from the song around it, which is not seen here.
    private static bool RingsOverGivers(BlockNode guitar, SongFacts song)
    {
        if (song.WritesText && guitar.Froms.Any(f => f.Input == "notes" && !song.Blocks.Any(b => b.Name == f.Block))) return true;
        BlockNode[] carried = [.. song.Blocks.Select(b => Gives(b) && AmpleVersions.OfBlock(b, song.Version) < SilentFrom ? Word.KeepLegacy(b, song) : b)];
        return NoteGaps.SilentBars(carried, SilentFrom, guitar).Count > 0;
    }

    // whether a midi-clip has a note in a gap of a block, itself or the one that reads it: not when its notes are read and lie elsewhere.
    // A melody note of ample 3 stops at its bar line, so none is held into one. With none in the gap, a glide on the first note behind it is still heard (MayGlide); a tie there is not:
    // a piece goes on only with one that ends where it begins.
    private static bool MayLieIn(BlockNode block, BlockNode clip, SongFacts song) =>
        ClipSilence.BarsWithNotes(clip, song.Bars?.Invoke(clip) ?? ClipBars.Of(song.BeatsPerBar), SilentFrom - 1) is not { } bars || GapBars(block).Any(bars.Contains);
}
