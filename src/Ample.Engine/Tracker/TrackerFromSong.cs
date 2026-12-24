using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>Notes of the song as lines for a pattern.</summary>
/// <param name="Lines">The fill lines, one per channel that is used.</param>
/// <param name="Channels">The channels they go to, in the order of the lines.</param>
/// <param name="Behind">How many notes begin behind the last row.</param>
/// <param name="NoChannel">How many notes sound together with others while no channel is free for them.</param>
/// <param name="Problem">Why there are no lines, or null.</param>
public sealed record TrackerFillPlan(IReadOnlyList<string> Lines, IReadOnlyList<int> Channels, int Behind, int NoChannel, string? Problem = null)
{
    /// <summary>What a person should know about notes that did not come along, or an empty text.</summary>
    /// <returns>One or two sentences.</returns>
    public string Said()
    {
        List<string> all = [];
        if (Behind > 0) all.Add(Behind == 1 ? "One note begins behind the last row." : $"{TrackerFromSong.N(Behind)} notes begin behind the last row.");
        if (NoChannel > 0) all.Add(NoChannel == 1 ? "One note has no free channel." : $"{TrackerFromSong.N(NoChannel)} notes have no free channel.");
        return string.Join(' ', all);
    }
}

/// <summary>From the song to a module: the notes of a clip, of a channel of a sequencer or of another tracker as rows of a pattern. A channel plays one note at a time, so notes
/// that sound together go to channels next to each other. Nothing here writes.</summary>
public static class TrackerFromSong
{
    private const int MostBars = 512;
    private const long Beat = NotePipeline.Beat;

    /// <summary>The channels of a sequencer or a tracker that a person can choose from; a clip has none.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="files">The files it reads.</param>
    /// <returns>The names.</returns>
    /// <exception cref="AmpleException">The sequence or the module cannot be read.</exception>
    public static IReadOnlyList<string> Channels(AmpleDocument doc, string block, BuildFiles files)
    {
        BlockNode node = Find(doc, block);
        return node.Type switch
        {
            "sequencer" => NoteTools.ChannelsOf(node, files),
            "tracker" => TrackerNoteList.Channels(node, files, CancellationToken.None),
            _ => [],
        };
    }

    /// <summary>The notes a block plays, from its own first bar, as the build plays them.</summary>
    /// <param name="doc">The song, with its components expanded.</param>
    /// <param name="block">A midi-clip, a sequencer or a tracker.</param>
    /// <param name="channel">The channel of a sequencer (needed there) or of a tracker (empty: all).</param>
    /// <param name="files">The files it reads.</param>
    /// <param name="spec">The block types.</param>
    /// <param name="token">Cancels.</param>
    /// <returns>The notes; a note over a bar line is one note.</returns>
    /// <exception cref="AmpleException">AMP5458: the block has no such notes.</exception>
    public static async Task<IReadOnlyList<PipeNote>> NotesAsync(AmpleDocument doc, string block, string channel, BuildFiles files, SpecData spec, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(spec);
        BlockNode node = Find(doc, block);
        if (node.Type == "tracker")
        {
            return [.. TrackerNoteList.Of(doc, node, files, channel, token).OrderBy(n => n.Start).Select(n => new PipeNote(n.Start, n.Length, n.Pitch, n.Velocity, string.Empty, string.Empty))];
        }

        if (node.Type == "sequencer") return NoteTools.ChannelNotes(doc, node, files, channel);
        if (node.Type != "midi-clip") throw new AmpleException("AMP5458", $"'{block}' is a {node.Type}: only a midi-clip, a sequencer channel or a tracker has notes to send.");
        doc = AmpleVersions.ForBuild(doc);
        node = Find(doc, block);
        int bars = Math.Clamp(BuildEngine.EffectiveBars(node, doc, files, spec), 1, MostBars);
        (int rate, int bar) = BuildEngine.Clock(doc);
        double quarters = doc.Project?.BeatsPerBar ?? 4.0;
        RenderRequest request = new(
            node, spec.Templates["midi-clip"], rate, bar, 1, bars, new HashSet<int>(Enumerable.Range(1, bars)), new Dictionary<string, byte[]>(), 0, files.ProjectRoot)
        {
            BeatsPerBar = quarters,
            AmpleVersion = AmpleVersions.Of(doc),
        };
        SongClock clock = BuildEngine.SongClockOf(doc, node);
        if (!clock.IsConstant)
        {
            request = request with { BeatsPerBar = 0, ExactSamplesPerBar = 0, Span = new SongSpan(clock, bars, request.ActiveBars, new Dictionary<string, byte[]>()) };
        }

        IReadOnlyList<RenderOutput> made = await BuiltInRenderers.All.Single(r => r.BlockType == "midi-clip").RenderAsync(request, token).ConfigureAwait(false);
        return Read(made.Single(o => o.Role == "notes").Data, clock.IsConstant ? ClipBars.Of(quarters) : clock.ClipBars());
    }

