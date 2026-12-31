using System.Globalization;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Engine.Midi;

/// <summary>A regenerated MIDI file and explicit limits found while exporting an edited module.</summary>
public sealed record MidiModuleExport(byte[] Bytes, IReadOnlyList<string> Warnings);

/// <summary>Rebuilds editable MIDI note clips while retaining the other source events recorded by the importer.</summary>
public static class MidiModuleExporter
{
    private const int MaximumModuleCharacters = 64 * 1024 * 1024;
    private sealed record ExportNote(long Start, long End, int Pitch, int Velocity, int Channel, int Bank, int Program, int TieId, int Pan, int Fine, int Rel, int Cut, int Slide, int Port,
        int Timbre = 50, int Pressure = 0, string Curves = "");
    private sealed record SlideRamp(long Start, long End, int Pitch, int FromPitch, int Channel, int Velocity, long BaseEnd, long ParentStart, int ParentPitch);

    /// <summary>Regenerates an SMF from a generated module's current midi-clip text and retained source-event comments.</summary>
    public static MidiModuleExport Export(string text, SpecData spec)
    {
        if (text.Length > MaximumModuleCharacters) throw new AmpleException("AMP5504", "The MIDI module exceeds its export text limit.");
        ModuleDefinition definition = ModuleDefinition.Parse(text);
        if (definition.Problems.Count > 0) throw new AmpleException("AMP5504", "The MIDI module declaration is invalid.");
        // the bar of the module is the meter it was imported with (meter=3/4 in the retained source facts; 4/4 without it): the notes are checked and placed in bars of that length
        System.Text.RegularExpressions.Match meterFact = System.Text.RegularExpressions.Regex.Match(text.Replace("\r\n", "\n", StringComparison.Ordinal), @"^# midi-source [^\n]*? meter=(\d+)/(\d+)", System.Text.RegularExpressions.RegexOptions.Multiline);
        // a meter of more digits than an int holds is no meter: the default 4/4 is used (the retained source facts come from a file of the project)
        int meterNumerator = 4, meterDenominator = 4;
        if (meterFact.Success
            && int.TryParse(meterFact.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int factNumerator)
            && int.TryParse(meterFact.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int factDenominator))
        {
            (meterNumerator, meterDenominator) = (factNumerator, factDenominator);
        }

        if (meterNumerator is < 1 or > 16 || meterDenominator is not (2 or 4 or 8 or 16)) (meterNumerator, meterDenominator) = (4, 4);
        string meter = meterNumerator.ToString(CultureInfo.InvariantCulture) + "/" + meterDenominator.ToString(CultureInfo.InvariantCulture);
        AmpleDocument document = Parser.Parse("composition \"midi-export\" { " + AmpleVersions.Stated + "  tempo 100  meter " + meter + "  master-seed 1 }\n" + definition.Body, spec);
        if (document.Diagnostics.Any(d => d.Severity == Severity.Error)) throw new AmpleException("AMP5504", "The MIDI module contains language errors.");

        string? header = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').FirstOrDefault(line => line.StartsWith("# midi-source ", StringComparison.Ordinal));
        if (header is null) throw new AmpleException("AMP5504", "The module does not contain retained MIDI source facts.");
        Dictionary<string, string> facts = ParseFields(header[14..]);
        if (!facts.TryGetValue("format", out string? formatText) || !int.TryParse(formatText, NumberStyles.None, CultureInfo.InvariantCulture, out int format) || format is not (0 or 1) ||
            !facts.TryGetValue("ppq", out string? ppqText) || !int.TryParse(ppqText, NumberStyles.None, CultureInfo.InvariantCulture, out int ppq) || ppq is < 1 or > 0x7FFF)
            throw new AmpleException("AMP5504", "The module's retained MIDI format or PPQ is invalid.");

        Dictionary<int, List<SmfEvent>> retained = [];
        foreach (string line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            string trimmed = line.Trim();
            if (!trimmed.StartsWith("# source-event ", StringComparison.Ordinal)) continue;
            Dictionary<string, string> fields = ParseFields(trimmed[15..]);
            if (!TryInt(fields, "track", out int track) || track is < 0 or >= 256 || !TryLong(fields, "tick", out long tick) || tick < 0 ||
                !fields.TryGetValue("kind", out string? kindText) || !Enum.TryParse(kindText, out SmfEventKind kind) ||
                !TryInt(fields, "channel", out int channel) || channel is < 0 or > 15 || !TryInt(fields, "data1", out int data1) || data1 < 0 || data1 > (kind == SmfEventKind.SystemExclusive ? 255 : 127) ||
                !TryInt(fields, "data2", out int data2) || data2 is < 0 or > 127 || !fields.TryGetValue("meta", out string? metaText) ||
                !fields.TryGetValue("payload", out string? payloadText)) throw new AmpleException("AMP5504", "A retained MIDI source-event record is malformed.");
            byte? meta = metaText == "none" ? null : byte.TryParse(metaText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte parsedMeta) ? parsedMeta : throw new AmpleException("AMP5504", "A retained MIDI meta type is malformed.");
            byte[] payload;
            try { payload = Convert.FromHexString(payloadText); }
            catch (FormatException) { throw new AmpleException("AMP5504", "A retained MIDI event payload is malformed."); }
            if (!retained.TryGetValue(track, out List<SmfEvent>? events)) retained[track] = events = [];
            events.Add(new SmfEvent(tick, kind, channel, data1, data2, meta, payload));
        }
        int trackCount = Math.Max(retained.Keys.DefaultIfEmpty(-1).Max() + 1, document.Blocks.Count(b => b.Type == "midi-clip"));
        if (trackCount is < 1 or > 256 || format == 0 && trackCount != 1) throw new AmpleException("AMP5504", "The edited module's track count does not match its retained MIDI format.");
        BlockNode[] clips = [.. document.Blocks.Where(b => b.Type == "midi-clip")];
        if (clips.Length != trackCount) throw new AmpleException("AMP5504", "Keep one midi-clip block for each imported MIDI track before exporting.");
        // the retained events of a track (tempo, controllers) cannot be hidden with its notes, so the two would no longer stand beside each other in the file
        if (clips.FirstOrDefault(c => ClipWindow.Hidden(c) > 0) is { } cut)
            throw new AmpleException("AMP5504", $"{cut.Name} hides bars at its start ({ClipWindow.Parameter}). Take that line away before exporting the module as MIDI.");
        List<string> warnings = [];
        List<SmfTrack> tracks = [];
        HashSet<int> occupiedChannels = [.. retained.Values.SelectMany(events => events).Where(e => e.Kind is not (SmfEventKind.Meta or SmfEventKind.SystemExclusive)).Select(e => e.Channel)];
        occupiedChannels.Add(0); // unscoped notes without retained events use channel zero
        foreach (BlockNode sourceClip in clips)
        {
            int sourcePpq = int.TryParse(sourceClip.Parameters.FirstOrDefault(p => p.Name == "ppq")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedSourcePpq) ? parsedSourcePpq : StructuredMidiNotes.MicrobeatsPerBeat;
            if (StructuredMidiNotes.TryParse(sourceClip.Parameters.FirstOrDefault(p => p.Name == "notes")?.Value ?? string.Empty, sourcePpq, out IReadOnlyList<StructuredMidiNote> channelNotes))
                occupiedChannels.UnionWith(channelNotes.Where(n => n.Channel >= 0).Select(n => n.Channel));
        }
        Dictionary<(int Track, int Channel, int Pan, int Fine, int Rel, int Cut, int Port), int> expressionChannels = [];
        // the member channels in use, over all tracks: a channel of the file is one channel whatever track its events are in
        List<(int Channel, long Start, long End)> memberUse = [];
        IReadOnlyList<IReadOnlyList<SmfEvent>> allEvents = [.. Enumerable.Range(0, trackCount).Select(t => retained.TryGetValue(t, out List<SmfEvent>? own) ? own : [])];
        for (int track = 0; track < trackCount; track++)
        {
            if (!retained.TryGetValue(track, out List<SmfEvent>? sourceEvents)) sourceEvents = [];
            HashSet<int> unmatchedNoteEvents = UnmatchedNoteEvents(sourceEvents, out bool zeroLength);
            bool unmatchedOn = unmatchedNoteEvents.Any(index => sourceEvents[index].Kind == SmfEventKind.NoteOn), unmatchedOff = unmatchedNoteEvents.Any(index => sourceEvents[index].Kind == SmfEventKind.NoteOff);
            if (unmatchedOn) warnings.Add($"track {track} has unmatched note-on events; they remain as raw source events in module export");
            if (unmatchedOff) warnings.Add($"track {track} has unmatched note-off events; they remain as raw source events in module export");
            if (zeroLength) warnings.Add($"track {track} has zero-length notes; their raw note events remain in module export");
            int channel = sourceEvents.Where(e => e.Kind is SmfEventKind.NoteOn or SmfEventKind.NoteOff).GroupBy(e => e.Channel).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).FirstOrDefault();
            BlockNode clip = clips[track];
            int clipPpq = int.TryParse(clip.Parameters.FirstOrDefault(p => p.Name == "ppq")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedPpq) ? parsedPpq : StructuredMidiNotes.MicrobeatsPerBeat;
            if (clipPpq != ppq || !StructuredMidiNotes.TryParse(clip.Parameters.FirstOrDefault(p => p.Name == "notes")?.Value ?? string.Empty, clipPpq, out IReadOnlyList<StructuredMidiNote> sourceNotes))
                throw new AmpleException("AMP5504", $"Track {track} has invalid structured note timing or PPQ.");
            if (sourceNotes.Any(n => n.Channel < 0) && sourceEvents.Where(e => e.Kind is SmfEventKind.NoteOn or SmfEventKind.NoteOff).Select(e => e.Channel).Distinct().Skip(1).Any()) warnings.Add($"track {track} had multiple channels; unscoped edited notes use dominant channel {channel}");
            List<ExportNote> merged = MergeTies(sourceNotes, ppq, channel, (long)Math.Round(4.0 * meterNumerator / meterDenominator * ppq));
            merged = [.. merged.Select(note => ApplyInstrumentEdits(document, track, note))];
            List<SlideRamp> ramps = [];
            foreach (ExportNote slide in merged.Where(n => n.Slide != 0).OrderBy(n => n.Start).ToArray())
            {
                int parent = merged.FindLastIndex(n => n.Slide == 0 && n.Channel == slide.Channel && n.Start <= slide.Start && n.End >= slide.Start);
                if (parent < 0) { warnings.Add($"track {track} has an unattached slide; it exports as an ordinary note"); continue; }
                ExportNote voice = merged[parent];
                int fromPitch = ramps.LastOrDefault(r => r.Channel == voice.Channel && r.Start >= voice.Start && r.End <= slide.Start)?.Pitch ?? voice.Pitch;
                ramps.Add(new SlideRamp(slide.Start, slide.End, slide.Pitch, fromPitch, voice.Channel, slide.Velocity, voice.End, voice.Start, voice.Pitch));
                merged[parent] = voice with { End = Math.Max(voice.End, slide.End) };
                merged.Remove(slide);
            }
            IReadOnlyList<SmfEvent> scope = MpeExpression.Scope(allEvents, format, track);
            bool sourceIsMpe = MpeExpression.IsMpe(scope);
            MpeExpression sourceExpression = new(scope, sourceIsMpe);
            // pressure as key pressure on the channel of the note: only where the track has no MPE zone and the clip asks for it
            bool keyPressure = !sourceIsMpe && clip.Parameters.FirstOrDefault(p => p.Name == "pressure_events")?.Value == "key";
            HashSet<ExportNote> retainedNotes = [];
            HashSet<ExportNote> memberNotes = [];
            bool anyMember = merged.Any(n => NeedsMember(n, keyPressure));
            for (int i = 0; i < merged.Count; i++)
            {
                ExportNote note = merged[i];
                bool glides = ramps.Any(r => r.ParentStart == note.Start && r.ParentPitch == note.Pitch && r.Channel == note.Channel);
                bool expressive = Expressive(note);
                bool expressionAlreadyRetained = !glides && ExpressionMatches(sourceEvents, note, sourceExpression, sourceIsMpe, ppq);
                if (expressionAlreadyRetained) { retainedNotes.Add(note); continue; }
                bool member = NeedsMember(note, keyPressure);
                bool isolated = glides || note.Port > 0 || member;
                if (note.Pan == 0 && note.Fine == 0 && note.Rel < 0 && note.Cut == 100 && note.Port == 0 && !glides && !member) continue;
                if (member)
                {
                    int memberChannel = Enumerable.Range(1, 14)
                        .FirstOrDefault(c => c != 9 && !occupiedChannels.Contains(c) && !memberUse.Any(u => u.Channel == c && u.Start < note.End && note.Start < u.End), -1);
                    if (memberChannel < 0) throw new AmpleException("AMP5504", "MIDI export needs a free member channel for each note that sounds at the same time with its own expression.");
                    memberUse.Add((memberChannel, note.Start, note.End));
                    MoveRamps(ramps, note, memberChannel);
                    merged[i] = note with { Channel = memberChannel };
                    memberNotes.Add(merged[i]);
                    continue;
                }

                var key = (track, note.Channel, note.Pan, note.Fine, note.Rel, note.Cut, note.Port);
                int expressionChannel;
                if (isolated || !expressionChannels.TryGetValue(key, out expressionChannel))
                {
                    // a channel a member note uses (in any track) is never also the channel of another expression
                    int? free = Enumerable.Range(0, 16)
                        .Where(candidate => candidate != 9 && !occupiedChannels.Contains(candidate) && !memberUse.Any(u => u.Channel == candidate))
                        .Cast<int?>().FirstOrDefault();
                    if (free is null) throw new AmpleException("AMP5504", "MIDI export needs a free channel for each distinct note expression.");
                    expressionChannel = free.Value;
                    if (!isolated) expressionChannels.Add(key, expressionChannel);
                    occupiedChannels.Add(expressionChannel);
                }
                merged[i] = note with { Channel = expressionChannel };
                MoveRamps(ramps, note, expressionChannel);
            }
            List<(long Tick, int Priority, int Order, SmfEvent Event)> ordered = [];
            int order = 0;
            for (int sourceIndex = 0; sourceIndex < sourceEvents.Count; sourceIndex++)
            {
                SmfEvent item = sourceEvents[sourceIndex];
                if ((item.Kind is SmfEventKind.NoteOn or SmfEventKind.NoteOff) && !unmatchedNoteEvents.Contains(sourceIndex)) continue;
                if (MidiSlideMarker.IsMarker(item)) continue;
                if (item.Kind == SmfEventKind.Meta && item.MetaType == 0x2F) continue;
                ordered.Add((item.Tick, 1, order++, item));
            }
            if (anyMember && !sourceIsMpe)
            {
                foreach ((int number, int value) in new[] { (101, 0), (100, 6), (6, 14), (101, 127), (100, 127) })
                    ordered.Add((0, 1, order++, new SmfEvent(0, SmfEventKind.ControlChange, 0, number, value, null, [])));
            }

            foreach (var note in merged.OrderBy(n => n.Start).ThenBy(n => n.Pitch))
            {
                ordered.Add((note.Start, 2, order++, new SmfEvent(note.Start, SmfEventKind.ControlChange, note.Channel, 0, note.Bank / 128, null, [])));
                ordered.Add((note.Start, 2, order++, new SmfEvent(note.Start, SmfEventKind.ControlChange, note.Channel, 32, note.Bank % 128, null, [])));
                ordered.Add((note.Start, 2, order++, new SmfEvent(note.Start, SmfEventKind.ProgramChange, note.Channel, note.Program, 0, null, [])));
                void Control(int number, int value) => ordered.Add((note.Start, 2, order++, new SmfEvent(note.Start, SmfEventKind.ControlChange, note.Channel, number, value, null, [])));
                // a member channel carries one note after another (in any track): reset what the note before left (pan, release, cut, fine bend)
                if (memberNotes.Contains(note)) Control(121, 0);
                if (note.Pan != 0) Control(10, (int)(64 + (long)note.Pan * (note.Pan < 0 ? 64 : 63) / 100));
                if (Expressive(note) && !retainedNotes.Contains(note))
                {
                    foreach (SmfEvent e in ExpressionEvents(note, ppq, keyPressure, NeedsMember(note, keyPressure))) ordered.Add((e.Tick, 2, order++, e));
                }

                if ((note.Fine != 0 && !note.Curves.Contains("pitchcurve=", StringComparison.Ordinal)) || ramps.Any(r => r.Channel == note.Channel && r.Start >= note.Start && r.End <= note.End))
                {
                    int range = ramps.Any(r => r.Channel == note.Channel && r.Start >= note.Start && r.End <= note.End) ? 48 : 1;
                    Control(101, 0); Control(100, 0); Control(6, range); Control(38, 0); Control(101, 127); Control(100, 127);
                    if (note.Fine != 0)
                    {
                        int bend = (int)Math.Clamp(8192 + (long)note.Fine * 8192 / (range * 100), 0, 16383);
                        ordered.Add((note.Start, 2, order++, new SmfEvent(note.Start, SmfEventKind.PitchBend, note.Channel, bend & 127, bend >> 7, null, [])));
                    }
                }
                if (note.Rel >= 0) Control(72, (int)((long)note.Rel * 127 / 5000));
                if (note.Cut != 100) { Control(71, note.Cut * 127 / 100); warnings.Add("cut is written as CC71 (resonance, sound controller 2); CC74 carries timbre"); }
                if (note.Port > 0) { Control(65, 127); Control(5, Math.Clamp(note.Port * 127 / 2000, 0, 127)); }
            }
            if (anyMember && !sourceIsMpe)
            {
                foreach (SmfEvent e in ManagerBend(clip, ppq, (long)Math.Round(4.0 * meterNumerator / meterDenominator * ppq), warnings, track)) ordered.Add((e.Tick, 2, order++, e));
            }

            foreach (SlideRamp ramp in ramps)
            {
                for (int step = 0; step <= 32; step++)
                {
                    long tick = ramp.Start + (ramp.End - ramp.Start) * step / 32;
                    long cents = (long)(ramp.FromPitch - ramp.ParentPitch) * 100 + (long)(ramp.Pitch - ramp.FromPitch) * 100 * step / 32;
                    int bend = (int)Math.Clamp(8192 + cents * 8192 / 4800, 0, 16383);
                    ordered.Add((tick, 2, order++, new SmfEvent(tick, SmfEventKind.PitchBend, ramp.Channel, bend & 127, bend >> 7, null, [])));
                }
                ordered.Add((ramp.Start, 2, order++, MidiSlideMarker.Write(ramp.Start, ramp.End, ramp.Pitch, ramp.Velocity, ramp.Channel, ramp.BaseEnd)));
            }
            foreach (var note in merged)
            {
                ordered.Add((note.Start, 3, order++, new SmfEvent(note.Start, SmfEventKind.NoteOn, note.Channel, note.Pitch, note.Velocity, null, [])));
                ordered.Add((note.End, 0, order++, new SmfEvent(note.End, SmfEventKind.NoteOff, note.Channel, note.Pitch, 0, null, [])));
                if (note.Port > 0) ordered.Add((note.End, 1, order++, new SmfEvent(note.End, SmfEventKind.ControlChange, note.Channel, 65, 0, null, [])));
            }
            long endTick = ordered.Select(x => x.Tick).DefaultIfEmpty(0).Max();
            ordered.Add((endTick, 3, order, new SmfEvent(endTick, SmfEventKind.Meta, 0, 0, 0, 0x2F, [])));
            tracks.Add(new SmfTrack([.. ordered.OrderBy(x => x.Tick).ThenBy(x => x.Priority).ThenBy(x => x.Order).Select(x => x.Event)]));
        }
        if (retained.Any(pair => { HashSet<int> unmatched = UnmatchedNoteEvents(pair.Value, out _); return pair.Value.Select((item, index) => (item, index)).Any(x => x.item.Kind == SmfEventKind.NoteOff && x.item.Data2 != 0 && !unmatched.Contains(x.index)); })) warnings.Add("note-off release velocities of clip notes are regenerated as zero");
        if (Enumerable.Range(0, trackCount).Any(track => !retained.ContainsKey(track))) warnings.Add("some source-event comments are missing; missing non-note events cannot be regenerated");
        try { return new MidiModuleExport(SmfWriter.Write(new SmfFile(format, ppq, tracks), SmfLimits.Standard), [.. warnings.Distinct(StringComparer.Ordinal)]); }
        catch (SmfFormatException ex) { throw new AmpleException("AMP5504", ex.Message); }
    }

    // the slide ramps of a note go to the channel the note moved to
    private static void MoveRamps(List<SlideRamp> ramps, ExportNote note, int channel)
    {
        for (int i = 0; i < ramps.Count; i++)
            if (ramps[i].Channel == note.Channel && ramps[i].ParentStart == note.Start && ramps[i].ParentPitch == note.Pitch)
                ramps[i] = ramps[i] with { Channel = channel };
    }

    private static List<ExportNote> MergeTies(IReadOnlyList<StructuredMidiNote> notes, int ppq, int fallbackChannel, long barTicks)
    {
        List<ExportNote> merged = [];
        IEnumerable<ExportNote> pieces = notes.Select(n =>
        {
            long start = checked(((long)(n.Bar - 1) * barTicks) + n.BeatTicks);
            return new ExportNote(start, checked(start + n.LengthTicks), n.Pitch, n.Velocity, n.Channel < 0 ? fallbackChannel : n.Channel, Math.Max(0, n.Bank), Math.Max(0, n.Program), n.TieId,
                n.Pan, n.Fine, n.Rel, n.Cut, n.Slide, n.Port, n.Timbre, n.Pressure, n.Curves);
        });
        foreach (ExportNote note in pieces.OrderBy(n => n.Start).ThenBy(n => n.Pitch))
        {
            // the piece of the same note: two notes of a chord can have one tie number (TiedNotes), so the last piece with the number is not enough
            int previous = note.TieId < 0 ? -1
                : merged.FindLastIndex(n => n.TieId == note.TieId && n.End == note.Start && n with { Start = note.Start, End = note.End, Curves = note.Curves } == note);
            if (previous >= 0) merged[previous] = merged[previous] with { End = note.End };
            else merged.Add(note);
        }

        return merged;
    }

    private static ExportNote ApplyInstrumentEdits(AmpleDocument document, int track, ExportNote note)
    {
        string name = $"instrument-{track + 1:D3}-gm-{note.Bank:D5}-{note.Program:D3}-ch{note.Channel:D2}";
        BlockNode? instrument = document.Blocks.FirstOrDefault(b => b.Name == name && b.Type == "gm");
        if (instrument is null) return note;
        int bank = int.TryParse(instrument.Parameters.FirstOrDefault(p => p.Name == "bank")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedBank) ? parsedBank : note.Bank;
        int program = int.TryParse(instrument.Parameters.FirstOrDefault(p => p.Name == "program")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedProgram) ? parsedProgram : note.Program;
        if (bank is < 0 or > 16383 || program is < 0 or > 127) throw new AmpleException("AMP5504", "An edited GM instrument has a bank or program outside MIDI bounds.");
        return note with { Bank = bank, Program = program };
    }

    // the bend curve of the clip as the bend of the manager channel of the zone (percent of bend_range, 100 is all the way up)
    private static List<SmfEvent> ManagerBend(BlockNode clip, int ppq, long barTicks, List<string> warnings, int track)
    {
        string text = clip.Parameters.FirstOrDefault(p => p.Name == "bend")?.Value ?? string.Empty;
        if (!text.TrimStart().StartsWith("auto(", StringComparison.Ordinal)) return [];
        if (FineBend(text)) return FineManagerBend(clip, text, barTicks, warnings, track);
        IReadOnlyList<(int Bar, int Value)> points;
        try { points = Ample.Audio.Engine.Automation.Parse(text); }
        catch (AmpleException) { warnings.Add($"track {track} has a bend curve that cannot be read; it is not written as manager bend"); return []; }
        if (Ample.Audio.Engine.Automation.HasShapes(text)) warnings.Add($"track {track} has a bend curve with segment shapes; the manager bend joins its points with straight lines");
        List<SmfEvent> events = BendRange(clip);
        long last = -1;
        for (int i = 0; i < points.Count; i++)
        {
            int steps = i + 1 < points.Count ? 16 : 1;
            for (int s = 0; s < steps; s++)
            {
                long tick = ((points[i].Bar - 1L) * barTicks) + (i + 1 < points.Count ? (points[i + 1].Bar - points[i].Bar) * barTicks * s / steps : 0);
                double percent = i + 1 < points.Count ? points[i].Value + ((points[i + 1].Value - (double)points[i].Value) * s / steps) : points[i].Value;
                int bend = WheelOf(percent);
                if (tick == last) continue;
                last = tick;
                events.Add(new SmfEvent(tick, SmfEventKind.PitchBend, 0, bend & 127, bend >> 7, null, []));
            }
        }

        return events;
    }

    // a place of the wheel for a percent of the range. A percent has two decimals and the wheel 8192 steps to a side (0.0122 percent each), so a place that was
    // written with two decimals comes back as it was
    private static int WheelOf(double percent) =>
        (int)Math.Clamp(8192 + Math.Round(Math.Clamp(percent, -100, 100) * 8192 / 100, MidpointRounding.AwayFromZero), 0, 16383);

    private static List<SmfEvent> BendRange(BlockNode clip)
    {
        string? written = clip.Parameters.FirstOrDefault(p => p.Name == "bend_range")?.Value;
        int range = int.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? Math.Clamp(parsed, 1, 48) : 2;
        return [.. new[] { (101, 0), (100, 0), (6, range), (38, 0), (101, 127), (100, 127) }
            .Select(c => new SmfEvent(0, SmfEventKind.ControlChange, 0, c.Item1, c.Item2, null, []))];
    }

    // a curve the reader of whole bars does not take: a value or a bar with decimals, or values that are held (what a recorded wheel is written as)
    private static bool FineBend(string text)
    {
        if (Ample.Audio.Engine.Automation.HasDecimalValues(text)) return true;
        if (!AutoPoints.TrySplit(text, true, out List<(string Position, string Value)> points)) return false;
        List<string> shapes = [];
        foreach ((_, string written) in points)
        {
            AutomationShapeHelp.Split(written, out _, out string shape);
            if (shape is not ("" or "linear")) shapes.Add(shape);
        }

        return points.Any(p => p.Position.Contains('.', StringComparison.Ordinal)) || (shapes.Count > 0 && shapes.TrueForAll(s => s == "hold"));
    }

    // the points where they stand, the segment shapes followed; a line is cut into 16 steps, and a value that stays is written once
    private static List<SmfEvent> FineManagerBend(BlockNode clip, string text, long barTicks, List<string> warnings, int track)
    {
        int scale = Ample.Audio.Engine.Automation.HasDecimalValues(text) ? 100 : 1;
        bool seconds = !AutoPoints.TrySplit(text, true, out List<(string Position, string Value)> written)
            || written.Any(p => p.Position.TrimEnd().EndsWith('s') || p.Position.TrimEnd().EndsWith('S'));
        IReadOnlyList<(long Tick, int Value)> points = [];
        try { if (!seconds) points = Ample.Audio.Engine.Automation.ParseSamples(text, checked((int)barTicks), 1, scale); }
        catch (AmpleException) { points = []; }
        if (points.Count == 0)
        {
            warnings.Add($"track {track} has a bend curve that cannot be read; it is not written as manager bend");
            return [];
        }

        List<SmfEvent> events = BendRange(clip);
        int before = -1;
        long last = -1;
        void At(long tick, double percent)
        {
            int bend = WheelOf(percent);
            if (tick <= last || bend == before) return;
            (last, before) = (tick, bend);
            events.Add(new SmfEvent(tick, SmfEventKind.PitchBend, 0, bend & 127, bend >> 7, null, []));
        }

        for (int i = 0; i < points.Count; i++)
        {
            (long from, double value) = (points[i].Tick, points[i].Value / (double)scale);
            At(from, value);
            if (i + 1 == points.Count || points[i + 1].Value == points[i].Value) continue;
            (long to, double next) = (points[i + 1].Tick, points[i + 1].Value / (double)scale);
            for (int s = 1; s < 16 && to - from > 1; s++) At(from + ((to - from) * s / 16), value + ((next - value) * s / 16));
        }

        return events;
    }

    private static bool Expressive(ExportNote note) => note.Timbre != 50 || note.Pressure != 0 || note.Curves.Length > 0;

    // a note needs a member channel of its own for the pitch and the timbre, and for the pressure unless that is written as key pressure
    private static bool NeedsMember(ExportNote note, bool keyPressure) => note.Timbre != 50
        || note.Curves.Contains("pitchcurve=", StringComparison.Ordinal) || note.Curves.Contains("timbrecurve=", StringComparison.Ordinal)
        || (!keyPressure && (note.Pressure != 0 || note.Curves.Contains("pressurecurve=", StringComparison.Ordinal)));

    private static bool ExpressionMatches(IReadOnlyList<SmfEvent> events, ExportNote note, MpeExpression expression, bool mpe, int ppq)
    {
        MidiNoteSpan span = new(note.Start, note.End, note.Pitch, note.Velocity, note.Channel, note.Bank, note.Program);
        var source = MidiModuleConverter.ExpressionAt(new SmfTrack(events), span, mpe);
        return (note.Pan, note.Fine, note.Rel, note.Cut, note.Port) == source && (note.Timbre, note.Pressure, note.Curves) == expression.At(span, ppq);
    }

    private static List<(long Micro, int Value)> CurveOf(string curves, string key)
    {
        foreach (string pair in curves.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!pair.StartsWith(key + "=", StringComparison.Ordinal)) continue;
            if (NoteCurves.TryParse(pair[(key.Length + 1)..], int.MinValue, int.MaxValue, out List<(long Micro, int Value)> points)) return points;
        }

        return [];
    }

    // the events of one expressive note on its member channel: a bend range of 48 semitones, then the curves as events (a straight piece is cut into at most 32 steps).
    // A member channel carries one note after another and keeps what the note before left, so a member note sets every lane at its start: a curve holds its first
    // value before its first point, a lane the note does not move gets the value AMPLE reads as none (no bend, timbre 50 %, no pressure).
    private static IEnumerable<SmfEvent> ExpressionEvents(ExportNote note, int ppq, bool keyPressure, bool member)
    {
        int channel = note.Channel;
        List<(long Micro, int Value)> pitch = CurveOf(note.Curves, "pitchcurve"), pressure = CurveOf(note.Curves, "pressurecurve"), timbre = CurveOf(note.Curves, "timbrecurve");
        if (pressure.Count == 0 && note.Pressure != 0) pressure = [(0, note.Pressure)];
        if (timbre.Count == 0 && note.Timbre != 50) timbre = [(0, note.Timbre)];
        foreach (List<(long Micro, int Value)> lane in new[] { pitch, pressure, timbre })
            if (lane.Count > 0 && lane[0].Micro > 0) lane.Insert(0, (0, lane[0].Value));
        bool bends = pitch.Count > 0;
        if (member)
        {
            if (pitch.Count == 0) pitch = [(0, 0)];
            if (timbre.Count == 0) timbre = [(0, 50)];
            if (pressure.Count == 0 && !keyPressure) pressure = [(0, 0)];
        }
        if (bends)
        {
            foreach ((int number, int value) in new[] { (101, 0), (100, 0), (6, 48), (38, 0), (101, 127), (100, 127) })
                yield return new SmfEvent(note.Start, SmfEventKind.ControlChange, channel, number, value, null, []);
        }

        foreach ((long tick, int value) in Steps(pitch, note, ppq))
        {
            int bend = (int)Math.Clamp(8192 + Math.Round(value * 8192.0 / 4800, MidpointRounding.AwayFromZero), 0, 16383);
            yield return new SmfEvent(tick, SmfEventKind.PitchBend, channel, bend & 127, bend >> 7, null, []);
        }

        foreach ((long tick, int value) in Steps(pressure, note, ppq))
            yield return keyPressure
                ? new SmfEvent(tick, SmfEventKind.PolyphonicPressure, channel, note.Pitch, ((value * 127) + 50) / 100, null, [])
                : new SmfEvent(tick, SmfEventKind.ChannelPressure, channel, ((value * 127) + 50) / 100, 0, null, []);
        foreach ((long tick, int value) in Steps(timbre, note, ppq))
            yield return new SmfEvent(tick, SmfEventKind.ControlChange, channel, 74, ((value * 127) + 50) / 100, null, []);
    }

    private static IEnumerable<(long Tick, int Value)> Steps(List<(long Micro, int Value)> points, ExportNote note, int ppq)
    {
        if (points.Count == 0) yield break;
        long TickOf(long micro) => note.Start + (((micro * ppq) + 500_000) / StructuredMidiNotes.MicrobeatsPerBeat);
        int last = int.MinValue;
        for (int i = 0; i < points.Count; i++)
        {
            long from = TickOf(points[i].Micro);
            if (from >= note.End && i > 0) yield break;
            int steps = 1;
            if (i + 1 < points.Count) steps = (int)Math.Clamp((TickOf(points[i + 1].Micro) - from) / Math.Max(1, ppq / 8), 1, 32);
            for (int s = 0; s < steps; s++)
            {
                long tick = i + 1 < points.Count ? from + ((TickOf(points[i + 1].Micro) - from) * s / steps) : from;
                int value = i + 1 < points.Count ? (int)Math.Round(points[i].Value + ((points[i + 1].Value - (double)points[i].Value) * s / steps), MidpointRounding.AwayFromZero) : points[i].Value;
                if (tick >= note.End || value == last) continue;
                last = value;
                yield return (tick, value);
            }
        }
    }

    private static Dictionary<string, string> ParseFields(string text)
    {
        Dictionary<string, string> fields = new(StringComparer.Ordinal);
        foreach (string part in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] pair = part.Split('=', 2);
            if (pair.Length != 2 || pair[0].Length == 0 || !fields.TryAdd(pair[0], pair[1])) throw new AmpleException("AMP5504", "A retained MIDI comment contains malformed or duplicate fields.");
        }
        return fields;
    }

    private static HashSet<int> UnmatchedNoteEvents(List<SmfEvent> events, out bool zeroLength)
    {
        Dictionary<(int Channel, int Pitch), Queue<int>> active = [];
        HashSet<int> unmatched = [];
        zeroLength = false;
        for (int index = 0; index < events.Count; index++)
        {
            SmfEvent item = events[index];
            var key = (item.Channel, item.Data1);
            if (item.Kind == SmfEventKind.NoteOn)
            {
                if (item.Data2 == 0) { unmatched.Add(index); continue; }
                if (!active.TryGetValue(key, out Queue<int>? queue)) active[key] = queue = new();
                queue.Enqueue(index);
            }
            else if (item.Kind == SmfEventKind.NoteOff)
            {
                if (active.TryGetValue(key, out Queue<int>? queue) && queue.Count > 0)
                {
                    int start = queue.Dequeue();
                    if (events[start].Tick >= item.Tick) { unmatched.Add(start); unmatched.Add(index); zeroLength |= events[start].Tick == item.Tick; }
                }
                else unmatched.Add(index);
            }
        }
        foreach (Queue<int> queue in active.Values) while (queue.Count > 0) unmatched.Add(queue.Dequeue());
        return unmatched;
    }

    private static bool TryInt(Dictionary<string, string> fields, string name, out int value)
    {
        value = 0;
        return fields.TryGetValue(name, out string? text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryLong(Dictionary<string, string> fields, string name, out long value)
    {
        value = 0;
        return fields.TryGetValue(name, out string? text) && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
