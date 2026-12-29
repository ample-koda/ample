using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The keys of an SFZ file whose <c>&lt;control&gt;</c> has a <c>note_offset</c> or <c>octave_offset</c> (<see cref="SfzKeys"/>), for every block that plays one. What ample 4 has to play is told by
/// a second file, with the moved keys written by hand and no <c>&lt;control&gt;</c>; what ample 3 played, by one with the written keys.
/// </summary>
[Trait("Category", "Engine")]
public sealed class SfzKeysTests
{
    private const string Word = "  sfz-keys ample-legacy-v0.3.2\n";

    private static readonly string[] Blocks = ["sampler", "bass", "piano", "guitar", "drums", "drums-map", "drums-fallback", "drums-voice", "sequencer", "sequence-file"];

    public static TheoryData<string> Kinds() => [.. Blocks];

    // three samples of another pitch each, so another key is another sound
    private static string Regions(int moved) => string.Concat(Enumerable.Range(0, 5).Select(i =>
        $"<region> sample={"abcab"[i]}.wav lokey={24 + (12 * i) + moved} hikey={35 + (12 * i) + moved} pitch_keycenter={26 + (12 * i) + moved}\n"));

    private static readonly int[] DrumKeys = [36, 38, 40, 42];

    private static string Drums(int moved) => string.Concat(DrumKeys.Select((k, i) => $"<region> sample={"abca"[i]}.wav key={k + moved}\n"));

