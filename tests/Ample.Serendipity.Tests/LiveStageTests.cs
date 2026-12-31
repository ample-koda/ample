using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Ample.Audio.Live;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// How far the sound under the keys is (<see cref="LiveStage"/>): a new instrument is heard at once and alone, and what comes after it in the song (effects, volumes, mixer)
/// comes in when it is made. Real songs in a temporary project; the output has no device, and the making of the effects waits for the test.
/// </summary>
public sealed class LiveStageTests : IAsyncLifetime, IDisposable
{
    private const int Rate = 44100;
    private const string Head = "composition \"live\" { ample 1  tempo 120  master-seed 7 }\n\n";
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-live-stage-" + Guid.NewGuid().ToString("N"));
    private readonly List<TaskCompletionSource> holds = [];   // the ways that are being made, in the order they were asked for
    private readonly StudioAudioOutput output = StudioAudioOutput.ForTests();
    private StudioSession? session;
    private IWaveProvider? device;
    private LiveInstruments? instruments;

    private string Root => Path.Combine(folder, "project");

    private LiveInstruments Live => instruments!;

    private LiveStage Stage => Live.StageOf(LiveTarget.Melody);

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Root, global::Ample.Testing.RepoRoot.Folder);
        output.LiveLatency = LiveLatencyChoices.Safe;
        device = output.AttachForTests(new AudioMix(Rate, 2));
        instruments = new(output, Spec) { Playhead = () => 0 };
        Live.UseSettings(new PlaybackSettings { LiveLatency = LiveLatencyChoices.Safe, LiveEffects = LiveEffectChoices.Fast });
        Live.BeforeEffects = () =>
        {
            TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (holds) holds.Add(hold);
            return hold.Task;
        };
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        lock (holds) foreach (TaskCompletionSource hold in holds) hold.TrySetCanceled();
        instruments?.Dispose();
        output.Dispose();
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private static string Song(int lowDb = -12, int highDb = -6) => Head + $$"""
        bass low {
        }

        piano high {
        }

        volume soft {
          gain {{lowDb}}
          from low.audio -> audio
        }

        volume bright {
          gain {{highDb}}
          from high.audio -> audio
        }

        mixer all {
          from soft.audio -> audio1
          from bright.audio -> audio2
        }

        master out {
          from all.audio -> audio
        }
        """;

    private ILiveInstrument? Choose(string? block, string? text = null, int own = 0)
    {
        string song = text ?? Song();
        return Live.ForSong(LiveTarget.Melody, Parser.Parse(song, Spec, new ParseOptions()), Spec, Root, block, own, session, Path.Combine(Root, "live.amplet"), song);
    }

    private async Task<TaskCompletionSource> WayAsync(int number)
    {
        Stopwatch limit = Stopwatch.StartNew();
        while (limit.Elapsed < TimeSpan.FromSeconds(30))
        {
            lock (holds) if (holds.Count >= number) return holds[number - 1];
            await Task.Yield();
        }

        throw new TimeoutException($"way {number} was not asked for");
    }

    private float[] Pull()
    {
        byte[] bytes = new byte[441 * 8];
        device!.Read(bytes, 0, bytes.Length);
        return MemoryMarshal.Cast<byte, float>(bytes).ToArray();
    }

    // the loudness of the first quarter of a second of a note, from its first sample on
    private double Struck(ILiveInstrument keys, int pitch)
    {
        keys.NoteOn(1, pitch, 100, Stopwatch.GetTimestamp());
        double sum = 0;
        int count = 0;
        Stopwatch limit = Stopwatch.StartNew();
        SpinWait wait = default;
        while (count < 22050 && limit.Elapsed < TimeSpan.FromSeconds(60))
        {
            bool heard = count > 0;
            foreach (float s in Pull())
            {
                heard |= Math.Abs(s) > 1e-6f;
                if (!heard || count >= 22050) continue;
                sum += s * s;
                count++;
            }

            if (!heard) wait.SpinOnce();   // the thread of the instrument still makes the voice
        }

        Assert.True(count > 0, "nothing was heard");
        keys.AllNotesOff();
        for (int i = 0; i < 300; i++) Pull();   // 3 s: it rings out
        return Math.Sqrt(sum / count);
    }

    // the cause of the first strikes that sound different: the volume block (-12 dB), no effect at all, is missing until the way is made
    [Fact]
    public async Task The_first_strikes_miss_the_volume_of_the_song_and_that_time_is_playable_and_not_ready()
    {
        ILiveInstrument keys = Choose("low")!;
        TaskCompletionSource way = await WayAsync(1);
        Assert.Equal(LiveStage.Playable, Stage);
        double alone = Struck(keys, 48);
        Assert.Equal(LiveStage.Playable, Stage);   // playing does not make it ready
        way.SetResult();
        await Live.Effects;
        Assert.Equal(LiveStage.Playable, Stage);   // made, but the audio thread does not play it yet
        Pull();
        Assert.Equal(LiveStage.Ready, Stage);
        double whole = Struck(keys, 48);
        Assert.InRange(20 * Math.Log10(alone / whole), 11.5, 12.5);
    }

    [Fact]
    public async Task What_is_late_of_an_instrument_before_says_nothing_about_the_one_of_now()
    {
        Choose("low");
        TaskCompletionSource first = await WayAsync(1);
        Task made = Live.Effects;
        Choose("high");
        TaskCompletionSource second = await WayAsync(2);
        first.SetResult();
        await made;
        Pull();
        Assert.Equal(LiveStage.Playable, Stage);
        second.SetResult();
        await Live.Effects;
        Pull();
        Assert.Equal(LiveStage.Ready, Stage);
    }

    [Fact]
    public async Task A_failure_of_an_instrument_before_says_nothing_about_the_one_of_now()
    {
        Choose("low");
        TaskCompletionSource first = await WayAsync(1);
        Task made = Live.Effects;
        Choose("high");
        await WayAsync(2);
        first.SetException(new InvalidOperationException("late"));
        await made;
        Assert.Equal(LiveStage.Playable, Stage);
        Assert.False(Live.EffectsOf(LiveTarget.Melody).Failed);
    }

    [Fact]
    public async Task Effects_that_fail_are_told_and_the_instrument_plays_on()
    {
        ILiveInstrument keys = Choose("low")!;
        (await WayAsync(1)).SetException(new InvalidOperationException("no effects"));
        await Live.Effects;
        Pull();
        Assert.Equal(LiveStage.NoEffects, Stage);
        Assert.True(Struck(keys, 48) > 0);
        Choose("high");
        Assert.Equal(LiveStage.Playable, Stage);   // another choice starts again
    }

    [Fact]
    public async Task The_same_instrument_chosen_again_stays_ready()
    {
        ILiveInstrument keys = Choose("low")!;
        (await WayAsync(1)).SetResult();
        await Live.Effects;
        Pull();
        Assert.Same(keys, Choose("low"));
        Assert.Equal(LiveStage.Ready, Stage);
        Assert.Single(holds);
    }

    // two changes of the volume behind each other: the first one is late, and does not take the place of the second
    [Fact]
    public async Task Another_volume_after_the_same_instrument_is_ready_when_that_one_is_heard()
    {
        ILiveInstrument keys = Choose("low")!;
        (await WayAsync(1)).SetResult();
        await Live.Effects;
        Pull();
        Choose("low", Song(lowDb: -30));
        TaskCompletionSource late = await WayAsync(2);
        Task lateMade = Live.Effects;
        Assert.Equal(LiveStage.Playable, Stage);
        Choose("low", Song(lowDb: 0));
        (await WayAsync(3)).SetResult();
        await Live.Effects;
        Pull();
        Assert.Equal(LiveStage.Ready, Stage);
        double now = Struck(keys, 48);
        late.SetResult();
        await lateMade;
        Pull();
        Assert.Equal(LiveStage.Ready, Stage);
        Assert.InRange(20 * Math.Log10(Struck(keys, 48) / now), -0.5, 0.5);
    }

    [PackFact("licensed/musescore-general/MuseScore_General.sf2")]   // the own sound is General MIDI program 5
    public void An_own_sound_has_nothing_after_it_and_Stop_ends_every_stage()
    {
        Assert.Equal(LiveStage.None, Stage);
        Choose(null, own: 5);
        Assert.Equal(LiveStage.Ready, Stage);
        Live.Stop();
        Assert.Equal(LiveStage.None, Stage);
        Choose(null, own: 5);
        Assert.Equal(LiveStage.Ready, Stage);
    }

    [Fact]
    public void An_instrument_that_cannot_be_made_failed_and_the_next_one_did_not()
    {
        string text = Head + "gm gone {\n  file nowhere.sf2\n  program 5\n}\n\nbass low {\n}\n";
        Choose("gone", text);
        Assert.Equal(LiveStage.Failed, Stage);
        Choose("low", text);
        Assert.Equal(LiveStage.Playable, Stage);
    }

    [Fact]
    public void A_plugin_is_prepared_until_it_runs_and_failed_when_it_did_not_start()
    {
        Shared plugin = new();
        using LiveVoice voice = new(new LiveShared(plugin, Rate), Rate, 2, "live keys");
        Assert.Equal(LiveStage.Preparing, voice.Stage);
        plugin.HasFailed = true;
        Assert.Equal(LiveStage.Failed, voice.Stage);
        plugin.IsReady = true;
        Assert.Equal(LiveStage.Ready, voice.Stage);
        voice.AskWay();
        Assert.Equal(LiveStage.Playable, voice.Stage);
    }

    // a sound that never ends by itself: let go it rings on, silenced it is gone at once, and the next note is heard
    [Fact]
    public void Silence_at_once_also_takes_what_rings_after_the_notes()
    {
        Shared plugin = new() { IsReady = true, Rings = 0.5f };
        using LiveVoice voice = new(new LiveShared(plugin, Rate), Rate, 2, "live keys");
        float Last(int milliseconds)
        {
            float[] made = new float[Rate * milliseconds / 1000 * 2];
            Assert.True(voice.Render(made, made.Length / 2));
            return Math.Abs(made[^1]);
        }

        voice.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
        Assert.True(Last(50) > 0.1f);
        voice.AllNotesOff();
        Assert.True(Last(200) > 0.1f);
        voice.AllSoundOff();
        Assert.Equal(0f, Last(20));
        Assert.Equal(0f, Last(500));
        voice.NoteOn(1, 62, 100, Stopwatch.GetTimestamp());
        Assert.True(Last(20) > 0.1f);
        voice.AllSoundOff();
        voice.Leave();
        float[] end = new float[Rate / 25 * 2];
        voice.Render(end, end.Length / 2);
        Assert.True(voice.Ended);
    }

    [Fact]
    public void Without_a_sound_device_the_keys_say_so()
    {
        StudioAudioOutput closed = StudioAudioOutput.ForTests();
        closed.Dispose();   // no device opens any more
        using LiveInstruments live = new(closed, Spec) { Playhead = () => 0 };
        // the keys are there, without a sound: a key is what tries the device again
        Assert.NotNull(live.ForSong(LiveTarget.Melody, Parser.Parse(Song(), Spec, new ParseOptions()), Spec, Root, "low", 0, session, Path.Combine(Root, "live.amplet"), Song()));
        Assert.Equal((LiveStage.Failed, LiveInstruments.NoDevice), (live.StageOf(LiveTarget.Melody), live.InsteadOf(LiveTarget.Melody)));
    }

    // a plugin whose window is open runs all the time: that is no note of the keys
    [Fact]
    public void An_open_window_is_no_note_that_sounds()
    {
        using LiveShared engine = new(new Shared { IsReady = true, Sounds = true, KeySounds = false }, Rate);
        Assert.True(engine.Busy);
        Assert.False(engine.NoteSounds);
    }

    private sealed class Shared : ISharedKeys
    {
        public bool KeySounds { get; init; }

        public bool IsReady { get; set; }

        public bool HasFailed { get; set; }

        public long DelayFrames => 0;

        public bool InSong => false;

        public bool Sounds { get; init; }

        public void NoteOn(int pitch, int velocity, long ticks)
        {
        }

        public void NoteOff(int pitch, long ticks)
        {
        }

        public void Control(int controller, int value, long ticks)
        {
        }

        public void Bend(double semitones, long ticks)
        {
        }

        public void Press(int pitch, int value, long ticks)
        {
        }

        public void Rest(long ticks)
        {
        }

        public float Rings { get; set; }

        public void Render(Span<float> stereo, int frames) => stereo.Fill(Rings);

        public void Dispose()
        {
        }
    }
}
