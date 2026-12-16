using Ample.Audio.Engine;
using Ample.Audio.Stk;

namespace Ample.Audio.Tests;

/// <summary>
/// The flute options of ample 3 (jet up to 200 %, jet-reflection, end-reflection, breath-sustain, legato, glide, breath-attack, noise-delay, noise-fade)
/// and the presets: each written option gives the samples of the STK setter with the value worked out by hand, legato only moves the bore, the noise of a
/// delayed start stays out, and a preset's bore dies away after the note-off.
/// </summary>
public sealed class PhysicalFluteOptionsTests
{
    private const int Rate = 44100;

    public static TheoryData<string, string, double> Options() => new()
    {
        { "jet", "150 %", 0 },
        { "jet-reflection", "30 %", 0.3 },
        { "end-reflection", "70 %", 0.7 },
        { "breath-sustain", "60 %", 0.6 },
        { "glide", "20 ms", 882 },
        { "breath-attack", "30 ms", 1323 },
        { "noise-delay", "50 ms", 2205 },
        { "noise-fade", "200 ms", 8820 },
        { "legato", "on", 1 },
    };

    [Theory]
    [MemberData(nameof(Options))]
    public void Each_option_gives_the_samples_of_its_setter(string name, string value, double expected)
    {
        Action<StkFlute> set = name switch
        {
            "jet" => f => f.SetJetDelay(0.08 + (0.48 * 1.5)),
            "jet-reflection" => f => f.SetJetReflection(expected),
            "end-reflection" => f => f.SetEndReflection(expected),
            "breath-sustain" => f => f.SetBreathSustain(expected),
            "glide" => f => f.GlideSamples = (int)expected,
            "breath-attack" => f => f.AttackSamples = (int)expected,
            "noise-delay" => f => f.NoiseDelaySamples = (int)expected,
            "noise-fade" => f => f.NoiseFadeSamples = (int)expected,
            _ => f => f.Legato = true,
        };
        double[] written = Melody(Flute(name, value)), byHand = Melody(Flute(), set), plain = Melody(Flute());
        Assert.Equal(-1, FirstDifference(written, byHand));
        Assert.NotEqual(-1, FirstDifference(written, plain));
    }

    // every option a flute preset sets, written at its STK value, and the setter that gives that value by hand
    public static TheoryData<string, string> StkValues() => new()
    {
        { "jet", "50 %" },
        { "jet-reflection", "50 %" },
        { "end-reflection", "50 %" },
        { "breath-sustain", "80 %" },
        { "glide", "0 ms" },
        { "breath-attack", "0 ms" },
        { "noise-delay", "0 ms" },
        { "noise-fade", "0 ms" },
        { "noise", "37.5 %" },
        { "vibrato", "12.5 %" },
        { "vibrato-rate", "5.925 Hz" },
    };

    [Theory]
    [MemberData(nameof(StkValues))]
    public void An_option_at_its_stk_value_overrides_a_preset(string name, string value)
    {
        Action<StkFlute> set = name switch
        {
            "jet" => f => f.ControlChange(2, 64),
            "jet-reflection" => f => f.SetJetReflection(0.5),
            "end-reflection" => f => f.SetEndReflection(0.5),
            "breath-sustain" => f => f.SetBreathSustain(0.8),
            "glide" => f => f.GlideSamples = 0,
            "breath-attack" => f => f.AttackSamples = 0,
            "noise-delay" => f => f.NoiseDelaySamples = 0,
            "noise-fade" => f => f.NoiseFadeSamples = 0,
            "noise" => f => f.ControlChange(4, 48),
            "vibrato" => f => f.ControlChange(1, 16),
            _ => f => f.SetVibratoFrequency(5.925),
        };
        double[] written = Melody(Flute(("preset", "velvet"), (name, value))), byHand = Melody(Flute(("preset", "velvet")), set);
        double[] preset = Melody(Flute(("preset", "velvet")));
        Assert.Equal(-1, FirstDifference(written, byHand));
        Assert.NotEqual(-1, FirstDifference(written, preset));

        // without a preset the STK value leaves the flute as it is (ample 1 and 2 songs that write it do not change)
        Assert.Equal(-1, FirstDifference(Melody(Flute(name, value)), Melody(Flute())));
    }