    private static async Task<EngineRig> RigAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        foreach ((string name, int period) in new[] { ("a", 100), ("b", 63), ("c", 41) })
        {
            short[] tone = [.. Enumerable.Range(0, 6000).Select(i => (short)(9000 * Math.Sin(2 * Math.PI * i / period)))];
            File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "samples", name + ".wav"), Wav.Encode(tone, 44100));
        }

        Write(rig, "k.sfz", "<control> note_offset=-2 octave_offset=1\n" + Regions(0));
        Write(rig, "k-moved.sfz", Regions(10));
        Write(rig, "k-written.sfz", Regions(0));
        Write(rig, "d.sfz", "<control> note_offset=2\n" + Drums(0));
        Write(rig, "d-moved.sfz", Drums(2));
        Write(rig, "d-written.sfz", Drums(0));
        // two <control>s: the offset holds over the second one in the reading of ample 4, and not in that of LinuxSampler
        Write(rig, "k-two.sfz", "<control> note_offset=-2 octave_offset=1\n<control> set_cc7=1\n" + Regions(0));
        Write(rig, "d-two.sfz", "<control> note_offset=2\n<control> set_cc7=1\n" + Drums(0));
        foreach (string file in new[] { "k", "k-moved", "k-written", "k-two" }) File.WriteAllText(Path.Combine(rig.ProjectRoot, file + ".ampleseq"), Sequence(file, string.Empty));
        return rig;
    }

    private static void Write(EngineRig rig, string name, string text) => File.WriteAllText(Path.Combine(rig.ProjectRoot, "samples", name), text);

    private static string Sequence(string file, string indent) => string.Concat(new[]
    {
        "sequencer 1", $"channel lead notes set=samples/{file}.sfz", "pattern a bars=1", "  lead 1:0:1:45:100 1:1:1:60:100 1:2:1:75:90", "playlist", "  clip a track=1 at=1 for=1",
    }.Select(line => indent + line + "\n"));

    // file: "" the one with the offset, "-moved" and "-written" the ones without a <control>
    private static string Song(string kind, int ample, string file = "", string line = "")
    {
        string notes = "  from tune.notes -> notes\n";
        string body = kind switch
        {
            "sampler" => $"sampler x at 1 for 1 {{\n{line}{notes}  sfz {{ file samples/k{file}.sfz }}\n}}\n",
            "bass" or "piano" or "guitar" => $"{kind} x at 1 for 1 {{\n  set samples/k{file}.sfz\n{line}{notes}}}\n",
            "drums" => $"drums x at 1 for 1 {{\n  kit samples/d{file}.sfz\n  pattern snare:X...o...X.......\n{line}}}\n",
            "drums-map" => $"drums x at 1 for 1 {{\n  kit samples/d-written.sfz\n  map snare:samples/d{file}.sfz/snare\n  pattern snare:X...o...X.......\n{line}}}\n",
            "drums-fallback" => $"drums x at 1 for 1 {{\n  kit samples/one.sfz\n  fallback samples/d{file}.sfz\n  pattern snare:X...o...X.......\n{line}}}\n",
            "drums-voice" => $"drums x at 1 for 1 {{\n  kit samples/d-written.sfz\n  pattern snare:X...o...X.......\n{line}  voice snare {{ source samples/d{file}.sfz.snare }}\n}}\n",
            "sequencer" => $"sequencer x at 1 for 1 {{\n{line}  sequence {{\n{Sequence("k" + file, "    ")}  }}\n}}\n",
            "sequence-file" => $"sequencer x at 1 for 1 {{\n  file k{file}.ampleseq\n{line}}}\n",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "unknown"),
        };
        return $"composition \"x\" {{ ample {ample}  takes 16  tempo 120  master-seed 7 }}\nmidi-clip tune at 1 for 1 {{\n  notes 1:0:1:45:100 1:1:1:60:100 1:2:1:75:90\n}}\n"
            + $"{body}master out {{\n  tail off\n  from x.audio -> audio\n}}\n";
    }

    private static async Task<(BuildReport Built, AmpleDocument Doc)> BuildAsync(EngineRig rig, string song)
    {
        if (!File.Exists(Path.Combine(rig.ProjectRoot, "samples", "one.sfz"))) Write(rig, "one.sfz", "<region> sample=a.wav key=36\n");
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        BuildReport built = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in built.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return (built, doc);
    }

    private static async Task<string> SoundOf(EngineRig rig, string song) => rig.MasterSha((await BuildAsync(rig, song)).Built);

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Ample_4_plays_the_moved_keys_and_an_old_song_the_written_ones(string kind)
    {
        using EngineRig rig = await RigAsync();
        string moved = await SoundOf(rig, Song(kind, 4, "-moved")), written = await SoundOf(rig, Song(kind, 4, "-written"));
        Assert.NotEqual(moved, written);
        Assert.Equal(moved, await SoundOf(rig, Song(kind, 4)));
        Assert.Equal(written, await SoundOf(rig, Song(kind, 4, line: Word)));
        Assert.Equal(written, await SoundOf(rig, Song(kind, 3)));
        Assert.Equal(moved, await SoundOf(rig, Song(kind, 3, line: "  sfz-keys control\n")));   // an old song may take it
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Only_the_word_changes_and_the_block_has_another_take_and_sound(string kind)
    {
        using EngineRig rig = await RigAsync();
        string moved = await SoundOf(rig, Song(kind, 4, "-moved")), written = await SoundOf(rig, Song(kind, 4, "-written"));
        Dictionary<string, (string Take, string Live)> made = [];
        // there and back in one project: nothing that is kept of one reading is given to the other
        foreach (string word in new[] { SfzKeys.Control, SfzKeys.LinuxSampler, SfzKeys.Legacy, SfzKeys.Control, SfzKeys.LinuxSampler })
        {
            (BuildReport built, AmpleDocument doc) = await BuildAsync(rig, Song(kind, 4, "-two", $"  sfz-keys {word}\n"));
            Assert.Equal(word == SfzKeys.Control ? moved : written, rig.MasterSha(built));
            string take = built.Blocks.Single(b => b.Block == "x").TakeId!;
            JsonObject settings = JsonNode.Parse(rig.Bank.GetPlan(rig.Bank.GetTake(take).PlanId).Plan.SettingsJson)!.AsObject();
            Assert.Equal(word == SfzKeys.Legacy ? null : word, (string?)settings[SfzKeys.Parameter]);
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["tune"] = P.NotesOf(rig, built, "tune") };
            Planner live = new(EngineRig.Spec, doc, notes, 1, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger())
            {
                ProjectRoot = rig.ProjectRoot,
            };
            (string Take, string Live) now = (take, kind == "guitar" ? word : live.SegKey("x", 0, P.Bar));   // live play keeps no segments of a guitar
            Assert.Equal(now, made.GetValueOrDefault(word, now));
            made[word] = now;
        }

        Assert.Equal(3, made.Values.Select(m => m.Take).Distinct().Count());
        Assert.Equal(3, made.Values.Select(m => m.Live).Distinct().Count());
        Assert.Equal(moved, await SoundOf(rig, Song(kind, 4, "-two")));
        Assert.Equal(written, await SoundOf(rig, Song(kind, 3, "-two")));
        Assert.Equal(written, await SoundOf(rig, Song(kind, 3, "-two", "  sfz-keys linuxsampler\n")));
    }

    [Fact]
    public void Another_word_is_refused_with_the_three_choices_and_reads_as_the_default()
    {
        AmpleDocument doc = EngineRig.Parse(Song("bass", 4, line: "  sfz-keys sfizz\n"));
        Diagnostic refused = Assert.Single(doc.Diagnostics, d => d.Severity == Severity.Error);
        foreach (string word in new[] { SfzKeys.Control, SfzKeys.LinuxSampler, SfzKeys.Legacy }) Assert.Contains(word, refused.Message, StringComparison.Ordinal);
        Assert.Equal(SfzKeyReading.Control, SfzKeys.ReadingOf(doc.Blocks.Single(b => b.Name == "x")));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task The_migration_reports_and_keeps_the_sound_of_a_block_whose_file_moves_its_keys(string kind)
    {
        using EngineRig rig = await RigAsync();
        string song = Song(kind, 3), heard = await SoundOf(rig, song), migrated = Migrated(rig, song);
        Assert.Contains(Word, migrated, StringComparison.Ordinal);
        Assert.Equal(heard, await SoundOf(rig, migrated));
        SoundChangeHit row = Assert.Single(Rows(rig, song));
        Assert.True(row.Certain);
        Assert.Equal("x", row.Block);
        string taken = AmpleMigration.Plan(song, EngineRig.Spec, newSound: _ => true, sfzOffsets: SfzOffsets.Resolver(rig.ProjectRoot)).Text;
        Assert.DoesNotContain("sfz-keys", taken, StringComparison.Ordinal);
        Assert.NotEqual(heard, await SoundOf(rig, taken));

        // a file without an offset: nothing to write and nothing to tell
        foreach (string file in new[] { "-moved", "-written" })
        {
            Assert.DoesNotContain("sfz-keys", Migrated(rig, Song(kind, 3, file)), StringComparison.Ordinal);
            Assert.Empty(Rows(rig, Song(kind, 3, file)));
        }

        // and a host that reads no files keeps the old sound
        Assert.Contains(Word, AmpleMigration.Plan(song, EngineRig.Spec).Text, StringComparison.Ordinal);
    }

    private static string Migrated(EngineRig rig, string song) =>
        AmpleMigration.Plan(song, EngineRig.Spec, setShift: SetShifts.Resolver(rig.ProjectRoot), sequenceBends: SequencerBends.Resolver(rig.ProjectRoot),
            sfzOffsets: SfzOffsets.Resolver(rig.ProjectRoot)).Text;

    private static SoundChangeHit[] Rows(EngineRig rig, string song) =>
        [.. SoundChanges.Rows(EngineRig.Parse(song), 4, null, SfzOffsets.Resolver(rig.ProjectRoot)).Where(r => r.Change.Key == "SfzKeys.ControlFrom").Select(r => r.Hit)];

    [Theory]
    [InlineData("<control> note_offset=0 octave_offset=0 <region> sample=a.wav key=60", false)]
    [InlineData("<control> note_offset=12 octave_offset=-1 <region> sample=a.wav key=60", false)]
    [InlineData("<control> note_offset=x <region> sample=a.wav key=60", false)]
    [InlineData("<region> sample=a.wav key=60 note_offset=12", false)]
    [InlineData("// note_offset=12\n<region> sample=a.wav key=60", false)]
    [InlineData("<control> note_offset=12 <control> <region> sample=a.wav key=60", true)]
    [InlineData("<control> note_offset=12 <control> octave_offset=-1 <region> sample=a.wav key=60", true)]   // it is 0 for ample 4 and -12 for linuxsampler
    [InlineData("<control> note_offset=12 <control> note_offset=0 <region> sample=a.wav key=60", false)]
    [InlineData("<region> sample=a.wav key=60 <control> note_offset=12 <region> sample=a.wav key=62", true)]
    [InlineData("#define $UP 12\n<control> note_offset=$UP <region> sample=a.wav key=60", true)]
    [InlineData("#include \"part.sfz\"\n<region> sample=a.wav key=60", true)]
    [InlineData("#include \"gone.sfz\"\n<region> sample=a.wav key=60", null)]
    [InlineData("#include \"../../part.sfz\"\n<region> sample=a.wav key=60", null)]
    [InlineData("<control note_offset=12", null)]
    [InlineData(null, null)]
    public async Task The_migration_asks_the_file_itself_and_keeps_the_old_sound_when_it_cannot(string? sfz, bool? moves)
    {
        using EngineRig rig = await RigAsync();
        Write(rig, "part.sfz", "<control> octave_offset=-1\n");
        if (sfz is null) File.Delete(Path.Combine(rig.ProjectRoot, "samples", "k.sfz"));
        else Write(rig, "k.sfz", sfz);
        foreach (string kind in new[] { "sampler", "bass", "sequencer", "sequence-file" })
        {
            string song = Song(kind, 3);
            Assert.Equal(moves, SfzOffsets.Resolver(rig.ProjectRoot)(EngineRig.Parse(song).Blocks.Single(b => b.Name == "x")));
            Assert.Equal(moves != false, Migrated(rig, song).Contains(Word, StringComparison.Ordinal));
            SoundChangeHit[] rows = Rows(rig, song);
            Assert.Equal(moves != false ? 1 : 0, rows.Length);
            Assert.All(rows, r => Assert.Equal(moves == true, r.Certain));
        }
    }

    [Fact]
    public void The_files_a_block_names()
    {
        static IReadOnlyList<string> Of(string block) => SfzKeys.Files(EngineRig.Parse($"composition \"x\" {{ ample 4 }}\n{block}\n").Blocks.Single());
        Assert.Equal(["samples/My Kit.SFZ"], Of("bass x {\n  set \"samples/My Kit.SFZ\"   # the low one\n}"));
        Assert.Equal(
            ["a/k.sfz", "a/m.sfz", "pack:free/n.sfz", "a/f.sfz", "a/v.sfz"],
            Of("drums x {\n  kit a/k.sfz\n  map kick:a/m.sfz/kick;snare:pack:free/n.sfz/clap;hat:a/plain/hat\n  fallback a/f.sfz\n  voice open { source a/v.sfz.hat }\n}"));
        Assert.Equal(["a/s.sfz"], Of("sampler x {\n  zone { file a/z.wav }\n  sfz { file \"a/s.sfz\" }\n}"));
        Assert.Empty(Of("bass x {\n  set samples/low\n}"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task The_key_of_a_take_names_the_new_reading_only(string kind)
    {
        using EngineRig rig = await RigAsync();
        foreach ((int ample, string line, bool named) in new[] { (4, string.Empty, true), (4, Word, false), (3, string.Empty, false) })
        {
            (BuildReport built, _) = await BuildAsync(rig, Song(kind, ample, line: line));
            PlanRecord plan = rig.Bank.GetPlan(rig.Bank.GetTake(built.Blocks.Single(b => b.Block == "x").TakeId!).PlanId).Plan;
            Assert.Equal(named, JsonNode.Parse(plan.SettingsJson)!.AsObject().ContainsKey(SfzKeys.Parameter));
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Exact_live_play_is_the_build_in_every_reading(string kind)
    {
        using EngineRig rig = await RigAsync();
        string two = "  sfz-keys linuxsampler\n";
        foreach (string song in new[] { Song(kind, 4), Song(kind, 4, line: Word), Song(kind, 3), Song(kind, 4, "-two"), Song(kind, 4, "-two", two) })
        {
            (BuildReport built, AmpleDocument doc) = await BuildAsync(rig, song);
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["tune"] = P.NotesOf(rig, built, "tune") };
            short[][] want = P.Take(rig, built, "x");
            Planner live = new(EngineRig.Spec, doc, notes, 1, P.FromStart) { ProjectRoot = rig.ProjectRoot };
            Assert.Equal(0, P.Differ(live.Range("x", 0, P.Bar), want, 0, P.Bar));
        }
    }
}
