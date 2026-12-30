using Ample.Audio.Streaming;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 3 of plan/pulse/segments-on-demand.md: a twin whose state can be saved and put back (<see cref="IStatefulEffect"/>). A twin made again from the
/// same values that gets the saved state gives, bit for bit, the frames the saved twin goes on to make.
/// </summary>
public sealed class EffectStateTests(ITestOutputHelper output)
{
    private const int Rate = 44100;
    private const int Channels = 2;

    /// <summary>Every twin that saves its state: type, values (the old values of the retune rows), and whether it has a memory that the signal must have filled.</summary>
    public static TheoryData<string, string, bool> Twins => new()
    {
        { "eq", "low=6;mid=-4;high=3", true },
        { "delay", "time=250;feedback=35;mix=50", true },
        { "filter", "type=lowpass;cutoff=800", true },
        { "filter", "type=highpass;cutoff=300", true },
        { "peq", "band1_gain=6;band2_gain=-4;band2_hz=500", true },
        { "compressor", "threshold=-30;ratio=4", true },
        { "compressor", "mode=nectar;threshold=-30;ratio=4", true },
        { "compressor", "reduction=db;knee=6;threshold=-30;ratio=4", true },
        { "gate", "threshold=-40;hold=80;release=150", true },
        { "deesser", "threshold=-50;ratio=4", true },
        { "pitch", "method=repsycho;semitones=-7.5;threshold=-20;hold=60;mix=70", true },
        { "deesser", "model=mda;threshold=-50;frequency=4000;drive=6", true },
        { "bitcrusher", "bits=8;downsample=11;mix=100", true },
        { "distortion", "drive=12;level=0;mix=100", true },
        { "phaser", "stages=4;period=2500;mix=50", true },
        { "chorus", "depth=5;period=1500;mix=50", true },
        { "flanger", "depth=2;period=2000;feedback=50;mix=50", true },
        { "reverb", "size=50%;decay=60%;mix=25%", true },
        { "limiter", "ceiling=-6;release=100", true },
        { "master", "ceiling=-6;release=100", true },
        { "volume", "gain=-3 dB", false },
        { "pan", "pan=-10", false },
        { "width", "width=100", false },
    };

    [Theory]
    [MemberData(nameof(Twins))]
    public void A_twin_that_gets_the_saved_state_goes_on_exactly_as_the_saved_one(string type, string values, bool memory)
    {
        int cut = (int)(1.3 * Rate) + 17, frames = 3 * Rate;
        int[] input = RetuneTests.Signal(frames, 11);
        int[] first = (int[])input.Clone();
        IStreamingEffect a = RetuneTests.Make(type, values);
        IStatefulEffect sa = Assert.IsAssignableFrom<IStatefulEffect>(a);
        RetuneTests.Run(a, first, 0, cut);
        long[] saved = sa.SaveState();
        output.WriteLine($"{type} ({values}): {saved.Length} longs, {saved.Length * 8 / 1024.0:F1} KiB at {Rate} Hz");
        int[] rest = (int[])input.Clone();
        Array.Copy(first, rest, cut * Channels);   // what the saved twin made so far (the rest of the input is still the input)
        RetuneTests.Run(a, rest, cut, frames);

        IStreamingEffect b = RetuneTests.Make(type, values);
        ((IStatefulEffect)b).RestoreState(saved);
        int[] restored = (int[])input.Clone();
        RetuneTests.Run(b, restored, cut, frames);
        Assert.Equal(rest[(cut * Channels)..], restored[(cut * Channels)..]);

        // the saved state is a copy: a twin that goes on does not change it
        Assert.Equal(saved, saved.ToArray());
        long[] later = sa.SaveState();
        Assert.NotSame(saved, later);
        if (memory) Assert.NotEqual(saved, later);

        if (memory)
        {
            // and the test can fail: a twin made again without the state does not make the same frames
            int[] cold = (int[])input.Clone();
            RetuneTests.Run(RetuneTests.Make(type, values), cold, cut, frames);
            Assert.NotEqual(rest[(cut * Channels)..], cold[(cut * Channels)..]);
        }
    }

    private static void RunKeyed(IKeyedStreamingEffect fx, int[] buffer, int[] key, int from, int to)
    {
        for (int at = from; at < to; at += 441)
        {
            int n = Math.Min(441, to - at);
            fx.Process(buffer.AsSpan(at * Channels, n * Channels), key.AsSpan(at * Channels, n * Channels), n, at);
        }
    }

    [Fact]
    public void A_keyed_compressor_that_gets_the_saved_state_listens_to_the_key_exactly_as_the_saved_one()
    {
        const string Values = "threshold=-30;ratio=4;keyFilter=500";
        int cut = (int)(1.3 * Rate) + 17, frames = 3 * Rate;
        int[] input = RetuneTests.Signal(frames, 11), key = RetuneTests.Signal(frames, 29);
        IKeyedStreamingEffect Make() => Assert.IsAssignableFrom<IKeyedStreamingEffect>(
            StreamingEffects.Create("compressor", RetuneTests.Text(Values), Rate, Channels, keyed: true));
        IKeyedStreamingEffect a = Make();
        int[] first = (int[])input.Clone();
        RunKeyed(a, first, key, 0, cut);
        long[] saved = ((IStatefulEffect)a).SaveState();
        output.WriteLine($"keyed compressor: {saved.Length} longs");
        int[] rest = (int[])input.Clone();
        Array.Copy(first, rest, cut * Channels);
        RunKeyed(a, rest, key, cut, frames);

        IKeyedStreamingEffect b = Make();
        ((IStatefulEffect)b).RestoreState(saved);
        int[] restored = (int[])input.Clone();
        RunKeyed(b, restored, key, cut, frames);
        Assert.Equal(rest[(cut * Channels)..], restored[(cut * Channels)..]);

        // the key's low-pass memory and the envelope are in the state: a twin made again without it does not make the same frames
        int[] cold = (int[])input.Clone();
        RunKeyed(Make(), cold, key, cut, frames);
        Assert.NotEqual(rest[(cut * Channels)..], cold[(cut * Channels)..]);
    }

