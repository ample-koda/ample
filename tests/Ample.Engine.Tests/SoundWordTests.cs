using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The readings of a block that are new in ample 4 (<see cref="SoundWords"/>), one song each: a song of ample 3 keeps its sound, also after the migration, and ample 4 has the new one. The songs are
/// those of the old-song corpus (<c>spec-tests/old-songs/&lt;parameter&gt;-a3.amplet</c>), whose manifest holds what the release of ample 3 played.
/// </summary>
[Trait("Category", "Engine")]
public sealed class SoundWordTests
{
    public static TheoryData<string> Words() => [.. SoundWords.All.Select(w => w.Parameter)];

    // a build of clap-render needs a CLAP plugin on the machine: GlueClapTests and PluginRecipeTests hold what it is told
    private const string ClapSong = """
        composition "clap" { ample 3  takes 16  tempo 120  master-seed 7 }

        midi-clip tune at 1 for 2 {
          notes 1:0:4:45:100
        }

        plugin-instrument lead {
          plugin "clap.maker.synth"
          from tune.notes -> notes
        }

        master master {
          from lead.audio -> audio
        }
        """;

    // a build of sfz-keys needs an SFZ file in the project: SfzKeysTests makes one and builds with it
    private const string SfzSong = "composition \"sfz\" { ample 3  takes 16  tempo 120  master-seed 7 }\n\nmidi-clip tune at 1 for 1 {\n  notes 1:0:4:45:100\n}\n\n"
        + "bass low at 1 for 1 {\n  set samples/low.sfz\n  from tune.notes -> notes\n}\n\nmaster out {\n  from low.audio -> audio\n}\n";

    // a build of file-read needs a sound file in the project: FileReadTests makes one and builds with it
    private const string FileSong = "composition \"file\" { ample 3  takes 16  tempo 120  master-seed 7 }\n\n"
        + "import-audio rec at 1 for 1 {\n  file rec.wav\n}\n\nmaster out {\n  from rec.audio -> audio\n}\n";

    // no song in the corpus yet: its row needs a render by the release of ample 3. TruePeakFilterTests holds the bytes this song had before the longer filter
    private const string PeakSong = "composition \"peaks\" { ample 3  takes 16  tempo 136  master-seed 1 }\n\ndrums beat at 1 for 2 {\n  kit 909\n  pattern beat-B\n  humanize 0\n}\n\n"
        + "eq bright {\n  high 12\n  from beat.audio -> audio\n}\n\nlimiter safe {\n  ceiling -1.5 dB\n  input { gain 12 dB }\n  detector { true-peak on }\n  from bright.audio -> audio\n}\n\n"
        + "master out {\n  tail off\n  from safe.audio -> audio\n}\n";

    // no song in the corpus yet, as for the peaks: a clip of the synth is gone from the middle and ample 3 plays its notes. GapNotesTests holds what every instrument does
    private const string GapSong = "composition \"gap\" { ample 3  takes 16  tempo 120  master-seed 7 }\n\nmidi-clip riff at 1 for 3 {\n  melody \"c4:2 r:2 e4:2 r:2 g4:2 r:2\"\n}\n\n"
        + "synth lead at 1 for 1, 3 for 1 {\n  from riff.notes -> notes\n}\n\nmaster out {\n  tail off\n  from lead.audio -> audio\n}\n";

    // the words that need a file or a plugin have tests of their own (TiedNotesTests builds its song with a sound file)
    public static TheoryData<string> BuiltWords() =>
        [.. SoundWords.All.Select(w => w.Parameter).Where(p => p is not (ClapRender.Parameter or SfzKeys.Parameter or FileRead.Parameter or TiedNotes.Parameter))];

