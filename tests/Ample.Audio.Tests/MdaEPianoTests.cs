using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The mda-epiano block against numbers worked out by hand from the formulas of mdaEPiano.cpp.</summary>
public sealed class MdaEPianoTests
{
    private const int Rate = 44100;

    // the program "Default": treble 50 % (flat) and modulation 50 % (no LFO), so the output of one voice is its pan gain times the voice
    private static readonly MdaEPianoRenderer.Knobs Default = MdaEPianoRenderer.Knobs.Preset;

    private static (float[] Left, float[] Right) Play(MdaEPianoRenderer.Knobs knobs, int note, int velocity, int held, int length)
        => PlayAll(knobs, [(0L, (long)held, note, velocity)], length);

    private static (float[] Left, float[] Right) PlayAll(MdaEPianoRenderer.Knobs knobs, IReadOnlyList<(long, long, int, int)> notes, int length)
    {
        float[] l = new float[length], r = new float[length];
        MdaEPianoRenderer.Render(knobs, notes, Rate, l, r);
        return (l, r);
    }

    private static double Rms(float[] a, float[] b, int from, int count)
    {
        double sum = 0;
        for (int i = from; i < from + count; i++) sum += (a[i] * (double)a[i]) + (b[i] * (double)b[i]);
        return Math.Sqrt(sum / count);
    }

    [Fact]
    public void The_same_notes_give_the_same_samples()
    {
        (float[] l1, float[] r1) = Play(Default, 64, 100, Rate, 2 * Rate);
        (float[] l2, float[] r2) = Play(Default, 64, 100, Rate, 2 * Rate);
        Assert.Equal(l1, l2);
        Assert.Equal(r1, r2);
        Assert.True(Rms(l1, r1, 0, Rate) > 0.01);
    }

    [Fact]
    public void The_defaults_are_the_program_Default_and_a_written_knob_wins_over_the_preset()
    {
        Assert.Equal(new MdaEPianoRenderer.Knobs(0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.65f, 0.25f, 0.5f, 0.5f, 0.5f, 0.146f, 0f), Default);
        MdaEPianoRenderer.Knobs bright = MdaEPianoRenderer.Knobs.Of("bright", name => name == "treble" ? "10 %" : name == "tune" ? "-20 cents" : null);
        Assert.Equal(1.0f, bright.Hardness);
        Assert.Equal(0.5f, bright.Overdrive);
        Assert.Equal(0.1f, bright.Treble);
        Assert.Equal(0.3f, bright.Tune, 6);
        Assert.Equal(0.75f, MdaEPianoRenderer.Knobs.Of("tremolo", _ => null).Modulation);
        Assert.Equal(0.25f, MdaEPianoRenderer.Knobs.Of("autopan", _ => null).Modulation);
        Assert.Equal(Default, MdaEPianoRenderer.Knobs.Of("zzz", _ => null));
    }

    [Fact]
    public void Velocity_40_against_30_is_the_power_of_the_sensitivity_in_one_velocity_layer()
    {
        // both below 49, so the same wave; env = (3 + 2 s) (0.0078 v)^s with s = 1 + 2 * 0.25 = 1.5, and no overdrive: 30 log10(4/3) = 3.75 dB
        (float[] l1, float[] r1) = Play(Default, 64, 40, Rate, Rate);
        (float[] l2, float[] r2) = Play(Default, 64, 30, Rate, Rate);
        double measured = 20 * Math.Log10(Rms(l1, r1, 0, Rate) / Rms(l2, r2, 0, Rate));
        Assert.Equal(30 * Math.Log10(4.0 / 3), measured, 3);
        // sensitivity 0: s = 1 - 0.75 = 0.25 (the source's low branch), 5 log10(4/3) = 0.62 dB
        (float[] l3, float[] r3) = Play(Default with { Sensitivity = 0f }, 64, 40, Rate, Rate);
        (float[] l4, float[] r4) = Play(Default with { Sensitivity = 0f }, 64, 30, Rate, Rate);
        Assert.Equal(5 * Math.Log10(4.0 / 3), 20 * Math.Log10(Rms(l3, r3, 0, Rate) / Rms(l4, r4, 0, Rate)), 3);
    }

    [Fact]
    public void A_held_note_decays_at_the_rate_of_the_decay_knob()
    {
        // decay 50 %: exp(-1 + 0.03 * 77 - 1) = 1.363 nepers per second = 11.84 dB/s at note 77
        (float[] l, float[] r) = Play(Default, 77, 100, 3 * Rate, 3 * Rate);
        double drop = 20 * Math.Log10(Rms(l, r, Rate / 2, Rate / 10) / Rms(l, r, (3 * Rate) / 2, Rate / 10));
        Assert.InRange(drop, 11.84 - 0.6, 11.84 + 0.6);
    }

    [Fact]
    public void A_note_off_releases_at_the_rate_of_the_release_knob()
    {
        // release 100 %: exp(6 + 0.01 * 77 - 5) = 5.87 nepers per second = 51.0 dB/s, so 5.1 dB per 0.1 s
        MdaEPianoRenderer.Knobs knobs = Default with { Release = 1.0f };
        (float[] l, float[] r) = Play(knobs, 77, 100, Rate / 2, 2 * Rate);
        double drop = 20 * Math.Log10(Rms(l, r, (Rate / 2) + 2205, 2205) / Rms(l, r, (Rate / 2) + 6615, 2205));
        Assert.InRange(drop, 5.1 - 0.4, 5.1 + 0.4);
    }