    [Theory]
    [MemberData(nameof(Twins))]
    public void A_state_of_another_shape_is_refused_and_changes_nothing(string type, string values, bool memory)
    {
        _ = memory;
        IStatefulEffect fx = (IStatefulEffect)RetuneTests.Make(type, values);
        long[] own = fx.SaveState();
        Assert.Throws<ArgumentException>(() => fx.RestoreState(new long[own.Length + 1]));
        Assert.Throws<ArgumentException>(() => fx.RestoreState(own.Length == 0 ? [1L] : own[..^1]));
        Assert.Equal(own, fx.SaveState());
    }

    [Theory]
    [InlineData("delay", "time=250;feedback=35;mix=30", "time=250;feedback=60;mix=70")]
    [InlineData("volume", "gain=-3 dB", "gain=4 dB;left_gain=-2 dB")]
    [InlineData("reverb", "size=50%;decay=60%;mix=25%", "size=50%;decay=80%;mix=60%")]
    public void A_ramp_in_progress_after_a_retune_is_part_of_the_state(string type, string before, string after)
    {
        int cut = Rate + 100, frames = 2 * Rate;   // 100 frames after the retune of a ramp of 256 frames
        int[] input = RetuneTests.Signal(frames, 3);
        int[] x = (int[])input.Clone();
        IStreamingEffect a = RetuneTests.Make(type, before);
        RetuneTests.Run(a, x, 0, Rate);
        Assert.True(((IRetunableEffect)a).TryRetune(RetuneTests.Make(type, after)));
        RetuneTests.Run(a, x, Rate, cut);
        long[] saved = ((IStatefulEffect)a).SaveState();
        RetuneTests.Run(a, x, cut, frames);

        // the new twin comes from the OLD values: the retuned values and the ramp are in the state
        IStreamingEffect b = RetuneTests.Make(type, before);
        ((IStatefulEffect)b).RestoreState(saved);
        int[] y = (int[])input.Clone();
        RetuneTests.Run(b, y, cut, frames);
        Assert.Equal(x[(cut * Channels)..], y[(cut * Channels)..]);
    }

    private static short[][] Pcm(int frames, int seed, int channels, int amplitude)
    {
        System.Random random = new(seed);
        short[][] pcm = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        for (int i = 0; i < frames; i++)
        {
            // a voice that comes and goes (so the envelopes, the unvoiced detector and the noise are all moving at the cut)
            double gate = (i / (Rate / 4)) % 3 == 2 ? 0.05 : 1;
            for (int c = 0; c < channels; c++) pcm[c][i] = (short)(((random.NextDouble() - 0.5) * amplitude * gate) + (Math.Sin(i * 0.05 * (c + 1)) * amplitude / 4));
        }

        return pcm;
    }

    private static IKeyedStreamingEffect MakeVocoder(VocoderInput input, string values) => Assert.IsAssignableFrom<IKeyedStreamingEffect>(
        StreamingEffects.Vocoder(RetuneTests.Text(values), input, Channels));

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_vocoder_that_gets_the_saved_state_goes_on_exactly_as_the_saved_one()
    {
        const string Values = "bands=16;mix=80;sibilance=50;gain=-3";
        int frames = 4 * Rate, cut = Rate + 4321;
        short[][] voice = Pcm(frames, 5, 2, 12000), carrier = Pcm(frames, 9, 2, 9000);
        VocoderInput input = VocoderInput.Measure(voice, carrier, Rate, RetuneTests.Text(Values), 0);
        int[] key = new int[frames * Channels], source = new int[frames * Channels];
        for (int i = 0; i < frames; i++)
        {
            for (int c = 0; c < Channels; c++)
            {
                key[(i * Channels) + c] = voice[c][i];
                source[(i * Channels) + c] = carrier[c][i];
            }
        }

        IKeyedStreamingEffect a = MakeVocoder(input, Values);
        int[] first = (int[])source.Clone();
        RunKeyed(a, first, key, 0, cut);
        long[] saved = ((IStatefulEffect)a).SaveState();
        output.WriteLine($"vocoder: {saved.Length} longs, {saved.Length * 8 / 1024.0:F1} KiB");
        int[] rest = (int[])source.Clone();
        Array.Copy(first, rest, cut * Channels);
        RunKeyed(a, rest, key, cut, frames);

        IKeyedStreamingEffect b = MakeVocoder(input, Values);
        ((IStatefulEffect)b).RestoreState(saved);
        int[] restored = (int[])source.Clone();
        RunKeyed(b, restored, key, cut, frames);
        Assert.Equal(rest[(cut * Channels)..], restored[(cut * Channels)..]);

        // a twin made again without the state (the cold start the build never has) does not make the same frames
        int[] cold = (int[])source.Clone();
        RunKeyed(MakeVocoder(input, Values), cold, key, cut, frames);
        Assert.NotEqual(rest[(cut * Channels)..], cold[(cut * Channels)..]);

        // the state is a copy, and one of another shape is refused
        Assert.NotEqual(saved, ((IStatefulEffect)a).SaveState());
        Assert.Throws<ArgumentException>(() => ((IStatefulEffect)b).RestoreState(saved[..^1]));
    }
}
