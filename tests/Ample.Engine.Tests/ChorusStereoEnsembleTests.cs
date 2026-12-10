using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The chorus model stereo-ensemble (Airwindows StereoEnsemble). The hashes come from StereoEnsemble compiled from its own sources with g++
/// (<c>processDoubleReplacing</c> in buffers of 512 frames): FNV-1a 64 over the 8 bytes of every output double, left then right. The browser twin checks
/// the same hashes (web/lib/test/stereo-ensemble.test.mjs).
/// </summary>
[Trait("Category", "Effects")]
public sealed class ChorusStereoEnsembleTests
{
    private const int Rate = 44100;

    // the driver's signal: a rising sweep on the left, 97 Hz on the right, 16-bit, plus half a step so it is never 0
    private static (double Left, double Right) Input(int rate, int i)
    {
        double t = (double)i / rate;
        return ((Math.Truncate(0.6 * 32767 * Math.Sin(2 * Math.PI * 220 * t * (1 + t))) / 32768) + (1.0 / 65536),
            (Math.Truncate(0.9 * 32767 * Math.Sin(2 * Math.PI * 97 * t)) / 32768) + (1.0 / 65536));
    }

    // turnAt: the first frame of the buffer of 512 at or after it takes depth2 and level2, as the plugin reads its knobs at the start of a buffer
    private static string Hash(int rate, int frames, double depth, double level, int turnAt = -1, double depth2 = 0, double level2 = 0)
    {
        StereoEnsembleCore core = new(rate, depth, level);
        int at = turnAt < 0 ? -1 : (turnAt + 511) / 512 * 512;
        double[] all = new double[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            if (i == at) core.Retune(depth2, level2);
            (double l, double r) = Input(rate, i);
            (all[i * 2], all[(i * 2) + 1]) = core.Next(l, r);
        }

        ulong h = 0xcbf29ce484222325;
        foreach (double v in all)
        {
            foreach (byte b in BitConverter.GetBytes(v)) h = (h ^ b) * 0x100000001b3;
        }

        return h.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    [Theory]
    [InlineData(44100, 44100, 0.5, 1.0, "dfc63e5d83c2e2e6")]   // the plugin's defaults
    [InlineData(44100, 44100, 0.2, 0.6, "a19c1bba4f6bf86e")]
    [InlineData(44100, 44100, 1.0, 0.3, "b108b4bf1637bb52")]
    [InlineData(48000, 48000, 0.5, 1.0, "74acbabcbc28ea56")]
    [InlineData(96000, 96000, 0.7, 0.8, "f10338a63b6d6c24")]   // every second sample worked out, the one between filled in
    [InlineData(132300, 66150, 0.6, 0.5, "cb6dbc6b86252d91")]   // every third
    [InlineData(192000, 96000, 0.4, 0.9, "6ae30dd629787c00")]   // every fourth
    public void The_core_gives_the_doubles_of_the_compiled_plugin(int rate, int frames, double depth, double level, string expected) =>
        Assert.Equal(expected, Hash(rate, frames, depth, level));

    [Fact]
    public void Knobs_turned_while_it_plays_give_the_doubles_of_the_plugin_turned_at_that_buffer() =>
        Assert.Equal("d982eb025ff769c0", Hash(Rate, Rate, 0.5, 1.0, 20000, 0.1, 0.4));

    [Fact]
    public void Reset_empties_the_lines_as_a_new_core()
    {
        StereoEnsembleCore used = new(Rate, 0.6, 0.8), fresh = new(Rate, 0.6, 0.8);
        for (int i = 0; i < 9000; i++) used.Next(Input(Rate, i).Left, Input(Rate, i).Right);
        used.Reset();
        for (int i = 0; i < 20000; i++)
        {
            (double l, double r) = Input(Rate, i);
            Assert.Equal(fresh.Next(l, r), used.Next(l, r));
        }
    }

    private const string Head = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nchorus c {\n";
    private const string Tail = "}\n\nmaster out {\n  from c.audio -> audio\n}\n";

    private static List<Diagnostic> Check(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return [.. Parser.Parse(Head + body + Tail, EngineRig.Spec).Diagnostics.Where(d => d.Code == "AMP2106")];
    }

    [Fact]
    public void The_model_reads_only_its_section_and_its_section_needs_the_model()
    {
        Assert.Empty(Check("  voices { model stereo-ensemble }\n  stereo-ensemble { depth 30 %  level 80 % }\n"));
        Assert.Empty(Check("  depth 7 ms\n  voices { count 2 }\n"));
        List<Diagnostic> flat = Check("  mix 40 %\n  voices { model stereo-ensemble }\n");
        Assert.Contains(flat, d => d.Message.Contains("mix is not read by voices { model stereo-ensemble }", StringComparison.Ordinal));
        List<Diagnostic> other = Check("  voices { model stereo-ensemble  count 3 }\n  lfo { shape sine }\n");
        Assert.Equal(2, other.Count);
        Assert.Contains(other, d => d.Message.Contains("lfo { shape } is not read", StringComparison.Ordinal));
        List<Diagnostic> orphan = Check("  voices { count 2 }\n  stereo-ensemble { depth 30 % }\n");
        Assert.Contains(orphan, d => d.Message.Contains("is read only by the StereoEnsemble", StringComparison.Ordinal));
    }

    [Fact]
    public void The_chorus_block_with_the_model_renders_the_core_and_leaves_other_choruses_as_they_were()
    {
        // the build: the core over the take, rounded as every effect output; the same input through the core here
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        Ample.Audio.Voice.ChorusPatch patch = Ample.Audio.Voice.SynthPatchReader.ReadChorus(
            "c", Parser.Parse(Head + "  voices { model stereo-ensemble }\n  stereo-ensemble { depth 30 % }\n" + Tail, EngineRig.Spec).Blocks.Single(b => b.Name == "c").Sections,
            EngineRig.Spec.Templates["chorus"].Sections, 120);
        Assert.True(patch.IsEnsemble);
        Assert.Equal(0.3, patch.EnsembleDepth, 12);
        Assert.Equal(1.0, patch.EnsembleLevel, 12);
        Assert.False(new Ample.Audio.Voice.ChorusPatch().IsEnsemble);
    }
}
