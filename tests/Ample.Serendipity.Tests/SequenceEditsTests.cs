using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The edits of the sequencer workspace (plan I1): each gives a new text the engine reads, and keeps what it does not change (comments, other bars, the loop).</summary>
public sealed class SequenceEditsTests
{
    private const string Groove =
        "# a groove\n"
        + "sequencer 1\n"
        + "channel kick drum sample=samples/kick.wav color=#e8505b\n"
        + "channel lead notes wave=triangle\n"
        + "pattern verse bars=2\n"
        + "  kick x...x...x...x...\n"
        + "  # the tune\n"
        + "  lead 1:0:1:69:96 2:2:2:76:96\n"
        + "pattern triplets bars=1\n"
        + "  kick x..x..x..x..\n"
        + "playlist\n"
        + "  clip verse track=1 at=1 for=4\n"
        + "  clip triplets track=2 at=5 for=1\n"
        + "  section Verse at=1 for=4\n"
        + "  loop at=1 for=4\n";

    private static SequenceFile Seq() => SequenceFile.Parse(Groove);

    [Fact]
    public void A_click_on_a_step_writes_only_the_bar_that_was_clicked_and_cycles_hit_accent_open_off()
    {
        SequenceFile seq = SequenceEdits.ToggleStep(Seq(), "verse", "kick", 1, 2, 16);
        Assert.Equal("x...x...x...x...|x.x.x...x...x...", seq.Patterns[0].Rows["kick"]);
        string[] cycle = [.. Enumerable.Range(0, 4).Select(i =>
        {
            SequenceFile s = Seq();
            for (int k = 0; k <= i; k++) s = SequenceEdits.ToggleStep(s, "verse", "kick", 0, 1, 16);
            return s.Patterns[0].Rows["kick"][1].ToString();
        })];
        Assert.Equal(["x", "X", "o", "."], cycle);
        SequenceFile back = SequenceFile.Parse(seq.Format());
        Assert.Equal(seq.Format(), back.Format());   // the engine reads what the click wrote
    }

    [Fact]
    public void A_triplet_bar_keeps_its_twelve_steps_when_a_step_is_clicked()
    {
        SequenceFile seq = SequenceEdits.ToggleStep(Seq(), "triplets", "kick", 0, 1, 16);
        Assert.Equal("xx.x..x..x..", seq.Patterns[1].Rows["kick"]);
        Assert.Equal(12, SequenceEdits.BarsOfRow(seq.Patterns[1].Rows["kick"], 1, 16)[0].Length);
    }

