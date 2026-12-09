using Ample.Audio.Engine.Sfz;
using Ample.Audio.Voice;

namespace Ample.Core.Tests;

/// <summary>The SFZ filter on the filters of the voice engine (plan instrument-depth ID03): one mapping of the SFZ filter opcodes to a <see cref="FilterSpec"/>.</summary>
public sealed class SfzFilterTests
{
    private static FilterSpec? Map(string opcodes, List<string>? warnings = null) =>
        SfzFilter.SpecOf(opcodes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=')).ToDictionary(p => p[0], p => p[1]), warnings ?? []);

    [Theory]
    [InlineData("cutoff=800", "lowpass", 12)]
    [InlineData("cutoff=800 fil_type=lpf_1p", "lowpass", 6)]
    [InlineData("cutoff=800 fil_type=hpf_1p", "highpass", 6)]
    [InlineData("cutoff=800 fil_type=hpf_2p", "highpass", 12)]
    [InlineData("cutoff=800 fil_type=bpf_2p", "bandpass", 12)]
    [InlineData("cutoff=800 fil_type=brf_2p_sv", "notch", 12)]
    [InlineData("cutoff=800 fil_type=apf_1p", "allpass", 6)]
    [InlineData("cutoff=800 fil_type=lpf_4p", "lowpass", 24)]
    [InlineData("cutoff=800 fil_type=hpf_6p", "highpass", 36)]
    [InlineData("cutoff=800 fil_type=pkf_2p", "peak", 12)]
    [InlineData("cutoff=800 fil_type=lsh", "lowshelf", 12)]
    [InlineData("cutoff=800 fil_type=HSH", "highshelf", 12)]
    [InlineData("cutoff=800 fil_type=comb", "comb+", 12)]
    public void Each_fil_type_becomes_a_type_and_slope_of_the_clean_filter(string opcodes, string type, int slope)
    {
        FilterSpec spec = Map(opcodes)!;
        Assert.Equal((type, slope, "clean"), (spec.Type, spec.Slope, spec.Model));
        Assert.True(Filters.Takes(spec.Model, spec.Type));
    }

    [Fact]
    public void No_cutoff_or_a_type_without_a_filter_gives_none_and_says_why()
    {
        Assert.Null(Map("fil_type=hpf_2p"));
        List<string> warnings = [];
        Assert.Null(Map("cutoff=800 fil_type=pink", warnings));
        Assert.Contains("pink", Assert.Single(warnings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(12.0)]
    public void The_resonance_in_db_is_the_peak_at_the_cutoff(double db)
    {
        // a two-pole low-pass of the clean filter peaks 1/k above its passband at the cutoff (its level falls as the resonance rises, the peak stays relative)
        FilterSpec spec = Map($"cutoff=1000 resonance={db}")!;
        double Level(double hz)
        {
            Filters f = new(spec, 44100);
            double sum = 0;
            for (int i = 0; i < 88200; i++)
            {
                double y = f.Process(Math.Sin(2 * Math.PI * hz * i / 44100), spec.Cutoff);
                if (i >= 44100) sum += y * y;
            }

            return Math.Sqrt(sum / 44100 * 2);
        }

        Assert.Equal(db, 20 * Math.Log10(Level(1000) / Level(30)), 1);
    }

    [Fact]
    public void Key_velocity_and_envelope_tracking_move_the_cutoff_as_the_sfz_says()
    {
        // fil_keytrack 100 from fil_keycenter 72: at key 72 the written cutoff
        FilterSpec key = Map("cutoff=1000 fil_keytrack=100 fil_keycenter=72")!;
        Assert.Equal(1000, Filters.CutoffFor(key, 72, 0, 0, 44100), 6);
        Assert.Equal(2000, Filters.CutoffFor(key, 84, 0, 0, 44100), 6);

        // fil_veltrack 2400: two octaves up at full velocity; fileg_depth -1200: an octave down at the envelope's top
        Assert.Equal(4000, Filters.CutoffFor(Map("cutoff=1000 fil_veltrack=2400")!, 60, 127, 0, 44100), 6);
        Assert.Equal(500, Filters.CutoffFor(Map("cutoff=1000 fileg_depth=-1200")!, 60, 0, 1, 44100), 6);
        Assert.Equal(6.0, Map("cutoff=1000 fil_type=pkf_2p fil_gain=6")!.GainDb);
    }

    [Fact]
    public void What_the_voice_filter_cannot_follow_is_said()
    {
        List<string> warnings = [];
        FilterSpec spec = Map("cutoff=1000 fil_veltrack=-1200 fil_keytrack=200", warnings)!;
        Assert.Equal((0.0, 100.0), (spec.Velocity, spec.KeyTracking));
        Assert.Equal(2, warnings.Count);
    }
}
