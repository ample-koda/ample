using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The mda-dx10 block against numbers worked out by hand from the formulas of mdaDX10.cpp.</summary>
public sealed class MdaDX10Tests
{
    private const int Rate = 44100;

    // the program "Bright E.Piano" without its modulator (mod-init 0, mod-sustain 0, mod-thru 0) and without vibrato: the carrier alone, at a steady level
    private static float[] Carrier(Func<string, string?>? more = null) => MdaDX10Renderer.KnobsOf(
        "bright-e-piano",
        name => more?.Invoke(name) ?? name switch { "mod-init" or "mod-sustain" or "mod-thru" or "vibrato" => "0 %", "decay" => "100 %", _ => null });

    private static float[] Play(float[] knobs, IReadOnlyList<(long, long, int, int)> notes, int length)
    {
        float[] o = new float[length];
        MdaDX10Renderer.Render(knobs, notes, Rate, o);
        return o;
    }

    private static float[] Play(float[] knobs, int note, int velocity, int held, int length) => Play(knobs, [(0L, (long)held, note, velocity)], length);

    private static double Rms(float[] a, int from, int count)
    {
        double sum = 0;
        for (int i = from; i < from + count; i++) sum += a[i] * (double)a[i];
        return Math.Sqrt(sum / count);
    }

    private static int SignChanges(float[] a, int from, int count)
    {
        int changes = 0;
        for (int i = from + 1; i < from + count; i++) changes += (a[i - 1] < 0) != (a[i] < 0) ? 1 : 0;
        return changes;
    }

    [Fact]
    public void The_32_programs_of_the_original_are_there_by_name()
    {
        Assert.Equal(32, MdaDX10Renderer.Programs.Count);
        Assert.Equal(32, MdaDX10Renderer.Programs.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(MdaDX10Renderer.Programs, p => Assert.Equal(16, p.Knobs.Length));
        Assert.Equal(("bright-e-piano", "Bright E.Piano"), (MdaDX10Renderer.Programs[0].Name, MdaDX10Renderer.Programs[0].Original));
        Assert.Equal(("syn-tom", "Syn Tom"), (MdaDX10Renderer.Programs[31].Name, MdaDX10Renderer.Programs[31].Original));
        Assert.Equal(MdaDX10Renderer.Programs[22].Knobs, MdaDX10Renderer.KnobsOf("e-bass", _ => null));
        Assert.Equal(MdaDX10Renderer.Programs[0].Knobs, MdaDX10Renderer.KnobsOf("zzz", _ => null));
        // the template lists the same names in the same order
        string spec = File.ReadAllText(Path.Combine(Root(), "spec", "templates", "mda-dx10.json"));
        int at = 0;
        foreach ((string name, _, _) in MdaDX10Renderer.Programs)
        {
            int found = spec.IndexOf("\"" + name + "\"", at, StringComparison.Ordinal);
            Assert.True(found > at, name);
            at = found;
        }
    }

    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ample.sln"))) dir = Path.GetDirectoryName(dir);
        return dir!;
    }

    [Fact]
    public void A_written_knob_wins_over_the_preset_and_octave_and_tune_have_their_own_units()
    {
        float[] k = MdaDX10Renderer.KnobsOf("e-bass", name => name switch { "attack" => "50 %", "octave" => "1", "tune" => "-50 cents", _ => null });
        Assert.Equal(0.5f, k[0]);
        Assert.Equal(4, (int)Math.Floor(k[11] * 6.9));   // the original shows floor(p * 6.9) - 3 = 1
        Assert.Equal(0.25f, k[12]);
        Assert.Equal(MdaDX10Renderer.Programs[22].Knobs[5], k[5]);
        foreach (int octave in new[] { -3, -2, -1, 0, 1, 2, 3 })
        {
            float p = MdaDX10Renderer.KnobsOf("e-bass", name => name == "octave" ? octave.ToString(System.Globalization.CultureInfo.InvariantCulture) : null)[11];
            Assert.Equal(octave + 3, (int)Math.Floor(p * 6.9));
        }
    }

    [Fact]
    public void Note_69_sounds_at_440_Hz_and_an_octave_up_at_880_Hz()
    {
        // tune 8.1758 Hz x 2^(floor(0.5 x 6.9) - 2) / rate, times exp(0.0577623 (note + 2 x 0.5 - 1)) = 2^(note / 12); the phase runs -1..1, so f = 8.1758 x 2^(note / 12)
        float[] a = Play(Carrier(), 69, 100, Rate, Rate);
        Assert.InRange(SignChanges(a, Rate / 10, Rate / 2), 438, 442);   // 440 Hz: two crossings a period over 0.5 s
        float[] b = Play(Carrier(name => name == "octave" ? "1" : null), 69, 100, Rate, Rate);
        Assert.InRange(SignChanges(b, Rate / 10, Rate / 2), 878, 882);
    }

