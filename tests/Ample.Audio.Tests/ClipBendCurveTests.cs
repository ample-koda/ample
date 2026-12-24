using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>The bend curve of a clip in the shared cases of spec-tests/clip-bend, worked out by hand; web/lib/test/pitch-bend.test.mjs reads the same ones.</summary>
public sealed class ClipBendCurveTests
{
    private const int Rate = 16000;
    private const int Bar = 32000;

    [Fact]
    public void Every_shared_case_bends_as_it_was_worked_out()
    {
        string file = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "clip-bend", "cases.json");
        JsonArray cases = JsonNode.Parse(File.ReadAllText(file))!["cases"]!.AsArray();
        Assert.NotEmpty(cases);
        foreach (JsonNode? one in cases)
        {
            JsonNode given = one!["in"]!;
            JsonObject notes = new() { ["bend"] = given["bend"]!.GetValue<string>(), ["bend_range"] = given["range"]?.GetValue<int>() ?? 2, ["notes"] = new JsonArray() };
            double[]? curve = PitchBend.Curve(Encoding.UTF8.GetBytes(notes.ToJsonString()), 1, Bar, Rate, given["bars"]!.GetValue<int>() * Bar);
            Assert.NotNull(curve);
            int[] at = [.. given["at"]!.AsArray().Select(s => s!.GetValue<int>())];
            double[] expected = [.. one["out"]!.AsArray().Select(s => s!.GetValue<double>())];
            for (int i = 0; i < at.Length; i++) Assert.True(Math.Abs(curve[at[i]] - expected[i]) < 1e-12, $"{one["name"]}, sample {at[i]}: {curve[at[i]]}, not {expected[i]}");
        }
    }
}
