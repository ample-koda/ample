using System.Text.Json;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>The shared curve reader (spec-tests/curves/reader.json, also read by web/lib/test/curve-reader.test.mjs).</summary>
public sealed class CurveReaderTests
{
    private static JsonElement Corpus()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "curves", "reader.json");
            if (File.Exists(file))
            {
                return JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("cases").Clone();
            }
        }

        throw new DirectoryNotFoundException("spec-tests/curves/reader.json not found");
    }

    [Fact]
    public void Every_case_of_the_corpus_gives_the_values_of_the_browser_twin()
    {
        foreach (JsonElement c in Corpus().EnumerateArray())
        {
            double[]? got = CurveReader.PerSample(c.GetProperty("text").GetString()!, c.GetProperty("samplesPerBar").GetInt32(), c.GetProperty("rate").GetInt32(),
                c.GetProperty("firstBar").GetInt32(), c.GetProperty("length").GetInt32(), c.GetProperty("min").GetDouble(), c.GetProperty("max").GetDouble());
            string id = c.GetProperty("id").GetString()!;
            Assert.Equal(c.GetProperty("isCurve").GetBoolean(), got is not null);
            if (got is null)
            {
                continue;
            }

            int[] at = [.. c.GetProperty("at").EnumerateArray().Select(x => x.GetInt32())];
            double[] expected = [.. c.GetProperty("values").EnumerateArray().Select(x => x.GetDouble())];
            for (int i = 0; i < at.Length; i++)
            {
                Assert.True(Math.Abs(expected[i] - got[at[i]]) < 1e-9, $"{id} at {at[i]}: {got[at[i]]} against {expected[i]}");
            }
        }
    }

    [Fact]
    public void A_value_without_a_curve_gives_the_fixed_value()
    {
        Assert.Equal(7.5, CurveReader.At(null, 100, 7.5));
        Assert.Equal(2, CurveReader.At([1, 2, 3], 1, 9));
        Assert.Equal(3, CurveReader.At([1, 2, 3], 99, 9));
    }
}