    private static string Old(string word) => word == ClapRender.Parameter ? ClapSong.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n" :
        word == SfzKeys.Parameter ? SfzSong :
        word == FileRead.Parameter ? FileSong :
        word == TruePeakFilter.Parameter ? PeakSong :
        word == GapNotes.Parameter ? GapSong :
        word == InputPlaces.Parameter ? SendSong :
        File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "old-songs", word + "-a3.amplet")).Replace("\r\n", "\n", StringComparison.Ordinal);

    private const string SendSong = "composition \"Late\" { ample 3  tempo 120  master-seed 7 }\n\nmidi-clip riff at 2 for 1 {\n  notes 1:0:1:60:100\n}\n\nsynth lead at 2 for 1 {\n"
        + "  from riff.notes -> notes\n}\n\nsend feed {\n  from lead.audio -> audio1\n}\n\nmaster out {\n  tail off\n  from feed.through -> audio\n}\n";

    private static string Migrated(string old) => AmpleMigration.Plan(old, EngineRig.Spec).Text;

    private static string Song(string blocks, int ample = 3, string header = "tempo 120") => $"composition \"x\" {{ ample {ample}  takes 16  {header}  master-seed 7 }}\n{blocks}";

    private static async Task<(EngineRig Rig, BuildReport Built, AmpleDocument Doc)> BuildAsync(string song)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        BuildReport built = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in built.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return (rig, built, doc);
    }

    private static async Task<string> SoundOf(string song)
    {
        (EngineRig rig, BuildReport built, _) = await BuildAsync(song);
        using (rig) return rig.MasterSha(built);
    }

    [Theory]
    [MemberData(nameof(BuiltWords))]
    public async Task An_old_song_keeps_its_sound_and_ample_4_has_the_new_one(string word)
    {
        string old = Old(word), migrated = Migrated(old), line = $"  {word} {AmpleMigrationWord}\n";
        Assert.Contains(line, migrated, StringComparison.Ordinal);
        // and no other of these words; the songs of open-length and true-peak-filter have a drums block that plays the voices of a kit
        string[] words = word == OpenLength.Parameter || word == TruePeakFilter.Parameter ? [word, VoicePeaks.Parameter] : [word];
        Assert.Equal(words, SoundWords.All.Select(w => w.Parameter).Where(p => migrated.Contains($"  {p} ", StringComparison.Ordinal)));
        string heard = await SoundOf(old);
        Assert.Equal(heard, await SoundOf(migrated));
        string fresh = migrated.Replace(line, string.Empty, StringComparison.Ordinal);   // only this reading is new
        string now = await SoundOf(fresh);
        Assert.NotEqual(heard, now);
        SoundWord rule = SoundWords.All.Single(w => w.Parameter == word);
        Assert.Equal(now, await SoundOf(migrated.Replace(line, $"  {word} {rule.New}\n", StringComparison.Ordinal)));   // writing the default changes nothing
    }

    private const string AmpleMigrationWord = "ample-legacy-v0.3.2";

    // the reader takes more spellings than the one of the old song: the migration has to see the word in each of them (review of #3413)
    [Theory]
    [InlineData("tone-level", "notes wave=triangle", "notes wave=triangle set=")]
    [InlineData("tone-level", "notes wave=triangle", "notes set=\"\" wave=triangle")]
    [InlineData("tone-level", "channel lead notes", "channel lead   notes")]
    [InlineData("note-steps", "repeat(2)", "repeat (2)")]
    [InlineData("high-notes", "preset velvet", "preset \"velvet\"   # a flute")]
    public async Task Another_spelling_of_an_old_song_keeps_its_sound_too(string word, string text, string spelled)
    {
        string old = Old(word), other = old.Replace(text, spelled, StringComparison.Ordinal);
        Assert.NotEqual(old, other);
        string migrated = Migrated(other), line = $"  {word} {AmpleMigrationWord}\n", heard = await SoundOf(old);
        Assert.Contains(line, migrated, StringComparison.Ordinal);
        Assert.Equal(heard, await SoundOf(other));
        Assert.Equal(heard, await SoundOf(migrated));
        Assert.NotEqual(heard, await SoundOf(migrated.Replace(line, string.Empty, StringComparison.Ordinal)));
    }

    // tied notes that no block of the song shows: a component makes them
    [Theory]
    [InlineData("emit 1:0:4:60:100;tie=1 2:0:4:60:100;tie=1", true)]
    [InlineData("emit 1:0:4:60:100:0:0:0:1 2:0:4:60:100:0:0:0:1", true)]   // the number in the ninth field
    [InlineData("emit 1:0:4:60:100 2:0:4:60:100", false)]
    public void A_repeat_of_the_notes_of_a_component_keeps_its_reading_where_they_can_be_tied(string emit, bool kept)
    {
        string component = $"component demo.x.held version 1.0.0 current {{\n  id \"demo.x.held\"\n\n  output notes: Notes\n\n  process {{\n    {emit}\n  }}\n}}\n";
        string song = Song(component + "demo.x.held held at 1 for 2 {\n}\nmidi-clip again at 1 for 4 {\n  notes held.notes |> repeat(2)\n}\n");
        Assert.Equal(kept, Migrated(song).Contains($"  note-steps {AmpleMigrationWord}\n", StringComparison.Ordinal));
    }

    // a variant puts its values into a block the build has carried already: it sounds as the same values written in the song
    [Theory]
    [InlineData("high-notes", "flute", "preset velvet", "preset crystal", "preset", "velvet")]
    [InlineData("long-time", "echo", "time 600 ms", "time 400 ms", "time", "600 ms")]
    public async Task A_variant_of_an_old_song_has_the_old_reading(string word, string block, string written, string before, string parameter, string value)
    {
        string old = Old(word), start = old.Replace(written, before, StringComparison.Ordinal);
        Assert.NotEqual(old, start);
        (EngineRig wanted, BuildReport song, _) = await BuildAsync(old);
        (EngineRig rig, _, AmpleDocument doc) = await BuildAsync(start);
        using (wanted)
        using (rig)
        {
            BlockOverride variant = new(block, null, "variant", true, null, new Dictionary<string, string> { [parameter] = value });
            BuildReport made = await rig.Engine.BuildAsync(doc, new BuildOptions(Only: block, Override: variant));
            Assert.Equal(P.Take(wanted, song, block)[0], P.Take(rig, made, block)[0]);
        }
    }

    [Theory]
    [MemberData(nameof(Words))]
    public void The_migration_asks_once_and_writes_the_word_once(string word)
    {
        SoundWord rule = SoundWords.All.Single(w => w.Parameter == word);
        string migrated = Migrated(Old(word));
        AmpleDocument doc = EngineRig.Parse(migrated);
        SongFacts facts = SongFacts.Of(doc);
        foreach (BlockNode block in doc.Blocks.Where(b => rule.Types.Contains(b.Type))) Assert.Same(block, rule.KeepLegacy(block, facts));   // what has a word keeps it
        Assert.NotEmpty(SoundChanges.Rows(EngineRig.Parse(Old(word)), 4));
        Assert.All(rule.Types, type => Assert.Equal(rule.New, EngineRig.Spec.Templates[type].Parameters[word]));   // the template says the same default
    }

    [Theory]
    [MemberData(nameof(Words))]
    public void The_word_of_the_block_decides_and_else_its_version(string word)
    {
        SoundWord rule = SoundWords.All.Single(w => w.Parameter == word);
        string type = rule.Types.First();
        BlockNode Block(string lines, int ample) => EngineRig.Parse(Song($"{type} x {{\n{lines}}}\n", ample)).Blocks.Single();
        Assert.False(rule.IsNew(Block(string.Empty, 3), 3));
        Assert.True(rule.IsNew(Block(string.Empty, 4), 4));
        Assert.True(rule.IsNew(Block($"  {word} {rule.New}\n", 3), 3));
        Assert.False(rule.IsNew(Block($"  {word} {rule.Legacy}\n", 4), 4));
        Assert.True(rule.IsLegacy(Block($"  {word} {rule.Legacy}   # kept\n", 4)));
    }

    // a block where nothing can be heard of the new reading keeps its text
    [Theory]
    [InlineData("delay x {\n  time 400 ms\n  loop { input 50 % }\n}\n")]
    [InlineData("delay x {\n  time 600 ms\n}\n")]
    [InlineData("delay x {\n  time 600 ms\n  sync 1/4\n  loop { input 50 % }\n}\n")]
    [InlineData("midi-clip x {\n  notes 1:0:1:60:100 8:0:1:60:100\n}\n")]
    [InlineData("midi-clip x at 1 for 12 {\n  notes 1:0:1:60:100 10:0:1:60:100\n}\n")]
    [InlineData("midi-clip x {\n  bars 4\n  notes 1:0:1:60:100 10:0:1:60:100\n}\n")]
    [InlineData("synth s {\n}\nsend x {\n  from s.audio -> audio1\n}\n")]
    [InlineData("midi-clip s {\n  notes 1:0:1:60:100\n}\nmidi-clip x {\n  bars 8\n  notes s.notes |> repeat(2)\n}\n")]
    [InlineData("synth s {\n}\ngate x {\n  from s.audio -> audio\n}\n")]
    [InlineData("width x {\n  width 150\n}\n")]
    [InlineData("width x {\n  width auto(1:50, 3:150)\n}\n")]
    [InlineData("midi-clip x {\n  bars 2\n  melody C4:1/2 E4:1/2 G4:1\n}\n")]
    [InlineData("physical x {\n  model flute\n  preset crystal\n}\n")]
    [InlineData("physical x {\n  model clarinet\n}\n")]
    [InlineData("sequencer x {\n  sequence {\n    sequencer 1\n    channel k drum\n    pattern a\n      k x...\n    playlist\n      clip a track=1 at=1 for=1\n  }\n}\n")]
    [InlineData("synth s {\n}\nmaster x {\n  tail off\n  from s.audio -> audio\n}\n")]
    [InlineData("synth x at 1 for 1, 3 for 1 {\n}\n")]
    [InlineData("midi-clip s {\n  notes 1:0:1:60:100\n}\nsynth x at 1 for 1, 2 for 2 {\n  from s.notes -> notes\n}\n")]
    [InlineData("midi-clip s {\n  notes 1:0:1:60:100\n}\npiano x at 1 for 1, 3 for 1 {\n  from s.notes -> notes\n}\n")]
    public void The_step_writes_a_word_only_where_it_can_be_heard(string blocks)
    {
        string migrated = Migrated(Song(blocks));
        Assert.DoesNotContain(SoundWords.All, w => migrated.Contains($"  {w.Parameter} ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("long-time", "echo")]
    [InlineData("key-input", "opened")]
    [InlineData("key-input", "held")]
    [InlineData("high-notes", "flute")]
    [InlineData("bow-loop", "bell")]
    [InlineData("tone-level", "tones")]
    [InlineData("gap-notes", "lead")]
    [Trait("Speed", "Slow")]
    public async Task Exact_live_play_is_the_build_in_both_readings(string word, string block)
    {
        string migrated = Migrated(Old(word));
        foreach (string song in new[] { migrated, migrated.Replace($"  {word} {AmpleMigrationWord}\n", string.Empty, StringComparison.Ordinal) })
        {
            (EngineRig rig, BuildReport built, AmpleDocument doc) = await BuildAsync(song);
            using (rig)
            {
                Dictionary<string, byte[]> notes = doc.Blocks.Where(b => b.Type == "midi-clip").ToDictionary(b => b.Name, b => P.NotesOf(rig, built, b.Name), StringComparer.Ordinal);
                short[][] want = P.Take(rig, built, block);
                int bars = doc.Blocks.SelectMany(b => b.Parts).Max(p => p.At + p.Length - 1);
                long length = want[0].LongLength;
                foreach ((long a, long b) in new[] { (0L, length), (length / 3, (length / 3) + 5000) })
                {
                    Assert.Equal(0, P.Differ(new Planner(EngineRig.Spec, doc, notes, bars, P.FromStart).Range(block, a, b), want, a, b));
                }
            }
        }
    }

    // worked out by hand: 600 ms at 44.1 kHz is 26460 samples; in 32 bits 60000 x 44100 is below zero
    [Theory]
    [InlineData("600 ms", false, 26460)]
    [InlineData("486.95 ms", false, 21474)]
    [InlineData("486.95 ms", true, 21474)]
    [InlineData("600 ms", true, -16490)]
    public void The_time_of_a_delay_in_samples(string time, bool legacy, double samples) => Assert.Equal(samples, DelayTime.Samples(time, 44100, legacy));

    [Fact]
    public async Task The_echo_of_a_long_time_comes_when_it_says()
    {
        const string Blocks = "midi-clip hit at 1 for 1 {\n  notes 1:0:0.05:60:120\n}\nsynth s {\n  release 1 ms\n  from hit.notes -> notes\n}\n"
            + "delay x at 1 for 1 {\n  time 600 ms\n  feedback 0 %\n  mix 50 %\n  from s.audio -> audio\n  loop { input 100 % }\n}\nmaster out {\n  tail off\n  from x.audio -> audio\n}\n";
        (EngineRig rig, BuildReport built, _) = await BuildAsync(Song(Blocks, 4));
        using (rig)
        {
            short[] x = P.Take(rig, built, "x")[0];
            Assert.Equal(-1, x.AsSpan(8000, 26460 - 8000 - 5).IndexOfAnyExcept((short)0));
            Assert.True(x.AsSpan(26460 - 5, 2000).IndexOfAnyExcept((short)0) >= 0);
        }
    }

    [Theory]
    [InlineData("midi-clip x {\n  notes 1:0:1:60:100 10:0:1:60:100\n}\n", 10)]
    [InlineData("midi-clip x {\n  notes 1:0:1:60:100\n}\n", 8)]
    [InlineData("midi-clip x {\n  open-length ample-legacy-v0.3.2\n  notes 1:0:1:60:100 10:0:1:60:100\n}\n", 8)]
    [InlineData("midi-clip x {\n  melody C4:10\n}\n", 8)]
    [InlineData("drums x {\n  patterns \"a=kick:x... / b=snare:x...\"\n  song a*9 b*3\n}\n", 12)]
    [InlineData("drums x {\n  patterns \"a=kick:x... / b=snare:x...\"\n  song a*2 b\n}\n", 8)]
    public void A_block_without_a_length_is_as_long_as_what_it_holds(string block, int bars)
    {
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(Song(block, 4)));
        Assert.Equal(bars, BuildEngine.EffectiveBars(doc.Blocks.Single(), doc, BuildFiles.None, EngineRig.Spec));
    }

    [Theory]
    [InlineData("a*9 b*3", 12)]
    [InlineData("a, b*2 c", 4)]
    [InlineData("", 0)]
    [InlineData("a*x", 0)]
    [InlineData("a*99999999999999999999", 0)]
    [InlineData("a*20000", 0)]
    public void The_bars_of_a_drum_song(string song, int bars) =>
        Assert.Equal(bars, OpenLength.SongLineBars(EngineRig.Parse(Song($"drums x {{\n  song {song}\n}}\n", 4)).Blocks.Single()));

    [Fact]
    public async Task A_note_of_a_melody_sounds_as_long_as_it_says_and_is_struck_once()
    {
        (EngineRig rig, BuildReport built, _) = await BuildAsync(Migrated(Old("long-notes")).Replace($"  long-notes {AmpleMigrationWord}\n", string.Empty, StringComparison.Ordinal));
        using (rig)
        {
            string notes = System.Text.Encoding.UTF8.GetString(P.NotesOf(rig, built, "tune"));
            using System.Text.Json.JsonDocument json = System.Text.Json.JsonDocument.Parse(notes);
            double[] beats = [.. json.RootElement.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("beats").GetDouble())];
            Assert.Equal([3, 1, 1, 3, 1], beats);   // c4, e4 over the line, g4, c5 of one beat
        }
    }

    [Theory]
    [InlineData("s.notes |> shift(1bar)", "2:0:1:60:100")]
    [InlineData("s.notes |> shift(1bar) |> bars(2..3)", "1:0:1:60:100")]     // bar 2 begins after the three beats of bar 1, and what is chosen starts at bar 1
    public void Bars_of_a_pipeline_are_those_of_the_song(string steps, string first)
    {
        // bar 1 has three beats, the bars after it four
        ClipBars bars = ClipBars.Of(EngineRig.Parse(Song(string.Empty, 4, "tempo 120  meter 3/4  meter 4/4 at 2")).Project, 1);
        NotePipeline.Context context = new()
        {
            Tempo = "120",
            Bars = bars,
            ExactSteps = true,
            Source = _ => new NotePipeline.SourceInfo(new PipeValue { Events = [new PipeNote(0, NotePipeline.Beat, 60, 100, string.Empty, string.Empty)], Span = bars.Start(3) }, "s", null),
        };
        PipeResult moved = NotePipeline.Evaluate(steps, context);
        Assert.Empty(moved.Errors);
        Assert.StartsWith(first, moved.Notes!, StringComparison.Ordinal);
        Assert.Equal(3 * NotePipeline.Beat, bars.Start(2));
    }

    [Fact]
    public async Task A_song_that_ends_on_held_notes_has_their_release_in_its_tail()
    {
        string now = Migrated(Old("last-notes")).Replace($"  last-notes {AmpleMigrationWord}\n", string.Empty, StringComparison.Ordinal);
        (EngineRig rig, BuildReport built, _) = await BuildAsync(now);
        (EngineRig old, BuildReport kept, _) = await BuildAsync(Old("last-notes"));
        using (rig) using (old)
        {
            const int End = 2 * 44100;   // two bars at 240 BPM
            Assert.Equal(End, P.Take(old, kept, "lead")[0].Length);
            Assert.True(P.Take(rig, built, "lead")[0].Length > End);
            short[] sound = P.Take(rig, built, "master")[0], cut = P.Take(old, kept, "master")[0];
            Assert.True(sound.Length > End && sound.AsSpan(End + 4410, 4410).IndexOfAnyExcept((short)0) >= 0);
            Assert.True(cut.Length <= End || cut.AsSpan(End + 4410).IndexOfAnyExcept((short)0) < 0);
        }
    }

    [Fact]
    public async Task Every_note_of_a_modal_dies_out()
    {
        foreach (int geometry in Enumerable.Range(0, 11).Select(i => i * 10))
        {
            string song = Song($"midi-clip t at 1 for 3 {{\n  notes 1:0:1:60:110 1:0:1:79:110 1:0:1:96:110\n}}\n"
                + $"modal x {{\n  voices 3\n  geometry {geometry} %\n  damping 60 %\n  gain -12 dB\n  from t.notes -> notes\n}}\n"
                + "master out {\n  tail off\n  from x.audio -> audio\n}\n", 4);
            (EngineRig rig, BuildReport built, _) = await BuildAsync(song);
            using (rig)
            {
                short[] x = P.Take(rig, built, "x")[0];
                int first = x.Take(P.Bar / 2).Max(v => Math.Abs((int)v)), last = x.Skip((3 * P.Bar) - 22050).Max(v => Math.Abs((int)v));
                Assert.True(first > 100 && last < first / 4, $"geometry {geometry}: {first} at the start, {last} at the end");
            }
        }
    }

    [Fact]
    public async Task One_tone_at_full_velocity_stays_below_full_scale()
    {
        (EngineRig rig, BuildReport built, _) = await BuildAsync(Song("sequencer x at 1 for 1 {\n  sequence {\n    sequencer 1\n    channel a notes\n    pattern p bars=1\n      a 1:0:4:60:127\n"
            + "    playlist\n      clip p track=1 at=1 for=1\n  }\n}\nmaster out {\n  tail off\n  from x.audio -> audio\n}\n", 4));
        using (rig) Assert.InRange(P.Take(rig, built, "x")[0].Max(v => Math.Abs((int)v)), 4000, 127 * 2 * ToneLevel.Step * 2);
    }
}
