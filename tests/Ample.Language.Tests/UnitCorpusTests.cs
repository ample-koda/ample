using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>The shared corpus of prefixed units (spec-tests/units/cases.json): flat parameters, curve points and expressions; web/lib/test/unit-values.test.mjs reads the same file.</summary>
public sealed class UnitCorpusTests
{
    private static JsonElement Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "units", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("cases").Clone();
        }

        throw new DirectoryNotFoundException("spec-tests/units/cases.json not found");
    }

    [Fact]
    public void Every_case_of_the_corpus_gives_the_same_text_as_the_browser()
    {
        foreach (JsonElement c in Read().EnumerateArray())
        {
            string? unit = c.GetProperty("unit").ValueKind == JsonValueKind.Null ? null : c.GetProperty("unit").GetString();
            Assert.Equal(c.GetProperty("expected").GetString(), UnitValues.Normalize(c.GetProperty("value").GetString()!, unit));
        }
    }

    [Fact]
    public void The_block_and_parameter_of_a_case_have_the_unit_the_case_names()
    {
        foreach (JsonElement c in Read().EnumerateArray().Where(c => c.TryGetProperty("block", out _)))
            Assert.Equal(c.GetProperty("unit").GetString(), BlockUnits.All[c.GetProperty("block").GetString()!][c.GetProperty("param").GetString()!]);
    }

    [Theory]
    [InlineData("cutoff 1 kHz")]
    [InlineData("cutoff auto(1:1 kHz, 3:3 kHz)")]
    public void The_check_reads_a_prefixed_unit_before_it_looks_at_the_range(string line)
    {
        string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nfilter f {\n  " + line + "\n}\n";
        Assert.DoesNotContain(Parser.Parse(song, Corpus.Spec).Diagnostics, d => d.Code == "AMP2021");
    }
}
