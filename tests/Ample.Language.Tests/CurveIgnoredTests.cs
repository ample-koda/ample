namespace Ample.Language.Tests;

/// <summary>AMP2265: a curve (auto, lfo, env, control) on a parameter that does not follow curves is ignored by the build without a word.</summary>
public sealed class CurveIgnoredTests
{
    private static IReadOnlyList<Diagnostic> Check(string blocks)
    {
        string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n" + blocks;
        return Parser.Parse(song, Corpus.Spec).Diagnostics;
    }

    [Theory]
    [InlineData("auto(1:5, 3:50)")]
    [InlineData("lfo(2, 5, 50)")]
    public void A_curve_on_the_lookahead_of_a_limiter_is_reported(string curve)
    {
        Diagnostic d = Assert.Single(Check("limiter l at 1 for 4 {\n  lookahead " + curve + "\n}\n"), x => x.Code == "AMP2265");
        Assert.Contains("lookahead", d.Message, StringComparison.Ordinal);
    }

    // curves group 3: read at each note's start (limiter release: per block of 512 samples)
    [Theory]
    [InlineData("synth", "attack")]
    [InlineData("synth", "decay")]
    [InlineData("synth", "sustain")]
    [InlineData("synth", "release")]
    [InlineData("sampler", "release")]
    [InlineData("duck", "release")]
    [InlineData("limiter", "release")]
    public void A_curve_on_an_envelope_or_release_time_is_quiet(string type, string name)
    {
        Assert.DoesNotContain(Check(type + " b at 1 for 4 {\n  " + name + " auto(1:20, 3:80)\n}\n"), x => x.Code == "AMP2265");
    }

    [Theory]
    [InlineData("cutoff", "lfo(2, 200, 6000)")]
    [InlineData("cutoff", "env(2, 200, 6000)")]
    [InlineData("gain", "auto(1:-30, 3:-6)")]
    [InlineData("gain", "lfo(2, -20, -6)")]
    public void The_cutoff_and_the_gain_of_a_synth_follow_every_curve_form(string name, string curve)
    {
        string song = "synth s at 1 for 4 {\n  wave saw\n  " + name + " " + curve + "\n}\n";
        Assert.DoesNotContain(Check(song), x => x.Code == "AMP2265");
    }

    [Fact]
    public void An_auto_curve_on_the_cutoff_of_a_synth_is_quiet_because_the_synth_follows_it()
    {
        string song = "synth s at 1 for 4 {\n  wave saw\n  cutoff auto(1:500, 3:4000)\n}\n";
        Assert.DoesNotContain(Check(song), x => x.Code == "AMP2265");
    }

    // curves group 4: read per sample
    [Theory]
    [InlineData("flanger", "feedback")]
    [InlineData("ringmod", "ratio")]
    [InlineData("deesser", "threshold")]
    [InlineData("deesser", "ratio")]
    [InlineData("compressor", "knee")]
    public void A_curve_on_a_feedback_ratio_threshold_or_knee_is_quiet(string type, string name)
    {
        Assert.DoesNotContain(Check(type + " b at 1 for 4 {\n  " + name + " auto(1:2, 3:8)\n}\n"), x => x.Code == "AMP2265");
    }

    [Fact]
    public void A_curve_on_a_parameter_that_follows_curves_is_quiet()
    {
        Assert.DoesNotContain(Check("filter f at 1 for 4 {\n  cutoff auto(1:500, 3:4000)\n}\n"), x => x.Code == "AMP2265");
        Assert.DoesNotContain(Check("volume v at 1 for 4 {\n  gain auto(1:-60, 3:0)\n}\n"), x => x.Code == "AMP2265");
        Assert.DoesNotContain(Check("synth s at 1 for 4 {\n  wave saw\n  detune auto(1:0, 3:20)\n}\n"), x => x.Code == "AMP2265");
        Assert.DoesNotContain(Check("bitcrusher c at 1 for 4 {\n  bits lfo(2, 4, 12)\n  downsample auto(1:1, 3:8)\n}\n"), x => x.Code == "AMP2265");
        Assert.DoesNotContain(Check("bus b at 1 for 4 {\n  gain auto(1:-60, 3:0)\n}\n"), x => x.Code == "AMP2265");
        Assert.DoesNotContain(Check("midi-render m at 1 for 4 {\n  gain lfo(2, -12, 0)\n}\n"), x => x.Code == "AMP2265");
    }

    [Fact]
    public void The_examples_of_the_catalogue_show_the_warning_and_its_fix()
    {
        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec", "diagnostics.json")));
        System.Text.Json.JsonElement entry = doc.RootElement.GetProperty("diagnostics").EnumerateArray().Single(d => d.GetProperty("code").GetString() == "AMP2265");
        Assert.Contains(Check(Block(entry.GetProperty("wrongExample").GetString()!)), x => x.Code == "AMP2265");
        Assert.DoesNotContain(Check(Block(entry.GetProperty("rightExample").GetString()!)), x => x.Code == "AMP2265");
    }

    // the one-line form of the catalogue (synth pad { a 1  b 2 }) as a block of a song: one option per line
    private static string Block(string example)
    {
        int open = example.IndexOf('{', StringComparison.Ordinal), close = example.LastIndexOf('}');
        IEnumerable<string> options = example[(open + 1)..close].Split("  ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return example[..open] + "{\n" + string.Concat(options.Select(o => "  " + o + "\n")) + "}\n";
    }

    [Fact]
    public void A_plain_number_on_the_cutoff_of_a_synth_is_quiet()
    {
        Assert.DoesNotContain(Check("synth s at 1 for 4 {\n  wave saw\n  cutoff 2000 Hz\n}\n"), x => x.Code == "AMP2265");
    }
}