    /// <summary>Reads the notes output of a block.</summary>
    /// <param name="json">The output.</param>
    /// <param name="beatsPerBar">The quarter notes in a bar.</param>
    /// <returns>The notes in millionths of a quarter note from bar 1.</returns>
    public static IReadOnlyList<PipeNote> Read(byte[] json, decimal beatsPerBar) => Read(json, ClipBars.Of((double)beatsPerBar));

    /// <summary>Reads the notes output of a block whose bars need not be of one length.</summary>
    /// <param name="json">The output.</param>
    /// <param name="bars">The bars of the block.</param>
    /// <returns>The notes in millionths of a quarter note from bar 1.</returns>
    public static IReadOnlyList<PipeNote> Read(byte[] json, ClipBars bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        using JsonDocument text = JsonDocument.Parse(json);
        List<(PipeNote Note, bool Tied)> pieces = [];
        foreach (JsonElement n in text.RootElement.GetProperty("notes").EnumerateArray())
        {
            int bar = n.GetProperty("bar").GetInt32();
            decimal at = (bars.Start(bar) / 1_000_000m) + (n.TryGetProperty("beat", out JsonElement b) ? b.GetDecimal() : 0);
            decimal length = n.TryGetProperty("beats", out JsonElement l) ? l.GetDecimal() : (decimal)bars.Beats(bar);
            int velocity = n.TryGetProperty("velocity", out JsonElement v) ? Math.Clamp(v.GetInt32(), 1, 127) : 96;
            bool tied = n.TryGetProperty("tie", out JsonElement t) && t.ValueKind == JsonValueKind.True;
            pieces.Add((new PipeNote(Micro(at), Math.Max(1, Micro(length)), n.GetProperty("pitch").GetInt32(), velocity, string.Empty, string.Empty), tied));
        }

        return Join(pieces);
    }

    /// <summary>Makes one note of the pieces that a bar line cut.</summary>
    /// <param name="pieces">The pieces, and whether each one goes on with a note before it.</param>
    /// <returns>The notes by time.</returns>
    public static IReadOnlyList<PipeNote> Join(IEnumerable<(PipeNote Note, bool Tied)> pieces)
    {
        const long near = 64;   // a sixteen-thousandth of a quarter note: what rounding of the halves can leave between two pieces
        List<PipeNote> all = [];
        Dictionary<int, int> last = [];
        foreach ((PipeNote note, bool tied) in pieces.OrderBy(p => p.Note.At).ThenBy(p => p.Note.Pitch))
        {
            if (tied && last.TryGetValue(note.Pitch, out int at) && Math.Abs(all[at].At + all[at].Len - note.At) <= near)
            {
                all[at] = all[at] with { Len = note.At + note.Len - all[at].At };
                continue;
            }

            last[note.Pitch] = all.Count;
            all.Add(note);
        }

        return all;
    }

    /// <summary>Deals notes out over voices that each play one note at a time: a note goes to the first voice that is free, the highest of a chord first.</summary>
    /// <param name="notes">The notes.</param>
    /// <returns>The voices.</returns>
    public static IReadOnlyList<IReadOnlyList<PipeNote>> Voices(IEnumerable<PipeNote> notes)
    {
        List<List<PipeNote>> voices = [];
        foreach (PipeNote note in notes.OrderBy(n => n.At).ThenByDescending(n => n.Pitch))
        {
            List<PipeNote>? free = voices.FirstOrDefault(v => v[^1].At + v[^1].Len <= note.At);
            if (free is null) voices.Add(free = []);
            free.Add(note);
        }

        return voices;
    }

