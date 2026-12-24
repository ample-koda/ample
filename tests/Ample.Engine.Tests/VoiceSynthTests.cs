using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The synth 2.0 (plan instrument-depth ID06): the shared corpus that web/lib/test/voice-synth.test.mjs reads too. Both runtimes read the same section text,
/// render the same notes and must give the same samples; the reader's errors are checked here with the same table.</summary>
public sealed class VoiceSynthTests
{
    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "voice-synth", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/voice-synth/cases.json not found");
    }

    private static SynthPatch Patch(string text, int rate, out SynthPatchReader.Files files, double gainDb = -6)
    {
        List<SectionProblem> problems = [];
        List<SectionNode> sections = [];
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (Sections.StartOf(trimmed) is null) continue;
            (SectionNode node, int end) = Sections.Read(lines, i, lines[i].Length - trimmed.Length, problems);
            sections.Add(node);
            i = end;
        }

        Assert.Empty(problems);
        return SynthPatchReader.Read("synth", sections, EngineRig.Spec.Templates["synth"].Sections, rate, gainDb, out files, SampleMath.Legacy, true);
    }

    private static ExpressionCurves? Curves(JsonElement n)
    {
        if (!n.TryGetProperty("curves", out JsonElement c)) return null;
        List<(long, int)>? Lane(string name) => c.TryGetProperty(name, out JsonElement a) ? [.. a.EnumerateArray().Select(p => (p[0].GetInt64(), p[1].GetInt32()))] : null;
        return new ExpressionCurves(Lane("pitch"), Lane("x"), Lane("y"), Lane("pressure"), Lane("timbre"));
    }

    private static SynthNoteIn Note(JsonElement n)
    {
        double D(string name) => n.TryGetProperty(name, out JsonElement v) ? v.GetDouble() : 0;
        List<(int, int, int)>? slide = n.TryGetProperty("slide", out JsonElement s)
            ? [.. s.EnumerateArray().Select(a => (a[0].GetInt32(), a[1].GetInt32(), a[2].GetInt32()))] : null;
        return new SynthNoteIn(
            n.GetProperty("start").GetInt64(), n.GetProperty("held").GetInt64(), n.GetProperty("pitch").GetInt32(), n.GetProperty("velocity").GetInt32(), (int)D("pan"), (int)D("fine"),
            n.TryGetProperty("releaseMs", out JsonElement r) ? r.GetInt32() : -1, n.TryGetProperty("cut", out JsonElement c) ? c.GetInt32() : 100, slide,
            D("x"), D("y"), D("pressure"), D("timbre"), D("gainDb"), Curves(n));
    }

    private static void Near(double a, double b, string what, double tol = 1e-9) => Assert.True(Math.Abs(a - b) <= tol * Math.Max(1, Math.Abs(b)), $"{what}: {a} against {b}");

    [Fact]
    public void Every_instrument_of_the_corpus_gives_the_samples_and_the_energy_of_the_corpus()
    {
        using JsonDocument doc = Read();
        int rate = doc.RootElement.GetProperty("rate").GetInt32(), frames = doc.RootElement.GetProperty("frames").GetInt32();
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            SynthPatch patch = Patch(c.GetProperty("text").GetString()!, rate, out _, c.GetProperty("gainDb").GetDouble());
            double[]? side = c.GetProperty("sidechain").GetBoolean() ? [.. Enumerable.Range(0, frames).Select(i => i is > 2000 and < 5000 ? Math.Sin(i * 0.37) * 0.8 : 0)] : null;
            (double[] left, double[] right) = SynthEngine.Render(
                patch, [.. c.GetProperty("notes").EnumerateArray().Select(Note)], frames, rate, c.GetProperty("seed").GetUInt64(), 120, 4, c.GetProperty("songStart").GetInt64(), side,
                cc: CcLanes.Read(System.Text.Encoding.UTF8.GetBytes("{\"notes\":[],\"controls\":" + c.GetProperty("controls").GetRawText() + "}"), 1, 16000, rate, frames));
            JsonElement[] at = [.. c.GetProperty("at").EnumerateArray()], l = [.. c.GetProperty("left").EnumerateArray()], rr = [.. c.GetProperty("right").EnumerateArray()];
            for (int i = 0; i < at.Length; i++)
            {
                Near(left[at[i].GetInt32()], l[i].GetDouble(), $"{id} left {at[i]}");
                Near(right[at[i].GetInt32()], rr[i].GetDouble(), $"{id} right {at[i]}");
            }

            double energy = 0;
            for (int i = 0; i < frames; i++) energy += (left[i] * left[i]) + (right[i] * right[i]);
            Near(energy, c.GetProperty("energy").GetDouble(), $"{id} energy", 1e-7);
        }
    }

    // the live twin of the synth 2.0 (plan instrument-depth ID15) plays every chain as a voice that goes on: in any pieces it is the take, bit for bit
    [Theory]
    [InlineData(1)]
    [InlineData(37)]
    [InlineData(0)]   // 0: sizes from a seeded generator, up to the largest piece
    [Trait("Speed", "Slow")]
    public void Every_instrument_of_the_corpus_given_in_pieces_is_the_take(int piece)
    {
        using JsonDocument doc = Read();
        int rate = doc.RootElement.GetProperty("rate").GetInt32(), frames = doc.RootElement.GetProperty("frames").GetInt32();
        System.Random sizes = new(17);
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = c.GetProperty("id").GetString()!;
            SynthPatch patch = Patch(c.GetProperty("text").GetString()!, rate, out _, c.GetProperty("gainDb").GetDouble());
            double[]? side = c.GetProperty("sidechain").GetBoolean() ? [.. Enumerable.Range(0, frames).Select(i => i is > 2000 and < 5000 ? Math.Sin(i * 0.37) * 0.8 : 0)] : null;
            SynthNoteIn[] notes = [.. c.GetProperty("notes").EnumerateArray().Select(Note)];
            CcLanes? cc = CcLanes.Read(System.Text.Encoding.UTF8.GetBytes("{\"notes\":[],\"controls\":" + c.GetProperty("controls").GetRawText() + "}"), 1, 16000, rate, frames);
            ulong seed = c.GetProperty("seed").GetUInt64();
            long songStart = c.GetProperty("songStart").GetInt64();
            (double[] left, double[] right) = SynthEngine.Render(patch, notes, frames, rate, seed, 120, 4, songStart, side, null, null, null, null, cc, null);
            (double[] l, double[] r) = SynthEngine.Render(
                patch, notes, frames, rate, seed, 120, 4, songStart, side, null, null, null, null, cc, () => piece > 0 ? piece : sizes.Next(1, SynthEngine.MaxPiece + 1));
            Assert.True(left.AsSpan().SequenceEqual(l), $"{id} left");
            Assert.True(right.AsSpan().SequenceEqual(r), $"{id} right");
        }
    }

    [Theory]
    [InlineData("osc 1 { wave saw2 }", "osc 1: wave saw2 is not one of")]
    [InlineData("osc 1 { level 20 dB }", "osc 1: level 20 dB is outside -96 to 12 dB")]
    [InlineData("osc 1 { tune high }", "tune high is not a number")]
    [InlineData("osc 2 { wave saw }", "numbered 1, 2, 3 without gaps")]
    [InlineData("osc 1 { sync 1 }", "must be off or the number of an earlier oscillator")]
    [InlineData("filter 1 { model ladder  type notch }", "a ladder filter has no notch")]
    [InlineData("voice { glide sideways }", "the mode is off, always or legato")]
    [InlineData("mod 1 { from nothing  to amp.level }", "not a modulation source")]
    [InlineData("mod 1 { from env1  to osc3.pitch }", "not a destination of this instrument")]
    [InlineData("env 1 { points 0:0 1ms:2 }", "level from 0 to 1")]
    [InlineData("lfo 1 { shape custom }", "at least two points")]
    [InlineData("lfo 1 { sync 1/128 }", "not a synced time")]
    [InlineData("voice { voices 512 }\nosc 1 { unison { voices 64 } }\nosc 2 { unison { voices 64 }  quality high }", "more than 65536")]
    public void Options_out_of_range_bad_words_and_bad_references_are_refused_with_their_section(string text, string message)
    {
        AmpleException e = Assert.Throws<AmpleException>(() => Patch(text, 8000, out _));
        Assert.Equal("AMP5351", e.DiagnosticCode);
        Assert.Contains(message, e.Message);
    }

    // the work of a patch is the voices times the work of one note: the unison voices of the oscillators added up (times 4 for quality high), plus the FM
    // operators (times 4 when one has quality high); 65536 is the most (VoiceLimits.MaxProduct)
    [Theory]
    [InlineData("voice { voices 16 }\nosc 1 { unison { voices 32 } }\nosc 2 { unison { voices 32 } }\nosc 3 { unison { voices 32 } }", 1536)]
    [InlineData("voice { voices 512 }\nosc 1 { unison { voices 64 } }\nosc 2 { unison { voices 64 } }", 65536)]
    [InlineData("voice { voices 512 }\nosc 1 { unison { voices 64 } }\nosc 2 { unison { voices 64 }  quality high }", -1)]
    [InlineData("voice { voices 256 }\nosc 1 { unison { voices 64 }  quality high }", 65536)]
    [InlineData("voice { voices 512 }\nosc 1 { unison { voices 64 } }\nosc 2 { unison { voices 63 } }\nop 1 { output 100 % }", 65536)]
    [InlineData("voice { voices 512 }\nosc 1 { unison { voices 64 } }\nosc 2 { unison { voices 63 } }\nop 1 { output 100 %  quality high }", -1)]
    [InlineData("voice { voices 512 }\nop 1 { output 100 % }\nop 2 { output 100 % }", 1024)]
    public void The_work_of_a_patch_is_the_voices_times_the_oscillator_voices_of_one_note(string text, long work)
    {
        if (work < 0)
        {
            AmpleException e = Assert.Throws<AmpleException>(() => Patch(text, 8000, out _));
            Assert.Equal("AMP5351", e.DiagnosticCode);
            Assert.Contains("more than 65536", e.Message);
            return;
        }

        SynthPatch patch = Patch(text, 8000, out _);
        long note = Oscillators.NoteWork(patch.Oscillators)
            + (patch.Fm is null ? 0 : patch.Fm.Operators.Count * (patch.Fm.Operators.Any(o => o.Quality == "high") ? 4 : 1));
        Assert.Equal(work, patch.Voice.Polyphony * note);
        Assert.Equal(note, SynthPatchReader.NoteWork(patch.Oscillators, patch.Fm));
    }

    [Fact]
    public void A_constant_slot_is_the_option_written_by_hand()
    {
        SynthNoteIn[] notes = [new(0, 3000, 60, 100)];
        double[] Run(string text) => SynthEngine.Render(Patch(text, 8000, out _), notes, 3000, 8000, 7).Left;
        double[] by = Run("osc 1 { wave saw  tune 12 }"), slot = Run("osc 1 { wave saw }\nmod 1 { from constant  to osc1.pitch  amount 25 % }");
        for (int i = 0; i < 3000; i += 97) Near(slot[i], by[i], $"pitch {i}");
        double[] level = Run("osc 1 { wave saw  level -12 dB }"), levelSlot = Run("osc 1 { wave saw }\nmod 1 { from constant  to osc1.level  amount -25 % }");
        for (int i = 0; i < 3000; i += 97) Near(levelSlot[i], level[i], $"level {i}");
    }

    [Fact]
    public void A_legato_note_goes_on_in_the_same_wave()
    {
        SynthNoteIn[] notes = [new(0, 3000, 57, 100), new(2500, 3000, 64, 100)];
        double[] left = SynthEngine.Render(Patch("voice { mode legato }\nosc 1 { wave sine }", 8000, out _), notes, 5000, 8000, 7).Left;
        double jump = 0;
        for (int i = 1; i < 5000; i++) jump = Math.Max(jump, Math.Abs(left[i] - left[i - 1]));
        Assert.True(jump < 0.2, $"the largest step is {jump}");
    }
}
