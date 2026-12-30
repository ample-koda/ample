using Ample.Audio.Streaming;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 2 of plan/pulse/segments-on-demand.md: a twin takes new values and keeps what rings (<see cref="IRetunableEffect"/>). The same values change
/// nothing; new values keep the tail that a twin made again would cut, and reach the new twin's output once the input has filled its memory (H1); a
/// change that needs another shape of state is refused and leaves the twin untouched.
/// </summary>
public sealed class RetuneTests
{
    private const int Rate = 44100;
    private const int Channels = 2;

    /// <summary>The twins that retune: type, the old values, the new values, and how long the new state needs to reach the new twin's (H1).</summary>
    public static TheoryData<string, string, string, int> Changes => new()
    {
        { "eq", "low=6;mid=-4;high=3", "low=-3;mid=2;high=8", 100 },
        { "delay", "time=250;feedback=35", "time=250;feedback=60;mix=50", 10000 },
        { "filter", "type=lowpass;cutoff=800", "type=lowpass;cutoff=3000", 200 },
        { "filter", "type=highpass;cutoff=300", "type=highpass;cutoff=1500", 200 },
        { "filter", "model=ladder;type=lowpass;cutoff=800;resonance=30", "model=ladder;type=lowpass;cutoff=3000;resonance=50;drive=20", 400 },
        { "peq", "band1_gain=6;band2_gain=-4;band2_hz=500", "band1_gain=-5;band2_gain=7;band2_hz=900", 400 },
        { "compressor", "threshold=-30;ratio=4", "threshold=-22;ratio=8;makeup=3", 1500 },
        { "compressor", "mode=nectar;threshold=-30;ratio=4", "mode=nectar;threshold=-22;ratio=8;makeup=3;knee=2", 1500 },
        { "compressor", "reduction=db;threshold=-30;ratio=4", "reduction=db;threshold=-22;ratio=8;makeup=3;knee=6", 1500 },
        { "gate", "threshold=-40;hold=80;release=150", "threshold=-30;hold=40;release=300", 1500 },
        { "deesser", "threshold=-50;ratio=4", "threshold=-42;ratio=8", 1500 },
        { "bitcrusher", "bits=8;downsample=11;mix=100", "bits=5;downsample=11;mix=80", 200 },
        { "distortion", "drive=12;level=0;mix=100", "drive=24;level=-6;mix=60", 200 },
        { "phaser", "stages=4;period=2500;mix=50", "stages=4;period=1200;mix=80", 1500 },
        { "chorus", "depth=5;period=1500;mix=50", "depth=5;period=900;mix=30", 400 },
        { "flanger", "depth=2;period=2000;feedback=50;mix=50", "depth=2;period=1000;feedback=70;mix=70", 1500 },
        { "reverb", "size=50%;decay=60%;mix=25%", "size=50%;decay=80%;mix=40%", 30000 },
        { "limiter", "ceiling=-6;release=100", "ceiling=-12;release=300", 1000 },
        { "galactic", "replace=60;brightness=70;bigness=30;mix=70", "replace=85;brightness=40;bigness=30;mix=100", 30000 },
    };

    /// <summary>The twins without a memory of their own (the position only): the new values are the new twin's after the ramp of 256 frames.</summary>
    public static TheoryData<string, string, string> Stateless => new()
    {
        { "volume", "gain=-3 dB", "gain=4 dB;left_gain=-2 dB" },
        { "pan", "pan=-10", "pan=20" },
        { "width", "width=100", "width=170" },
    };