    /// <summary>The fill lines that put notes in a pattern.</summary>
    /// <param name="module">The module.</param>
    /// <param name="notes">The notes; the first bar of the block begins on the row.</param>
    /// <param name="pattern">The pattern, from 0.</param>
    /// <param name="channel">The channel of the first voice, from 1.</param>
    /// <param name="row">The first row.</param>
    /// <param name="instrument">The instrument that plays them, from 1.</param>
    /// <param name="beatsPerBar">The quarter notes in a bar, as the text that gets the lines counts them.</param>
    /// <returns>The lines and what does not come along.</returns>
    public static TrackerFillPlan Fill(TrackerModule module, IReadOnlyList<PipeNote> notes, int pattern, int channel, int row, int instrument, decimal beatsPerBar) =>
        Fill(module, notes, pattern, channel, row, instrument, ClipBars.Of((double)beatsPerBar));

    /// <summary>The fill lines that put notes in a pattern, in a song whose meter changes.</summary>
    /// <param name="module">The module.</param>
    /// <param name="notes">The notes; the first bar of the block begins on the row.</param>
    /// <param name="pattern">The pattern, from 0.</param>
    /// <param name="channel">The channel of the first voice, from 1.</param>
    /// <param name="row">The first row.</param>
    /// <param name="instrument">The instrument that plays them, from 1.</param>
    /// <param name="bars">The bars of the block that gets the lines.</param>
    /// <returns>The lines and what does not come along.</returns>
    public static TrackerFillPlan Fill(TrackerModule module, IReadOnlyList<PipeNote> notes, int pattern, int channel, int row, int instrument, ClipBars bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(notes);
        if (pattern < 0 || pattern >= module.Patterns.Length || !module.Patterns[pattern].Exists) return Refused($"There is no pattern {N(pattern)}.");
        TrackerPattern to = module.Patterns[pattern];
        if (channel < 1 || channel > to.Channels) return Refused($"There is no channel {N(channel)}: the module has {N(to.Channels)}.");
        if (row < 0 || row >= to.Rows) return Refused($"Pattern {N(pattern)} has rows 0 to {N(to.Rows - 1)}.");
        if (notes.Count == 0) return Refused("There are no notes to send.");
        int perBeat = to.RowsPerBeat > 0 ? to.RowsPerBeat : Math.Max(1, module.Profile.RowsPerBeat);
        long end = (to.Rows - row) * Beat / perBeat;
        PipeNote[] heard = [.. notes.Where(n => n.At < end).Select(n => n with { Len = Math.Min(n.Len, end - n.At), Tail = string.Empty, Ext = string.Empty })];
        if (heard.Length == 0) return Refused("Every note begins behind the last row.");
        List<int> free = [channel, .. Enumerable.Range(channel + 1, to.Channels - channel).Where(c => Empty(to, c, row))];
        List<string> lines = [];
        int without = 0, at = 0;
        foreach (IReadOnlyList<PipeNote> voice in Voices(heard))
        {
            if (at >= free.Count)
            {
                without += voice.Count;
                continue;
            }

            string text;
            using (NotePipeline.UseMeter(bars)) text = NotePipeline.WriteNotes(voice);
            lines.Add($"fill pattern {N(pattern)} channel {N(free[at++])} rows {N(row)}..{N(to.Rows - 1)} instrument {N(instrument)} = \"{text}\"");
        }

        return new TrackerFillPlan(lines, [.. free.Take(at)], notes.Count - heard.Length, without);
    }

    internal static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static bool Empty(TrackerPattern pattern, int channel, int row)
    {
        for (int r = row; r < pattern.Rows; r++) if (!pattern.Cells[(r * pattern.Channels) + channel - 1].IsEmpty) return false;
        return true;
    }

    private static long Micro(decimal beats) => (long)Math.Round(beats * Beat, MidpointRounding.AwayFromZero);

    private static BlockNode Find(AmpleDocument doc, string block)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return doc.Blocks.FirstOrDefault(b => b.Name == block) ?? throw new AmpleException("AMP5458", $"There is no block '{block}' in the song.");
    }

    private static TrackerFillPlan Refused(string problem) => new([], [], 0, 0, problem);
}