    [Fact]
    public void Legato_after_a_note_off_at_the_same_sample_only_moves_the_bore()
    {
        StkFlute legato = Flute("legato", "on"), plain = Flute();
        double[] a = new double[Rate], b = new double[Rate];
        legato.NoteOn(523.25, 0.75);
        plain.NoteOn(523.25, 0.75);
        for (int i = 0; i < Rate; i++)
        {
            if (i == Rate / 2)
            {
                legato.NoteOff(0.5);
                legato.NoteOn(659.26, 0.75);
                plain.SetFrequency(659.26);
            }

            a[i] = legato.Tick();
            b[i] = plain.Tick();
        }

        Assert.Equal(-1, FirstDifference(a, b));
    }

    [Fact]
    public void A_noise_delay_keeps_the_noise_out_of_the_start()
    {
        double[] delayed = Melody(Flute("noise-delay", "50 ms")), silent = Melody(Flute("noise", "0 %"));
        Assert.True(FirstDifference(delayed, silent) >= 2205);
    }

    [Theory]
    [InlineData("velvet")]
    [InlineData("velvet-pure")]
    [InlineData("crystal")]
    public void A_preset_dies_away_after_the_note_off(string preset)
    {
        StkFlute f = Flute("preset", preset);
        f.NoteOn(523.25, 0.75);
        double held = 0, after = 0;
        for (int i = 0; i < Rate; i++) held += f.Tick() is var y && i >= Rate / 2 ? y * y : 0;
        f.NoteOff(0.5);
        for (int i = 0; i < Rate / 5; i++) after += f.Tick() is var y && i >= Rate / 10 ? y * y : 0;
        double drop = 10 * Math.Log10((after / (Rate / 10)) / (held / (Rate / 2)));
        Assert.True(drop < -40, $"{preset}: 100-200 ms after the note-off {drop:F1} dB");
    }

    // measured at 56a90153d (50-100 ms against the held level): C4 -23.4 against -12.2 dB (11.2 dB under), A4 -14.3 against -10.4 (3.9),
    // D5 -12.9 against -10.8 (2.1); each limit is about 3 dB under its measured value
    [Theory]
    [InlineData(60, 14)]
    [InlineData(69, 7)]
    [InlineData(74, 5)]
    public void Velvet_speaks_from_silence_within_0_1_s(int midi, double under)
    {
        double[] y = Held(Flute("preset", "velvet"), 440.0 * Math.Pow(2.0, (midi - 69) / 12.0), 1.5);
        double early = Db(y, 0.05, 0.05), held = Db(y, 1.0, 0.5);
        Assert.True(early > held - under, $"{midi}: 50-100 ms {early:F1} dB, held {held:F1} dB");
    }

    [Theory]
    [InlineData("velvet")]
    [InlineData("crystal")]
    public void A_note_off_one_sample_before_the_next_note_on_puts_no_spike_into_the_loop(string preset)
    {
        double[] early = Change(Flute("preset", preset), 1), together = Change(Flute("preset", preset), 0);
        // a step in the loop shows as a click: the third difference (a steep high-pass) of the difference of the two runs, in the 20 ms after the change
        double peak = together.Max(Math.Abs), click = 0;
        for (int i = Rate; i < Rate + (Rate / 50); i++)
        {
            double d(int k) => early[k] - together[k];
            click = Math.Max(click, Math.Abs(d(i) - (3 * d(i - 1)) + (3 * d(i - 2)) - d(i - 3)));
        }

        Assert.True(click < 0.015 * peak, $"{preset}: {click / peak:P3} of the peak");
    }

