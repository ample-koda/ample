using System.Globalization;
using System.Text.Json.Nodes;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// What an assistant needs to write notes as a formula and know that nothing changed: the notes of a clip, of a sequencer channel, of a tracker or of a pipeline in one form, compared,
/// and rhythm that repeats with values that cycle. One rule for the web's assistant and the Studio's. Reads only.
/// </summary>
public static class NoteTools
{
    private sealed record NotesSubject(List<SemNote> Notes, int Characters, string Label);

    // the quarters of a bar in which a sequencer counts its rows (SequencerMeter)
    private static decimal RowBeats(AmpleDocument doc, BlockNode sequencer)
    {
        (long quarters, long over) = SequencerMeter.BarOf(sequencer, AmpleVersions.Of(doc), SongPlaces.BeatsOf(doc.Project, sequencer));
        return (decimal)quarters / over;
    }

    // the tempo where the block starts (of the song when it is no block of it)
    private static string TempoText(AmpleDocument doc, BlockNode? block) =>
        (block is null ? SongPlaces.TempoAt(doc.Project, 1) : SongPlaces.TempoOf(doc.Project, block)).ToString("0.###", CultureInfo.InvariantCulture);

    private static string Param(BlockNode block, string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;

    private static NotePipeline.SourceInfo ClipSource(AmpleDocument doc, string name, string tempo)
    {
        BlockNode? clip = doc.Blocks.FirstOrDefault(b => b.Name == name && b.Type == "midi-clip");
        if (clip is null) return new NotePipeline.SourceInfo(null, null, $"'{name}' is not a midi-clip of the song");
        string text = Param(clip, "notes");
        if (text.Length == 0) return new NotePipeline.SourceInfo(null, null, $"'{name}' has no notes text");
        if (int.TryParse(Param(clip, "ppq"), NumberStyles.None, CultureInfo.InvariantCulture, out int ppq)
            && ppq != 1_000_000) return new NotePipeline.SourceInfo(null, null,
            $"'{name}' is written in ticks (ppq {ppq}): compare it by block instead of using it in a pipeline");
        PipeResult result = NotePipeline.Evaluate(text, new NotePipeline.Context { Tempo = tempo });
        // what a pipeline reads of a clip is what is heard: not the bars that it hides
        if (ClipWindow.Hidden(clip) is > 0 and int hidden && result.Notes is { } made)
            result = NotePipeline.Evaluate(ClipWindow.Seen(made, hidden, ClipBars.Of(doc.Project, clip)), new NotePipeline.Context { Tempo = tempo });
        return result.Value is null ? new NotePipeline.SourceInfo(null, null,
            result.Errors.FirstOrDefault()?.Message ?? "the notes cannot be worked out") : new NotePipeline.SourceInfo(result.Value,
            "clip:" + name, null);
    }

    private static NotesSubject SubjectOf(AmpleDocument doc, BuildFiles files, string block, string channel, string expression)
    {
        BlockNode? subject = doc.Blocks.FirstOrDefault(b => b.Name == block);
        string tempo = TempoText(doc, subject);
        if (expression.Length > 0)
        {
            PipeResult result = NotePipeline.Evaluate(expression, new NotePipeline.Context
            {
                Tempo = tempo,
                BeatsPerBar = (decimal)(subject is null ? SongPlaces.BeatsIn(doc.Project, 1) : SongPlaces.BeatsOf(doc.Project, subject)),
                AmpleVersion = AmpleVersions.Of(doc),
                Limit = NotePipeline.DefaultBuildLimit,
                Source = name => ClipSource(doc, name, tempo),
                Helpers = doc.HelperTable
            });
            if (result.Notes is null) throw new AmpleException("AMP5458",
                "The expression has an error: " + (result.Errors.FirstOrDefault()?.Message ?? "it gave no "
                + "notes") + (result.Errors.FirstOrDefault() is { } first ? $" (at {first.Start}-{first.End})" : string.Empty));
            return NoteSemantics.TryRead(result.Notes, 1_000_000, 0, out List<SemNote> got) ? new NotesSubject(got, expression.Length,
                "the expression") : throw new AmpleException("AMP5458", "The expression gave notes that cannot be read.");
        }

        BlockNode node = doc.Blocks.FirstOrDefault(b => b.Name == block) ?? throw new AmpleException("AMP5458", $"There is no block '{block}' in the song (check the names with ample_song).");
        if (node.Type == "midi-clip")
        {
            string text = Param(node, "notes");
            if (text.Length == 0) throw new AmpleException("AMP5458", $"'{block}' has no notes text (it plays chords or a melody): read it with ample_block, or write it as notes first.");
            int ppq = int.TryParse(Param(node, "ppq"), NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) && parsed is >= 1 and <= 1_000_000 ? parsed : 1_000_000;
            return NoteSemantics.TryRead(text, ppq, 0, out List<SemNote> notes) ? new NotesSubject(notes, text.Length, block)
                : throw new AmpleException("AMP5458", $"The notes of '{block}' cannot be read.");
        }

        if (node.Type == "sequencer")
        {
            if (channel.Length == 0) throw new AmpleException("AMP5458",
                $"'{block}' is a sequencer: give channel=<name> (the channels are: "
                + $"{string.Join(", ", SequenceOf(node, files).Channels.Select(c => c.Name))}).");
            SequenceFile seq = SequenceOf(node, files);
            if (!SequenceRows.TryChannelNotes(seq, channel, tempo, RowBeats(doc, node), out List<SemNote> notes, out string error)) throw new AmpleException("AMP5458", error + ".");
            int chars = seq.Patterns.Sum(p => seq.RowsOf(p).GetValueOrDefault(channel, string.Empty).Length);
            return new NotesSubject(notes, chars, $"{block}/{channel}");
        }

        if (node.Type == "tracker")
        {
            List<SemNote> played = TrackerNoteList.Of(doc, node, files, channel, CancellationToken.None);
            return new NotesSubject(played, played.Sum(n => n.Text().Length + 1), channel.Length == 0 ? block : $"{block}/{channel}");
        }

        throw new AmpleException("AMP5458", $"'{block}' is a {node.Type}: only a midi-clip, a sequencer channel or a tracker has notes to compare.");
    }

    /// <summary>The channels of a sequencer.</summary>
    /// <param name="sequencer">The block.</param>
    /// <param name="files">The files it reads.</param>
    /// <returns>Their names.</returns>
    public static IReadOnlyList<string> ChannelsOf(BlockNode sequencer, BuildFiles files)
    {
        ArgumentNullException.ThrowIfNull(sequencer);
        ArgumentNullException.ThrowIfNull(files);
        return [.. SequenceOf(sequencer, files).Channels.Select(c => c.Name)];
    }

    /// <summary>The notes of a channel of a sequencer from bar 1, in the bars of the song's meter.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="sequencer">The block.</param>
    /// <param name="files">The files it reads.</param>
    /// <param name="channel">The channel.</param>
    /// <returns>The notes in millionths of a quarter note; the pieces of a note over a bar line are one note.</returns>
    /// <exception cref="AmpleException">AMP5458: there is no such channel, or its rows cannot be read.</exception>
    public static IReadOnlyList<PipeNote> ChannelNotes(AmpleDocument doc, BlockNode sequencer, BuildFiles files, string channel)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(sequencer);
        ArgumentNullException.ThrowIfNull(files);
        decimal beats = RowBeats(doc, sequencer);
        if (!SequenceRows.TryChannelPieces(SequenceOf(sequencer, files), channel, TempoText(doc, sequencer), beats, out List<StructuredMidiNote> pieces, out string error))
        {
            throw new AmpleException("AMP5458", error + ".");
        }

        static long Micro(long ticks, int ppq) => ((ticks * NotePipeline.Beat) + (ppq / 2)) / ppq;
        List<PipeNote> all = [];
        Dictionary<(int Tie, int Pitch, int Channel), int> open = [];
        foreach (StructuredMidiNote n in pieces.OrderBy(n => n.Bar).ThenBy(n => (decimal)n.BeatTicks / n.TicksPerQuarter).ThenBy(n => n.Pitch))
        {
            long at = (long)((n.Bar - 1) * beats * NotePipeline.Beat) + Micro(n.BeatTicks, n.TicksPerQuarter), length = Math.Max(1, Micro(n.LengthTicks, n.TicksPerQuarter));
            if (n.TieId >= 0 && open.TryGetValue((n.TieId, n.Pitch, n.Channel), out int before) && Math.Abs(all[before].At + all[before].Len - at) <= 2)
            {
                all[before] = all[before] with { Len = at + length - all[before].At };
                continue;
            }

            if (n.TieId >= 0) open[(n.TieId, n.Pitch, n.Channel)] = all.Count;
            all.Add(new PipeNote(at, length, n.Pitch, n.Velocity, string.Empty, string.Empty));
        }

        return all;
    }

