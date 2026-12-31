using System.IO;
using Ample.Audio.Live;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.Wave;
using Stages = System.Collections.Generic.List<(string, Ample.Audio.Streaming.IStreamingEffect, Ample.Serendipity.Playback.BlockMeter)>;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A normalize after the instrument is measured on the song before it, which is built first. The keys do not wait for that: they have the other effects at once, and the
/// normalize when it is measured. The build of the test ends when the test says so.
/// </summary>
[Collection(SharedChainAlone.Name)]
public sealed class LiveWayFirstTests : IAsyncLifetime
{
    private const int Rate = 44100;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-way-first-" + Guid.NewGuid().ToString("N"));
    private readonly StudioAudioOutput output = StudioAudioOutput.ForTests();
    private StudioSession? session;
    private LiveInstruments? live;
    private IWaveProvider? device;
    private SlowBuild? project;
    private ILiveInstrument? keys;

    private string Root => Path.Combine(folder, "project");

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Root, global::Ample.Testing.RepoRoot.Folder);
        project = new SlowBuild(session);
        output.LiveLatency = LiveLatencyChoices.Safe;
        device = output.AttachForTests(new AudioMix(Rate, 2));
        live = Keys(output);
        Use(LiveEffectChoices.All);
    }

    private static LiveInstruments Keys(StudioAudioOutput output) => new(output, Spec) { Playhead = () => 0, BeforeMeasuring = TimeSpan.FromMilliseconds(100) };

    private void Use(string effects) => live!.UseSettings(new PlaybackSettings { LiveLatency = LiveLatencyChoices.Safe, LiveEffects = effects });

    public Task DisposeAsync()
    {
        project?.Go.TrySetResult();
        live?.Dispose();
        output.Dispose();
        session?.Dispose();
        TestFolders.DeleteWhenFree(folder);
        return Task.CompletedTask;
    }

    private static string Song(int decay = 120) => $$"""
        composition "way" { ample 4  tempo 120  master-seed 7 }

        drum-voice sticks at 1 for 2 {
          voice snare { preset 909-snare  decay {{decay}}ms }
          pattern snare:x...x...x...x...
        }

        volume soft {
          gain -6 dB
          from sticks.audio -> audio
        }

        normalize loud {
          mode loudness
          loudness -14
          from soft.audio -> audio
        }

        master out {
          from loud.audio -> audio
        }
        """;

    private void Choose(string text) => keys = live!.ForSong(
        LiveTarget.Melody, Parser.Parse(text, Spec, new ParseOptions()), Spec, Root, "sticks", 0, project, Path.Combine(Root, "way.amplet"), text);

    // the audio thread of the test takes what is ready, until something is so
    private async Task Until(Func<bool> done, string what)
    {
        byte[] bytes = new byte[441 * 8];
        DateTime end = DateTime.UtcNow.AddSeconds(30);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < end, $"{what}: {live!.StageOf(LiveTarget.Melody)}, left out: {string.Join("; ", Left())}, {project!.Built} builds");
            device!.Read(bytes, 0, bytes.Length);
            await Task.Delay(5);
        }
    }

    private IReadOnlyList<string> Left() => live!.EffectsOf(LiveTarget.Melody).Lines;

    private bool Ready() => live!.StageOf(LiveTarget.Melody) == LiveStage.Ready;

    // Pins: the keys stayed at FX INIT until the whole song before the normalize was built
    [Fact]
    public async Task The_keys_do_not_wait_for_a_block_that_is_measured_on_the_song()
    {
        Choose(Song());
        await Until(Ready, "the keys wait for the build");
        Assert.Equal(["loud (normalize): waits for a build of the song"], Left());
        await Until(() => project!.Built == 1, "the normalize was not measured");
        project!.Go.SetResult();
        await Until(() => Ready() && Left().Count == 0, "the normalize did not come in");
    }

    // a normalize that takes the level down: until it is measured, and when that fails, the keys are not louder than its target. In loudness mode 6 dB is left for the peaks
    [Theory]
    [InlineData("peak -30", -30, false)]
    [InlineData("peak -30", -30, true)]
    [InlineData("mode loudness\n  loudness -40", -34, false)]
    [InlineData("mode loudness\n  limit on\n  loudness -40", -34, true)]
    public async Task A_normalize_that_is_not_measured_yet_holds_the_keys_to_its_target(string target, double most, bool fails)
    {
        string text = Held.Replace("gain -30 dB", "gain 0 dB", StringComparison.Ordinal).Replace("mode loudness\n  loudness -14", target, StringComparison.Ordinal);
        Assert.Contains(target, text, StringComparison.Ordinal);
        Builds(text);
        double ceiling = Math.Pow(10, most / 20);
        Choose(text);
        await Until(Ready, "the keys wait for the build");
        Assert.Equal("loud (normalize): waits for a build of the song", Lines());
        Assert.InRange(Key(), ceiling * 0.9, ceiling * 1.02);
        if (fails) project!.Go.SetException(new IOException("the disk is full"));
        else project!.Go.SetResult();
        await Until(() => live!.Effects.IsCompleted && Ready() && Lines() == (fails ? "loud (normalize): could not be measured: see the Build Log" : string.Empty), "the measurement did not end");
        Assert.InRange(Key(), 1e-4, ceiling * 1.02);
    }

    // the instrument is heard before its first chain is made, which can wait for the build of a control, and it stays alone when that one cannot be made
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_instrument_alone_is_not_louder_than_the_target_of_its_normalize(bool fails)
    {
        string text = Held.Replace("gain -30 dB", "gain 0 dB", StringComparison.Ordinal).Replace("mode loudness\n  loudness -14", "peak -30", StringComparison.Ordinal);
        Builds(text);
        const double Ceiling = 0.0316;   // -30 dBFS
        TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        live!.BeforeEffects = () => hold.Task;
        Choose(text);
        Assert.InRange(Key(), Ceiling * 0.9, Ceiling * 1.02);
        Assert.Equal(LiveStage.Playable, live.StageOf(LiveTarget.Melody));
        live.BeforeEffects = null;
        if (fails) hold.SetException(new IOException("the disk is full"));
        else hold.SetResult();
        await Until(() => live.StageOf(LiveTarget.Melody) == (fails ? LiveStage.NoEffects : LiveStage.Ready), "the first chain did not end");
        Assert.InRange(Key(), Ceiling * 0.9, Ceiling * 1.02);
    }

    // in Fast the limiter of the second one is passed by, for its look-ahead: its ceiling stays when the first one is measured
    [Fact]
    public async Task A_normalize_that_is_passed_by_for_its_limiter_holds_the_keys()
    {
        Use(LiveEffectChoices.Fast);
        string text = Held.Replace("gain -30 dB", "gain 0 dB", StringComparison.Ordinal).Replace("  loudness -14", "  loudness -20", StringComparison.Ordinal)
            .Replace("from loud.audio -> audio", "from last.audio -> audio", StringComparison.Ordinal)
            .Replace("master out", "normalize last {\n  mode loudness\n  limit on\n  loudness -46\n  from loud.audio -> audio\n}\n\nmaster out", StringComparison.Ordinal);
        Builds(text);
        project!.Go.SetResult();
        Choose(text);
        await Until(() => live!.Effects.IsCompleted && Ready() && Left().Count == 2 && Lines().Contains("adds", StringComparison.Ordinal), "the first normalize did not come in");
        // the limiter of the master looks ahead too, so in Fast it is passed by as well
        Assert.Equal("last (normalize): adds 5.0 ms; out (master): adds 5.0 ms", Lines());
        Assert.InRange(Key(), 0.009, 0.01 * 1.02);
    }

    // two of them, and the second one has no measurement: the chain with the first comes in, and the second still holds the keys to its target
    [Fact]
    public async Task Of_two_normalizes_the_one_that_cannot_be_measured_holds_the_keys()
    {
        string text = Held.Replace("gain -30 dB", "gain 0 dB", StringComparison.Ordinal).Replace("  loudness -14", "  loudness -20", StringComparison.Ordinal)
            .Replace("from loud.audio -> audio", "from last.audio -> audio", StringComparison.Ordinal)
            .Replace("master out", "normalize last {\n  peak -40\n  from loud.audio -> audio\n}\n\nmaster out", StringComparison.Ordinal);
        Builds(text);
        project!.NoSoundOf = "loud";   // what the second one is measured on
        project.Go.SetResult();
        Choose(text);
        await Until(() => live!.Effects.IsCompleted && Ready() && Left().Count == 1, "the first normalize did not come in");
        Assert.Equal("last (normalize): could not be measured: see the Build Log", Lines());
        Assert.InRange(Key(), 0.009, 0.01 * 1.02);
    }

    // the normalize lifts this sound by many dB: the note that sounds keeps its level, the next one has the new one
    [Fact]
    public async Task The_level_does_not_change_within_a_note()
    {
        Choose(Quiet());
        await Until(Ready, "the keys wait for the build");
        float alone = Note(null);
        await Until(() => project!.Built == 1, "the normalize was not measured");
        float during = Note(() =>
        {
            project!.Go.TrySetResult();
            Assert.True(live!.Effects.Wait(TimeSpan.FromSeconds(30)), "the normalize was not made");
            Assert.Single(Left());   // made, and not heard yet
        });
        await Until(() => Left().Count == 0, "the normalize did not come in after the note");
        float after = Note(null);
        Assert.InRange(during / alone, 0.95f, 1.05f);
        Assert.True(after > alone * 2, $"the normalize is not heard after the note: {after} and {alone}");
    }

    // an edit while the chain with the normalize waits under a note: the one of the edit waits too
    [Fact]
    public async Task An_edit_under_a_note_does_not_let_the_normalize_in()
    {
        Choose(Quiet());
        await Until(Ready, "the keys wait for the build");
        float alone = Note(null);
        await Until(() => project!.Built == 1, "the normalize was not measured");
        float during = Note(() =>
        {
            project!.Go.TrySetResult();
            Assert.True(live!.Effects.Wait(TimeSpan.FromSeconds(30)), "the normalize was not made");
            Choose(Quiet(-13));
            Assert.True(live.Effects.Wait(TimeSpan.FromSeconds(30)), "the normalize of the edit was not made");
        });
        Assert.InRange(during / alone, 0.95f, 1.05f);
        await Until(() => Ready() && Left().Count == 0, "the normalize of the edit did not come in");
    }

    // two chains with a look-ahead, one of them twice as loud: both give the same frame of a sine at a time, so the level never goes under the lower one. 25 Hz over
    // a look-ahead of 20 ms is half a turn: chains that are that far apart would cancel
    [Fact]
    public void Within_the_fade_the_two_chains_give_the_same_moment()
    {
        const string Hold = "limiter hold {\n  lookahead 20\n  ceiling 0 dB\n}\n\n";
        (float before, float after, float least, _) = Faded(Hold + "volume soft {\n  gain -12 dB\n}\n", Hold + "volume soft {\n  gain -6 dB\n}\n");
        Assert.InRange(after / before, 1.9f, 2.1f);
        Assert.True(least > before * 0.97f, $"the level went down to {least} of {before}");
    }

    // half of a sound into a distortion is not half of what comes out: what is faded is the sound of the chains
    [Fact]
    public void Within_the_fade_a_distortion_is_not_louder_than_the_louder_chain()
    {
        const string Drive = "distortion hot {\n  drive 30 dB\n}\n\n";
        (float before, float after, _, float most) = Faded(Drive + "volume soft {\n  gain -12 dB\n}\n", Drive + "volume soft {\n  gain -11 dB\n}\n");
        Assert.True(most < Math.Max(before, after) * 1.03f, $"the level went up to {most}, with {before} before and {after} after");
    }

    // the gain of before is held to a low ceiling, the new measurement gives 29 dB more: a swell of half a second and not a jump, and never above the louder chain.
    // Worked out for this curve: 1.55 times in 40 ms at most
    [Fact]
    public void From_a_gain_that_was_held_to_a_measured_one_the_level_swells()
    {
        static Stages Loud(double peak, bool held)
        {
            Ample.Audio.Streaming.NormalizeGuard guard = new();
            if (held) guard.Hold();
            static string Values(string name) => name switch { "mode" => "peak", "peak" => "-1", "max_gain" => "20", _ => string.Empty };
            Ample.Audio.Streaming.IStreamingEffect made = Ample.Audio.Streaming.StreamingEffects.Normalize(
                Values, new Ample.Audio.Streaming.NormalizeAnalysis(peak, -20) { Guard = guard }, 2);
            return [("loud", made, new BlockMeter())];
        }

        // the sine is 8192 steps; the first gain was measured on a sound of 100
        List<float> tops = [];
        (float before, float after, float least, float most) = Faded(Loud(100, held: true), Loud(8192, held: false), firstMeasured: true, tops);
        Assert.InRange(after / before, 25f, 33f);
        Assert.True(least > before * 0.97f && most < after * 1.01f, $"the level went from {least} to {most}, with {before} before and {after} after");
        Assert.True(tops.Zip(tops.Skip(2)).Max(t => t.Second / t.First) < 1.7f, "the level jumps");
    }

    private static (float Before, float After, float Least, float Most) Faded(string first, string second) => Faded(Made(first), Made(second));

    private static Stages Made(string effects)
    {
        AmpleDocument doc = Parser.Parse("composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n" + effects, Spec, new ParseOptions());
        return
        [
            .. doc.Blocks.Select(node => (
                node.Name,
                Ample.Audio.Streaming.StreamingEffects.Create(
                    node.Type, FuseParameters.Of(node, Spec, songVersion: AmpleVersions.Of(doc)), Rate, 2, timing: FusePlan.TimingOf(doc, Rate))!,
                new BlockMeter())),
        ];
    }

    // a note that is held, and the chain with a measured block that comes in under it: the level before and after, the least and the most of 20 ms between them
    private static (float Before, float After, float Least, float Most) Faded(Stages first, Stages second, bool firstMeasured = false, List<float>? tops = null)
    {
        LiveShared engine = new(new Sine(), Rate);
        using LiveVoice voice = new(engine, Rate, 2, "fade");
        void Give(Stages stages, int way, bool measured, bool waits)
        {
            LiveVoice.LiveUse use = new();
            voice.Through(new FuseChainVoice(new LiveTap(voice.Hub, null, () => use.Ended, 0, use), stages), use, way, measured, waits);
        }

        float[] one = new float[882 * 2];   // 20 ms: half a turn, so its loudest sample is a top of the sine
        float Top()
        {
            Array.Clear(one);
            voice.Render(one, 882);
            return one.Max(Math.Abs);
        }

        Give(first, voice.AskWay(), firstMeasured, waits: false);
        voice.NoteOn(1, 60, 100, 0);
        for (int i = 0; i < 50; i++) Top();
        float before = Top(), least = float.MaxValue, most = 0, last = 0;
        Give(second, voice.AskWay(), measured: true, waits: true);
        for (int i = 0; i < 250; i++)   // five seconds
        {
            last = Top();
            tops?.Add(last);
            (least, most) = (Math.Min(least, last), Math.Max(most, last));
        }

        return (before, last, least, most);
    }

    private sealed class Sine : ISharedKeys
    {
        private long at;

        public long DelayFrames => 0;

        public bool InSong => false;

        public bool Sounds => true;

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

        public void Render(Span<float> stereo, int frames)
        {
            for (int i = 0; i < frames; i++, at++) stereo[i * 2] = stereo[(i * 2) + 1] = (float)(0.25 * Math.Sin(2 * Math.PI * 25 * at / Rate));
        }

        public void Dispose()
        {
        }
    }

    // the key is never let go: after three seconds the normalize fades in, without a step
    [Fact]
    public async Task Under_a_note_that_does_not_end_the_normalize_fades_in()
    {
        Choose(Held);
        await Until(Ready, "the keys wait for the build");
        await Until(() => project!.Built == 1, "the normalize was not measured");
        keys!.NoteOn(1, 72, 100, System.Diagnostics.Stopwatch.GetTimestamp());
        Assert.True(SpinWait.SpinUntil(() => Loudest(1) > 1e-4f, TimeSpan.FromSeconds(30)), "nothing was heard");
        for (int i = 0; i < 20; i++) Loudest(5);
        project!.Go.TrySetResult();
        await live!.Effects;
        float before = Loudest(5), last = before, step = 1;
        for (int i = 0; i < 100; i++)   // five seconds
        {
            float now = Loudest(5);
            step = Math.Max(step, now / last);
            last = now;
        }

        Assert.True(last > before * 2, $"the normalize is not heard: {last} and {before}");
        Assert.True(step < 1.8f, $"the level goes {step} times up within 50 ms");
        await Until(() => Left().Count == 0, "the panel still names the normalize");
    }

    // a changed value stays on the voice of a synth, with its normalize. Another device makes a new voice: it has the gain of the one before, with nothing built for it
    private void AnotherDevice() => device = output.AttachForTests(new AudioMix(48000, 2));

    private async Task Changed(bool another)
    {
        await Until(() => Ready() && (Lines().Length > 0) == another, "the gain was not kept");
        Assert.Equal(another ? "loud (normalize): measured on the sound before the change" : string.Empty, Lines());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_changed_synth_keeps_the_gain_of_the_normalize_until_it_is_measured_again(bool another)
    {
        project!.Go.SetResult();
        Choose(Loud(-20));
        await Until(() => Ready() && Lines() == string.Empty, "the normalize did not come in");
        float before = Key();
        project.Renew();
        int built = project.Built;
        if (another) AnotherDevice();
        Choose(Loud(-20).Replace("sustain 100 %", "sustain 99 %", StringComparison.Ordinal));
        await Changed(another);
        await Until(() => project.Built == built + 1, "the normalize was not measured again");
        Assert.InRange(Key() / before, 0.9f, 1.1f);
        project.Go.SetResult();
        await live!.Effects;
        await Until(() => Ready() && Lines() == string.Empty, "the new measurement did not come in");
        Assert.InRange(Key() / before, 0.9f, 1.1f);
    }

    [Theory]
    [InlineData("loudness -14", "loudness -20")]
    [InlineData("gain -30 dB", "gain -24 dB")]
    [InlineData("loudness -14", "limit on\n  loudness -14")]
    [InlineData("wave sine", "wave saw")]
    public async Task Another_way_does_not_take_the_gain_over(string from, string to)
    {
        project!.Go.SetResult();
        Choose(Held);
        await Until(() => Ready() && Lines() == string.Empty, "the normalize did not come in");
        project.Renew();
        AnotherDevice();
        Choose(Held.Replace("sustain 100 %", "sustain 99 %", StringComparison.Ordinal).Replace(from, to, StringComparison.Ordinal));
        await Until(() => Ready() && Lines().Length > 0, "the keys wait for the build");
        Assert.Equal("loud (normalize): waits for a build of the song", Lines());
    }

    [Fact]
    public async Task A_normalize_with_its_limiter_is_not_taken_over()
    {
        string text = Held.Replace("loudness -14", "limit on\n  loudness -14", StringComparison.Ordinal);
        project!.Go.SetResult();
        Choose(text);
        await Until(() => Ready() && Lines() == string.Empty, "the normalize did not come in");
        project.Renew();
        AnotherDevice();
        Choose(text.Replace("sustain 100 %", "sustain 99 %", StringComparison.Ordinal));
        await Until(() => Ready() && Lines().Length > 0, "the keys wait for the build");
        Assert.Equal("loud (normalize): waits for a build of the song", Lines());
    }

    // the gain is of the sound that was measured: a louder one is held to the loudest of that one, and a softer one keeps the whole gain
    [Theory]
    [InlineData("gain -20 dB", "gain 4 dB", false)]
    [InlineData("gain -20 dB", "gain 4 dB", true)]
    [InlineData("cutoff 120 Hz", "cutoff 8000 Hz", false)]
    [InlineData("cutoff 120 Hz", "cutoff 8000 Hz", true)]
    public async Task A_louder_synth_is_not_louder_than_the_measured_one(string from, string to, bool another)
    {
        // the second row: a filter that was nearly closed opens, so the normalize has tens of dB
        string start = Loud(-20);
        if (from.StartsWith("cutoff", StringComparison.Ordinal))
        {
            start = start.Replace("  sustain 100 %\n", string.Empty, StringComparison.Ordinal)
                .Replace("  wave sine\n", "  osc 1 { wave sine }\n  filter 1 { " + from + " }\n", StringComparison.Ordinal);
        }

        Builds(start);
        Assert.Contains(from, start, StringComparison.Ordinal);
        project!.Go.SetResult();
        Choose(start);
        await Until(() => Ready() && Lines() == string.Empty, "the normalize did not come in");
        float before = Key();
        project.Renew();
        if (another) AnotherDevice();
        Choose(start.Replace(from, to, StringComparison.Ordinal));
        await Changed(another);
        Assert.InRange(Key() / before, 0.8f, 1.05f);
    }

    // an effect that is changed, and one that is added behind it, are not heard before the normalize is measured: the panel says so while the keys are ready
    [Theory]
    [InlineData("loudness -14", "loudness -20")]
    [InlineData("from loud.audio -> audio\n}", "from echo.audio -> audio\n}\n\ndelay echo {\n  from loud.audio -> audio\n}")]
    public async Task An_effect_that_waits_for_the_measurement_is_told(string from, string to)
    {
        project!.Go.SetResult();
        Choose(Loud(-20));
        await Until(() => Ready() && Lines() == string.Empty, "the normalize did not come in");
        project.Renew();
        Assert.Contains(from, Loud(-20), StringComparison.Ordinal);
        Choose(Loud(-20).Replace(from, to, StringComparison.Ordinal));
        await Until(() => Ready() && Lines().Length > 0, "the panel says nothing of the effect that waits");
        Assert.Equal(LiveReasons.Before, Lines());
        Choose(Loud(-20));   // back: what is heard is what the song has
        await Until(() => Ready() && Lines() == string.Empty, "the panel still names the effects of before");
        Choose(Loud(-20).Replace(from, to, StringComparison.Ordinal));
        await Until(() => Ready() && Lines().Length > 0, "the panel says nothing the second time");
        project.Go.SetResult();
        await Until(() => Ready() && Lines() == string.Empty, "the new effects did not come in");
    }

    // the chain of before plays on, held to its loudest: the panel says that it is of the sound before, beside that it could not be made again. A build can throw, or
    // end without a sound
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_measurement_that_fails_after_a_value_of_a_kit_says_what_is_heard(bool noSound)
    {
        project!.Go.SetResult();
        Choose(Quiet());
        await Until(() => Ready() && Lines() == string.Empty, "the normalize did not come in");
        project.Renew();
        project.NoSound = noSound;
        if (noSound) project.Go.SetResult();
        else project.Go.SetException(new IOException("the disk is full"));
        string louder = Quiet().Replace("preset long-kick", "preset long-kick  level 12 dB", StringComparison.Ordinal);
        Builds(louder);
        Choose(louder);
        await Until(() => Lines().Length > 0, "nothing was said");
        await live!.Effects;
        Assert.Equal(LiveReasons.NotRenewed + "; loud (normalize): measured on the sound before the change", Lines());
        project.Renew();
        project.NoSound = false;
        project.Go.SetResult();
        Choose(louder);   // the same song again
        await Until(() => Ready() && Lines() == string.Empty, "a build that failed was not asked again");
    }

    // a kit keeps its voice and its chain when a value changes: the normalize that is heard is held too
    [Fact]
    public async Task A_louder_voice_of_a_kit_is_not_louder_than_the_measured_one()
    {
        project!.Go.SetResult();
        Choose(Quiet());
        await Until(() => Ready() && Lines() == string.Empty, "the normalize did not come in");
        float before = Note(null);
        project.Renew();
        string louder = Quiet().Replace("preset long-kick", "preset long-kick  level 12 dB", StringComparison.Ordinal);
        Builds(louder);
        Choose(louder);
        await Until(Ready, "the value did not come in");
        Assert.Empty(Left());
        Assert.InRange(Note(null) / before, 0.5f, 1.05f);
    }

    // about 6 dB of normalize at the lower one
    private static string Loud(int gain) => Held.Replace("gain -30 dB", "gain 0 dB", StringComparison.Ordinal)
        .Replace("sustain 100 %", $"sustain 100 %\n  gain {gain} dB", StringComparison.Ordinal);

    [Theory]
    [InlineData("gain -6 dB", "gain 6 dB", true)]
    [InlineData("", "gain -3 dB", true)]   // the first turn of a knob writes the value
    [InlineData("sustain 0 %", "sustain 100 %", true)]
    [InlineData("attack 900 ms", "attack 1 s", true)]
    [InlineData("filter 1 { cutoff 400 Hz }", "filter 1 { cutoff 2 kHz }", true)]
    [InlineData("filter 1 { cutoff 400 Hz }", "filter 1 { cutoff 400 Hz  resonance 40 % }", true)]
    [InlineData("filter 1 { cutoff 400 Hz }", "amp { attack 5 ms }", false)]
    [InlineData("filter 1 { type lowpass  cutoff 400 Hz }", "filter 1 { type highpass  cutoff 400 Hz }", false)]
    [InlineData("wave saw", "wave sine", false)]
    [InlineData("", "wave sine", false)]
    [InlineData("gain -6 dB", "gain auto(1:-6, 5:0)", false)]
    public void Only_numbers_keep_the_gain(string from, string to, bool keeps)
    {
        BlockNode Synth(string line) => Parser.Parse("composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nsynth s {\n  " + line + "\n}\n", Spec, new ParseOptions()).Blocks.Single();
        Assert.Equal(keeps, LiveMeasures.OnlyNumbers(Synth(from), Synth(to)));
    }

    [Fact]
    public void Silence_and_a_sound_too_short_to_measure_give_nothing_to_take_over()
    {
        LiveMeasures known = new();
        known.Learn("silent", "normalize", new Ample.Audio.Streaming.NormalizeAnalysis(0, -70));
        known.Learn("short", "normalize", new Ample.Audio.Streaming.NormalizeAnalysis(4000, null));
        Assert.False(known.Any);
        known.Learn("loud", "normalize", new Ample.Audio.Streaming.NormalizeAnalysis(4000, -20));
        Assert.True(known.Of("loud")!.Guard!.Held);
        Assert.Null(known.Of("silent"));
    }

    private string Lines() => string.Join("; ", Left());

    // a song with an error has no build, so what a row says of its sound would be of another one
    private static void Builds(string song) =>
        Assert.DoesNotContain(Parser.Parse(song, Spec, new ParseOptions()).Diagnostics, d => d.Severity == Severity.Error);

    // the loudest sample of a key of a second, from its start to its end; silent after it
    private float Key()
    {
        keys!.NoteOn(1, 72, 100, System.Diagnostics.Stopwatch.GetTimestamp());
        float most = 0;
        Assert.True(SpinWait.SpinUntil(() => (most = Loudest(1)) > 1e-4f, TimeSpan.FromSeconds(30)), "nothing was heard");
        most = Math.Max(most, Loudest(100));
        keys.NoteOff(1, 72, System.Diagnostics.Stopwatch.GetTimestamp());
        Loudest(200);
        return most;
    }

    private const string Held = """
        composition "way" { ample 4  tempo 120  master-seed 7 }

        midi-clip tune at 1 for 2 {
          notes "1:0:4:72:100 2:0:4:72:100"
        }

        synth sticks at 1 for 2 {
          wave sine
          sustain 100 %
          from tune.notes -> notes
        }

        volume soft {
          gain -30 dB
          from sticks.audio -> audio
        }

        normalize loud {
          mode loudness
          loudness -14
          from soft.audio -> audio
        }

        master out {
          from loud.audio -> audio
        }
        """;

    private static string Quiet(int loudness = -14) => Song().Replace("gain -6 dB", "gain -30 dB", StringComparison.Ordinal)
        .Replace("preset 909-snare  decay 120ms", "preset long-kick", StringComparison.Ordinal).Replace("loudness -14", $"loudness {loudness}", StringComparison.Ordinal);

    // the loudest sample of so many buffers of 10 ms
    private float Loudest(int buffers)
    {
        byte[] bytes = new byte[441 * 8];
        float most = 0;
        for (int i = 0; i < buffers; i++)
        {
            device!.Read(bytes, 0, bytes.Length);
            foreach (float s in System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes)) most = Math.Max(most, Math.Abs(s));
        }

        return most;
    }

    // the loudest sample of a note of half a second, of which something happens after a tenth; then until it is silent
    private float Note(Action? within)
    {
        float most = 0;
        void Read() => most = Math.Max(most, Loudest(1));
        keys!.NoteOn(10, 38, 127, System.Diagnostics.Stopwatch.GetTimestamp());
        Assert.True(SpinWait.SpinUntil(() => { Read(); return most > 0; }, TimeSpan.FromSeconds(30)), "nothing was heard");
        for (int i = 0; i < 10; i++) Read();
        within?.Invoke();
        for (int i = 0; i < 40; i++) Read();
        keys.NoteOff(10, 38, System.Diagnostics.Stopwatch.GetTimestamp());
        for (int i = 0; i < 400; i++) Read();
        return most;
    }

    [Fact]
    public async Task A_build_that_fails_leaves_the_other_effects()
    {
        project!.Go.SetException(new IOException("the disk is full"));
        Choose(Song());
        await Until(() => project.Built == 1, "the normalize was not measured");
        await live!.Effects;
        await Until(Ready, "the other effects were lost");
        Assert.Equal(["loud (normalize): could not be measured: see the Build Log"], Left());
        project.Renew();
        project.Go.SetResult();
        Choose(Song());   // the same song again
        await Until(() => Ready() && Left().Count == 0, "a build that failed was not asked again");
    }

    [Fact]
    public async Task Stop_of_the_song_leaves_the_build_of_the_keys_and_an_edit_ends_it()
    {
        Choose(Song());
        await Until(() => project!.Built == 1, "the normalize was not measured");
        FuseChainHost.CancelBuilds(project!);
        Assert.False(project!.Last.IsCancellationRequested);
        CancellationToken first = project.Last;
        Choose(Song(130));
        await Until(() => first.IsCancellationRequested, "the build of the older song runs on");
        await Until(() => project.Built == 2, "the song of now was not measured");
        CancellationToken second = project.Last;
        live!.EndBuilds(project);   // the project is closed
        await Until(() => second.IsCancellationRequested, "the build of a closed project runs on");
        Choose(Song(130));   // opened again, the same song
        await Until(() => project.Built == 3, "the song that was opened again was not measured");
        project.Go.SetResult();
        await Until(() => Ready() && Left().Count == 0, "the normalize did not come in");
    }

    // another number of the kit keeps the gain that was measured, with its ceiling, as under a knob: the level does not go up and down for it. Another sound has no gain
    // yet, so its normalize is left out. Neither waits for the build
    [Theory]
    [InlineData("decay 120ms", "decay 140ms", "loud (normalize): measured on the sound before the change")]
    [InlineData("preset 909-snare", "preset 808-snare", "loud (normalize): waits for a build of the song")]
    public async Task Effects_off_and_on_during_the_build_gives_the_other_effects_at_once(string from, string to, string said)
    {
        string other = Song().Replace(from, to, StringComparison.Ordinal);
        Assert.NotEqual(Song(), other);
        Builds(other);
        project!.Go.SetResult();
        Choose(Song());
        await Until(() => Ready() && Left().Count == 0, "the normalize did not come in");
        project.Renew();
        Use(LiveEffectChoices.Off);
        await Until(() => Ready() && live!.Effects.IsCompleted, "off was not heard");
        Choose(other);   // measured again
        await live!.Effects;
        Use(LiveEffectChoices.All);
        await Until(() => Ready() && Left().Count == 1, "the keys wait for the build");
        Assert.Equal([said], Left());
        project.Go.SetResult();
        await Until(() => Ready() && Left().Count == 0, "the normalize did not come in");
    }

    [Fact]
    public async Task Values_that_follow_each_other_ask_one_build_and_the_effects_stay()
    {
        project!.Go.SetResult();
        Choose(Song());
        await Until(() => Ready() && Left().Count == 0, "the normalize did not come in");
        int before = project.Built;
        live!.BeforeMeasuring = TimeSpan.FromSeconds(2);   // longer than the test needs for its values
        for (int decay = 121; decay <= 130; decay++)
        {
            Choose(Song(decay));
            Assert.Empty(Left());
        }

        await Until(() => project.Built > before, "the last value was not measured");
        await Until(Ready, "the last value did not come in");
        await live.Effects;
        Assert.Empty(Left());
        Assert.Equal(before + 1, project.Built);
    }

    [Fact]
    public async Task A_long_wait_is_said_in_the_log()
    {
        Func<string, string, BuildRun?>? log = FuseChainHost.OpenLog;
        TaskCompletionSource said = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            FuseChainHost.OpenLog = (block, kind) =>
            {
                if (kind == "Live") said.TrySetResult();
                return null;
            };
            live!.SlowWay = TimeSpan.FromMilliseconds(200);
            Choose(Song());
            await said.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally
        {
            FuseChainHost.OpenLog = log;
        }
    }

    [Fact]
    public async Task A_build_that_throws_says_once_in_the_log_why_and_does_not_stay_open()
    {
        Func<string, string, BuildRun?>? before = FuseChainHost.OpenLog;
        BuildLog log = new();
        System.Collections.Concurrent.ConcurrentQueue<BuildRun> runs = new();
        string file = Path.Combine(folder, "person", "takes", "soft.wav");
        try
        {
            FuseChainHost.OpenLog = (block, kind) =>
            {
                BuildRun run = log.Begin(block, kind, DateTimeOffset.UtcNow);
                if (kind == "Fuse") runs.Enqueue(run);
                return run;
            };
            project!.Throws = new IOException($"the disk is full: {file}");
            project.Go.SetResult();
            Choose(Song());
            await Until(() => !runs.IsEmpty && runs.All(r => r.Ended), "no build ended");
        }
        finally
        {
            FuseChainHost.OpenLog = before;
        }

        BuildLogLine[] said = [.. log.LinesAfter(0).Where(l => l.Level == "error")];
        Assert.Equal(runs.Count, said.Length);
        Assert.All(said, l => Assert.Equal($"Build failed: the disk is full: {file}", l.Text));
        try
        {
            UserFolderText.HomeForTest = Path.Combine(folder, "person");
            Assert.DoesNotContain("person", UserFolderText.InText(said[0].Text), StringComparison.Ordinal);   // what the panel shows
        }
        finally
        {
            UserFolderText.HomeForTest = null;
        }
    }

    // the project; what is built for a measurement ends when the test lets it
    private sealed class SlowBuild(IFuseProject inner) : IFuseProject
    {
        private int built;

        public TaskCompletionSource Go { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Gets what can end the last build.</summary>
        public CancellationToken Last { get; private set; }

        /// <summary>Gets or sets a value indicating whether a build ends without a sound, as one of a song with an error does.</summary>
        public bool NoSound { get; set; }

        /// <summary>Gets or sets the block of which a build ends without a sound, or null.</summary>
        public string? NoSoundOf { get; set; }

        /// <summary>Gets or sets what a build throws, or null.</summary>
        public Exception? Throws { get; set; }

        public void Renew() => Go = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Built => Volatile.Read(ref built);

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public AmpleDocument ParseForPlay(string text) => inner.ParseForPlay(text);

        public async Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null)
        {
            Last = cancellationToken;
            Interlocked.Increment(ref built);
            await Go.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (Throws is { } error) throw error;
            if (NoSound || block == NoSoundOf) return (null, "nothing was built");
            return await inner.BuildBlockAsync(songPath, text, block, port, cancellationToken, run).ConfigureAwait(false);
        }

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);
    }
}
