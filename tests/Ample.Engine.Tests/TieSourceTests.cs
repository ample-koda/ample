using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A tie made by another source than a written clip (external review of #2031): a note of a MIDI file and a note through a MIDI effect that cross a bar line off the
/// frame grid reach the synth as tied pieces. The whole build is run: an ample 1 song strikes the piece again as 0.1.32, its migration (which writes the legacy word)
/// plays the same, and an ample 2 song holds the note.
/// </summary>
public sealed class TieSourceTests
{
    // 480 ticks a quarter: C3 from one tick after beat 3 of bar 1 to beat 2 of bar 2 (one tick is 45.94 frames at 120 bpm, so the first piece ends a frame early)
    private static byte[] TuneMid()
    {
        const int start = 961, end = 1920 + 480;
        byte[] Delta(int ticks) => ticks < 128 ? [(byte)ticks] : [(byte)(0x80 | (ticks >> 7)), (byte)(ticks & 0x7F)];
        byte[] track = [.. Delta(start), 0x90, 48, 100, .. Delta(end - start), 0x80, 48, 0, 0x00, 0xFF, 0x2F, 0x00];
        return [.. "MThd"u8.ToArray(), 0, 0, 0, 6, 0, 0, 0, 1, 0x01, 0xE0, .. "MTrk"u8.ToArray(), 0, 0, 0, (byte)track.Length, .. track];
    }

    private static string Head(int version) => $"composition \"t\" {{ ample {version}  tempo 120  master-seed 1 }}\n\n";

    private static async Task<string> LeadAudio(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        rig.UseMiniGmPack();
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "tune.mid"), TuneMid());
        File.Copy(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "old-songs", "files", "hits.wav"), Path.Combine(rig.ProjectRoot, "hits.wav"));
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true, NoteLimit = NotePipeline.DefaultBuildLimit });
        Assert.True(doc.Diagnostics.All(d => d.Severity != Severity.Error), string.Join("; ", doc.Diagnostics.Select(d => d.Code + " " + d.Message)));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult lead = report.Blocks.Single(b => b.Block == "lead");
        Assert.True(lead.TakeId is not null, string.Join("; ", report.Blocks.Select(b => b.Block + ":" + b.Status + " " + b.Message)));
        return rig.Bank.GetTake(lead.TakeId!).Data.Single(d => d.Role == "audio").DataId;
    }

    // the notes the block `ch` gives in a whole build, as (bar, beat, pitch, tied) per note
    private static async Task<List<(int Bar, decimal Beat, int Pitch, bool Tied)>> NotesOfCh(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true, NoteLimit = NotePipeline.DefaultBuildLimit });
        Assert.True(doc.Diagnostics.All(d => d.Severity != Severity.Error), string.Join("; ", doc.Diagnostics.Select(d => d.Code + " " + d.Message)));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult ch = report.Blocks.Single(b => b.Block == "ch");
        Assert.True(ch.TakeId is not null, string.Join("; ", report.Blocks.Select(b => b.Block + ":" + b.Status + " " + b.Message)));
        using Stream stream = rig.Bank.OpenData(rig.Bank.GetTake(ch.TakeId!).Data.Single(d => d.Role == "notes").DataId);
        System.Text.Json.Nodes.JsonArray notes = (System.Text.Json.Nodes.JsonArray)System.Text.Json.Nodes.JsonNode.Parse(stream)!["notes"]!;
        return [.. notes.Select(n => ((int)n!["bar"]!, (decimal)n["beat"]!, (int)n["pitch"]!, n["tie"] is not null && (bool)n["tie"]!))];
    }

    // a C major chord from beat 3 of bar 1, tied into bar 2 for two beats: an arpeggio of eighths over its whole length (owner, 2026-12-07)
    private static string ArpSong(int version, string ties = "") =>
        Head(version) + "midi-clip c at 1 for 3 {\n  notes \"1:2:2:60:100;tie=1 1:2:2:64:100;tie=2 1:2:2:67:100;tie=3 2:0:2:60:100;tie=1 2:0:2:64:100;tie=2 "
        + "2:0:2:67:100;tie=3\"\n}\n\narpeggiator ch {\n  rate 1/8\n" + ties + "  from c.notes -> notes\n}\n\nsynth lead {\n  wave saw\n  from ch.notes -> notes\n}\n";

    [Fact]
    public async Task An_arpeggio_of_a_tied_chord_goes_on_over_the_bar_line_in_ample_2_and_ties_join_or_ample_1_keeps_0_1_32()
    {
        // ample 2: one held chord, the run goes on over the bar line (no new start at the lowest note) and every step is struck
        List<(int Bar, decimal Beat, int Pitch, bool Tied)> run = await NotesOfCh(ArpSong(2));
        Assert.Equal(
            [(1, 2m, 60, false), (1, 2.5m, 64, false), (1, 3m, 67, false), (1, 3.5m, 60, false), (2, 0m, 64, false), (2, 0.5m, 67, false), (2, 1m, 60, false), (2, 1.5m, 64, false)],
            run);
        // ties join (and an ample 1 arpeggiator without a word, as 0.1.32): each piece is arpeggiated on its own and the steps of the tied piece carry the tie
        List<(int Bar, decimal Beat, int Pitch, bool Tied)> old =
            [(1, 2m, 60, false), (1, 2.5m, 64, false), (1, 3m, 67, false), (1, 3.5m, 60, false), (2, 0m, 60, true), (2, 0.5m, 64, true), (2, 1m, 67, true), (2, 1.5m, 60, true)];
        Assert.Equal(old, await NotesOfCh(ArpSong(2, "  ties join\n")));
        Assert.Equal(old, await NotesOfCh(ArpSong(1)));
        string migrated = AmpleMigration.Plan(ArpSong(1), EngineRig.Spec).Text;
        Assert.Contains("arpeggiator ch {\n  ties join\n", migrated, StringComparison.Ordinal);
        Assert.Equal(old, await NotesOfCh(migrated));
        Assert.Equal(await LeadAudio(ArpSong(1)), await LeadAudio(migrated));
    }

    // the block `ch` (a strum or a humanize) on a C major chord (or one C) from beat 3 of bar 1, tied into bar 2 for two beats, into a synth
    private static string EffectSong(int version, string effect, bool chord) =>
        Head(version) + "midi-clip c at 1 for 3 {\n  notes \"1:2:2:60:100;tie=1 2:0:2:60:100;tie=1"
        + (chord ? " 1:2:2:64:100;tie=2 2:0:2:64:100;tie=2 1:2:2:67:100;tie=3 2:0:2:67:100;tie=3" : string.Empty)
        + "\"\n}\n\n" + effect + "\nsynth lead {\n  wave saw\n  from ch.notes -> notes\n}\n";

    // the notes the block `ch` gives in a whole build, as (bar, beat, beats, pitch, tied), in order of bar, beat and pitch
    private static async Task<List<(int Bar, decimal Beat, decimal Beats, int Pitch, bool Tied)>> RowsOfCh(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        File.Copy(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "old-songs", "files", "hits.wav"), Path.Combine(rig.ProjectRoot, "hits.wav"));
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true, NoteLimit = NotePipeline.DefaultBuildLimit });
        Assert.True(doc.Diagnostics.All(d => d.Severity != Severity.Error), string.Join("; ", doc.Diagnostics.Select(d => d.Code + " " + d.Message)));
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult ch = report.Blocks.Single(b => b.Block == "ch");
        Assert.True(ch.TakeId is not null, string.Join("; ", report.Blocks.Select(b => b.Block + ":" + b.Status + " " + b.Message)));
        using Stream stream = rig.Bank.OpenData(rig.Bank.GetTake(ch.TakeId!).Data.Single(d => d.Role == "notes").DataId);
        System.Text.Json.Nodes.JsonArray notes = (System.Text.Json.Nodes.JsonArray)System.Text.Json.Nodes.JsonNode.Parse(stream)!["notes"]!;
        return [.. notes.Select(n => ((int)n!["bar"]!, (decimal)n["beat"]!, (decimal)n["beats"]!, (int)n["pitch"]!, n["tie"] is not null && (bool)n["tie"]!))
            .OrderBy(n => n.Item1).ThenBy(n => n.Item2).ThenBy(n => n.Item4)];
    }

    // ample 2 (and ties join): every piece after the bar line stays on beat 1 of bar 2 and every note before it ends on the bar line, so each note is held;
    // ample 1 (and ties restrike, the word the migration writes) moves the pieces as 0.1.32 did, and the migrated song sounds the same
    private static async Task AssertHeldThroughEffect(string type, string effect, bool chord)
    {
        foreach (string song in new[] { EffectSong(2, effect, chord), EffectSong(1, effect.Replace("{\n", "{\n  ties join\n", StringComparison.Ordinal), chord) })
        {
            List<(int Bar, decimal Beat, decimal Beats, int Pitch, bool Tied)> rows = await RowsOfCh(song);
            Assert.All(rows.Where(n => n.Bar == 2), n => Assert.Equal((0m, true), (n.Beat, n.Tied)));
            Assert.All(rows.Where(n => n.Bar == 1), n => Assert.Equal(4m, n.Beat + n.Beats));
        }

        List<(int Bar, decimal Beat, decimal Beats, int Pitch, bool Tied)> old = await RowsOfCh(EffectSong(1, effect, chord));
        Assert.NotEqual(await RowsOfCh(EffectSong(2, effect, chord)), old);
        string migrated = AmpleMigration.Plan(EffectSong(1, effect, chord), EngineRig.Spec).Text;
        Assert.Contains(type + " ch {\n  ties restrike\n", migrated, StringComparison.Ordinal);
        Assert.Equal(old, await RowsOfCh(migrated));
        Assert.Equal(await LeadAudio(EffectSong(1, effect, chord)), await LeadAudio(migrated));
        Assert.NotEqual(await LeadAudio(EffectSong(1, effect, chord)), await LeadAudio(EffectSong(2, effect, chord)));
    }

    [Fact]
    public Task A_strum_leaves_the_pieces_of_a_tied_chord_with_their_notes_in_ample_2_and_ample_1_keeps_0_1_32() =>
        AssertHeldThroughEffect("strum", "strum ch {\n  spread 120\n  from c.notes -> notes\n}\n", chord: true);

    [Fact]
    public Task A_humanize_leaves_the_piece_of_a_tied_note_with_its_note_in_ample_2_and_ample_1_keeps_0_1_32() =>
        AssertHeldThroughEffect("midi-humanize", "midi-humanize ch {\n  timing 150\n  from c.notes -> notes\n}\n", chord: true);

    // the clip `ch` runs a note pipeline step (strum or humanize) on the tied C major chord of `c`
    private static string StepSong(int version, string step) =>
        Head(version) + "midi-clip c at 1 for 3 {\n  notes \"1:2:2:60:100;tie=1 2:0:2:60:100;tie=1 1:2:2:64:100;tie=2 2:0:2:64:100;tie=2"
        + " 1:2:2:67:100;tie=3 2:0:2:67:100;tie=3\"\n}\n\nmidi-clip ch {\n  bars 3\n  notes c.notes |> " + step
        + "\n}\n\nsynth lead {\n  wave saw\n  from ch.notes -> notes\n}\n";

    // ample 2 (and ties=join): the pieces after the bar line stay on beat 1 of bar 2; ample 1 (and ties=restrike, which the migration writes) moves them as before
    [Theory]
    [InlineData("strum(0.5beat)")]
    [InlineData("humanize(timing=200ms, velocity=10, seed=3)")]
    public async Task A_pipeline_step_leaves_the_piece_of_a_tied_note_with_its_note_in_ample_2_and_ample_1_keeps_its_sound(string step)
    {
        string joined = step.Insert(step.Length - 1, ", ties=join");
        foreach (string song in new[] { StepSong(2, step), StepSong(1, joined) })
        {
            List<(int Bar, decimal Beat, decimal Beats, int Pitch, bool Tied)> rows = await RowsOfCh(song);
            Assert.Equal(3, rows.Count(n => n.Bar == 2));
            Assert.All(rows.Where(n => n.Bar == 2), n => Assert.Equal(0m, n.Beat));
        }

        List<(int Bar, decimal Beat, decimal Beats, int Pitch, bool Tied)> old = await RowsOfCh(StepSong(1, step));
        Assert.NotEqual(await RowsOfCh(StepSong(2, step)), old);
        string migrated = AmpleMigration.Plan(StepSong(1, step), EngineRig.Spec).Text;
        Assert.Contains("|> " + step.Insert(step.Length - 1, ", ties=restrike"), migrated, StringComparison.Ordinal);
        // the notes stay where they were; a mark on a piece that meets no other one is not heard, and from ample 4 on it is gone (TiedNotes)
        Assert.Equal(old.Select(n => (n.Bar, n.Beat, n.Beats, n.Pitch)), (await RowsOfCh(migrated)).Select(n => (n.Bar, n.Beat, n.Beats, n.Pitch)));
        Assert.Equal(await LeadAudio(StepSong(1, step)), await LeadAudio(migrated));
        Assert.NotEqual(await LeadAudio(StepSong(1, step)), await LeadAudio(StepSong(2, step)));
    }

    /// <summary>What trusts the marks of the notes (a choke input, as a plugin) gets every one of them after the migration too.</summary>
    [Theory]
    [InlineData("strum(0.5beat)")]
    [InlineData("humanize(timing=200ms, velocity=10, seed=3)")]
    public async Task A_step_into_a_choke_input_keeps_every_mark_in_the_migration(string step)
    {
        string song = StepSong(1, step).Replace("synth lead {\n  wave saw\n  from ch.notes -> notes\n",
            "midi-clip tune {\n  notes \"1:0:1:60:100 1:2.25:1.75:60:100 2:0:2:60:100\"\n}\n\n"
            + "sampler lead {\n  choke {\n    fade 5 ms\n  }\n  file hits.wav\n  from tune.notes -> notes\n  from ch.notes -> choke\n", StringComparison.Ordinal);
        string migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
        const string word = "  tied-notes ample-legacy-v0.3.2\n";
        Assert.Contains(word, migrated, StringComparison.Ordinal);
        Assert.Equal(await RowsOfCh(song), await RowsOfCh(migrated));
        Assert.Equal(await LeadAudio(song), await LeadAudio(migrated));
        Assert.NotEqual(await RowsOfCh(song), await RowsOfCh(migrated.Replace(word, string.Empty, StringComparison.Ordinal)));
        Assert.NotEqual(await LeadAudio(song), await LeadAudio(migrated.Replace(word, string.Empty, StringComparison.Ordinal)));
    }

    /// <summary>A pipeline over several lines, with comments between them, is migrated as one on a single line: the word goes into each step and the song sounds the same.</summary>
    [Fact]
    public async Task A_pipeline_over_lines_keeps_its_sound_in_the_migration()
    {
        string Steps(string word) => $"strum(0.5beat{word})   # apart, humanize()\n\n    # and once more\n    |> humanize(\n      timing=20ms, seed=3{word})";
        string song = StepSong(1, Steps(string.Empty)), migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
        Assert.Contains("|> " + Steps(", ties=restrike") + "\n", migrated, StringComparison.Ordinal);
        Assert.Equal(await LeadAudio(song), await LeadAudio(migrated));
        Assert.NotEqual(await LeadAudio(song), await LeadAudio(migrated.Replace(", ties=restrike", string.Empty, StringComparison.Ordinal)));
    }

    [Fact]
    public void An_arpeggiator_that_no_tie_can_reach_migrates_without_a_word()
    {
        string song = Head(1) + "midi-clip c at 1 for 2 {\n  notes \"1:0:2:60:100 1:0:2:64:100\"\n}\n\narpeggiator ch {\n  from c.notes -> notes\n}\n";
        Assert.DoesNotContain("ties", AmpleMigration.Plan(song, EngineRig.Spec).Text, StringComparison.Ordinal);
    }

    private static async Task AssertVersionedTie(Func<int, string> song)
    {
        // ample 2 holds the note; ample 1 strikes it again through two layers (the word ForBuild writes, and the version when a block has no word), so the
        // sounds are the same only when both are gone; the migration must write the word, or the migrated song would hold the note
        string old = await LeadAudio(song(1));
        Assert.NotEqual(old, await LeadAudio(song(2)));
        string migrated = AmpleMigration.Plan(song(1), EngineRig.Spec).Text;
        Assert.Contains("  ties " + TieJoin.Legacy + "\n", migrated, StringComparison.Ordinal);
        Assert.Equal(old, await LeadAudio(migrated));
    }

    [Fact]
    public Task A_tied_note_of_a_midi_file_strikes_again_in_ample_1_and_holds_in_ample_2() =>
        AssertVersionedTie(v => Head(v) + "midi tune at 1 for 3 {\n  file tune.mid\n}\n\nsynth lead {\n  wave saw\n  from tune.notes -> notes\n}\n");

    [Theory]
    [InlineData("chord ch {\n  type major\n  from c.notes -> notes\n}\n")]
    [InlineData("strum ch {\n  spread 20\n  from c.notes -> notes\n}\n")]
    // the arpeggiator copies the first note of a group into every step (MidiEffects.Arpeggio), so each step of the tied piece carries the tie mark; with gate 100
    // a sixteenth is 5512.5 samples at 120 bpm, so the steps are a sample apart and the tie gate decides whether they go on with each other
    [InlineData("arpeggiator ch {\n  gate 100\n  from c.notes -> notes\n}\n")]
    [InlineData("transpose ch {\n  semitones 12\n  from c.notes -> notes\n}\n")]
    public Task A_tied_note_through_a_midi_effect_strikes_again_in_ample_1_and_holds_in_ample_2(string effect) =>
        AssertVersionedTie(v => Head(v) + "midi-clip c at 1 for 3 {\n  notes \"1:2.0133:1.9867:48:100;tie=1 2:0:2:48:100;tie=1\"\n}\n\n" + effect
            + "\nsynth lead {\n  wave saw\n  from ch.notes -> notes\n}\n");
}
