using Ample.Audio.Engine;
using Ample.Audio.Midi;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Engine.Midi;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>The pieces of a clip that go on with an earlier one (<see cref="TiedNotes"/>): two clips that number their ties alike and are merged.</summary>
[Trait("Category", "Engine")]
public sealed class TiedNotesTests
{
    private const string Legacy = "  tied-notes ample-legacy-v0.3.2\n";

    // two clips with a tied note each, of another pitch, merged; the second one has the number of the first (0) or its own
    private static string Song(int ample, int second, string rest, string word = "") =>
        $"composition \"x\" {{ ample {ample}  tempo 120  master-seed 7 }}\n"
        + "midi-clip low at 1 for 2 {\n  notes 1:3:1:60:100;pressure=40;tie=0 2:0:1:60:100;pressure=40;tie=0\n}\n"
        + $"midi-clip high at 1 for 2 {{\n  notes 1:2:2:72:100;pressure=80;tie={second} 2:0:2:72:100;pressure=80;tie={second}\n}}\n"
        + $"midi-clip both at 1 for 2 {{\n  notes low.notes |> merge(high.notes)\n{word}}}\n{rest}";

    private const string Synth = "synth s at 1 for 2 {\n  from both.notes -> notes\n}\n", Sampler = "midi-clip tune at 1 for 2 {\n  notes 1:0:1:60:100 1:2.25:1.75:60:100\n}\n"
        + "sampler s at 1 for 2 {\n  choke {\n    fade 5 ms\n  }\n  file files/hits.wav\n  from tune.notes -> notes\n  from both.notes -> choke\n}\n";

