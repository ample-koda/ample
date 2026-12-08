using System.IO;
using Ample.Stairway.Performance;
using NAudio.Wave;

namespace Ample.Stairway.Tests;

/// <summary>PF12 to PF14: the jog scratch, the MIDI map with learn and lights, the controller messages, and the recording of a DJ set with its log.</summary>
public sealed class PerformanceDjTests
{
    private static int[] Ramp(int frames, int start = 0) => [.. Enumerable.Range(0, frames).SelectMany(i => new[] { start + i, -(start + i) })];

    [Fact]
    public void A_control_is_tied_to_one_target_and_a_target_to_one_control_and_the_map_is_stored_and_pruned()
    {
        MidiMap map = MidiMap.Empty;
        MidiMessage c36 = new(MidiKind.Note, 0, 36, 100), c37 = new(MidiKind.Note, 0, 37, 100);
        map = map.Bind(c36, MidiTargets.Pad("Drums", "kick")).Bind(c37, MidiTargets.StopAll);
        Assert.Equal(2, map.Bindings.Count);
        map = map.Bind(c37, MidiTargets.Pad("Drums", "kick"));   // the control moves to the pad; the pad leaves its old control; stop-all has none
        Assert.Single(map.Bindings);
        Assert.Equal(37, map.Bindings[0].Number);
        Assert.Same(map, map.Bind(c36, "nonsense"));             // not a target: nothing changes
        Assert.Same(map, map.Bind(new MidiMessage(MidiKind.Note, 16, 1, 1), MidiTargets.Quantize));   // channel out of range
        Assert.Equal(MidiTargets.Pad("Drums", "kick"), map.Find(new MidiMessage(MidiKind.Note, 0, 37, 0))!.Target);   // a note off finds the same control

        MidiMap back = MidiMap.Parse(map.ToJson());
        Assert.Equal(map.Bindings, back.Bindings);
        Assert.Empty(MidiMap.Parse(null).Bindings);
        const string Bad = "{\"bindings\":[{\"kind\":\"bad\",\"channel\":0,\"number\":1,\"target\":\"stop-all\"},"
            + "{\"kind\":\"note\",\"channel\":99,\"number\":1,\"target\":\"stop-all\"}]}";
        Assert.Empty(MidiMap.Parse(System.Text.Json.Nodes.JsonNode.Parse(Bad)).Bindings);

        PerformanceLayout layout = PerformanceLayout.Empty.AddLane("Drums").Layout!.AddClip("Drums", "kick", "Kick").Layout!;
        Assert.Single(map.Pruned(layout).Bindings);
        Assert.Empty(map.Pruned(PerformanceLayout.Empty).Bindings);   // the pad is gone: its binding goes with it
        Assert.Equal(("Drums", "kick"), MidiTargets.PadOf(MidiTargets.Pad("Drums", "kick")));
        Assert.Null(MidiTargets.PadOf("pad/onlylane"));
        Assert.Equal("scene-2", MidiTargets.SceneOf(MidiTargets.Scene("scene-2")));
    }

    [Fact]
    public void Learn_ties_the_next_control_that_fits_the_target_and_ignores_a_key_that_is_let_go()
    {
        MidiLearn learn = new();
        Assert.False(learn.TryLearn(new MidiMessage(MidiKind.Note, 0, 1, 100), out _));   // nothing waits
        Assert.False(learn.Arm("bogus"));
        Assert.True(learn.Arm(MidiTargets.Pad("A", "x")));
        Assert.False(learn.TryLearn(new MidiMessage(MidiKind.Note, 0, 1, 0), out _));     // a note off is not it
        Assert.True(learn.Waiting);
        Assert.True(learn.TryLearn(new MidiMessage(MidiKind.Note, 0, 1, 90), out string learned));
        Assert.Equal(MidiTargets.Pad("A", "x"), learned);
        Assert.False(learn.Waiting);

        Assert.True(learn.Arm(MidiTargets.Crossfader));
        Assert.False(learn.TryLearn(new MidiMessage(MidiKind.Note, 0, 5, 100), out _));    // a fader needs a controller change
        Assert.True(learn.TryLearn(new MidiMessage(MidiKind.Cc, 0, 7, 12), out _));
        learn.Arm(MidiTargets.StopAll);
        learn.Cancel();
        Assert.False(learn.Waiting);
    }

    [Fact]
    public void Messages_are_decoded_and_encoded_and_the_lights_only_send_what_changed()
    {
        Assert.Equal(new MidiMessage(MidiKind.Note, 2, 36, 100), ControllerDevice.Decode(0x90 | 2 | (36 << 8) | (100 << 16)));
        Assert.Equal(new MidiMessage(MidiKind.Note, 0, 36, 0), ControllerDevice.Decode(0x90 | (36 << 8)));        // a note on with velocity 0 is off
        Assert.Equal(new MidiMessage(MidiKind.Note, 0, 36, 0), ControllerDevice.Decode(0x80 | (36 << 8) | (64 << 16)));
        Assert.Equal(new MidiMessage(MidiKind.Cc, 1, 7, 99), ControllerDevice.Decode(0xB1 | (7 << 8) | (99 << 16)));
        Assert.Null(ControllerDevice.Decode(0xE0));   // a pitch bend is not ours
        MidiMessage light = new(MidiKind.Note, 3, 40, 127);
        Assert.Equal(light, ControllerDevice.Decode(ControllerDevice.Encode(light)));

        MidiBinding binding = new(MidiKind.Note, 0, 36, MidiTargets.Pad("A", "x"));
        MidiLeds leds = new();
        Assert.Equal(127, Assert.Single(leds.Diff([(binding, PadKind.Playing)])).Value);
        Assert.Empty(leds.Diff([(binding, PadKind.Playing)]));                                  // unchanged: nothing is sent
        Assert.Equal(64, Assert.Single(leds.Diff([(binding, PadKind.Queued)])).Value);
        Assert.Equal(0, Assert.Single(leds.Diff([(binding, PadKind.Idle)])).Value);
        leds.Reset();
        Assert.Single(leds.Diff([(binding, PadKind.Idle)]));                                    // after a reset every light is sent again
        Assert.Empty(leds.Diff([(new MidiBinding(MidiKind.Cc, 0, 7, MidiTargets.Crossfader), PadKind.Playing)]));   // a knob has no light
    }

