using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ample.Audio.Instruments;
using Ample.Audio.Midi;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>The files a sequencer block reads: its sequence file and the samples, loops and sample sets its channels name.</summary>
public static class SequencerFiles
{
    /// <summary>Gets the existing files of a sequencer block, as full paths in a stable order (the sequence file first).</summary>
    public static IReadOnlyList<string> Of(string projectRoot, string? ampleRoot, BlockNode block, ISet<string>? setFiles = null)
    {
        string? value = block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"');
        string? embedded = block.Parameters.FirstOrDefault(p => p.Name == "sequence")?.Value;
        if (string.IsNullOrEmpty(value) && string.IsNullOrWhiteSpace(embedded)) return [];
        List<string> files = [];
        try
        {
            string text;
            if (!string.IsNullOrWhiteSpace(embedded)) text = embedded;
            else
            {
                string path = EngineFiles.Resolve(projectRoot, value!);
                if (!File.Exists(path)) return [];
                files.Add(path);
                text = File.ReadAllText(path);
            }

            SequenceFile seq = SequenceFile.Parse(text);
            SortedSet<string> more = new(StringComparer.Ordinal);
            foreach (SeqChannel c in seq.Channels)
            {
                if (c.Type == "gm")
                {
                    string font = c.Get("file");
                    if (font.Length > 0 && SoundFontAsset.Resolve(projectRoot, ampleRoot, font) is { } fontPath && File.Exists(fontPath)) more.Add(fontPath);
                    continue;
                }

                foreach (string key in new[] { "sample", "file" })
                {
                    string v = c.Get(key);
                    // a drum sample or a loop is a file of the project or, like a sample set, one of an installed pack (pack:free/swirly-drums/kit/kick.wav)
                    if (v.Length > 0 && SampleSet.ResolveFolder(projectRoot, ampleRoot, v) is { } full && File.Exists(full)) more.Add(full);
                }

                string set = c.Get("set");
                if (set.Contains('/', StringComparison.Ordinal))
                {
                    string folder = SampleSet.ResolveFolder(projectRoot, ampleRoot, set);
                    if (Directory.Exists(folder)) foreach (string wav in EngineFiles.FilesIn(folder, "*.wav")) { more.Add(wav); setFiles?.Add(wav); }
                }
            }

            files.AddRange(more);
        }
        catch (AmpleException)
        {
            // a bad file is reported by the renderer
        }

        return files;
    }
}

/// <summary>
/// The <c>sequencer</c> block (plan fl-block FL02, FL03): channels (drum steps, loops, notes with a built-in tone or a sample set), patterns and a playlist, mixed
/// into <c>mix</c> and into up to eight <c>lane</c> outputs that name the channels they carry. All arithmetic is integer.
/// </summary>
internal sealed partial class SequencerRenderer : IBlockRenderer
{
    public string BlockType => "sequencer";
    public string Id => "builtin.sequencer";
    // the version of the GM renderer is part of it: a sequencer plays its gm channels with that renderer, so a new GM sound must build the sequencer again
    // 6: vol and tune of a channel keep their decimals (#1467, #1485), so a sequence written before is a new take once (607-A); 5: a llama channel is read and its seed
    // comes from a stable hash of its name (4: EngineMath)
    // 7: name_vN without _rN is round robin 1, name_rN alone is round robin N; 8: notes, bends and events count in bars of the song's meter from ample 4 on (SequencerMeter)
    public string Version => "8/gm" + new SampledInstruments.Gm().Version;

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        // stereo sample files are played once per channel and joined (A02); the sequencer's own main output is named "mix", not "audio"
        // like a plain instrument's (a gm channel whose soundfont preset pans - as GM 44 Tremolo Strings and 45 Pizzicato Strings do in at
        // least one pack - otherwise flagged this stereo and Stereo() then looked for a role that was never there)
        if (r.Probe is null && r.SampleChannel == 0) return SampledInstruments.Stereo(r, pass => RenderAsync(pass, cancellationToken), audioRole: "mix");
        string Value(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        string file = Value("file");
        // a sequence kept in the song itself (a sequence { ... } part of the block) is used before a file
        string? embedded = r.Block.Parameters.FirstOrDefault(p => p.Name == "sequence")?.Value;
        string sequenceText;
        if (!string.IsNullOrWhiteSpace(embedded)) sequenceText = embedded;
        else
        {
            if (file.Length == 0) throw new AmpleException("AMP5380", "The sequencer has no sequence: choose a sequences/<name>.ampleseq file of the project (Add > Sequence in the project panel makes one), or keep the sequence in the song.");
            string path = EngineFiles.Resolve(r.ProjectRoot, file);
            if (!File.Exists(path)) throw new AmpleException("AMP5380", $"The sequence file '{file}' is not in the project.");
            sequenceText = File.ReadAllText(path);
        }

        SequenceFile seq = SequenceFile.Parse(sequenceText);
        IReadOnlyDictionary<int, string[]> lanes = seq.ParseLanes(Value("lanes"));
        int length = r.BarCount * r.SamplesPerBar;
        // ample 3: the gain, the pan, the lane sums and the master gain are made in double and written as float takes (no clip); a channel is summed wide, without a clip (see ChannelBuf)
        bool floating = InstrumentOut.Floats("sequencer", r);
        double[] floatL = new double[floating ? length : 0], floatR = new double[floating ? length : 0];
        Dictionary<int, (double[] L, double[] R)> floatLanes = floating ? lanes.Keys.ToDictionary(k => k, _ => (new double[length], new double[length])) : [];
        int[] mixL = new int[floating ? 0 : length], mixR = new int[floating ? 0 : length];
        Dictionary<int, (int[] L, int[] R)> laneBuffers = lanes.Keys.ToDictionary(k => k, _ => (new int[floating ? 0 : length], new int[floating ? 0 : length]));
        Dictionary<string, short[]> cache = new(StringComparer.Ordinal);
        bool anySolo = seq.Channels.Any(c => c.Get("solo") == "on");
        List<SeqChannel> playing = seq.Channels.Where(c => c.Get("mute") != "on" && (!anySolo || c.Get("solo") == "on")).ToList();
        int rendered = 0;
        foreach (SeqChannel channel in seq.Channels)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (channel.Get("mute") == "on" || (anySolo && channel.Get("solo") != "on")) continue;
            // a long score is one block: say which channel is being rendered, so the build shows how far it is
            r.Report?.Invoke(new ProgressReport((double)rendered / playing.Count, $"{channel.Name} ({rendered + 1}/{playing.Count})", 0));
            ChannelBuf mono = RenderChannel(r, seq, channel, length, cache, floating, cancellationToken);
            rendered++;
            r.Report?.Invoke(new ProgressReport((double)rendered / playing.Count, $"{channel.Name} ({rendered}/{playing.Count})", 1));
            int gain = FixedAudio.GainFromCentiDb(Math.Clamp(Decibels.Hundredths(channel.Get("vol"), 0), -6000, 1200));
            int pan = Math.Clamp(Decibels.Hundredths(channel.Get("pan"), 0), -(PanTable.Range * 100), (PanTable.Range * 100));
            long left = (long)gain * PanTable.LeftGainCenti(pan) >> 15, right = (long)gain * PanTable.RightGainCenti(pan) >> 15;
            if (floating)
            {
                (double[] L, double[] R)[] floatInto = [(floatL, floatR), .. lanes.Where(l => l.Value.Contains(channel.Name)).Select(l => floatLanes[l.Key])];
                for (int i = 0; i < length; i++)
                {
                    double m = mono.At(i);
                    if (m == 0) continue;
                    double fl = m * (double)left / 32768.0, fr = m * (double)right / 32768.0;
                    foreach ((double[] L, double[] R) target in floatInto) { target.L[i] += fl; target.R[i] += fr; }
                }

                continue;
            }

            IEnumerable<(int[] L, int[] R)> targets = lanes.Where(l => l.Value.Contains(channel.Name)).Select(l => laneBuffers[l.Key]);
            (int[] L, int[] R)[] into = [(mixL, mixR), .. targets];
            for (int i = 0; i < length; i++)
            {
                if (mono.Narrow![i] == 0) continue;
                int l = (int)(mono.Narrow[i] * left >> 15), rr = (int)(mono.Narrow[i] * right >> 15);
                foreach ((int[] L, int[] R) target in into) { target.L[i] += l; target.R[i] += rr; }
            }
        }

