using System.Diagnostics;
using System.Text.Json.Nodes;
using Ample.Audio.Live;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>M25, "Plugins on the keys": one running plugin plays the song and the keys (Shared), or the keys have a copy (Own copy).</summary>
public sealed class PluginSharedKeysTests : IDisposable
{
    private const int Rate = 44100;
    private readonly string project = Path.Combine(Path.GetTempPath(), "ample-shared-" + Guid.NewGuid().ToString("N"));
    private readonly List<Synth> started = [];

    /// <summary>A plugin that counts its notes: a sample is the sum of 0.1 for each pitch it holds, or of the last one only when it plays one note at a time.</summary>
    private sealed class Synth(bool mono = false) : IPluginEffectBlocks
    {
        private readonly List<int> held = [];
        private readonly List<string> heard = [];

        public int Latency => 0;

        public int Tail => 0;

        public bool SharedEditor => false;

        public IReadOnlyList<float[]> LastAux => [];

        public int Resets { get; private set; }

        public IReadOnlyList<string> Heard
        {
            get
            {
                lock (heard) return [.. heard];
            }
        }

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => ProcessAsync(frames, events, null, null, cancellationToken);

        public Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
        {
            float[] made = new float[frames * 2];
            List<JsonObject> all = [.. events.OfType<JsonObject>()];
            for (int i = 0, next = 0; i < frames; i++)
            {
                for (; next < all.Count && ((int?)all[next]["at"] ?? 0) <= i; next++) Take(all[next]);
                float level = held.Count == 0 ? 0 : mono ? held[^1] / 1000f : held.Distinct().Sum(p => p / 1000f);
                made[i * 2] = made[(i * 2) + 1] = level;
            }

            return Task.FromResult(made);
        }

        public Task ResetAsync(CancellationToken cancellationToken)
        {
            held.Clear();
            Resets++;
            return Task.CompletedTask;
        }

        public void Dispose()
        {
        }

        // MIDI as a VST2 plugin gets it: an off ends the pitch, whoever plays it
        private void Take(JsonObject e)
        {
            string type = (string?)e["type"] ?? string.Empty;
            int note = (int?)e["note"] ?? 0;
            if (type == "on")
            {
                if (mono) held.Clear();   // the new note cuts the one before it
                held.Add(note);
            }
            else if (type == "off")
            {
                held.RemoveAll(p => p == note);
            }

            lock (heard) heard.Add(type is "on" or "off" ? type + note : type + (type == "cc" ? note : string.Empty));
        }
    }

    public void Dispose() => PluginLiveSessions.Forget(project);

    private PluginLiveSession Session(bool mono = false) => PluginLiveSessions.For(project).Acquire(
        new PluginSessionKey(project, "lead", "vendor.synth", "1.0", "out:2"),
        () =>
        {
            Synth made = new(mono);
            lock (started) started.Add(made);
            return made;
        });

    private int Instances
    {
        get
        {
            lock (started) return started.Count;
        }
    }

    // Failed before: a plugin was asked for blocks only while a key sounded, so what was played in its own window was never heard.
    [Fact]
    public async Task An_open_window_gets_blocks_without_a_key_and_that_alone_does_not_count_as_playing()
    {
        PluginLiveSession session = Session();
        Assert.Null(await session.KeysBlockAsync(64, CancellationToken.None));
        session.Notes.Window = true;
        Assert.Equal(128, (await session.KeysBlockAsync(64, CancellationToken.None))!.Length);
        Assert.False(session.Notes.Used);   // its process ends with the window
        session.Notes.Window = false;
        Assert.Null(await session.KeysBlockAsync(64, CancellationToken.None));
    }

    [Fact]
    public void One_asks_for_the_blocks_and_the_keys_go_before_the_window()
    {
        PluginNotes notes = new();
        object window = new(), keys = new(), other = new();
        Assert.True(notes.Speaks(window, true));
        Assert.True(notes.Speaks(keys, false));
        Assert.False(notes.Speaks(window, true));
        Assert.False(notes.Speaks(other, false));
        notes.Leaves(window);   // not the one that has it
        Assert.False(notes.Speaks(window, true));
        notes.Leaves(keys);
        Assert.True(notes.Speaks(window, true));
    }

