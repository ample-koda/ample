using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>What an action on an instrument makes of the song.</summary>
/// <param name="Song">The new text of the song, or null when nothing can be made.</param>
/// <param name="Files">New sample files, by their path in the project.</param>
/// <param name="Lost">What does not translate, one sentence each.</param>
/// <param name="Problem">Why nothing can be made, or null.</param>
/// <param name="Block">The new block.</param>
public sealed record TrackerSongAction(string? Song, IReadOnlyList<(string Path, byte[] Bytes)> Files, IReadOnlyList<string> Lost, string? Problem = null, string Block = "");

/// <summary>The bridges from an instrument of a module to blocks of the song, each one step of Undo: play it with an AMPLE instrument, play notes of the song with it, and make a
/// sampler of it. Nothing here writes: it gives the text and the files.</summary>
/// <param name="parse">Reads a song.</param>
/// <param name="spec">The block types.</param>
public sealed partial class TrackerSongActions(Func<string, AmpleDocument> parse, SpecData spec)
{
    private const int MostLanes = 4;   // the note outputs of a tracker block

    private const string Phrase = "  melody c4:1:96 e4:1:96 g4:1:96 c5:1:96\n  bars 1\n";

    /// <summary>Lets an AMPLE instrument play what an instrument of the module played: the module is silent there and gives its notes.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The tracker block.</param>
    /// <param name="instrument">The instrument, from 1.</param>
    /// <param name="type">synth, sampler or another instrument block with a <c>notes</c> input.</param>
    /// <returns>The song with the lines and the new block.</returns>
    public TrackerSongAction PlayWithBlock(string song, string block, int instrument, string type)
    {
        AmpleDocument doc = parse(song);
        if (Of(doc, block) is not { } node) return Refused($"The song has no tracker {block}.");
        string what = "ins:" + N(instrument), lanes = Value(node, "note-lanes"), outside = Value(node, "outside");
        string[] parts = lanes.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string? lane = parts.Where(p => p.EndsWith("=" + what, StringComparison.Ordinal)).Select(p => p.Split('=')[0]).FirstOrDefault();
        if (lane is null)
        {
            HashSet<string> used = [.. parts.Select(p => p.Split('=')[0])];
            lane = Enumerable.Range(1, MostLanes).Select(i => "notes" + N(i)).FirstOrDefault(n => !used.Contains(n));
            if (lane is null) return Refused("All four note outputs are in use. A second tracker block with the same file has four more.");
            lanes = $"{lanes} {lane}={what}".Trim();
        }

        if (!outside.Split('+', StringSplitOptions.TrimEntries).Contains(what)) outside = outside.Length == 0 ? what : outside + "+" + what;
        (string? text, string? error) = Edits.WithParameters(doc, song, block, [("note-lanes", lanes), ("outside", outside)], parse, spec);
        if (text is null) return Refused(error ?? "The lines of the block could not be written.");
        string name = FreeName(doc, $"{block}_ins{N(instrument)}");
        EditResult added = Edits.AddBlock(parse(text), spec, type, name);
        if (!added.Ok) return Refused(added.Error!);
        text = Edits.Apply(text, added.Edits);
        EditResult wire = Edits.Connect(parse(text), spec, block, lane, name, "notes");
        return wire.Ok ? ToMaster(Edits.Apply(text, wire.Edits), name, [], []) : Refused(wire.Error!);
    }

    /// <summary>Lets an instrument of the module play notes of the song.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The tracker block.</param>
    /// <param name="instrument">The instrument.</param>
    /// <returns>The song with a second block that plays only the notes that come in, and a clip for them.</returns>
    public TrackerSongAction UseInSong(string song, string block, int instrument)
    {
        AmpleDocument doc = parse(song);
        if (Of(doc, block) is not { } node) return Refused($"The song has no tracker {block}.");
        string name = FreeName(doc, $"{block}_play{N(instrument)}"), clip = FreeName(doc, name + "_notes");
        StringBuilder text = new();
        text.Append(CultureInfo.InvariantCulture, $"midi-clip {Edits.Quote(clip)} {{\n{Phrase}}}\n\ntracker {Edits.Quote(name)} {{\n");
        string file = Value(node, "file");
        if (file.Length > 0)
        {
            text.Append("  file ").Append(file).Append('\n');
        }
        else if (EmbeddedText.Find(song, node.Line, "source") is { } part)
        {
            text.Append("  source {\n");
            foreach (string line in part.Text.TrimEnd().Split('\n')) text.Append(string.IsNullOrWhiteSpace(line) ? string.Empty : "    " + line.TrimEnd('\r')).Append('\n');
            text.Append("  }\n");
        }
        else
        {
            return Refused("The block has no module.");
        }

        text.Append(CultureInfo.InvariantCulture, $"  play notes\n  instrument {N(instrument)}\n  from {Edits.Quote(clip)}.notes -> notes\n}}");
        EditResult added = Edits.InsertBlocks(doc, text.ToString());
        return added.Ok ? ToMaster(Edits.Apply(song, added.Edits), name, [], []) : Refused(added.Error!);
    }