        int master = FixedAudio.GainFromCentiDb(Math.Clamp(Decibels.Hundredths(Value("gain"), 0), -6000, 1200));
        if (floating)
        {
            byte[] FloatMix(double[] l, double[] rr) => FloatTake.Encode(ScaledFloat(l, master), ScaledFloat(rr, master), r.SampleRate);
            List<RenderOutput> floated = [new RenderOutput("mix", FloatMix(floatL, floatR))];
            foreach ((int lane, (double[] l, double[] rr)) in floatLanes.OrderBy(x => x.Key)) floated.Add(new RenderOutput("lane" + lane.ToString(CultureInfo.InvariantCulture), FloatMix(l, rr)));
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(floated);
        }

        List<RenderOutput> outputs = [new RenderOutput("mix", Encode(mixL, mixR, master, r.SampleRate))];
        foreach ((int lane, (int[] l, int[] rr)) in laneBuffers.OrderBy(x => x.Key)) outputs.Add(new RenderOutput("lane" + lane.ToString(CultureInfo.InvariantCulture), Encode(l, rr, master, r.SampleRate)));
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>(outputs);
    }

    /// <summary>A float-mode sum at the 16-bit scale times the Q15 master gain, as float samples: <c>(float)(sum * gain / 32768 / 32768)</c>.</summary>
    private static float[] ScaledFloat(double[] sum, int gainQ15)
    {
        float[] x = new float[sum.Length];
        for (int i = 0; i < x.Length; i++) x[i] = (float)(sum[i] * gainQ15 / 32768.0 / 32768.0);
        return x;
    }

    private static byte[] Encode(int[] left, int[] right, int gainQ15, int rate)
    {
        short[] l = new short[left.Length], rr = new short[left.Length];
        for (int i = 0; i < l.Length; i++)
        {
            l[i] = FixedAudio.Clip((long)left[i] * gainQ15 >> 15);
            rr[i] = FixedAudio.Clip((long)right[i] * gainQ15 >> 15);
        }

        return StereoWav.Encode(new StereoBuffer(l, rr), rate);
    }


    // a setting of a channel that counts: a value that is not a whole number is an error, not the default without a word
    private static int Whole(SeqChannel channel, string name, int fallback)
    {
        string text = channel.Get(name);
        if (text.Length == 0) return fallback;
        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw new AmpleException("AMP5351", $"The channel setting {name}={text} must be a whole number.");
    }

    private static string VoicingOf(SeqChannel channel) => channel.Get("voicing", "open") is "open" or "triad" or "power"
        ? channel.Get("voicing", "open")
        : throw new AmpleException("AMP5351", $"voicing must be open, triad or power (found '{channel.Get("voicing")}').");

    private static int SwingOf(SeqChannel channel, string? block) => SequencerSwing.Of(block, channel.Get(SequencerSwing.Word))
        ?? throw new AmpleException("AMP5351", $"The channel setting swing={channel.Get(SequencerSwing.Word)} must be a number from 0 to 60.");

    // the ticks of the notes of a channel: those of an imported file, else decimals
    private static int PpqOf(SeqChannel channel) =>
        int.TryParse(channel.Get("ppq"), NumberStyles.None, CultureInfo.InvariantCulture, out int ppq) && ppq is >= 1 and <= 1_000_000 ? ppq : 1_000_000;

    private static string UnknownPattern(string name) => $"A clip names the pattern '{name}', which is not defined.";

    private static AmpleException UnreadableNotes(SeqChannel channel, SeqPattern pattern, string why) =>
        new("AMP5380", $"The notes of '{channel.Name}' in the pattern '{pattern.Name}': {why}.");

    // the steps of one bar of a drum channel
    private static string StepsOf(SeqChannel channel, string group)
    {
        string grid = group.Replace(" ", string.Empty, StringComparison.Ordinal);
        return grid.Any(c => c is not ('x' or 'X' or 'o' or '.') and not (>= '1' and <= '9'))
            ? throw new AmpleException("AMP5380", $"The steps of '{channel.Name}' may only hold x, X, o, the digits 1 to 9 and . (found '{grid}').")
            : grid;
    }

    private static int Velocity(char c) => c switch { 'X' => 32768, 'x' => 26000, 'o' => 14000, >= '1' and <= '9' => 32768 * (c - '0') / 9, _ => 0 };

    private static short[] Load(RenderRequest r, string setting, string value, Dictionary<string, short[]> cache)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];   // a new channel has no sound yet: it is silent and the others play (both Studios say so on the channel)
        if (cache.TryGetValue(value, out short[]? known)) return known;
        string full = SampleSet.ResolveFolder(r.ProjectRoot, r.AmpleRoot, value);   // pack: names a file of an installed pack, anything else a path in the project
        if (!File.Exists(full)) throw new AmpleException("AMP5380", $"The {setting} '{value}' is not in the project.");
        try
        {
            byte[] bytes = File.ReadAllBytes(full);
            if (ChannelAudio.IsStereo(bytes) && r.Probe is { } probe) probe.Seen = true;
            return cache[value] = SampleSet.ReadWav(bytes, r.SampleRate, r.SampleChannel);
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5380", $"The {setting} '{value}' cannot be used: {ex.Message}");
        }
    }

    private static ChannelBuf RenderChannel(RenderRequest r, SequenceFile seq, SeqChannel channel, int length, Dictionary<string, short[]> cache, bool wide, CancellationToken cancellationToken,
        ChannelPlan? plan = null)
    {
        // with a plan the channel is only gathered (its hits, its gm notes, its llama notes) for the streaming twin: nothing is mixed here
        ChannelBuf buf = plan is null ? new(length, wide) : ChannelBuf.Collecting(length);
        SeqClock time = new(r, SequencerMeter.BarOf(r.Block, r.AmpleVersion, r.BaseBeats));
        short[]? drum = channel.Type == "drum" ? Load(r, "sample", channel.Get("sample"), cache) : null;
        short[]? loop = channel.Type == "loop" ? Load(r, "file", channel.Get("file"), cache) : null;
        int loopBars = Math.Max(1, Whole(channel, "bars", 1));
        SampleSet? set = null;
        Instrument? instrument = null;
        Dictionary<(string, int), short[]> shifted = [];
        bool pitchedNotes = channel.Type is "notes" or "bass" or "piano";
        if ((pitchedNotes && channel.Get("set").Contains('/', StringComparison.Ordinal)) || channel.Type == "guitar")
        {
            if (!channel.Get("set").Contains('/', StringComparison.Ordinal)) throw new AmpleException("AMP5350", $"The guitar channel '{channel.Name}' needs a sample folder: set=samples/<folder> (WAV files named by note: e2.wav, a2.wav, c3.wav...).");
            set = SampleSet.Load(r.ProjectRoot, r.AmpleRoot, channel.Get("set"), r.SampleRate, r.SampleChannel, sfzStereo: SampledInstruments.SfzStereo(r), where: ProjectFileWhere.Of(r),
                sfzKeys: SfzKeys.ReadingOf(r.Block));
            if (set.Stereo && r.Probe is { } setProbe) setProbe.Seen = true;
            // a channel keeps the old pitch until it says tuning=exact (its sequence file is not migrated, as for limit=clean of a llama)
            string tuningWord = channel.Get("tuning");
            if (!Ample.Language.SetTuning.IsKnownWord(tuningWord))
            {
                throw new AmpleException(
                    "AMP5380",
                    $"The tuning of the channel '{channel.Name}' must be exact, {Ample.Language.SetTuning.Legacy030} or {Ample.Language.SetTuning.Legacy} (found '{tuningWord}').");
            }

            // the channel's own word decides: without it the old pitch; exact reads the table of the song's version (a set measured later moves from the next version)
            int table = Ample.Language.SetTuning.ChannelTableVersion(tuningWord, AmpleVersions.OfBlock(r.Block, r.AmpleVersion));
            if (table >= Ample.Language.SetTuning.ExactSince)
            {
                set = set.WithRootShift(Ample.Language.SetTuning.ShiftOf(channel.Get("set"), table, () => SampledInstruments.SetFingerprint(set)));
            }

            instrument = SampledInstruments.Pitched(set, channel.Get("set"));
        }

        string voicing = channel.Type == "guitar" ? VoicingOf(channel) : "open";
        int stagger = Fine.Samples(Math.Clamp(Decibels.Hundredths(channel.Get("stagger", "22"), 2200), 0, 8000), r.SampleRate);
        string wave = channel.Get("wave", channel.Type == "bass" ? "saw" : channel.Type == "piano" ? "triangle" : "square");
        int shift = Whole(channel, "shift", channel.Type == "bass" ? -12 : 0);
        long toneStep = ToneLevel.StepOf(r.Block);
        int counter = 0;
        Dictionary<string, IReadOnlyList<StructuredMidiNote>> parsed = new(StringComparer.Ordinal);
        Dictionary<string, (string[] Strums, string[] Chords)> guitarRows = new(StringComparer.Ordinal);
        List<(int At, int[] Chord, bool Down, int Velocity, bool Mute)> strums = [];
        List<object> gmNotes = [], gmDrumNotes = [];
        // an imported MIDI writes its rows in the exact ticks of the file (ppq=480): the notes keep their tick and length, a note cut at a bar line is joined again by its tie id,
        // and the controllers and bends of the channel are in a row of their own (<channel>.events: bar:tick:c|p:data1:data2) that the soundfont renderer plays with the notes
        int rowPpq = PpqOf(channel);
        SequencerTies.ByNumber byNumber = new();
        bool joinsTies = TiedNotes.Word.IsNew(r.Block, r.AmpleVersion);   // the pieces are marked at the end, when all of them are known
        List<(Dictionary<string, object> Item, TiedNotes.Piece Piece)> tied = [];
        Dictionary<StructuredMidiNote, StructuredMidiNote> unswung = new(ReferenceEqualityComparer.Instance);
        // a formula row (= note pipeline) needs the tempo of the song, for lengths in seconds
        // the bar the notes, bends and controllers count in (SequencerMeter): the song's meter from ample 4 on, four quarters before
        (long barQuarters, long over) = SequencerMeter.BarOf(r.Block, r.AmpleVersion, r.BaseBeats);
        double tempo = r.Span is null ? 60.0 * barQuarters / over * r.SampleRate / r.SamplesPerBar : r.BaseTempo;
        string tempoText = tempo.ToString("0.###", CultureInfo.InvariantCulture);
        List<MidiPerformanceEvent> performance = [];
        List<PitchBend.NoteBend> bends = [];
        // a bent note over a bar line of the pattern is one glide (TiedBends); each piece knows which part of it it plays
        bool joinsBends = TiedBends.Joins(r.Block, AmpleVersions.OfBlock(r.Block, r.AmpleVersion));
        Dictionary<StructuredMidiNote, (decimal From, decimal To)> bendParts = new(ReferenceEqualityComparer.Instance);
        PitchBend.NoteBend BendOf(StructuredMidiNote n, int from, int length) => bendParts.TryGetValue(n, out (decimal From, decimal To) part)
            ? new PitchBend.NoteBend(from, length, n.Bend, (double)part.From, (double)part.To)
            : new PitchBend.NoteBend(from, length, n.Bend);
        List<DelayLlama.Note> llamaNotes = [];
        HashSet<int> windowBars = [];
        IReadOnlyList<ClipPlace>? places = ClipPlaces.Of(r.Block);
        // a bar in which the block has no clip begins nothing (GapNotes): the playlist goes on behind it
        bool stops = GapNotes.Silences(r.Block), gaps = stops && places is null;   // with placements restart nothing begins there in any version, but a last strum still stops
        IReadOnlySet<int> active = r.Span?.Active ?? r.ActiveBars;
        // the swing of a drums block for this channel (SequencerSwing): the odd steps of a row, and the notes on them, come later
        int swing = SwingOf(channel, r.Block.Parameters.LastOrDefault(p => p.Name == SequencerSwing.Word)?.Value);
        int Swung(int bar, int step, int steps) => swing == 0 ? 0 : (int)Swing.Offset(time.Step(bar, step + 1, steps) - time.Step(bar, step, steps), step, swing);
        for (int ob = 0; ob < time.Bars; ob++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int absolute = r.FirstBar + ob;
            windowBars.Add(r.Span is null ? absolute : 1);
            int begun = ClipPlaces.SourceBar(places, absolute);   // placements restart: the playlist begins again at every placement
            if (begun == 0 || (gaps && !active.Contains(absolute))) continue;
            int song = seq.SourceBar(begun);
            foreach (SeqClip clip in seq.Clips)
            {
                if (song < clip.At || song >= clip.At + clip.Bars) continue;
                int k = song - clip.At;
                SeqPattern pattern = seq.Patterns.FirstOrDefault(p => p.Name == clip.Pattern) ?? throw new AmpleException("AMP5380", UnknownPattern(clip.Pattern));
                IReadOnlyDictionary<string, string> rows = seq.RowsOf(pattern);
                string row = rows.GetValueOrDefault(channel.Name, string.Empty);
                int patternBar = k % pattern.Bars;
                if (drum is not null)
                {
                    string[] groups = row.Split('|', StringSplitOptions.TrimEntries);
                    string grid = StepsOf(channel, groups[patternBar % groups.Length]);
                    if (grid.Length == 0) continue;
                    // 16 steps a bar; a bar written with 12 (eighth triplets), 24 (sixteenth triplets) or 32 (thirty-second) characters has that many steps instead
                    int steps = time.Steps(ob, grid.Length is 12 or 24 or 32 ? grid.Length : 0);
                    for (int st2 = 0; st2 < steps; st2++)
                    {
                        int velocity = Velocity(grid[st2 % grid.Length]);
                        if (velocity > 0) MixSample(buf, drum, time.Step(ob, st2, steps) + Swung(ob, st2, steps), velocity * 3 / 4, int.MaxValue);
                    }
                }
                else if (loop is not null)
                {
                    int into = k % loopBars;
                    if (gaps && rows.ContainsKey(channel.Name))
                    {
                        // the loop stops where the clip ends, and after the gap it goes on where the playlist is by then
                        if (into > 0 && ob > 0 && active.Contains(absolute - 1)) continue;
                        int left = 1;
                        while (into + left < loopBars && k + left < clip.Bars && active.Contains(absolute + left)) left++;
                        int skip = into > ob ? 0 : time.BarStart(ob) - time.BarStart(ob - into);
                        if (skip < loop.Length) MixSample(buf, skip == 0 ? loop : loop[skip..], time.BarStart(ob), 24576, time.BarStart(ob + left) - time.BarStart(ob));
                    }
                    else if (rows.ContainsKey(channel.Name) && into == 0) MixSample(buf, loop, time.BarStart(ob), 24576,
                        time.BarStart(ob + Math.Min(Math.Min(loopBars, clip.Bars - k), ClipPlaces.Left(places, absolute))) - time.BarStart(ob));
                }
                else if (channel.Type == "guitar")
                {
                    if (row.Length == 0) continue;
                    string key = pattern.Name + "/" + channel.Name + "/" + row;
                    if (!guitarRows.TryGetValue(key, out (string[] Strums, string[] Chords) guitarRow)) guitarRows[key] = guitarRow = ParseGuitarRow(channel, pattern, row);
                    string strum = guitarRow.Strums[patternBar % guitarRow.Strums.Length];
                    int[] chord = SampledInstruments.Guitar.Voice(ChordNotes(guitarRow.Chords[patternBar % guitarRow.Chords.Length], channel, pattern), voicing);
                    int strumSteps = time.Steps(ob, 0);
                    for (int st2 = 0; st2 < strumSteps; st2++)
                    {
                        char c = strum[st2 % strum.Length];
                        int at = time.Step(ob, st2, strumSteps) + Swung(ob, st2, strumSteps);
                        if (c == 'x') strums.Add((at, [], true, 0, true));
                        else if (SampledInstruments.Guitar.Strokes.TryGetValue(c, out (bool Down, int Velocity) stroke)) strums.Add((at, chord, stroke.Down, stroke.Velocity, false));
                    }
                }
                else if (pitchedNotes || channel.Type is "gm" or "llama")
                {
                    if (row.Length == 0) continue;
                    string key = pattern.Name + "/" + channel.Name + "/" + row;
                    if (!parsed.TryGetValue(key, out IReadOnlyList<StructuredMidiNote>? notes))
                    {
                        if (!SequenceRows.TryRead(row, rowPpq, tempoText, (decimal)barQuarters / over, out notes, out string readError, AmpleVersions.OfBlock(r.Block, r.AmpleVersion)))
                        {
                            throw UnreadableNotes(channel, pattern, readError);
                        }

                        if (swing > 0)
                        {
                            // the swing moves the end of a piece and the start of the next apart: whether they are one note is read from what is written
                            notes = [.. notes.Select(n =>
                            {
                                StructuredMidiNote swung = SequencerSwing.Note(n, swing, barQuarters * NotePipeline.Beat / over);
                                unswung[swung] = unswung.GetValueOrDefault(n, n);
                                return swung;
                            })];
                        }

                        parsed[key] = notes;
                        // the bars of a row count in the bar of SequencerMeter; its length is a whole number of millionths, or the last one is off by less than one
                        if (joinsBends)
                        {
                            foreach ((StructuredMidiNote piece, (decimal, decimal) part) in TiedBends.Parts(notes, b => (b - 1) * barQuarters * 1_000_000L / over)) bendParts[piece] = part;
                        }
                    }

                    if (channel.Type == "gm" && rows.GetValueOrDefault(channel.Name + ".events") is { Length: > 0 } eventsRow)
                    {
                        foreach (string entry in eventsRow.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        {
                            string[] f = entry.Split(':');
                            if (f.Length != 5 || !int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out int eventBar) || eventBar != patternBar + 1 || !long.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out long eventTick) || f[2] is not ("c" or "p") ||
                                !int.TryParse(f[3], NumberStyles.None, CultureInfo.InvariantCulture, out int data1) || !int.TryParse(f[4], NumberStyles.None, CultureInfo.InvariantCulture, out int data2)) continue;
                            int eventAt = time.Tick(ob, eventTick, rowPpq);
                            SmfEventKind kind = f[2] == "c" ? SmfEventKind.ControlChange : SmfEventKind.PitchBend;
                            performance.Add(new MidiPerformanceEvent(eventAt, kind, -1, data1, data2));
                        }
                    }

                    // (a note past the bar line of a shorter bar is cut off with the rest of the pattern)
                    foreach (StructuredMidiNote n in notes.Where(n => n.Bar == patternBar + 1 && time.Has(ob, n.BeatMicrobeats)))
                    {
                        if (channel.Type == "llama")
                        {
                            // a Delay Llama channel: the notes are sung together at the end (one voice, with glide between notes that touch)
                            (int llamaStart, int llamaLength) = time.Note(ob, n.BeatMicrobeats, n.LengthMicrobeats);
                            llamaNotes.Add(new DelayLlama.Note(llamaStart, Math.Max(1, llamaLength), Math.Clamp(n.Pitch + shift, 0, 127), n.Velocity, n.Fine));
                            if (n.Bend != 0) bends.Add(BendOf(n, llamaStart, Math.Max(1, llamaLength)));
                            continue;
                        }

                        if (channel.Type == "gm")
                        {
                            // a note of the General MIDI drum channel (10) is a hit of the soundfont's drum kit; the others sound with the program and bank of the channel. Pan and fine tune of the note go along.
                            Dictionary<string, object> item = new() { ["bar"] = absolute, ["beat"] = n.BeatMicrobeats / 1_000_000m, ["beats"] = n.LengthMicrobeats / 1_000_000m, ["pitch"] = n.Pitch, ["velocity"] = n.Velocity };
                            (int gmStart, int gmLength) = time.Note(ob, n.BeatMicrobeats, n.LengthMicrobeats);
                            if (r.Span is not null) time.OnSpan(item, gmStart, gmLength);
                            else if (n.TicksPerQuarter != 1_000_000) { item["tick"] = n.BeatTicks; item["ticks"] = n.LengthTicks; item["ppq"] = n.TicksPerQuarter; }
                            if (n.TieId >= 0)
                            {
                                // the piece after the first one of a note cut at a bar line goes on with it (it is not struck again)
                                if (joinsTies) tied.Add((item, time.Piece(ob, unswung.GetValueOrDefault(n, n))));
                                else if (byNumber.GoesOn(n.TieId, absolute)) item["tie"] = true;
                            }

                            if (n.Pan != 0) item["pan"] = n.Pan;
                            if (n.Fine != 0) item["fine"] = n.Fine;
                            if (n.Bend != 0) bends.Add(BendOf(n, gmStart, Math.Max(1, gmLength)));
                            (n.Channel == 9 ? gmDrumNotes : gmNotes).Add(item);
                            continue;
                        }

                        (int start, int noteLength) = time.Note(ob, n.BeatMicrobeats, n.LengthMicrobeats);
                        noteLength = Math.Max(r.SampleRate / 100, noteLength);
                        if (n.Bend != 0) bends.Add(BendOf(n, start, noteLength));
                        int midi = Math.Clamp(n.Pitch + shift, 0, 127);
                        if (instrument is not null) PlaySet(buf, instrument, shifted, midi, n.Velocity, counter++, start, noteLength, r.SampleRate);
                        else PlayTone(buf, wave, midi, n.Velocity, start, noteLength, r.SampleRate, toneStep);
                    }
                }
            }
        }

        bool[] goesOn = TiedNotes.GoOn([.. tied.Select(t => t.Piece)], legacy: false);
        for (int t = 0; t < goesOn.Length; t++)
        {
            if (goesOn[t]) tied[t].Item["tie"] = true;
        }

        if (channel.Type == "guitar" && instrument is not null) PlayStrums(buf, instrument, shifted, strums, stagger, r,
            stops ? [.. Enumerable.Range(0, time.Bars).Where(ob => !active.Contains(r.FirstBar + ob)).Select(time.BarStart)] : []);
        if (plan is not null)
        {
            plan.Hits.AddRange(buf.Collected!.Hits);
            plan.GmNotes = gmNotes;
            plan.GmDrumNotes = gmDrumNotes;
            plan.Performance = performance;
            plan.WindowBars = windowBars;
            plan.Bent = bends.Count > 0;
            if (channel.Type == "llama")
            {
                plan.LlamaNotes = llamaNotes;
                plan.LlamaSettings = LlamaSettingsOf(r, channel, length);
                plan.LlamaBend = BendCurve(bends, length);
            }

            return buf;
        }

        if (channel.Type == "gm" && gmNotes.Count > 0) PlayGm(buf, r, channel, gmNotes, windowBars, drum: false, mix: false, performance, cancellationToken);
        if (channel.Type == "gm" && gmDrumNotes.Count > 0) PlayGm(buf, r, channel, gmDrumNotes, windowBars, drum: true, mix: gmNotes.Count > 0, performance, cancellationToken);
        if (channel.Type == "llama")
        {
            return SingLlama(r, channel, llamaNotes, bends, length, wide, cancellationToken);
        }

        if (wide) return new ChannelBuf(PitchBend.NotesWide(buf.Wide!, r.SampleRate, bends, SampleMath.Of(r), cancellationToken));
        return new ChannelBuf(PitchBend.Notes(buf.Narrow!, r.SampleRate, bends, SampleMath.Of(r), cancellationToken));
    }

    // a Delay Llama channel: its settings are the words of the channel (vowel=30 voice=60 glide=120 unison=3 echo=20 ...); the bend of its notes is sung natively
    private static ChannelBuf SingLlama(RenderRequest r, SeqChannel channel, List<DelayLlama.Note> notes, List<PitchBend.NoteBend> bends, int length, bool wide,
        CancellationToken cancellationToken)
    {
        DelayLlama.Settings settings = LlamaSettingsOf(r, channel, length);
        double[]? bend = BendCurve(bends, length);
        (double[] left, double[] right) = DelayLlama.Render(notes, settings, r.SampleRate, length, r.Seed ^ LlamaSeed(channel.Name), bend: bend, cancellationToken: cancellationToken);
        // ample 3: the mono mix at the 16-bit scale of a float take (x 32768, no round, no clamp)
        if (wide) return new ChannelBuf(left.Select((v, i) => (v + right[i]) / 2 * 32768).ToArray());
        return new ChannelBuf(left.Select((v, i) => (short)Math.Clamp(Math.Round((v + right[i]) / 2 * 32767), short.MinValue, short.MaxValue)).ToArray());
    }

    // the settings of a llama channel: the words of the channel (a channel lives in a sequence file the migration does not write, so it keeps the knee of ample 2 until it says limit=clean)
    private static DelayLlama.Settings LlamaSettingsOf(RenderRequest r, SeqChannel channel, int length)
    {
        DelayLlama.Settings defaults = new();
        return DelayLlama.Read(name => channel.Get(name)) with
        {
            Vowel = DelayLlama.Shape(channel.Get("vowel"), defaults.Vowel, r, length, vowel: true).Value,
            Voice = DelayLlama.Shape(channel.Get("voice"), defaults.Voice, r, length).Value,
            Mouth = DelayLlama.Shape(channel.Get("mouth"), defaults.Mouth, r, length).Value,
            Knee = Ample.Language.LlamaLimit.IsLegacy(channel.Get("limit", Ample.Language.LlamaLimit.Legacy), Ample.Language.AmpleVersions.Current),
        };
    }

    // the bend of the notes of a llama channel in semitones at every sample, or null when nothing bends
    private static double[]? BendCurve(List<PitchBend.NoteBend> bends, int length)
    {
        if (bends.Count == 0) return null;
        double[] bend = new double[length];
        foreach (PitchBend.NoteBend one in bends) one.AddTo(bend);

        return bend;
    }

    /// <summary>The seed part of a llama channel: a stable hash of its name (string.GetHashCode differs per process, so a take would sound different after a restart).</summary>
    internal static ulong LlamaSeed(string name) => Ample.Audio.Random.SipHash24.Hash(0, 0, Encoding.UTF8.GetBytes(name));

    // the row of a guitar channel: strum bars (D d U u x .), then the word chords and one chord name for each bar
    private static (string[] Strums, string[] Chords) ParseGuitarRow(SeqChannel channel, SeqPattern pattern, string row)
    {
        int at = row.IndexOf(" chords ", StringComparison.Ordinal);
        string strum = at < 0 ? row : row[..at];
        string[] chords = at < 0 ? [] : row[(at + 8)..].Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        string[] bars = strum.Split(['|', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (chords.Length == 0) throw new AmpleException("AMP5380", $"The guitar row of '{channel.Name}' in the pattern '{pattern.Name}' needs chords: for example D...D.u.D.u.D.u. chords Am F.");
        if (bars.Length == 0 || bars.Any(b => b.Any(c => c is not ('.' or 'x' or 'D' or 'd' or 'U' or 'u')))) throw new AmpleException("AMP5380", $"The strums of '{channel.Name}' in the pattern '{pattern.Name}' may only hold D d U u x and . (16 steps a bar, bars separated by |).");
        return (bars, chords);
    }

    // a chord name as the notes the guitar voicing starts from: the root, then the third (minor 3, otherwise 4)
    private static int[] ChordNotes(string name, SeqChannel channel, SeqPattern pattern)
    {
        int root = name.Length > 0 ? "C.D.EF.G.A.B".IndexOf(char.ToUpperInvariant(name[0]), StringComparison.Ordinal) : -1;
        if (root < 0 || !char.IsAsciiLetterUpper(name[0])) throw new AmpleException("AMP5380", $"The chord '{name}' of '{channel.Name}' in the pattern '{pattern.Name}' is not a chord name (like C, Am, F#m, Bb7).");
        int i = 1;
        if (i < name.Length && name[i] == '#') { root++; i++; }
        else if (i < name.Length && name[i] == 'b') { root--; i++; }
        string rest = name[i..];
        int third = rest.StartsWith('m') && !rest.StartsWith("maj", StringComparison.Ordinal) ? 3 : 4;
        int pitch = 48 + (((root % 12) + 12) % 12);
        return [pitch, pitch + third];
    }

    private static void PlayStrums(ChannelBuf buf, Instrument instrument, Dictionary<(string, int), short[]> shifted, List<(int At, int[] Chord, bool Down, int Velocity, bool Mute)> events,
        int stagger, RenderRequest r, int[] silent)
    {
        SampledInstruments.RoundRobins robins = new(r.Seed);
        for (int e = 0; e < events.Count; e++)
        {
            (int at, int[] chord, bool down, int velocity, bool mute) = events[e];
            if (mute) continue;
            int until = e + 1 < events.Count ? events[e + 1].At : buf.Length;
            // in a gap between the clips of the block the strum before it stops at the bar line, as that of a guitar block does (silent: where those bars begin)
            int gap = Array.FindIndex(silent, s => s > at);
            if (gap >= 0) until = Math.Min(until, silent[gap]);
            int[] order = down ? chord : [.. Enumerable.Reverse(chord)];
            for (int i = 0; i < order.Length; i++)
            {
                int start = at + (i * stagger);
                int length = Math.Max(1, until - start + (r.SampleRate / 8));
                SampledInstruments.PlayNote(buf.Sink, instrument, shifted, order[i], velocity, robins.Next("notes"), start, length, (int)((long)velocity * 11 / 25), r.SampleRate);
            }
        }
    }


    // the gm block a channel's notes are played by (the soundfont, program and bank of the channel)
    internal static BlockNode GmBlockOf(SeqChannel channel, bool drum, BlockNode sequencer)
    {
        BlockNode block = new() { Type = "gm", Name = channel.Name };
        void Add(string name, string value) => block.Parameters.Add(new Parameter(name, value, 0));
        Add("file", channel.Get("file", SoundFontAsset.GeneralMidi));
        Add("program", drum ? "0" : channel.Get("program", "0"));
        Add("bank", drum ? "0" : channel.Get("bank", "0"));
        if (drum) Add("channel", "9");   // the renderer takes channel 10 with bank 0 as the drum kit (bank 128)
        Add("gain", "0");
        Add("limiter", "soft");
        if (SequencerMeter.GmLegacy(sequencer)) Add("meter", MidiMeter.Legacy);   // a migrated sequence of ample 1 or 2: four quarters in every bar here too
        return block;
    }

    // the controllers and bends go along in the text too (the renderer reads only the notes of it), so a channel whose events changed is not taken from the cache
    internal static byte[] GmNotesJson(List<object> notes, List<MidiPerformanceEvent> performance) =>
        JsonSerializer.SerializeToUtf8Bytes(new { notes, events = performance.Select(e => new[] { e.Sample, (int)e.Kind, e.Data1, e.Data2 }) });

    // the notes go to the General MIDI renderer of the gm block, with the soundfont, program and bank of the channel
    private static void PlayGm(ChannelBuf buf, RenderRequest r, SeqChannel channel, List<object> notes, HashSet<int> windowBars, bool drum, bool mix,
        List<MidiPerformanceEvent> performance, CancellationToken cancellationToken)
    {
        BlockNode block = GmBlockOf(channel, drum, r.Block);
        byte[] json = GmNotesJson(notes, performance);
        // the General MIDI render is exact: the same notes, soundfont, program, bank and timing always give the same audio, so a channel that did not change is not rendered again
        // the cache holds the whole gm take (both sides), so the right pass of a stereo sequencer (SampledInstruments.Stereo) reads the take the left
        // pass made instead of rendering the channel again; a wide channel (ample 3) is kept as its float take
        string? key = GmChannelCache.KeyFor(r, channel, json, windowBars, buf.Length, drum, wide: buf.Wide is not null);
        GmChannelCache.Asked();
        if (key is null || !GmChannelCache.TryGet(key, out byte[]? gmAudio))
        {
            // a 16-bit channel renders its gm part as a 16-bit take, whatever the song's take mode; a wide channel (ample 3) takes the float gm take
            RenderRequest sixteen = buf.Wide is null ? r with { FloatTakes = false, FloatAll = false } : r;
            RenderRequest request = sixteen with
            {
                Block = block,
                ActiveBars = windowBars,
                Inputs = new Dictionary<string, byte[]> { ["notes"] = json },
                PerformanceEvents = performance.Count > 0 ? [.. performance.OrderBy(e => e.Sample)] : null,
            };
            IReadOnlyList<RenderOutput> outputs = new SampledInstruments.Gm().RenderAsync(request, cancellationToken).AsTask().GetAwaiter().GetResult();
            gmAudio = outputs.First(o => o.Role == "audio").Data;
            GmChannelCache.Counted();
            if (key is not null) GmChannelCache.Put(key, gmAudio);
        }

        if (ChannelAudio.IsStereo(gmAudio!) && r.Probe is { } gmProbe) gmProbe.Seen = true;
        if (buf.Wide is not null)
        {
            (float[] gl, float[] gr, bool gs, _) = FloatTake.Decode(gmAudio);
            double[] mixed = new double[gl.Length];
            for (int i = 0; i < mixed.Length; i++) mixed[i] = (gs && r.SampleChannel == 0 ? ((double)gl[i] + gr[i]) * 0.5 : r.SampleChannel == 2 && gs ? gr[i] : gl[i]) * 32768.0;
            PlaceWide(buf.Wide, mixed, mix);
            return;
        }

        short[] audio = SampleSet.ReadWav(gmAudio, r.SampleRate, r.SampleChannel);
        Place(buf.Narrow!, audio, mix);
    }

    /// <summary>The audio of one General MIDI render goes into the channel's buffer: the first one is copied, the drum hits that follow are added to what is there.</summary>
    private static void Place(short[] buf, short[] audio, bool mix)
    {
        int count = Math.Min(audio.Length, buf.Length);
        if (!mix) { Array.Copy(audio, buf, count); return; }
        for (int i = 0; i < count; i++) buf[i] = FixedAudio.Clip((long)buf[i] + audio[i]);
    }

    private static void PlaceWide(double[] buf, double[] audio, bool mix)
    {
        int count = Math.Min(audio.Length, buf.Length);
        for (int i = 0; i < count; i++) buf[i] = mix ? buf[i] + audio[i] : audio[i];
    }

    private static void MixSample(ChannelBuf buf, short[] sample, int start, int gain, int maxLength)
    {
        if (sample.Length == 0) return;
        if (buf.Collected is not null)
        {
            buf.Collected.Add(new MixHit(start, sample, gain, maxLength, 0, 0));
            return;
        }

        int count = Math.Min(Math.Min(sample.Length, maxLength), buf.Length - start);
        for (int i = 0; i < count; i++)
        {
            int at = start + i;
            if (at < 0) continue;
            if (buf.Wide is not null) buf.Wide[at] += (double)sample[i] * gain / 32768.0;
            else buf.Add(at, (long)sample[i] * gain >> 15);
        }
    }

    private static void PlaySet(ChannelBuf buf, Instrument instrument, Dictionary<(string, int), short[]> shifted, int midi, int velocity, int counter, int start, int length, int sampleRate) =>
        SampledInstruments.PlayNote(buf.Sink, instrument, shifted, midi, velocity, counter, start, length, velocity * 160, sampleRate);

    // a built-in tone: a wave with a short attack and a release, so it needs no files
    /// <summary>One channel's sum: 16-bit with a clip at every add (as before), or wide (ample 3) with no clip, at the 16-bit scale.</summary>
    private sealed class ChannelBuf
    {
        public ChannelBuf(int length, bool wide)
        {
            if (wide) Wide = new double[length];
            else Narrow = new short[length];
        }

        private ChannelBuf(int length)
        {
            Collected = new SampledInstruments.HitSink(null);
            collectedLength = length;
        }

        public ChannelBuf(short[] narrow) => Narrow = narrow;

        private readonly int collectedLength;

        /// <summary>Gets the hits kept instead of mixed (a channel gathered for the streaming twin), or null.</summary>
        public SampledInstruments.HitSink? Collected { get; }

        public static ChannelBuf Collecting(int length) => new(length);

        public ChannelBuf(double[] wide) => Floats = wide;

        public short[]? Narrow { get; }

        public double[]? Wide { get; }

        public double[]? Floats { get; }

        public int Length => Collected is not null ? collectedLength : Narrow?.Length ?? Wide?.Length ?? Floats!.Length;

        public SampledInstruments.HitSink Sink => Collected ?? new(Narrow, Wide);

        public double At(int i) => Floats is not null ? Floats[i] : Wide is not null ? Wide[i] : Narrow![i];

        public void Add(int at, long v)
        {
            if (Wide is not null) Wide[at] += v;
            else Narrow![at] = FixedAudio.Clip(Narrow[at] + v);
        }
    }

    private static void PlayTone(ChannelBuf buf, string wave, int midi, int velocity, int start, int length, int rate, long step)
    {
        if (buf.Collected is not null)
        {
            buf.Collected.Add(new SequenceToneHit(wave, midi, velocity, start, length, rate, step));
            return;
        }

        uint inc = FixedAudio.Increment(midi, rate), phase = 0;
        int attack = Math.Max(1, rate * 4 / 1000), release = Math.Max(1, rate * 50 / 1000), total = length + release;
        long amp = Math.Clamp(velocity, 1, 127) * step;
        for (int i = 0; i < total && start + i < buf.Length; i++)
        {
            phase += inc;
            if (start + i < 0) continue;
            int shape = wave switch { "saw" => FixedAudio.Saw(phase), "triangle" => FixedAudio.Triangle(phase), _ => FixedAudio.Square(phase) };
            long env = i < attack ? (long)i * 32768 / attack : i < length ? 32768 : (long)(total - i) * 32768 / release;
            if (buf.Wide is not null) buf.Wide[start + i] += shape * (double)amp / 32768.0 * env / 32768.0 * 4;
            else buf.Add(start + i, (shape * amp >> 15) * env / 32768 * 4);
        }
    }
}

/// <summary>The audio of General MIDI channels that were rendered in this session, so an unchanged channel of a big score is not rendered again when another channel (or the lane of one) is. In memory only and bounded: it is a speed-up, the take of the block stays the record.</summary>
internal static class GmChannelCache
{
    private const long BudgetBytes = 384L * 1024 * 1024;
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (byte[] Take, LinkedListNode<string> Order)> Entries = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> Recent = new();
    private static long bytes;

    /// <summary>Everything that decides the audio of the channel, or null when the soundfont cannot be found (the renderer then reports it).</summary>
    public static string? KeyFor(RenderRequest r, SeqChannel channel, byte[] notesJson, HashSet<int> windowBars, int length, bool drum, bool wide)
    {
        string file = channel.Get("file", SoundFontAsset.GeneralMidi);
        string path = SoundFontAsset.Resolve(r.ProjectRoot, r.AmpleRoot, file);
        if (!File.Exists(path) && string.Equals(file, SoundFontAsset.TemplateDefault, StringComparison.Ordinal)) path = SoundFontAsset.Resolve(r.ProjectRoot, r.AmpleRoot, SoundFontAsset.GeneralMidi);
        if (!File.Exists(path)) return null;
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Put(string text) { hash.AppendData(Encoding.UTF8.GetBytes(text)); hash.AppendData([0]); }
        SampledInstruments.Gm renderer = new();
        Put(drum ? "gm-channel/2/drum" : "gm-channel/2");   // 2: the whole take, both sides (not one side per pass)
        Put(wide ? "float" : "16-bit");
        Put(r.AmpleVersion.ToString(CultureInfo.InvariantCulture));
        Put(wide && r.FloatAll ? "float-all" : string.Empty);
        Put(renderer.Id + "@" + renderer.Version);
        Put(FileHashCache.Sha256Hex(path));
        Put(channel.Get("program", "0"));
        Put(channel.Get("bank", "0"));
        Put(SequencerMeter.GmLegacy(r.Block) ? MidiMeter.Legacy : string.Empty);
        Put(r.SampleRate.ToString(CultureInfo.InvariantCulture));
        Put(r.SamplesPerBar.ToString(CultureInfo.InvariantCulture));
        if (r.Span is not null) Put(r.BeatsPerBar.ToString(CultureInfo.InvariantCulture));   // the whole block is one bar there, of this many beats
        Put(r.FirstBar.ToString(CultureInfo.InvariantCulture));
        Put(r.BarCount.ToString(CultureInfo.InvariantCulture));
        Put(length.ToString(CultureInfo.InvariantCulture));
        Put(string.Join(',', windowBars.Order()));
        Put(r.MidiTempoMap is { Count: > 0 } tempos ? string.Join(';', tempos.Select(t => t.Tick.ToString(CultureInfo.InvariantCulture) + ':' + t.MicrosecondsPerQuarter.ToString(CultureInfo.InvariantCulture))) : string.Empty);
        Put(r.Settings is { Count: > 0 } settings ? string.Join(';', settings.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + '=' + p.Value)) : string.Empty);
        hash.AppendData(notesJson);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>Gets or sets a counter of the gm renders in this flow (tests: how many times a channel was rendered); null counts nothing.</summary>
    internal static AsyncLocal<StrongBox<int>?> Renders { get; } = new();

    /// <summary>Gets or sets a counter of the times a gm channel was played in this flow (rendered or found again); null counts nothing.</summary>
    internal static AsyncLocal<StrongBox<int>?> Asks { get; } = new();

    /// <summary>Counts one gm channel that was played, in the counter of this flow, if there is one.</summary>
    internal static void Asked()
    {
        if (Asks.Value is { } box) Interlocked.Increment(ref box.Value);
    }

    /// <summary>Counts one gm render in the counter of this flow, if there is one.</summary>
    internal static void Counted()
    {
        if (Renders.Value is { } box) Interlocked.Increment(ref box.Value);
    }

    /// <summary>Gets the gm take of a channel; the caller only reads it.</summary>
    public static bool TryGet(string key, out byte[]? take)
    {
        lock (Gate)
        {
            if (Entries.TryGetValue(key, out var entry))
            {
                Recent.Remove(entry.Order);
                Recent.AddFirst(entry.Order);
                take = entry.Take;
                return true;
            }
        }

        take = null;
        return false;
    }

    public static void Put(string key, byte[] take)
    {
        long size = take.Length;
        if (size > BudgetBytes / 2) return;   // one channel that big would push everything else out
        lock (Gate)
        {
            if (Entries.ContainsKey(key)) return;
            while (bytes + size > BudgetBytes && Recent.Last is { } oldest)
            {
                bytes -= Entries[oldest.Value].Take.Length;
                Entries.Remove(oldest.Value);
                Recent.RemoveLast();
            }

            Entries[key] = ((byte[])take.Clone(), Recent.AddFirst(key));
            bytes += size;
        }
    }

    /// <summary>Empties the cache (tests).</summary>
    public static void Clear() { lock (Gate) { Entries.Clear(); Recent.Clear(); bytes = 0; } }
}
