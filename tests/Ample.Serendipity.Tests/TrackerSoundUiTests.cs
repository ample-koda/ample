using System.Windows.Controls.Primitives;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>What the tracker of the Studio plays: the song, a row, a key, a MIDI chord, and what the ear switches off.</summary>
[Collection("Tracker editor (shared settings)")]
public sealed class TrackerSoundUiTests
{
    [Fact, Trait("Tracker", "S-UI-09"), Trait("Tracker", "S-UI-17")]
    public void The_song_plays_from_its_begin_and_from_a_row_and_stops() => TrackerStudioRig.File("two", rig =>
    {
        TrackerStudioRig.Wait(rig.View.PlaySongAsync());
        Assert.True(rig.View.Playing);
        Assert.True(rig.Output.Listen(0.3) > 0.01f);
        rig.View.Stop();
        Assert.False(rig.View.Playing);
        rig.View.Controller.Set(g => g.GoTo(rig.Module, 1, 0));
        TrackerStudioRig.Wait(rig.View.PlayHereAsync());
        _ = rig.Output.Listen(0.05);
        // a pattern of 16 rows is 84,672 frames: the second order starts there
        Assert.InRange(rig.View.Sound!.Heard, 16 * TrackerSongs.Row, (16 * TrackerSongs.Row) + 22_050);
        rig.View.Stop();
    });

    [Fact, Trait("Tracker", "S-UI-15")]
    public void Mute_is_for_the_ear_until_it_is_also_for_the_song() => TrackerStudioRig.Block("tiny", rig =>
    {
        string before = rig.Text;
        TrackerStudioRig.Wait(rig.View.MuteAsync(2));
        Assert.True(rig.View.IsSilent(2));
        Assert.Equal(before, rig.Text);
        rig.View.Solo(1);
        Assert.True(rig.View.IsSilent(3));
        Assert.False(rig.View.IsSilent(1));
        rig.View.Solo(1);
        TrackerStudioRig.Named<ToggleButton>(rig.View, "Mute in song").IsChecked = true;
        rig.OneStep(() => TrackerStudioRig.Wait(rig.View.MuteAsync(2)));
        Assert.Contains("mute 2", rig.Text, StringComparison.Ordinal);
        rig.OneStep(() => TrackerStudioRig.Wait(rig.View.MuteAsync(2)));
        Assert.DoesNotContain("mute 2", rig.Text, StringComparison.Ordinal);
    });

    [Fact, Trait("Tracker", "S-UI-16")]
    public void A_knob_on_a_head_writes_one_line_of_the_block() => TrackerStudioRig.Block("tiny", rig =>
    {
        rig.OneStep(() => rig.View.Controller.Host.SetBlock!([("channel2.pan", "-50")], "Channel 2: pan -50"));
        Assert.Matches(@"channel 2 \{[^}]*pan -50", rig.Text);
    });

    [Fact, Trait("Tracker", "S-UI-21")]
    public void A_key_sounds_and_ends_and_writes_nothing_without_record() => TrackerStudioRig.File("tiny", rig =>
    {
        string before = rig.Text;
        rig.View.Controller.Set(g => g with { Instrument = 2 });   // the saw has a loop, so only the key ends it
        rig.View.Grid.Press(new TrackerChord("KeyZ", "z"));
        WpfThread.PumpUntil(() => rig.Output.Voices.Count > 0, leastMs: 0);
        WpfThread.PumpUntil(() => Loud(rig, 1), leastMs: 0);   // the sounds of the keys are made first
        rig.View.Grid.Lift("KeyZ");
        _ = rig.Output.Listen(0.3);
        Assert.True(rig.Output.Listen(0.1) < 0.001f);
        Assert.Equal(before, rig.Text);
    }, record: false);