    internal static Func<string, string> Text(string values)
    {
        Dictionary<string, string> map = values.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);
        return name => map.GetValueOrDefault(name) ?? string.Empty;
    }

    internal static IStreamingEffect Make(string type, string values) =>
        StreamingEffects.Create(type, Text(values), Rate, Channels) ?? throw new InvalidOperationException("no twin for " + type);

    // a tone with an envelope every half second plus a little noise, from a seed
    internal static int[] Signal(int frames, ulong seed)
    {
        int[] x = new int[frames * Channels];
        ulong s = seed;
        for (int i = 0; i < frames; i++)
        {
            s = (s * 6364136223846793005UL) + 1442695040888963407UL;
            int v = (int)(12000 * Math.Exp(-(i % (Rate / 2)) / (Rate * 0.08)) * Math.Sin(2 * Math.PI * 220 * i / Rate)) + (int)((s >> 33) % 2001) - 1000;
            x[2 * i] = v;
            x[(2 * i) + 1] = -v / 2;
        }

        return x;
    }

    // runs frames [from, to) of the input through the twin in buffers of 441 frames, in place
    internal static void Run(IStreamingEffect fx, int[] buffer, int from, int to)
    {
        for (int at = from; at < to; at += 441)
        {
            int n = Math.Min(441, to - at);
            fx.Process(buffer.AsSpan(at * Channels, n * Channels), n);
        }
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public void The_same_values_change_nothing(string type, string before, string after, int settleMs)
    {
        _ = after;
        _ = settleMs;
        int frames = 4 * Rate, cut = (Rate * 3 / 2) + 17;
        int[] plain = Signal(frames, 3), retuned = (int[])plain.Clone();
        IStreamingEffect a = Make(type, before), b = Make(type, before);
        Run(a, plain, 0, frames);
        Run(b, retuned, 0, cut);
        Assert.True(((IRetunableEffect)b).TryRetune(Make(type, before)));
        Run(b, retuned, cut, frames);
        Assert.Equal(plain, retuned);
    }

    [Theory]
    [MemberData(nameof(Changes))]
    [Trait("Speed", "Slow")]
    public void New_values_keep_the_state_and_reach_the_new_twin(string type, string before, string after, int settleMs)
    {
        int cut = 2 * Rate, frames = cut + (settleMs * Rate / 1000) + Rate;
        int[] input = Signal(frames, 5);
        int[] retuned = (int[])input.Clone(), remade = (int[])input.Clone(), reference = (int[])input.Clone();
        IStreamingEffect a = Make(type, before);
        Run(a, retuned, 0, cut);
        Assert.True(((IRetunableEffect)a).TryRetune(Make(type, after)));
        Run(a, retuned, cut, frames);
        IStreamingEffect fresh = Make(type, after);   // what a remake plays: the new values from an empty state
        Run(fresh, remade, cut, frames);
        Run(Make(type, after), reference, 0, frames);   // the new values over the whole input

        // the state was kept: right after the change the retuned twin is not the remade one
        int differ = Enumerable.Range(cut * Channels, Rate / 10 * Channels).Count(i => retuned[i] != remade[i]);
        Assert.True(differ > 0, "the retuned twin sounds like one made again: its state was dropped");

        // and after the memory it is the new twin exactly (the last second)
        int last = (frames - Rate) * Channels;
        Assert.Equal(reference[last..], retuned[last..]);
    }

    [Fact]
    public void A_delay_of_another_length_is_refused_and_the_twin_is_untouched()
    {
        int frames = 3 * Rate, cut = Rate + 5;
        int[] plain = Signal(frames, 9), tried = (int[])plain.Clone();
        IStreamingEffect a = Make("delay", "time=250;feedback=35"), b = Make("delay", "time=250;feedback=35");
        Run(a, plain, 0, frames);
        Run(b, tried, 0, cut);
        Assert.False(((IRetunableEffect)b).TryRetune(Make("delay", "time=300;feedback=35")));
        Assert.False(((IRetunableEffect)b).TryRetune(Make("eq", "low=6")));
        Run(b, tried, cut, frames);
        Assert.Equal(plain, tried);
    }

    [Theory]
    [MemberData(nameof(Stateless))]
    public void A_twin_without_memory_keeps_the_same_values_and_is_the_new_twin_after_the_ramp(string type, string before, string after)
    {
        int frames = 2 * Rate, cut = Rate + 17;
        int[] plain = Signal(frames, 3), same = (int[])plain.Clone(), changed = (int[])plain.Clone(), reference = (int[])plain.Clone();
        Run(Make(type, before), plain, 0, frames);
        IStreamingEffect a = Make(type, before), b = Make(type, before);
        Run(a, same, 0, cut);
        Assert.True(((IRetunableEffect)a).TryRetune(Make(type, before)));
        Run(a, same, cut, frames);
        Assert.Equal(plain, same);
        Run(b, changed, 0, cut);
        Assert.True(((IRetunableEffect)b).TryRetune(Make(type, after)));
        Run(b, changed, cut, frames);
        Run(Make(type, after), reference, 0, frames);
        int settled = (cut + 256) * Channels;
        Assert.Equal(reference[settled..], changed[settled..]);
        Assert.NotEqual(plain[(cut * Channels)..], changed[(cut * Channels)..]);
    }

    /// <summary>The values that multiply the sound directly: a large change of them, with the rest as it was.</summary>
    public static TheoryData<string, string, string> Ramped => new()
    {
        { "volume", "gain=-20 dB", "gain=6 dB" },
        { "volume", "gain=0 dB;left_gain=-30 dB", "gain=0 dB;left_gain=0 dB" },
        { "pan", "pan=-100", "pan=100" },
        { "width", "width=0", "width=200" },
        { "compressor", "threshold=-30;ratio=4;makeup=0", "threshold=-30;ratio=4;makeup=12" },
        { "compressor", "mode=nectar;threshold=-30;ratio=4;makeup=0", "mode=nectar;threshold=-30;ratio=4;makeup=12" },
        { "distortion", "drive=12;level=-24;mix=0", "drive=12;level=0;mix=100" },
        { "delay", "time=250;feedback=35;mix=0", "time=250;feedback=35;mix=100" },
        { "reverb", "size=50%;decay=60%;mix=0%", "size=50%;decay=60%;mix=100%" },
        { "chorus", "depth=5;period=1500;mix=0", "depth=5;period=1500;mix=100" },
        { "flanger", "depth=2;period=2000;feedback=50;mix=0", "depth=2;period=2000;feedback=50;mix=100" },
        { "phaser", "stages=4;period=2500;mix=0", "stages=4;period=2500;mix=100" },
        { "bitcrusher", "bits=8;downsample=11;mix=0", "bits=8;downsample=11;mix=100" },
        { "eq", "low=-20;mid=-20;high=-20", "low=6;mid=6;high=6" },   // P1c of plan/pulse-live: the gains of the eq glide
        { "peq", "band1_gain=-18;band2_gain=-18;band2_hz=500", "band1_gain=12;band2_gain=12;band2_hz=500" },   // P1c: the biquads glide
    };

    // the largest step between two neighbouring samples in frames [from, to), both channels
    internal static int Step(int[] x, int from, int to)
    {
        int most = 0;
        for (int f = Math.Max(1, from); f < to; f++)
        {
            most = Math.Max(most, Math.Max(Math.Abs(x[2 * f] - x[(2 * f) - 2]), Math.Abs(x[(2 * f) + 1] - x[(2 * f) - 1])));
        }

        return most;
    }

    private static int[] Retuned(string type, string before, string after, int cut, int frames, int[]? second = null, int secondAt = 0, string? third = null)
    {
        int[] x = Signal(frames, 5);
        IStreamingEffect a = Make(type, before);
        Run(a, x, 0, cut);
        Assert.True(((IRetunableEffect)a).TryRetune(Make(type, after)));
        if (third is null)
        {
            Run(a, x, cut, frames);
            return x;
        }

        Run(a, x, cut, secondAt);
        Assert.True(((IRetunableEffect)a).TryRetune(Make(type, third)));
        Run(a, x, secondAt, frames);
        _ = second;
        return x;
    }

    private const int Ramp = 256;

    [Theory]
    [MemberData(nameof(Ramped))]
    public void A_large_change_of_a_value_that_multiplies_the_sound_steps_no_more_than_the_music(string type, string before, string after)
    {
        int cut = (2 * Rate) + 123, frames = cut + Rate;
        int[] x = Retuned(type, before, after, cut, frames);
        // the music's step: the larger of the 200 ms before and of the 200 ms after the ramp (a change of 20 dB makes the music itself larger)
        int music = Math.Max(Step(x, cut - (Rate / 5), cut), Step(x, cut + Ramp, cut + Ramp + (Rate / 5))), at = Step(x, cut, cut + 64);
        Assert.True(music > 0);
        Assert.True(at <= music * 1.25, $"{type}: step {at} after the change, {music} in the music");
    }

    [Theory]
    [InlineData("peq", "band1_gain=-18;band2_gain=-18;band2_hz=500", "band1_gain=12;band2_gain=12;band2_hz=500")]
    [InlineData("eq", "low=-20;mid=-20;high=-20", "low=6;mid=6;high=6")]
    [InlineData("filter", "type=lowpass;cutoff=300", "type=lowpass;cutoff=8000")]
    public void A_turned_filter_glides_from_the_old_sound_to_the_new_one(string type, string before, string after)
    {
        // P1c of plan/pulse-live: in the first 16 frames after the turn the sound is still close to the old twin's; a jump would give the whole
        // difference at once (the difference after the glide, 256 frames later, is the measure)
        int cut = (2 * Rate) + 123, frames = cut + Rate;
        int[] turned = Retuned(type, before, after, cut, frames);
        int[] old = Signal(frames, 5);
        Run(Make(type, before), old, 0, frames);
        int Most(int from, int to) => Enumerable.Range(from * Channels, (to - from) * Channels).Max(i => Math.Abs(turned[i] - old[i]));
        int soon = Most(cut, cut + 16), later = Most(cut + Ramp, cut + Ramp + 256);
        Assert.True(later > 0, $"{type}: the turn is not heard");
        Assert.True(soon * 4 < later, $"{type}: {soon} off the old sound in the first 16 frames, {later} after the glide: no glide");
    }

    [Theory]
    [MemberData(nameof(Stateless))]
    public void A_second_change_in_the_ramp_goes_on_from_where_the_value_is(string type, string before, string after)
    {
        // the first change goes up, the second (100 frames later) goes back: the value never jumps to a target or to its start
        int cut = (2 * Rate) + 123, frames = cut + Rate;
        int[] x = Retuned(type, before, after, cut, frames, null, cut + 100, before);
        int[] plain = Signal(frames, 5), high = Signal(frames, 5);
        Run(Make(type, before), plain, 0, frames);
        Run(Make(type, after), high, 0, frames);
        int music = Math.Max(Step(plain, cut - (Rate / 5), cut + 600), Step(high, cut - (Rate / 5), cut + 600));
        Assert.True(Step(x, cut, cut + 600) <= music * 1.25, $"{type}: a step in the two ramps");
        int settled = (cut + 100 + 256) * Channels;
        Assert.Equal(plain[settled..], x[settled..]);
    }

    [Theory]
    [InlineData("peq", "band1_gain=6;band2_gain=-4", "band1_gain=6;band2_gain=-4;band3_gain=3")]
    [InlineData("filter", "type=lowpass;cutoff=800", "type=highpass;cutoff=800")]
    [InlineData("limiter", "ceiling=-6;lookahead=5", "ceiling=-6;lookahead=10")]
    [InlineData("phaser", "stages=4", "stages=6")]
    [InlineData("chorus", "depth=5", "depth=9")]
    [InlineData("reverb", "size=50%", "size=80%")]
    [InlineData("compressor", "threshold=-30", "threshold=-30;envelope=legacy")]
    [InlineData("volume", "gain=-3 dB", "gain=-3 dB;mono=on")]
    public void A_change_of_shape_is_refused_and_the_twin_is_untouched(string type, string before, string after)
    {
        int frames = 3 * Rate, cut = Rate + 5;
        int[] plain = Signal(frames, 9), tried = (int[])plain.Clone();
        IStreamingEffect a = Make(type, before), b = Make(type, before);
        Run(a, plain, 0, frames);
        Run(b, tried, 0, cut);
        Assert.False(((IRetunableEffect)b).TryRetune(Make(type, after)));
        Run(b, tried, cut, frames);
        Assert.Equal(plain, tried);
    }
}

