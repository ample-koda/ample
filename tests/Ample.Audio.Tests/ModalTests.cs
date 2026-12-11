using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Mutable.Elements;

namespace Ample.Audio.Tests;

/// <summary>The modal block (Elements) against numbers worked out from the tables and formulas of the C++ source.</summary>
public sealed class ModalTests
{
    private const int Rate = 44100;
    private static readonly ModalRenderer.Knobs Defaults = ModalRenderer.Knobs.Default;

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "spec-tests")) && Directory.Exists(Path.Combine(dir.FullName, "src"))) return dir.FullName;
        }

        throw new DirectoryNotFoundException("AMPLE folder not found");
    }

    private static (float[] Left, float[] Right) Module(ModalRenderer.Knobs knobs, params ModalRenderer.Note[] notes) =>
        ModalRenderer.RenderModule(knobs, notes, Rate, 0, 32000);

    private static (float[] Left, float[] Right) Play(ModalRenderer.Knobs knobs, params ModalRenderer.Note[] notes)
    {
        float[] l = new float[Rate], r = new float[Rate];
        ModalRenderer.Render(knobs, notes, Rate, 0, l, r);
        return (l, r);
    }

    private static ModalRenderer.Note Note(double seconds, double held, float pitch, int velocity = 100) =>
        new((long)(seconds * Rate), (long)(held * Rate), pitch, velocity);

    private static double Rms(float[] a, int from, int count)
    {
        double sum = 0;
        for (int i = from; i < from + count; i++) sum += a[i] * (double)a[i];
        return Math.Sqrt(sum / count);
    }

    [Fact]
    public void The_same_notes_give_the_same_samples_and_sound()
    {
        (float[] l1, float[] r1) = Play(Defaults, Note(0, 0.5, 60));
        (float[] l2, float[] r2) = Play(Defaults, Note(0, 0.5, 60));
        Assert.Equal(l1, l2);
        Assert.Equal(r1, r2);
        Assert.True(Rms(l1, 0, Rate / 2) > 0.001);
        Assert.True(Rms(r1, 0, Rate / 2) > 0.001);
        Assert.All(l1, x => Assert.True(float.IsFinite(x)));
    }

    [Theory]
    [InlineData(69f)]
    [InlineData(57f)]
    [InlineData(60f)]
    [InlineData(81.5f)]
    [InlineData(20.25f)]
    public void The_pitch_tables_give_the_frequency_of_the_note(float note)
    {
        double hertz = 440.0 * Math.Pow(2, (note - 69) / 12.0);
        // lut_midi_to_f_high[(note + 48)] * lut_midi_to_f_low[fraction * 256], in cycles per sample at 32 kHz
        Assert.Equal(hertz, ElementsPart.Frequency(note) * 32000.0, hertz * 2e-6);
    }

    [Fact]
    public void The_tables_have_the_sizes_of_resources_cc()
    {
        Assert.Equal(257, ElementsTables.AccentGainCoarse.Length);
        Assert.Equal(258, ElementsTables.EnvIncrements.Length);
        Assert.Equal(256, ElementsTables.MidiToFHigh.Length);
        Assert.Equal(10, ElementsTables.SampleBoundaries.Length);
        Assert.Equal(5.623413252f, ElementsTables.AccentGainCoarse[256]);   // +15 dB at full strength
        Assert.Equal(128013, ElementsSamples.Data.Length);
        Assert.Equal(40963, ElementsSamples.Noise.Length);
        Assert.Equal(-964, ElementsSamples.Data[0]);
    }

    [Fact]
    public void Velocity_scales_the_strike_by_the_accent_of_the_first_block()
    {
        // With space 0 the left output is the raw exciter: the filtered mallet times 1.5 * strike level * accent * 0.5, where the accent after
        // the first block (the strength glides from 0 over it) is coarse[256 s] * fine[256 * frac(256 s)]. A quiet strike keeps the soft
        // limiters linear; mallet 50 % is the mallet model.
        ModalRenderer.Knobs knobs = Defaults with { Space = 0f, Strike = 0.0002f };
        static float Accent(float s)
        {
            float x = 256.0f * s;
            int i = (int)x;
            return ElementsTables.AccentGainCoarse[i] * ElementsTables.AccentGainFine[(int)(256.0f * (x - i))];
        }

        (float[] hard, _) = Module(knobs, Note(0, 0.5, 60, 127));
        (float[] soft, _) = Module(knobs, Note(0, 0.5, 60, 32));
        double expected = Accent(ModalRenderer.Strength(127, 1f)) / Accent(ModalRenderer.Strength(32, 1f));
        double measured = Rms(hard, 16, 2000) / Rms(soft, 16, 2000);
        Assert.InRange(measured / expected, 0.999, 1.001);
        Assert.InRange(expected, 12.5, 14.0);   // 22.4 dB: 30 dB over the strength range, velocity 32 is strength 0.252
    }

    [Fact]
    public void Velocity_0_percent_plays_every_note_at_the_same_strength()
    {
        ModalRenderer.Knobs knobs = Defaults with { Velocity = 0f };
        Assert.Equal(Play(knobs, Note(0, 0.5, 60, 127)).Right, Play(knobs, Note(0, 0.5, 60, 20)).Right);
        Assert.Equal(0.5f, ModalRenderer.Strength(1, 0f));
        Assert.Equal(1.0f, ModalRenderer.Strength(127, 1f));
    }

    [Fact]
    public void The_defaults_of_the_template_are_the_patch_of_the_module()
    {
        // Part::Init: strike 0.8, mallet 0.5, timbres 0.5, contour 1, geometry 0.2, brightness 0.5, damping 0.25, position 0.3, space 0.5
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRoot(), "spec", "templates", "modal.json")));
        Dictionary<string, string> defaults = doc.RootElement.GetProperty("parameters").EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("default").GetString()!);
        Assert.Equal(Defaults, ModalRenderer.Knobs.Of(name => defaults.GetValueOrDefault(name) ?? string.Empty));
        Assert.Equal(Defaults, ModalRenderer.Knobs.Of(_ => string.Empty));
        Assert.Equal(0.8f, Defaults.Strike);
        Assert.Equal(0.25f, Defaults.Damping);
    }

    public static TheoryData<string> Options =>
    [
        "model string", "model strings", "contour", "bow", "bow-timbre", "blow", "flow", "blow-timbre", "strike", "mallet", "strike-timbre",
        "geometry", "brightness", "damping", "position", "space", "velocity", "model ominous", "serial", "bow-speak",
    ];

    [Theory]
    [MemberData(nameof(Options))]
    public void Each_option_changes_the_sound(string option)
    {
        // a bowed and blown note, so the bow and blow knobs are heard too
        ModalRenderer.Knobs base_ = Defaults with { Bow = 0.6f, Blow = 0.8f };
        ModalRenderer.Knobs changed = option switch
        {
            "model string" => base_ with { Model = ResonatorModel.String },
            "model strings" => base_ with { Model = ResonatorModel.Strings },
            "contour" => base_ with { Contour = 0.3f },
            "bow" => base_ with { Bow = 0.2f },
            "bow-timbre" => base_ with { BowTimbre = 0.9f },
            "blow" => base_ with { Blow = 0.3f },
            "flow" => base_ with { Flow = 0.9f },
            "blow-timbre" => base_ with { BlowTimbre = 0.1f },
            "strike" => base_ with { Strike = 0.3f },
            "mallet" => base_ with { Mallet = 0.9f },
            "strike-timbre" => base_ with { StrikeTimbre = 0.9f },
            "geometry" => base_ with { Geometry = 0.7f },
            "brightness" => base_ with { Brightness = 0.9f },
            "damping" => base_ with { Damping = 0.8f },
            "position" => base_ with { Position = 0.5f },   // 0.7 would mirror 0.3: the pickup weights are cos(2 pi position k)
            "space" => base_ with { Space = 1.0f },
            "model ominous" => base_ with { Model = ResonatorModel.Ominous },
            "serial" => base_ with { Serial = 12345 },
            "bow-speak" => base_ with { BowSpeak = 0.5f },
            _ => base_ with { Velocity = 0.2f },
        };
        (float[] l1, float[] r1) = Module(base_, Note(0, 0.4, 60, 110));
        (float[] l2, float[] r2) = Module(changed, Note(0, 0.4, 60, 110));
        double difference = 0;
        for (int i = 0; i < l1.Length; i++) difference += Math.Abs(l1[i] - l2[i]) + Math.Abs(r1[i] - r2[i]);
        Assert.True(difference / l1.Length > 1e-4, $"{option}: mean difference {difference / l1.Length}");
    }

    [Fact]
    public void A_single_note_sounds_the_same_with_one_voice_or_eight()
    {
        // idle voices of the module stay exactly silent, so more voices change nothing for one note
        Assert.Equal(Module(Defaults, Note(0, 0.3, 64)).Left, Module(Defaults with { Voices = 8 }, Note(0, 0.3, 64)).Left);
        // two notes at once: one voice retunes, two voices ring both
        ModalRenderer.Note[] chord = [Note(0, 0.5, 60), Note(0, 0.5, 67)];
        Assert.NotEqual(Module(Defaults, chord).Left, Module(Defaults with { Voices = 2 }, chord).Left);
    }

    [Fact]
    public void Legato_only_matters_for_overlapping_notes()
    {
        ModalRenderer.Knobs legato = Defaults with { Legato = true };
        ModalRenderer.Note[] apart = [Note(0, 0.2, 60), Note(0.25, 0.2, 62)];
        Assert.Equal(Module(Defaults, apart).Left, Module(legato, apart).Left);
        ModalRenderer.Note[] overlap = [Note(0, 0.4, 60), Note(0.2, 0.4, 62)];
        Assert.NotEqual(Module(Defaults, overlap).Left, Module(legato, overlap).Left);
    }

    [Fact]
    public void Space_above_175_percent_freezes_the_reverb_so_no_new_sound_enters_it()
    {
        // freeze: time 1, input gain 0, no low pass; the reverb keeps what it holds (nothing here) and the wet mix (0.4) stays
        ModalRenderer.Knobs frozen = Defaults with { Space = 1.9f, Damping = 0.2f };
        (float[] l, float[] r) = ModalRenderer.RenderModule(frozen, [Note(0, 0.05, 60)], Rate, 0, 3 * 32000);
        (float[] pl, float[] pr) = ModalRenderer.RenderModule(Defaults with { Space = 1.0f, Damping = 0.2f }, [Note(0, 0.05, 60)], Rate, 0, 3 * 32000);
        Assert.True(Rms(pl, 2 * 32000, 32000) > 100 * Rms(l, 2 * 32000, 32000));
        Assert.True(Rms(pr, 2 * 32000, 32000) > 100 * Rms(r, 2 * 32000, 32000));
        Assert.True(Rms(l, 0, 3200) > 0.001);
    }

    [Fact]
    public void Space_below_5_percent_puts_the_raw_exciter_on_the_left()
    {
        // raw_gain 1 and spread 0: left = raw exciter, right = resonator
        (float[] l, float[] r) = Module(Defaults with { Space = 0f }, Note(0, 0.3, 60));
        Assert.NotEqual(l, r);
        Assert.Equal(Module(Defaults with { Space = 0.02f }, Note(0, 0.3, 60)).Left, l);
    }

    [Fact]
    public void The_resampler_keeps_a_tone_inside_the_band_and_its_level()
    {
        float[] input = new float[32000], output = new float[Rate];
        for (int i = 0; i < input.Length; i++) input[i] = (float)Math.Sin(2 * Math.PI * 1000.0 * i / 32000);
        Ample.Audio.Mutable.MutableResampler.Resample(input, 32000, output, Rate);
        double error = 0;
        for (int n = 1000; n < Rate - 1000; n++) error = Math.Max(error, Math.Abs(output[n] - Math.Sin(2 * Math.PI * 1000.0 * n / Rate)));
        Assert.True(error < 1e-3, $"error {error}");
    }

    private static string Bits(params float[][] arrays)
    {
        using System.Security.Cryptography.IncrementalHash hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (float[] a in arrays) hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.AsSpan()));
        return Convert.ToHexString(hash.GetHashAndReset())[..16];
    }

    // Pinned with the resampler the block had before it shared MutableResampler with macro: the swap keeps every bit.
    [Theory]
    [InlineData(44100, "70B20DF1E199B7D2")]
    [InlineData(48000, "04B5D830F2667EC7")]
    [InlineData(11025, "E5B12CA78FB39A27")]
    public void The_shared_resampler_gives_the_bits_of_the_old_one(int rate, string expected)
    {
        long n = rate / 2;
        ModalRenderer.Note[] notes = [new(0, n / 2, 60, 100), new(n / 3, n / 2, 67, 80)];
        float[] l = new float[n], r = new float[n];
        ModalRenderer.Render(Defaults with { Voices = 2, Bow = 0.4f, LowCut = 30 }, notes, rate, 0, l, r);
        float[] noise = new float[rate / 2];
        uint s = 1;
        for (int i = 0; i < noise.Length; i++) noise[i] = ((s = (s * 1664525) + 1013904223) >> 8) / 16777216.0f - 0.5f;
        int moduleLength = ModalRenderer.ModuleLength((int)n, rate);
        float[] blow = ModalRenderer.ToModuleRate(noise, rate, moduleLength);
        float[] il = new float[n], ir = new float[n];
        ModalRenderer.Render(Defaults with { Blow = 0.5f }, notes, rate, 0, il, ir, new ModalRenderer.ModuleInputs(blow, null, null));
        Assert.Equal(expected, Bits(l, r, blow, il, ir));
    }

    [Fact]
    public void A_long_quiet_tail_puts_a_voice_to_sleep_without_a_click()
    {
        // after its gate a voice that stays below -120 dB for SleepBlocks blocks is no longer computed; the output there is (near) silence
        (float[] l, _) = ModalRenderer.RenderModule(Defaults with { Space = 0f, Damping = 0f }, [Note(0, 0.01, 60)], Rate, 0, 5 * 32000);
        Assert.True(Rms(l, 4 * 32000, 32000) < 1e-6);
    }

    private static readonly ModalRenderer.Knobs Ominous = Defaults with { Model = ResonatorModel.Ominous, Blow = 0.6f };

    public static TheoryData<string> OminousOptions =>
    [
        "contour", "bow", "bow-timbre", "blow", "flow", "blow-timbre", "strike", "mallet", "strike-timbre", "geometry", "brightness", "damping",
        "position", "space", "velocity", "serial",
    ];

    [Theory]
    [MemberData(nameof(OminousOptions))]
    public void Each_knob_changes_the_ominous_voice(string option)
    {
        ModalRenderer.Knobs changed = option switch
        {
            "contour" => Ominous with { Contour = 0.3f },
            "bow" => Ominous with { Bow = 0.7f },   // the detune of the second oscillator
            "bow-timbre" => Ominous with { BowTimbre = 0.9f },   // the feedback
            "blow" => Ominous with { Blow = 0.2f },
            "flow" => Ominous with { Flow = 0.9f },
            "blow-timbre" => Ominous with { BlowTimbre = 0.9f },
            "strike" => Ominous with { Strike = 0.3f },
            "mallet" => Ominous with { Mallet = 0.9f },
            "strike-timbre" => Ominous with { StrikeTimbre = 0.9f },
            "geometry" => Ominous with { Geometry = 0.6f },
            "brightness" => Ominous with { Brightness = 0.8f },
            "damping" => Ominous with { Damping = 0.8f },
            "position" => Ominous with { Position = 0.8f },
            "space" => Ominous with { Space = 1.0f },
            "serial" => Ominous with { Serial = 12345, BowTimbre = 0.9f },   // the signature scales the feedback; the offset detunes filter 2
            _ => Ominous with { Velocity = 0.2f },
        };
        (float[] l1, float[] r1) = Module(Ominous, Note(0, 0.4, 48, 120));
        (float[] l2, float[] r2) = Module(changed, Note(0, 0.4, 48, 120));
        double difference = 0;
        for (int i = 0; i < l1.Length; i++) difference += Math.Abs(l1[i] - l2[i]) + Math.Abs(r1[i] - r2[i]);
        Assert.True(difference / l1.Length > 1e-4, $"{option}: mean difference {difference / l1.Length}");
    }

    [Fact]
    public void An_ominous_note_falls_silent_after_its_release()
    {
        // a strength above 0.5 is a held pressure added to the level; it must end with the note, or the voice would sound for ever
        (float[] l, float[] r) = ModalRenderer.RenderModule(Ominous with { Space = 0.3f, Contour = 0.2f }, [Note(0, 0.3, 48, 127)], Rate, 0, 4 * 32000);
        Assert.True(Rms(r, 0, 16000) > 1e-3, $"note {Rms(r, 0, 16000)}");
        Assert.True(Rms(r, 3 * 32000, 32000) < 1e-4, $"tail {Rms(r, 3 * 32000, 32000)}");
        Assert.True(Rms(l, 3 * 32000, 32000) < 1e-4, $"tail left {Rms(l, 3 * 32000, 32000)}");
    }

    [Fact]
    public void Serial_scrambles_the_hidden_patch_values_as_part_seed()
    {
        // Part::Seed with one word 1: signature = (0xf0cacc1a ^ 1) * 1664525 + 1013904223, then 3 bits per value
        uint signature = unchecked(((0xf0cacc1au ^ 1u) * 1664525u) + 1013904223u);
        float[] x = new float[5];
        for (int i = 0; i < 5; i++) { x[i] = (signature & 7) / 8.0f; signature >>= 3; }
        ElementsPart part = new(1, new Ample.Audio.Mutable.Stmlib.StmRandom());
        part.Init(ResonatorModel.Modal);
        Assert.Equal(0.5f / 32000f, part.Patch.ResonatorModulationFrequency);
        part.Seed([1u]);
        Assert.Equal((0.4f + (0.8f * x[0])) / 32000f, part.Patch.ResonatorModulationFrequency);
        Assert.Equal(0.05f + (0.1f * x[1]), part.Patch.ResonatorModulationOffset);
        Assert.Equal(0.55f + (0.15f * x[2]), part.Patch.ReverbDiffusion);
        Assert.Equal(0.7f + (0.2f * x[3]), part.Patch.ReverbLp);
        Assert.Equal(x[4], part.Patch.ExciterSignature);
    }

    private static float[] Sine(double amplitude, double hz, int length = 32000)
    {
        float[] s = new float[length];
        for (int i = 0; i < length; i++) s[i] = (float)(amplitude * Math.Sin(2 * Math.PI * hz * i / 32000.0));
        return s;
    }

    private static double Difference((float[] Left, float[] Right) a, (float[] Left, float[] Right) b)
    {
        double d = 0;
        for (int i = 0; i < a.Left.Length; i++) d += Math.Abs(a.Left[i] - b.Left[i]) + Math.Abs(a.Right[i] - b.Right[i]);
        return d / a.Left.Length;
    }

    private static (float[] Left, float[] Right) WithInputs(ModalRenderer.Knobs knobs, ModalRenderer.ModuleInputs inputs) =>
        ModalRenderer.RenderModule(knobs, [Note(0, 0.4, 60, 110)], Rate, 0, 32000, inputs);

    [Theory]
    [InlineData("blow-in", "modal")]
    [InlineData("strike-in", "modal")]
    [InlineData("blow-in", "ominous")]
    [InlineData("strike-in", "ominous")]
    public void An_external_input_reaches_the_sound(string input, string model)
    {
        ModalRenderer.Knobs knobs = model == "ominous" ? Ominous : Defaults;
        float[] sine = Sine(0.3, 220);
        ModalRenderer.ModuleInputs inputs = input == "blow-in" ? new(sine, null, null) : new(null, sine, null);
        double d = Difference(WithInputs(knobs, ModalRenderer.ModuleInputs.None), WithInputs(knobs, inputs));
        Assert.True(d > 1e-3, $"{input} {model}: mean difference {d}");
    }

    [Fact]
    public void Inputs_reach_the_last_block_of_a_length_that_is_not_a_multiple_of_16()
    {
        float[] sine = Sine(0.3, 220, 32001);
        (float[] l, _) = ModalRenderer.RenderModule(Defaults, [Note(0, 0.4, 60, 110)], Rate, 0, 32001, new(sine, sine, sine));
        Assert.Equal(32001, l.Length);
    }

    [Fact]
    public void The_noise_gate_mutes_an_input_below_80_dB()
    {
        // level follower ~ sample^2 = 1e-10 at amplitude 1e-5: gain = level / 1e-4 = 1e-6, so the input is about 1e-11 when it reaches the module
        float[] faint = Sine(1e-5, 220);
        (float[] Left, float[] Right) none = WithInputs(Defaults with { Strike = 0f }, ModalRenderer.ModuleInputs.None);
        (float[] Left, float[] Right) gated = WithInputs(Defaults with { Strike = 0f }, new(null, faint, null));
        Assert.True(Difference(none, gated) < 1e-9, $"gated {Difference(none, gated)}");
        (float[] Left, float[] Right) loud = WithInputs(Defaults with { Strike = 0f }, new(null, Sine(0.01, 220), null));
        Assert.True(Difference(none, loud) > 1e-4, $"open {Difference(none, loud)}");
    }

    [Fact]
    public void The_fm_input_moves_the_pitch_only_with_an_fm_depth()
    {
        float[] cv = new float[32000];
        Array.Fill(cv, 0.1f);
        ModalRenderer.ModuleInputs fm = new(null, null, cv);
        (float[] Left, float[] Right) none = WithInputs(Defaults, ModalRenderer.ModuleInputs.None);
        Assert.Equal(none.Left, WithInputs(Defaults, fm).Left);   // fm 0 %: the input is ignored (default = omitted)
        Assert.True(Difference(none, WithInputs(Defaults with { Fm = 0.5f }, fm)) > 1e-4);
        Assert.True(Difference(none, WithInputs(Defaults with { Fm = -0.5f }, fm)) > 1e-4);
    }

    [Fact]
    public void A_full_fm_depth_moves_the_pitch_by_the_law_of_the_module()
    {
        // fm 100 %, input 0.1: 3.3 * 49.5 * 0.1 = 16.335 semitones; the same as playing the note 16.335 higher once the smoothing settles
        // (0.5 per block: after 40 blocks it is within 1e-11). Space 0: the raw exciter (left) does not depend on the pitch, so compare right.
        float[] cv = new float[32000];
        Array.Fill(cv, 0.1f);
        ModalRenderer.Knobs knobs = Defaults with { Fm = 1f, Space = 0.3f, Strike = 0.5f };
        float[] moved = ModalRenderer.RenderModule(knobs, [Note(0.05, 0.4, 60, 110)], Rate, 0, 32000, new(null, null, cv)).Right;
        float[] played = ModalRenderer.RenderModule(knobs with { Fm = 0f }, [Note(0.05, 0.4, 60f + 16.335f, 110)], Rate, 0, 32000).Right;
        double d = 0, level = 0;
        for (int i = 3200; i < 32000; i++) { d += Math.Abs(moved[i] - played[i]); level += Math.Abs(played[i]); }
        Assert.True(d < level * 1e-3, $"difference {d} against level {level}");
    }

    [Fact]
    public void The_live_twins_of_modal_refuse_its_inputs_so_they_never_play_live()
    {
        // the external inputs are built only: the Pulse twin (plan/pulse-live P3) plays notes only and refuses a block that reads an input
        // (StreamingInstruments.ModalReason); the browser preview refuses the three audio inputs (MODAL_INPUTS, tested in clientside-modal.test.mjs)
        Assert.Contains("modal", Ample.Audio.Streaming.StreamingInstruments.Types);
        Assert.Equal(["blow-in", "strike-in", "fm-in"], Ample.Audio.Streaming.ModalStream.SoundInputs);
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRoot(), "spec", "templates", "modal.json")));
        Assert.True(doc.RootElement.GetProperty("clientPreview").GetBoolean());
        string[] inputs = [.. doc.RootElement.GetProperty("inputs").EnumerateArray().Select(i => i.GetProperty("name").GetString()!)];
        Assert.Equal(["notes", "blow-in", "strike-in", "fm-in"], inputs);
        string twin = File.ReadAllText(Path.Combine(FindRoot(), "web", "lib", "clientside-modal.mjs"));
        Assert.Contains("export const MODAL_INPUTS = ['blow-in', 'strike-in', 'fm-in'];", twin, StringComparison.Ordinal);
    }

    [Fact]
    public void Bow_speak_makes_a_bowed_note_speak_sooner_and_0_is_the_module()
    {
        // the bow of the module builds up slowly (checked against the C++ module: the same samples at bow-speak 0)
        ModalRenderer.Knobs bowed = Defaults with { Bow = 1f, Strike = 0f };
        Assert.Equal(0f, Defaults.BowSpeak);
        (float[] l0, float[] r0) = ModalRenderer.RenderModule(bowed, [Note(0, 2, 60, 127)], Rate, 0, 2 * 32000);
        (float[] l1, float[] r1) = ModalRenderer.RenderModule(bowed with { BowSpeak = 0.5f }, [Note(0, 2, 60, 127)], Rate, 0, 2 * 32000);
        static double Db(float[] l, float[] r, double t0, double t1)
        {
            int from = (int)(t0 * 32000), count = (int)((t1 - t0) * 32000);
            return 20 * Math.Log10(Math.Sqrt((Math.Pow(Rms(l, from, count), 2) + Math.Pow(Rms(r, from, count), 2)) / 2));
        }
        Assert.True(Db(l1, r1, 0.05, 0.15) - Db(l0, r0, 0.05, 0.15) > 8, $"{Db(l1, r1, 0.05, 0.15)} against {Db(l0, r0, 0.05, 0.15)}");
        Assert.True(Math.Abs(Db(l1, r1, 1.2, 1.3) - Db(l0, r0, 1.2, 1.3)) < 1.5);
    }

    private static double ToneDb(float[] l, float[] r, int rate, double hz, double t0, double t1)
    {
        int a = (int)(t0 * rate), n = (int)((t1 - t0) * rate);
        double re = 0, im = 0, w = 0;
        for (int i = 0; i < n; i++)
        {
            double h = 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / n)), x = (l[a + i] + r[a + i]) / 2.0 * h;
            re += x * Math.Cos(2 * Math.PI * hz * i / rate);
            im -= x * Math.Sin(2 * Math.PI * hz * i / rate);
            w += h;
        }

        return 20 * Math.Log10(2 * Math.Sqrt((re * re) + (im * im)) / w);
    }

    [Fact]
    public void Low_cut_takes_the_sub_oscillator_of_the_ominous_voice_away_and_keeps_the_note()
    {
        // bow 10 % tunes the second oscillator 19 semitones down: 24.5 Hz under a D2 (73.4 Hz), as in the C++ module
        ModalRenderer.Knobs drone = Defaults with
        {
            Model = ResonatorModel.Ominous,
            Blow = 0.7f,
            BlowTimbre = 0.15f,
            Strike = 0.5f,
            StrikeTimbre = 0.12f,
            Bow = 0.1f,
            BowTimbre = 0.3f,
            Contour = 0.9f,
            Brightness = 0.25f,
            Geometry = 0.3f,
            Damping = 0.6f,
            Position = 0.5f,
            Space = 0.8f,
        };
        float[] l = new float[4 * Rate], r = new float[4 * Rate], cl = new float[4 * Rate], cr = new float[4 * Rate];
        ModalRenderer.Render(drone, [Note(0, 3.9, 38, 100)], Rate, 0, l, r);
        ModalRenderer.Render(drone with { LowCut = 40 }, [Note(0, 3.9, 38, 100)], Rate, 0, cl, cr);
        Assert.Equal(0, Defaults.LowCut);
        double sub = ToneDb(l, r, Rate, 24.5, 1, 3.5), cutSub = ToneDb(cl, cr, Rate, 24.5, 1, 3.5);
        double note = ToneDb(l, r, Rate, 73.4, 1, 3.5), cutNote = ToneDb(cl, cr, Rate, 73.4, 1, 3.5);
        Assert.True(sub > -55, $"sub {sub}");
        Assert.True(sub - cutSub > 8, $"sub {sub} -> {cutSub}");
        Assert.True(Math.Abs(note - cutNote) < 2, $"note {note} -> {cutNote}");
    }
}
