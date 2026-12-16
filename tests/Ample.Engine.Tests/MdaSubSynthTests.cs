using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The mda-subsynth block (MdaSubSynth.cs) and its Pulse twin (MdaEffectStreams.cs): the twin makes the samples of the build in any buffer size, from a
/// stereo and from a mono take; a saved state (filters, octave divider, oscillator phase and envelope) continues bit for bit (the checkpoint rule of #2327);
/// a distort twin made in the middle of the take, warmed up for StreamingEffects.MemoryOf frames, is the build from there on (the divide, invert and oscillator
/// types also carry the divider's polarity and the oscillator's phase from the whole take, so they need a saved state); a turned knob keeps the filter memories;
/// off passes the sound. The original itself is checked in tests/Ample.Audio.Tests/MdaReferenceTests.cs.
/// </summary>
[Trait("Category", "Effects")]
public sealed class MdaSubSynthTests : IDisposable
{
    private const int Rate = 44100;
    private const int Length = 3 * Rate;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-subsynth-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private static Dictionary<string, string> Values(string text) =>
        text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);

    // a stereo input of a saw and noise (the harness's), a mono one when both sides are the same
    private static (short[] L, short[] R) Input(bool mono)
    {
        short[] l = new short[Length], r = new short[Length];
        uint a = 12345, b = 67890;
        for (int i = 0; i < Length; i++)
        {
            a = unchecked((a * 1664525u) + 1013904223u);
            b = unchecked((b * 1664525u) + 1013904223u);
            bool gap = i / 9000 % 3 == 2;
            l[i] = gap ? (short)0 : (short)(((((i * 2) % 200 * 300) - 30000) * 40 / 100) + (((int)(a >> 16) - 32768) * 15 / 100));
            r[i] = gap ? (short)0 : (short)(((((i * 3) % 200 * 300) - 30000) * 40 / 100) + (((int)(b >> 16) - 32768) * 15 / 100));
        }

        return mono ? (l, l) : (l, r);
    }

    private async Task<StereoBuffer> BuildAsync(Dictionary<string, string> parameters, short[] l, short[] r, bool mono)
    {
        BlockNode block = new() { Type = "mda-subsynth", Name = "fx" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        byte[] input = mono ? Wav.Encode(l, Rate) : StereoWav.Encode(new StereoBuffer(l, r), Rate);
        RenderRequest request = new(block, EngineRig.Spec.Templates["mda-subsynth"], Rate, Rate, 1, 3, new HashSet<int> { 1, 2, 3 },
            new Dictionary<string, byte[]> { ["in"] = input }, 1, folder);
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(x => x.BlockType == "mda-subsynth").RenderAsync(request, CancellationToken.None);
        return StereoWav.Decode(outputs.Single(o => o.Role == "out").Data).Buffer;
    }

    private static IStatefulEffect Twin(Dictionary<string, string> map)
    {
        TemplateSpec spec = EngineRig.Spec.Templates["mda-subsynth"];
        string Text(string n) => map.GetValueOrDefault(n) ?? spec.Parameters.GetValueOrDefault(n) ?? string.Empty;
        return (IStatefulEffect)(StreamingEffects.Create("mda-subsynth", Text, Rate, 2, timing: Ample.Testing.TwinTimings.Sixteen(1, Rate, Rate, Rate))
            ?? throw new InvalidOperationException("no twin"));
    }

    private static int[] Interleave(short[] l, short[] r)
    {
        int[] frames = new int[l.Length * 2];
        for (int i = 0; i < l.Length; i++) (frames[2 * i], frames[(2 * i) + 1]) = (l[i], r[i]);
        return frames;
    }

    private static void Play(IStreamingEffect twin, int[] frames, int from, int to, int buffer)
    {
        for (int at = from; at < to; at += buffer)
        {
            int n = Math.Min(buffer, to - at);
            twin.Process(frames.AsSpan(at * 2, n * 2), n, at);
        }
    }

    private static void Same(StereoBuffer build, int[] frames, int from, int to)
    {
        for (int i = from; i < to; i++)
        {
            if (build.Left[i] != frames[2 * i] || build.Right[i] != frames[(2 * i) + 1])
            {
                Assert.Fail($"frame {i}: build {build.Left[i]} {build.Right[i]}, twin {frames[2 * i]} {frames[(2 * i) + 1]}");
            }
        }
    }

    public static TheoryData<string, bool> Settings => new()
    {
        { string.Empty, false },
        { string.Empty, true },
        { "type=divide;threshold=-40 dB;level=80 %", false },
        { "type=invert;threshold=-35 dB;tune=120 Hz", true },
        { "type=oscillator;threshold=-40 dB;tune=45 Hz;release=300 ms", false },
        { "type=oscillator;threshold=-30 dB;level=100 %;dry=0 %", true },
        { "enabled=off", false },
    };

    [Theory]
    [MemberData(nameof(Settings))]
    public async Task The_twin_makes_the_samples_of_the_build_in_any_buffer_size(string settings, bool mono)
    {
        (short[] l, short[] r) = Input(mono);
        StereoBuffer build = await BuildAsync(Values(settings), l, r, mono);
        Assert.Equal(Length, build.Left.Length);
        if (!settings.Contains("off", StringComparison.Ordinal)) Assert.NotEqual(l, build.Left);   // the sub changes the sound
        foreach (int buffer in new[] { 1, 64, 377, 4410 })
        {
            int[] frames = Interleave(l, r);
            int to = buffer == 1 ? 6000 : Length;
            Play(Twin(Values(settings)), frames, 0, to, buffer);
            Same(build, frames, 0, to);
        }
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(44100)]
    [InlineData(70001)]
    public void A_saved_state_continues_bit_for_bit(int at)
    {
        (short[] l, short[] r) = Input(false);
        Dictionary<string, string> map = Values("type=oscillator;threshold=-40 dB");
        int[] whole = Interleave(l, r);
        IStatefulEffect first = Twin(map);
        Play(first, whole, 0, at, 333);
        long[] saved = first.SaveState();
        Play(first, whole, at, Length, 333);

        int[] again = Interleave(l, r);
        IStatefulEffect second = Twin(map);
        second.RestoreState(saved);
        Play(second, again, at, Length, 1000);
        Assert.Equal(whole.AsSpan(at * 2).ToArray(), again.AsSpan(at * 2).ToArray());
        Assert.Throws<ArgumentException>(() => second.RestoreState(new long[3]));
    }

    [Theory]
    [InlineData(22050, "threshold=-40 dB")]
    [InlineData(66667, "threshold=-40 dB")]
    [InlineData(100003, "threshold=-40 dB")]
    [InlineData(60000, "threshold=-40 dB;tune=5 Hz")]
    [InlineData(44100, "threshold=-40 dB;tune=5 Hz")]
    [InlineData(100003, "threshold=-40 dB;tune=5 Hz")]
    public async Task A_distort_twin_made_inside_the_take_and_warmed_up_is_the_build_from_there(int at, string settings)
    {
        (short[] l, short[] r) = Input(false);
        Dictionary<string, string> map = Values(settings);
        StereoBuffer build = await BuildAsync(map, l, r, false);
        TemplateSpec spec = EngineRig.Spec.Templates["mda-subsynth"];
        int warm = StreamingEffects.MemoryOf("mda-subsynth", n => map.GetValueOrDefault(n) ?? spec.Parameters.GetValueOrDefault(n) ?? string.Empty, Rate);
        Assert.True(warm > 0);
        int[] frames = Interleave(l, r);
        Play(Twin(map), frames, Math.Max(0, at - warm), Length, 500);   // a seek near the start has less than the warm-up before it
        Same(build, frames, at, Length);

        // without the warm-up the filter memories are empty at the place: the first frames differ (unless the input before it was a silent stretch)
        // a slow tune moves so little in 300 frames that the cold start may match
        if (settings.Contains("tune", StringComparison.Ordinal) || l.AsSpan(at - 1000, 1000).IndexOfAnyExcept((short)0) < 0) return;
        int[] cold = Interleave(l, r);
        Play(Twin(map), cold, at, at + 300, 300);
        Assert.NotEqual(Enumerable.Range(at, 300).Select(i => (int)build.Left[i]), Enumerable.Range(at, 300).Select(i => cold[2 * i]));
    }

    [Fact]
    public void A_turned_knob_keeps_the_filter_memories_and_changes_the_sound()
    {
        (short[] l, short[] r) = Input(false);
        int[] turned = Interleave(l, r), kept = Interleave(l, r);
        IStatefulEffect a = Twin(Values(string.Empty)), b = Twin(Values(string.Empty));
        Play(a, turned, 0, Rate, 512);
        Play(b, kept, 0, Rate, 512);
        Assert.True(((IRetunableEffect)a).TryRetune(Twin(Values("type=divide;level=90 %"))));
        Play(a, turned, Rate, Length, 512);
        Play(b, kept, Rate, Length, 512);
        Assert.Equal(turned.AsSpan(0, Rate * 2).ToArray(), kept.AsSpan(0, Rate * 2).ToArray());
        Assert.NotEqual(turned.AsSpan(Rate * 2).ToArray(), kept.AsSpan(Rate * 2).ToArray());
        Assert.False(((IRetunableEffect)a).TryRetune(Twin(Values("enabled=off"))));
    }

    [Fact]
    public void It_widens_a_mono_input_and_has_no_twin_on_one_channel()
    {
        Assert.True(StreamingEffects.WidensMono("mda-subsynth", _ => string.Empty));
        Assert.False(StreamingEffects.WidensMono("mda-subsynth", n => n == "enabled" ? "off" : string.Empty));
        Assert.Null(StreamingEffects.Create("mda-subsynth", _ => string.Empty, Rate, 1));
    }
}
