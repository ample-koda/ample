using System.IO;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Serendipity.MidiLive;
using static Ample.Serendipity.Tests.DialogParts;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>The Hear button of Properties and of the editor windows: a solo that comes and goes with the button, and never touches the song (2026-12-30).</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class HearBlockWindowTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip na at 1 for 8 {\n  notes 5:0:1:60:90\n}\n\nmidi-clip nb at 1 for 8 {\n  notes 1:0:1:60:90\n}\n\n"
        + "synth a at 1 for 8 {\n  wave square\n  from na.notes -> notes\n}\n\nsynth b at 1 for 8 {\n  wave saw\n  from nb.notes -> notes\n}\n\n"
        + "mixer mix {\n  inputs 2\n  from a.audio -> audio1\n  from b.audio -> audio2\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    // the player is shared by the whole process and belongs to the window that made it: each window here makes its own, or it asks for the project of the test before
    private static void InAWindow(Action<MainWindowRig> body)
    {
        FuseChainHost? before = FuseChainHost.Shared;
        FuseChainHost.Shared = null;
        try
        {
            Check(rig =>
            {
                Playback.StudioAudioOutput.Shared.SilentDevice = true;
                try { body(rig); }
                finally { Playback.StudioAudioOutput.Shared.SilentDevice = false; }
            });
        }
        finally
        {
            FuseChainHost.Shared = before;
        }
    }

    private static void With(Action<MainWindowRig, SongDocument> check) => InAWindow(rig =>
    {
        check(rig, Open(rig, "two.amplet", Song));
        rig.Window.StopAll();
    });

    private static SongDocument Open(MainWindowRig rig, string name, string text)
    {
        File.WriteAllText(rig.File(name), text);
        SongDocument song = (SongDocument)Do(rig.Window.OpenFileAsync(rig.File(name)))!;
        WpfThread.PumpUntil(() => song.Parsed?.Blocks.Count > 5, leastMs: 0);
        return song;
    }

    private static string Line(SongDocument song, string block) => song.LinesWith(block).Single().Id;

    // the inputs of the mixer that are silent: 1 is a, 2 is b
    private static int[] Silent(SongDocument song) => song.SilentInputs().TryGetValue("mix", out Playback.SilentSet? set) ? [.. Enumerable.Range(1, 2).Where(set.Has)] : [];

    private static void Press(SongDocument song, string block, string? heard)
    {
        song.RequestHear(block);
        WpfThread.PumpUntil(() => song.HeardAlone == heard, leastMs: 0);
        Assert.Equal(heard, song.HeardAlone);
    }

    [Fact]
    public void Hear_lies_over_the_marks_of_the_person_and_leaves_them() => With((_, song) =>
    {
        song.Playlist.ToggleMute(Line(song, "a"));
        song.Playlist.ToggleSolo(Line(song, "b"));
        Press(song, "a", "a");
        Assert.Equal([2], Silent(song));   // also with a muted
        Press(song, "b", "b");
        Assert.Equal([1], Silent(song));
        Press(song, "b", null);
        Assert.Equal([Line(song, "a")], song.Playlist.MutedLines);
        Assert.Equal([Line(song, "b")], song.Playlist.SoloedLines);
        Assert.Equal([1], Silent(song));
        Assert.Equal(Song, song.Text);
    });

    [Fact]
    public void A_mark_the_person_sets_ends_it_and_the_earlier_marks_count_too() => With((_, song) =>
    {
        song.Playlist.ToggleMute(Line(song, "a"));
        Press(song, "a", "a");
        song.Playlist.ToggleMute(Line(song, "b"));
        Assert.Null(song.HeardAlone);
        Assert.Equal([1, 2], Silent(song));
    });

    [Fact]
    public void A_block_on_a_muted_track_is_heard() => InAWindow(rig =>
    {
        using InTheme metal = new(StudioTheme.Metal);   // the theme with the tracks
        SongDocument song = Open(rig, "two.amplet", Song);
        song.ShowTracksMode(true);
        WpfThread.PumpUntil(() => song.Tracks!.Clips.Count > 0, leastMs: 0);
        foreach (int track in song.Tracks!.Clips.Where(c => c.Block is "a" or "na").Select(c => c.Track).Distinct().ToArray()) song.Tracks.ToggleMute(track);
        Assert.Contains(1, Silent(song));
        Press(song, "a", "a");
        Assert.Equal([2], Silent(song));
        rig.Window.StopAll();
    });

    [Fact]
    public void A_block_that_gets_another_name_is_still_the_one_that_is_heard() => With((_, song) =>
    {
        Press(song, "a", "a");
        song.RenameBlock("a", "lead");
        Assert.Equal("lead", song.HeardAlone);
        Assert.Equal([2], Silent(song));
        WpfThread.PumpUntil(() => song.Parsed!.Blocks.Any(b => b.Name == "lead"), leastMs: 0);
        Assert.Equal([2], Silent(song));
        Assert.Single(song.LinesWith("lead"));
    });

    [Fact]
    public void A_block_that_is_renamed_before_anything_asked_what_is_silent_is_still_the_one_that_is_heard() => With((_, song) =>
    {
        // the silent inputs are kept "as they were" while the new name is not read yet: they must be there from the moment the block is shown as heard,
        // not from the first time something happens to ask for them
        song.ShowHeardAlone("a");
        song.RenameBlock("a", "lead");
        song.ShowHeardAlone("lead");
        Assert.Equal([2], Silent(song));
    });

    [Fact]
    public void What_the_player_of_a_window_says_after_it_left_the_shared_place_is_not_shown_and_gives_no_error() => With((rig, song) =>
    {
        // a pass of the notes that ends late says "Notes ready" after the test, or the window, that made the player put another one (or none) in the
        // shared place: the window listens to its own player
        FuseChainHost host = FuseChainHost.Shared!;
        rig.Window.StopAll();
        bool warm = FuseChainHost.WarmNotesOn;
        FuseChainHost.Shared = null;
        FuseChainHost.WarmNotesOn = true;
        rig.Window.Status.Text = "the line of the newer player";
        try
        {
            Assert.NotNull(host.WarmNotes(song));   // it says "Notes: ..." at once
            Assert.Equal("the line of the newer player", rig.Window.Status.Text);
            FuseChainHost.Shared = host;
            Assert.NotNull(host.WarmNotes(song));
            Assert.StartsWith("Notes", rig.Window.Status.Text, StringComparison.Ordinal);   // the player of the shared place is shown
        }
        finally
        {
            FuseChainHost.WarmNotesOn = warm;
            FuseChainHost.Shared = host;
        }
    });

    [Fact]
    public void A_build_that_was_asked_for_before_does_not_come_through_it() => With((rig, song) =>
    {
        Task built = rig.Window.PlayBlock(song, "b");
        bool building = rig.Window.BuildsABlock;
        Press(song, "a", "a");
        Assert.True(building);
        Assert.False(rig.Window.BuildsABlock);
        System.Diagnostics.Stopwatch since = System.Diagnostics.Stopwatch.StartNew();
        WpfThread.PumpUntil(() => since.ElapsedMilliseconds > 1500, leastMs: 1500);
        Assert.Equal("a", song.HeardAlone);
        Assert.False(rig.Window.PlaysABlock);
        Assert.True(built.IsCompletedSuccessfully);
    });

    [AudioDeviceFact]
    public void In_a_mode_that_plays_takes_it_plays_the_live_tree() => InAWindow(rig =>
    {
        FuseChainHost host = FuseChainHost.Shared!;
        SongDocument song = Open(rig, "quick.amplet", Song.Replace("master-seed 1 }\n", "master-seed 1 }\nsettings { pulse.mode quick }\n", StringComparison.Ordinal));
        Assert.True(host.PlayPulse(song));
        WpfThread.PumpUntil(() => host.SegmentMode, leastMs: 0);
        Assert.True(host.SegmentMode);   // Play in this mode plays takes: no line can be taken out
        Press(song, "a", "a");
        WpfThread.PumpUntil(() => host.Playing && !host.Making, leastMs: 0);
        Assert.False(host.SegmentMode);
        Assert.Equal("a", song.HeardAlone);
        Press(song, "a", null);
        Assert.False(host.Playing || host.Making);
        rig.Window.StopAll();
    });

    [AudioDeviceFact]
    public void In_a_song_that_already_plays_live_it_ends_and_the_song_plays_on() => WhilePlayingLive((_, song, host) =>
    {
        Press(song, "a", "a");
        Press(song, "a", null);
        Assert.True(host.Playing);
    });

    // the button starts a playback of its own at the place of the pause: it ends with the button, and the song does not play on
    [AudioDeviceFact]
    public void In_a_song_that_stood_paused_it_begins_there_and_stops_again() => WhilePlayingLive((rig, song, host) =>
    {
        rig.Window.ShowPauseLabel(false);   // paused
        Press(song, "a", "a");
        WpfThread.PumpUntil(() => host.Playing && !host.Making, leastMs: 0);
        Assert.False(rig.Window.HearGoesRound);
        Press(song, "b", "b");
        Assert.False(rig.Window.HearGoesRound);   // the next block too is heard at the place of the song
        Assert.True(host.Playing);
        Press(song, "b", null);
        Assert.False(host.Playing || host.Making);
    });

    // a press that waits for the notes; what happens meanwhile must end it
    private static void WhileItWaits(Action<MainWindowRig, SongDocument> meanwhile, int plays) => With((rig, song) =>
    {
        bool held = true;
        int looks = 0;
        rig.Window.HearHeld = () => { looks++; return held; };
        song.RequestHear("a");
        WpfThread.PumpUntil(() => looks > 1, leastMs: 0);
        Assert.True(looks > 1);   // the press really waits
        Assert.Null(song.HeardAlone);
        int asked = FuseChainHost.Shared!.Asked;
        meanwhile(rig, song);
        held = false;
        System.Diagnostics.Stopwatch since = System.Diagnostics.Stopwatch.StartNew();
        WpfThread.PumpUntil(() => since.ElapsedMilliseconds > 400, leastMs: 400);
        Assert.Null(song.HeardAlone);
        Assert.Empty(Silent(song));
        Assert.Equal(asked + plays, FuseChainHost.Shared!.Asked);
    });

    private static void WhilePlayingLive(Action<MainWindowRig, SongDocument, FuseChainHost> check) => InAWindow(rig =>
    {
        FuseChainHost host = FuseChainHost.Shared!;
        SongDocument song = Open(rig, "jam.amplet", Song.Replace("master-seed 1 }\n", "master-seed 1 }\nsettings { pulse.mode jam }\n", StringComparison.Ordinal));
        Assert.True(host.PlayPulse(song));
        WpfThread.PumpUntil(() => host.Playing && !host.Making, leastMs: 0);
        check(rig, song, host);
        rig.Window.StopAll();
    });

    [Fact]
    public void A_press_that_still_waits_starts_nothing_after_Stop() => WhileItWaits((rig, _) => rig.Window.StopAll(), plays: 0);

    [Fact]
    public void A_press_that_still_waits_starts_nothing_after_its_song_is_closed() => WhileItWaits((_, song) => song.Close(), plays: 0);

    [Fact]
    public void A_press_that_still_waits_does_not_replace_what_was_played_meanwhile() =>
        WhileItWaits((_, song) => Assert.True(FuseChainHost.Shared!.PlayPulse(song)), plays: 1);

    [Fact]
    public void Another_playback_of_the_same_song_is_not_moved_and_the_marks_come_back() => With((rig, song) =>
    {
        song.Playlist.ToggleSolo(Line(song, "b"));
        Press(song, "a", "a");
        Assert.True(FuseChainHost.Shared!.PlayPulse(song));
        rig.Window.LookAtHearing();
        Assert.Null(song.HeardAlone);
        Assert.Equal([1], Silent(song));
    });

    [Fact]
    public void The_playback_of_another_song_is_left_alone() => With((rig, song) =>
    {
        SongDocument other = Open(rig, "three.amplet", Song);
        Press(song, "a", "a");
        Assert.True(FuseChainHost.Shared!.PlayPulse(other));
        int asked = FuseChainHost.Shared.Asked;
        rig.Window.LookAtHearing();
        Assert.Null(song.HeardAlone);
        Press(other, "a", "a");
        Assert.Null(song.HeardAlone);
        Assert.True(FuseChainHost.Shared.Asked >= asked);
    });

    [Fact]
    public void A_song_that_closes_ends_it() => With((_, song) =>
    {
        Press(song, "a", "a");
        song.Close();
        Assert.Null(song.HeardAlone);
    });

    [Fact]
    public void The_bars_with_the_notes_go_round() => With((_, song) =>
    {
        bool known = false;
        (int From, int To)? bars = null;
        WpfThread.PumpUntil(() => { bars = song.BarsOf(song.LinesWith("a"), out known); return known; }, leastMs: 0);
        Assert.Equal((5, 6), bars);
    });

    [Fact]
    public void The_keys_of_an_editor_window_get_a_sound_with_midi_in_off() => With((_, song) =>
    {
        song.SelectBlock("a");
        Assert.Null(LiveMidi.Router.MelodyBlock);   // MIDI in is off and the keyboard is closed: nobody asked for a sound
        SynthWindow window = new(song, "a") { ShowActivated = false };
        List<LiveMidiMessage> heard = [];
        List<string?> played = [];
        window.Hear = m => { heard.Add(m); played.Add(LiveMidi.Router.MelodyBlock); };
        try
        {
            window.Show();
            WpfThread.PumpUntil(() => LiveMidi.Router.MelodyBlock == "a", leastMs: 0);
            window.Press(60, 100);
            window.LetGo(60);
            Assert.Equal(["a", "a"], played);
        }
        finally
        {
            window.Close();
        }

        WpfThread.PumpUntil(() => LiveMidi.Router.MelodyBlock is null, leastMs: 0);
        Assert.Null(LiveMidi.Router.MelodyBlock);   // the live output is given back
    });

    [Fact]
    public void Properties_has_the_button_for_a_sound_and_not_for_the_mixer() => With((rig, song) =>
    {
        Button? Hear() => All<Button>(rig.Window.Properties).SingleOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) is "Hear this block" or "Stop hearing this block");
        song.SelectBlock("a");
        WpfThread.PumpUntil(() => Hear() is not null, leastMs: 0);
        Button button = Hear()!;
        Assert.Equal("▶", button.Content);
        Press(song, "a", "a");
        Assert.Equal("■", button.Content);
        Press(song, "a", null);
        Assert.Equal("▶", button.Content);
        song.SelectBlock("mix");
        WpfThread.PumpUntil(() => Hear() is null, leastMs: 0);
        Assert.Null(Hear());
    });
}
