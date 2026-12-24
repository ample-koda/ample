using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Mutable;
using Ample.Audio.Tests.Mutable;

namespace Ample.Audio.Tests;

/// <summary>The macro block (Plaits on notes): defaults, every option, the engines, the timing of the trigger delay and the resampler.</summary>
public sealed class MacroTests
{
    private const int Rate = 44100;
    private static readonly MacroRenderer.Knobs Defaults = MacroRenderer.Knobs.Default;
    private static readonly int[] Ported = [.. Enumerable.Range(0, 24).Where(Ample.Audio.Mutable.Plaits.Voice.IsPorted)];

    private static MacroRenderer.Note Note(double start, double seconds, float pitch, int velocity = 100, int rate = Rate) =>
        new((long)(start * rate), (long)(seconds * rate), pitch, velocity);

    private static (float[] Left, float[] Right) Play(MacroRenderer.Knobs k, params MacroRenderer.Note[] notes) => Play(k, 0, notes);

    private static (float[] Left, float[] Right) Play(MacroRenderer.Knobs k, ulong seed, params MacroRenderer.Note[] notes)
    {
        float[] l = new float[Rate], r = new float[Rate];
        MacroRenderer.Render(k, notes, Rate, seed, l, r);
        return (l, r);
    }

    private static double Rms(float[] x, int from, int to)
    {
        double e = 0;
        for (int i = from; i < to; i++) e += x[i] * x[i];
        return Math.Sqrt(e / (to - from));
    }

    private static string FindRoot()
    {
        string? root = global::Ample.Testing.RepoRoot.FolderOrNull;
        return root ?? throw new DirectoryNotFoundException("spec");
    }

