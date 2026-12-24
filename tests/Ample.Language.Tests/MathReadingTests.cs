using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ample.Language.Tests;

/// <summary>Which maths a block's samples are made with (MathReading, #2515): the word or the version decides, the step from ample 2 keeps the bits.</summary>
public sealed partial class MathReadingTests
{
    private const string Head2 = "composition \"x\" { ample 2  tempo 100  master-seed 1 }\n\n";
    private const string Head3 = "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\n";

    private static string Normalize(string name, string lines) => $"normalize {name} {{\n  mode peak\n{lines}}}\n\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string? Math(AmpleDocument doc, string name) => doc.Blocks.Single(b => b.Name == name).Parameters.SingleOrDefault(p => p.Name == "math")?.Value;

    [GeneratedRegex(@"export const MATH_TYPES = new Set\(\[([^\]]*)\]\)")]
    private static partial Regex WebTypes();

    [Fact]
    public void An_ample_2_block_keeps_the_platform_maths_and_an_ample_3_block_uses_the_engines()
    {
        string body = Normalize("n", string.Empty);
        AmpleDocument two = Parse(Head2 + body), three = Parse(Head3 + body);
        Assert.False(MathReading.IsExact(two.Blocks.Single(b => b.Name == "n"), 2));
        Assert.True(MathReading.IsExact(three.Blocks.Single(b => b.Name == "n"), 3));
        Assert.Equal(MathReading.Legacy, Math(AmpleVersions.ForBuild(two), "n"));
        Assert.Null(Math(AmpleVersions.ForBuild(three), "n"));
    }

    [Fact]
    public void The_word_decides_over_the_version()
    {
        Assert.False(MathReading.IsExact(Parse(Head3 + Normalize("n", "  math ample-legacy-v0.2.2\n")).Blocks.Single(b => b.Name == "n"), 3));
        Assert.True(MathReading.IsExact(Parse(Head2 + Normalize("n", "  math exact\n")).Blocks.Single(b => b.Name == "n"), 2));
    }

    [Fact]
    public void Migrating_writes_the_legacy_word_on_the_listed_types_only_and_keeps_a_written_word()
    {
        string text = Head2
            + Normalize("plain", string.Empty)
            + Normalize("said", "  math exact\n")
            + "volume v {\n  gain 0 dB\n}\n\n";
        SongMigrationPlan plan = AmpleMigration.Plan(text, Corpus.Spec, to: 3);   // the step 2 to 3
        AmpleDocument after = Parse(plan.Text);
        Assert.Equal(3, plan.To);
        Assert.Equal(MathReading.Legacy, Math(after, "plain"));
        Assert.Equal(MathReading.Exact, Math(after, "said"));
        Assert.Null(Math(after, "v"));
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Migrating_a_physical_song_with_a_bend_writes_the_legacy_word_that_its_bend_step_reads()
    {
        // #2788: the pitch-bend step after every instrument reads the maths of the block, so a physical block of an ample 2 song keeps its bits only with the word
        string text = Head2 + "midi-clip m at 1 for 2 {\n  bars 2\n  notes 1:0:2:62:100 1:2:1:65:100;bend=200\n}\n\nphysical reed {\n  model clarinet\n  from m.notes -> notes\n}\n";
        AmpleDocument after = Parse(AmpleMigration.Plan(text, Corpus.Spec).Text);
        Assert.Equal(MathReading.Legacy, Math(after, "reed"));
        Assert.False(MathReading.IsExact(after.Blocks.Single(b => b.Name == "reed"), 3));
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error || d.Code == "AMP2106");
    }

