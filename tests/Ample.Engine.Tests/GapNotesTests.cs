using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// No note begins in a bar in which its instrument has no clip, from ample 4 on (<see cref="GapNotes"/>, <see cref="PlayedNotes"/>): a clip deleted from the middle is silent, whatever plays
/// it. A song of ample 1 to 3 and a block with the word keep the notes.
/// </summary>
[Trait("Category", "Engine")]
public sealed class GapNotesTests
{
    private const string Gap = "at 1 for 1, 3 for 1", Keep = "  gap-notes ample-legacy-v0.3.2\n", Sequence =
        "  sequence {\n    sequencer 1\n    channel l notes wave=saw\n    pattern a bars=3\n      l 1:0:1:60:100 2:0:1:62:100 3:0:1:64:100\n    playlist\n      clip a track=1 at=1 for=3\n  }\n";

    // a note at the start of every bar, short enough to have rung out in the second half of the bar
    private static string Song(int ample, string instrument, string lines = "", string places = Gap, string melody = "c4:1 r:3 e4:1 r:3 g4:1 r:3")
    {
        string from = instrument == "sequencer" ? Sequence : "  from riff.notes -> notes\n";
        return $"composition \"x\" {{ ample {ample}  takes 16  tempo 120  master-seed 7 }}\nmidi-clip riff at 1 for 3 {{\n  melody \"{melody}\"\n}}\n"
            + $"{instrument} lead {places} {{\n{lines}{from}}}\nmaster out {{\n  tail off\n  from lead.audio -> audio\n}}\n";
    }

