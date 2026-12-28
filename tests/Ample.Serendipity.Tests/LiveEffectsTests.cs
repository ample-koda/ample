using System.Diagnostics;
using System.IO;
using Ample.Audio.Live;
using Ample.Core.Tests.Instruments;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// M25 round 2: the way of a live note through the effects of the song, and a live note as loud as the same note in the build. The project is a real one in a
/// temporary folder; the output has no device.
/// </summary>
public sealed class LiveEffectsTests : IAsyncLifetime
{
    private const int Rate = 44100;   // the rate a song is built at
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-live-fx-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    private string Root => Path.Combine(folder, "project");

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Root, global::Ample.Testing.RepoRoot.Folder);
        File.WriteAllBytes(Path.Combine(Root, "plain.sf2"), Sf2Songs.Plain());
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    private const string Head = "composition \"live\" { ample 1  tempo 120  master-seed 7 }\n\n";

    private const string Song = Head + """
        midi-clip tune at 1 for 2 {
          notes 1:0:1:60:100
        }

        bass low {
          from tune.notes -> notes
        }

        piano keys {
          from tune.notes -> notes
        }

        volume soft {
          gain -6
          from low.audio -> audio
        }

        reverb hall {
          from low.audio -> audio
        }

        mixer all {
          from soft.audio -> audio1
          from keys.audio -> audio2
          from hall.audio -> audio3
          gains "0 0 -6"
        }

        master out {
          from all.audio -> audio
        }
        """;

    private static AmpleDocument Parse(string text) => AmpleVersions.ForBuild(Parser.Parse(text, Spec, new ParseOptions()));

    [Fact]
    public void The_way_of_a_block_holds_its_effects_and_sends_up_to_the_master_and_nothing_else()
    {
        (AmpleDocument way, string target) = LiveSong.Of(Parse(Song), Spec, "low", 0, Rate)!.Value;
        Assert.Equal("out", target);
        Assert.Equal(["all", "hall", "low", "out", "soft"], way.Blocks.Select(b => b.Name).Order(StringComparer.Ordinal));
        BlockNode mixer = way.Blocks.Single(b => b.Name == "all");
        Assert.Equal(["hall", "soft"], mixer.Froms.Select(f => f.Block).Order(StringComparer.Ordinal));
        Assert.Contains(mixer.Parameters, p => p is { Name: "channels", Value: "stereo" });
        Assert.Empty(way.Blocks.Single(b => b.Name == "low").Froms);   // the keyboard plays it, not the clip
    }

    [Fact]
    public void A_block_that_nothing_reads_has_no_way()
    {
        Assert.Null(LiveSong.Of(Parse(Head + "bass low {\n}\n"), Spec, "low", 0, Rate));
        Assert.Null(LiveSong.Of(Parse(Song), Spec, "nothing", 0, Rate));
    }

    [Fact]
    public void The_key_of_a_sidechain_is_silence()
    {
        AmpleDocument doc = Parse(Song.Replace(
            "volume soft {\n  gain -6\n  from low.audio -> audio\n}", "compressor soft {\n  from low.audio -> audio\n  from keys.audio -> key\n}", StringComparison.Ordinal));
        (AmpleDocument way, _) = LiveSong.Of(doc, Spec, "low", 0, Rate)!.Value;
        FromLine key = way.Blocks.Single(b => b.Name == "soft").Froms.Single(f => f.Input == "key");
        Assert.Equal(LiveSong.Silence, key.Block);
        Assert.DoesNotContain(way.Blocks, b => b.Name == "keys");
    }

    // low goes through soft into the mixer (one ring), and through the reverb too
    [Fact]
    public void The_rings_of_the_song_after_a_block_are_counted()
    {
        (AmpleDocument way, string target) = LiveSong.Of(Parse(Song), Spec, "low", 0, Rate)!.Value;
        Assert.Equal(1, LiveSong.RingsTo(way, "low", target));
        (AmpleDocument bare, string end) = LiveSong.Of(Parse(Song), Spec, "keys", 0, Rate)!.Value;
        Assert.Equal(0, LiveSong.RingsTo(bare, "keys", end));   // straight into the mixer
    }

    [Fact]
    public void A_block_that_is_passed_by_hands_its_input_on()
    {
        (AmpleDocument way, string target) = LiveSong.Of(Parse(Song), Spec, "low", 0, Rate)!.Value;
        (AmpleDocument less, string same) = LiveSong.Without(way, Spec, "soft", target)!.Value;
        Assert.Equal("out", same);
        Assert.Equal(["hall", "low"], less.Blocks.Single(b => b.Name == "all").Froms.Select(f => f.Block).Order(StringComparer.Ordinal));
        (_, string before) = LiveSong.Without(way, Spec, "out", target)!.Value;
        Assert.Equal("all", before);
    }

    // bar 1 is -12, bar 3 is 0: a bar of 88200 samples, so halfway (bar 2) it is -6
    [Theory]
    [InlineData("auto(1:-12, 3:0)", 88200, "-6")]
    [InlineData("auto(1:-12, 3:0)", 0, "-12")]
    [InlineData("-4 dB", 0, "-4 dB")]
    [InlineData("fadein(1, 4)", 0, "")]
    public void A_value_over_time_has_the_value_of_the_place(string text, long frame, string expected) =>
        Assert.Equal(expected, LiveSong.Value(text, null, 88200, frame, 44100));

    [Theory]
    [InlineData(null, LiveEffectChoices.Fast)]
    [InlineData("wet", LiveEffectChoices.Fast)]
    [InlineData("all", LiveEffectChoices.All)]
    [InlineData("off", LiveEffectChoices.Off)]
    public void The_choice_for_the_effects_is_a_known_one(string? given, string expected) => Assert.Equal(expected, LiveEffectChoices.Known(given));

    // the note of the key through the output, and what the build makes of the same song: 24000 frames are the first note of the clip
    private async Task<(double Rms, LiveInstruments Live)> HeardAsync(
        string text, string block, string effects, int pitch, int velocity, Action<LiveInstruments>? ready = null, float song = 0)
    {
        StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        IWaveProvider device = output.AttachForTests(new AudioMix(Rate, 2));
        LiveInstruments live = new(output, Spec);
        live.Playhead = () => 0;
        live.UseSettings(new PlaybackSettings { LiveLatency = LiveLatencyChoices.Safe, LiveEffects = effects });
        string path = Path.Combine(Root, "live.amplet");
        ILiveInstrument keys = live.ForSong(LiveTarget.Melody, Parser.Parse(text, Spec, new ParseOptions()), Spec, Root, block, 0, session, path, text)!;
        await MadeAsync(live);
        ready?.Invoke(live);
        await MadeAsync(live);
        Assert.Equal(block, live.SoundOf(LiveTarget.Melody));
        if (song != 0) Assert.True(output.Add(new Steady(song)));
        byte[] bytes = new byte[441 * 8];
        device.Read(bytes, 0, bytes.Length);   // the chain comes in
        keys.NoteOn(1, pitch, velocity, Stopwatch.GetTimestamp());
        double sum = 0;
        int count = 0;
        bool started = false;
        SpinWait wait = default;
        Stopwatch limit = Stopwatch.StartNew();
        while (count < 22050 * 2 && limit.Elapsed < TimeSpan.FromSeconds(60))
        {
            device.Read(bytes, 0, bytes.Length);
            ReadOnlySpan<float> samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes);
            foreach (float mixed in samples)
            {
                float s = mixed - song;   // the song is a steady level here: what is left is the live sound
                if (!started && Math.Abs(s) < 1e-6f) s = 0;
                started |= s != 0;
                if (!started || count >= 22050 * 2) continue;
                sum += s * s;
                count++;
            }

            if (!started) wait.SpinOnce();   // the thread of the instrument still makes the voice
        }

        Assert.True(started, "nothing was heard");
        return (Math.Sqrt(sum / count), live);
    }

    // another choice makes the sound again, and that makes its effects: until nothing new was started
    private static async Task MadeAsync(LiveInstruments live)
    {
        Task seen;
        do
        {
            seen = live.Effects;
            await seen;
        }
        while (!ReferenceEquals(seen, live.Effects));
    }

    private async Task<double> BuiltAsync(string text, string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(Path.Combine(Root, "live.amplet"), text, block);
        Assert.True(sound is not null, message);
        await using Stream stream = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(new StreamView(stream));
        ISampleProvider samples = reader.ToSampleProvider();
        int channels = samples.WaveFormat.Channels;
        float[] all = new float[44100 * 2 * channels];
        int got = samples.Read(all, 0, all.Length);
        int first = Array.FindIndex(all, s => s != 0) / channels * channels;
        double sum = 0;
        int count = Math.Min(22050 * channels, got - first);
        for (int i = first; i < first + count; i++) sum += all[i] * all[i];
        return Math.Sqrt(sum / count);
    }

    private static string One(string instrument, string note = "1:0:2:60:100") =>
        Head + "midi-clip tune at 1 for 1 {\n  notes " + note + "\n}\n\n" + instrument;

    /// <summary>A block of each kind with one note, and the key and velocity of that note. The x of a pattern is 26000 of 32768 in a kit, 100.8 of 127, and 100 in the kit before kits.</summary>
    public static TheoryData<string, string, int, int> Kinds => new()
    {
        { One("synth s {\n  from tune.notes -> notes\n}\n"), "s", 60, 100 },
        { One("gm s {\n  from tune.notes -> notes\n  file plain.sf2\n  program 5\n}\n"), "s", 60, 100 },
        { One("gm s {\n  from tune.notes -> notes\n  file plain.sf2\n  program 5\n  gain -9\n}\n"), "s", 60, 100 },
        { One("sampler s {\n  from tune.notes -> notes\n  file tone.wav\n}\n"), "s", 60, 100 },
        { Head + "drums s at 1 for 1 {\n  pattern \"snare:x...............\"\n}\n", "s", 38, 100 },   // ample 1 without a kit: the kit before kits
        { Head + "drums s at 1 for 1 {\n  kit ample-circuit\n  pattern \"snare:x...............\"\n}\n", "s", 38, 101 },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_live_note_is_as_loud_as_the_note_in_the_build(string text, string block, int pitch, int velocity)
    {
        using (WaveFileWriter wav = new(Path.Combine(Root, "tone.wav"), new WaveFormat(Rate, 16, 1)))
        {
            for (int i = 0; i < Rate * 2; i++) wav.WriteSample((float)(0.4 * Math.Sin(2 * Math.PI * 261.63 * i / Rate)));
        }

        double built = await BuiltAsync(text, block);
        (double heard, LiveInstruments live) = await HeardAsync(text, block, LiveEffectChoices.Off, pitch, velocity);
        live.Dispose();
        double apart = 20 * Math.Log10(heard / built);
        Assert.InRange(apart, -0.5, 0.5);
    }

    [Fact]
    public async Task The_effects_after_the_block_are_heard_and_off_is_the_block_alone()
    {
        string text = One("bass low {\n  from tune.notes -> notes\n}\n\nvolume soft {\n  gain -12\n  from low.audio -> audio\n}\n");
        (double wet, LiveInstruments one) = await HeardAsync(text, "low", LiveEffectChoices.Fast, 60, 100);
        Assert.Empty(one.EffectsOf(LiveTarget.Melody).LeftOut);
        one.Dispose();
        (double dry, LiveInstruments two) = await HeardAsync(text, "low", LiveEffectChoices.Off, 60, 100);
        two.Dispose();
        Assert.InRange(20 * Math.Log10(wet / dry), -12.2, -11.8);
    }

    [Fact]
    public async Task An_effect_with_look_ahead_is_passed_by_or_its_delay_is_told()
    {
        string text = One("bass low {\n  from tune.notes -> notes\n}\n\nlimiter hold {\n  lookahead 5\n  from low.audio -> audio\n}\n");
        (_, LiveInstruments without) = await HeardAsync(text, "low", LiveEffectChoices.Fast, 60, 100);
        LiveEffectsReport left = without.EffectsOf(LiveTarget.Melody);
        Assert.Equal(["hold (limiter): adds 5.0 ms"], left.Lines);
        Assert.InRange(left.SavesMs, 4.9, 5.1);
        Assert.Equal("Left out for low: hold (limiter). Saves 5.0 ms (calculated).", left.Tip);
        Assert.Equal(0, without.DelayOf(LiveTarget.Melody));
        without.Dispose();
        (_, LiveInstruments all) = await HeardAsync(text, "low", LiveEffectChoices.All, 60, 100);
        Assert.Empty(all.EffectsOf(LiveTarget.Melody).LeftOut);
        Assert.InRange(all.DelayOf(LiveTarget.Melody), 4.9, 5.1);
        Assert.Equal("The effects of low add 5.0 ms (calculated).", all.EffectsOf(LiveTarget.Melody).Tip);
        all.Dispose();
    }

    // the one running plugin of the song keeps what it heard (a phase, a random generator): the keys stay out of it, also with every effect on and the song at rest
    [Theory]
    [InlineData(LiveEffectChoices.Fast)]
    [InlineData(LiveEffectChoices.All)]
    public async Task A_plugin_effect_is_left_out_with_its_reason_and_the_effects_behind_it_are_heard(string effects)
    {
        const string Soft = "volume soft {\n  gain -12\n  from verb.audio -> audio\n}\n";
        string text = One("bass low {\n  from tune.notes -> notes\n}\n\nplugin-effect verb {\n  plugin \"vendor.verb\"\n  from low.audio -> audio\n}\n\n" + Soft);
        (double wet, LiveInstruments live) = await HeardAsync(text, "low", effects, 60, 100);
        Assert.Equal(["verb (plugin-effect): a plugin effect plays for the song only"], live.EffectsOf(LiveTarget.Melody).Lines);
        live.Dispose();
        (double dry, LiveInstruments alone) = await HeardAsync(text, "low", LiveEffectChoices.Off, 60, 100);
        alone.Dispose();
        Assert.InRange(20 * Math.Log10(wet / dry), -12.2, -11.8);
    }

    [Fact]
    public async Task A_curve_follows_the_playhead()
    {
        string text = One("bass low {\n  from tune.notes -> notes\n}\n\nvolume ride {\n  gain auto(1:-24, 3:0)\n  from low.audio -> audio\n}\n");
        (double start, LiveInstruments live) = await HeardAsync(text, "low", LiveEffectChoices.Fast, 60, 100);
        live.Dispose();
        (double dry, LiveInstruments alone) = await HeardAsync(text, "low", LiveEffectChoices.Off, 60, 100);
        alone.Dispose();
        Assert.InRange(20 * Math.Log10(start / dry), -24.3, -23.7);
    }

    // the same song at bar 1, 2 and 3: the curve is -24, -12 and 0 dB there, and a bar is 2 s
    [Theory]
    [InlineData(2, -12)]
    [InlineData(4, 0)]
    public async Task A_curve_moves_with_the_playhead_while_the_chain_stays(double seconds, double expected)
    {
        string text = One("bass low {\n  from tune.notes -> notes\n}\n\nvolume ride {\n  gain auto(1:-24, 3:0)\n  from low.audio -> audio\n}\n");
        (double moved, LiveInstruments live) = await HeardAsync(text, "low", LiveEffectChoices.Fast, 60, 100, now =>
        {
            now.Playhead = () => seconds;
            Assert.True(SpinWait.SpinUntil(now.Follow, TimeSpan.FromSeconds(20)));   // the timer does this ten times a second
        });
        live.Dispose();
        (double dry, LiveInstruments alone) = await HeardAsync(text, "low", LiveEffectChoices.Off, 60, 100);
        alone.Dispose();
        Assert.InRange(20 * Math.Log10(moved / dry), expected - 0.8, expected + 0.8);
    }

    private void Tone(string name, double height)
    {
        using WaveFileWriter wav = new(Path.Combine(Root, name), new WaveFormat(Rate, 16, 1));
        for (int i = 0; i < Rate; i++) wav.WriteSample((float)(height * Math.Sin(2 * Math.PI * 261.63 * i / Rate)));
    }

    // two channels with the same tone, the second half as high: 6.02 dB
    [Fact]
    public async Task The_keys_play_the_channel_of_the_sequencer_that_was_chosen()
    {
        Tone("loud.wav", 0.4);
        Tone("soft.wav", 0.2);
        File.WriteAllText(
            Path.Combine(Root, "groove.ampleseq"),
            "sequencer 1\nchannel loud drum sample=loud.wav\nchannel soft drum sample=soft.wav\npattern a bars=1\n  loud x...............\nplaylist\n  clip a track=1 at=1 for=1\n");
        string text = Head + "sequencer seq at 1 for 1 {\n  file groove.ampleseq\n}\n";
        (double first, LiveInstruments one) = await HeardAsync(text, "seq", LiveEffectChoices.Off, 60, 100);
        one.Dispose();
        (double chosen, LiveInstruments two) = await HeardAsync(text, "seq", LiveEffectChoices.Off, 60, 100, now => now.UseSequencerChannel("soft"));
        two.Dispose();
        Assert.InRange(20 * Math.Log10(chosen / first), -6.3, -5.7);
    }

    [Fact]
    public void A_sequence_that_is_kept_in_the_song_plays_without_a_file()
    {
        BlockNode block = new() { Type = "sequencer", Name = "seq" };
        block.Parameters.Add(new Parameter("file", "not-there.ampleseq", 0));
        block.Parameters.Add(new Parameter("sequence", "sequencer 1\nchannel lead notes wave=triangle\n", 0));
        using LiveTwin? made = LiveMakers.Of(block, new LiveSource(new AmpleDocument(), Spec, Root, Rate)) as LiveTwin;
        Assert.NotNull(made);
    }

    // the notes of the song are its own business: before a key the live sound adds nothing to it, and a key adds its note once
    [Fact]
    public async Task A_key_during_the_song_adds_its_note_once_and_nothing_of_the_song()
    {
        string text = One("bass low {\n  from tune.notes -> notes\n}\n\nvolume soft {\n  gain -6\n  from low.audio -> audio\n}\n");
        (double alone, LiveInstruments one) = await HeardAsync(text, "low", LiveEffectChoices.Fast, 60, 100);
        one.Dispose();
        (double during, LiveInstruments two) = await HeardAsync(text, "low", LiveEffectChoices.Fast, 60, 100, song: 0.25f);
        two.Dispose();
        Assert.InRange(20 * Math.Log10(during / alone), -0.1, 0.1);   // twice the note would be 6 dB
        Assert.False(new StudioChain().NoteOn(60, 100));   // the Fuse chain does not play a key: the chosen block does
    }

    private sealed class Steady(float level) : IAudioVoice
    {
        public string Name => "song";

        public bool Render(Span<float> interleaved, int frames)
        {
            foreach (ref float s in interleaved) s += level;
            return true;
        }
    }

    [Fact]
    public void The_words_say_what_is_left_out_and_what_it_saves()
    {
        LiveLeftOut slow = new("limiter", "limiter", 5, "adds 5.0 ms"), clean = new("clean", "denoise", 46.4, "adds 46.4 ms"), odd = new("odd", "vocoder", 0, LiveReasons.NeedsSong);
        LiveEffectsReport Of(string choice, params LiveLeftOut[] left) => new("bassline", choice, left, 51.4, 12);
        Assert.Equal("Left out for bassline: limiter, clean (denoise). Saves 51 ms (calculated).", Of(LiveEffectChoices.Fast, slow, clean).Tip);
        Assert.Equal("Left out for bassline: limiter. Saves 51 ms (calculated). Not heard live: odd (vocoder).", Of(LiveEffectChoices.Fast, slow, odd).Tip);
        Assert.Equal("Every effect of bassline is fast.", Of(LiveEffectChoices.Fast).Tip);
        Assert.Equal("The effects of bassline add 12 ms (calculated). Not heard live: odd (vocoder).", Of(LiveEffectChoices.All, odd).Tip);
        Assert.Equal("Not heard live: odd (vocoder).", Of(LiveEffectChoices.Fast, odd).Tip);
        LiveEffectsReport failed = Of(LiveEffectChoices.Fast) with { Failed = true };
        Assert.Equal(("Effects not heard", LiveReasons.NotStarted), (failed.Summary, failed.Lines.Single()));
        LiveEffectsReport song = Of(LiveEffectChoices.Fast) with { InSong = true };
        Assert.Equal((string.Empty, "While the song plays, bassline goes through the effects of the song: about 12 ms (calculated)."), (song.Summary, song.Tip));
        Assert.Equal("The effects of bassline add 12 ms (calculated).", Of(LiveEffectChoices.All).Tip);
        Assert.Equal("The effects after bassline are not heard.", Of(LiveEffectChoices.Off).Tip);
        Assert.Equal(["", "1 effect not heard", "2 effects not heard"],
            new[] { Of(LiveEffectChoices.Fast), Of(LiveEffectChoices.Fast, slow), Of(LiveEffectChoices.Fast, slow, odd) }.Select(r => r.Summary));
        Assert.Equal(["All effects", "Fast effects only", "No effects"], LiveEffectChoices.Labels.Select(l => l.Label));
        Assert.Equal(LiveEffectChoices.Fast, LiveEffectChoices.Known("no-look-ahead"));   // a setting of before the words changed
    }

    [Fact]
    public void A_plugin_for_the_keys_runs_beside_the_one_of_the_song()
    {
        string one = Ample.Plugins.Standard.PluginLiveInstrument.OwnNameOf("lead"), two = Ample.Plugins.Standard.PluginLiveInstrument.OwnNameOf("lead");
        Assert.StartsWith(Ample.Plugins.Standard.PluginLiveInstrument.OwnCopy, one, StringComparison.Ordinal);
        Assert.NotEqual(one, two);   // the one that takes over after hours too
    }

    // one hub, two readers: the engine makes each frame once, whoever asks first
    private sealed class Counted : LiveEngine
    {
        public Counted()
            : base(48000, 48000)
        {
        }

        public int Frames { get; private set; }

        protected override void Start(int channel, int pitch, int velocity)
        {
        }

        protected override void LetGo(int channel, int pitch)
        {
        }

        protected override void Moved(int channel, int controller, int value)
        {
        }

        protected override void PressedSound(int channel, int pitch, int value)
        {
        }

        protected override void Rest()
        {
        }

        protected override int Count() => 1;

        protected override void Mix(Span<float> interleaved, int frames, int channels)
        {
            for (int i = 0; i < frames; i++) interleaved[i * channels] += (Frames + i) / 32768f;
            Frames += frames;
        }
    }

    [Fact]
    public void Two_branches_read_one_instrument_that_plays_once()
    {
        Counted engine = new();
        LiveHub hub = new(engine, withSends: false);
        engine.Begin(480, 480);
        LiveTap dry = new(hub, null, () => false, 0), send = new(hub, "audio", () => false, 0);
        int[] a = new int[200], b = new int[200], c = new int[200];
        dry.Pull(a, 100);
        send.Pull(b, 100);
        Assert.Equal(200, engine.Frames);   // the second tap starts where the sound is now
        dry.Pull(c, 100);
        Assert.Equal(200, engine.Frames);   // these frames were made for the other one
        Assert.Equal(100, c[0]);
        Assert.Equal(b, c);
    }

    [Fact]
    public void A_tap_that_is_not_used_any_more_gives_silence_and_asks_nothing()
    {
        Counted engine = new();
        LiveHub hub = new(engine, withSends: false);
        engine.Begin(480, 480);
        LiveTap tap = new(hub, null, () => true, 0);
        int[] into = [.. Enumerable.Repeat(7, 200)];
        Assert.Equal(100, tap.Pull(into, 100));
        Assert.All(into, v => Assert.Equal(0, v));
        Assert.Equal(0, engine.Frames);
    }

    // what the keys play of a set is what Keep brings: the same effects after the instrument, up to the first mixer
    [Fact]
    public void The_effects_a_set_plays_are_the_ones_Keep_brings_with_the_instrument()
    {
        AmpleDocument doc = Parse(Song);
        (AmpleDocument way, string target) = LiveSong.Of(doc, Spec, "low", 0, Rate)!.Value;
        (AmpleDocument upTo, string end) = LiveSong.UpToFirstMixer(way, "low")!.Value;
        string[] brought = [.. BlockNeeds.Of(doc, Spec, ["low"]).Needs.Where(n => n.Kind is BlockNeedKind.Effect or BlockNeedKind.Send).Select(n => n.Block).Order(StringComparer.Ordinal)];
        Assert.Equal(brought, upTo.Blocks.Select(b => b.Name).Where(n => n != "low").Order(StringComparer.Ordinal));
        Assert.DoesNotContain(upTo.Blocks, b => b.Name is "all" or "out");   // the mixer and the master are not part of it
        Assert.NotEqual("out", end);
        Assert.Equal("out", target);
    }
}
