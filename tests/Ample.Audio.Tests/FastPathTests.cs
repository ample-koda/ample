using System.Runtime.InteropServices;
using Ample.Audio.Streaming;

namespace Ample.Core.Tests;

/// <summary>
/// The fast paths of the reverb, the chorus and the flanger against their plain loops (<see cref="StreamingEffects.PlainOnly"/>): every sample and every number of the
/// state the same to the bit, in floats and in the whole numbers of ample 1 and 2.
/// </summary>
public sealed class FastPathTests
{
    private const int Part = 7000;   // frames of each kind of signal: longer than every ring at 44.1 kHz
    private static readonly int[] Buffers = [1, 7, 128, 441, 4096];

    public static TheoryData<string, string, string> Effects => new()
    {
        { "reverb", "size=50;decay=60;mix=25", "size=50;decay=90;mix=80" },
        { "reverb", "size=1;decay=95;mix=100", "size=1;decay=0;mix=0" },
        { "reverb", "size=80;decay=40;mix=50;rounding=legacy", "size=80;decay=10;mix=20;rounding=legacy" },
        { "chorus", "depth=5;period=1500;mix=50", "depth=5;period=900;mix=10" },
        { "chorus", "depth=15;period=100;mix=100", "depth=15;period=333.33;mix=70" },
        { "flanger", "depth=2;period=2000;feedback=50;mix=50", "depth=2;period=700;feedback=90;mix=100" },
        { "flanger", "depth=3;period=101.01;feedback=0;mix=33.33", "depth=3;period=100;feedback=45;mix=33.33" },
    };

    private static StreamTiming Timing(int rate, bool floats) => new(1, rate * 2, rate, rate, 4, floats ? 4 : 1, floats, floats);

    private static IStreamingEffect Twin(string type, string values, int rate, int channels, bool floats, bool plain, StreamTiming? timing = null)
    {
        IStreamingEffect twin = StreamingEffects.Create(type, RetuneTests.Text(values), rate, channels, timing: timing ?? Timing(rate, floats))
            ?? throw new InvalidOperationException("no twin for " + type);
        Assert.Equal(floats, twin is IFloatStreamingEffect f && f.TakesFloat(true));
        if (plain) Assert.True(StreamingEffects.PlainOnly(twin), type + " has no fast path");
        return twin;
    }

    // noise, then full scale from side to side, then a short sound and its tail in silence; the floats also go over full scale, under the smallest step and to -0
    private static float[] Signal(int channels, bool floats)
    {
        float[] x = new float[4 * Part * channels];
        ulong s = 11;
        for (int i = 0; i < x.Length; i++)
        {
            s = (s * 6364136223846793005UL) + 1442695040888963407UL;
            int noise = (int)((s >> 33) % 65536) - 32768, frame = i / channels;
            float v = frame < Part ? noise : frame < 2 * Part ? (frame / 50 % 2 == 0 ? 32767 : -32768) : frame < (2 * Part) + 400 ? noise / 3 : 0;
            if (floats) v = v == 0 ? (frame % 3 == 0 ? -0f : 0f) : ((v * 1.7f) + (noise / 65536f)) / 32768f;
            x[i] = v;
        }

        return x;
    }

    // the frames [from, to) in buffers of n; what comes out as its bits
    private static int[] Run(IStreamingEffect twin, float[] input, int from, int to, int n, int channels, long place)
    {
        bool floats = twin is IFloatStreamingEffect f && f.TakesFloat(true);
        float[] x = input[(from * channels)..(to * channels)];
        int[] steps = floats ? [] : [.. x.Select(v => (int)v)];
        for (int at = 0, count; at < to - from; at += count)
        {
            count = Math.Min(n, to - from - at);
            if (floats) ((IFloatStreamingEffect)twin).ProcessFloat(x.AsSpan(at * channels, count * channels), count, place + at);
            else twin.Process(steps.AsSpan(at * channels, count * channels), count, place + at);
        }

        return floats ? MemoryMarshal.Cast<float, int>(x).ToArray() : steps;
    }

    private static void Same(int[] want, int[] got, string what)
    {
        int at = want.AsSpan().CommonPrefixLength(got);
        Assert.True(at == want.Length && want.Length == got.Length, at < want.Length ? $"{what}: sample {at} is {got[at]:x8} and not {want[at]:x8}" : what + ": another length");
    }

    private static void SameState(IStreamingEffect want, IStreamingEffect got) =>
        Assert.True(((IStatefulEffect)want).SaveState().AsSpan().SequenceEqual(((IStatefulEffect)got).SaveState()), "the states differ");