    [Fact, Trait("Tracker", "S-UI-22")]
    public void A_midi_chord_goes_over_three_channels_and_a_key_while_it_plays_lands_near_what_is_heard() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.At(2, 1);
        rig.OneStep(() =>
        {
            foreach (int pitch in (int[])[60, 64, 67]) rig.View.PlayedMidi(new LiveMidiMessage("Keys", LiveMidiKind.NoteOn, 1, pitch, 127, 0));
            rig.View.PlayedChord();
        });
        Assert.Equal("C-5 E-5 G-5", string.Join(' ', Enumerable.Range(1, 3).Select(c => CellCodec.NoteName(rig.Cell(2, c).Note))));
        rig.At(0, 4);
        rig.View.Controller.Set(g => g with { Follow = true });
        TrackerStudioRig.Wait(rig.View.PlaySongAsync());
        _ = rig.Output.Listen(0.4);
        int heard = (int)(rig.View.Sound!.Heard / TrackerSongs.Row);
        rig.View.Controller.Set(g => g with { Channel = 4, Column = TrackerColumn.Note });
        rig.Press("z");
        int row = Enumerable.Range(0, 16).Single(r => !rig.Cell(r, 4).IsEmpty);
        Assert.InRange(row, heard, heard + 1);
        rig.View.Stop();
    });

    [Fact, Trait("Tracker", "S-UI-29")]
    public void A_row_that_is_changed_while_it_plays_is_heard_in_the_same_pass() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.Do(new TrackerEditCommand.Clear(new TrackerSelection(0, 0, 1, TrackerColumn.Note, 15, 4, TrackerColumn.Param)));
        TrackerStudioRig.Wait(rig.View.PlaySongAsync());
        Assert.True(rig.Output.Listen(0.2) < 0.001f);
        rig.Do(new TrackerEditCommand.SetCell(0, 8, 1, "C-5", "01", "v64"));
        WpfThread.PumpUntil(() => Loud(rig, 1), leastMs: 0);
        // Heard is where the piece begins that was read last: the row can begin within that piece
        Assert.InRange(rig.View.Sound!.Heard, (8 * TrackerSongs.Row) - TrackerSound.Chunk, 16 * TrackerSongs.Row);
        rig.View.Stop();
    });

    [Fact, Trait("Tracker", "S-UI-03")]
    public void To_hear_it_as_another_program_writes_nothing() => TrackerStudioRig.File("nna", rig =>
    {
        string before = rig.Text;
        rig.View.HearAs("schism");
        rig.Idle();
        TrackerStudioRig.Wait(rig.View.PlaySongAsync());
        Assert.True(rig.Output.Listen(0.3) > 0.001f);
        rig.View.HearAs(string.Empty);
        rig.View.Stop();
        Assert.Equal(before, rig.Text);
    });

    [Fact, Trait("Tracker", "S-UI-60")]
    public void Following_the_song_moves_by_whole_rows() => TrackerStudioRig.File("two", rig =>
    {
        rig.View.Controller.Set(g => g with { RowsShown = 8, Follow = true });
        TrackerStudioRig.Wait(rig.View.PlaySongAsync());
        List<int> first = [];
        for (int i = 0; i < 30; i++)
        {
            _ = rig.Output.Listen(0.05);
            WpfThread.PumpUntil(() => true, leastMs: 20);
            first.Add(rig.View.Controller.Grid.FirstRow);
        }

        rig.View.Stop();
        Assert.False(rig.View.Grid.HasAnimatedProperties);
        Assert.True(first.Distinct().Count() > 1);
        Assert.All(first, r => Assert.InRange(r, 0, 15));
    });

    [Fact]
    public void A_song_that_is_started_while_another_one_ends_plays_on() => TrackerStudioRig.File("two", rig =>
    {
        TrackerStudioRig.Wait(rig.View.PlayRowAsync());
        using ManualResetEventSlim ends = new(), on = new();
        TrackerSound sound = rig.View.Sound!;
        sound.Ending = () =>
        {
            ends.Set();
            on.Wait(TimeSpan.FromSeconds(20));
        };
        try
        {
            WpfThread.PumpUntil(() => rig.Output.Listen(0.02) >= 0 && ends.IsSet, leastMs: 0);
            TrackerStudioRig.Wait(rig.View.PlaySongAsync());
        }
        finally
        {
            sound.Ending = null;
            on.Set();
        }

        Assert.True(Loud(rig, 20));
        WpfThread.PumpUntil(() => true, leastMs: 100);
        Assert.True(rig.View.Playing);
        Assert.NotNull(rig.View.Grid.Playing);
        rig.View.Stop();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_start_that_is_not_ready_yet_is_given_up_by_Stop_and_by_a_newer_start(bool newer) => TrackerStudioRig.File("two", rig =>
    {
        TrackerStudioRig.Wait(rig.View.PlayRowAsync());
        rig.View.Stop();
        _ = rig.Output.Listen(0.1);   // what was made ahead of the Stop
        rig.View.Controller.Set(g => g.GoTo(rig.Module, 1, 0));
        using ManualResetEventSlim ready = new(), on = new();
        TrackerSound sound = rig.View.Sound!;
        sound.Ready = () =>
        {
            ready.Set();
            on.Wait(TimeSpan.FromSeconds(20));
        };
        Task late;
        try
        {
            late = rig.View.PlayHereAsync();
            WpfThread.PumpUntil(() => ready.IsSet, leastMs: 0);
            sound.Ready = null;
            if (newer) TrackerStudioRig.Wait(rig.View.PlaySongAsync());
            else rig.View.Stop();
        }
        finally
        {
            sound.Ready = null;
            on.Set();
        }

        WpfThread.PumpUntil(() => late.IsCompleted, leastMs: 0);
        float peak = rig.Output.Listen(0.2);
        Assert.Equal(newer, rig.View.Playing);
        if (newer) Assert.InRange(sound.Heard, 0, 22_050);   // the song from its start, not from the second order
        else Assert.True(peak < 0.001f, $"It still sounds: {peak}");
        rig.View.Stop();
    });

    [Fact]
    public void The_sound_does_not_wait_for_the_list_of_rows_and_a_song_is_walked_once() => TrackerStudioRig.File("two", rig =>
    {
        Ample.Audio.Tracker.TrackerLoaded loaded = rig.View.Controller.Document!.Load.Loaded!;
        TrackerMusicMaker maker = new(rig.Root, 44_100);
        TrackerMusic song = maker.Song(loaded, null, 0, null, CancellationToken.None);
        Assert.Empty(song.Rows);   // what is played first does not have them yet
        using CancellationTokenSource gone = new();
        gone.Cancel();
        Assert.Throws<OperationCanceledException>(() => song.When.Fill(song.Plan, gone.Token));
        Assert.Empty(song.Rows);
        song.When.Fill(song.Plan, CancellationToken.None);
        Assert.Equal(TrackerTimeline.Rows(song.Plan, CancellationToken.None), song.Rows);
        TrackerMusic again = maker.Song(loaded, null, 0, null, CancellationToken.None);
        Assert.Same(song.Rows, again.Rows);

        TrackerStudioRig.Wait(rig.View.PlaySongAsync());
        _ = rig.Output.Listen(0.3);
        WpfThread.PumpUntil(() => rig.View.Grid.Playing is not null, leastMs: 0);   // the row is shown when the list is there
        rig.View.Stop();
    });

    private static bool Loud(TrackerStudioRig rig, int tries)
    {
        for (int i = 0; i < tries; i++) if (rig.Output.Listen(0.05) > 0.01f) return true;
        return false;
    }
}