/// <summary>A twin made only for its values (<c>valuesOnly</c>) skips the rings and retunes exactly as a whole twin does.</summary>
public sealed class RetuneValuesOnlyTests
{
    [Theory]
    [InlineData("delay", "time=250;feedback=35", "time=250;feedback=60;mix=50")]
    [InlineData("reverb", "size=50%;decay=60%;mix=25%", "size=50%;decay=80%;mix=40%")]
    public void A_values_only_twin_is_small_and_retunes_as_a_whole_one(string type, string before, string after)
    {
        const int Rate = 44100;
        int frames = 3 * Rate, cut = Rate + 7;
        int[] whole = RetuneTests.Signal(frames, 4), light = (int[])whole.Clone();
        IStreamingEffect a = RetuneTests.Make(type, before), b = RetuneTests.Make(type, before);
        RetuneTests.Run(a, whole, 0, cut);
        RetuneTests.Run(b, light, 0, cut);
        Assert.True(((IRetunableEffect)a).TryRetune(RetuneTests.Make(type, after)));
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        IStreamingEffect values = StreamingEffects.Create(type, RetuneTests.Text(after), Rate, 2, valuesOnly: true)!;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Assert.True(bytes < 32 * 1024, $"a values-only {type} allocated {bytes} bytes");
        Assert.True(((IRetunableEffect)b).TryRetune(values));
        RetuneTests.Run(a, whole, cut, frames);
        RetuneTests.Run(b, light, cut, frames);
        Assert.Equal(whole, light);
    }
}

