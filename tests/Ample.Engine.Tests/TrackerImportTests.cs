using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Engine.Engine;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>A module comes into a song: as the file it is, as a text that can be edited, or as clips and samplers. Everything is worked out first and written after that, all or nothing.</summary>
public sealed class TrackerImportTests
{
    private const string Song = "composition \"host\" { ample 4  tempo 125  master-seed 1 }\n\nmixer mix {\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static TrackerImporter Importer => new(EngineRig.Parse, EngineRig.Spec);

    private static TrackerImportResult Import(TrackerRig rig, string file, byte[] bytes, TrackerImportOptions options, string? song = Song)
    {
        (TrackerImportSource source, _) = TrackerFacts.Read(file, null, bytes, CancellationToken.None);
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);
        return Importer.Import(source, options, song, wanted =>
        {
            string? path = TrackerNewFiles.Free(rig.Root, wanted, taken);
            if (path is not null) taken.Add(path);
            return path;
        }, CancellationToken.None);
    }

    private static TrackerImportSource TextSource(string name) => new(name + ".it", null, [], TrackerSongs.Load(name).Module);

    private static TrackerImportResult FromText(TrackerRig rig, string name, TrackerImportOptions options) =>
        Importer.Import(TextSource(name), options, Song, wanted => TrackerNewFiles.Free(rig.Root, wanted), CancellationToken.None);

    public static TheoryData<TrackerFormat> Formats => [TrackerFormat.Mod, TrackerFormat.S3m, TrackerFormat.Xm, TrackerFormat.It, TrackerFormat.Mptm];

    [Theory, Trait("Tracker", "I-01"), Trait("Tracker", "I-02")]
    [MemberData(nameof(Formats))]
    public async Task The_original_is_one_block_and_the_same_file_and_it_can_be_taken_out_again(TrackerFormat format)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync();
        byte[] bytes = TrackerSongs.ModuleFile(s => s.Format == format);
        TrackerImportResult made = Import(rig, "My Song." + format.ToString().ToLowerInvariant(), bytes, new TrackerImportOptions());
        Assert.Null(made.Problem);
        (string path, byte[] written) = Assert.Single(made.Files);
        Assert.Equal(bytes, written);
        Assert.Single(made.Blocks);
        Assert.Null(TrackerNewFiles.Write(rig.Root, made.Files));
        AmpleDocument doc = TrackerRig.Parse(made.Song!);
        BlockNode block = Assert.Single(doc.Blocks, b => b.Type == "tracker");
        Assert.Contains(doc.Blocks.Single(b => b.Type == "mixer").Froms, f => f.Block == block.Name);
        await rig.BuildAsync(made.Song!);

        TrackerLoaded loaded = TrackerFiles.TryLoad(BuildFiles.Of(rig.Root, null), block, TrackerLimits.Default, CancellationToken.None).Loaded!;
        TrackerExportPlan plan = TrackerExporter.Plan(loaded, "again", "original", 1, CancellationToken.None);
        Assert.Empty(plan.Losses);
        Assert.Equal(bytes, Assert.Single(TrackerExporter.Write(loaded, plan, null, 1, CancellationToken.None)).Bytes);
        Assert.StartsWith("trackers/", path, StringComparison.Ordinal);
    }

    [Theory, Trait("Tracker", "I-05")]
    [InlineData("tiny")]
    [InlineData("two")]
    public async Task As_tracks_every_instrument_is_a_clip_and_a_sampler_that_start_where_the_module_does(string name)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync(name);
        TrackerLoaded loaded = TrackerSongs.Load(name);
        TrackerImportResult made = FromText(rig, name, new TrackerImportOptions(TrackerImportMode.Tracks));
        Assert.Null(made.Problem);
        AmpleDocument doc = TrackerRig.Parse(made.Song!);
        TrackerPlan plan = TrackerPlayer.Prepare(loaded.Module, new TrackerPlayOptions(), TrackerLimits.Default, CancellationToken.None);
        ILookup<int, TrackerNoteEvent> played = TrackerNotes.Events(plan, CancellationToken.None).ToLookup(e => e.Instrument);
        BlockNode[] clips = [.. doc.Blocks.Where(b => b.Type == "midi-clip")];
        Assert.Equal(played.Count, clips.Length);
        Assert.Equal(played.Count, doc.Blocks.Count(b => b.Type == "sampler"));
        List<long[]> starts = [];
        foreach (BlockNode clip in clips)
        {
            IReadOnlyList<PipeNote> notes = await TrackerFromSong.NotesAsync(doc, clip.Name, "", BuildFiles.Of(rig.Root, null), EngineRig.Spec, CancellationToken.None);
            // a quarter note is four rows at tempo 125
            starts.Add([.. notes.Select(n => (long)Math.Round(n.At * 4.0 * TrackerSongs.Row / NotePipeline.Beat)).Order()]);
        }

        foreach (IGrouping<int, TrackerNoteEvent> group in played)
        {
            long[] wanted = [.. group.Select(e => (long)e.Frame).Order()];
            Assert.Contains(starts, s => s.Length == wanted.Length && s.Zip(wanted).All(p => Math.Abs(p.First - p.Second) <= 1));
        }

        Assert.Null(TrackerNewFiles.Write(rig.Root, made.Files));
        await rig.BuildAsync(made.Song!);
    }

    [Fact, Trait("Tracker", "I-06")]
    public async Task A_name_that_is_taken_gets_a_number_and_nothing_is_overwritten()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        string there = Path.Combine(rig.Root, "trackers", "tiny.ampletracker"), before = File.ReadAllText(there);
        TrackerImportResult made = FromText(rig, "tiny", new TrackerImportOptions(TrackerImportMode.Edit));
        Assert.Contains(made.Files, f => f.Path == "trackers/tiny-2.ampletracker");
        Assert.Null(TrackerNewFiles.Write(rig.Root, made.Files));
        Assert.Equal(before, File.ReadAllText(there));
        await rig.BuildAsync(made.Song!);

        // and a file that came in between is not overwritten either: then none is written
        TrackerImportResult again = FromText(rig, "tiny", new TrackerImportOptions(TrackerImportMode.Edit));
        string late = Path.Combine(rig.Root, again.Files[^1].Path.Replace('/', Path.DirectorySeparatorChar));
        File.WriteAllText(late, "mine");
        Assert.NotNull(TrackerNewFiles.Write(rig.Root, again.Files));
        Assert.Equal("mine", File.ReadAllText(late));
        Assert.All(again.Files.Take(again.Files.Count - 1), f => Assert.False(File.Exists(Path.Combine(rig.Root, f.Path.Replace('/', Path.DirectorySeparatorChar)))));
    }

    [Fact, Trait("Tracker", "I-07")]
    public async Task When_the_third_file_cannot_be_written_none_stays()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.Root, "samples", "c.wav"));   // a folder with the name of the third file
        (string, byte[])[] files = [("samples/a.wav", [1]), ("samples/b.wav", [2]), ("samples/c.wav", [3]), ("samples/d.wav", [4]), ("samples/e.wav", [5])];
        Assert.NotNull(TrackerNewFiles.Write(rig.Root, files));
        Assert.Empty(Directory.GetFiles(Path.Combine(rig.Root, "samples")));
        Assert.NotNull(TrackerNewFiles.Write(rig.Root, [("../out.wav", [1])]));
        Assert.NotNull(TrackerNewFiles.Write(rig.Root, [(".ample/out.wav", [1])]));
        Assert.False(File.Exists(Path.Combine(rig.Root, "..", "out.wav")));
    }

    [Fact, Trait("Tracker", "I-08")]
    public async Task The_tempo_of_the_module_is_taken_over()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        TrackerImportResult made = FromText(rig, "tiny", new TrackerImportOptions(TakeTempo: true));
        Assert.Contains("tempo 125", made.Song!.Split('\n')[0], StringComparison.Ordinal);
        Assert.Empty(made.Lost);
        Assert.Equal((125.0, 4, 0), TrackerImporter.Tempo(TrackerSongs.Load("tiny").Module, 1, CancellationToken.None));
        Assert.Equal(1, TrackerImporter.Tempo(TrackerSongs.Load("turns").Module, 1, CancellationToken.None)!.Value.Changes);
    }

    [Fact, Trait("Tracker", "I-16")]
    public async Task All_order_lists_are_a_block_each_over_one_file()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("subs");
        TrackerImportResult made = FromText(rig, "subs", new TrackerImportOptions(TrackerImportMode.Edit, Subsong: 0));
        Assert.Equal(["subs_1", "subs_2"], made.Blocks);
        Assert.Single(made.Files, f => f.Path.EndsWith(".ampletracker", StringComparison.Ordinal));
        BlockNode[] blocks = [.. TrackerRig.Parse(made.Song!).Blocks.Where(b => b.Type == "tracker")];
        Assert.Single(blocks.Select(b => b.Parameters.First(p => p.Name == "file").Value).Distinct());
        Assert.Equal("1", blocks[1].Parameters.First(p => p.Name == "subsong").Value.Trim());
        Assert.NotNull(FromText(rig, "subs", new TrackerImportOptions(Subsong: 3)).Problem);
    }

    [Theory, Trait("Tracker", "I-15")]
    [InlineData("tiny", 1)]
    [InlineData("nna", 1)]
    public async Task A_sampler_of_an_instrument_has_its_zones_and_loops_and_says_what_is_lost(string name, int instrument)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync(name);
        TrackerModule module = TrackerSongs.Load(name).Module;
        string song = TrackerRig.Song(name);
        TrackerSongAction made = new TrackerSongActions(EngineRig.Parse, EngineRig.Spec).MakeSampler(song, "t", module, instrument, "trackers/kit", p => TrackerNewFiles.Free(rig.Root, p));
        Assert.Null(made.Problem);
        AmpleDocument doc = TrackerRig.Parse(made.Song!);
        BlockNode sampler = Assert.Single(doc.Blocks, b => b.Type == "sampler");
        TrackerSample sample = module.Samples[made.Files.Count == 0 ? 0 : int.Parse(Path.GetFileName(made.Files[0].Path)[..2], System.Globalization.CultureInfo.InvariantCulture) - 1];
        Assert.Contains("zone 1", made.Song!, StringComparison.Ordinal);
        Assert.Equal(sample.Loop is not null || sample.Sustain is not null, made.Song!.Contains("loop {", StringComparison.Ordinal));
        // a note ends where the module ends it, and what a new note does is an option of the sampler: an instrument that plays on says nothing
        Assert.Equal("hold", sampler.Parameters.Single(p => p.Name == "mode").Value.Trim());
        Assert.Equal(name != "nna", made.Song!.Contains("new-note cut", StringComparison.Ordinal));
        Assert.DoesNotContain(made.Lost, l => l.StartsWith("What a new note does", StringComparison.Ordinal));
        Assert.Null(TrackerNewFiles.Write(rig.Root, made.Files));
        await rig.BuildAsync(made.Song!);
        Assert.Equal(sampler.Name, made.Block);
        (short[] samples, int rate) = Wav.Decode(made.Files[0].Bytes);
        Assert.Equal((sample.Frames, sample.C5Rate), (samples.Length, rate));
    }

    private static string? Option(BlockNode block, string section, string option) =>
        block.Sections.SingleOrDefault(s => s.Kind == section)?.Parameters.SingleOrDefault(p => p.Name == option)?.Value.Trim().Trim('"');

    [Fact, Trait("Tracker", "FN-12")]
    public async Task Two_loops_the_rules_of_a_new_note_and_a_tuning_come_along()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("nna");
        TrackerModule plain = TrackerSongs.Load("nna").Module;
        double[] nineteen = [.. Enumerable.Range(0, 19).Select(i => Math.Pow(2, i / 19.0))];
        TrackerModule module = plain with
        {
            // 441 frames are 10 ms
            Samples = plain.Samples.SetItem(0, plain.Samples[0] with { Sustain = new TrackerLoop(441, 882, LoopKind.PingPong), Loop = new TrackerLoop(882, 1323) }),
            Instruments = plain.Instruments.SetItem(0, plain.Instruments[0] with
            {
                Map = [.. plain.Instruments[0].Map.Select(m => m with { Sample = 1 })],
                Nna = NewNoteAction.Fade,
                Dct = DuplicateCheck.Note,
                Dca = DuplicateAction.Off,
                Fadeout = 64,
                Tuning = 1,
            }),
            Tunings = [new TrackerTuning("Nineteen", TuningKind.Geometric, 0, [.. nineteen], 19, 2, 0, [])],
        };
        TrackerSongAction made = new TrackerSongActions(EngineRig.Parse, EngineRig.Spec).MakeSampler(
            TrackerRig.Song("nna"), "t", module, 1, "trackers/kit", p => TrackerNewFiles.Free(rig.Root, p));
        Assert.Null(made.Problem);
        BlockNode sampler = Assert.Single(TrackerRig.Parse(made.Song!).Blocks, b => b.Type == "sampler");
        Assert.Equal(("ping-pong", "10 ms", "20 ms"), (Option(sampler, "sustain-loop", "mode"), Option(sampler, "sustain-loop", "start"), Option(sampler, "sustain-loop", "end")));
        SectionNode zoneLoop = Assert.Single(sampler.Sections.Single(s => s.Kind == "zone").All(), s => s.Kind == "loop");
        Assert.Equal(("20 ms", "30 ms", "loop"), (Of("start"), Of("end"), Of("release")));
        string Of(string option) => zoneLoop.Parameters.Single(p => p.Name == option).Value.Trim();

        // a tick is 20 ms at tempo 125, and 65,536 goes down by 2 * 64 per tick: 512 ticks
        Assert.Equal(("fade", "note", "off", "10240 ms"),
            (Option(sampler, "voice", "new-note"), Option(sampler, "voice", "duplicate"), Option(sampler, "voice", "duplicate-action"), Option(sampler, "voice", "fade-out")));
        (string path, byte[] scale) = Assert.Single(made.Files, f => f.Path.EndsWith(".scl", StringComparison.Ordinal));
        Assert.Equal((path, "60"), (Option(sampler, "voice", "tuning"), Option(sampler, "voice", "tuning-root")));
        Ample.Audio.Voice.VoiceTuning tuning = Ample.Audio.Voice.VoiceTuning.Parse("s", path, System.Text.Encoding.UTF8.GetString(scale), 60);
        Assert.Equal((1200.0 / 19) - 100, tuning.Cents(61), 0.01);
        Assert.DoesNotContain(made.Lost, l => l.Contains("loop", StringComparison.Ordinal) || l.Contains("uning", StringComparison.Ordinal) || l.StartsWith("What", StringComparison.Ordinal));
        Assert.Null(TrackerNewFiles.Write(rig.Root, made.Files));
        BuildReport report = await rig.BuildAsync(made.Song!);
        Assert.True(TrackerRig.Peak(rig.Sound(report, block: sampler.Name)) > 0.01);
    }

    [Fact, Trait("Tracker", "FN-12")]
    public async Task An_instrument_on_two_channels_keeps_the_channels_of_its_notes()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        TrackerModule module = TrackerSongs.Load("tiny").Module;
        TrackerImportResult made = FromText(rig, "tiny", new TrackerImportOptions(TrackerImportMode.Tracks));
        TrackerPlan plan = TrackerPlayer.Prepare(module, new TrackerPlayOptions(), TrackerLimits.Default, CancellationToken.None);
        foreach (IGrouping<int, TrackerNoteEvent> one in TrackerNotes.Events(plan, CancellationToken.None).GroupBy(e => e.Instrument))
        {
            int channels = one.Select(e => e.Channel).Distinct().Count();
            // the clip whose notes are as many as those of the instrument, with the channels numbered from 0 when there is more than one
            Assert.Contains(TrackerRig.Parse(made.Song!).Blocks.Where(b => b.Type == "midi-clip"), clip =>
            {
                string text = clip.Parameters.Single(p => p.Name == "notes").Value.Trim().Trim('"');
                Assert.True(StructuredMidiNotes.TryParse(text, 960, out IReadOnlyList<StructuredMidiNote> notes));
                int[] found = [.. notes.Select(n => n.Channel).Distinct().Order()];
                return channels == 1 ? found is [-1] : found.SequenceEqual(Enumerable.Range(0, channels));
            });
        }
    }

    [Theory, Trait("Tracker", "FN-12")]
    [InlineData("21 31 4F 00 F2 D2 52 73 00 00 0C 00", 8363, 64, 0)]
    [InlineData("02 01 1A 00 F4 F3 36 44 00 01 0E 00", 16726, 32, 12)]
    [InlineData("01 01 0C 0C F4 F4 46 46 00 00 00 00", 8363, 64, 0)]
    [Trait("Speed", "Slow")]
    public async Task An_FM_instrument_becomes_an_opl_block_with_the_same_values(string bytes, int rate, int volume, int semitones)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.Root, "trackers"));
        File.WriteAllText(
            Path.Combine(rig.Root, "trackers", "fm.ampletracker"),
            "tracker 1\nformat s3m\nspeed 6  tempo 125\nchannel 1 \"Lead\"\n"
            + System.FormattableString.Invariant($"sample 1 \"Bell\" opl {bytes} rate {rate} volume {volume}\n")
            + "pattern 0 \"A\" rows 16 {\n   0  1 C-5 01 v64\n}\nsequence 1 \"Main\" { 0 }\n");
        TrackerModule module = TrackerFiles.TryLoadFile(BuildFiles.Of(rig.Root, null), "trackers/fm.ampletracker", null, TrackerLimits.Default, CancellationToken.None).Loaded!.Module;
        TrackerSongAction made = new TrackerSongActions(EngineRig.Parse, EngineRig.Spec).MakeSampler(
            TrackerRig.Song("fm"), "t", module, 1, "trackers/kit", p => TrackerNewFiles.Free(rig.Root, p));
        Assert.Null(made.Problem);
        Assert.Empty(made.Files);
        AmpleDocument doc = TrackerRig.Parse(made.Song!);
        BlockNode chip = Assert.Single(doc.Blocks, b => b.Type == "opl");
        Assert.Equal(chip.Name, made.Block);
        // the clip of this action has notes of its own, so the block has the volume: in the operators, as on the chip
        Assert.Equal(TrackerBalance.ChipAtLevel(module.Samples[0].Opl!, volume / 64.0).ToHex(), OplPresets.SoundOf(rig.Root, chip, EngineRig.Spec.Templates["opl"]).Patch.ToHex());
        Assert.Equal(semitones != 0, doc.Blocks.Any(b => b.Type == "transpose" && b.Parameters.Any(p => p.Name == "semitones" && p.Value.Trim() == "12")));
        double gain = double.Parse(chip.Parameters.Single(p => p.Name == "gain").Value.Replace("dB", string.Empty, StringComparison.Ordinal), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(20 * Math.Log10(TrackerBalance.ChipAgainstSamples(module) / 5.82), gain, 0.01);
        BuildReport report = await rig.BuildAsync(made.Song!);
        Assert.True(TrackerRig.Peak(rig.Sound(report, block: chip.Name)) > 0.01);
    }

    // an FM sound and a sample, in the module and as tracks: one is as much louder than the other in both
    [Theory, Trait("Tracker", "I-15"), Trait("Speed", "Slow")]
    [InlineData("mptm", 48, 64, 64)]
    [InlineData("mptm", 48, 64, 64, 32)]
    [InlineData("mptm", 48, 32, 64, 48)]
    [InlineData("mptm", 24, 64, 64)]
    [InlineData("mptm", 96, 64, 64)]
    [InlineData("s3m", 48, 64, 64)]
    [InlineData("mptm", 48, 32, 64)]
    [InlineData("mptm", 48, 64, 32)]
    public async Task An_FM_sound_and_a_sample_keep_their_balance_as_tracks(string format, int mix, int chip, int tone, int global = 64)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.Root, "trackers"));
        short[] wave = [.. Enumerable.Range(0, 88_200).Select(i => (short)(20_000 * Math.Exp(-i / 44_100.0) * Math.Sin(i * 2 * Math.PI * 261.6256 / 44_100)))];
        File.WriteAllBytes(Path.Combine(rig.Root, "trackers", "tone.wav"), StereoWav.Encode(new StereoBuffer(wave, wave), 44_100));
        TrackerModule both = Load(true, true);
        double inModule = 20 * Math.Log10(Loud(Render(Load(true, false))) / Loud(Render(Load(false, true))));

        TrackerImportResult made = Importer.Import(
            new TrackerImportSource("both." + format, null, [], both), new TrackerImportOptions(TrackerImportMode.Tracks), Song, w => TrackerNewFiles.Free(rig.Root, w), CancellationToken.None);
        Assert.Null(made.Problem);
        Assert.Null(TrackerNewFiles.Write(rig.Root, made.Files));
        BuildReport report = await rig.BuildAsync(made.Song!);
        BlockNode[] blocks = [.. TrackerRig.Parse(made.Song!).Blocks];
        double asTracks = 20 * Math.Log10(Loud(rig.Sound(report, block: blocks.Single(b => b.Type == "opl").Name)) / Loud(rig.Sound(report, block: blocks.Single(b => b.Type == "sampler").Name)));
        Assert.True(Math.Abs(asTracks - inModule) < 1, FormattableString.Invariant($"the FM sound against the sample: {inModule:0.00} dB in the module, {asTracks:0.00} dB as tracks"));

        TrackerModule Load(bool fm, bool sample)
        {
            int[] notes = [5, 5, 5, 6];
            string rows = string.Concat(Enumerable.Range(0, 4).Select(i => FormattableString.Invariant(
                $"  {i * 16}  1 {(fm ? $"C-{notes[i]} 01" : "...")} | 2 {(sample ? $"C-{notes[i]} 02" : "...")}\n")));
            string name = FormattableString.Invariant($"trackers/both{(fm ? "-fm" : string.Empty)}{(sample ? "-tone" : string.Empty)}.ampletracker");
            File.WriteAllText(Path.Combine(rig.Root, name), FormattableString.Invariant(
                $"tracker 1\nformat {format}\nspeed 6  tempo 125  mix {mix}\nchannel 1 \"Fm\" pan 128\nchannel 2 \"Tone\" pan 128\n")
                + FormattableString.Invariant($"sample 1 \"bell\" opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00 rate 8363 volume {chip}{(global == 64 ? string.Empty : " global " + global)}\n")
                + FormattableString.Invariant($"sample 2 \"tone\" file \"tone.wav\" rate 44100 volume {tone}\npattern 0 \"A\" rows 64 {{\n{rows}}}\nsequence 1 \"Main\" {{ 0 }}\n"));
            return TrackerFiles.TryLoadFile(BuildFiles.Of(rig.Root, null), name, null, TrackerLimits.Default, CancellationToken.None).Loaded!.Module;
        }

        static float[] Render(TrackerModule module)
        {
            TrackerPlan plan = TrackerPlayer.Prepare(module, new TrackerPlayOptions(), TrackerLimits.Default, CancellationToken.None);
            float[] sound = new float[2 * 44_100 * 7];
            new TrackerPlayer(plan).Render(sound, 44_100 * 7);
            return sound;
        }

        static double Loud(float[] sound) => Math.Sqrt(sound.Sum(v => (double)v * v));
    }

    [Fact, Trait("Tracker", "I-10")]
    public async Task A_sound_at_48_kHz_in_stereo_keeps_its_rate_as_a_sample()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        short[] left = [.. Enumerable.Range(0, 4_800).Select(i => (short)(8_000 * Math.Sin(i * 2 * Math.PI / 96)))], right = [.. left.Select(v => (short)-v)];
        File.WriteAllBytes(Path.Combine(rig.Root, "trackers", "wide.wav"), StereoWav.Encode(new StereoBuffer(left, right), 48_000));
        TrackerDocument document = TrackerDocument.OfFile(TrackerSongs.Text("tiny"), "trackers/tiny.ampletracker", BuildFiles.Of(rig.Root, null), CancellationToken.None);
        TrackerDocumentEdit edit = document.Apply(new TrackerEditCommand.SampleAdd("wide.wav", "Wide"), TrackerFiles.SampleSource(rig.Root, "trackers"));
        Assert.Null(edit.Problem);
        TrackerModule made = TrackerDocument.OfFile(document.Patched(edit.Patches), "trackers/tiny.ampletracker", BuildFiles.Of(rig.Root, null), CancellationToken.None).Module!;
        TrackerSample sample = made.Samples[3];
        Assert.Equal((48_000, 2, 4_800), (sample.C5Rate, sample.Channels, sample.Frames));
        Assert.Equal((left[5], right[5]), (sample.Data.Span[10], sample.Data.Span[11]));
    }
}
