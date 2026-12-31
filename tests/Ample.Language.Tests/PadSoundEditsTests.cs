namespace Ample.Language.Tests;

/// <summary>The own sounds of the pads (<see cref="PadSoundEdits"/>): a voice of the map per note. The texts of an edit are in spec-tests/song-edits/pad.json.</summary>
public sealed class PadSoundEditsTests
{
    private const string Head = "composition \"t\" { ample 3  tempo 100  master-seed 1 }\n\n";
    private const string Beat = Head + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x...\n}\n";
    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    [Fact]
    public void The_voice_of_a_note_reads_back_and_another_voice_is_no_own_sound()
    {
        Assert.Equal("note-100", PadSoundEdits.VoiceOf(100));
        Assert.Equal(100, PadSoundEdits.PitchOf("note-100"));
        foreach (string other in new[] { "kick", "note-36", "note-128", "note-0100", "note-1e2", "note-", "Note-100", "note-100 " }) Assert.Null(PadSoundEdits.PitchOf(other));
    }

    [Fact]
    public void The_sounds_of_a_block_are_read_beside_voices_that_were_mapped_by_hand()
    {
        AmpleDocument doc = Parse(Head + "drums beat {\n  map \"note-101:samples/b/glass; kick:samples/o/kick2;note-100:samples/b/door;broken\"\n}\n\ndrum-voice made {\n  map \"100=boom\"\n}\n");
        Assert.Equal([new PadSound(100, "samples/b", "door"), new PadSound(101, "samples/b", "glass")], PadSoundEdits.Of(doc.Blocks[0]));
        Assert.Empty(PadSoundEdits.Of(doc.Blocks[1]));   // its map is of notes
        Assert.Equal((102, 100), (PadSoundEdits.FreePitch(doc.Blocks[0]), PadSoundEdits.FreePitch(null)));
    }

    [Fact]
    public void Every_note_from_82_to_127_is_used_once_and_then_there_is_none()
    {
        string text = Beat;
        HashSet<int> used = [];
        while (PadSoundEdits.FreePitch(Parse(text).Blocks[0]) is { } pitch)
        {
            Assert.True(used.Add(pitch) && pitch is >= 82 and <= 127);
            text = PadSoundEdits.Set(text, Context, "beat", pitch, "samples/b", "s").Text!;
        }

        Assert.Equal(46, used.Count);
    }

    [Fact]
    public void A_song_without_drums_gets_a_block_that_plays_nothing_by_itself()
    {
        SongEditResult made = PadSoundEdits.Set(Head + "bass pads {\n}\n", Context, null, 100, "samples/pads-pads", "door");
        Assert.True(made.Ok, made.Error);
        AmpleDocument doc = Parse(made.Text!);
        BlockNode block = doc.Blocks.Single(b => b.Type == "drums");
        Assert.Equal("pads2", block.Name);   // the first name was taken
        Assert.Equal([new PadSound(100, "samples/pads-pads", "door")], PadSoundEdits.Of(block));
        Assert.True(PadSoundEdits.IsOwnOnly(block));
        Assert.Contains("  pattern \"note-100:................\"\n", made.Text!, StringComparison.Ordinal);
        Assert.Equal("note-100:................", block.Parameters.Single(p => p.Name == "pattern").Value);   // since ample 2 the quotes only group words
        Assert.False(PadSoundEdits.IsPlayed(block, 100));
        Assert.False(PadSoundEdits.IsOwnOnly(Parse(PadSoundEdits.Set(Beat, Context, "beat", 100, "samples/b", "door").Text!).Blocks[0]));   // a kit of the song
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_block_for_the_pads_goes_with_its_last_sound_and_its_rests_move_to_one_that_stays()
    {
        string one = PadSoundEdits.Set(Head, Context, null, 100, "samples/pads-pads", "door").Text!, two = PadSoundEdits.Set(one, Context, "pads", 101, "samples/pads-pads", "glass").Text!;
        string moved = PadSoundEdits.Remove(two, Context, "pads", 100).Text!;
        Assert.Contains("  pattern \"note-101:................\"\n", moved, StringComparison.Ordinal);
        BlockNode left = Parse(moved).Blocks.Single();
        Assert.Equal(("note-101:................", 101), (left.Parameters.Single(p => p.Name == "pattern").Value, PadSoundEdits.Of(left).Single().Pitch));
        Assert.Empty(Parse(PadSoundEdits.Remove(one, Context, "pads", 100).Text!).Blocks);
        string read = one + "master out {\n  from pads.audio -> audio\n}\n";
        Assert.Equal(2, Parse(PadSoundEdits.Remove(read, Context, "pads", 100).Text!).Blocks.Count);   // something reads it: it stays
    }

    [Fact]
    public void A_new_sound_is_a_new_voice()
    {
        string one = PadSoundEdits.Set(Beat, Context, "beat", 100, "samples/b", "door").Text!;
        Assert.Equal("Note 100 has a sound already (door).", PadSoundEdits.Set(one, Context, "beat", 100, "samples/b", "glass").Error);
        Assert.Equal(one, PadSoundEdits.Set(one, Context, "beat", 100, "samples/b", "door").Text);
        Assert.Equal(101, PadSoundEdits.FreePitch(Parse(one).Blocks[0]));
        Assert.Equal(102, PadSoundEdits.FreePitch(Parse(one).Blocks[0], [36, 101]));   // a pad has it already
    }

    [Theory]
    [InlineData("../../other", "door")]
    [InlineData("samples", "door")]
    [InlineData("/samples/b", "door")]
    [InlineData("C:/samples/b", "door")]
    [InlineData("samples/b;kick:x", "door")]
    [InlineData("samples/b", "a/b")]
    [InlineData("samples/b", "door\"")]
    [InlineData("samples/b", "door\n")]
    [InlineData("samples/b", "..")]
    public void A_folder_or_a_name_that_could_be_something_else_is_refused(string folder, string sample) =>
        Assert.False(PadSoundEdits.Set(Beat, Context, "beat", 100, folder, sample).Ok);

    [Fact]
    public void A_kit_or_a_block_that_takes_no_files_says_so()
    {
        Assert.Contains("(gm) takes no sound files", PadSoundEdits.Set(Head + "gm g {\n}\n", Context, "g", 100, "samples/b", "s").Error, StringComparison.Ordinal);
        string old = Beat.Replace("  pattern", "  kit ample-legacy-v0.1.32\n  pattern", StringComparison.Ordinal);
        Assert.Contains("Choose another kit", PadSoundEdits.Set(old, Context, "beat", 100, "samples/b", "s").Error, StringComparison.Ordinal);
        Assert.False(PadSoundEdits.Set(Beat, Context, "beat", 60, "samples/b", "s").Ok);   // a drum of General MIDI
        Assert.False(PadSoundEdits.Set(Beat, Context, "gone", 100, "samples/b", "s").Ok);
    }

    [Fact]
    public void The_last_sound_takes_the_map_with_it_and_one_that_a_pattern_plays_stays()
    {
        string one = PadSoundEdits.Set(Beat, Context, "beat", 100, "samples/b", "door").Text!;
        Assert.DoesNotContain(Parse(PadSoundEdits.Remove(one, Context, "beat", 100).Text!).Blocks[0].Parameters, p => p.Name == "map");
        Assert.Same(Beat, PadSoundEdits.Remove(Beat, Context, "beat", 100).Text);
        string played = one.Replace("kick:x...x...x...x...", "kick:x...x...x...x... note-100:....x...", StringComparison.Ordinal);
        Assert.Contains("plays this sound", PadSoundEdits.Remove(played, Context, "beat", 100).Error, StringComparison.Ordinal);
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);
}