    private static SequenceFile SequenceOf(BlockNode sequencer, BuildFiles files)
    {
        string embedded = sequencer.Parameters.FirstOrDefault(p => p.Name == "sequence")?.Value ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(embedded)) return SequenceFile.Parse(embedded);
        string file = Param(sequencer, "file");
        if (file.Length == 0) throw new AmpleException("AMP5458", $"'{sequencer.Name}' has no sequence (no file and no sequence in the song).");
        return SequenceFile.Parse(files.ReadText(file) ?? throw new AmpleException("AMP5458", $"The sequence file '{file}' is not in the proposal."));
    }

    private static JsonObject Describe(NotesSubject subject)
    {
        long end = subject.Notes.Count == 0 ? 0 : subject.Notes.Max(n => n.Start + n.Length);
        return new JsonObject
        {
            ["label"] = subject.Label,
            ["notes"] = subject.Notes.Count,
            ["bars"] = (int)((end + NotePipeline.Bar - 1) / NotePipeline.Bar),
            ["characters"] = subject.Characters,
            ["signature"] = NoteSemantics.Signature(subject.Notes),
            ["first"] = new JsonArray([.. subject.Notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch).Take(8).Select(n => (JsonNode)n.Text())]),
        };
    }

    /// <summary>The notes of a clip, a sequencer channel or an expression, and when a second one is given: whether they are the same (every note, length and setting).</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="rel">Its path, for the answer.</param>
    /// <param name="files">The files of the proposal.</param>
    /// <param name="S">An argument of the call.</param>
    public static JsonObject Resolve(AmpleDocument doc, string rel, BuildFiles files, Func<string, string> S)
    {
        NotesSubject first = SubjectOf(doc, files, S("block"), S("channel"), S("expression"));
        JsonObject result = new() { ["path"] = rel, ["a"] = Describe(first) };
        if (S("compare_block").Length > 0 || S("compare_expression").Length > 0)
        {
            NotesSubject second = SubjectOf(doc, files, S("compare_block"), S("compare_channel"), S("compare_expression"));
            NoteComparison comparison = NoteSemantics.Compare(first.Notes, second.Notes, 12);
            result["b"] = Describe(second);
            result["compare"] = new JsonObject
            {
                ["same"] = comparison.Equal,
                ["missingInB"] = comparison.Missing,
                ["extraInB"] = comparison.Extra,
                ["changed"] = comparison.Changed,
                ["differences"] = new JsonArray([.. comparison.Differences.Select(d => (JsonNode)d)]),
            };
            result["note"] = comparison.Equal ? "Every note, length and setting is the same (within 2 micro-beats): replacing a by b "
                + "changes nothing you can hear." : "They are not the same: do not replace a by b until the differences are gone.";
        }

        return result;
    }

    private static JsonObject Candidate(PatternCandidate c, int original) => new()
    {
        ["expression"] = c.Expression,
        ["characters"] = c.Length,
        ["originalCharacters"] = original,
        ["savedPercent"] = original == 0 ? 0 : Math.Max(0, 100 - (c.Length * 100 / original)),
        ["verified"] = c.Verified,
        ["what"] = c.Description,
        ["differences"] = new JsonArray([.. (c.Comparison?.Differences ?? []).Take(5).Select(d => (JsonNode)d)]),
    };

    /// <summary>Looks for a shorter way to write the notes of a clip or a sequencer channel: a rhythm that repeats with pitches,
    /// velocities and other settings that cycle. Every candidate was evaluated and compared with the original.</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="rel">Its path, for the answer.</param>
    /// <param name="files">The files of the proposal.</param>
    /// <param name="S">An argument of the call.</param>
    public static JsonObject Patterns(AmpleDocument doc, string rel, BuildFiles files, Func<string, string> S)
    {
        string block = S("block"), channel = S("channel"), tempo = TempoText(doc, doc.Blocks.FirstOrDefault(b => b.Name == S("block")));
        BlockNode node = doc.Blocks.FirstOrDefault(b => b.Name == block) ?? throw new AmpleException("AMP5458", $"There is no block '{block}' in the song (check the names with ample_song).");
        JsonObject result = new() { ["path"] = rel, ["block"] = block };
        if (node.Type == "sequencer")
        {
            SequenceFile seq = SequenceOf(node, files);
            string[] channels = channel.Length > 0 ? [channel] : [.. seq.Channels.Select(c => c.Name)];
            JsonArray perChannel = [];
            List<(string Name, List<SemNote> Notes)> read = [];
            foreach (string name in channels)
            {
                if (!SequenceRows.TryChannelNotes(seq, name, tempo, RowBeats(doc, node), out List<SemNote> all, out string error))
                {
                    perChannel.Add(new JsonObject { ["channel"] = name, ["error"] = error });
                    continue;
                }

                read.Add((name, all));
                JsonObject entry = new() { ["channel"] = name, ["notes"] = all.Count };
                // each pattern row that is long enough: a formula row that gives the very same notes (only a row of this pattern, bar 1 is its first bar)
                JsonArray rows = [];
                foreach (SeqPattern pattern in seq.Patterns)
                {
                    string row = seq.RowsOf(pattern).GetValueOrDefault(name, string.Empty);
                    if (row.Length < 80 || SequenceRows.IsFormula(row)) continue;
                    int ppq = int.TryParse(seq.Channels.First(c => c.Name == name).Get("ppq"), NumberStyles.None,
                        CultureInfo.InvariantCulture, out int parsed) && parsed is >= 1 and <= 1_000_000 ? parsed : 1_000_000;
                    if (!NoteSemantics.TryRead(row, ppq, 0, out List<SemNote> one) || one.Count < 8) continue;
                    PatternCandidate? best = NotePatterns.Find(one, tempo, row.Length).FirstOrDefault(c => c.Verified && c.Length < row.Length);
                    if (best is null) continue;
                    JsonObject c = Candidate(best, row.Length);
                    c["pattern"] = pattern.Name;
                    c["row"] = "= " + best.Expression;
                    rows.Add(c);
                }

                entry["patternRows"] = rows;
                perChannel.Add(entry);
            }

            // channels that play the very same notes: one source can feed both
            JsonArray same = [];
            for (int i = 0; i < read.Count; i++)
            {
                for (int j = i + 1; j < read.Count; j++)
                {
                    if (read[i].Notes.Count >= 4 && read[i].Notes.Count == read[j].Notes.Count && NoteSemantics.Compare(read[i].Notes,
                        read[j].Notes, 1).Equal) same.Add($"{read[i].Name} and {read[j].Name} play exactly the same notes");
                }
            }

            result["channels"] = perChannel;
            result["identicalChannels"] = same;
            result["how"] = "Per pattern row: ample_edit op=sequence_row (a sequence kept in the song) or edit the .ampleseq file with "
                + "the row text from \"row\" (a formula row starts with =). The whole channel as one expression: ample_resolve_notes with "
                + "expression=<it> compare_block=" + block + " compare_channel=<channel> proves it.";
            if (channel.Length > 0 && read.Count == 1)
            {
                List<SemNote> notes = read[0].Notes;
                int chars = seq.Patterns.Sum(p => seq.RowsOf(p).GetValueOrDefault(channels[0], string.Empty).Length);
                result["wholeChannel"] = new JsonArray([.. NotePatterns.Find(notes, tempo, chars).Take(3).Select(c => (JsonNode)Candidate(c, chars))]);
            }

            return result;
        }

        if (node.Type == "tracker")
        {
            JsonArray perChannel = [];
            foreach (string name in channel.Length > 0 ? [channel] : TrackerNoteList.Channels(node, files, CancellationToken.None).Select(c => c.Split(' ')[0]))
            {
                List<SemNote> played = TrackerNoteList.Of(doc, node, files, name, CancellationToken.None);
                if (played.Count == 0) continue;
                int written = played.Sum(n => n.Text().Length + 1);
                perChannel.Add(new JsonObject
                {
                    ["channel"] = name,
                    ["notes"] = played.Count,
                    ["candidates"] = new JsonArray([.. NotePatterns.Find(played, tempo, written).Where(c => c.Verified).Take(2).Select(c => (JsonNode)Candidate(c, written))]),
                });
            }

            result["channels"] = perChannel;
            result["how"] = "These are the notes the module plays on each channel. "
                + "In a tracker text a verified candidate goes in a line fill pattern <n> channel <c> rows <a>..<b> instrument <i> = <expression> "
                + "(ample_docs name=language/21-tracker-text); a module file has to be made a text first. "
                + "ample_resolve_notes with expression=<it> compare_block=" + block + " compare_channel=<channel> proves it.";
            return result;
        }

        NotesSubject subject = SubjectOf(doc, files, block, channel, string.Empty);
        IReadOnlyList<PatternCandidate> found = NotePatterns.Find(subject.Notes, tempo, subject.Characters);
        result["notes"] = subject.Notes.Count;
        result["characters"] = subject.Characters;
        result["candidates"] = new JsonArray([.. found.Select(c => (JsonNode)Candidate(c, subject.Characters))]);
        result["how"] = found.Any(c => c.Verified)
            ? "Replace the notes of the clip by the first verified candidate: ample_edit op=set_param block=" + block + " name=notes "
                + "value=<expression>. It was evaluated and compared with the original: every note, length and setting is the same."
            : "No shorter expression was found that gives exactly the same notes (rhythm cycles with cycling values only): keep the notes "
                + "as they are, or look for structure that needs a helper (a sequence that rises by a constant step, a motif transposed "
                + "per bar: ample_docs name=language/14-helpers-types-and-dynamic).";
        return result;
    }
}
