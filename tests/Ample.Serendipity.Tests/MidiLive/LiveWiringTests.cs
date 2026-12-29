using System.Diagnostics;
using System.IO;
using Ample.Audio.Live;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.Wave;
using static Ample.Serendipity.Tests.PortsFakes;

namespace Ample.Serendipity.Tests;

/// <summary>M25: the parts together, as the window ties them: the keyboard, the ports, the router, the sounds and the recorder. No device, no window is shown.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class LiveWiringTests
{
    private const string Keys = "Keys";

    // one key on the screen or on a MIDI keyboard, through a router with a sound and a recorder
    private static (List<string> Sound, List<string> Take, int OwnSounds) OneNote(bool onScreen, bool fuse)
    {
        Sound sound = new();
        HeardTake take = new();
        Chain chain = new() { Playing = fuse };
        InputRouter router = new(chain, take);
        router.SetSounds(sound, "lead", null, null);
        int own = 0;
        if (onScreen)
        {
            WpfThread.Run(() =>
            {
                KeyboardPanel window = new(new KeyboardHost(() => null)
                {
                    Router = m => router.Hear(m),
                    OwnSound = (_, _) =>
                    {
                        own++;
                        return Task.CompletedTask;
                    },
                });
                window.NoteOn(60, 100);
                window.NoteOff(60);
                window.Closed();
            });
        }
        else
        {
            Backend machine = new();
            machine.In.Add(Keys);
            using MidiPorts ports = new(machine, watched: false);
            ports.Received += m => router.Hear(m);
            using IDisposable open = ports.Open();
            machine.Live(Keys).Send(0x90, 60, 100);
            machine.Live(Keys).Send(0x80, 60);
        }

        return ([.. sound.Heard.Concat(chain.Heard.Where(h => h.StartsWith("on", StringComparison.Ordinal)).Select(h => "fuse " + h))], [.. take.Lines], own);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_Fuse_a_screen_key_and_a_MIDI_key_give_one_sound_on_the_same_instrument_and_the_same_take(bool onScreen)
    {
        (List<string> sound, List<string> take, int own) = OneNote(onScreen, fuse: false);
        Assert.Equal(["on 1 60 100", "off 1 60"], sound);
        Assert.Equal(["NoteOn 60 100 Melody lead", "NoteOff 60 0 Melody lead"], take);
        Assert.Equal(0, own);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_Fuse_the_chain_plays_the_note_and_the_live_instrument_does_not(bool onScreen)
    {
        (List<string> sound, List<string> take, int own) = OneNote(onScreen, fuse: true);
        Assert.Equal(["fuse on 60 100"], sound);
        Assert.Equal(2, take.Count);
        Assert.Equal(0, own);
    }

    [Fact]
    public void While_the_Fuse_chain_plays_the_chosen_block_plays_the_note_and_the_chain_only_keeps_it()
    {
        FuseChainHost? was = FuseChainHost.Shared;
        try
        {
            FuseChainHost host = new(() => null, () => { });
            FuseChainHost.Shared = host;
            host.StartRecording();
            Sound lead = new();
            InputRouter router = new(new StudioChain());
            router.SetSounds(lead, "lead", null, null);
            router.Hear(Of(Keys, 0x90, 60, 100));
            router.Hear(Of(Keys, 0x80, 60));
            Assert.Equal(["on 1 60 100", "off 1 60"], lead.Heard);
            FuseRecording kept = (FuseRecording)typeof(FuseChainHost)
                .GetField("recording", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(host)!;
            ToolNote note = Assert.Single(kept.Notes(24_000, 48_000));
            Assert.Equal((60, 100), (note.Pitch, note.Velocity));
        }
        finally
        {
            FuseChainHost.Shared = was;
        }
    }

    [Fact]
    public async Task A_pad_and_a_key_played_together_are_kept_as_two_clips()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-wiring-" + Guid.NewGuid().ToString("N")[..8]);
        const string text = "composition \"k\" { ample 3  tempo 120  master-seed 1 }\n\nmidi-clip line {\n  notes 1:0:1:50:90\n}\n";
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "take.amplet"), text);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                KeyboardHost host = new(() => doc);
                KeyboardPanel window = new(host);
                Sound bass = new(), kit = new();
                InputRouter router = new(null, window.Takes);
                router.SetSounds(bass, null, kit, null);
                host.Router = m => router.Hear(m);
                router.Hear(Of(Keys, 0x90, 40, 100, Stopwatch.GetTimestamp()));
                router.Hear(Of(Keys, 0x99, 36, 100, Stopwatch.GetTimestamp()));
                router.Hear(Of(Keys, 0x89, 36, 0, Stopwatch.GetTimestamp()));
                router.Hear(Of(Keys, 0x80, 40, 0, Stopwatch.GetTimestamp()));
                Assert.Equal(["on 1 40 100", "off 1 40"], bass.Heard);
                Assert.Equal(["on 10 36 100", "off 10 36"], kit.Heard);
                Assert.True(window.KeepPlayed());
                Assert.NotEqual(string.Empty, window.KeepReviewed());
                Assert.Contains("midi-clip played-notes", doc.Text, StringComparison.Ordinal);
                Assert.Contains("midi-clip drums-notes", doc.Text, StringComparison.Ordinal);
                window.Closed();
                doc.Close();
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    [Fact]
    public async Task A_slow_answer_for_the_block_before_does_not_replace_the_sound_of_the_block_of_now()
    {
        InputRouter router = new();
        Dictionary<string, TaskCompletionSource<ILiveInstrument?>> answers = new() { ["old"] = new(), ["new"] = new() };
        Sound old = new(), now = new();
        LiveSoundFollower follower = new(
            router, (target, _, block, _) => target == LiveTarget.Melody ? answers[block!].Task : Task.FromResult<ILiveInstrument?>(null), () => { });
        Task first = follower.UseAsync(true, null, "old", null, 0), second = follower.UseAsync(true, null, "new", null, 0);
        answers["new"].SetResult(now);
        await second;
        answers["old"].SetResult(old);
        await first;
        router.Hear(Of(Keys, 0x90, 60, 100));
        Assert.DoesNotContain(old.Heard, h => h.StartsWith("on", StringComparison.Ordinal));
        Assert.Equal(["on 1 60 100"], now.Heard);
    }

    [Fact]
    public async Task A_sound_that_is_ready_after_everybody_stopped_playing_does_not_come_in()
    {
        InputRouter router = new();
        TaskCompletionSource<ILiveInstrument?> answer = new();
        int stops = 0;
        LiveSoundFollower follower = new(router, (_, _, _, _) => answer.Task, () => stops++);
        await follower.UseAsync(false, null, null, null, 0);
        Assert.Equal(0, stops);   // nothing was open
        Task late = follower.UseAsync(true, null, null, null, 0);
        await follower.UseAsync(false, null, null, null, 0);
        Assert.Equal(1, stops);
        Sound sound = new();
        answer.SetResult(sound);
        await late;
        Assert.False(router.Hear(Of(LivePorts.Screen, 0x90, 60, 100)));
        Assert.Empty(sound.Heard);
    }

    [Fact]
    public async Task With_MIDI_in_off_and_the_keyboard_closed_the_live_output_is_given_back()
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        AmpleDocument song = Song("bass low {\n}\n\ndrums beat {\n  pattern \"kick:x...\"\n}\n");
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        output.AttachForTests(new AudioMix(48000, 2));
        using LiveInstruments live = new(output, spec);
        InputRouter router = new();
        LiveSoundFollower follower = new(router, (target, _, block, own) => Task.FromResult(live.ForSong(target, song, spec, string.Empty, block, own)), live.Stop);
        await follower.UseAsync(true, null, "low", "beat", 0);
        Assert.True(output.IsLive);
        Assert.Equal(("low", "beat"), (live.SoundOf(LiveTarget.Melody), live.SoundOf(LiveTarget.Drums)));
        router.Hear(Of(LivePorts.Screen, 0x90, 40, 100));
        await follower.UseAsync(false, null, "low", "beat", 0);
        Assert.False(output.IsLive);
        Assert.Equal(0, output.SampleRate);   // closed: nothing keeps the PC awake
        Assert.Equal(0, router.Sounding);
    }

    [Fact]
    public void A_note_played_along_with_the_song_loses_the_latency_exactly_once()
    {
        // the song has an output of its own with 40 ms, the live output has 10 ms; the player stands at 2 s when the clock is 0
        long now = 0;
        bool playing = true;
        WindowTransport transport = new(new TransportHooks
        {
            Playing = () => playing,
            Loaded = () => playing,
            Recording = () => false,
            Tempo = () => 120,
            Seconds = () => 2 + (now / 1000.0),
            Latency = () => 0.040,
            Play = () => { },
            Stop = () => { },
            Record = () => { },
            SeekSeconds = _ => { },
        });
        TakeSession session = new(() => now, 1000) { Meter = () => (120, 4), OutputLatencyMs = () => 10, Transport = new TakeTransport(transport, () => 0.010) };
        session.Start();
        for (; now <= 2000; now += 100)
        {
            if (now == 1000) session.Hear(new RoutedMidi(new LiveMidiMessage(Keys, LiveMidiKind.NoteOn, 1, 60, 100, 1000), LiveTarget.Melody, null));
            if (now == 1500) session.Hear(new RoutedMidi(new LiveMidiMessage(Keys, LiveMidiKind.NoteOff, 1, 60, 0, 1500), LiveTarget.Melody, null));
            session.Pump();
        }

        session.Stop();
        TakeNote note = session.Pending!.Parts.Single().Notes.Single();
        Assert.Equal(5.92, note.Start, 6);   // at 1 s the player was at 3 s and 2.96 s was heard: 2.96 * 2 beats
        Assert.Equal(1, note.Length, 6);
        Assert.Equal(7.94, new TakeTransport(transport, () => 0.010).PositionBeats - ((now - 2000) / 500.0), 6);   // 4 s - 40 ms + 10 ms
        playing = false;
    }

    [Fact]
    public void The_strokes_of_a_roll_reach_the_take_as_notes_of_the_pad_that_is_down()
    {
        HeardTake take = new();
        InputRouter router = new(null, take);
        router.SetOptions(new RouterOptions { Pads = new Dictionary<int, int> { [40] = 38 } });
        router.SetSounds(null, null, new Sound(), "beat");
        router.Restruck(LiveTarget.Drums, 10, 38, 80, 5);
        Assert.Empty(take.Heard);   // no pad is down
        router.Hear(Of(Keys, 0x99, 40, 100));
        router.Restruck(LiveTarget.Drums, 10, 38, 80, 50);
        router.Restruck(LiveTarget.Drums, 10, 36, 80, 60);   // another drum
        router.Hear(Of(Keys, 0x89, 40, 0, 70));
        router.Restruck(LiveTarget.Drums, 10, 38, 80, 80);   // it was on its way when the pad went up
        Assert.Equal(["NoteOn 38 100 Drums beat", "NoteOn 38 80 Drums beat", "NoteOff 38 0 Drums beat"], take.Lines);
        Assert.Equal((Keys, 10, 50), (take.Heard[1].Message.Port, take.Heard[1].Message.Channel, take.Heard[1].Message.Ticks));
    }

    [Fact]
    public void A_live_kit_that_rolls_tells_its_strokes_to_the_router()
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        AmpleDocument song = Song("drums beat {\n  pattern \"kick:x...\"\n}\n");
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        IWaveProvider device = output.AttachForTests(new AudioMix(48000, 2));
        using LiveInstruments live = new(output, spec);
        live.UseTempo(120);   // a sixteenth is 125 ms
        live.UsePressure(LivePressure.Sound, LivePressure.Roll);
        HeardTake take = new();
        InputRouter router = new(null, take);
        live.Struck += router.Restruck;
        router.SetSounds(null, null, live.ForSong(LiveTarget.Drums, song, spec, string.Empty, "beat", 0), "beat");
        router.Hear(Of(Keys, 0x99, 36, 100, Stopwatch.GetTimestamp()));
        router.Hear(Of(Keys, 0xA9, 36, 90, Stopwatch.GetTimestamp()));
        byte[] buffer = new byte[480 * 2 * 4];
        for (int i = 0; i < 32; i++) device.Read(buffer, 0, buffer.Length);   // 320 ms: strokes at 125 and 250 ms
        Assert.Equal(["NoteOn 36 100 Drums beat", "NoteOn 36 90 Drums beat", "NoteOn 36 90 Drums beat"], take.Lines.Where(l => l.StartsWith("NoteOn", StringComparison.Ordinal)));
    }
}