    [Fact]
    public void A_dj_set_becomes_a_song_with_one_audio_block_and_the_set_list_as_comments()
    {
        DjSetLog log = new();
        log.Note(0, "recording starts: song.amplet");
        log.Note(83.4, "scene Drop {x}\nsecond line");
        log.Note(130, "Merge by lanes from A to B on bar 25");
        log.Note(5, "   ");   // empty: left out
        string song = log.SongText("DJ set 2026-11-27 21-30", 128, 4, "captures/dj-set-20261127-213000.wav", 150);
        Assert.StartsWith("composition \"DJ set 2026-11-27 21-30\" { ample 2  tempo 128  master-seed 1 }", song, StringComparison.Ordinal);
        Assert.Contains("#   0:00  recording starts: song.amplet", song, StringComparison.Ordinal);
        Assert.Contains("#   1:23  scene Drop (x) second line", song, StringComparison.Ordinal);   // braces and line breaks cannot break the song
        Assert.Contains("import-audio dj-set at 1 for 80 {\n  file captures/dj-set-20261127-213000.wav\n}", song, StringComparison.Ordinal);   // 150 s at 1.875 s a bar: 80 bars
        Assert.Contains("master master {\n  from dj-set.audio -> audio\n}", song, StringComparison.Ordinal);
        Assert.Equal("2:05", DjSetLog.Clock(125));
        Assert.Equal(3, log.Lines.Count);

        string odd = new DjSetLog().SongText("a\"b{c}", 0, 4, "my captures/x y.wav", 1);
        Assert.Contains("composition \"abc\"", odd, StringComparison.Ordinal);
        Assert.Contains("file \"my captures/x y.wav\"", odd, StringComparison.Ordinal);
    }

    [Fact]
    public void The_master_recorder_writes_the_samples_to_a_wav_and_drops_and_counts_when_the_writer_falls_behind()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-rec-" + Guid.NewGuid().ToString("N"));
        try
        {
            string path = Path.Combine(folder, "x.wav");
            MasterRecorder? recorder = MasterRecorder.Start(path, 8000, 2);
            Assert.NotNull(recorder);
            float[] block = [.. Enumerable.Range(0, 800).Select(i => i / 800f)];
            for (int i = 0; i < 20; i++) recorder!.Write(block);
            (long frames, long dropped) = recorder!.Stop();
            Assert.Equal(0, dropped);
            Assert.Equal(20 * 400, frames);
            using WaveFileReader reader = new(path);
            Assert.Equal(8000, reader.WaveFormat.SampleRate);
            Assert.Equal(2, reader.WaveFormat.Channels);
            Assert.Equal(20 * 400, reader.SampleCount);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_take_that_lands_makes_the_waiting_clips_again_for_every_set_that_attached()
    {
        // the second song of a DJ change made no sound: its set never made its waiting clips again when their takes landed
        PerformanceLayout layout = PerformanceLayout.Empty.AddLane("A").Layout!;
        PerformanceSet cued = new(layout, new Ample.Audio.Streaming.StreamTiming(1, 96000, 48000, 48000, 4), null);
        cued.OnLanded("x");
        Assert.Equal(0, cued.RemakeRequests);   // nobody attached: nothing is made again (the bug)

        int posted = 0;
        cued.AttachRemake(action =>
        {
            posted++;
            action();
        });
        cued.OnLanded("x");
        Assert.Equal(1, posted);
        Assert.Equal(1, cued.RemakeRequests);
        cued.Dispose();
    }

    [Fact]
    public void A_cued_song_without_scenes_comes_in_with_the_first_clip_of_every_lane()
    {
        // the second song of a DJ change was silent: a song that places no blocks on bars has no scenes, so nothing was launched
        PerformanceLayout bare = PerformanceLayout.Empty.AddLane("Drums").Layout!.AddClip("Drums", "k", "K").Layout!.AddClip("Drums", "k2", "K2").Layout!
            .AddLane("Bass").Layout!.AddClip("Bass", "b", "B").Layout!.AddLane("Empty").Layout!;
        IReadOnlyList<SceneEntry> entries = DeckPresets.OpeningEntries(bare);
        Assert.Equal([("Drums", "k"), ("Bass", "b")], entries.Select(e => (e.Lane, e.Clip!)));
        Assert.All(entries, e => Assert.Equal(SceneIntent.Start, e.Intent));

        PerformanceLayout withScene = bare.AddScene("Intro").Layout!.WithSceneEntry("scene-1", "Drums", SceneIntent.Start, "k2");
        Assert.Equal([("Drums", "k2")], DeckPresets.OpeningEntries(withScene).Select(e => (e.Lane, e.Clip!)));   // a song with scenes opens with its first scene
        Assert.Empty(DeckPresets.OpeningEntries(PerformanceLayout.Empty));
    }
}