    [Fact]
    public void A_wrong_math_word_is_refused()
    {
        Assert.Contains(Parse(Head3 + Normalize("n", "  math some\n")).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Every_listed_type_has_the_math_parameter_and_the_browser_lists_the_same_types()
    {
        string root = global::Ample.Testing.RepoRoot.Folder;
        foreach (string type in MathReading.Types)
        {
            using JsonDocument template = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "spec", "templates", type + ".json")));
            JsonElement math = template.RootElement.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "math");
            Assert.Equal(MathReading.Exact, math.GetProperty("default").GetString());
            Assert.Equal([MathReading.Exact, MathReading.Legacy], math.GetProperty("options").EnumerateArray().Select(o => o.GetString()!).ToArray());
        }

        Match web = WebTypes().Match(File.ReadAllText(Path.Combine(root, "web", "lib", "ample-steps.mjs")));
        Assert.True(web.Success, "MATH_TYPES in web/lib/ample-steps.mjs");
        string[] listed = [.. Regex.Matches(web.Groups[1].Value, "'([a-z0-9-]+)'").Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal)];
        Assert.Equal(MathReading.Types.Order(StringComparer.Ordinal), listed);
    }

    // the types whose renderer uses fixed maths (EngineMath or DeterministicMath always): their word only steers the pitch-bend step (#2788). Every other listed type
    // names the file that reads the word itself (OwnReaders).
    private static readonly string[] BendPathOnly =
        ["ace-music", "ai-voice", "drum-voice", "macro", "mda-dx10", "mda-epiano", "mda-piano", "miauw", "modal", "physical", "ringmod"];

    // the file that reads the word for each other listed type (SampleMath.Of, FromReader, MathReading.IsExact, IsExactWord, WordOf)
    private static readonly Dictionary<string, string> OwnReaders = new(StringComparer.Ordinal)
    {
        ["ambience"] = "ExtraAmbience.cs",
        ["autotune"] = "ExtraAutotune.cs",
        ["bass"] = "Renderers.cs",
        ["convolution"] = "ExtraConvolution.cs",
        ["denoise"] = "ExtraDenoise.cs",
        ["drums"] = "Renderers.cs",
        ["gm"] = "SamplerRenderers.cs",
        ["granular"] = "ExtraGranular.cs",
        ["guitar"] = "SamplerRenderers.cs",
        ["import-audio"] = "ImportAudio.cs",
        ["midi-render"] = "Renderers.cs",
        ["normalize"] = "ExtraNormalize.cs",
        ["orbitkick"] = "ExtraOrbitKick.cs",
        ["piano"] = "Renderers.cs",
        ["pitch"] = "Effects.cs",
        ["rewind"] = "ExtraRewind.cs",
        ["sampler"] = "OneShotSampler.cs",
        ["sequencer"] = "Sequencer.cs",
        ["speech"] = "SpeechRenderer.cs",
        ["synth"] = "Synth2.cs",
        ["talkbox"] = "ExtraTalkBox.cs",
        ["trim"] = "ExtraTrim.cs",
        ["vocoder"] = "ExtraVocoder.cs",
    };

    [GeneratedRegex(@"SampleMath\.(?:Of|From\w*)\(|MathReading\.(?:IsExact|IsExactWord|WordOf)\(")]
    private static partial Regex ReaderCall();

    [Fact]
    public void Every_listed_type_is_read_by_the_shared_bend_path_or_by_a_file_of_the_build_that_names_it()
    {
        // #2753/#2788: physical had the word and the shared bend path read it, while a first look found no reader. The bend path is asserted here, once; the types
        // that only have it are listed above; every other type must have its own reader.
        string root = global::Ample.Testing.RepoRoot.Folder;
        string bend = File.ReadAllText(Path.Combine(root, "src", "Ample.Audio", "Engine", "PitchBend.cs"));
        string engine = File.ReadAllText(Path.Combine(root, "src", "Ample.Engine", "Engine", "BuildEngine.cs"));
        Assert.Contains("PitchBend.Apply(", engine, StringComparison.Ordinal);   // after every renderer
        Assert.Matches(@"Autotune\.Spectral\([^;]*SampleMath\.Of\(r\)", bend);   // with the maths of the block
        Assert.Contains("r.Block.Type is \"delay-llama\" or \"tracker\"", bend, StringComparison.Ordinal);   // the two blocks it leaves out

        string[] ownReader = [.. MathReading.Types.Except(BendPathOnly).Order(StringComparer.Ordinal)];
        Assert.Equal(OwnReaders.Keys.Order(StringComparer.Ordinal), ownReader);   // a listed type is in one list or the other (master and delay-llama were listed with neither, #2790)
        foreach ((string type, string file) in OwnReaders)
        {
            string path = Path.Combine(root, "src", "Ample.Audio", "Engine", file);
            Assert.True(File.Exists(path), type + ": " + file + " is not in src/Ample.Audio/Engine");
            Assert.True(ReaderCall().IsMatch(File.ReadAllText(path)), type + ": " + file + " does not read the maths of the block");
        }

        Assert.Empty(BendPathOnly.Except(MathReading.Types));

        // a bend-path-only type must have a midi input, or the shared path never reaches it and the word does nothing at all
        foreach (string type in BendPathOnly)
        {
            using JsonDocument template = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "spec", "templates", type + ".json")));
            Assert.True(
                template.RootElement.GetProperty("inputs").EnumerateArray().Any(i => i.GetProperty("type").GetString() == "midi"),
                type + " is bend-path-only but has no midi input");
        }

        // and a template with the word is a listed type
        List<string> unlisted = [];
        foreach (string path in Directory.EnumerateFiles(Path.Combine(root, "spec", "templates"), "*.json"))
        {
            using JsonDocument template = JsonDocument.Parse(File.ReadAllText(path));
            string type = Path.GetFileNameWithoutExtension(path);
            bool hasWord = template.RootElement.GetProperty("parameters").EnumerateArray().Any(p => p.GetProperty("name").GetString() == "math");
            if (hasWord && !MathReading.Types.Contains(type)) unlisted.Add(type);
        }

        Assert.True(unlisted.Count == 0, "a math word that MathReading.Types does not list: " + string.Join(", ", unlisted));
    }
}
