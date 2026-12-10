using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The mixer as a live sum (W60): every line's take is added with its own gain, mute and solo change the gains without a build, and a change ramps.</summary>
public sealed class LineMixVoiceTests
{
    private const int Rate = 48_000;
    private static readonly string[] Lines = ["drums", "bass", "lead"];

    /// <summary>A mono float take of one level.</summary>
    private static TakeStream Line(float level, int frames = Rate)
    {
        System.IO.MemoryStream bytes = new();
        using (NAudio.Wave.WaveFileWriter writer = new(new NAudio.Utils.IgnoreDisposeStream(bytes), NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(Rate, 1)))
        {
            float[] samples = new float[frames];
            Array.Fill(samples, level);
            writer.WriteSamples(samples, 0, samples.Length);
        }

        bytes.Position = 0;
        return new TakeStream(new NAudio.Wave.WaveFileReader(bytes), Rate, 1, "line");
    }

    private static float[] Render(LineMixVoice v, TakeStream[] feed, int frames, int slice = 480)
    {
        float[] got = new float[frames];
        for (int done = 0; done < frames; done += slice)
        {
            foreach (TakeStream s in feed) s.Pump();
            int n = Math.Min(slice, frames - done);
            v.Render(got.AsSpan(done, n), n);
        }

        return got;
    }

    [Fact]
    public void The_lines_are_added_and_a_muted_line_drops_out_after_one_ramp_and_keeps_its_place()
    {
        TakeStream a = Line(0.25f), b = Line(0.125f);
        using LineMixVoice mix = new([("drums", a), ("bass", b)]);
        float[] both = Render(mix, [a, b], 960);
        Assert.Equal(0.375f, both[900], 4);   // both lines as built
        mix.SetLineGains(new Dictionary<string, float> { ["bass"] = 0f });
        float[] after = Render(mix, [a, b], 960);
        Assert.Equal(0.25f, after[^1], 4);   // the bass is gone
        Assert.True(after[100] > 0.25f && after[100] < 0.375f, $"the change ramps over the first buffer ({after[100]})");
        Assert.Equal(a.PlayedFrame, b.PlayedFrame);   // a silent line keeps its place, so it comes back in time
    }

    [Theory]
    [InlineData("", "", "drums=1 bass=1 lead=1")]
    [InlineData("bass", "", "drums=1 bass=0 lead=1")]
    [InlineData("", "lead", "drums=0 bass=0 lead=1")]
    [InlineData("lead", "lead", "drums=0 bass=0 lead=0")]   // muted wins over soloed
    [InlineData("drums", "lead,bass", "drums=0 bass=1 lead=1")]
    public void Mute_and_solo_give_the_gains_the_Playlist_means(string muted, string soloed, string expected)
    {
        static HashSet<string> Set(string s) => [.. s.Split(',', StringSplitOptions.RemoveEmptyEntries)];
        IReadOnlyDictionary<string, float> g = LineMixVoice.GainsOf(Lines, Set(muted), Set(soloed));
        Assert.Equal(expected, string.Join(" ", Lines.Select(l => $"{l}={g[l]}")));
    }

    [Fact]
    public void A_gain_from_outside_is_held_to_a_safe_range_and_an_unknown_line_is_ignored()
    {
        TakeStream a = Line(0.25f);
        using LineMixVoice mix = new([("drums", a)]);
        mix.SetLineGains(new Dictionary<string, float> { ["drums"] = float.NaN, ["nope"] = 1f });
        Render(mix, [a], 960);
        float[] after = Render(mix, [a], 480);
        Assert.Equal(0f, after[^1], 6);   // NaN reads as silent, never as noise
    }
}
