using System.Text.Json;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The other side of <see cref="GapNotesTests"/>: a clip or another block that gives the notes has the gap. From ample 4 on it gives none there, so whatever reads it, through whatever
/// blocks, begins no note; a song of ample 1 to 3 and a block with the word give them as before.
/// </summary>
[Trait("Category", "Engine")]
public sealed class GapSourceTests
{
    private const string Gap = "at 1 for 1, 3 for 2", Whole = "at 1 for 4", Word = "gap-notes ample-legacy-v0.3.2", Keep = "  " + Word + "\n";
    private const string Each = "1:0:1:60:100 2:0:1:62:100 3:0:1:64:100 4:0:1:65:100";

    private static string Head(int ample) => $"composition \"x\" {{ ample {ample}  takes 16  tempo 120  master-seed 7 }}\n";

    private static string Clip(string name, string places, string lines = "", string notes = Each) => $"midi-clip {name} {places} {{\n  notes {notes}\n{lines}}}\n";

    private static string Lead(string places, string from, string name = "lead", string type = "synth", string lines = "") => $"{type} {name} {places} {{\n{lines}  from {from}.notes -> notes\n}}\n";

    private static string Master(string from = "lead") => $"master out {{\n  tail off\n  from {from}.audio -> audio\n}}\n";

    private sealed record Built(Dictionary<string, byte[]> Notes, Dictionary<string, short[][]> Sound, Dictionary<string, string> Takes)
    {
        /// <summary>The bars a block gives notes in.</summary>
        public string Bars(string block) => string.Join(' ', Pitches(block).Select(n => n.Bar).Distinct().Order());

        public (int Bar, int Pitch)[] Pitches(string block)
        {
            using JsonDocument read = JsonDocument.Parse(Notes[block]);
            return [.. read.RootElement.GetProperty("notes").EnumerateArray().Select(n => (n.GetProperty("bar").GetInt32(), n.GetProperty("pitch").GetInt32()))];
        }

        /// <summary>The bars of a take that sound in their first quarter.</summary>
        public string Heard(string block)
        {
            short[][] take = Sound[block];
            int part = P.Bar / 4;
            bool Sounds(int bar) => take.Any(c => c.AsSpan((bar * P.Bar) + (part / 4), part / 2).ToArray().Max(v => Math.Abs((int)v)) > 300);
            return string.Join(' ', Enumerable.Range(0, take[0].Length / P.Bar).Where(Sounds).Select(b => b + 1));
        }
    }