    // the notes of one plugin with a clock of the test: a tick is a frame
    private static (PluginNotes Notes, long[] Now) Notes()
    {
        long[] now = [1000];
        PluginNotes notes = new(Rate) { Rate = Rate, Clock = () => now[0] };
        return (notes, now);
    }

    private static KeyStep On(int note, long ticks) => new(KeyAct.On, note, 100, 0, ticks);

    private static KeyStep Off(int note, long ticks) => new(KeyAct.Off, note, 0, 0, ticks);

    private static JsonArray Song(params (int At, string Type, int Note)[] events) =>
        [.. events.Select(e => (JsonNode)new JsonObject { ["at"] = e.At, ["type"] = e.Type, ["note"] = e.Note })];

    private static string[] Said(JsonArray events) => [.. events.OfType<JsonObject>().Select(e => $"{(int)e["at"]!} {(string)e["type"]!} {(int?)e["note"]}".TrimEnd())];

    [Fact]
    public void The_same_pitch_ends_when_the_last_of_the_two_lets_go()
    {
        (PluginNotes notes, _) = Notes();
        // the song first, the key lets go first
        Assert.Equal(["0 on 60"], Said(notes.Merge(Song((0, "on", 60)), PluginDriver.Song, 128)));
        notes.Play(On(60, 1000));
        Assert.Equal(["0 on 60"], Said(notes.Merge([], PluginDriver.Song, 128)));
        notes.Play(Off(60, 1010));
        Assert.Empty(notes.Merge([], PluginDriver.Song, 128));   // the note of the song is not cut
        Assert.Equal(["5 off 60", "5 off 60"], Said(notes.Merge(Song((5, "off", 60)), PluginDriver.Song, 128)));   // and both ends come: some plugins count them
        // the key is still down when the song lets go
        notes.Merge(Song((0, "on", 60)), PluginDriver.Song, 128);
        notes.Play(On(60, 1000));
        notes.Merge([], PluginDriver.Song, 128);
        Assert.Empty(notes.Merge(Song((3, "off", 60)), PluginDriver.Song, 128));
        notes.Play(Off(60, 1000));
        Assert.Equal(2, notes.Merge([], PluginDriver.Song, 128).Count);
        Assert.Equal(0, notes.Held);
    }

    [Fact]
    public void Keys_keep_their_distance_and_an_uneven_block_does_not_crowd_them()
    {
        (PluginNotes notes, long[] now) = Notes();
        notes.Merge([], PluginDriver.Song, 128);
        notes.Play(On(60, 1000));
        notes.Play(On(64, 1050));
        notes.Play(On(67, 1200));
        now[0] = 1200;
        Assert.Equal(["0 on 60", "50 on 64"], Said(notes.Merge([], PluginDriver.Song, 128)));
        Assert.Equal(["72 on 67"], Said(notes.Merge([], PluginDriver.Song, 128)));   // 200 after the first: 128 and 72
    }

    [Fact]
    public void Without_a_key_the_events_of_the_song_are_the_same_objects()
    {
        (PluginNotes notes, _) = Notes();
        JsonArray events = Song((0, "on", 60), (7, "off", 60));
        JsonNode?[] before = [.. events];
        Assert.Same(events, notes.Merge(events, PluginDriver.Song, 128));
        Assert.Equal(before, events);
        Assert.False(notes.KeysNeed);
    }

    [Fact]
    public void When_the_song_pauses_its_notes_end_and_the_keys_play_on()
    {
        (PluginNotes notes, long[] now) = Notes();
        Assert.False(notes.SongIn());
        notes.Merge(Song((0, "on", 60), (0, "on", 64), (0, "cc", 64)), PluginDriver.Song, 128);
        notes.Play(On(60, 1000));
        notes.Merge([], PluginDriver.Song, 128);
        Assert.True(notes.InSong);
        now[0] += Rate;   // the song asked for nothing for a second
        Assert.False(notes.InSong);
        Assert.True(notes.KeysWant());
        Assert.Equal(["0 off 64"], Said(notes.Merge([], PluginDriver.Keys, 128)));   // 60 is held by the key
        Assert.True(notes.SongIn());   // it plays on: it must say its notes again
        Assert.False(notes.SongIn());
        notes.Play(Off(60, now[0]));
        Assert.Equal(2, notes.Merge([], PluginDriver.Song, 128).Count(e => (string?)e!["type"] == "off"));
    }