    private static async Task<List<(int At, int Note, int Pressure)>> PressuresAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport built = await rig.Engine.BuildAsync(doc);
        return NoteEvents.Pressures(P.NotesOf(rig, built, "both"), new HashSet<int> { 1, 2 }, 1, 2, 88200, 4.0, 176_400);
    }

    /// <summary>What a plugin gets: the pressure of each note at its start. The number alone made the first piece of the second note a tail, and its pressure was not sent.</summary>
    [Fact]
    public async Task A_plugin_gets_the_pressure_of_every_merged_note_from_ample_4()
    {
        List<(int, int, int)> apart = [(66150, 60, 40), (44100, 72, 80)];
        Assert.Equal(apart.Order(), (await PressuresAsync(Song(4, 0, Synth))).Order());
        Assert.Equal(apart.Order(), (await PressuresAsync(Song(4, 7, Synth))).Order());
        Assert.Single(await PressuresAsync(Song(4, 0, Synth, Legacy)));
        foreach (int old in new[] { 1, 2, 3 }) Assert.Single(await PressuresAsync(Song(old, 0, Synth)));   // no word, and as it was also where nothing hears it
    }

    /// <summary>An old song without any word has the cuts it had, the migrated one too, and in ample 4 every merged note cuts, as with tie numbers of its own.</summary>
    [Fact]
    public async Task A_choke_input_hears_every_merged_note_from_ample_4()
    {
        string other = await SoundOf(Song(4, 7, Sampler)), kept = await SoundOf(Song(4, 0, Sampler, Legacy));
        Assert.NotEqual(other, kept);
        Assert.Equal(other, await SoundOf(Song(4, 0, Sampler)));
        foreach (int old in new[] { 1, 2, 3 })
        {
            string song = Song(old, 0, Sampler), heard = await SoundOf(song);
            Assert.NotEqual(heard, await SoundOf(Song(old, 7, Sampler)));
            string migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
            Assert.Equal(heard, await SoundOf(migrated));
            Assert.NotEqual(heard, await SoundOf(migrated.Replace(Legacy, string.Empty, StringComparison.Ordinal)));
        }
    }

    private const string LowNotes = "1:3:1:60:100;pressure=40;tie=0 2:0:1:60:100;pressure=40;tie=0", HighNotes = "1:2:2:72:100;pressure=80;tie=0 2:0:2:72:100;pressure=80;tie=0",
        Low = "midi-clip low at 1 for 2 {\n  notes " + LowNotes + "\n}\n", Joined = "low.notes |> merge(high.notes)";

    // the song above with its ties in another place: the ninth field of a note, of the clips, of the pipeline itself or of a helper
    private static string Shaped(string shape, int ample, string rest, string word = "", int second = 0)
    {
        static string Nine(string notes) => System.Text.RegularExpressions.Regex.Replace(notes, @":100(;pressure=\d+);tie=(\d+)", ":100:0:0:0:$2$1");
        string song = Song(ample, second, rest, word);
        return shape switch
        {
            "clips" => Nine(song),
            "pipeline" => Nine(song.Replace(Joined, $"high.notes |> merge({LowNotes})", StringComparison.Ordinal).Replace(Low, string.Empty, StringComparison.Ordinal)),
            "helper" => Nine(song.Replace(Joined, "high.notes |> lows()", StringComparison.Ordinal)
                .Replace(Low, $"helper lows(Notes n) -> Notes {{\n  n |> merge({LowNotes})\n}}\n", StringComparison.Ordinal)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "no such shape"),
        };
    }

    /// <summary>A tie is found wherever it is written: an old song without the word is read as with it, by a choke input and by a plugin, and its migration keeps the sound.</summary>
    [Theory]
    [InlineData("clips")]
    [InlineData("pipeline")]
    [InlineData("helper")]
    public async Task A_tie_counts_wherever_it_is_written(string shape)
    {
        string all = await SoundOf(Shaped(shape, 4, Sampler));
        foreach (int old in new[] { 3, 2, 1 })
        {
            string song = Shaped(shape, old, Sampler), heard = await SoundOf(song), migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
            Assert.Equal(await SoundOf(Shaped(shape, old, Sampler, Legacy)), heard);
            Assert.NotEqual(all, heard);
            Assert.Contains(Legacy, migrated, StringComparison.Ordinal);
            Assert.Equal(heard, await SoundOf(migrated));
            Assert.Single(await PressuresAsync(Shaped(shape, old, Synth)));
        }

        Assert.Equal(2, (await PressuresAsync(Shaped(shape, 4, Synth))).Count);
    }

    /// <summary>A clip of an older song that gets no word because nothing hears it keeps the settings its take is named after: moving on to this build renders nothing again.</summary>
    [Fact]
    public async Task An_old_song_keeps_its_takes_where_no_word_is_written()
    {
        async Task<string> SettingsOf(string song)
        {
            using EngineRig rig = await EngineRig.CreateAsync();
            BuildReport built = await rig.Engine.BuildAsync(Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true }));
            return rig.Bank.GetPlan(rig.Bank.GetTake(built.Blocks.Single(b => b.Block == "both").TakeId!).PlanId).Plan.SettingsJson;
        }

        string old = await SettingsOf(Song(3, 0, Synth));
        Assert.DoesNotContain(TiedNotes.Parameter, old, StringComparison.Ordinal);
        Assert.Equal(old, await SettingsOf(Song(3, 0, Synth, Legacy)));
        Assert.Contains(TiedNotes.Parameter, await SettingsOf(Song(4, 0, Synth)), StringComparison.Ordinal);
    }

    // the first clip of Song with its note in one piece over the bar line (OverBarNotes, ample 4)
    private static string Whole(string song) =>
        song.Replace("1:3:1:60:100;pressure=40;tie=0 2:0:1:60:100;pressure=40;tie=0", "1:3:2:60:100;pressure=40", StringComparison.Ordinal);

    /// <summary>A note over a bar line beside tied pieces, in one clip and in two that are merged: it never takes the number of the other note, so every note keeps its pressure and its cut.</summary>
    [Fact]
    public async Task A_note_over_a_bar_line_and_tied_pieces_stay_apart()
    {
        string merged = Song(4, 0, Sampler), whole = Whole(merged);
        Assert.NotEqual(merged, whole);
        Assert.Equal((await PressuresAsync(Song(4, 7, Synth))).Order(), (await PressuresAsync(Whole(Song(4, 0, Synth)))).Order());
        Assert.Equal(await SoundOf(Song(4, 7, Sampler)), await SoundOf(whole));

        static string OneClip(string notes) => "composition \"x\" { ample 4  tempo 120  master-seed 7 }\nmidi-clip both at 1 for 2 {\n  notes " + notes + "\n}\n";
        const string mixed = "1:3:2:60:100;pressure=40 " + HighNotes;
        string apart = "1:3:1:60:100;pressure=40;tie=7 2:0:1:60:100;pressure=40;tie=7 " + HighNotes;
        Assert.Equal((await PressuresAsync(OneClip(apart) + Synth)).Order(), (await PressuresAsync(OneClip(mixed) + Synth)).Order());
        Assert.Equal(await SoundOf(OneClip(apart) + Sampler), await SoundOf(OneClip(mixed) + Sampler));
        Assert.NotEqual(await SoundOf(OneClip(HighNotes) + Sampler), await SoundOf(OneClip(mixed) + Sampler));
    }

    /// <summary>The same clip in a song that uses a module of ample 1 to 3: the steps for the module leave the song's own notes as they are, and the module keeps its reading.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_note_over_a_bar_line_beside_an_old_module_sounds_as_its_pieces(int ample)
    {
        const string pieces = "1:3:1:60:100;tie=7 2:0:1:60:100;tie=7 " + HighNotes, whole = "1:3:2:60:100 " + HighNotes;
        string module = Module(ample, "midi-clip b at 1 for 2 {\n  notes " + LowNotes + " " + HighNotes + "\n}\n"
            + "midi-clip t at 1 for 2 {\n  notes 1:0:1:60:100 1:2.25:1.75:60:100\n}\n"
            + "sampler x at 1 for 2 {\n  choke {\n    fade 5 ms\n  }\n  file files/hits.wav\n  from t.notes -> notes\n  from b.notes -> choke\n}\n");
        string Text(string notes) => Host.Replace(" as s ", " as m ", StringComparison.Ordinal) + "midi-clip both at 1 for 2 {\n  notes " + notes + "\n}\n"
            + Sampler.Replace("sampler s ", "sampler own ", StringComparison.Ordinal) + "mixer s {\n  from own.audio -> audio1\n  from m.audio -> audio2\n}\n";
        string heard = await SoundOf(Text(whole), module: module);
        Assert.Equal(await SoundOf(Text(pieces), module: module), heard);
        Assert.NotEqual(await SoundOf(Text(HighNotes), module: module), heard);
    }

    /// <summary>A step that rewrites the notes leaves no older text of them behind: a pipeline reads that text where there is one. No step from ample 4 exists yet, so this one is made up.</summary>
    [Fact]
    public void A_step_that_changes_the_notes_drops_the_notes_in_one_piece()
    {
        BlockNode clip = Parser.Parse(Whole(Song(4, 0, Synth)), EngineRig.Spec).Blocks.Single(b => b.Name == "low");
        Assert.Contains("1:3:2:60:100", clip.Parameters.Single(p => p.Name == "notes").Untied!, StringComparison.Ordinal);
        BlockNode After(Func<Parameter, string> value) =>
            AmpleVersions.UpgradeBlock(clip, 4, [new UpgradeStep(4, "a made-up step", TiedNotes.Word.Types, b => AmpleVersions.WithValues(b, value))]);
        Parameter changed = After(p => p.Value.Replace(":60:", ":61:", StringComparison.Ordinal)).Parameters.Single(p => p.Name == "notes");
        Assert.Contains(":61:", changed.Value, StringComparison.Ordinal);
        Assert.Null(changed.Untied);
        Assert.Same(clip, After(p => p.Value));
    }

    private static async Task<EngineRig> RigAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "files"));
        File.Copy(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "old-songs", "files", "hits.wav"), Path.Combine(rig.ProjectRoot, "files", "hits.wav"));
        File.Copy(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "old-songs", "files", "plain.sf2"), Path.Combine(rig.ProjectRoot, "files", "plain.sf2"));
        return rig;
    }

    private static async Task<string> SoundOf(string song, string? files = null, string? module = null)
    {
        using EngineRig rig = await RigAsync();
        if (files is not null) File.Copy(Path.Combine(files, "files", "rows.seq"), Path.Combine(rig.ProjectRoot, "files", "rows.seq"), overwrite: true);
        string text = song + "master out {\n  from s.audio -> audio\n}\n";
        AmpleDocument doc = module is null ? Parser.Parse(text, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true }) : WithModule(rig, text, module);
        BuildReport built = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in built.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return rig.MasterSha(built);
    }

    /// <summary>The word is written where it can be heard or where that is not known, and nowhere else.</summary>
    [Theory]
    [InlineData(Synth, 0, false)]
    [InlineData("transpose t at 1 for 2 {\n  semitones 2\n  from both.notes -> notes\n}\nsynth s at 1 for 2 {\n  from t.notes -> notes\n}\n", 0, true)]
    [InlineData(Sampler, 0, true)]
    [InlineData("plugin-instrument p {\n  plugin \"a.b\"\n  from both.notes -> notes\n}\n", 0, true)]
    [InlineData("transpose t at 1 for 2 {\n  semitones 2\n  from both.notes -> notes\n}\nplugin-instrument p {\n  plugin \"a.b\"\n  from t.notes -> notes\n}\n", 0, true)]
    [InlineData("", 0, false)]
    [InlineData(Sampler, 7, false)]   // the notes the pipeline makes have two numbers
    public void The_migration_writes_the_word_where_the_ties_can_be_heard(string rest, int second, bool written)
    {
        foreach (int ample in new[] { 1, 2, 3 })
        {
            string migrated = AmpleMigration.Plan(Song(ample, second, rest), EngineRig.Spec).Text;
            string[] parts = migrated.Split(Legacy);
            Assert.Equal(written ? 2 : 1, parts.Length);   // the two clips themselves have proper ties
            if (written) Assert.Contains("midi-clip both", parts[0], StringComparison.Ordinal);
        }
    }

    /// <summary>Pulse and Fuse play the cuts of the build: an old song without any word as it was, an ample 4 song with every cut.</summary>
    [Fact]
    public async Task Live_play_of_a_choke_input_is_the_build_in_both_readings()
    {
        List<short[][]> heard = [];
        foreach (int ample in new[] { 1, 2, 3, 4 })
        {
            using EngineRig rig = await RigAsync();
            string song = Song(ample, 0, Sampler).Replace("  tempo", ample < 3 ? "  tempo" : "  takes 16  tempo", StringComparison.Ordinal);
            AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
            BuildReport built = await rig.Engine.BuildAsync(doc);
            Dictionary<string, byte[]> notes = doc.Blocks.Where(b => b.Type == "midi-clip").ToDictionary(b => b.Name, b => P.NotesOf(rig, built, b.Name), StringComparer.Ordinal);
            short[][] want = P.Take(rig, built, "s");
            long length = want[0].LongLength;
            foreach ((long a, long b) in new[] { (0L, length), (length / 2, (length / 2) + 9000) })
            {
                Assert.Equal(0, P.Differ(new SegmentPlanner(EngineRig.Spec, doc, notes, 2, P.FromStart) { ProjectRoot = rig.ProjectRoot }.Range("s", a, b), want, a, b));
            }

            // the instrument that Fuse makes, with the choke input it gets
            BlockNode block = doc.Blocks.Single(b => b.Name == "s");
            StreamTiming timing = new(1, P.Bar, P.Rate, P.Rate, 4, ample, false, false);
            IStreamingInstrument twin = StreamingInstruments.Create(block, EngineRig.Spec.Templates[block.Type], notes["tune"], timing, 2, BuildEngine.SongSeed(doc, block), rig.ProjectRoot,
                chokeInputs: new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["choke"] = notes["both"] }) ?? throw new InvalidOperationException("no twin");
            int[] played = new int[2 * length];
            twin.Render(played, (int)length, 2);
            short[][] fuse = [[.. Enumerable.Range(0, (int)length).Select(f => (short)played[2 * f])], [.. Enumerable.Range(0, (int)length).Select(f => (short)played[(2 * f) + 1])]];
            Assert.Equal(0, P.Differ(fuse, want, 0, length));

            heard.Add(want);
        }

        Assert.NotEqual(heard[2][0], heard[3][0]);   // the song does tell the readings apart
    }

    /// <summary>The MIDI file of a module: two notes with one tie number over a bar line are two notes, in every version (it reads an imported file, no song is heard here).</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(3)]
    [InlineData(1)]
    public void The_midi_export_joins_the_pieces_of_each_note(int ample)
    {
        SmfFile source = new(0, 480, [new SmfTrack([new SmfEvent(0, SmfEventKind.NoteOn, 0, 60, 90, null, []), new SmfEvent(240, SmfEventKind.NoteOff, 0, 60, 0, null, []),
            new SmfEvent(240, SmfEventKind.Meta, 0, 0, 0, 0x2F, [])])]);
        string made = MidiModuleConverter.Convert(source, "ties").Text;
        string line = made.Split('\n').Single(l => l.StartsWith("  notes ", StringComparison.Ordinal));
        string text = made.Replace(line, "  notes 1:1440:480:60:90:0:0:0:0 1:1440:480:72:90:0:0:0:0 2:0:480:60:90:0:0:0:0 2:0:480:72:90:0:0:0:0", StringComparison.Ordinal)
            .Replace($"ample {AmpleVersions.Current}", $"ample {ample}", StringComparison.Ordinal);
        Assert.Contains($"ample {ample}", text, StringComparison.Ordinal);
        SmfEvent[] events = [.. SmfReader.Parse(MidiModuleExporter.Export(text, EngineRig.Spec).Bytes, SmfLimits.Standard).Tracks[0].Events];
        Assert.Equal(2, events.Count(e => e.Kind == SmfEventKind.NoteOn && e.Data2 > 0));
    }

    private static string One(int ample, string notes, string reader) =>
        $"composition \"x\" {{ ample {ample}  tempo 120  master-seed 7 }}\nmidi-clip tune at 1 for 2 {{\n  notes {Neighbour}\n}}\n"
        + $"midi-clip both at 1 for 2 {{\n  notes {notes}\n}}\n{reader} s at 1 for 2 {{\n  from both.notes -> notes\n}}\n";

    private const string Rounded = "1:3.33333:0.66666:60:100;tie=1 2:0:1:60:100;tie=1", Reversed = "2:0:1:60:100;tie=1 1:3:1:60:100;tie=1",
        Neighbour = "1:3:1:60:100 1:3:1:72:100;tie=1 2:0:1:60:100;tie=1";

    /// <summary>A song that is migrated sounds as it did: with a beat written in five decimals, with the pieces the other way round, and where a tail met a note without its number.</summary>
    [Theory]
    [InlineData(Rounded, false)]    // one note before and after, no word needed
    [InlineData(Reversed, true)]
    [InlineData(Neighbour, true)]
    [InlineData("tune.notes |> transpose(1)", true)]   // the last one in a pipeline
    public async Task A_migrated_song_sounds_as_it_did(string notes, bool written)
    {
        foreach (string reader in new[] { "synth", "piano", "miauw", "bass" })
        {
            foreach (int ample in new[] { 2, 3 })
            {
                string song = One(ample, notes, reader), migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
                Assert.Equal(written, migrated.Contains(Legacy, StringComparison.Ordinal));
                Assert.True(await SoundOf(song) == await SoundOf(migrated), $"{reader} in ample {ample}: the migrated song sounds different");
            }
        }
    }

    /// <summary>The songs of the test above do tell the readings apart: without the word they are played in another way.</summary>
    [Theory]
    [InlineData(Reversed)]
    [InlineData(Neighbour)]
    public async Task The_word_is_needed_where_a_piece_meets_another_one_of_its_pitch(string notes)
    {
        string migrated = AmpleMigration.Plan(One(3, notes, "piano"), EngineRig.Spec).Text;
        Assert.NotEqual(await SoundOf(migrated), await SoundOf(migrated.Replace(Legacy, string.Empty, StringComparison.Ordinal)));
    }

    /// <summary>
    /// The rule marks every piece an instrument can join (2 frames, at any tempo) and leaves the last word to the instrument: a wider gap is struck again there, in ample 3 and 4 alike.
    /// </summary>
    [Theory]
    [InlineData(120, 90, 1)]      // 2 frames of 45 millionths
    [InlineData(120, 200, 2)]     // more than 4 frames: marked, and struck again
    [InlineData(300, 225, 1)]     // 2 frames of 113 millionths
    [InlineData(300, 499, 2)]
    [InlineData(20, 14, 1)]
    public async Task An_instrument_decides_which_marked_piece_it_joins(int tempo, int gap, int voices)
    {
        int bar = (int)Math.Round(4 * 60.0 * 44100 / tempo);
        string notes = $"1:3:{(1_000_000 - gap) / 1e6:0.######}:60:100;tie=1 2:0:1:60:100;tie=1";
        foreach (int ample in new[] { 3, 4 })
        {
            using EngineRig rig = await RigAsync();
            AmpleDocument doc = Parser.Parse(One(ample, notes, "synth").Replace("tempo 120", $"tempo {tempo}", StringComparison.Ordinal), EngineRig.Spec);
            byte[] played = P.NotesOf(rig, await rig.Engine.BuildAsync(doc), "both");
            Assert.Contains("\"tie\":true", System.Text.Encoding.UTF8.GetString(played).Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.Equal(voices, SynthRenderer.VoicesOf(played, 1, 2, bar, 4, 44100, TieJoin.Frames).Voices.Count);
        }
    }

    /// <summary>A pipeline that makes its own notes holds no tie of another clip, so it gets no word and no line in the list of changes; one that names a tied clip does.</summary>
    [Theory]
    [InlineData("walk(C, major, steps=4, step=1beat, octave=5, range=7, seed=5)", false)]
    [InlineData("low.notes |> transpose(2)", false)]                // one numbering: the readings agree
    [InlineData("low.notes |> merge(high.notes)", true)]
    [InlineData("low.notes |> merge(random(1, 2))", true)]         // what cannot be worked out keeps its old reading
    public void Only_a_pipeline_that_reads_a_clip_can_hold_its_ties(string pipeline, bool written)
    {
        string song = Song(3, 0, string.Empty) + $"midi-clip own at 1 for 2 {{\n  notes {pipeline}\n}}\nplugin-instrument p {{\n  plugin \"a.b\"\n  from own.notes -> notes\n}}\n";
        Assert.Equal(written, AmpleMigration.Plan(song, EngineRig.Spec).Text.Contains(Legacy, StringComparison.Ordinal));
        SoundChange rule = SoundChanges.All.Single(c => c.Key == "TiedNotes.SamePitchFrom");
        Assert.Equal(written ? ["own"] : [], rule.Find!(Parser.Parse(song, EngineRig.Spec)).Select(h => h.Block));   // `both` is heard by nothing
    }

    // two notes of a gm channel over a bar line; the second has the number of the first (0) or its own
    private static string Gm(int ample, int second, string word = "", string row = "") =>
        $"composition \"x\" {{ ample {ample}  tempo 120  master-seed 7 }}\nsequencer s at 1 for 2 {{\n  sequence {{\n    sequencer 1\n    channel keys gm file=files/plain.sf2 program=5\n"
        + "    pattern a bars=2\n      keys "
        + (row.Length > 0 ? row : $"1:2:2:72:100;tie={second} 1:3:1:60:100;tie=0 2:0:2:60:100;tie=0 2:0:2:72:100;tie={second}")
        + $"\n    playlist\n      clip a track=1 at=1 for=2\n  }}\n{word}}}\n";

    /// <summary>In ample 4 every note of a gm channel sounds on over the bar line; an older song keeps the second strike, also after the migration.</summary>
    [Fact]
    public async Task A_gm_channel_holds_every_note_over_the_bar_line_from_ample_4()
    {
        string held = await SoundOf(Gm(4, 7));
        Assert.Equal(held, await SoundOf(Gm(4, 0)));
        Assert.NotEqual(held, await SoundOf(Gm(4, 0, Legacy)));
        Assert.Equal(held, await SoundOf(Gm(4, 0, "  tied-notes same-pitch\n")));
        foreach (int old in new[] { 1, 2, 3 })
        {
            string song = Gm(old, 0), heard = await SoundOf(song), migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
            Assert.NotEqual(heard, await SoundOf(Gm(old, 7)));
            Assert.Contains(Legacy, migrated, StringComparison.Ordinal);
            Assert.Equal(heard, await SoundOf(migrated));
            Assert.NotEqual(heard, await SoundOf(migrated.Replace(Legacy, string.Empty, StringComparison.Ordinal)));
        }
    }

    /// <summary>The host reads the rows: only a sequence in which the readings are heard gets the word, the line in the list of changes and another name for its take.</summary>
    [Theory]
    [InlineData("1:2:2:72:100;tie=0 1:3:1:60:100;tie=0 2:0:2:60:100;tie=0 2:0:2:72:100;tie=0", true)]
    [InlineData("1:2:2:72:100;tie=1 1:3:1:60:100;tie=0 2:0:2:60:100;tie=0 2:0:2:72:100;tie=1", false)]
    [InlineData("1:0:4:60:100:0:0:5:3 2:0:4:60:100:0:0:5:3", false)]
    [InlineData("1:0:1:60:100;tie=2 2:1:1:72:100;tie=2", false)]                              // marked in one reading, and nothing to go on with in either
    [InlineData("1:0:1:60:100;tie=2 1:1:1:60:100;tie=2", true)]                               // two pieces inside a bar
    [InlineData("1:0:4:60:100 1:0:4:72:100;tie=2 2:0:1:60:100;tie=2", true)]                  // a tail that met a note without its number
    [InlineData("= 1:0:4:60:100 |> transpose(1)", false)]
    public async Task A_sequencer_gets_the_word_only_where_its_ties_are_heard(string row, bool heard)
    {
        using EngineRig rig = await RigAsync();
        SequenceAnswers host = SequencerBends.Resolver(rig.ProjectRoot);
        string song = Gm(3, 0, row: row), migrated = AmpleMigration.Plan(song, EngineRig.Spec, sequenceBends: host).Text;
        Assert.Equal(heard, migrated.Contains(Legacy, StringComparison.Ordinal));
        Assert.Equal(heard, SoundChanges.Rows(Parser.Parse(song, EngineRig.Spec), 4, host).Any(r => r.Change.Key == "TiedNotes.SamePitchFrom"));
        Assert.Equal(await SoundOf(song), await SoundOf(migrated));
        Assert.Equal(heard, await SoundOf(song) != await SoundOf(migrated.Replace(Legacy, string.Empty, StringComparison.Ordinal)));
    }

    /// <summary>A row that begins with = numbers its ties itself, from the same number in every row: a pattern after another one went on by number, and an old song keeps that.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_formula_row_without_a_step_can_tie(bool inFile)
    {
        string song = Gm(3, 0, row: "= 1:3:5:60:100 1:3:5:67:100").Replace("\n    playlist\n", "\n    pattern b bars=2\n      keys = 1:0:5:67:100\n    playlist\n", StringComparison.Ordinal)
            .Replace("for=2\n", "for=2\n      clip b track=1 at=3 for=2\n", StringComparison.Ordinal).Replace("at 1 for 2", "at 1 for 4", StringComparison.Ordinal);
        using EngineRig rig = await RigAsync();
        SequenceAnswers host = SequencerBends.Resolver(rig.ProjectRoot);
        string heard = await SoundOf(song), read = song;
        await File.WriteAllTextAsync(Path.Combine(rig.ProjectRoot, "files", "rows.seq"), string.Empty);
        if (inFile)
        {
            int from = song.IndexOf("  sequence {\n", StringComparison.Ordinal), to = song.IndexOf("  }\n", StringComparison.Ordinal) + 4;
            string rows = string.Join('\n', song[from..to].Split('\n')[1..^2].Select(l => l[4..])) + "\n";
            await File.WriteAllTextAsync(Path.Combine(rig.ProjectRoot, "files", "rows.seq"), rows);
            read = song[..from] + "  file files/rows.seq\n" + song[to..];
        }

        string fromFile = AmpleMigration.Plan(read, EngineRig.Spec, sequenceBends: host).Text;
        Assert.Contains(Legacy, fromFile, StringComparison.Ordinal);
        Assert.Equal(heard, await SoundOf(read, rig.ProjectRoot));
        Assert.Equal(heard, await SoundOf(fromFile, rig.ProjectRoot));
        string migrated = AmpleMigration.Plan(song, EngineRig.Spec, sequenceBends: host).Text;
        Assert.Equal(heard, await SoundOf(migrated));
        Assert.NotEqual(heard, await SoundOf(migrated.Replace(Legacy, string.Empty, StringComparison.Ordinal)));
    }

    /// <summary>The bend of such a row (<see cref="TiedBends"/>): cut at the bar line it glides twice in an old song, also after the migration.</summary>
    [Theory]
    [InlineData("gm file=files/plain.sf2 program=5")]
    [InlineData("notes wave=square")]
    public async Task A_bent_note_of_a_formula_row_keeps_its_sound_in_the_migration(string channel)
    {
        string song = Gm(3, 0, row: "= 1:3:2:60:100;bend=300").Replace("gm file=files/plain.sf2 program=5", channel, StringComparison.Ordinal), heard = await SoundOf(song);
        using EngineRig rig = await RigAsync();
        foreach (SequenceAnswers? host in new[] { SequencerBends.Resolver(rig.ProjectRoot), null })
        {
            string migrated = AmpleMigration.Plan(song, EngineRig.Spec, sequenceBends: host).Text;
            Assert.Contains("  bends " + TiedBends.Legacy + "\n", migrated, StringComparison.Ordinal);
            Assert.Equal(heard, await SoundOf(migrated));
        }
    }

    private const string Host = "composition \"h\" { ample 4  tempo 120  master-seed 7 }\nuse part@1.0 as s {\n}\n",
        Ninth = "midi-clip c at 1 for 2 {\n  notes 1:1:3:60:100:0:0:0:1 2:0:4:60:100:0:0:0:1\n}\n";

    private static AmpleDocument WithModule(EngineRig rig, string text, string module)
    {
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "modules"));
        File.WriteAllText(Path.Combine(rig.ProjectRoot, "modules", "part.module"), module);
        using Ample.Engine.Modules.ModuleService service = new(rig.ProjectRoot, (Ample.Storage.Library.Library?)null);
        AmpleDocument doc = service.ParseExpanded(text, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    private static string Module(int ample, string body) => $"module part version 1.0\nample {ample}\noutput audio x.audio\n\n{body}";

    /// <summary>A module keeps its own version: a row that begins with = is read there as in ample 3, its bend and its ties, also in a song of ample 4.</summary>
    [Theory]
    [InlineData("1:3:2:60:100;bend=300", "1:0:1:60:100", "  bends ample-legacy-v0.3.1\n")]
    [InlineData("1:3:5:60:100 1:3:5:67:100", "1:0:5:67:100", Legacy)]
    public async Task A_formula_row_of_an_old_module_keeps_its_reading_in_a_new_song(string first, string second, string word)
    {
        string Rows(string line) => "sequencer x at 1 for 4 {\n" + line + "  sequence {\n    sequencer 1\n    channel keys gm file=files/plain.sf2 program=5\n"
            + "    pattern a bars=2\n      keys = " + first
            + "\n    pattern b bars=2\n      keys = " + second + "\n    playlist\n      clip a track=1 at=1 for=2\n      clip b track=1 at=3 for=2\n  }\n}\n";
        string heard = await SoundOf(Host, module: Module(3, Rows(string.Empty)));
        Assert.Equal(await SoundOf(Host, module: Module(3, Rows(word))), heard);
        Assert.NotEqual(await SoundOf(Host, module: Module(4, Rows(string.Empty))), heard);
    }

    /// <summary>
    /// Up to 0.3.2 the build of an ample 1 song saw no tie in the ninth field, so it gave the reader no word: in a module the pieces are joined, and a block of the song keeps its take. A
    /// text that is migrated does get the word, as the song itself struck the second piece.
    /// </summary>
    [Theory]
    [InlineData("sampler x at 1 for 2 {\n  file files/hits.wav\n")]
    [InlineData("piano x at 1 for 2 {\n")]
    [InlineData("synth x at 1 for 2 {\n  wave saw\n")]
    public async Task A_tie_in_the_ninth_field_is_read_by_an_old_build_as_it_was(string reader)
    {
        string body = Ninth + reader + "  from c.notes -> notes\n}\n";
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n" + body.Replace(" x at", " s at", StringComparison.Ordinal);
        Assert.DoesNotContain(AmpleVersions.ForBuild(Parser.Parse(song, EngineRig.Spec)).Blocks.Single(b => b.Name == "s").Parameters, p => p.Name == "ties");
        Assert.Equal(await SoundOf(Host, module: Module(1, Ninth + reader + "  ties join\n  from c.notes -> notes\n}\n")), await SoundOf(Host, module: Module(1, body)));
        string heard = await SoundOf(song), migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
        Assert.Contains("  ties ", migrated, StringComparison.Ordinal);
        Assert.Equal(heard, await SoundOf(migrated));
    }

    /// <summary>The placements of a sequencer and another meter: the migrated song sounds as the old one (each was also the sound of the build before the rule, 2026-12-30).</summary>
    [Theory]
    [InlineData("at 1 for 2, 5 for 2", "  placements restart\n", "4/4", true)]
    [InlineData("at 1 for 1, 3 for 2", "", "4/4", true)]
    [InlineData("at 1 for 1, 2 for 1", "  placements restart\n", "4/4", false)]   // bar 1 twice: no note comes to its second bar
    [InlineData("at 1 for 2", "", "3/4", true)]
    public async Task A_placed_sequencer_keeps_its_sound(string at, string lines, string meter, bool written)
    {
        string song = Gm(3, 0, lines).Replace("s at 1 for 2 {", $"s {at} {{", StringComparison.Ordinal).Replace("tempo 120", "tempo 120  meter " + meter, StringComparison.Ordinal)
            .Replace("at=1 for=2", "at=1 for=8", StringComparison.Ordinal);
        if (meter == "3/4") song = song.Replace("1:2:2:72", "1:1:2:72", StringComparison.Ordinal).Replace("1:3:1:60", "1:2:1:60", StringComparison.Ordinal);
        using EngineRig rig = await RigAsync();
        string migrated = AmpleMigration.Plan(song, EngineRig.Spec, sequenceBends: SequencerBends.Resolver(rig.ProjectRoot)).Text;
        Assert.Equal(written, migrated.Contains(Legacy, StringComparison.Ordinal));
        Assert.Equal(await SoundOf(song), await SoundOf(migrated));
    }

    /// <summary>A note that goes on into the next pattern, and into the next round of its own, sounds on as in ample 3; the swing does not part its pieces.</summary>
    [Theory]
    [InlineData("  tied-notes same-pitch\n")]
    [InlineData("  tied-notes same-pitch\n  swing 40\n")]
    public async Task A_note_over_the_end_of_a_pattern_sounds_as_it_did(string lines)
    {
        string song = Gm(4, 0, lines, "1:0:4:60:100;tie=3").Replace("bars=2", "bars=1", StringComparison.Ordinal);
        Assert.Equal(await SoundOf(song.Replace("same-pitch", "ample-legacy-v0.3.2", StringComparison.Ordinal)), await SoundOf(song));
        Assert.NotEqual(await SoundOf(song.Replace(";tie=3", string.Empty, StringComparison.Ordinal)), await SoundOf(song));
    }

    /// <summary>Live play of a sequencer reads the same rule: the twin plays the samples of the build in both readings.</summary>
    [Fact]
    public async Task Live_play_of_a_gm_channel_is_the_build_in_both_readings()
    {
        foreach (int ample in new[] { 2, 3, 4 })
        {
            using EngineRig rig = await RigAsync();
            AmpleDocument doc = Parser.Parse(Gm(ample, 0).Replace("  tempo", ample < 3 ? "  tempo" : "  takes 16  tempo", StringComparison.Ordinal), EngineRig.Spec);
            short[][] want = P.Take(rig, await rig.Engine.BuildAsync(doc), "s");
            AmpleDocument played = AmpleVersions.ForBuild(doc);
            long length = want[0].LongLength;
            SegmentPlanner planner = new(EngineRig.Spec, played, new Dictionary<string, byte[]>(), 2, P.FromStart) { ProjectRoot = rig.ProjectRoot };
            Assert.Equal(0, P.Differ(planner.Range("s", 0, length), want, 0, length));
        }
    }

    /// <summary>What a module does with the notes is not known here, so the word is written for it.</summary>
    [Fact]
    public void A_clip_that_a_module_reads_gets_the_word()
    {
        const string module = "use groove@1.0 as part {\n  from both.notes -> notes\n}\n";
        Assert.Contains(Legacy, AmpleMigration.Plan(Song(3, 0, Synth + module), EngineRig.Spec).Text, StringComparison.Ordinal);
    }

    /// <summary>Hidden bars lay the notes in other bars. A piece that filled its 3/4 bar does not reach the end of a 4/4 bar, so the next one goes on with it by its number only.</summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("  offset -1bars\n", true)]
    public void Notes_that_move_to_another_meter_may_be_read_in_two_ways(string window, bool differs)
    {
        AmpleDocument doc = Parser.Parse(
            "composition \"x\" { ample 4  tempo 120  meter 4/4  meter 3/4 at 2  master-seed 7 }\n"
            + $"midi-clip tune at 1 for 4 {{\n{window}  notes 2:2:1:60:100;tie=0 3:0:1:60:100;tie=0\n}}\n",
            EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode clip = doc.Blocks.Single(b => b.Name == "tune");
        Assert.Equal(differs, TiedNotes.Differs(clip, ClipBars.Of(doc.Project, clip)));
    }

    [Fact]
    public void A_piece_goes_on_with_one_note_only()
    {
        TiedNotes.Piece[] pieces =
        [
            new(0, 60, -1, 0, 3_000_000, 1_000_000), new(0, 72, -1, 0, 2_000_000, 2_000_000),   // two notes with one number
            new(0, 60, 0, 0, 4_000_000, 1_000_000), new(0, 72, -1, 0, 4_000_001, 2_000_000),    // their tails: no channel is channel 0, and a rounded tick
            new(0, 60, 1, 0, 5_000_000, 1_000_000), new(0, 60, -1, 1, 5_000_000, 1_000_000),    // another channel, another pass of the loop
            new(0, 60, -1, 0, 9_000_000, 1_000_000), new(-1, 60, -1, 0, 10_000_000, 1),         // a rest before it, no number
            new(3, 64, -1, 0, 4_000_000, 1_000_000), new(3, 64, -1, 0, 3_000_000, 1_000_000),   // written the other way round
        ];
        Assert.Equal([false, false, true, true, false, false, false, false, true, false], TiedNotes.GoOn(pieces, legacy: false));
        Assert.Equal([false, true, true, true, true, false, true, false, false, true], TiedNotes.GoOn(pieces, legacy: true));
        // two pieces shorter than the tolerance: the second goes on with the first, never the first with the second; just inside and just outside it
        TiedNotes.Piece At(long start, long length) => new(0, 60, -1, 0, start, length);
        Assert.Equal([false, true], TiedNotes.GoOn([At(0, 100), At(100, 100)], legacy: false));
        Assert.Equal([false, false], TiedNotes.GoOn([At(0, 100), At(0, 100)], legacy: false));
        foreach (long start in new long[] { 999_500, 1_000_500 }) Assert.Equal([false, true], TiedNotes.GoOn([At(0, 1_000_000), At(start, 1_000_000)], legacy: false));
        foreach (long start in new long[] { 999_499, 1_000_501 }) Assert.Equal([false, false], TiedNotes.GoOn([At(0, 1_000_000), At(start, 1_000_000)], legacy: false));
    }
}