/// <summary>The safeguards of the review of #1843: a values-only twin can never play, a twin behind another rate is made again, and the ramp does not
/// depend on the buffer size and ends at a reset.</summary>
public sealed class RetuneSafeguardTests
{
    [Theory]
    [InlineData("delay", "time=250;feedback=35")]
    [InlineData("reverb", "")]
    public void A_values_only_twin_refuses_to_play_and_to_be_retuned(string type, string values)
    {
        IStreamingEffect light = StreamingEffects.Create(type, RetuneTests.Text(values), 44100, 2, valuesOnly: true)!;
        Assert.Throws<InvalidOperationException>(() => light.Process(new int[2 * 64], 64));
        Assert.False(((IRetunableEffect)light).TryRetune(RetuneTests.Make(type, values)));
        Assert.True(((IRetunableEffect)RetuneTests.Make(type, values)).TryRetune(light));   // it only hands its values on
    }

    [Fact]
    public void A_twin_behind_another_rate_is_not_retunable_so_it_is_made_again()
    {
        IStreamingEffect offRate = StreamingEffects.Create("eq", RetuneTests.Text("low=6"), 48000, 2, timing: Ample.Testing.TwinTimings.Sixteen(1, 88200, 44100, 48000))!;
        Assert.IsNotAssignableFrom<IRetunableEffect>(offRate);
    }