    [Fact]
    public void A_song_that_stops_is_not_rung_out_by_the_keys()
    {
        (PluginNotes notes, long[] now) = Notes();
        notes.SongIn();
        notes.Play(On(60, 1000));
        notes.Merge([], PluginDriver.Song, 128);
        notes.Play(Off(60, 1000));
        notes.Merge([], PluginDriver.Song, 128);
        now[0] += Rate;
        Assert.False(notes.KeysWant());
    }

    // the song said its pressure of controller 1 is 40: that is what comes back; volume is never sent
    [Fact]
    public void All_notes_off_ends_only_what_the_keys_did()
    {
        (PluginNotes notes, _) = Notes();
        JsonArray first = Song((0, "on", 48));
        first.Add(new JsonObject { ["at"] = 0, ["type"] = "cc", ["note"] = 1, ["value"] = 40 });
        notes.Merge(first, PluginDriver.Song, 128);
        notes.Play(On(60, 1000));
        notes.Play(new KeyStep(KeyAct.Control, 1, 90, 0, 1000));
        notes.Play(new KeyStep(KeyAct.Control, 7, 20, 0, 1000));
        notes.Play(new KeyStep(KeyAct.Bend, 0, 0, 0.5, 1000));
        Assert.Equal(["0 on 60", "0 cc 1", "0 bend"], Said(notes.Merge([], PluginDriver.Song, 128)));
        notes.Play(new KeyStep(KeyAct.Rest, 0, 0, 0, 1000));
        JsonArray rest = notes.Merge([], PluginDriver.Song, 128);
        Assert.Equal(["0 cc 1", "0 off 60", "0 bend"], Said(rest));
        Assert.Equal((40, 0.0), ((int)rest[0]!["value"]!, (double)rest[2]!["value"]!));
    }

    // one key comes 300 frames late; the keys after it are all early enough
    [Theory]
    [InlineData(false, 300)]
    [InlineData(true, 0)]
    public void The_delay_of_one_late_key_goes_away_with_the_short_delay_only(bool small, int left)
    {
        PluginNotes notes = new(Rate) { Rate = Rate, Clock = () => 0, Short = small };
        List<int> at = [];
        for (int press = 0; press < 40; press++)
        {
            long asked = press * 1000;   // the frame of the block, and the moment it is asked for
            notes.Play(On(60, asked - (press == 1 ? 300 : 0)));
            at.Add((int)notes.Merge([], PluginDriver.Keys, 1000).First(e => (string?)e!["type"] == "on")!["at"]!);
        }

        Assert.Equal((0, 0, 300), (at[0], at[1], at[2]));
        Assert.Equal((left, left), (at[^1], notes.Late));
    }

