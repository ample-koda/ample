using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>
/// The names and versions of the built-in kits (spec/drum-kits.json): the corpus spec-tests/kit-names/cases.json, which web/lib/test/kit-cymbals.test.mjs reads for the
/// browser twin, and the per-kit table (chip has only classic).
/// </summary>
public sealed class KitNamesTests
{
    private static JsonDocument Cases() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Corpus.Root, "spec-tests", "kit-names", "cases.json")));

    [Fact]
    public void A_reference_reads_the_kit_name_and_version_the_corpus_lists()
    {
        using JsonDocument doc = Cases();
        List<string> wrong = [];
        foreach (JsonElement c in doc.RootElement.GetProperty("reference").EnumerateArray())
        {
            string value = c.GetProperty("value").GetString()!;
            int ample = c.GetProperty("ample").GetInt32();
            KitReference? got = DrumKitCatalog.Reference(value, ample);
            string? key = c.GetProperty("key").GetString();
            int warnings = c.GetProperty("warnings").GetInt32();
            if (got?.Key != key || (got?.Warnings.Count ?? 0) != warnings)
            {
                wrong.Add($"{value} (ample {ample}): {got?.Key ?? "null"}, {string.Join(" / ", got?.Warnings ?? [])}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void An_ample_1_value_is_written_out_as_the_corpus_lists()
    {
        using JsonDocument doc = Cases();
        foreach (JsonElement c in doc.RootElement.GetProperty("explicit").EnumerateArray())
        {
            string value = c.GetProperty("value").GetString()!;
            Assert.True(c.GetProperty("expected").GetString() == DrumKitCatalog.Explicit(value, c.GetProperty("ample").GetInt32()), value);
        }
    }

    [Fact]
    public void A_kit_without_a_name_warns_with_the_names_it_has_and_plays_its_default()
    {
        KitReference chip = DrumKitCatalog.Reference("chip modern")!;
        Assert.Equal(["AMP1149: kit chip: no name \"modern\" (known: classic); plays classic."], chip.Warnings);
        Assert.Equal(new KitChoice("classic", "1"), chip.Choice);
        KitReference version = DrumKitCatalog.Reference("808 { version 7 }")!;
        Assert.Equal(["AMP1149: kit 808: modern has no version \"7\" (known: 2); plays version 2."], version.Warnings);
        Assert.Equal(new KitChoice("modern", "2"), version.Choice);
    }

    [Fact]
    public void The_names_differ_per_kit_and_every_name_has_its_ample_default()
    {
        Assert.Equal(["classic", "modern"], DrumKitCatalog.Names["808"].Names.Select(n => n.Name));
        Assert.Equal(["classic", "modern", "balanced"], DrumKitCatalog.Names["909"].Names.Select(n => n.Name));
        Assert.Equal(["classic", "modern"], DrumKitCatalog.Names[DrumKitCatalog.Circuit].Names.Select(n => n.Name));
        Assert.Equal(["classic"], DrumKitCatalog.Names["chip"].Names.Select(n => n.Name));
        foreach ((string kit, KitNameTable table) in DrumKitCatalog.Names)
        {
            Assert.Equal("classic", table.DefaultName(1));
            Assert.Equal(kit == "chip" ? "classic" : "modern", table.DefaultName(3));
            Assert.Equal(kit == "chip" ? "classic" : kit == "909" ? "balanced" : "modern", table.DefaultName(AmpleVersions.Current));
            // a written name means the same in every ample N today, so the step writes only the name
            foreach ((string name, _) in table.Names) Assert.Equal(table.DefaultVersion(name, 1), table.DefaultVersion(name, AmpleVersions.Current));
        }
    }
}