    [Theory]
    [MemberData(nameof(Effects))]
    public void Every_sample_and_the_state_are_the_plain_loops_in_every_buffer_size(string type, string values, string after)
    {
        Assert.NotEqual(values, after);
        foreach (int rate in new[] { 44100, 48000, 96000 })
        {
            foreach ((int channels, bool floats) in new[] { (1, false), (2, false), (1, true), (2, true) })
            {
                float[] x = Signal(channels, floats);
                IStreamingEffect plain = Twin(type, values, rate, channels, floats, plain: true);
                int[] want = Run(plain, x, 0, 4 * Part, 441, channels, 0);
                foreach (int n in Buffers)
                {
                    IStreamingEffect fast = Twin(type, values, rate, channels, floats, plain: false);
                    Same(want, Run(fast, x, 0, 4 * Part, n, channels, 0), $"{type} {values}, {rate} Hz, {channels} channels, floats {floats}, buffers of {n}");
                    SameState(plain, fast);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Effects))]
    public void New_values_halfway_a_jump_and_a_saved_state_give_what_the_plain_loop_gives(string type, string values, string after)
    {
        foreach ((int channels, bool floats) in new[] { (1, false), (2, false), (1, true), (2, true) })
        {
            float[] x = Signal(channels, floats);
            int half = (2 * Part) + 133;
            foreach (int n in new[] { 7, 128, 441 })
            {
                IStreamingEffect plain = Twin(type, values, 44100, channels, floats, plain: true), fast = Twin(type, values, 44100, channels, floats, plain: false);
                // from before the first frame of the take, as the player hands it with a look-ahead
                Same(Run(plain, x, 0, half, n, channels, -300), Run(fast, x, 0, half, n, channels, -300), "from frame -300");

                // new values: the ramp of 256 frames ends inside a buffer
                Assert.True(((IRetunableEffect)plain).TryRetune(Twin(type, after, 44100, channels, floats, plain: false)));
                Assert.True(((IRetunableEffect)fast).TryRetune(Twin(type, after, 44100, channels, floats, plain: false)));
                Same(Run(plain, x, half, half + 1000, n, channels, half - 300), Run(fast, x, half, half + 1000, n, channels, half - 300), "after new values");
                SameState(plain, fast);

                // the state of one path in the other, both ways
                long[] ofPlain = ((IStatefulEffect)plain).SaveState(), ofFast = ((IStatefulEffect)fast).SaveState();
                ((IStatefulEffect)plain).RestoreState(ofFast);
                ((IStatefulEffect)fast).RestoreState(ofPlain);
                Same(Run(plain, x, half + 1000, 4 * Part, n, channels, half + 700), Run(fast, x, half + 1000, 4 * Part, n, channels, half + 700), "from the other's state");

                // a jump
                plain.Reset();
                fast.Reset();
                Same(Run(plain, x, 0, Part, n, channels, 1_234_567), Run(fast, x, 0, Part, n, channels, 1_234_567), "after a jump");
                SameState(plain, fast);
            }
        }
    }

    [Theory]
    [InlineData("reverb", "size=50;decay=60;mix=auto(1:0, 2:100)")]
    [InlineData("chorus", "depth=5;period=1500;mix=auto(1:0, 2:100)")]
    [InlineData("flanger", "depth=2;period=2000;feedback=50;mix=auto(1:0, 2:100)")]
    public void A_curve_on_the_mix_is_played_by_the_plain_loop(string type, string values)
    {
        foreach (bool floats in new[] { false, true })
        {
            float[] x = Signal(2, floats);
            int[] want = Run(Twin(type, values, 44100, 2, floats, plain: true), x, 0, 4 * Part, 441, 2, 0);
            Same(want, Run(Twin(type, values, 44100, 2, floats, plain: false), x, 0, 4 * Part, 128, 2, 0), type);
            Assert.NotEqual(want, Run(Twin(type, values.Replace("auto(1:0, 2:100)", "100", StringComparison.Ordinal), 44100, 2, floats, plain: false), x, 0, 4 * Part, 128, 2, 0));
        }
    }

    [Fact]
    public void A_twin_at_another_rate_than_the_song_has_the_fast_path_too()
    {
        StreamTiming off = new(1, 88200, 44100, 48000, 4, 4, true, true);
        float[] x = Signal(2, true);
        IStreamingEffect plain = Twin("reverb", "size=50;decay=60;mix=25", 48000, 2, true, plain: true, off), fast = Twin("reverb", "size=50;decay=60;mix=25", 48000, 2, true, plain: false, off);
        Same(Run(plain, x, 0, 4 * Part, 441, 2, 0), Run(fast, x, 0, 4 * Part, 441, 2, 0), "reverb at 48 kHz in a song of 44.1 kHz");
    }
}