    [Theory]
    [InlineData("velvet")]
    [InlineData("velvet-pure")]
    public void A_note_after_a_short_rest_starts_without_a_click(string preset)
    {
        // G4, a 52 ms rest (0.1 beat at 116), G4 again: the start of the bore must not jump (writing the priming wave over the bore did: 28 % of the peak)
        StkFlute f = Flute("preset", preset);
        double[] y = new double[Rate];
        int off = Rate / 2, on = off + (int)(0.052 * Rate);
        f.NoteOn(392.0, 0.75);
        for (int i = 0; i < y.Length; i++)
        {
            if (i == off) f.NoteOff(0.5);
            if (i == on) f.NoteOn(392.0, 0.75);
            y[i] = f.Tick();
        }

        double peak = y.Take(off).Max(Math.Abs), click = 0;
        for (int i = on; i < on + (Rate / 50); i++) click = Math.Max(click, Math.Abs(y[i] - (3 * y[i - 1]) + (3 * y[i - 2]) - y[i - 3]));
        Assert.True(click < 0.05 * peak, $"{preset}: {click / peak:P1} of the peak");
    }

    [Fact]
    public void Voices_is_one_for_a_flute_preset_and_eight_otherwise()
    {
        Assert.Equal(1, PhysicalRenderer.Knobs.Of(n => n switch { "model" => "flute", "preset" => "crystal", "voices" => "auto", _ => string.Empty }).Voices);
        Assert.Equal(8, PhysicalRenderer.Knobs.Of(n => n switch { "model" => "flute", "voices" => "auto", _ => string.Empty }).Voices);
        Assert.Equal(4, PhysicalRenderer.Knobs.Of(n => n switch { "model" => "flute", "preset" => "crystal", "voices" => "4", _ => string.Empty }).Voices);
    }

    private static double[] Held(StkFlute f, double hz, double seconds)
    {
        double[] y = new double[(int)(seconds * Rate)];
        f.NoteOn(hz, 0.75);
        for (int i = 0; i < y.Length; i++) y[i] = f.Tick();
        return y;
    }

    private static double Db(double[] y, double from, double length)
    {
        int s = (int)(from * Rate), n = (int)(length * Rate);
        return 10 * Math.Log10(y.Skip(s).Take(n).Sum(v => v * v) / n);
    }

    // A4 for a second, then G4: the note-off comes the given number of samples before the note-on (a rounded note end)
    private static double[] Change(StkFlute f, int before)
    {
        double[] y = new double[3 * Rate / 2];
        f.NoteOn(440.0, 0.75);
        for (int i = 0; i < y.Length; i++)
        {
            if (i == Rate - before) f.NoteOff(0.5);
            if (i == Rate) f.NoteOn(392.0, 0.75);
            y[i] = f.Tick();
        }

        return y;
    }

    private static StkFlute Flute(string? name = null, string? value = null) =>
        (StkFlute)PhysicalModels.All["flute"].Make(n => n == "model" ? "flute" : n == name ? value! : string.Empty, Rate, new StkRandom(1));

    private static StkFlute Flute(params (string Name, string Value)[] written) =>
        (StkFlute)PhysicalModels.All["flute"].Make(
            n => n == "model" ? "flute" : written.LastOrDefault(w => w.Name == n).Value ?? string.Empty, Rate, new StkRandom(1));

    // C5 for half a second, then E5 at once (a note-off and a note-on at one sample, as the voicer plays touching notes), then a note-off
    private static double[] Melody(StkFlute f, Action<StkFlute>? set = null)
    {
        set?.Invoke(f);
        double[] y = new double[Rate];
        f.NoteOn(523.25, 0.75);
        for (int i = 0; i < y.Length; i++)
        {
            if (i == Rate / 2)
            {
                f.NoteOff(0.5);
                f.NoteOn(659.26, 0.75);
            }

            if (i == 3 * Rate / 4) f.NoteOff(0.5);
            y[i] = f.Tick();
        }

        return y;
    }

    private static int FirstDifference(double[] a, double[] b)
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            if (BitConverter.DoubleToInt64Bits(a[i]) != BitConverter.DoubleToInt64Bits(b[i])) return i;
        }

        return -1;
    }
}