    [Fact]
    public void The_tremolo_LFO_runs_at_its_rate_and_autopan_moves_left_and_right_apart()
    {
        // lfo-rate 65 %: exp(6.22 * 0.65 - 2.61) = 4.19 Hz, so about 16.8 sign changes of the level in 2 s
        (float[] fl, float[] fr) = Play(Default, 64, 70, 2 * Rate, 2 * Rate);
        (float[] tl, _) = Play(Default with { Modulation = 1.0f }, 64, 70, 2 * Rate, 2 * Rate);
        (float[] pl, float[] pr) = Play(Default with { Modulation = 0.0f }, 64, 70, 2 * Rate, 2 * Rate);
        int changes = 0, sign = 0;
        double worst = 0;
        for (int i = 0; i < 2 * Rate; i++)
        {
            if (Math.Abs(fl[i]) < 1e-3 || Math.Abs(fr[i]) < 1e-3) continue;
            double tremolo = (tl[i] / fl[i]) - 1;   // = lfo1
            int s = Math.Sign(tremolo);
            if (s != 0 && sign != 0 && s != sign) changes++;
            if (s != 0) sign = s;
            worst = Math.Max(worst, Math.Abs((pl[i] / fl[i]) - 1 + ((pr[i] / fr[i]) - 1)));   // lmod = -1, rmod = +1
        }

        Assert.InRange(changes, 16, 18);
        Assert.True(worst < 1e-3, $"autopan: left and right do not move apart, {worst}");
    }

    [Fact]
    public void The_overdrive_bends_only_the_positive_half_of_a_voice()
    {
        (float[] clean, _) = Play(Default, 60, 100, Rate, Rate);
        (float[] driven, _) = Play(Default with { Overdrive = 1.0f }, 60, 100, Rate, Rate);
        int bent = 0;
        for (int i = 0; i < Rate; i++)
        {
            if (clean[i] <= 0) Assert.Equal(clean[i], driven[i]);
            else if (driven[i] < clean[i]) bent++;
            else Assert.Equal(clean[i], driven[i]);
        }

        Assert.True(bent > Rate / 4, $"only {bent} samples bent");
    }

    [Fact]
    public void With_one_voice_the_next_note_takes_the_voice_of_the_one_before()
    {
        // polyphony 0 %: poly = 1 + (int)(31.9 * 0) = 1; the second note steals voice 0, so from its start on only it sounds
        MdaEPianoRenderer.Knobs mono = Default with { Polyphony = 0f };
        int at = Rate / 4;
        (float[] both, _) = PlayAll(mono, [(0L, (long)Rate, 60, 100), ((long)at, (long)Rate, 67, 100)], Rate);
        (float[] second, _) = PlayAll(mono, [((long)at, (long)Rate, 67, 100)], Rate);
        Assert.Equal(second.AsSpan(at).ToArray(), both.AsSpan(at).ToArray());
        (float[] poly, _) = PlayAll(Default, [(0L, (long)Rate, 60, 100), ((long)at, (long)Rate, 67, 100)], Rate);
        Assert.NotEqual(second.AsSpan(at).ToArray(), poly.AsSpan(at).ToArray());
    }

    [Fact]
    public void Width_0_gives_the_same_left_and_right()
    {
        (float[] l, float[] r) = Play(Default with { Width = 0f }, 72, 100, Rate, Rate);
        Assert.Equal(l, r);
        (float[] wl, float[] wr) = Play(Default, 72, 100, Rate, Rate);
        Assert.NotEqual(wl, wr);
    }

    [Fact]
    public void Velocity_49_plays_the_next_recorded_layer()
    {
        // 48 and 49 differ by less than 1 dB in level, but 49 plays the mid layer: the shape changes, not only the size
        (float[] a, _) = Play(Default, 60, 48, Rate / 2, Rate / 2);
        (float[] b, _) = Play(Default, 60, 49, Rate / 2, Rate / 2);
        double scale = (49.0 / 48) * Math.Sqrt(49.0 / 48);   // (49/48)^1.5
        double diff = 0, size = 0;
        for (int i = 0; i < a.Length; i++)
        {
            diff += Math.Abs(b[i] - (a[i] * scale));
            size += Math.Abs(b[i]);
        }

        Assert.True(diff / size > 0.2, $"velocity 49 sounds like 48 scaled ({diff / size})");
    }

    [Fact]
    public void The_loops_of_the_first_28_key_groups_are_cross_faded_once_over_50_samples()
    {
        // the constructor of the original: for k < 28, p0 from end down, p1 = p0 - loop, xf from 1 in steps of -0.02 while xf > 0
        using Stream stream = typeof(MdaEPianoRenderer).Assembly.GetManifestResourceStream("MdaEPianoWaves.bin")!;
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        short[] raw = new short[bytes.Length / 2];
        for (int i = 0; i < raw.Length; i++) raw[i] = (short)(bytes[2 * i] | (bytes[(2 * i) + 1] << 8));
        short[] played = MdaEPianoRenderer.WaveTable;
        Assert.Equal(422418, played.Length);
        // group 0: end 8476, loop 4400; the first sample written is the loop start itself (xf = 1), the 51st and later are untouched
        Assert.Equal(raw[8476 - 4400], played[8476]);
        float xf = 1.0f + -0.02f;
        Assert.Equal((short)(((1.0f - xf) * raw[8475]) + (xf * raw[8475 - 4400])), played[8475]);
        Assert.Equal(raw[8476 - 51], played[8476 - 51]);
        int changed = 0;
        for (int i = 0; i < raw.Length; i++) changed += raw[i] != played[i] ? 1 : 0;
        Assert.InRange(changed, 500, 28 * 51);   // 731: near the loop point many samples already agree
        Assert.Contains(Enumerable.Range(393372 - 50, 51), i => raw[i] != played[i]);   // group 27, the last one faded
        Assert.Equal(raw[422408], played[422408]);   // group 32 is not faded
    }
}