    [Fact]
    public void Velocity_scales_the_carrier_by_velocity_plus_10()
    {
        // env = (1.5 - waveform) x 0.0035 x (velocity + 10): 110 / 60 is 5.26 dB, with nothing else depending on the velocity
        float[] loud = Play(Carrier(), 60, 100, Rate, Rate);
        float[] soft = Play(Carrier(), 60, 50, Rate, Rate);
        Assert.Equal(20 * Math.Log10(110.0 / 60), 20 * Math.Log10(Rms(loud, Rate / 4, Rate / 2) / Rms(soft, Rate / 4, Rate / 2)), 3);
    }

    [Fact]
    public void Decay_and_release_follow_their_knobs()
    {
        // decay 50 %: exp(5 - 4) = 2.718 nepers per second = 23.6 dB/s; release 50 %: exp(5 - 2.5) = 12.18 nepers per second = 105.8 dB/s
        float[] held = Play(Carrier(name => name == "decay" ? "50 %" : name == "release" ? "50 %" : null), 60, 100, 2 * Rate, 2 * Rate);
        double drop = 20 * Math.Log10(Rms(held, Rate / 4, Rate / 10) / Rms(held, (5 * Rate) / 4, Rate / 10));
        Assert.InRange(drop, 23.6 - 0.5, 23.6 + 0.5);
        float[] released = Play(Carrier(name => name == "release" ? "50 %" : null), 60, 100, Rate / 2, Rate);
        double fall = 20 * Math.Log10(Rms(released, (Rate / 2) + 2205, 2205) / Rms(released, (Rate / 2) + 4410, 2205));
        Assert.InRange(fall, 5.29 - 0.4, 5.29 + 0.4);
        // decay above 98 %: no decay at all while the note is held
        float[] steady = Play(Carrier(), 60, 100, 2 * Rate, 2 * Rate);
        Assert.Equal(Rms(steady, Rate / 4, Rate / 4), Rms(steady, (5 * Rate) / 4, Rate / 4), 4);
    }

    [Fact]
    public void A_silent_block_holds_the_LFO_so_a_later_note_sounds_the_same()
    {
        // the original skips a block with no voice and no event, LFO and its counter included: with vibrato, a note 100 blocks later is the same note
        float[] knobs = MdaDX10Renderer.KnobsOf("soft-chimes", _ => null);
        Assert.True(knobs[10] > 0);
        int later = 100 * 64;
        float[] now = Play(knobs, [(0L, (long)Rate / 2, 64, 100)], Rate);
        float[] after = Play(knobs, [((long)later, (long)Rate / 2, 64, 100)], Rate + later);
        Assert.Equal(now, after.AsSpan(later).ToArray());
        float[] notAligned = Play(knobs, [((long)later + 1, (long)Rate / 2, 64, 100)], Rate + later + 1);
        Assert.True(Rms(now, 0, Rate) > 0.01);
        Assert.NotEqual(now, notAligned.AsSpan(later + 1).ToArray());   // the block grid still counts: one sample later frees voices at other times
    }

    [Fact]
    public void Eight_voices_and_the_ninth_note_takes_the_quietest()
    {
        float[] knobs = Carrier();
        List<(long, long, int, int)> eight = [.. Enumerable.Range(0, 8).Select(i => ((long)i * 4410, (long)Rate * 2, 48 + (i * 3), 40 + (i * 10)))];
        List<(long, long, int, int)> nine = [.. eight, ((long)Rate, (long)Rate, 80, 100)];
        float[] a = Play(knobs, eight, 2 * Rate);
        float[] b = Play(knobs, nine, 2 * Rate);
        // the quietest voice is the first note (velocity 40): without it, and with the ninth, from the ninth's start on
        float[] c = Play(knobs, [.. eight.Skip(1), ((long)Rate, (long)Rate, 80, 100)], 2 * Rate);
        // the voices sit in other slots, so the float sum runs in another order: the same sound to rounding, while keeping the first note is far from it
        double[] gap = new double[2];
        for (int i = Rate; i < 2 * Rate; i++)
        {
            gap[0] = Math.Max(gap[0], Math.Abs(c[i] - b[i]));
            gap[1] = Math.Max(gap[1], Math.Abs(a[i] - b[i]));
        }

        Assert.True(gap[0] < 1e-5, $"the ninth note took the quietest voice ({gap[0]:E2})");
        Assert.True(gap[1] > 0.01, $"the ninth note is heard ({gap[1]:E2})");
    }

    [Fact]
    public void Every_program_plays_and_stays_finite()
    {
        foreach ((string name, _, float[] knobs) in MdaDX10Renderer.Programs)
        {
            float[] o = Play(knobs, [(0L, (long)Rate / 2, 48, 100), (0L, (long)Rate / 2, 60, 80), (0L, (long)Rate / 2, 67, 90)], Rate);
            Assert.All(o, x => Assert.True(float.IsFinite(x) && Math.Abs(x) < 4, name));
            Assert.True(Rms(o, 0, Rate / 2) > 0.001, name);
        }
    }
}