    /// <summary>Makes a sampler with the samples, key ranges and loops of an instrument.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The tracker block.</param>
    /// <param name="module">The module.</param>
    /// <param name="instrument">The instrument, or the sample when the module has no instruments.</param>
    /// <param name="folder">The folder for the sample files.</param>
    /// <param name="free">Gives a path that no file has.</param>
    /// <returns>The song with the sampler, its files and what does not translate.</returns>
    public TrackerSongAction MakeSampler(string song, string block, TrackerModule module, int instrument, string folder, Func<string, string?> free) =>
        MakeSampler(song, block, module, instrument, folder, free, Phrase, true, false);

    // the same with other notes: the lines inside the midi-clip. perChannel: a note says which channel it is on, so a new note can meet the ones before it there.
    // struck: the velocities of the notes hold the volume of the sample already (TrackerNotes), so the block does not turn it down again
    internal TrackerSongAction MakeSampler(
        string song, string block, TrackerModule module, int instrument, string folder, Func<string, string?> free, string notes, bool perChannel, bool struck)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(free);
        AmpleDocument doc = parse(song);
        bool instruments = module.ByInstruments;
        if (instrument < 1 || instrument > (instruments ? module.Instruments.Length : module.Samples.Length)) return Refused("There is no such instrument.");
        TrackerInstrument sound = instruments ? module.Instruments[instrument - 1] : new TrackerInstrument
        {
            Name = module.Samples[instrument - 1].Name,
            Map = [.. Enumerable.Range(TrackerNote.Min, TrackerNote.Max).Select(n => new NoteMapEntry((byte)n, (ushort)instrument))],
        };
        TrackerSample[] played = [.. Ranges(sound.Map).Select(r => r.Sample).Distinct().Where(n => n <= module.Samples.Length).Select(n => module.Samples[n - 1])];
        if (played.Any(s => s.Opl is not null) && played.All(s => s.Opl is not null || s.Frames == 0)) return MakeOpl(song, doc, block, module, instrument, sound, folder, free, notes, struck);
        List<string> lost = [];
        Dictionary<int, string> files = [];
        List<(string, byte[])> made = [];
        StringBuilder zones = new();
        int zone = 0;
        string held = Held([.. played.Where(s => s.Opl is null && s.Frames > 0)]);
        foreach ((int from, int to, int number, int shift) in Ranges(sound.Map))
        {
            if (number > module.Samples.Length) continue;
            TrackerSample s = module.Samples[number - 1];
            if (s.Opl is not null || s.Frames == 0)
            {
                Lose(s.Opl is not null ? $"Sample {N(number)} is an FM sound; a sampler cannot play it." : $"Sample {N(number)} is empty.");
                continue;
            }

            if (!files.TryGetValue(number, out string? path))
            {
                path = free($"{folder}/{number.ToString("00", CultureInfo.InvariantCulture)}-{TrackerNewFiles.SafeStem(s.Name.Length > 0 ? s.Name : "sample")}.wav");
                if (path is null) return Refused("There are too many files with this name.");
                files[number] = path;
                made.Add((path, WavOf(s)));
            }

            zones.Append(CultureInfo.InvariantCulture, $"  zone {N(++zone)} {{\n    file {Written(path)}\n");
            zones.Append(CultureInfo.InvariantCulture, $"    keys {N(from - 1)}-{N(to - 1)}\n    root {N(Math.Clamp(60 - shift - s.RelativeNote, 0, 127))}\n");
            int cents = (int)Math.Round(s.Finetune * 100 / 128.0, MidpointRounding.AwayFromZero);
            if (cents != 0) zones.Append(CultureInfo.InvariantCulture, $"    tune {N(cents)} cents\n");
            double level = LevelOf(s, sound, struck);
            // sample-math-ok: a number that is rounded into the text of the song, not a sample
            if (level is > 0 and not 1) zones.Append(CultureInfo.InvariantCulture, $"    gain {F(20 * Math.Log10(level))} dB\n");
            // with a loop for the held key in a section of its own, the loop of the zone is the one after it
            if ((held.Length > 0 ? s.Loop : s.Sustain ?? s.Loop) is { } loop && loop.End > loop.Start)
            {
                zones.Append(CultureInfo.InvariantCulture, $"    loop {{\n      mode {(loop.Kind == LoopKind.PingPong ? "ping-pong" : "forward")}\n");
                string release = held.Length > 0 || s.Sustain is null ? "loop" : "play-on";
                zones.Append(CultureInfo.InvariantCulture, $"      start {Ms(loop.Start, s.C5Rate)}\n      end {Ms(loop.End, s.C5Rate)}\n");
                zones.Append(CultureInfo.InvariantCulture, $"      release {release}\n    }}\n");
            }

            zones.Append("  }\n");
            if (s.Vibrato.Depth > 0) Lose("The vibrato of the samples.");
            if (held.Length == 0 && s.Sustain is not null && s.Loop is not null)
                Lose($"Sample {N(number)} has two loops and the other samples do not have the same one; the one while the key is down is used.");
        }

