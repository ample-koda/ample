namespace Ample.Serendipity.Tests;

/// <summary>The transport of the top bar (owner, 2026-12-08): one Play/Pause button, and Rec greyed with its reason while Fuse does not play.</summary>
public sealed class TransportRulesTests
{
    [Theory]
    [InlineData(false, false, TransportAct.Play)]
    [InlineData(false, true, TransportAct.Play)]   // a pause left from a playback that ended does not count
    [InlineData(true, false, TransportAct.Pause)]
    [InlineData(true, true, TransportAct.Resume)]
    public void The_button_plays_when_idle_and_pauses_or_plays_on_while_loaded(bool loaded, bool paused, TransportAct expected) =>
        Assert.Equal(expected, TransportRules.Act(loaded, paused));

    [Theory]
    [InlineData(true, true, true, TransportAct.Resume)]
    [InlineData(true, true, false, TransportAct.Play)]    // the song changed since: its sound is made again
    [InlineData(true, false, false, TransportAct.Pause)]   // what plays can always be paused
    [InlineData(false, false, false, TransportAct.Play)]
    public void A_paused_sound_of_another_text_is_never_played_on(bool loaded, bool paused, bool now, TransportAct expected) =>
        Assert.Equal(expected, TransportRules.Act(loaded, paused, now));

    [Theory]
    [InlineData(12, 60, 12)]
    [InlineData(60, 60, 0)]   // it had played to its end: from the start, not from the end of a longer song
    [InlineData(0, 0, 0)]
    public void A_song_that_is_built_again_starts_where_it_was(double at, double length, double expected) =>
        Assert.Equal(TimeSpan.FromSeconds(expected), TransportRules.From(TimeSpan.FromSeconds(at), TimeSpan.FromSeconds(length)));

    [Fact]
    public void A_loaded_sound_knows_its_text_through_edits_an_undo_and_a_new_build()
    {
        LoadedSound sound = new();
        Assert.False(sound.IsNow(1, () => "a"));   // nothing is loaded
        sound.Made("a");
        Assert.True(sound.IsNow(1, () => "a"));
        Assert.True(sound.IsNow(1, () => throw new InvalidOperationException("the text is read once for a revision")));
        Assert.False(sound.IsNow(2, () => "b"));
        Assert.True(sound.IsNow(3, () => "a"));    // an undo
        sound.Outdate();                            // built again without playing: a file can have changed under the same text
        Assert.False(sound.IsNow(3, () => "a"));
    }

    [Fact]
    public void A_block_that_is_gone_takes_its_waveform_along_and_the_master_and_an_instance_keep_theirs()
    {
        Ample.Language.AmpleDocument song = Ample.Language.Parser.Parse(
            "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nvolume kept {\n}\n",
            Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData(), new Ample.Language.ParseOptions { RequireProjectLine = false });
        Dictionary<string, WavePeaks> peaks = new() { [string.Empty] = null!, ["kept"] = null!, ["harm"] = null!, ["kept/inner"] = null! };
        Assert.Equal(["", "kept", "kept/inner"], SongDocument.WavesOf(peaks, song).Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(PlayMode.Build, "Build and play", "Build the song and play it (F5)")]
    [InlineData(PlayMode.Fuse, "Fuse and play", "Play with Fuse (F5)")]
    [InlineData(PlayMode.Pulse, "Pulse and play", "Play with Pulse (F5)")]
    public void Play_names_the_mode(PlayMode mode, string label, string tip)
    {
        Assert.Equal(label, TransportRules.Label(TransportAct.Play, mode));
        Assert.Equal(tip, TransportRules.Tip(TransportAct.Play, mode, new PlayKey("F5", true), "Space"));
        Assert.Equal("Pause (Space)", TransportRules.Tip(TransportAct.Pause, mode, new PlayKey("F5", true), "Space"));
        Assert.Equal("Pause", TransportRules.Tip(TransportAct.Pause, mode, new PlayKey("F5", true), null));   // a person who took the key away sees none
        Assert.Equal("Pause", TransportRules.Label(TransportAct.Pause, mode));
        Assert.Equal("Play on", TransportRules.Label(TransportAct.Resume, mode));
    }

    [Fact]
    public void The_icon_is_pause_only_while_playing()
    {
        Assert.Equal("IconPause", TransportRules.Icon(TransportAct.Pause));
        Assert.Equal("IconPlay", TransportRules.Icon(TransportAct.Play));
        Assert.Equal("IconPlay", TransportRules.Icon(TransportAct.Resume));
    }

    [Fact]
    public void Rec_needs_no_mode_and_says_why_it_is_off_in_an_older_state()
    {
        Assert.Contains("read-only", TransportRules.RecordTip(false), StringComparison.Ordinal);
        Assert.Contains("take", TransportRules.RecordTip(true), StringComparison.Ordinal);
        Assert.DoesNotContain("Fuse", TransportRules.RecordTip(true) + TransportRules.RecordHint(false), StringComparison.Ordinal);   // one Record in every mode
    }
}