    // the volume retuned at the same frame, processed in buffers of a given size
    private static int[] Ramped(int block, bool reset)
    {
        int frames = 4000, cut = 1000;
        int[] x = RetuneTests.Signal(frames, 2);
        IStreamingEffect twin = RetuneTests.Make("volume", "gain=-12 dB");
        for (int at = 0; at < frames; at += block)
        {
            int n = Math.Min(block, frames - at);
            if (at <= cut && cut < at + n && at != cut) n = cut - at;   // a buffer ends at the change
            if (at == cut)
            {
                Assert.True(((IRetunableEffect)twin).TryRetune(RetuneTests.Make("volume", "gain=6 dB")));
                if (reset) twin.Reset();
            }

            twin.Process(x.AsSpan(at * 2, n * 2), n);
            at += n - block;
        }

        return x;
    }

    [Fact]
    public void The_ramp_does_not_depend_on_the_buffer_size_and_a_reset_ends_it()
    {
        int[] a = Ramped(441, false), b = Ramped(37, false), c = Ramped(1, false);
        Assert.Equal(a, b);
        Assert.Equal(a, c);
        int[] reset = Ramped(441, true), fresh = RetuneTests.Signal(4000, 2);
        RetuneTests.Run(RetuneTests.Make("volume", "gain=6 dB"), fresh, 1000, 4000);
        Assert.Equal(fresh[2000..], reset[2000..]);   // after a reset the new value holds at once (a seek: no ramp from what rang before)
        Assert.NotEqual(a[2000..2512], reset[2000..2512]);
    }
}