        if (zone == 0) return Refused(lost.Count > 0 ? lost[0] : "This instrument has no sample.");
        if (sound.PanEnvelope.On) Lose("The pan envelope.");
        if (sound.PitchEnvelope.On) Lose(sound.PitchEnvelope.IsFilter ? "The filter envelope." : "The pitch envelope.");
        if (sound.Cutoff is not null) Lose("The filter.");
        if (sound.RandomVolume + sound.RandomPan + sound.RandomCutoff + sound.RandomResonance > 0) Lose("The random changes per note.");
        string name = FreeName(doc, sound.Name.Length > 0 ? TrackerNewFiles.SafeStem(sound.Name).Replace(' ', '_') : $"{block}_ins{N(instrument)}"), clip = FreeName(doc, name + "_notes");
        int tempo = module.Sequences.Length > 0 ? module.Sequences[0].Tempo : 1250000;
        string amp = Amp(sound, tempo, Lose), rules = string.Empty, tuning = string.Empty;
        if (perChannel) rules = Rules(sound, tempo, Lose);
        else Lose("What a new note does to the one before it: the instrument plays on more channels than a clip has.");
        if (TuningOf(module, sound) is { } scale)
        {
            if (Scale(scale, Lose) is { } text)
            {
                string? path = free($"{folder}/{TrackerNewFiles.SafeStem(scale.Name.Length > 0 ? scale.Name : "tuning")}.scl");
                if (path is null) return Refused("There are too many files with this name.");
                made.Add((path, Encoding.UTF8.GetBytes(text)));
                tuning = $"    tuning {Written(path)}\n    tuning-root {N(ScaleRoot)}\n";
            }

            if (Ranges(sound.Map).Any(r => r.Shift != 0)) Lose("The tuning of the keys that play another note than their own.");
        }

        string voice = rules.Length + tuning.Length > 0 ? $"  voice {{\n{rules}{tuning}  }}\n" : string.Empty;
        EditResult added = Edits.InsertBlocks(
            doc, $"midi-clip {Edits.Quote(clip)} {{\n{notes}}}\n\nsampler {Edits.Quote(name)} {{\n  mode hold\n{zones}{held}{amp}{voice}  from {Edits.Quote(clip)}.notes -> notes\n}}");
        return added.Ok ? ToMaster(Edits.Apply(song, added.Edits), name, made, lost) : Refused(added.Error!);

