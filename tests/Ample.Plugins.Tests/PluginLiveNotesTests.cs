using System.Text.Json.Nodes;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// Notes played on a live plugin instrument (B8): the latency of a played note is measured and the notes are kept as a clip while recording is on.
/// Each test fails on main: <c>LiveNoteLog</c> and <c>NoteLatencyFrames</c> do not exist there (the notes themselves already reached the plugin through
/// <c>NoteOn</c>, which is a regression check in the first test).
/// </summary>
public sealed class PluginLiveNotesTests
{
    private const long Length = 1 << 22;

    private static void WaitFor(Func<bool> done) => Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20)), "the plugin thread did not get there");

    [Fact]
    public void A_played_note_reaches_the_plugin_next_to_the_songs_notes_and_its_latency_is_how_far_ahead_of_the_clock_its_block_lay()
    {
        FakePluginBlocks fake = new(false);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => fake, [], Length, timeline: new PluginTimeline(120, 4, 22050, 0));
        WaitFor(() => fake.Calls.Count >= 2);

        twin.NoteOn(64, 90);

        WaitFor(() => fake.Calls.Any(c => c.Events.OfType<JsonObject>().Any(e => (string?)e["type"] == "on" && (int)e["note"]! == 64)));
        (int frames, JsonArray events) = fake.Calls.First(c => c.Events.OfType<JsonObject>().Any(e => (string?)e["type"] == "on"));
        long blockStart = (long)events.OfType<JsonObject>().Single(e => (string?)e["type"] == "transport")["frame"]!;
        Assert.True(frames > 0);
        Assert.Equal(blockStart, twin.NoteLatencyFrames);   // the clock is at 0 and the fake has no latency: the block starts that far ahead of what is heard
        Assert.True(twin.NoteLatencyFrames > 0);
    }

    [Fact]
    public void Notes_are_kept_as_a_clip_only_while_recording_is_on()
    {
        FakePluginBlocks fake = new(false);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => fake, [], Length);
        twin.NoteOn(60, 100);
        twin.NoteOff(60);
        Assert.Empty(twin.LiveLog.Clip(1000));

        twin.LiveLog.Recording = true;
        twin.NoteOn(62, 80);
        twin.NoteOff(62);

        Assert.Single(twin.LiveLog.Clip(1000));
    }

    [Fact]
    public void The_clip_pairs_each_key_down_with_its_key_up_and_closes_a_held_key_at_the_end()
    {
        LiveNoteLog log = new() { Recording = true };
        log.Add(100, true, 60, 90);
        log.Add(150, true, 64, 70);
        log.Add(400, false, 60, 0);
        log.Add(500, true, 64, 75);   // pressed again before it was released: the first press ends there
        log.Add(900, false, 64, 0);
        log.Add(950, true, 67, 100);   // still down at the end

        List<(long Start, long Length, int Pitch, int Velocity)> clip = log.Clip(1000);

        Assert.Equal(
            [(100L, 300L, 60, 90), (150L, 350L, 64, 70), (500L, 400L, 64, 75), (950L, 50L, 67, 100)],
            clip);
        log.Clear();
        Assert.Empty(log.Clip(1000));
    }

    // Pins (new on this branch, nothing like it on main): the clip as the text of a notes parameter.
    [Fact]
    public void The_clip_text_gives_bar_beat_length_pitch_and_velocity_from_the_bar_start()
    {
        LiveNoteLog log = new() { Recording = true };
        log.Add(1250, true, 60, 90);
        log.Add(1750, false, 60, 0);

        Assert.Equal("2:1:2:60:90", log.ClipText(1000, 4.0, 5000));
        Assert.Equal(string.Empty, new LiveNoteLog { Recording = true }.ClipText(1000, 4.0, 5000));
    }

    [Fact]
    public void A_note_over_a_bar_line_is_cut_at_it_and_the_pieces_are_tied()
    {
        LiveNoteLog log = new() { Recording = true };
        log.Add(800, true, 60, 90);
        log.Add(1200, false, 60, 0);
        log.Add(2100, true, 64, 70);   // not tied to the note before

        Assert.Equal("1:3.2:0.8:60:90;tie=0 2:0:0.8:60:90;tie=0 3:0.4:3.6:64:70", log.ClipText(1000, 4.0, 3000));
    }

    [Fact]
    public void A_clip_text_follows_the_meter_of_the_song()
    {
        LiveNoteLog log = new() { Recording = true };
        log.Add(500, true, 60, 100);
        log.Add(1000, false, 60, 0);

        Assert.Equal("1:1.5:1.5:60:100", log.ClipText(1000, 3.0, 2000));
    }

    [Fact]
    public void The_twin_switches_recording_on_and_off_and_a_new_take_forgets_the_old_one()
    {
        FakePluginBlocks fake = new(false);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => fake, [], Length);

        twin.RecordLiveNotes(true);
        twin.NoteOn(60, 100);
        twin.NoteOff(60);
        twin.RecordLiveNotes(false);
        twin.NoteOn(62, 100);   // not kept: recording is off
        twin.NoteOff(62);
        Assert.Single(twin.LiveLog.Clip(1000));
        Assert.NotEqual(string.Empty, twin.LiveClipText(1000, 4.0));

        twin.RecordLiveNotes(true);
        Assert.Empty(twin.LiveLog.Clip(1000));
        Assert.Equal(string.Empty, twin.LiveClipText(1000, 4.0));
    }
}