    private static JsonElement Template()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRoot(), "spec", "templates", "macro.json")));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void The_defaults_of_the_template_are_the_defaults_of_the_renderer()
    {
        Dictionary<string, string> defaults = Template().GetProperty("parameters").EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("default").GetString()!);
        Assert.Equal(Defaults, MacroRenderer.Knobs.Of(name => defaults.GetValueOrDefault(name) ?? string.Empty));
        Assert.Equal(Defaults, MacroRenderer.Knobs.Of(_ => string.Empty));
    }

    [Fact]
    public void The_engine_choices_of_the_template_are_the_ported_engines()
    {
        string[] choices = [.. Template().GetProperty("parameters").EnumerateArray().First(p => p.GetProperty("name").GetString() == "engine")
            .GetProperty("options").EnumerateArray().Select(o => o.GetString()!)];
        string[] ported = [.. MacroRenderer.EngineNames.Where((_, i) => Ample.Audio.Mutable.Plaits.Voice.IsPorted(i))];
        Assert.Equal(ported.Order(StringComparer.Ordinal), choices.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void One_voice_at_48_kHz_is_the_module_voice_with_the_trigger_delay_taken_out()
    {
        // a note of 40 blocks at sample 0: the module's voice triggered at block 0 sounds 4 blocks (48 samples) later (the delay line is
        // read after its write: TriggerDelay 5 is a delay of 4)
        MacroRenderer.Knobs k = Defaults with { Engine = 10, Velocity = 0 };
        (float[] l, _) = MacroRenderer.RenderModule(k, [new MacroRenderer.Note(0, 480, 48.0f, 100)], 48000, 0, 4800);
        PlaitsReference.Case c = new(10, 48, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0, 0, 0, -1, 405, 40);
        (short[] output, _) = PlaitsReference.Render(c);
        for (int i = 0; i < 4800; i++) Assert.Equal(-output[i + 48] / 32768.0f, l[i]);
    }

    [Fact]
    public void A_note_sounds_at_its_own_time()
    {
        (float[] l, _) = Play(Defaults with { Engine = 10 }, Note(0.5, 0.2, 60));
        int start = (int)(0.5 * Rate);
        Assert.True(Rms(l, 0, start - 64) < 1e-4);   // the idle module gives its offset of one 16-bit step
        Assert.True(Rms(l, start, start + 2000) > 0.01);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_same_notes_give_the_same_samples()
    {
        MacroRenderer.Note[] notes = [Note(0, 0.3, 60), Note(0.4, 0.3, 67)];
        foreach (int engine in Ported)
        {
            MacroRenderer.Knobs k = Defaults with { Engine = engine };
            Assert.Equal(Play(k, 7, notes).Left, Play(k, 7, notes).Left);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Every_ported_engine_sounds_and_sounds_different()
    {
        List<float[]> renders = [];
        foreach (int engine in Ported)
        {
            (float[] l, _) = Play(Defaults with { Engine = engine }, Note(0, 0.5, 57));
            Assert.True(Rms(l, 0, Rate / 2) > 0.005, $"engine {engine}");
            Assert.DoesNotContain(renders, r => r.SequenceEqual(l));
            renders.Add(l);
        }
    }

    [Fact]
    public void An_unknown_or_unported_engine_word_plays_the_default_engine()
    {
        Assert.Equal(8, MacroRenderer.Knobs.Of(n => n == "engine" ? "zzz" : string.Empty).Engine);
        Assert.Equal(10, MacroRenderer.Knobs.Of(n => n == "engine" ? "fm" : string.Empty).Engine);
    }

    public static TheoryData<string, int> Options => new()
    {
        { "harmonics", 10 }, { "timbre", 10 }, { "morph", 10 }, { "decay", 10 }, { "colour", 10 }, { "pitch-env", 10 }, { "timbre-env", 10 },
        { "morph-env", 10 }, { "mode", 10 }, { "output", 10 }, { "voices", 10 }, { "velocity", 10 }, { "tune", 10 }, { "octave", 10 },
        { "harmonics", 15 }, { "timbre", 15 }, { "morph", 15 }, { "pitch-env", 15 }, { "morph-env", 15 },
        { "harmonics", 19 }, { "timbre", 19 }, { "morph", 19 }, { "chord-set", 14 },
    };

    [Theory]
    [MemberData(nameof(Options))]
    public void Each_option_changes_the_sound(string option, int engine)
    {
        MacroRenderer.Knobs b = Defaults with { Engine = engine };
        if (option == "chord-set") b = b with { Harmonics = 0.7f };
        if (option == "morph-env" && engine == 15) b = b with { Harmonics = 0.6f, Mode = MacroRenderer.Mode.Gate };
        if (option == "pitch-env" && engine == 15) b = b with { Harmonics = 0.6f, Mode = MacroRenderer.Mode.Gate };
        MacroRenderer.Knobs changed = option switch
        {
            "harmonics" => b with { Harmonics = 0.8f },
            "timbre" => b with { Timbre = 0.8f },
            "morph" => b with { Morph = 0.8f },
            "decay" => b with { Decay = 0.9f },
            "colour" => b with { Colour = 0.1f },
            "pitch-env" => b with { PitchEnv = 0.7f },
            "timbre-env" => b with { TimbreEnv = 0.7f },
            "morph-env" => b with { MorphEnv = 0.7f },
            "mode" => b with { Mode = MacroRenderer.Mode.Gate },
            "output" => b with { Output = MacroRenderer.OutputChoice.Aux },
            "voices" => b with { Voices = 2 },
            "velocity" => b with { Velocity = 0.0f },
            "tune" => b with { Tune = 30 },
            "octave" => b with { Octave = -1 },
            "chord-set" => b with { ExtendedChords = true, Harmonics = 0.7f },
            _ => throw new ArgumentException(option),
        };
        MacroRenderer.Note[] notes = [Note(0, 0.4, 60, 70), Note(0.2, 0.4, 64, 70)];
        Assert.NotEqual(Play(b, notes).Left, Play(changed, notes).Left);
    }

    [Fact]
    public void Each_mode_is_its_own_sound()
    {
        MacroRenderer.Note[] notes = [Note(0.1, 0.3, 60)];
        float[][] renders = [.. Enum.GetValues<MacroRenderer.Mode>().Select(m => Play(Defaults with { Engine = 10, TimbreEnv = 0.5f, Mode = m }, notes).Left)];
        for (int i = 0; i < renders.Length; i++)
        {
            for (int j = i + 1; j < renders.Length; j++) Assert.False(renders[i].SequenceEqual(renders[j]), $"modes {i} and {j}");
        }

        // free: the module sounds before the first note too
        Assert.True(Rms(renders[(int)MacroRenderer.Mode.Free], 0, 4000) > 0.001);
        Assert.True(Rms(renders[(int)MacroRenderer.Mode.Ping], 0, 4000) < 1e-4);
    }

    [Fact]
    public void Stereo_output_is_out_left_and_aux_right()
    {
        MacroRenderer.Note n = Note(0, 0.3, 60);
        (float[] main, _) = Play(Defaults with { Engine = 10 }, n);
        (float[] aux, _) = Play(Defaults with { Engine = 10, Output = MacroRenderer.OutputChoice.Aux }, n);
        (float[] l, float[] r) = Play(Defaults with { Engine = 10, Output = MacroRenderer.OutputChoice.Stereo }, n);
        Assert.Equal(main, l);
        Assert.Equal(aux, r);
    }

    [Fact]
    public void A_single_note_sounds_the_same_with_one_voice_or_eight()
    {
        MacroRenderer.Note n = Note(0, 0.3, 64);
        Assert.Equal(Play(Defaults with { Engine = 10 }, n).Left, Play(Defaults with { Engine = 10, Voices = 8 }, n).Left);
    }

    [Fact]
    public void Velocity_scales_the_ping_by_the_velocity()
    {
        MacroRenderer.Knobs k = Defaults with { Engine = 10 };
        (float[] loud, _) = Play(k, Note(0, 0.3, 60, 127));
        (float[] soft, _) = Play(k, Note(0, 0.3, 60, 64));
        Assert.Equal(64 / 127.0, Rms(soft, 0, 10000) / Rms(loud, 0, 10000), 3);
        Assert.Equal(1.0f, MacroRenderer.Loudness(30, 0.0f));
    }

    private static MacroRenderer.CvInputs Cv(string name, float[] x) => name switch
    {
        "engine-in" => MacroRenderer.CvInputs.None with { Engine = x },
        "fm-in" => MacroRenderer.CvInputs.None with { Fm = x },
        "harmonics-in" => MacroRenderer.CvInputs.None with { Harmonics = x },
        "timbre-in" => MacroRenderer.CvInputs.None with { Timbre = x },
        "morph-in" => MacroRenderer.CvInputs.None with { Morph = x },
        "trigger-in" => MacroRenderer.CvInputs.None with { Trigger = x },
        _ => MacroRenderer.CvInputs.None with { Level = x },
    };

    private static int Crossings(float[] x)
    {
        int c = 0;
        for (int i = 4801; i < x.Length; i++) c += (x[i - 1] < 0) != (x[i] < 0) ? 1 : 0;
        return c;
    }

    [Fact]
    public void A_cv_input_at_zero_equals_no_input()
    {
        MacroRenderer.Knobs k = Defaults with { Engine = 11 };
        MacroRenderer.Note[] notes = [new MacroRenderer.Note(4800, 24000, 50.0f, 100)];
        (float[] a, _) = MacroRenderer.RenderModule(k, notes, 48000, 0, 48000);
        foreach (string name in new[] { "fm-in", "harmonics-in", "engine-in" })
        {
            (float[] b, _) = MacroRenderer.RenderModule(k, notes, 48000, 0, 48000, Cv(name, new float[48000]));
            Assert.Equal(a, b);
        }
    }

    [Theory]
    [InlineData("engine-in")]
    [InlineData("fm-in")]
    [InlineData("harmonics-in")]
    [InlineData("timbre-in")]
    [InlineData("morph-in")]
    [InlineData("trigger-in")]
    [InlineData("level-in")]
    public void Each_cv_input_changes_the_sound(string name)
    {
        // grain engine: harmonics, timbre and morph all move the formants; a slow ramp, and a pulse every 0.1 s for the trigger
        MacroRenderer.Knobs k = Defaults with { Engine = 11, PitchEnv = 0.5f, TimbreEnv = 0.5f, MorphEnv = 0.5f };
        float[] x = new float[48000];
        for (int i = 0; i < x.Length; i++) x[i] = name == "trigger-in" ? (i % 4800 < 960 ? 1.0f : 0.0f) : name == "level-in" ? 0.8f : i / 48000.0f * 0.5f;
        MacroRenderer.Note[] notes = [new MacroRenderer.Note(4800, 38400, 50.0f, 100)];
        (float[] a, _) = MacroRenderer.RenderModule(k, notes, 48000, 0, 48000);
        (float[] b, _) = MacroRenderer.RenderModule(k, notes, 48000, 0, 48000, Cv(name, x));
        Assert.True(Rms(b, 0, b.Length) > 1e-3, name + " is silent");
        double d = 0;
        for (int i = 0; i < a.Length; i++) d += Math.Abs(a[i] - b[i]);
        Assert.True(d / a.Length > 1e-3, name + " changes nothing");
    }

    [Fact]
    public void Fm_in_moves_the_pitch_by_60_semitones_at_full_scale_times_pitch_env()
    {
        // pitch-env 100 % gives an amount of 0.95 x 1.05 = 0.9975 (the attenuverter curve of the module): 0.2 -> 11.97 semitones
        MacroRenderer.Knobs k = Defaults with { Engine = 10, Timbre = 0, Mode = MacroRenderer.Mode.Free, PitchEnv = 1.0f };
        float[] x = new float[52800];
        Array.Fill(x, 0.2f);
        (float[] a, _) = MacroRenderer.RenderModule(k, [new MacroRenderer.Note(0, 48000, 69.0f, 100)], 48000, 0, 52800, Cv("fm-in", x));
        Assert.InRange(Crossings(a), 1754, 1760);   // 440 x 2^(11.97 / 12) = 878.5 Hz
    }

    [Fact]
    public void Trigger_in_pings_at_the_time_of_its_rising_edge()
    {
        MacroRenderer.Knobs k = Defaults with { Engine = 21 };
        float[] x = new float[48000];
        for (int i = 24000; i < 26400; i++) x[i] = 1.0f;
        (float[] a, _) = MacroRenderer.RenderModule(k, [new MacroRenderer.Note(0, 100, 36.0f, 100)], 48000, 0, 48000, Cv("trigger-in", x));
        Assert.True(Rms(a, 12000, 23900) < 1e-3, "no sound before the edge");
        Assert.True(Rms(a, 24000, 26000) > 1e-2, "a kick at the edge");
    }

    [Fact]
    public void Level_in_plays_without_notes()
    {
        MacroRenderer.Knobs k = Defaults with { Engine = 8 };
        float[] x = new float[48000];
        Array.Fill(x, 1.0f);
        (float[] a, _) = MacroRenderer.RenderModule(k, [], 48000, 0, 48000, Cv("level-in", x));
        Assert.True(Rms(a, 4800, 48000) > 1e-2);
    }

    [Fact]
    public void Tune_and_octave_move_the_pitch()
    {
        // 48 kHz, so the module output is read without the resampler: zero crossings of a sine (fm with no modulation)
        MacroRenderer.Knobs k = Defaults with { Engine = 10, Timbre = 0, Morph = 0.5f, Harmonics = 0.5f, Mode = MacroRenderer.Mode.Free };
        (float[] a, _) = MacroRenderer.RenderModule(k, [new MacroRenderer.Note(0, 48000, 69.0f, 100)], 48000, 0, 52800);
        (float[] b, _) = MacroRenderer.RenderModule(k with { Tune = 100 }, [new MacroRenderer.Note(0, 48000, 69.0f, 100)], 48000, 0, 52800);
        Assert.InRange(Crossings(a), 878, 882);   // 440 Hz for one second
        Assert.InRange(Crossings(b), 930, 934);   // 466.16 Hz
        (float[] c, _) = MacroRenderer.RenderModule(k with { Octave = -1 }, [new MacroRenderer.Note(0, 48000, 69.0f, 100)], 48000, 0, 52800);
        Assert.InRange(Crossings(c), 438, 442);   // 220 Hz
    }

    [Fact]
    public void The_resampler_keeps_a_tone_and_copies_at_the_same_rate()
    {
        float[] x = new float[48000];
        for (int i = 0; i < x.Length; i++) x[i] = (float)Math.Sin(2 * Math.PI * 1000 * i / 48000.0);
        float[] same = new float[48000];
        MutableResampler.Resample(x, 48000, same, 48000);
        Assert.Equal(x, same);
        float[] y = new float[44100];
        MutableResampler.Resample(x, 48000, y, 44100);
        for (int i = 1000; i < 43000; i += 97) Assert.Equal(Math.Sin(2 * Math.PI * 1000 * i / 44100.0), y[i], 2);
    }

    // the voices render side by side, a stretch at a time, and are summed sample by sample in their order: the same floats as one voice after the other.
    // Notes cross the stretch edges, the take ends inside a stretch, and four voices overlap (a sum in another order differs in its last bits)
    [Theory]
    [InlineData("string", "main", 4)]
    [InlineData("string", "stereo", 3)]
    [InlineData("chords", "mix", 8)]
    [Trait("Speed", "Slow")]
    public void Voices_side_by_side_give_the_samples_of_one_voice_after_the_other(string engine, string output, int voices)
    {
        MacroRenderer.Knobs k = MacroRenderer.Knobs.Of(name => name switch
        {
            "engine" => engine,
            "output" => output,
            "voices" => voices.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "decay" => "80 %",
            _ => string.Empty,
        });
        int length = (2 * MacroRenderer.SideBySideStretch) + 30011;
        List<MacroRenderer.Note> notes = [];
        for (int i = 0; i < 40; i++)
        {
            long start = (i * 5333L) + (i % 3 * 97);   // across the edges of the stretches, off the block grid
            notes.Add(new MacroRenderer.Note(start * 44100 / 48000, 20000 + (i * 311), 48.0f + (i * 7 % 24), 40 + (i * 13 % 87)));
        }

        (float[] l1, float[] r1) = MacroRenderer.RenderModule(k, notes, Rate, 7, length, null, null, sideBySide: false);
        (float[] l2, float[] r2) = MacroRenderer.RenderModule(k, notes, Rate, 7, length, null, null, sideBySide: true);
        Assert.True(l1.Count(x => x != 0) > length / 2, "the voices are heard");
        Assert.Equal(l1, l2);
        Assert.Equal(r1, r2);
    }
}