    [Fact]
    public void Comments_the_loop_and_the_sections_stay_through_an_edit()
    {
        string text = SequenceEdits.ToggleStep(Seq(), "verse", "kick", 0, 1, 16).Format();
        Assert.StartsWith("# a groove\nsequencer 1\n", text, StringComparison.Ordinal);
        Assert.Contains("  # the tune\n  lead 1:0:1:69:96 2:2:2:76:96\n", text, StringComparison.Ordinal);
        Assert.Contains("  section Verse at=1 for=4\n", text, StringComparison.Ordinal);
        Assert.Contains("  loop at=1 for=4\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_channel_is_added_with_a_free_name_renamed_with_its_rows_and_removed_with_them()
    {
        (SequenceFile added, string name) = SequenceEdits.AddChannel(Seq(), "kick", "drum");
        Assert.Equal("kick-2", name);
        Assert.Contains("channel kick-2 drum\n", added.Format(), StringComparison.Ordinal);
        SequenceFile? renamed = SequenceEdits.RenameChannel(Seq(), "lead", "melody");
        Assert.NotNull(renamed);
        Assert.Contains("  # the tune\n  melody 1:0:1:69:96", renamed.Format(), StringComparison.Ordinal);
        Assert.Null(SequenceEdits.RenameChannel(Seq(), "lead", "kick"));   // taken
        Assert.Null(SequenceEdits.RenameChannel(Seq(), "lead", "a b"));   // not a name
        string removed = SequenceEdits.RemoveChannel(Seq(), "lead").Format();
        Assert.DoesNotContain("lead", removed, StringComparison.Ordinal);
        Assert.DoesNotContain("the tune", removed, StringComparison.Ordinal);
    }

    [Fact]
    public void Mute_is_a_setting_of_the_channel_that_goes_away_again()
    {
        SequenceFile muted = SequenceEdits.SetChannel(Seq(), "kick", "mute", "1");
        Assert.Contains("channel kick drum sample=samples/kick.wav color=#e8505b mute=1\n", muted.Format(), StringComparison.Ordinal);
        Assert.True(SequenceEdits.IsMuted(muted.Channels[0]));
        Assert.DoesNotContain("mute", SequenceEdits.SetChannel(muted, "kick", "mute", null).Format(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_pattern_is_made_renamed_with_its_clips_resized_and_deleted_with_its_clips_and_variations()
    {
        (SequenceFile made, string name) = SequenceEdits.AddPattern(Seq(), "verse", 1);
        Assert.Equal("verse-2", name);
        SequenceFile renamed = SequenceEdits.RenamePattern(Seq(), "verse", "intro")!;
        Assert.Contains("  clip intro track=1 at=1 for=4\n", renamed.Format(), StringComparison.Ordinal);
        Assert.Contains("pattern intro bars=4", SequenceEdits.SetPatternBars(renamed, "intro", 4).Format(), StringComparison.Ordinal);
        SequenceFile withVariation = SequenceFile.Parse(Groove.Replace("pattern triplets bars=1\n", "pattern triplets bars=1 from=verse\n", StringComparison.Ordinal));
        Assert.Equal(new HashSet<string> { "verse", "triplets" }, SequenceEdits.PatternFamily(withVariation, "verse"));
        SequenceFile deleted = SequenceEdits.DeletePattern(withVariation, "verse");
        Assert.Empty(deleted.Patterns);
        Assert.Empty(deleted.Clips);
        Assert.Contains("verse-2", made.Patterns.Select(p => p.Name));
    }

    [Fact]
    public void A_clip_is_placed_with_the_length_of_its_pattern_moved_resized_and_removed()
    {
        SequenceFile placed = SequenceEdits.AddClip(Seq(), "verse", 9, 3);
        Assert.Equal(new SeqClip("verse", 3, 9, 2), placed.Clips[^1]);
        SequenceFile moved = SequenceEdits.UpdateClip(placed, 2, 11, 1, 6);
        Assert.Equal(new SeqClip("verse", 1, 11, 6), moved.Clips[2]);
        Assert.Equal(16, SequenceEdits.SongBars(moved));
        Assert.Equal(2, SequenceEdits.RemoveClip(moved, 2).Clips.Count);
        Assert.Same(placed, SequenceEdits.AddClip(placed, "nothing", 1));   // a pattern that is not there is not placed
    }

    [Fact]
    public void The_playhead_knows_the_clip_and_the_bar_of_its_pattern_and_the_loop_repeats()
    {
        SequenceFile seq = Seq();
        (int clip, string pattern, double patternBar) = SequenceEdits.PlayingAt(seq, 3.5)!.Value;
        Assert.Equal((0, "verse"), (clip, pattern));
        Assert.Equal(0.5, patternBar, 6);   // bar 3 of a clip of a two-bar pattern is its first bar again
        Assert.Equal("verse", SequenceEdits.PlayingAt(seq, 5.25)!.Value.Pattern);   // the loop (bars 1-4) repeats: bar 5 plays bar 1
        Assert.Equal((1, 2), SequenceEdits.PatternRange(seq, "verse"));
        Assert.Null(SequenceEdits.PatternRange(SequenceEdits.AddPattern(seq, "new", 1).Seq, "new"));
    }

    [Fact]
    public void The_lights_of_the_rack_follow_the_steps_and_the_notes_and_a_muted_channel_stays_dark()
    {
        SequenceFile seq = Seq();
        Assert.Equal(new HashSet<string> { "kick", "lead" }, SequenceEdits.LitChannels(seq, "verse", 0.01));
        Assert.Empty(SequenceEdits.LitChannels(seq, "verse", 0.4));   // step 7 is off and the first note has ended
        Assert.Equal(new HashSet<string> { "lead" }, SequenceEdits.LitChannels(seq, "verse", 1.6));   // beat 2.4 of bar 2: the long note
        Assert.Equal(new HashSet<string> { "lead" }, SequenceEdits.LitChannels(SequenceEdits.SetChannel(seq, "kick", "mute", "1"), "verse", 0.01));
    }

    [Fact]
    public void A_note_entry_with_twenty_digits_is_skipped_instead_of_throwing()
    {
        Assert.Single(SequenceEdits.NotesOf("1:0:1:60:100 1:0:1:99999999999999999999:100"));
        Assert.Empty(SequenceEdits.NotesOf("= 1:0:1:60:100 |> repeat(2)"));
    }

    [Fact]
    public void The_song_that_plays_a_sequence_is_found_by_its_resolved_file_and_a_path_out_of_the_project_never_matches()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-seq-songs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "sequences"));
        try
        {
            string seqPath = Path.Combine(root, "sequences", "groove.seq");
            File.WriteAllText(seqPath, Groove);
            SpecData spec = Spec();
            AmpleDocument Parse(string t) => Parser.Parse(t, spec, new ParseOptions { RequireProjectLine = false });
            const string Head = "composition \"t\" { ample 1 tempo 90 master-seed 1 }\n\n";
            (string, string)[] songs =
            [
                ("a.amplet", Head + "sequencer other at 1 for 4 {\n  file ../outside/groove.seq\n}\n"),
                ("b.amplet", Head + "sequencer sq at 1 for 4 {\n  file \"./sequences/../sequences/groove.seq\"\n}\n"),
            ];
            SequencerUser? user = SequencerSongs.Find(songs, Parse, root, seqPath, new PhysicalFileSystem());
            Assert.NotNull(user);
            Assert.Equal(("b.amplet", "sq", 90.0), (user.SongPath, user.Block, user.Tempo));
            Assert.Equal(4 * 60 / 90.0, user.SecondsPerBar, 6);
            Assert.Null(SequencerSongs.Find(songs.Take(1), Parse, root, seqPath, new PhysicalFileSystem()));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static SpecData Spec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }
}