    // module: the text of modules/part.module, which the song uses
    private static async Task<Built> BuildAsync(string song, string? module = null, Action<string>? files = null)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        files?.Invoke(rig.ProjectRoot);
        AmpleDocument doc;
        if (module is null) doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        else
        {
            Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "modules"));
            await File.WriteAllTextAsync(Path.Combine(rig.ProjectRoot, "modules", "part.module"), module);
            using ModuleService service = new(rig.ProjectRoot, (Ample.Storage.Library.Library?)null);
            doc = service.ParseExpanded(song, EngineRig.Spec);
        }

        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        Dictionary<string, byte[]> notes = [];
        Dictionary<string, short[][]> sound = [];
        foreach (BlockNode block in doc.Blocks)
        {
            string take = report.Blocks.Single(b => b.Block == block.Name).TakeId!;
            if (GapNotes.Gives(block) || block.Type == "midi")
            {
                await using Stream data = rig.Bank.OpenData(rig.Bank.GetTake(take).Data.Single(d => d.Role == "notes").DataId);
                using MemoryStream all = new();
                await data.CopyToAsync(all);
                notes[block.Name] = all.ToArray();
            }
            else
            {
                sound[block.Name] = P.Take(rig, report, block.Name);
            }
        }

        return new Built(notes, sound, report.Blocks.ToDictionary(b => b.Block, b => b.TakeId!));
    }

    // the song in ample 4 and 3, and the one of ample 3 after its migration, which sounds as before and says the word in these blocks
    private static async Task CheckAsync(Func<int, string> song, string block, string now, string old, params string[] words)
    {
        Built made = await BuildAsync(song(4)), before = await BuildAsync(song(3));
        Assert.Equal(now, made.Heard(block));
        Assert.Equal(old, before.Heard(block));
        string migrated = AmpleMigration.Plan(song(3), EngineRig.Spec).Text;
        AmpleDocument read = Parser.Parse(migrated, EngineRig.Spec);
        Assert.Equal(words.Order(), read.Blocks.Where(b => b.Parameters.Any(p => p.Name == GapNotes.Parameter)).Select(b => b.Name).Order());
        Assert.Equal(before.Sound[block], (await BuildAsync(migrated)).Sound[block]);
    }

    [Fact]
    public Task A_gap_of_the_clip_is_silent_in_the_instrument_that_reads_it() =>
        CheckAsync(v => Head(v) + Clip("riff", Gap) + Lead(Whole, "riff") + Master(), "lead", "1 3 4", "1 2 3 4", "riff");

    [Fact]
    public Task Through_a_transpose() => CheckAsync(
        v => Head(v) + Clip("riff", Gap) + Lead(Whole, "riff", "up", "transpose", "  semitones 5\n") + Lead(Whole, "up") + Master(), "lead", "1 3 4", "1 2 3 4", "riff");

    [Fact]
    public Task A_gap_of_the_transpose_itself() => CheckAsync(
        v => Head(v) + Clip("riff", Whole) + Lead(Gap, "riff", "up", "transpose", "  semitones 5\n") + Lead(Whole, "up") + Master(), "lead", "1 3 4", "1 2 3 4", "up");

    // the clip is silent in bar 2, the instrument in bar 3
    [Fact]
    public Task Gaps_in_different_bars_add_up() => CheckAsync(
        v => Head(v) + Clip("riff", Gap) + Lead("at 1 for 2, 4 for 1", "riff") + Master(), "lead", "1 4", "1 2 3 4", "riff", "lead");

    // notes count from the first clip of the block that plays them: bar 2 of riff is bar 6 of the song for lead, whatever stands in the song at bar 2
    [Fact]
    public Task An_instrument_that_begins_later_than_its_clip() => CheckAsync(
        v => Head(v) + Clip("riff", Gap) + Lead("at 5 for 4", "riff") + Master(), "lead", "1 3 4", "1 2 3 4", "riff");

    [Fact]
    public Task A_drum_voice_that_is_struck_by_notes() => CheckAsync(
        v => Head(v) + Clip("hits", Gap, notes: "1:0:1:36:120 2:0:1:36:120 3:0:1:36:120 4:0:1:36:120")
            + Lead(Whole, "hits", "lead", "drum-voice", "  voice kick { preset 808-kick }\n  pattern kick:................\n") + Master(),
        "lead", "1 3 4", "1 2 3 4", "hits");

    // no note lies in the gap, but the first one behind it reaches back: a glide holds the voice of bar 1 through bar 2, and from ample 4 on it is struck
    [Theory]
    [InlineData(Gap, Whole, "riff")]
    [InlineData(Whole, Gap, "lead")]
    public Task A_glide_behind_a_gap_in_which_no_note_lies(string riff, string lead, string word) => CheckAsync(
        v => Head(v) + Clip("riff", riff, notes: "1:0:1:60:100 3:0:1:64:100;port=200 4:0:1:65:100") + Lead(lead, "riff") + Master(), "lead", "1 3 4", "1 2 3 4", word);

    // the same for a tie to a piece before the gap: whatever the renderer makes of it, the migrated song sounds as before
    [Theory]
    [InlineData("synth", Gap, Whole)]
    [InlineData("synth", Whole, Gap)]
    [InlineData("mda-epiano", Gap, Whole)]
    [InlineData("mda-epiano", Whole, Gap)]
    [InlineData("modal", Gap, Whole)]
    [InlineData("modal", Whole, Gap)]
    [InlineData("physical", Whole, Gap)]
    [InlineData("macro", Whole, Gap)]
    [InlineData("mda-dx10", Whole, Gap)]
    [InlineData("mda-piano", Whole, Gap)]
    [InlineData("delay-llama", Whole, Gap)]
    public async Task A_tie_behind_a_gap_in_which_no_note_lies(string type, string riff, string lead)
    {
        string song = Head(3) + Clip("riff", riff, notes: "1:0:4:60:100;tie=5 3:0:4:60:100;tie=5 4:0:1:65:100") + Lead(lead, "riff", type: type) + Master();
        string migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
        Assert.DoesNotContain(GapNotes.Parameter, migrated, StringComparison.Ordinal);
        Assert.Equal((await BuildAsync(song)).Sound["lead"], (await BuildAsync(migrated)).Sound["lead"]);
    }

    // a block of a module file reads as the version of that file: the clip of an ample 3 module gives the notes of its gap in an ample 4 song, to an instrument and to a formula
    [Theory]
    [InlineData(3, 4, "1 2 3 4")]
    [InlineData(4, 4, "1 3 4")]
    [InlineData(4, 3, "1 3 4")]
    public async Task A_clip_of_a_module_follows_the_version_of_its_file(int file, int song, string bars)
    {
        string module = $"module part version 1.0\nample {file}\noutput audio lead.audio\n\n" + Clip("riff", Gap) + Lead(Whole, "riff");
        Built made = await BuildAsync(Head(song) + "use part@1.0 as m {\n}\n" + Master("m"), module);
        Assert.Equal((bars, bars), (made.Bars("m/riff"), made.Heard("m/lead")));

        // no formula can name a clip of a module yet (AMP2028), so the reading of a formula is asked with the version on the block, as the expansion writes it there
        AmpleDocument doc = Parser.Parse(Head(song) + Clip("riff", Gap) + Clip("copy", Whole, notes: "riff.notes |> transpose(+0)"), EngineRig.Spec);
        doc.Blocks.Single(b => b.Name == "riff").AmpleVersion = file;
        IReadOnlyList<PipeNote> read = NoteFlow.Analyze(doc.Blocks, "120", 10_000, null, version: song)["copy"].Result.Value!.Events;
        Assert.Equal(bars, string.Join(' ', read.Select(n => (n.At / NotePipeline.Bar) + 1)));
    }

    // a guitar of an ample 3 module reads as its file, whatever the version of the song whose clip gives its chords: its last strum rings through the gap of that clip
    [Theory]
    [InlineData(3, true)]
    [InlineData(4, false)]
    public async Task A_guitar_of_a_module_rings_over_a_gap_of_the_song_as_its_file_says(int file, bool rings)
    {
        string module = $"module part version 1.0\nample {file}\ninput chords\noutput audio lead.audio\n\n"
            + Lead("at 1 for 3", "chords", type: "guitar", lines: "  set samples/own\n  strum D...............\n  humanize 0\n").Replace("chords.notes", "in.chords", StringComparison.Ordinal);
        string song = Head(4) + Clip("riff", "at 1 for 1, 3 for 1") + "use part@1.0 as m {\n  from riff.notes -> chords\n}\n" + Master("m");
        short[] made = (await BuildAsync(song, module, GapNotesTests.Recordings)).Sound["m/lead"][0];
        Assert.Equal(rings, made[(P.Bar + (44100 / 8))..(2 * P.Bar)].Max(v => Math.Abs((int)v)) > 1000);
        Assert.True(made[(2 * P.Bar)..(3 * P.Bar)].Max(v => Math.Abs((int)v)) > 1000);
    }

    // two clips for one instrument go through a formula: only the one with the gap falls silent, the other plays on
    [Theory]
    [InlineData("a.notes |> merge(b.notes)")]
    [InlineData("b.notes |> merge(a.notes)")]
    public async Task Of_two_clips_in_one_instrument_the_other_plays_on(string formula)
    {
        string Made(int ample) => Head(ample) + Clip("a", Gap) + Clip("b", Whole, notes: "1:2:1:72:100 2:2:1:74:100 3:2:1:76:100 4:2:1:77:100") + Clip("both", Whole, notes: formula)
            + Lead(Whole, "both") + Master();
        Assert.Equal([60, 72, 74, 64, 76, 65, 77], (await BuildAsync(Made(4))).Pitches("both").OrderBy(n => n.Bar).ThenBy(n => n.Pitch).Select(n => n.Pitch));
        Built old = await BuildAsync(Made(3));
        Assert.Contains((2, 62), old.Pitches("both"));
        string migrated = AmpleMigration.Plan(Made(3), EngineRig.Spec).Text;
        Assert.Contains(Word, migrated, StringComparison.Ordinal);
        Assert.Equal(old.Sound["lead"], (await BuildAsync(migrated)).Sound["lead"]);
    }

    // a note that is held over the gap: it stops at the bar line and begins again, in the clip and in a formula that reads it
    [Theory]
    [InlineData("1:0:4:60:100;tie=5 2:0:4:60:100;tie=5 3:0:4:60:100;tie=5 4:0:4:60:100;tie=5")]
    [InlineData("1:0:4:60:100:0:0:0:5 2:0:4:60:100:0:0:0:5 3:0:4:60:100:0:0:0:5 4:0:4:60:100:0:0:0:5")]
    public async Task A_held_note_is_cut_the_same_in_a_clip_and_in_a_formula(string text)
    {
        Built made = await BuildAsync(Head(4) + Clip("riff", Gap, notes: text) + Clip("copy", Whole, notes: "riff.notes |> transpose(+0)") + Lead(Whole, "copy") + Master());
        Assert.Equal("1 3 4", made.Bars("riff"));
        Assert.Equal("1 3 4", made.Bars("copy"));
        foreach (string clip in new[] { "riff", "copy" })
        {
            using JsonDocument read = JsonDocument.Parse(made.Notes[clip]);
            Assert.Equal([1, 3], read.RootElement.GetProperty("notes").EnumerateArray().Where(n => !n.TryGetProperty("tie", out _)).Select(n => n.GetProperty("bar").GetInt32()));
        }
    }

    [Fact]
    public async Task Everything_that_reads_the_clip_is_silent_there()
    {
        string song = Head(4) + Clip("riff", Gap) + Lead(Whole, "riff", "one")
            + Lead("at 1 for 2", "riff", "two", "sampler", "  file missing.wav\n").Replace("sampler two", "synth two", StringComparison.Ordinal)
            .Replace("  file missing.wav\n", string.Empty, StringComparison.Ordinal) + "mixer mix {\n  from one.audio -> audio1\n  from two.audio -> audio2\n}\n" + Master("mix");
        Built made = await BuildAsync(song);
        Assert.Equal("1 3 4", made.Heard("one"));
        Assert.Equal("1", made.Heard("two"));
    }

    [Theory]
    [InlineData("chord")]
    [InlineData("strum")]
    [InlineData("quantize")]
    [InlineData("midi-humanize")]
    [InlineData("arpeggiator")]
    [InlineData("marbles")]
    [InlineData("transpose")]
    public async Task Every_note_block_gives_nothing_in_its_gap(string type)
    {
        string Made(int ample, string lines = "") => Head(ample) + Clip("riff", Whole, notes: "1:0:4:60:100 2:0:4:62:100 3:0:4:64:100 4:0:4:65:100") + Lead(Gap, "riff", "step", type, lines)
            + Lead(Whole, "step") + Master();
        Built now = await BuildAsync(Made(4)), old = await BuildAsync(Made(3)), kept = await BuildAsync(Made(4, Keep));
        Assert.DoesNotContain(now.Pitches("step"), n => n.Bar == 2);
        Assert.Contains(now.Pitches("step"), n => n.Bar == 3);
        Assert.Contains(old.Pitches("step"), n => n.Bar == 2);
        Assert.Contains(kept.Pitches("step"), n => n.Bar == 2);
        Assert.Contains(Word, AmpleMigration.Plan(Made(3), EngineRig.Spec).Text, StringComparison.Ordinal);
    }

    // where nothing lies in the gap no word is written, and the sound is the same in both versions
    [Theory]
    [InlineData("  placements restart\n", "1:0:1:60:100")]
    [InlineData("", "1:0:1:60:100 3:0:1:64:100")]
    public async Task A_gap_without_notes_needs_no_word(string lines, string notes)
    {
        string Made(int ample) => Head(ample) + Clip("riff", Gap, lines, notes) + Lead(Whole, "riff") + Master();
        Assert.DoesNotContain(GapNotes.Parameter, AmpleMigration.Plan(Made(3), EngineRig.Spec).Text, StringComparison.Ordinal);
        Built now = await BuildAsync(Made(4)), old = await BuildAsync(Made(3));
        Assert.Equal("1 3", now.Heard("lead"));
        Assert.Equal(old.Sound["lead"], now.Sound["lead"]);
    }

    // chords stand in the bars of their clip only, in every version, and a melody note of ample 3 stops at its bar line; a melody note that begins in the gap was heard
    [Theory]
    [InlineData("chords C F G Am", false)]
    [InlineData("melody \"c4:1 r:7 c4:1\"", false)]
    [InlineData("melody \"c4:8\"", false)]
    [InlineData("melody \"c4:1 r:3 c4:1\"", true)]
    public async Task A_clip_with_chords_or_a_melody(string line, bool word)
    {
        string old = Head(3) + $"midi-clip riff {Gap} {{\n  {line}\n}}\n" + Lead(Whole, "riff") + Master(), migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Equal(word, migrated.Contains(Word, StringComparison.Ordinal));
        Assert.Equal((await BuildAsync(old)).Sound["lead"], (await BuildAsync(migrated)).Sound["lead"]);
    }

    // the build reads an older song through the steps: every gap has the word there, so no take is named after a reading its song does not have
    [Fact]
    public void A_build_says_the_word_for_every_gap_of_an_older_song()
    {
        string song = Head(3) + Clip("riff", Gap, notes: "1:0:1:60:100") + Lead(Gap, "riff", "lead", "piano") + Master();
        foreach (BlockNode block in AmpleVersions.ForBuild(Parser.Parse(song, EngineRig.Spec)).Blocks.Where(b => b.Name is "riff" or "lead"))
        {
            Assert.True(GapNotes.Word.IsLegacy(block), block.Name);
            Assert.DoesNotContain(SoundWords.InTake(block), w => w.Parameter == GapNotes.Parameter);
        }
    }
}