        void Lose(string line)
        {
            if (!lost.Contains(line)) lost.Add(line);
        }
    }

    // sample-math-ok: a number for the text of the song, not a sample
    private static double LevelOf(TrackerSample s, TrackerInstrument sound, bool struck) => (struck ? 1 : s.Volume / 64.0) * (s.GlobalVolume / 64.0) * (sound.GlobalVolume / 128.0);

    /// <summary>The key ranges of a map that play one sample at one distance.</summary>
    /// <param name="map">The map, a key per entry.</param>
    /// <returns>First and last key (1 to 120), the sample, and how much higher than the key it plays.</returns>
    public static IReadOnlyList<(int From, int To, int Sample, int Shift)> Ranges(ImmutableArray<NoteMapEntry> map)
    {
        List<(int From, int To, int Sample, int Shift)> all = [];
        if (map.IsDefaultOrEmpty) return all;
        for (int i = 0; i < map.Length; i++)
        {
            int key = i + TrackerNote.Min, sample = map[i].Sample, shift = map[i].Note - key;
            if (sample == 0 || map[i].Note < TrackerNote.Min || map[i].Note > TrackerNote.Max) continue;
            if (all.Count > 0 && all[^1] is var last && last.To == key - 1 && last.Sample == sample && last.Shift == shift) all[^1] = last with { To = key };
            else all.Add((key, key, sample, shift));
        }

        return all;
    }

    /// <summary>The sound of a sample as a WAV at its own rate.</summary>
    /// <param name="sample">The sample.</param>
    /// <returns>The file.</returns>
    public static byte[] WavOf(TrackerSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        ReadOnlySpan<short> data = sample.Data.Span;
        if (sample.Encoding == SampleEncoding.Pcm8)
        {
            // a sample of 8 bits holds -128 to 127
            short[] wide = new short[data.Length];
            for (int i = 0; i < wide.Length; i++) wide[i] = (short)(data[i] * 256);
            data = wide;
        }

        if (sample.Channels < 2) return Wav.Encode(data, sample.C5Rate);
        short[] left = new short[sample.Frames], right = new short[sample.Frames];
        for (int i = 0; i < sample.Frames; i++) (left[i], right[i]) = (data[i * 2], data[(i * 2) + 1]);
        return StereoWav.Encode(new StereoBuffer(left, right), sample.C5Rate);
    }

    // the volume envelope as the four values that a sampler has; ticks at the first tempo of the song
    private static string Amp(TrackerInstrument sound, int tempo, Action<string> lose)
    {
        TrackerEnvelope e = sound.VolumeEnvelope;
        double tick = 2500.0 / (Math.Max(10000, tempo) / 10000.0);
        // 65,536 goes down by twice the fade-out per tick
        if (!e.On || e.Points.Length < 2) return sound.Fadeout <= 0 ? string.Empty : $"  amp {{\n    release {F(32768.0 / sound.Fadeout * tick)} ms\n  }}\n";
        int hold = e.Sustain?.Start ?? e.Points.Length - 1, top = 0;
        for (int i = 1; i <= hold; i++) if (e.Points[i].Value > e.Points[top].Value) top = i;
        double attack = e.Points[top].Tick * tick, decay = (e.Points[hold].Tick - e.Points[top].Tick) * tick, release = (e.Points[^1].Tick - e.Points[hold].Tick) * tick;
        if (e.Points.Length > 4 || e.Loop is not null) lose("The volume envelope is made simpler: attack, decay, sustain and release.");
        return $"  amp {{\n    attack {F(attack)} ms\n    decay {F(decay)} ms\n    sustain {F(e.Points[hold].Value * 100.0 / 64)} %\n    release {F(Math.Max(1, release))} ms\n  }}\n";
    }

    // the sound goes to the master, or to a free place of the mixer before it; a song where none is free says so
    internal TrackerSongAction ToMaster(string song, string name, IReadOnlyList<(string, byte[])> files, IReadOnlyList<string> lost, string output = "audio")
    {
        AmpleDocument doc = parse(song);
        if (doc.Blocks.FirstOrDefault(b => b.Type == "master") is not { } master) return new(song, files, lost, null, name);
        BlockNode? mixer = master.Froms.Select(f => doc.Blocks.FirstOrDefault(b => b.Name == f.Block)).FirstOrDefault(b => b?.Type == "mixer");
        string[] places = mixer is null ? ["audio"] : [.. Enumerable.Range(1, 64).Select(i => "audio" + N(i))];
        foreach (string place in places)
        {
            EditResult wire = Edits.Connect(doc, spec, name, output, (mixer ?? master).Name, place);
            if (wire.Ok) return new(Edits.Apply(song, wire.Edits), files, lost, null, name);
        }

        return new(song, files, [.. lost, $"{name} has no wire yet: {(mixer is null ? "put a mixer before the master" : "the mixer has no free place")}."], null, name);
    }

    private static BlockNode? Of(AmpleDocument doc, string block) => doc.Blocks.FirstOrDefault(b => b.Name == block && b.Type == "tracker");

    private static string Value(BlockNode node, string name) => Comments.WithoutTrailing(node.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim();

    internal static string FreeName(AmpleDocument doc, string wanted)
    {
        string name = wanted;
        for (int i = 2; doc.Blocks.Any(b => b.Name == name); i++) name = wanted + "_" + N(i);
        return name;
    }

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static string F(double n) => n.ToString("0.####", CultureInfo.InvariantCulture);

    private static string Ms(int frame, int rate) => F(frame * 1000.0 / rate) + " ms";

    private static TrackerSongAction Refused(string problem) => new(null, [], [], problem);
}