    private static async Task<(double[] Peaks, short[][] Sound, string TakeId)> BuildAsync(string song, Action<string>? files = null)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        files?.Invoke(rig.ProjectRoot);
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        BuildReport built = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in built.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        short[][] sound = P.Take(rig, built, "lead");
        // the loudest sample of every quarter of a bar
        int part = P.Bar / 4;
        double[] peaks = [.. Enumerable.Range(0, sound[0].Length / part).Select(q => sound.Max(c => c.AsSpan(q * part, part).ToArray().Max(v => Math.Abs((int)v)) / 32768.0))];
        return (peaks, sound, built.Blocks.Single(b => b.Block == "lead").TakeId!);
    }

    public static TheoryData<string> Instruments() => ["synth", "macro", "physical", "mda-dx10", "mda-epiano", "mda-piano", "delay-llama", "sequencer"];

    [Theory]
    [MemberData(nameof(Instruments))]
    public async Task A_bar_without_a_clip_begins_no_note(string instrument)
    {
        double[] now = (await BuildAsync(Song(4, instrument))).Peaks, old = (await BuildAsync(Song(3, instrument))).Peaks, kept = (await BuildAsync(Song(4, instrument, Keep))).Peaks;
        Assert.True(now[0] > 0.01 && now[8] > 0.01, "bars 1 and 3 play");
        Assert.True(old[4] > 0.01, "ample 3 plays the note of bar 2");
        Assert.True(kept[4] > 0.01, "the word keeps it");
        Assert.True(now[4] < now[0] / 10, $"bar 2 begins with {now[4]}");
        Assert.True(now[6] < now[0] / 100, $"bar 2 holds {now[6]}");
    }

    [Fact]
    public async Task A_held_note_ends_at_the_bar_line_rings_out_and_begins_again()
    {
        short[] made = (await BuildAsync(Song(4, "synth", "  release 200 ms\n", melody: "c4:12"))).Sound[0];
        int Peak(int from, int frames) => made.AsSpan(from, frames).ToArray().Max(v => Math.Abs((int)v));
        Assert.True(Peak(P.Bar + 100, 1000) > 100, "the release rings into the gap");
        Assert.InRange(Peak(P.Bar + (P.Bar / 2), P.Bar / 2), 0, 1);
        Assert.True(Peak(2 * P.Bar, 4000) > 1000, "bar 3 strikes it again");
    }

    [Theory]
    [InlineData("synth")]
    [InlineData("sequencer")]
    public async Task The_words_of_the_older_reading_are_its_bytes(string instrument)
    {
        string old = Song(3, instrument), migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Contains(Keep.Trim(), migrated, StringComparison.Ordinal);
        Assert.Equal((await BuildAsync(old)).Sound, (await BuildAsync(migrated)).Sound);
        string fresh = AmpleMigration.Plan(old, EngineRig.Spec, newSound: _ => true).Text;
        Assert.DoesNotContain(GapNotes.Parameter, fresh, StringComparison.Ordinal);
        Assert.InRange((await BuildAsync(fresh)).Sound[0].AsSpan(P.Bar + (P.Bar / 2), P.Bar / 2).ToArray().Max(v => Math.Abs((int)v)), 0, 1);
    }

    // the whole build of one song in ample 4: with the word it plays the note of bar 2, without it is the song that never had that note, sample for sample
    [Theory]
    [MemberData(nameof(Instruments))]
    public async Task A_song_with_a_gap_is_the_song_without_that_note(string instrument)
    {
        static string Without(string song) => song.Replace(" r:3 e4:1 r:3", " r:7", StringComparison.Ordinal).Replace(" 2:0:1:62:100", string.Empty, StringComparison.Ordinal);
        string song = Song(4, instrument);
        Assert.NotEqual(song, Without(song));
        short[][] made = (await BuildAsync(song)).Sound;
        Assert.Equal((await BuildAsync(Without(song))).Sound, made);
        Assert.NotEqual((await BuildAsync(Song(4, instrument, Keep))).Sound, made);
    }

    // the places of the take count from its first clip, wherever it stands in the song
    [Fact]
    public async Task The_gap_counts_from_the_first_clip() =>
        Assert.Equal((await BuildAsync(Song(4, "synth"))).Sound, (await BuildAsync(Song(4, "synth", places: "at 5 for 1, 7 for 1"))).Sound);

    [Fact]
    public async Task A_song_without_a_gap_gets_the_take_it_had()
    {
        string plain = (await BuildAsync(Song(4, "synth", places: "at 1 for 3"))).TakeId;
        Assert.NotEmpty(plain);
        BlockNode block = EngineRig.Parse(Song(4, "synth", places: "at 1 for 3")).Blocks.Single(b => b.Name == "lead");
        Assert.False(GapNotes.HasGap(block));
        byte[] notes = Encoding.UTF8.GetBytes("""{ "ppq": 4, "notes": [ {"bar":2,"beat":0} ] }""");
        Assert.Same(notes, PlayedNotes.Of(block, notes));
    }

    [Theory]
    [InlineData("synth", "", 4, "1 3")]
    [InlineData("synth", "", 3, "1 2 3")]
    [InlineData("synth", Keep, 4, "1 2 3")]
    [InlineData("synth", "  gap-notes silent\n", 3, "1 3")]
    [InlineData("plugin-instrument", "", 4, "1 3")]
    [InlineData("plugin-instrument", "", 3, "1 2 3")]
    [InlineData("modal", "", 4, "1 3")]
    [InlineData("sampler", "", 4, "1 3")]
    [InlineData("sampler", "", 3, "1 2 3")]
    [InlineData("drum-voice", "", 4, "1 3")]
    [InlineData("opl", "", 3, "1 3")]
    [InlineData("piano", "", 4, "1 2 3")]   // it asks its bars itself
    [InlineData("guitar", "", 4, "1 2 3")]   // it asks its bars itself and keeps the bytes it had
    public void The_notes_a_block_gets(string type, string lines, int ample, string bars)
    {
        AmpleDocument song = AmpleVersions.ForBuild(Parser.Parse(Song(ample, type, lines), EngineRig.Spec));
        byte[] notes = Encoding.UTF8.GetBytes("""{"ppq":4,"notes":[{"bar":1,"beat":0},{"bar":2,"beat":0},{"bar":3,"beat":0}],"bend":[1]}""");
        string made = Encoding.UTF8.GetString(PlayedNotes.Of(song.Blocks.Single(b => b.Name == "lead"), notes)!);
        Assert.Equal(bars, string.Join(' ', Enumerable.Range(1, 3).Where(b => made.Contains($"\"bar\":{b}", StringComparison.Ordinal))));
        Assert.EndsWith("\"bend\":[1]}", made, StringComparison.Ordinal);
    }

    // live play of any instrument gets the notes in one place: what it plays is the build, also from the middle of the gap
    [Theory]
    [InlineData("synth", 4)]
    [InlineData("synth", 3)]
    [InlineData("mda-epiano", 4)]
    [InlineData("sequencer", 4)]
    public async Task Live_play_is_the_build(string instrument, int ample)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parser.Parse(Song(ample, instrument), EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        BuildReport built = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["riff"] = P.NotesOf(rig, built, "riff") };
        short[][] want = P.Take(rig, built, "lead");
        foreach ((long a, long b) in new[] { (0L, want[0].LongLength), (P.Bar + 5000L, P.Bar + 9000L), ((2L * P.Bar) - 300, (2L * P.Bar) + 4000) })
        {
            Assert.Equal(0, P.Differ(new Planner(EngineRig.Spec, doc, notes, 3, P.FromStart).Range("lead", a, b), want, a, b));
        }
    }

    // a glide holds the voice before it until it is done: behind a gap the first note of a channel is struck, or bar 1 would sound through bar 2
    private const string Glide = "1:0:1:60:100 2:0:1:62:100 3:0:1:64:100;port=200 3:1:1:67:100;port=200";

    private static string GlideSong(int ample, string lines = "", string places = Gap, string notes = Glide, string head = "") =>
        $"composition \"x\" {{ ample {ample}  takes 16  tempo 120  {head}  master-seed 7 }}\nmidi-clip riff at 1 for 3 {{\n  notes {notes}\n}}\n"
        + $"synth lead {places} {{\n{lines}  from riff.notes -> notes\n}}\nmaster out {{\n  tail off\n  from lead.audio -> audio\n}}\n";

    [Fact]
    public async Task A_glide_behind_a_gap_does_not_sound_through_it()
    {
        double[] now = (await BuildAsync(GlideSong(4))).Peaks;
        Assert.InRange(now.AsSpan(5, 3).ToArray().Max(), 0, 1.0 / 32768);
        Assert.True(now[8] > 0.01, "bar 3 strikes its first note");
        // a rest in the clip is a gap like any other: nothing falls away there, and the glide still begins again
        Assert.InRange((await BuildAsync(GlideSong(4, notes: Glide.Replace("2:0:1:62:100 ", string.Empty, StringComparison.Ordinal)))).Peaks.AsSpan(5, 3).ToArray().Max(), 0, 1.0 / 32768);
        Assert.Equal((await BuildAsync(GlideSong(3))).Sound, (await BuildAsync(GlideSong(4, Keep))).Sound);
    }

    [Theory]
    [InlineData("synth")]
    [InlineData("sampler")]
    public void Only_the_first_note_of_a_channel_behind_a_gap_loses_its_glide(string type)
    {
        const string before = """{"notes":[{"bar":1,"beat":1,"port":5},""", gap = """{"bar":2,"beat":0,"port":6},""", second = """{"bar":3,"beat":1,"port":7},""";
        const string slide = """{"bar":3,"beat":0,"slide":true,"port":10},""";
        byte[] notes = Encoding.UTF8.GetBytes(
            before + gap + second + """{"bar":3,"beat":0.5,"port":8,"pan":9},""" + slide + """{"bar":3,"beat":2,"channel":1,"port":11}]}""");
        string Made(int ample) => Encoding.UTF8.GetString(
            PlayedNotes.Of(AmpleVersions.ForBuild(Parser.Parse(Song(ample, type), EngineRig.Spec)).Blocks.Single(b => b.Name == "lead"), notes)!);
        Assert.Equal(before + second + """{"bar":3,"beat":0.5,"pan":9},""" + slide + """{"bar":3,"beat":2,"channel":1}]}""", Made(4));
        Assert.Equal(Encoding.UTF8.GetString(notes), Made(3));
    }

    // live play is the build with a glide too, also on the clock of a song with a later tempo
    [Theory]
    [InlineData("")]
    [InlineData("tempo 90 at 2")]
    public async Task A_glide_behind_a_gap_plays_live_as_it_is_built(string head)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parser.Parse(GlideSong(4, head: head), EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        BuildReport built = await rig.Engine.BuildAsync(doc);
        short[] want = P.Take(rig, built, "lead")[0];
        SongClock clock = SongClock.Of(doc.Project, 44100);
        int middle = (int)(clock.BarStart(2) + clock.BarFrames(2) / 2), end = (int)clock.BarStart(3);
        Assert.InRange(want.AsSpan(middle, end - middle).ToArray().Max(v => Math.Abs((int)v)), 0, 1);
        BlockNode lead = AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Name == "lead");
        IStreamingInstrument twin = StreamingInstruments.Create(
            lead, EngineRig.Spec.Templates["synth"], P.NotesOf(rig, built, "riff"), LiveTempoTwinTests.TimingOf(doc, lead), 3, BuildEngine.RenderSeed(doc, lead), rig.ProjectRoot)!;
        int[] live = new int[2 * want.Length];
        for (int at = 0; at < want.Length; at += 512) twin.Render(live.AsSpan(2 * at, 2 * Math.Min(512, want.Length - at)), Math.Min(512, want.Length - at), 2);
        Assert.Equal(want, live.Where((_, k) => k % 2 == 0).Select(v => (short)v));
    }

    // the clip that is silent now can be switched on later: the word stands there already
    [Theory]
    [InlineData("riff at 1 for 3 {", "riff at 1 for 3 disabled {")]
    [InlineData("  from riff.notes -> notes", "  from riff.notes -> notes disabled")]
    public void A_clip_that_is_switched_off_still_gets_the_word(string on, string off)
    {
        string song = Song(3, "synth").Replace(on, off, StringComparison.Ordinal);
        BlockNode lead = EngineRig.Parse(song).Blocks.Single(b => b.Name == "lead");
        Assert.True(EngineRig.Parse(song).Blocks.Single(b => b.Name == "riff").Flags.Contains("disabled") || lead.Froms[0].Disabled, "the song says it is off");
        Assert.Contains(Keep.Trim(), AmpleMigration.Plan(song, EngineRig.Spec).Text, StringComparison.Ordinal);
    }

    // a loop channel stops at the gap and goes on behind it where the playlist is
    [Theory]
    [InlineData(4, false)]
    [InlineData(3, true)]
    public async Task A_loop_channel_of_a_sequencer_is_silent_in_the_gap(int ample, bool plays)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        short[] loop = [.. Enumerable.Range(0, 3 * P.Bar).Select(i => (short)(4000 + (i / P.Bar * 2000)))];
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "samples", "loop.wav"), Wav.Encode(loop, 44100));
        string song = $"composition \"x\" {{ ample {ample}  takes 16  tempo 120  master-seed 7 }}\nsequencer lead {Gap} {{\n  sequence {{\n    sequencer 1\n"
            + "    channel l loop file=samples/loop.wav bars=3\n    pattern a bars=3\n      l on\n    playlist\n      clip a track=1 at=1 for=3\n  }\n}\n"
            + "master out {\n  tail off\n  from lead.audio -> audio\n}\n";
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec);
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        short[] made = P.Take(rig, await rig.Engine.BuildAsync(doc), "lead")[0];
        int At(int bar) => made[(bar * P.Bar) + (P.Bar / 2)];
        Assert.True(At(0) > 0 && At(2) > At(0), $"bar 1 {At(0)}, bar 3 {At(2)}: the loop is at its third bar");
        Assert.Equal(plays, At(1) != 0);
    }

    [Fact]
    public async Task A_drum_voice_block_is_silent_in_the_gap()
    {
        string Song4(int ample) => Song(ample, "drum-voice", "  voice kick { preset 808-kick  decay 300ms }\n  pattern kick:................\n", melody: "c2:1 r:3 c2:1 r:3 c2:1 r:3");
        double[] now = (await BuildAsync(Song4(4))).Peaks, old = (await BuildAsync(Song4(3))).Peaks;
        Assert.True(now[0] > 0.001 && now[8] > 0.001 && old[4] > 0.001, "the kick plays");
        Assert.True(now[6] < now[0] / 100, $"bar 2 holds {now[6]}");
        Assert.True(now[4] < old[4] / 2, $"bar 2 begins with {now[4]}, in ample 3 {old[4]}");
    }

    // the instruments that were silent in a gap but for a glide behind it: a set of recordings and a SoundFont of the project
    internal static void Recordings(string root)
    {
        string set = Directory.CreateDirectory(Path.Combine(root, "samples", "own")).FullName;
        foreach ((string name, int midi) in new[] { ("c2", 36), ("c3", 48), ("c4", 60), ("c5", 72) })
        {
            double step = 2 * Math.PI * 440 * Math.Pow(2, (midi - 69) / 12.0) / 44100;
            File.WriteAllBytes(Path.Combine(set, name + ".wav"), Wav.Encode([.. Enumerable.Range(0, 8 * 44100).Select(i => (short)(12000 * Math.Sin(step * i)))], 44100));
        }

        File.Copy(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec-tests", "sf2-twin", "fonts", "plain.sf2"), Path.Combine(root, "own.sf2"));
    }

    [Theory]
    [InlineData("piano", "  set samples/own\n")]
    [InlineData("bass", "  set samples/own\n")]
    [InlineData("gm", "  file own.sf2\n  program 5\n")]
    [InlineData("midi-render", "  file own.sf2\n  program 5\n")]
    public async Task A_glide_behind_a_gap_does_not_hold_a_recorded_note_through_it(string type, string lines)
    {
        string Made(int ample, string more = "", string notes = Glide) => GlideSong(ample, lines + more, notes: notes).Replace("synth lead", type + " lead", StringComparison.Ordinal);
        double[] now = (await BuildAsync(Made(4), Recordings)).Peaks;
        (double[] old, short[][] sound, _) = await BuildAsync(Made(3), Recordings);
        Assert.True(now[0] > 0.01 && now[8] > 0.01, "bars 1 and 3 play");
        Assert.True(old[6] > 0.01, $"ample 3 holds the note of bar 1 in bar 2: {old[6]}");
        Assert.True(now[6] < now[0] / 50, $"bar 2 holds {now[6]}");
        string migrated = AmpleMigration.Plan(Made(3), EngineRig.Spec).Text;
        Assert.Contains(Keep.Trim(), migrated, StringComparison.Ordinal);
        Assert.Equal(sound, (await BuildAsync(migrated, Recordings)).Sound);

        // without a glide it was silent already: no word, and the same sound
        string plain = Made(3, notes: "1:0:1:60:100 2:0:1:62:100 3:0:1:64:100");
        Assert.DoesNotContain(GapNotes.Parameter, AmpleMigration.Plan(plain, EngineRig.Spec).Text, StringComparison.Ordinal);
        Assert.Equal((await BuildAsync(plain, Recordings)).Sound, (await BuildAsync(plain.Replace("ample 3", "ample 4", StringComparison.Ordinal), Recordings)).Sound);
    }

    // a guitar never strummed in a gap, but its last strum rang until the next one: from ample 4 on it stops at the bar line, with the eighth of a second a strum has when the next takes over
    [Theory]
    [InlineData("D...............", Glide)]
    [InlineData("D.......D.......", "1:0:4:60:100 2:0:4:62:100 3:0:4:64:100")]
    [InlineData("D.......D.......", "1:0:4:60:100;pan=30 2:0:4:62:100 3:0:4:64:100")]
    public async Task The_last_strum_before_a_gap_stops_at_the_bar_line(string strum, string notes)
    {
        string Made(int ample, string more = "") => GlideSong(ample, $"  set samples/own\n  strum {strum}\n  humanize 0\n{more}", notes: notes)
            .Replace("synth lead", "guitar lead", StringComparison.Ordinal);
        short[] now = (await BuildAsync(Made(4), Recordings)).Sound[0];
        (_, short[][] sound, _) = await BuildAsync(Made(3), Recordings);
        short[] old = sound[0];
        int fade = 44100 / 8, stops = P.Bar, goesOn = now.Length - P.Bar;
        int Peak(short[] take, int from, int to) => take[from..to].Max(v => Math.Abs((int)v));
        Assert.Equal(old[..stops], now[..stops]);
        Assert.True(Peak(now, stops, stops + (fade / 4)) > 1000, "it fades and is not cut");
        Assert.InRange(Peak(now, stops + (fade / 2), stops + fade), 1, Peak(old, stops + (fade / 2), stops + fade) - 1);
        Assert.InRange(Peak(now, stops + fade + 2000, goesOn), 0, 0);
        Assert.True(Peak(old, stops + fade + 2000, goesOn) > 1000, "ample 3 rings through the gap");
        Assert.True(Peak(now, goesOn, goesOn + 4000) > 1000, "the clip behind the gap plays");

        string migrated = AmpleMigration.Plan(Made(3), EngineRig.Spec).Text;
        Assert.Contains(Keep.Trim(), migrated, StringComparison.Ordinal);
        Assert.Equal(sound, (await BuildAsync(migrated, Recordings)).Sound);
        Assert.Equal(sound, (await BuildAsync(Made(4, Keep), Recordings)).Sound);
    }

    private static string Strummed(int ample, string clip = Gap, string notes = "1:0:4:60:100 3:0:4:64:100", string own = "at 1 for 3", string head = "", string riff = "", string more = "") =>
        $"composition \"x\" {{ ample {ample}  takes 16  tempo 120  {head}  master-seed 7 }}\nmidi-clip riff {clip} {{\n  notes {notes}\n{riff}}}\n"
        + $"transpose up at 1 for 3 {{\n  semitones 0\n  from riff.notes -> notes\n}}\n"
        + $"guitar lead {own} {{\n  set samples/own\n  strum D...............\n  humanize 0\n{more}  from up.notes -> notes\n}}\nmaster out {{\n  tail off\n  from lead.audio -> audio\n}}\n";

    private static int Loudest(short[] take, int from, int to) => take[from..to].Max(v => Math.Abs((int)v));

    // a gap in the clip that gives the chords stops the strum as a gap of the guitar does (NoteGaps, what the Playlist draws); a bar of a placed clip without a chord does not
    [Theory]
    [InlineData("1:0:4:60:100 3:0:4:64:100", "")]
    [InlineData("1:0:4:60:100 2:0:4:62:100 3:0:4:64:100", "")]
    [InlineData("1:0:4:60:100 3:0:4:64:100", "restart")]
    public async Task The_last_strum_stops_at_a_gap_of_the_clip_that_gives_its_chords(string notes, string kind)
    {
        string riff = kind == "restart" ? "  placements restart\n" : string.Empty;
        string Made(int ample, string more = "") => Strummed(ample, notes: notes, riff: riff, more: more);
        short[] now = (await BuildAsync(Made(4), Recordings)).Sound[0];
        (_, short[][] old, _) = await BuildAsync(Made(3), Recordings);
        int silent = P.Bar + (44100 / 8);
        Assert.Equal(old[0][..P.Bar], now[..P.Bar]);
        Assert.True(Loudest(now, P.Bar, P.Bar + 1000) > 1000, "it fades and is not cut");
        Assert.Equal(0, Loudest(now, silent, 2 * P.Bar));
        Assert.True(Loudest(old[0], silent, 2 * P.Bar) > 1000, "ample 3 sounds there");
        Assert.True(Loudest(now, 2 * P.Bar, (2 * P.Bar) + 4000) > 1000, "the clip behind the gap plays");

        string migrated = AmpleMigration.Plan(Made(3), EngineRig.Spec).Text;
        Assert.Contains(Keep.Trim(), migrated, StringComparison.Ordinal);
        Assert.Equal(old, (await BuildAsync(migrated, Recordings)).Sound);
        if (!notes.Contains(" 2:", StringComparison.Ordinal)) Assert.Equal(old, (await BuildAsync(Made(4, Keep), Recordings)).Sound);
    }

    [Fact]
    public async Task An_empty_bar_of_a_placed_clip_lets_the_strum_ring_and_a_clip_that_moves_makes_another_take()
    {
        (_, short[][] empty, string ringsId) = await BuildAsync(Strummed(4, "at 1 for 3"), Recordings);
        Assert.True(Loudest(empty[0], P.Bar + (P.Bar / 2), 2 * P.Bar) > 1000);
        Assert.Equal((await BuildAsync(Strummed(3, "at 1 for 3"), Recordings)).Sound, empty);
        Assert.DoesNotContain(GapNotes.Parameter, AmpleMigration.Plan(Strummed(3, "at 1 for 3"), EngineRig.Spec).Text, StringComparison.Ordinal);
        // the same notes, with and without the clip in the middle
        Assert.NotEqual(ringsId, (await BuildAsync(Strummed(4), Recordings)).TakeId);
    }

    // a build puts the notes in the place of a formula; the clips it takes them from are still known, so the strum stops where the Playlist draws the bar as silent
    [Theory]
    [InlineData("riff.notes |> transpose(12)")]
    [InlineData("riff.notes |> merge(more.notes)")]
    public async Task The_last_strum_stops_at_a_gap_that_comes_through_a_formula(string formula)
    {
        string Made(int ample) => Strummed(ample).Replace("transpose up at 1 for 3 {\n  semitones 0\n  from riff.notes -> notes\n}\n",
            $"midi-clip more {Gap} {{\n  notes 1:0:4:64:100 3:0:4:67:100\n}}\nmidi-clip up at 1 for 3 {{\n  notes {formula}\n}}\n", StringComparison.Ordinal);
        short[] now = (await BuildAsync(Made(4), Recordings)).Sound[0], old = (await BuildAsync(Made(3), Recordings)).Sound[0];
        AmpleDocument written = Parser.Parse(Made(4), EngineRig.Spec), read = Parser.Parse(Made(4), EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Equal([2], NoteGaps.SilentBars(written.Blocks, 4, written.Blocks.Single(b => b.Name == "lead")));
        Assert.Equal([2], NoteGaps.SilentBars(read.Blocks, 4, read.Blocks.Single(b => b.Name == "lead")));
        Assert.Equal(0, Loudest(now, P.Bar + (44100 / 8), 2 * P.Bar));
        Assert.True(Loudest(old, P.Bar + (44100 / 8), 2 * P.Bar) > 1000 && Loudest(now, 2 * P.Bar, 3 * P.Bar) > 1000);
        Assert.Equal(old, (await BuildAsync(AmpleMigration.Plan(Made(3), EngineRig.Spec).Text, Recordings)).Sound[0]);
    }

    // the notes are the same bytes with an empty bar and with a gap: a segment kept from the one is not played for the other
    [Fact]
    public async Task A_segment_is_named_after_the_bars_in_which_the_strum_stops()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Recordings(rig.ProjectRoot);
        string Key(string clip)
        {
            AmpleDocument doc = AmpleVersions.ForBuild(Parser.Parse(Strummed(4, clip, notes: "1:0:4:60:100 3:0:4:64:100"), EngineRig.Spec));
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["up"] = Encoding.UTF8.GetBytes("""{"notes":[{"bar":1,"beat":0,"beats":4,"pitch":60}]}""") };
            return new SegmentPlanner(EngineRig.Spec, doc, notes, 3, 0, ledger: new StateLedger()) { ProjectRoot = rig.ProjectRoot }.SegmentKey("lead");
        }

        Assert.Equal(Key(Gap), Key(Gap));
        Assert.NotEqual(Key(Gap), Key("at 1 for 3"));
    }

    // a song with later tempos shows the guitar its bars as one: the bars of the gap are still those of the song
    [Fact]
    public async Task In_a_song_with_later_tempos_the_last_strum_stops_there_too()
    {
        const string head = "tempo 90 at 3";
        short[] now = (await BuildAsync(Strummed(4, head: head), Recordings)).Sound[0], rings = (await BuildAsync(Strummed(4, head: head, more: Keep), Recordings)).Sound[0];
        Assert.Equal(rings[..P.Bar], now[..P.Bar]);
        Assert.Equal(0, Loudest(now, P.Bar + (44100 / 8), 2 * P.Bar));
        Assert.True(Loudest(rings, P.Bar + (44100 / 8), 2 * P.Bar) > 1000 && Loudest(now, 2 * P.Bar, 3 * P.Bar) > 1000);
        Assert.Equal((await BuildAsync(Strummed(4, "at 1 for 3", head: head), Recordings)).Sound[0], rings);
    }

    // the live twin of the Studio gets the bars with its notes, and a segment is named after them: the notes alone are the same with an empty bar
    [Theory]
    [InlineData("")]
    [InlineData("tempo 90 at 3")]
    public async Task The_last_strum_stops_live_as_it_is_built(string head)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Recordings(rig.ProjectRoot);
        AmpleDocument doc = Parser.Parse(Strummed(4, head: head), EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        BuildReport built = await rig.Engine.BuildAsync(doc);
        short[] want = P.Take(rig, built, "lead")[0];
        BlockNode lead = AmpleVersions.ForBuild(doc).Blocks.Single(b => b.Name == "lead");
        byte[] notes = P.NotesOf(rig, built, "up");
        IStreamingInstrument twin = StreamingInstruments.Create(lead, EngineRig.Spec.Templates["guitar"], PlayedNotes.WithStops(lead, notes, doc), LiveTempoTwinTests.TimingOf(doc, lead),
            3, BuildEngine.RenderSeed(doc, lead), rig.ProjectRoot)!;
        int[] live = new int[2 * want.Length];
        for (int at = 0; at < want.Length; at += 512) twin.Render(live.AsSpan(2 * at, 2 * Math.Min(512, want.Length - at)), Math.Min(512, want.Length - at), 2);
        Assert.Equal(want, live.Where((_, k) => k % 2 == 0).Select(v => (short)v));

        AmpleDocument Read(string song) => Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Same(notes, PlayedNotes.WithStops(lead, notes, Read(Strummed(4, "at 1 for 3", head: head))));
        Assert.Same(notes, PlayedNotes.WithStops(EngineRig.Parse(Strummed(4, more: Keep)).Blocks.Single(b => b.Name == "lead"), notes, Read(Strummed(4, more: Keep))));
    }

    // a module does not show the clip that gives its chords: its guitar keeps its sound with the word
    [Fact]
    public void A_guitar_whose_chords_come_from_what_is_not_seen_gets_the_word()
    {
        BlockNode lead = Parser.Parse(Strummed(3, "at 1 for 3"), EngineRig.Spec).Blocks.Single(b => b.Name == "lead");
        SongFacts alone = SongFacts.Of(null, [lead]) with { WritesText = true };
        Assert.True(GapNotes.Word.IsLegacy(GapNotes.Word.KeepLegacy(lead, alone)));
        Assert.Same(lead, GapNotes.Word.KeepLegacy(lead, SongFacts.Of(Parser.Parse(Strummed(3, "at 1 for 3"), EngineRig.Spec)) with { WritesText = true }));
    }

    // a guitar that begins later counts the bars of the clip from its own first clip, as its notes and the Playlist do
    [Fact]
    public async Task A_guitar_that_begins_later_stops_in_the_same_bar_of_its_notes()
    {
        short[] late = (await BuildAsync(Strummed(4, own: "at 5 for 3"), Recordings)).Sound[0];
        Assert.Equal((await BuildAsync(Strummed(4), Recordings)).Sound[0], late);
    }

    // with placements restart too: nothing begins in the gap in any version, and the last strum stops there from ample 4 on
    [Theory]
    [InlineData("")]
    [InlineData("  placements restart\n")]
    public async Task The_last_strum_of_a_guitar_channel_stops_at_a_gap_of_its_sequencer(string placements)
    {
        string Made(int ample) => $"composition \"x\" {{ ample {ample}  takes 16  tempo 120  master-seed 7 }}\nsequencer lead {Gap} {{\n{placements}  sequence {{\n    sequencer 1\n"
            + "    channel g guitar set=samples/own\n    pattern a bars=1\n      g D............... chords Am\n    playlist\n      clip a track=1 at=1 for=3\n  }\n}\n"
            + "master out {\n  tail off\n  from lead.audio -> audio\n}\n";
        short[] now = (await BuildAsync(Made(4), Recordings)).Sound[0], old = (await BuildAsync(Made(3), Recordings)).Sound[0];
        Assert.Equal(old[..P.Bar], now[..P.Bar]);
        Assert.Equal(0, Loudest(now, P.Bar + (44100 / 8), 2 * P.Bar));
        Assert.True(Loudest(old, P.Bar + (44100 / 8), 2 * P.Bar) > 1000 && Loudest(now, 2 * P.Bar, 3 * P.Bar) > 1000);
        Assert.Equal(old, (await BuildAsync(AmpleMigration.Plan(Made(3), EngineRig.Spec).Text, Recordings)).Sound[0]);
    }

    // without a guitar channel such a sequencer sounds the same in both versions, and gets no word
    [Fact]
    public async Task A_sequencer_that_begins_again_without_a_guitar_needs_no_word()
    {
        string old = Song(3, "sequencer", "  placements restart\n");
        string migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.DoesNotContain(GapNotes.Parameter, migrated, StringComparison.Ordinal);
        Assert.Equal((await BuildAsync(old)).Sound, (await BuildAsync(migrated)).Sound);
    }

    // a rest in the pattern, also of a whole bar, is no gap: the strum rings over it in every version, and without a gap nothing changes
    [Fact]
    public async Task A_rest_in_the_strum_pattern_lets_the_strum_ring()
    {
        const string lines = "  set samples/own\n  strum D...............|................\n  humanize 0\n";
        string Made(int ample) => GlideSong(ample, lines, "at 1 for 3").Replace("synth lead", "guitar lead", StringComparison.Ordinal);
        short[][] now = (await BuildAsync(Made(4), Recordings)).Sound;
        Assert.True(now[0][(P.Bar + (P.Bar / 2))..(2 * P.Bar)].Max(v => Math.Abs((int)v)) > 1000);
        Assert.Equal((await BuildAsync(Made(3), Recordings)).Sound, now);
        Assert.DoesNotContain(GapNotes.Parameter, AmpleMigration.Plan(Made(3), EngineRig.Spec).Text, StringComparison.Ordinal);
    }

    // a note held over the gap begins again behind it: it is a new note for what reads the notes too (the pressure of a plugin, a choke group)
    [Theory]
    [InlineData(4, "13", 2)]
    [InlineData(3, "123", 1)]
    public void A_note_held_over_a_gap_is_no_tied_piece_behind_it(int ample, string bars, int starts)
    {
        AmpleDocument song = AmpleVersions.ForBuild(Parser.Parse(Song(ample, "plugin-instrument"), EngineRig.Spec));
        byte[] made = PlayedNotes.Of(song.Blocks.Single(b => b.Name == "lead"), Encoding.UTF8.GetBytes(
            """{"notes":[{"bar":1,"beat":0,"beats":4,"pitch":60},{"bar":2,"beat":0,"beats":4,"pitch":60,"tie":true},{"bar":3,"beat":0,"beats":4,"pitch":60,"tie":true}]}"""))!;
        using System.Text.Json.JsonDocument read = System.Text.Json.JsonDocument.Parse(made);
        System.Text.Json.JsonElement[] notes = [.. read.RootElement.GetProperty("notes").EnumerateArray()];
        Assert.Equal(bars, string.Concat(notes.Select(n => n.GetProperty("bar").GetInt32())));
        Assert.Equal(starts, notes.Count(n => !n.TryGetProperty("tie", out _)));
    }
}