    [Fact]
    public void The_calls_of_the_keys_allocate_nothing_and_wait_for_nobody()
    {
        (PluginNotes notes, _) = Notes();
        notes.Play(On(60, 1000));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5000; i++) notes.Play(On(60, 1000));   // also when the queue is full
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        JsonArray after = notes.Merge([], PluginDriver.Song, 128);   // notes were lost: every key is let go, none hangs
        Assert.DoesNotContain(after, e => (string?)e!["type"] == "on");
        Assert.Equal(0, notes.Held);
    }

    // ------------------------------------------------------------------ the running plugin

    private PluginSharedKeys Keys() => new(project, "lead", _ => Session(), Rate, 256);

    private PluginLiveInstrument SongTwin(params (int At, bool On, int Note, int Velocity)[] events)
    {
        PluginLiveSession session = Session();
        session.Notes.Rate = Rate;
        session.SongStartsAsync(CancellationToken.None).GetAwaiter().GetResult();
        return PluginLiveInstrument.Over("song", _ => new SessionBlocks(session), [.. events], 1 << 22, deviceBufferFrames: 256);
    }

    private static bool Until(Func<bool> done) => SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20));

    // one stroke, when the plugin is there: a key before that has nothing to play. It is never struck again because it does not sound yet: it may be on its way
    private static void Strike(PluginSharedKeys keys, int pitch)
    {
        Assert.True(Until(() => keys.IsReady));
        keys.NoteOn(pitch, 100, Stopwatch.GetTimestamp());
    }

    private static float Last(PluginSharedKeys keys)
    {
        float[] sound = new float[256];
        keys.Render(sound, 128);
        return sound[254];
    }

    private static float Last(PluginLiveInstrument song)
    {
        float[] sound = new float[256];
        song.RenderFloat(sound, 128, 2);
        return sound[254];
    }

    // a key left the queue before it counted as held: whoever asked in between heard that nothing sounds
    [Fact]
    public async Task A_key_that_is_taken_from_the_queue_counts_all_the_time()
    {
        (PluginNotes notes, _) = Notes();
        notes.Rate = 128;   // a block is a second
        float[] silence = new float[256];
        using CancellationTokenSource stop = new();
        int turn = 0, missed = 0;   // an odd turn: a key was pressed and is not let go yet
        Task asks = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                int before = Volatile.Read(ref turn);
                bool needs = notes.KeysNeed;
                if (!needs && (before & 1) == 1 && Volatile.Read(ref turn) == before) Interlocked.Increment(ref missed);
            }
        });
        try
        {
            for (int i = 0; i < 20_000; i++)
            {
                notes.Play(new KeyStep(KeyAct.On, 50, 100, 0, 0));
                Interlocked.Increment(ref turn);
                notes.Merge([], PluginDriver.Keys, 128);
                Interlocked.Increment(ref turn);
                notes.Play(new KeyStep(KeyAct.Off, 50, 0, 0, 0));
                notes.Merge([], PluginDriver.Keys, 128);
                notes.Heard(silence);   // a second without sound: the keys need no more
                Assert.False(notes.KeysNeed);
            }
        }
        finally
        {
            await stop.CancelAsync();
            await asks;
        }

        Assert.Equal(0, missed);
    }

    [Fact]
    public void While_the_song_stands_still_the_keys_play_the_one_plugin()
    {
        using PluginSharedKeys keys = Keys();
        Strike(keys, 50);
        Assert.True(Until(() => Math.Abs(Last(keys) - 0.05f) < 1e-6));
        Assert.False(keys.InSong);
        keys.Rest(Stopwatch.GetTimestamp());
        Assert.True(Until(() => Last(keys) == 0));
        Assert.Equal(1, Instances);
    }

    [Fact]
    public void The_song_takes_the_plugin_over_under_a_held_key_and_gives_it_back()
    {
        using PluginSharedKeys keys = Keys();
        Assert.True(Until(() => Instances == 1));
        Strike(keys, 50);
        Assert.True(Until(() => Math.Abs(Last(keys) - 0.05f) < 1e-6));
        PluginLiveInstrument song = SongTwin((0, true, 60, 100));
        Assert.True(Until(() => Math.Abs(Last(song) - 0.11f) < 1e-6));   // its 60 and the 50 of the key, once
        Assert.True(Until(() =>
        {
            Last(song);   // it plays on
            return keys.InSong && Last(keys) == 0;   // not here as well
        }));
        song.Dispose();
        Assert.True(Until(() => Math.Abs(Last(keys) - 0.05f) < 1e-6));   // the key plays on, the note of the song ended
        keys.NoteOff(50, Stopwatch.GetTimestamp());
        Assert.True(Until(() => Last(keys) == 0));
        Assert.Equal((1, 1), (Instances, started[0].Heard.Count(h => h == "on50")));   // one plugin, one stroke
        Assert.Equal(0, started[0].Resets);   // a held key is not cut by the start of the song
    }

    [Fact]
    public void The_song_gives_the_same_samples_with_a_silent_keyboard()
    {
        (int, bool, int, int)[] notes = [(0, true, 60, 100), (3000, false, 60, 0), (4000, true, 64, 90), (9000, false, 64, 0)];
        float[] Play()
        {
            PluginLiveInstrument song = SongTwin(notes);
            float[] all = new float[12_800 * 2];
            for (int at = 0; at < 12_800; at += 128)
            {
                int wanted = at + 128;
                Assert.True(Until(() => song.ProducedFrames >= wanted));
                song.RenderFloat(all.AsSpan(at * 2, 256), 128, 2);
            }

            song.Dispose();
            return all;
        }

        float[] alone = Play();
        PluginLiveSessions.Forget(project);
        using PluginSharedKeys keys = Keys();
        Assert.True(Until(() => Instances == 2));   // the first one was closed with its project
        float[] beside = Play();
        Assert.Equal(alone, beside);
        Assert.Contains(alone, s => s != 0);
    }

    [Fact]
    public void Another_block_on_the_keys_leaves_the_song_as_it_is()
    {
        PluginSharedKeys keys = Keys();
        Assert.True(Until(() => Instances == 1));
        using PluginLiveInstrument song = SongTwin((0, true, 60, 100));
        Assert.True(Until(() => Math.Abs(Last(song) - 0.06f) < 1e-6));
        Strike(keys, 50);
        Assert.True(Until(() => Math.Abs(Last(song) - 0.11f) < 1e-6));
        keys.Dispose();   // with the key down
        Assert.True(Until(() => Math.Abs(Last(song) - 0.06f) < 1e-6));
        Assert.False(song.Failed);
        Assert.Equal(1, Instances);
    }

    // one note at a time: a key on the shared plugin takes the voice of the song; the copy leaves it alone
    [Theory]
    [InlineData(true, 0.05f)]
    [InlineData(false, 0.06f)]
    public void A_plugin_with_one_voice_is_cut_by_a_key_only_when_it_is_shared(bool shared, float expected)
    {
        PluginLiveSession session = Session(mono: true);
        session.Notes.Rate = Rate;
        // the clock stands still, so the song never counts as silent. On a busy PC it could: the keys then play the plugin alone, and the song strikes its held 60 again when it goes on
        const long Now = 1;
        session.Notes.Clock = () => Now;
        using PluginLiveInstrument song = PluginLiveInstrument.Over("song", _ => new SessionBlocks(session), [(0, true, 60, 100)], 1 << 22, deviceBufferFrames: 256);
        Assert.True(Until(() => Math.Abs(Last(song) - 0.06f) < 1e-6));
        Synth own = new(mono: true);
        using IDisposable keys = shared ? Keys() : PluginLiveInstrument.Over("copy", _ => own, [], 1 << 22, deviceBufferFrames: 256);
        Assert.True(Until(() =>
        {
            if (keys is PluginSharedKeys one && !one.Sounds) one.NoteOn(50, 100, Now);
            if (keys is PluginLiveInstrument copy && own.Heard.Count == 0) copy.NoteOn(50, 100);
            Last(song);   // it plays on
            return shared ? started[0].Heard.Contains("on50") : own.Heard.Contains("on50");
        }));
        Assert.True(Until(() => Math.Abs(Last(song) - expected) < 1e-6));
        for (int i = 0; i < 50; i++)
        {
            long wanted = song.Position + 128;
            Assert.True(Until(() => song.ProducedFrames >= wanted));
            Assert.Equal(expected, Last(song), 6);
        }
    }

    [Fact]
    public void The_pedal_of_the_keys_stays_with_the_keys()
    {
        Recorder recorder = new();
        using LiveShared engine = new(recorder, 48000, 48000);
        float[] buffer = new float[960];
        void Next(long time) => engine.Render(buffer, 480, 2, time);
        engine.Control(1, 64, 127, 0);
        engine.NoteOn(1, 60, 100, 0);
        engine.NoteOff(1, 60, 100);
        Next(480);
        Next(960);
        Assert.Equal(["on 60"], recorder.Acts);   // no pedal and no end for the plugin
        engine.Control(1, 64, 0, 960);
        Next(1440);
        Next(1920);
        Assert.Equal(["on 60", "off 60"], recorder.Acts);
    }

    private sealed class Recorder : ISharedKeys
    {
        public List<string> Acts { get; } = [];

        public long DelayFrames => 0;

        public bool InSong => false;

        public bool Sounds => false;

        public void NoteOn(int pitch, int velocity, long ticks) => Acts.Add("on " + pitch);

        public void NoteOff(int pitch, long ticks) => Acts.Add("off " + pitch);

        public void Control(int controller, int value, long ticks) => Acts.Add("cc " + controller);

        public void Bend(double semitones, long ticks) => Acts.Add("bend");

        public void Press(int pitch, int value, long ticks) => Acts.Add("press");

        public void Rest(long ticks) => Acts.Add("rest");

        public void Render(Span<float> stereo, int frames) => stereo.Clear();

        public void Dispose()
        {
        }
    }
}
