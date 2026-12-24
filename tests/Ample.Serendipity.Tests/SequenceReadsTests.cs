using System.IO;
using Ample.Audio.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>What the sequencer workspace reads from a sequence (plan I1): the playhead, the lights, the notes and the song that plays it. Its edits are tested in Ample.Language.Tests.</summary>
public sealed class SequenceReadsTests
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

    private static SequenceFile Edited(SongEditResult edit) => SequenceFile.Parse(edit.Text!);

    [Fact]
    public void A_channel_is_muted_by_its_setting()
    {
        SequenceFile muted = Edited(SequenceEdits.SetChannel(Groove, "kick", [("mute", "on")]));
        Assert.True(SequenceReads.IsMuted(muted.Channels[0]));
        Assert.False(SequenceReads.IsMuted(muted.Channels[1]));
        Assert.False(SequenceReads.IsMuted(Edited(SequenceEdits.SetChannel(muted.Format(), "kick", [("mute", null)])).Channels[0]));
    }

    [Fact]
    public void The_length_of_the_song_follows_its_last_clip()
    {
        SequenceFile moved = Edited(SequenceEdits.UpdateClip(Groove, 1, at: 11, bars: 6));
        Assert.Equal(new SeqClip("triplets", 2, 11, 6), moved.Clips[1]);
        Assert.Equal(16, SequenceReads.SongBars(moved));
    }

    [Fact]
    public void The_playhead_knows_the_clip_and_the_bar_of_its_pattern_and_the_loop_repeats()
    {
        SequenceFile seq = Seq();
        (int clip, string pattern, double patternBar) = SequenceReads.PlayingAt(seq, 3.5)!.Value;
        Assert.Equal((0, "verse"), (clip, pattern));
        Assert.Equal(0.5, patternBar, 6);   // bar 3 of a clip of a two-bar pattern is its first bar again
        Assert.Equal("verse", SequenceReads.PlayingAt(seq, 5.25)!.Value.Pattern);   // the loop (bars 1-4) repeats: bar 5 plays bar 1
        Assert.Equal((1, 2), SequenceReads.PatternRange(seq, "verse"));
        Assert.Null(SequenceReads.PatternRange(Edited(SequenceEdits.AddPattern(Groove, "new")), "new"));
    }

    [Fact]
    public void The_lights_of_the_rack_follow_the_steps_and_the_notes_and_a_muted_channel_stays_dark()
    {
        SequenceFile seq = Seq();
        Assert.Equal(new HashSet<string> { "kick", "lead" }, SequenceReads.LitChannels(seq, "verse", 0.01));
        Assert.Empty(SequenceReads.LitChannels(seq, "verse", 0.4));   // step 7 is off and the first note has ended
        Assert.Equal(new HashSet<string> { "lead" }, SequenceReads.LitChannels(seq, "verse", 1.6));   // beat 2.4 of bar 2: the long note
        Assert.Equal(new HashSet<string> { "lead" }, SequenceReads.LitChannels(Edited(SequenceEdits.SetChannel(Groove, "kick", [("mute", "on")])), "verse", 0.01));
    }

    [Fact]
    public void The_variations_of_a_pattern_are_named_in_their_order()
    {
        string two = SequenceEdits.AddVariation(SequenceEdits.AddVariation(Groove, "verse").Text!, "verse").Text!;
        Assert.Equal(["verse-b", "verse-b-2"], SequenceReads.VariationsOf(SequenceFile.Parse(two), "verse"));
        Assert.Empty(SequenceReads.VariationsOf(Seq(), "verse"));
    }

    [Fact]
    public void A_note_entry_with_twenty_digits_is_skipped_instead_of_throwing()
    {
        Assert.Single(SequenceReads.NotesOf("1:0:1:60:100 1:0:1:99999999999999999999:100"));
        Assert.Empty(SequenceReads.NotesOf("= 1:0:1:60:100 |> repeat(2)"));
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
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }
}
